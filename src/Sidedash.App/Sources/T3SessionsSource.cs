using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sidedash.Core.Common;
using Sidedash.Core.Storage;

namespace Sidedash.App.Sources;

/// <summary>
/// Optional live T3 Code session switcher backed by a local HTTP bridge
/// (<see cref="SidedashConfig.T3SessionsUrl"/>). Stays dormant (preserving the Coming Up card)
/// when <see cref="SidedashConfig.T3SessionsUrl"/> is empty.
/// Opens clicked threads via <c>t3code://threads/&lt;envId&gt;/&lt;threadId&gt;</c> plus foreground handoff,
/// or routes remote-machine clicks to <see cref="SidedashConfig.T3OpenUrl"/>.
/// </summary>
internal sealed class T3SessionsSource
{
    private readonly SourceEnv _env;
    private readonly Func<string, bool> _focusApp;
    public Poller<object> Poller { get; }

    public T3SessionsSource(SourceEnv env, Func<string, bool> focusApp)
    {
        _env = env;
        _focusApp = focusApp;
        Poller = new Poller<object>(
            "t3Sessions",
            TimeSpan.FromSeconds(4),
            FetchAsync,
            env.Bridge,
            env.Time);
    }

    public void Register(CommandRouter router)
    {
        router.Register("t3.open", async args => await OpenThreadAsync(args));
        router.Register("t3.refresh", _ => Poller.Kick());
    }

    private async Task<object> FetchAsync(CancellationToken ct)
    {
        var url = _env.Config().T3SessionsUrl;
        if (string.IsNullOrWhiteSpace(url) || !ConfigStore.IsHttpUrl(url))
            return new { enabled = false, items = Array.Empty<object>(), counts = new { needsYou = 0, working = 0, ready = 0, total = 0 } };

        var raw = await _env.Http.GetStringAsync(url.Trim(), ct);
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }

    private async Task OpenThreadAsync(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return;
        var cfg = _env.Config();
        var tid = args.TryGetProperty("threadId", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var envId = args.TryGetProperty("envId", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var project = args.TryGetProperty("project", out var pProp) && pProp.ValueKind == JsonValueKind.String ? pProp.GetString() : null;
        var target = args.TryGetProperty("target", out var tgtProp) && tgtProp.ValueKind == JsonValueKind.String ? tgtProp.GetString() : "pc";
        if (string.IsNullOrWhiteSpace(tid)) return;
        if (string.IsNullOrWhiteSpace(envId)) envId = cfg.T3DefaultEnvId;

        if (string.Equals(target, "mac", StringComparison.OrdinalIgnoreCase))
        {
            await OpenRemoteAsync(cfg, tid, envId ?? "", project ?? "");
            return;
        }

        if (string.IsNullOrWhiteSpace(envId))
        {
            Log.Info("t3.open skipped: no envId provided and T3DefaultEnvId is empty");
            return;
        }

        var deepLink = $"t3code://threads/{Uri.EscapeDataString(envId)}/{Uri.EscapeDataString(tid)}";

        var focusedBefore = false;
        try { focusedBefore = _focusApp("T3 Code"); }
        catch (Exception ex) { Log.Error("t3.open focus failed", ex); }

        var launched = false;
        try
        {
            var exe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "t3code", "T3 Code (Nightly).exe");
            if (File.Exists(exe))
            {
                using var p = Process.Start(new ProcessStartInfo(exe, $"\"{deepLink}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                launched = p is not null;
            }
            else
            {
                using var p = Process.Start(new ProcessStartInfo(deepLink) { UseShellExecute = true });
                launched = p is not null;
            }
            Log.Info($"t3.open native {deepLink} project='{project}' launched={launched} focusedBefore={focusedBefore}");
        }
        catch (Exception ex)
        {
            Log.Error("t3.open deep link failed", ex);
        }

        if (!string.IsNullOrWhiteSpace(cfg.T3SidebarNavigateUrl) && ConfigStore.IsHttpUrl(cfg.T3SidebarNavigateUrl))
            _ = NotifySidebarProjectAsync(cfg.T3SidebarNavigateUrl.Trim(), tid, envId, project ?? "");

        await Task.Delay(180);
        try { _focusApp("T3 Code"); }
        catch (Exception ex) { Log.Error("t3.open post-focus failed", ex); }
    }

    private async Task OpenRemoteAsync(SidedashConfig cfg, string tid, string envId, string project)
    {
        if (string.IsNullOrWhiteSpace(cfg.T3OpenUrl) || !ConfigStore.IsHttpUrl(cfg.T3OpenUrl))
        {
            Log.Info("t3.open remote skipped: T3OpenUrl is not configured");
            return;
        }

        try
        {
            var payload = JsonSerializer.Serialize(new { threadId = tid, envId, project, target = "mac" });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _env.Http.PostAsync(cfg.T3OpenUrl.Trim(), content);
            var body = await resp.Content.ReadAsStringAsync();
            Log.Info($"t3.open remote {tid} env={envId} project='{project}' -> {(int)resp.StatusCode} {body}");
        }
        catch (Exception ex)
        {
            Log.Error("t3.open remote failed", ex);
        }
    }

    private async Task NotifySidebarProjectAsync(string navigateUrl, string tid, string envId, string project)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new { threadId = tid, envId, project, focusProjectOnly = true });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _env.Http.PostAsync(navigateUrl, content);
            Log.Info($"t3.open sidebar-project '{project}' -> {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            Log.Info($"t3.open sidebar-project notify skipped: {ex.Message}");
        }
    }
}
