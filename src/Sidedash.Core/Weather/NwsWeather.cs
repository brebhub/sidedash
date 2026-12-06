using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sidedash.Core.Weather;

/// <summary>
/// Parses NOAA / National Weather Service (<c>api.weather.gov</c>) hourly + daily forecast JSON
/// into <see cref="WeatherCard"/> so SideDash stays resilient when Open-Meteo's free tier is overloaded.
/// </summary>
public static partial class NwsWeather
{
    private const int RainThreshold = 40;

    public static WeatherCard Parse(string hourlyJson, string? dailyJson, DateTimeOffset now, TimeZoneInfo tz)
    {
        using var hDoc = JsonDocument.Parse(hourlyJson);
        var periods = hDoc.RootElement.GetProperty("properties").GetProperty("periods");
        var localNow = TimeZoneInfo.ConvertTime(now, tz);
        var start = new DateTimeOffset(localNow.DateTime.Date.AddHours(localNow.Hour), tz.GetUtcOffset(localNow.DateTime));
        var end = start.AddHours(12);

        var parsed = new List<(DateTimeOffset Time, double TempF, int Precip, int? Humidity, int? Wind, bool IsDay, string ShortText)>();
        for (var i = 0; i < periods.GetArrayLength(); i++)
        {
            var p = periods[i];
            if (!DateTimeOffset.TryParse(p.GetProperty("startTime").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t))
                continue;
            var localT = TimeZoneInfo.ConvertTime(t, tz);
            var temp = ReadTempF(p);

            var precip = ReadValueInt(p, "probabilityOfPrecipitation") ?? 0;
            var humidity = ReadValueInt(p, "relativeHumidity");
            var wind = ParseWindMph(p.TryGetProperty("windSpeed", out var w) ? w.GetString() : null);
            var isDay = !p.TryGetProperty("isDaytime", out var d) || d.GetBoolean();
            var shortText = p.TryGetProperty("shortForecast", out var sf) ? (sf.GetString() ?? "Clear") : "Clear";

            parsed.Add((localT, temp, precip, humidity, wind, isDay, shortText));
        }

        if (parsed.Count == 0)
            throw new InvalidOperationException("NWS hourly forecast returned no periods");

        // Current period: closest hour <= start (or first available)
        var cur = parsed[0];
        foreach (var item in parsed)
        {
            if (item.Time <= start) cur = item;
            else break;
        }

        var curve = new List<HourPoint>();
        foreach (var item in parsed)
        {
            if (item.Time < start || item.Time > end) continue;
            curve.Add(new HourPoint(item.Time, item.TempF, item.Precip, IconFor(item.ShortText, item.IsDay)));
        }
        if (curve.Count == 0)
        {
            foreach (var item in parsed.Take(13))
                curve.Add(new HourPoint(item.Time, item.TempF, item.Precip, IconFor(item.ShortText, item.IsDay)));
        }

        // Today's high / low from NWS daily periods (fallback to next 24h hourly min/max)
        int? high = null, low = null;
        if (!string.IsNullOrWhiteSpace(dailyJson))
        {
            try
            {
                using var dDoc = JsonDocument.Parse(dailyJson);
                var dPeriods = dDoc.RootElement.GetProperty("properties").GetProperty("periods");
                for (var i = 0; i < Math.Min(3, dPeriods.GetArrayLength()); i++)
                {
                    var dp = dPeriods[i];
                    var isDay = dp.TryGetProperty("isDaytime", out var dd) && dd.GetBoolean();
                    var tVal = RoundF(ReadTempF(dp));
                    if (isDay && high is null) high = tVal;
                    if (!isDay && low is null) low = tVal;
                }
            }
            catch { /* fall back to 24h hourly extrema */ }
        }

        var next24 = parsed.Take(24).Select(x => x.TempF).ToList();
        var highF = high ?? RoundF(next24.Max());
        var lowF = low ?? RoundF(next24.Min());
        var nowTempF = RoundF(cur.TempF);
        var feelsF = ComputeFeelsLikeF(cur.TempF, cur.Wind ?? 0, cur.Humidity ?? 50);

        return new WeatherCard(
            nowTempF,
            ShortCondition(cur.ShortText),
            Math.Max(highF, nowTempF),
            Math.Min(lowF, nowTempF),
            feelsF,
            curve,
            FindRain(curve),
            IconFor(cur.ShortText, cur.IsDay),
            cur.Humidity,
            cur.Wind);
    }

    public static string IconFor(string shortForecast, bool isDay)
    {
        var s = shortForecast.ToLowerInvariant();
        var dn = isDay ? "-day" : "-night";
        if (s.Contains("thunder") || s.Contains("t-storm") || s.Contains("storm")) return "thunder";
        if (s.Contains("snow") || s.Contains("sleet") || s.Contains("flurr") || s.Contains("ice")) return "snow";
        if (s.Contains("drizzle")) return "drizzle";
        if (s.Contains("shower")) return "showers" + dn;
        if (s.Contains("rain")) return "rain";
        if (s.Contains("fog") || s.Contains("mist") || s.Contains("haze")) return "fog";
        if (s.Contains("overcast") || (s.Contains("cloudy") && !s.Contains("partly") && !s.Contains("mostly sunny") && !s.Contains("mostly clear"))) return "cloudy";
        if (s.Contains("partly") || s.Contains("mostly sunny") || s.Contains("mostly clear") || s.Contains("mostly cloudy")) return "partly" + dn;
        return "clear" + dn;
    }

    private static double ReadTempF(JsonElement p)
    {
        var temp = p.GetProperty("temperature").GetDouble();
        var unit = p.TryGetProperty("temperatureUnit", out var u) ? u.GetString() : "F";
        return string.Equals(unit, "C", StringComparison.OrdinalIgnoreCase)
            ? temp * 9.0 / 5.0 + 32.0
            : temp;
    }

    private static string ShortCondition(string s)
    {
        var idx = s.IndexOf(" then ", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        return s.Trim();
    }

    private static int ComputeFeelsLikeF(double tempF, int windMph, int humidityPct)
    {
        // Official NOAA Wind Chill (T <= 50°F, wind >= 3 mph)
        if (tempF <= 50.0 && windMph >= 3)
        {
            var v = Math.Pow(windMph, 0.16);
            return RoundF(35.74 + 0.6215 * tempF - 35.75 * v + 0.4275 * tempF * v);
        }
        // Official NOAA Heat Index (T >= 80°F, RH >= 40%)
        if (tempF >= 80.0 && humidityPct >= 40)
        {
            double t = tempF, r = humidityPct;
            var hi = -42.379 + 2.04901523 * t + 10.14333127 * r - 0.22475541 * t * r
                     - 0.00683783 * t * t - 0.05481717 * r * r
                     + 0.00122874 * t * t * r + 0.00085282 * t * r * r
                     - 0.00000199 * t * t * r * r;
            return RoundF(hi);
        }
        return RoundF(tempF);
    }

    private static RainWindow? FindRain(List<HourPoint> curve)
    {
        var first = curve.FindIndex(p => p.PrecipProb >= RainThreshold);
        if (first < 0) return null;
        var last = first;
        var peak = curve[first].PrecipProb;
        while (last + 1 < curve.Count && curve[last + 1].PrecipProb >= RainThreshold)
        {
            last++;
            peak = Math.Max(peak, curve[last].PrecipProb);
        }
        return new RainWindow(curve[first].Time, curve[last].Time.AddHours(1), peak);
    }

    private static int? ReadValueInt(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var sub) || sub.ValueKind != JsonValueKind.Object) return null;
        if (!sub.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number) return null;
        return RoundF(v.GetDouble());
    }

    private static int? ParseWindMph(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var matches = NumberRegex().Matches(raw);
        if (matches.Count == 0) return null;
        var max = 0;
        foreach (Match m in matches)
            if (int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > max)
                max = n;
        return max;
    }

    private static int RoundF(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberRegex();
}
