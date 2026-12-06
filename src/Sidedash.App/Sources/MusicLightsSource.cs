using System.Text.Json;
using Sidedash.Core.Common;
using Sidedash.Core.Lights;
using Sidedash.Core.Storage;

namespace Sidedash.App.Sources;

/// <summary>
/// Automatically turns on the PC and Strip lights (to their last set color/brightness) when Spotify
/// starts playing, and turns them back off 6 seconds after Spotify pauses/stops.
/// Respects manual state: only turns off lights that Sidedash itself turned on for the music session.
/// </summary>
internal sealed class MusicLightsSource : IDisposable
{
    private static readonly TimeSpan OffDelay = TimeSpan.FromMilliseconds(1500);

    private readonly SourceEnv _env;
    private readonly HaClient _ha;
    private readonly Action _kickLights;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _ownedOn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastBrightness = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Threading.Timer _offTimer;

    private bool _musicPlaying;
    private bool _sessionChecked;
    private bool _disposed;

    public MusicLightsSource(SourceEnv env, HaClient ha, Action kickLights)
    {
        _env = env;
        _ha = ha;
        _kickLights = kickLights;
        _offTimer = new System.Threading.Timer(_ => _ = TurnOffOwnedAsync());
    }

    public void OnMediaChanged(MediaCard? card)
    {
        if (_disposed) return;

        var playingSpotify = card is { Playing: true }
            && string.Equals(card.App, "Spotify", StringComparison.OrdinalIgnoreCase);

        if (playingSpotify)
        {
            _musicPlaying = true;
            _offTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (!_sessionChecked)
                _ = TurnOnIfOffAsync();
        }
        else if (_musicPlaying)
        {
            _musicPlaying = false;
            // Wait 6s before turning off so track skips / brief pauses don't flicker the lights.
            _offTimer.Change(OffDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private List<string> MusicLightEntityIds()
    {
        var targets = _env.Config().LightTargets is { Count: > 0 } t ? t : new SidedashConfig().LightTargets;
        var matched = targets
            .Where(x => string.Equals(x.Label, "Desk & PC", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(x.Label, "Strips", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(x.Label, "PC", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matched.Count == 0) matched = targets.Take(2).ToList();
        return matched.SelectMany(x => x.EntityIds()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task TurnOnIfOffAsync()
    {
        if (_disposed) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed || !_musicPlaying || _sessionChecked) return;
            _sessionChecked = true;

            var ids = MusicLightEntityIds();
            if (ids.Count == 0) return;

            var states = await Task.WhenAll(ids.Select(id => _ha.GetState(id))).ConfigureAwait(false);
            var toTurnOn = new List<string>();
            for (int i = 0; i < ids.Count; i++)
            {
                if (!states[i].Ok || states[i].Value is not { } json) continue;
                if (IsEntityOff(json)) toTurnOn.Add(ids[i]);
            }

            if (toTurnOn.Count == 0) return;

            // Restore each light's last known brightness explicitly (some strip controllers default to 100% on bare turn_on).
            var turnedOn = new List<string>();
            foreach (var id in toTurnOn)
            {
                var body = _lastBrightness.TryGetValue(id, out var bri)
                    ? JsonSerializer.Serialize(new { entity_id = id, brightness = bri })
                    : HaCommands.TurnOn(id).Body;
                var res = await _ha.Post("/api/services/light/turn_on", body).ConfigureAwait(false);
                if (res.Ok)
                {
                    _ownedOn.Add(id);
                    turnedOn.Add(id);
                }
                else
                {
                    Log.Info($"musicLights: turn_on {id} failed ({res.Problem})");
                }
            }
            if (turnedOn.Count > 0)
            {
                Log.Info($"musicLights: turned on {string.Join(", ", turnedOn)}");
                _kickLights();
            }
        }
        catch (Exception ex)
        {
            Log.Error("musicLights: turn_on error", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task TurnOffOwnedAsync()
    {
        if (_disposed) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed || _musicPlaying) return;
            _sessionChecked = false;
            if (_ownedOn.Count == 0) return;

            var ids = _ownedOn.ToList();
            _ownedOn.Clear();

            // Snapshot each light's current brightness before turning it off so we can restore it next time.
            var preStates = await Task.WhenAll(ids.Select(id => _ha.GetState(id))).ConfigureAwait(false);
            for (int i = 0; i < ids.Count; i++)
            {
                if (preStates[i].Ok && preStates[i].Value is { } json && TryGetBrightness(json) is { } bri)
                    _lastBrightness[ids[i]] = bri;
            }

            var (path, body) = HaCommands.TurnOff(string.Join(',', ids));
            var res = await _ha.Post(path, body).ConfigureAwait(false);
            if (res.Ok)
            {
                Log.Info($"musicLights: turned off {string.Join(", ", ids)}");
                _kickLights();
            }
            else
            {
                Log.Info($"musicLights: turn_off failed ({res.Problem})");
            }
        }
        catch (Exception ex)
        {
            Log.Error("musicLights: turn_off error", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static int? TryGetBrightness(string stateJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(stateJson);
            if (doc.RootElement.TryGetProperty("attributes", out var attrs)
                && attrs.TryGetProperty("brightness", out var b)
                && b.TryGetInt32(out var val)
                && val is >= 1 and <= 255)
                return val;
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsEntityOff(string stateJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(stateJson);
            return doc.RootElement.TryGetProperty("state", out var s)
                && s.ValueKind == JsonValueKind.String
                && string.Equals(s.GetString(), "off", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _offTimer.Dispose();
        _gate.Dispose();
    }
}
