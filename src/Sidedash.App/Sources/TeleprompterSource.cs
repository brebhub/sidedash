using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sidedash.Core.Common;
using Sidedash.Core.Lights;
using Sidedash.Core.Storage;

namespace Sidedash.App.Sources;

/// <summary>
/// Optional Teleprompter menu overlay (filterable scripts per project/channel, 1-click floating HUD launch/close)
/// and Recording Mode (configured room light zones -> recording blue + optional quiet-room hook).
/// Stays dormant until <see cref="SidedashConfig.TeleprompterBaseUrl"/> is configured.
/// </summary>
internal sealed class TeleprompterSource
{
    private readonly SourceEnv _env;
    private readonly HaClient _ha;
    private readonly Action _kickLights;
    private readonly Lock _gate = new();
    private bool _recording;
    private bool _quietHookActive;
    private bool _quietPref = true;

    public Poller<object> Poller { get; }

    public TeleprompterSource(SourceEnv env, HaClient ha, Action kickLights)
    {
        _env = env;
        _ha = ha;
        _kickLights = kickLights;
        Poller = new Poller<object>(
            "teleprompter",
            TimeSpan.FromSeconds(8),
            FetchAsync,
            env.Bridge,
            env.Time);
    }

    public void Register(CommandRouter router)
    {
        router.Register("teleprompter.refresh", _ => Poller.Kick());
        router.Register("teleprompter.launch", async args => await LaunchAsync(args));
        router.Register("teleprompter.close", async _ => await CloseHudAsync());
        router.Register("record.toggle", async args => await ToggleRecordingAsync(args));
    }

    private async Task<object> FetchAsync(CancellationToken ct)
    {
        var baseUrl = NormalizeBaseUrl(_env.Config().TeleprompterBaseUrl);
        bool rec, qPref;
        lock (_gate) { rec = _recording; qPref = _quietPref; }

        if (baseUrl is null)
        {
            return new
            {
                enabled = false,
                editions = Array.Empty<object>(),
                activeId = "",
                widgetRunning = false,
                recording = rec,
                quietAc = qPref,
            };
        }

        var raw = await _env.Http.GetStringAsync(baseUrl + "/api/editions", ct);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        var editions = new List<object>();
        if (root.TryGetProperty("all", out var allArr) && allArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in allArr.EnumerateArray())
            {
                editions.Add(new
                {
                    id = Str(e, "id"),
                    title = Str(e, "title"),
                    edition = Str(e, "edition"),
                    project = Str(e, "project"),
                    relevance = Str(e, "relevance"),
                    wordCount = Int(e, "wordCount"),
                    estSeconds = Int(e, "estSeconds"),
                    wpm = Int(e, "wpm"),
                    notes = Str(e, "notes"),
                    preview = Str(e, "preview"),
                    updatedCt = Str(e, "updatedCt"),
                });
            }
        }

        var activeId = root.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.Object
            ? Str(act, "editionId")
            : "";
        var widgetRunning = root.TryGetProperty("widgetRunning", out var wr) && wr.ValueKind == JsonValueKind.True;

        return new
        {
            enabled = true,
            editions,
            activeId,
            widgetRunning,
            recording = rec,
            quietAc = qPref,
        };
    }

    private async Task LaunchAsync(JsonElement args)
    {
        var baseUrl = NormalizeBaseUrl(_env.Config().TeleprompterBaseUrl);
        var id = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("editionId", out var e) && e.ValueKind == JsonValueKind.String
            ? e.GetString()
            : null;
        if (baseUrl is null || string.IsNullOrWhiteSpace(id)) return;
        try
        {
            var payload = JsonSerializer.Serialize(new { editionId = id });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _env.Http.PostAsync(baseUrl + "/api/launch", content);
            Log.Info($"teleprompter.launch {id} -> {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            Log.Error("teleprompter.launch failed", ex);
        }
        Poller.Kick();
    }

    private async Task CloseHudAsync()
    {
        var baseUrl = NormalizeBaseUrl(_env.Config().TeleprompterBaseUrl);
        if (baseUrl is null) return;
        try
        {
            using var content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var resp = await _env.Http.PostAsync(baseUrl + "/api/widget/close", content);
            Log.Info($"teleprompter.close -> {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            Log.Error("teleprompter.close failed", ex);
        }
        Poller.Kick();
    }

    private async Task ToggleRecordingAsync(JsonElement args)
    {
        bool quietAc = _quietPref;
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("quietAc", out var qa) &&
            (qa.ValueKind == JsonValueKind.True || qa.ValueKind == JsonValueKind.False))
        {
            quietAc = qa.GetBoolean();
        }

        bool turningOn;
        bool shouldRestoreHook;
        lock (_gate)
        {
            _quietPref = quietAc;
            turningOn = !_recording;
            _recording = turningOn;
            shouldRestoreHook = !turningOn && _quietHookActive;
            if (!turningOn) _quietHookActive = false;
        }
        Poller.Kick();

        var cfg = _env.Config();
        if (turningOn)
        {
            Log.Info($"record.toggle ON (quietAc={quietAc})");
            if (!string.IsNullOrWhiteSpace(cfg.RecordSceneOffEntity))
            {
                var entity = cfg.RecordSceneOffEntity.Trim();
                var domain = entity.Contains('.') ? entity[..entity.IndexOf('.')] : "input_boolean";
                var body = JsonSerializer.Serialize(new { entity_id = entity });
                _ = await _ha.Call(($"/api/services/{domain}/turn_off", body));
            }

            if (cfg.RecordLightZones is { Count: > 0 })
            {
                var entities = cfg.LightTargets
                    .Where(t => cfg.RecordLightZones.Any(lbl => string.Equals(t.Label, lbl, StringComparison.OrdinalIgnoreCase)))
                    .SelectMany(t => t.EntityIds())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (entities.Length > 0)
                {
                    var joined = string.Join(",", entities);
                    var r = await _ha.Call(HaCommands.TurnOn(joined, rgb: (0, 45, 255), brightnessPct: 85));
                    Log.Info($"record.toggle blue ({entities.Length} lights) ok={r.Ok} {(r.Ok ? "" : r.Problem)}");
                    _kickLights();
                }
            }

            if (quietAc && !string.IsNullOrWhiteSpace(cfg.RecordHookExecutable))
            {
                var hookOk = await RunHookAsync(cfg.RecordHookExecutable, cfg.RecordHookQuietArgs);
                if (hookOk) lock (_gate) _quietHookActive = true;
            }
        }
        else
        {
            Log.Info($"record.toggle OFF (restoreHook={shouldRestoreHook})");
            if (shouldRestoreHook && !string.IsNullOrWhiteSpace(cfg.RecordHookExecutable))
            {
                await RunHookAsync(cfg.RecordHookExecutable, cfg.RecordHookRestoreArgs);
            }
        }
        Poller.Kick();
    }

    private static async Task<bool> RunHookAsync(string executable, string arguments)
    {
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) return false;
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo(executable, arguments ?? "")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };
            p.Start();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await p.WaitForExitAsync(cts.Token);
            var stdout = (await p.StandardOutput.ReadToEndAsync()).Trim();
            Log.Info($"record.hook exit={p.ExitCode} {stdout}");
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Info($"record.hook skipped: {ex.Message}");
            return false;
        }
    }

    private static string? NormalizeBaseUrl(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && ConfigStore.IsHttpUrl(raw)
            ? raw.Trim().TrimEnd('/')
            : null;

    private static string Str(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    private static int Int(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
}
