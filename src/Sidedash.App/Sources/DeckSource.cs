using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sidedash.App.Controls;
using Sidedash.Core.Common;
using Sidedash.Core.Lights;
using Sidedash.Core.Shortcuts;
using Sidedash.Core.Storage;

namespace Sidedash.App.Sources;

/// <summary>
/// Powers the 2-page Emulated Stream Deck (top-right card: Page 1 Core + Page 2 Utilities + $ Flip to Earnings).
/// Reads local CoreAudio playback state natively, optionally polls an external local bridge
/// (<see cref="SidedashConfig.DeckBridgeBaseUrl"/> + <c>/api/deck-state</c>), and dispatches actions
/// locally (QuickRec hotkey, CoreAudio switcher, Home Assistant rituals, self-reload) or via <c>/api/deck-action</c>.
/// </summary>
internal sealed class DeckSource
{
    private readonly SourceEnv _env;
    private readonly HaClient _ha;
    private readonly Action _kickLights;
    public Poller<object> Poller { get; }

    public DeckSource(SourceEnv env, HaClient ha, Action kickLights)
    {
        _env = env;
        _ha = ha;
        _kickLights = kickLights;
        Poller = new Poller<object>(
            "deck",
            TimeSpan.FromSeconds(6),
            FetchAsync,
            env.Bridge,
            env.Time);
    }

    public void Register(CommandRouter router)
    {
        router.Register("deck.refresh", _ => Poller.Kick());
        router.Register("deck.action", async args => await RunActionAsync(args));
    }

    private async Task<object> FetchAsync(CancellationToken ct)
    {
        var cfg = _env.Config();
        var audio = AudioOutputSwitcher.GetState(cfg);
        JsonElement bridge = default;
        var hasBridge = false;

        var bridgeBase = NormalizeBaseUrl(cfg.DeckBridgeBaseUrl);
        if (bridgeBase is not null)
        {
            try
            {
                var raw = await _env.Http.GetStringAsync(bridgeBase + "/api/deck-state", ct);
                using var doc = JsonDocument.Parse(raw);
                bridge = doc.RootElement.Clone();
                hasBridge = true;
            }
            catch (Exception ex)
            {
                Log.Info($"deck.state bridge skipped: {ex.Message}");
            }
        }

        return new
        {
            defaultDeckView = cfg.DeckDefaultView,
            bridgeConfigured = bridgeBase is not null,
            bridge = hasBridge ? (object)bridge : new { },
            audio = new
            {
                label = audio.ShortLabel,
                isHeadset = audio.IsHeadset,
            },
        };
    }

    private async Task RunActionAsync(JsonElement args)
    {
        var id = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("id", out var p) && p.ValueKind == JsonValueKind.String
            ? (p.GetString() ?? "").Trim()
            : "";
        if (string.IsNullOrEmpty(id)) return;

        Log.Info($"deck.action start: {id}");
        var cfg = _env.Config();
        string toast;
        bool ok = true;

        try
        {
            switch (id)
            {
                case "quickrec":
                    if (!string.IsNullOrWhiteSpace(cfg.QuickRecHotkey) && Hotkey.TryParse(cfg.QuickRecHotkey, out var qrKey))
                    {
                        KeySender.Send(qrKey);
                        toast = $"QuickRec triggered ({cfg.QuickRecHotkey})";
                    }
                    else
                    {
                        ok = false;
                        toast = "Configure QuickRecHotkey in config.json";
                    }
                    break;

                case "headset":
                    var st = AudioOutputSwitcher.Toggle(cfg);
                    toast = $"Audio -> {st.ShortLabel}";
                    break;

                case "bedtime":
                    if (!string.IsNullOrWhiteSpace(cfg.DeckBedtimeScript))
                    {
                        var scriptName = cfg.DeckBedtimeScript.Trim().Replace("script.", "", StringComparison.OrdinalIgnoreCase);
                        var haOff = await _ha.Call(($"/api/services/script/{scriptName}", "{}"));
                        _kickLights();
                        var bedMsg = NormalizeBaseUrl(cfg.DeckBridgeBaseUrl) is not null
                            ? await CallBridgeActionAsync(cfg, "bedtime_local")
                            : null;
                        ok = haOff.Ok;
                        toast = haOff.Ok
                            ? (string.IsNullOrEmpty(bedMsg) ? "Bedtime routine complete" : $"Bedtime: {bedMsg}")
                            : $"Bedtime failed ({haOff.Problem})";
                    }
                    else if (NormalizeBaseUrl(cfg.DeckBridgeBaseUrl) is not null)
                    {
                        toast = await CallBridgeActionAsync(cfg, "bedtime_local");
                    }
                    else
                    {
                        ok = false;
                        toast = "Set DeckBedtimeScript in config.json";
                    }
                    break;

                case "all_lights_on":
                    if (!string.IsNullOrWhiteSpace(cfg.DeckAllLightsOnScript))
                    {
                        var scriptName = cfg.DeckAllLightsOnScript.Trim().Replace("script.", "", StringComparison.OrdinalIgnoreCase);
                        var haOn = await _ha.Call(($"/api/services/script/{scriptName}", "{}"));
                        _kickLights();
                        ok = haOn.Ok;
                        toast = haOn.Ok ? "All lights ON" : $"Lights ON failed ({haOn.Problem})";
                    }
                    else
                    {
                        ok = false;
                        toast = "Set DeckAllLightsOnScript in config.json";
                    }
                    break;

                case "ambient_scene":
                    if (!string.IsNullOrWhiteSpace(cfg.DeckSceneToggleEntity))
                    {
                        var entity = cfg.DeckSceneToggleEntity.Trim();
                        var domain = entity.Contains('.') ? entity[..entity.IndexOf('.')] : "scene";
                        var body = JsonSerializer.Serialize(new { entity_id = entity });
                        var res = await _ha.Call(($"/api/services/{domain}/turn_on", body));
                        _kickLights();
                        ok = res.Ok;
                        toast = res.Ok ? "Ambient scene ON" : $"Scene failed ({res.Problem})";
                    }
                    else
                    {
                        ok = false;
                        toast = "Set DeckSceneToggleEntity in config.json";
                    }
                    break;

                case "reload_dash":
                    toast = "Reloading SideDash...";
                    PostToast(id, true, toast);
                    await Task.Delay(180);
                    RestartSelf();
                    return;

                default:
                    if (NormalizeBaseUrl(cfg.DeckBridgeBaseUrl) is null)
                    {
                        ok = false;
                        toast = "Set DeckBridgeBaseUrl for bridge tiles";
                    }
                    else
                    {
                        toast = await CallBridgeActionAsync(cfg, id);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            ok = false;
            toast = $"{id}: {ex.Message}";
            Log.Error($"deck.action {id} failed", ex);
        }

        PostToast(id, ok, toast);
        Poller.Kick();
    }

    private async Task<string> CallBridgeActionAsync(SidedashConfig cfg, string id)
    {
        var bridgeBase = NormalizeBaseUrl(cfg.DeckBridgeBaseUrl);
        if (bridgeBase is null) return "Bridge not configured";

        var payload = JsonSerializer.Serialize(new { id });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await _env.Http.PostAsync(bridgeBase + "/api/deck-action", content);
        var body = await resp.Content.ReadAsStringAsync();
        Log.Info($"deck.bridge {id} -> {(int)resp.StatusCode} {body}");
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                return m.GetString() ?? "Done";
        }
        catch { }
        return resp.IsSuccessStatusCode ? "Done" : $"Bridge {(int)resp.StatusCode}";
    }

    private static string? NormalizeBaseUrl(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && ConfigStore.IsHttpUrl(raw)
            ? raw.Trim().TrimEnd('/')
            : null;

    private void PostToast(string id, bool ok, string message)
    {
        _env.Bridge.Post(new CardMessage("deckToast", new { id, ok, message }, _env.Time.GetUtcNow(), false, null));
    }

    private static void RestartSelf()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                // Spawn delayed relauncher so the single-instance mutex releases cleanly
                var ps = $"Start-Sleep -Milliseconds 650; Start-Process -FilePath '{exe.Replace("'", "''")}'";
                Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{ps}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
            System.Windows.Forms.Application.Exit();
        }
        catch (Exception ex)
        {
            Log.Error("deck.reload failed", ex);
        }
    }
}
