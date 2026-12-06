using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Sidedash.Core.Common;

namespace Sidedash.App;

/// <summary>
/// The page ⇄ C# channel. Posts card messages to the page and raises page commands.
/// Keeps the last message per card and re-posts them all when the page says <c>page.ready</c>.
/// </summary>
internal sealed class Bridge
{
    private static readonly JsonElement EmptyArgs = ParseClone("{}");
    private const string Origin = "https://" + DashWindow.HostName + "/";

    private readonly SynchronizationContext _ui;
    private readonly Dictionary<string, string> _last = new(StringComparer.Ordinal);
    private CoreWebView2? _core;

    /// <summary>Page command: name and args (an empty object when the page sent none).</summary>
    public event Action<string, JsonElement>? Command;

    /// <summary>Create on the UI thread; <see cref="Post"/> may then be called from any thread.</summary>
    public Bridge()
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Bridge must be created on the UI thread");
    }

    /// <summary>Detaches from the current WebView2 core safely (even if already disposed).</summary>
    public void Detach()
    {
        if (_core is not null)
        {
            try { _core.WebMessageReceived -= OnWebMessage; }
            catch (Exception) { }
            _core = null;
        }
    }

    /// <summary>Binds to a (new) WebView2 core, e.g. after the window was rebuilt.</summary>
    public void Attach(CoreWebView2 core)
    {
        Detach();
        _core = core;
        _core.WebMessageReceived += OnWebMessage;
    }

    public void Post(CardMessage m)
    {
        var json = CardMessage.Serialize(m);
        if (SynchronizationContext.Current == _ui) Send(m.Card, json);
        else _ui.Post(_ => Send(m.Card, json), null);
    }

    /// <summary>Posts a high-frequency transient JSON message (e.g. audio spectrum) without caching it in <see cref="_last"/>.</summary>
    public void PostRaw(string json)
    {
        if (SynchronizationContext.Current == _ui) TryPost(json);
        else _ui.Post(_ => TryPost(json), null);
    }

    private void Send(string card, string json)
    {
        _last[card] = json;
        TryPost(json);
    }

    private void TryPost(string json)
    {
        var core = _core;
        if (core is null) return;
        try { core.PostWebMessageAsJson(json); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Log.Error("bridge: post failed; detaching disposed core", ex);
            Detach();
        }
    }

    private static JsonElement ParseClone(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) return;

        string cmd;
        JsonElement args;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("cmd", out var c) || c.ValueKind != JsonValueKind.String) return;
            cmd = c.GetString()!;
            args = root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object ? a.Clone() : EmptyArgs;
        }
        catch (JsonException)
        {
            Log.Error("bridge: page sent malformed JSON");
            return;
        }

        if (cmd == "page.ready")
            foreach (var json in _last.Values) TryPost(json);

        Command?.Invoke(cmd, args);
    }
}
