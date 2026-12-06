using System.Globalization;
using System.Text.Json;
using Sidedash.Core.Weather;

namespace Sidedash.App.Sources;

internal static class WeatherSource
{
    private static string? _cachedKey;
    private static string? _cachedHourlyUrl;
    private static string? _cachedDailyUrl;

    public static Poller<WeatherCard> Create(SourceEnv env) => new(
        "weather",
        TimeSpan.FromSeconds(env.Config().WeatherIntervalSec),
        async ct =>
        {
            var c = env.Config();
            // Primary: NOAA/NWS (api.weather.gov) — official US forecast, resilient against free-tier 503s.
            // Automatic fallback: Open-Meteo (for non-US coordinates or if NWS is unreachable).
            try
            {
                return await FetchNwsAsync(env, c.Latitude, c.Longitude, ct);
            }
            catch (Exception nwsEx)
            {
                Log.Info($"weather: NWS fetch failed ({nwsEx.GetType().Name}: {nwsEx.Message}), falling back to Open-Meteo");
                var json = await env.Http.GetStringAsync(OpenMeteo.BuildUri(c.Latitude, c.Longitude), ct);
                return OpenMeteo.Parse(json, env.Time.GetUtcNow(), env.Tz);
            }
        },
        env.Bridge, env.Time);

    private static async Task<WeatherCard> FetchNwsAsync(SourceEnv env, double lat, double lon, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        var key = $"{lat.ToString("F4", inv)},{lon.ToString("F4", inv)}";
        if (_cachedKey != key || string.IsNullOrEmpty(_cachedHourlyUrl))
        {
            var ptJson = await GetNwsJsonAsync(env.Http, $"https://api.weather.gov/points/{key}", ct);
            using var doc = JsonDocument.Parse(ptJson);
            var props = doc.RootElement.GetProperty("properties");
            _cachedHourlyUrl = props.GetProperty("forecastHourly").GetString();
            _cachedDailyUrl = props.TryGetProperty("forecast", out var f) ? f.GetString() : null;
            _cachedKey = key;
        }

        var hourlyTask = GetNwsJsonAsync(env.Http, _cachedHourlyUrl!, ct);
        var dailyTask = !string.IsNullOrEmpty(_cachedDailyUrl)
            ? TryGetNwsJsonAsync(env.Http, _cachedDailyUrl!, ct)
            : Task.FromResult<string?>(null);

        await Task.WhenAll((Task)hourlyTask, dailyTask);
        return NwsWeather.Parse(await hourlyTask, await dailyTask, env.Time.GetUtcNow(), env.Tz);
    }

    private static async Task<string> GetNwsJsonAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Sidedash/1.0 (local-desktop-dashboard)");
        req.Headers.TryAddWithoutValidation("Accept", "application/geo+json");
        using var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    private static async Task<string?> TryGetNwsJsonAsync(HttpClient http, string url, CancellationToken ct)
    {
        try { return await GetNwsJsonAsync(http, url, ct); }
        catch { return null; }
    }
}
