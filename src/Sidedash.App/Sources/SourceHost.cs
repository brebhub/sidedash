using Sidedash.App.Forms;
using Sidedash.Core.Lights;
using Sidedash.Core.Storage;

namespace Sidedash.App.Sources;

/// <summary>Creates and owns every data source, wires their commands, and runs the midnight refresh.</summary>
internal sealed class SourceHost : IDisposable
{
    private static readonly HttpClient Http = CreateHttp();

    private readonly TrayHost _host;
    private readonly string _dataDir;
    private readonly SourceEnv _env;
    private readonly List<IDisposable> _owned = [];
    private readonly ComingUpSource _comingUp;
    private readonly Poller<string> _earnings;
    private readonly Poller<Sidedash.Core.Weather.WeatherCard> _weather;
    private readonly LightsSource _lights;
    private readonly RemindersSource _reminders;
    private readonly TodayPushSource _push;
    private readonly System.Threading.Timer _midnight;
    private readonly System.Threading.Timer _recompose;
    private SidedashConfig _config;

    public SourceHost(TrayHost host, string dataDir, SidedashConfig config)
    {
        _host = host;
        _dataDir = dataDir;
        _config = config;
        _env = new SourceEnv(host.Bridge, () => _config, new SecretStore(dataDir), dataDir, Http, TimeProvider.System);

        _weather = WeatherSource.Create(_env);
        var weather = _weather;
        _earnings = EarningsSource.Create(_env);
        _comingUp = new ComingUpSource(_env);
        host.Router.Register("comingUp.done", a =>
        {
            if (a.ValueKind == System.Text.Json.JsonValueKind.Object && a.TryGetProperty("id", out var id) &&
                id.ValueKind == System.Text.Json.JsonValueKind.String && id.GetString() is { Length: > 0 and <= 200 } s)
                _comingUp.MarkDone(s);
        });
        var pcSource = new PcSource(_env);
        var pc = pcSource.Poller;
        Ha = new HaClient(Http, HaBase(config), () => _env.Secrets.Get("haToken"));
        _lights = new LightsSource(_env, Ha);
        _reminders = new RemindersSource(_env, Ha, _comingUp.Poller.Kick);
        _comingUp.Reminders = () => _reminders.Items;
        _push = new TodayPushSource(_env, Ha, _comingUp, _reminders);
        _lights.Register(host.Router);
        var media = new MediaSource(host.Bridge, TimeProvider.System);
        media.Register(host.Router);
        var musicVideo = new MusicVideoSource(host.Bridge);
        var musicLights = new MusicLightsSource(_env, Ha, _lights.Poller.Kick);
        media.Changed += musicVideo.OnMediaChanged;
        media.Changed += musicLights.OnMediaChanged;
        var spectrum = new SpectrumSource(host.Bridge);
        var shortcuts = new ShortcutsSource(_env, Ha, host.OpenSettings);
        shortcuts.Register(host.Router);
        var deck = new DeckSource(_env, Ha, _lights.Poller.Kick);
        deck.Register(host.Router);
        var t3Sessions = new T3SessionsSource(_env, host.FocusAppByProcessName);
        t3Sessions.Register(host.Router);
        var teleprompter = new TeleprompterSource(_env, Ha, _lights.Poller.Kick);
        teleprompter.Register(host.Router);
        _owned.AddRange([weather, _earnings, _comingUp.Poller, t3Sessions.Poller, teleprompter.Poller, pc, pcSource, _lights.Poller, media, musicVideo, musicLights, spectrum, shortcuts, deck.Poller, _reminders, _push]);
        host.SettingsRequested += ShowSettings;
        host.DatesRequested += ShowDates;
        _ = media.Start();
        spectrum.Start();
        shortcuts.Start();
        deck.Poller.Start();
        t3Sessions.Poller.Start();
        teleprompter.Poller.Start();

        weather.Start();
        _earnings.Start();
        _comingUp.Poller.Start();
        pc.Start();
        _lights.Poller.Start();
        _reminders.Start();
        _push.Start();

        _midnight = new System.Threading.Timer(_ => OnMidnight());
        ScheduleMidnight();
        // Countdowns and "already started" filtering age with the clock: recompose from the cached feed (no network) every 10 minutes.
        _recompose = new System.Threading.Timer(_ => _comingUp.Poller.Kick(), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));
    }

    public SidedashConfig Config => _config;

    // ---- dialogs ---------------------------------------------------------------------------

    private Form? _dialog;

    private void ShowSettings()
    {
        if (FocusOpenDialog()) return;
        Log.Info("settings dialog opening");
        using var form = new SettingsForm(_dataDir, _config, _env.Secrets, Http);
        Dark.CenterOn(form, _host.DashScreen);
        _dialog = form;
        try { form.ShowDialog(); }
        finally { _dialog = null; }

        if (form.Saved is not { } saved) return;
        _config = saved;
        Log.Info($"settings saved (token changed: {form.TokenChanged}, canvas changed: {form.CanvasChanged})");
        _lights.Reload(); // a new token or scene list shows right away
        if (form.CanvasChanged) _comingUp.InvalidateFeed();
        _comingUp.Poller.Kick();
    }

    private void ShowDates()
    {
        if (FocusOpenDialog()) return;
        Log.Info("dates dialog opening");
        using var form = new DatesForm(_dataDir);
        Dark.CenterOn(form, _host.DashScreen);
        _dialog = form;
        try { form.ShowDialog(); }
        finally { _dialog = null; }

        if (form.Saved) _comingUp.Poller.Kick(); // recompose Coming up from the new dates
    }

    /// <summary>One dialog at a time: a second request just brings the open one forward.</summary>
    private bool FocusOpenDialog()
    {
        if (_dialog is not { IsDisposed: false } d) return false;
        d.Activate();
        return true;
    }

    /// <summary>The Home Assistant client (the token is read from the secret store on every call).</summary>
    public HaClient Ha { get; }

    private void OnMidnight()
    {
        Log.Info("midnight refresh");
        _comingUp.Poller.Kick();
        _earnings.Kick();
        _weather.Kick();
        ScheduleMidnight();
    }

    /// <summary>One-shot timer re-armed after every fire: the next local midnight (+5 s) in the configured zone, DST-correct.</summary>
    private void ScheduleMidnight() =>
        _midnight.Change(Sidedash.Core.Common.Midnight.Until(TimeProvider.System.GetUtcNow(), _env.Tz), Timeout.InfiniteTimeSpan);

    /// <summary>The configured Home Assistant address, or the default when it is not a valid http(s) URL.</summary>
    private static Uri HaBase(SidedashConfig c)
    {
        if (ConfigStore.IsHttpUrl(c.HaBaseUrl)) return new Uri(c.HaBaseUrl);
        Log.Info("haBaseUrl in config.json is not a valid http(s) address, using the default");
        return new Uri(new SidedashConfig().HaBaseUrl);
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Sidedash/1.0");
        return http;
    }

    public void Dispose()
    {
        _host.SettingsRequested -= ShowSettings;
        _host.DatesRequested -= ShowDates;
        _midnight.Dispose();
        _recompose.Dispose();
        foreach (var o in _owned) o.Dispose();
    }
}
