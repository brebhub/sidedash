using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Sidedash.App;

internal sealed record HostOptions(string DataDir, string WebDir, string MonitorName, bool AllowWorkerW);

/// <summary>
/// Owns the app's lifetime: tray icon and menu, the dash window, the bridge, the focus guard,
/// and re-placing the window when displays change or Explorer restarts.
/// </summary>
internal sealed class TrayHost : ApplicationContext
{
    private const string WallpaperEngineWarning = "Wallpaper Engine is running: keep it off the side monitor";

    private readonly HostOptions _opt;
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _startWithWindows;
    private readonly ToolStripMenuItem _wallpaperEngine;
    private readonly ToolStripSeparator _wallpaperEngineSeparator;
    private readonly System.Windows.Forms.Timer _displayDebounce;
    private readonly System.Windows.Forms.Timer _recreate;
    private readonly ShellWatcher _shell;
    private readonly FocusGuard _guard;
    private readonly InputForwarder _input;
    private readonly System.Windows.Forms.Timer _clickCheck;
    private DashWindow? _dash;
    private bool _exiting;
    private long _lastClickTick = long.MinValue / 2;
    private int _relocateGeneration;
    private static readonly TimeSpan RebuildEvery = TimeSpan.FromMinutes(1);
    private DateTime _lastRebuild = DateTime.MinValue;
    private bool _rebuildPending;
    private readonly object _wheelGate = new();
    private double _wheelX;
    private double _wheelY;
    private int _wheelDx;
    private int _wheelDy;
    private bool _wheelPending;

    public Bridge Bridge { get; }
    public CommandRouter Router { get; } = new();

    public bool FocusAppByProcessName(string processPrefix)
    {
        _clickCheck.Stop();
        return _guard.FocusAppByProcessName(processPrefix);
    }

    /// <summary>Tray "Settings…": raised on the UI thread.</summary>
    public event Action? SettingsRequested;

    /// <summary>Tray "Edit dates…" and the page's <c>dates.open</c>: raised on the UI thread.</summary>
    public event Action? DatesRequested;

    public TrayHost(HostOptions opt)
    {
        _opt = opt;
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("TrayHost must be created on the UI thread");
        Bridge = new Bridge();
        Func<IntPtr> dashHandle = () => _dash is { IsHandleCreated: true } d ? d.Handle : IntPtr.Zero;
        _guard = new FocusGuard(dashHandle);
        _input = new InputForwarder();
        _clickCheck = new System.Windows.Forms.Timer { Interval = 250 };
        _clickCheck.Tick += (_, _) => { _clickCheck.Stop(); _guard.RestoreIfStolen(_lastClickTick); };
        // Raised on the forwarder's thread. Chromium handles the click asynchronously; check the foreground once it has.
        _input.Clicked += tick => _ui.Post(_ =>
        {
            _lastClickTick = tick;
            _clickCheck.Stop();
            _clickCheck.Start();
        }, null);
        _input.Wheel += OnHookWheel;

        Router.Register("page.ready", args => Log.Info($"page ready {args.GetRawText()}"));
        Router.Register("dates.open", _ => OpenDates());
        Bridge.Command += OnPageCommand;

        _wallpaperEngine = new ToolStripMenuItem(WallpaperEngineWarning) { Enabled = false };
        _wallpaperEngineSeparator = new ToolStripSeparator();
        _startWithWindows = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup());
        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
        [
            _wallpaperEngine,
            _wallpaperEngineSeparator,
            new ToolStripMenuItem("Show", null, (_, _) => ShowDash()),
            new ToolStripMenuItem("Reload", null, (_, _) => _dash?.Reload()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Settings…", null, (_, _) => OpenSettings()),
            new ToolStripMenuItem("Edit dates…", null, (_, _) => OpenDates()),
            new ToolStripMenuItem("Sign in to YouTube…", null, (_, _) => _dash?.OpenYouTubeSignIn()),
            new ToolStripMenuItem("Open data folder", null, (_, _) => OpenDataFolder()),
            new ToolStripSeparator(),
            _startWithWindows,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => ExitThread()),
        ]);
        _menu.Opening += (_, _) => RefreshMenu();
        RefreshMenu();

        _icon = MakeIcon();
        _tray = new NotifyIcon { Icon = _icon, Text = "Sidedash", ContextMenuStrip = _menu, Visible = true };

        _displayDebounce = new System.Windows.Forms.Timer { Interval = 750 };
        _displayDebounce.Tick += (_, _) => { _displayDebounce.Stop(); Relocate("display settings changed"); };
        _recreate = new System.Windows.Forms.Timer { Interval = 2000 };
        _recreate.Tick += (_, _) => { _recreate.Stop(); CreateDash(); };

        _shell = new ShellWatcher(() => OnShellRestarted());
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        CreateDash();
    }

    // ---- window lifetime -------------------------------------------------------------------

    private void CreateDash()
    {
        if (_exiting) return;
        if (Native.FindWindow("Progman", null) == IntPtr.Zero)
        {
            Log.Info("desktop not ready yet, retrying");
            _recreate.Start();
            return;
        }

        var dash = new DashWindow(_opt.WebDir, Path.Combine(_opt.DataDir, "WebView2"), _opt.AllowWorkerW);
        dash.CoreReady += Bridge.Attach;
        dash.WebFocused += () =>
        {
            var tick = Environment.TickCount64 - 500;
            _ui.Post(_ => _guard.RestoreIfStolen(tick), null);
        };
        dash.AttachRetryDue += () => Relocate("desktop layer retry");
        dash.BrowserFailed += () => _ui.Post(_ => OnBrowserFailed(dash), null);
        dash.HandleDestroyed += (_, _) => OnDashHandleDestroyed(dash);
        _dash = dash;
        _ = dash.Handle;
        _ = dash.InitializeAsync();
        Relocate("start");
    }

    /// <summary>The WorkerW dies with Explorer and takes our window with it: rebuild once the desktop is back.</summary>
    private void OnDashHandleDestroyed(DashWindow dash)
    {
        if (_exiting || dash.RecreatingHandle || !ReferenceEquals(dash, _dash)) return;
        Log.Info("dash window was destroyed (Explorer restart?), rebuilding");
        _input.Suspend();
        Bridge.Detach();
        _dash = null;
        _ui.Post(_ => { dash.Dispose(); _recreate.Start(); }, null);
    }

    /// <summary>
    /// The WebView2 browser process died. Dispose the dash and build a new one through <see cref="CreateDash"/>, at most once a
    /// minute (a browser that dies on start must not spin). A request inside the window is deferred, not dropped.
    /// </summary>
    private void OnBrowserFailed(DashWindow dash)
    {
        if (_exiting || !ReferenceEquals(dash, _dash)) return;
        var wait = _lastRebuild + RebuildEvery - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            if (_rebuildPending) return;
            _rebuildPending = true;
            Log.Info($"dash rebuild deferred {Math.Ceiling(wait.TotalSeconds)} s (limit: once a minute)");
            _ = Task.Delay(wait).ContinueWith(_ => _ui.Post(_ =>
            {
                _rebuildPending = false;
                OnBrowserFailed(dash);
            }, null), TaskScheduler.Default);
            return;
        }

        _lastRebuild = DateTime.UtcNow;
        Log.Info("rebuilding the dash after a WebView2 browser crash");
        _input.Suspend();
        Bridge.Detach();
        _dash = null;
        dash.Close();
        dash.Dispose();
        CreateDash();
    }

    private void OnShellRestarted()
    {
        Log.Info("Explorer restarted");
        if (_dash is null) { _recreate.Stop(); CreateDash(); }
        else Relocate("explorer restarted");
    }

    /// <summary>
    /// Finds the monitor off the UI thread (WMI can take a while), then places or hides the dash on the UI thread.
    /// Only the newest request applies its result.
    /// </summary>
    private async void Relocate(string why)
    {
        if (_dash is null || _dash.IsDisposed) return;
        var generation = ++_relocateGeneration;
        var name = _opt.MonitorName;
        Rectangle? bounds;
        try
        {
            bounds = await Task.Run(() => MonitorLocator.Find(name));
        }
        catch (Exception ex)
        {
            Log.Error("monitor lookup failed", ex);
            return;
        }

        if (generation != _relocateGeneration || _exiting) return;
        var dash = _dash;
        if (dash is null || dash.IsDisposed) return;

        Log.Info($"relocate ({why}): monitor '{name}' -> {(bounds is { } b ? $"({b.X},{b.Y} {b.Width}x{b.Height})" : "not found")}");
        if (bounds is { } r)
        {
            dash.PlaceOn(r);
            // Desktop layer: the icon view sits over the dash, so input has to be forwarded. Publishing re-hooks.
            if (dash.OnDesktopLayer) _input.Publish(dash.Handle, r);
            else _input.Suspend(); // fallback: the window is above the desktop and gets clicks itself
        }
        else
        {
            _input.Suspend();
            dash.HideUntilMonitor();
        }
    }

    private void ShowDash()
    {
        if (_dash is null) CreateDash();
        else Relocate("tray show");
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _ui.Post(_ => { _displayDebounce.Stop(); _displayDebounce.Start(); }, null);

    // ---- page commands ---------------------------------------------------------------------

    private async void OnPageCommand(string cmd, JsonElement args)
    {
        if (string.Equals(cmd, "t3.open", StringComparison.Ordinal))
        {
            var isRemoteTarget = args.ValueKind == JsonValueKind.Object
                && args.TryGetProperty("target", out var tgt)
                && tgt.ValueKind == JsonValueKind.String
                && string.Equals(tgt.GetString(), "mac", StringComparison.OrdinalIgnoreCase);
            if (!isRemoteTarget)
            {
                _clickCheck.Stop();
                await Router.Handle(cmd, args);
                return;
            }
        }
        // A click that produced the command may have pulled the foreground; give it back right away
        // and again after the handler, which may have awaited I/O. The event time is the forwarded click
        // when there was one just now, else "the last second".
        var now = Environment.TickCount64;
        var eventTick = now - _lastClickTick < 2000 ? _lastClickTick : now - 1000;
        _guard.RestoreIfStolen(eventTick);
        await Router.Handle(cmd, args);
        _guard.RestoreIfStolen(eventTick);
    }

    // ---- tray menu -------------------------------------------------------------------------

    private void RefreshMenu()
    {
        var we = WallpaperEngineRunning();
        _wallpaperEngine.Visible = we;
        _wallpaperEngineSeparator.Visible = we;
        _startWithWindows.Checked = StartupRegistration.IsEnabled;
    }

    private static bool WallpaperEngineRunning()
    {
        foreach (var name in (string[])["wallpaper32", "wallpaper64"])
        {
            var procs = Process.GetProcessesByName(name);
            var any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    /// <summary>Working area of the monitor the dash is on; dialogs open centered there.</summary>
    public Rectangle? DashScreen => _dash is { IsHandleCreated: true } d ? Screen.FromHandle(d.Handle).WorkingArea : null;

    private void ToggleStartup() => _startWithWindows.Checked = StartupRegistration.Toggle();

    /// <summary>Opens Settings (tray item, or a page key that needs a missing setting). Deferred so it never runs inside a bridge callback.</summary>
    public void OpenSettings() => _ui.Post(_ =>
    {
        if (SettingsRequested is { } h) h();
    }, null);

    /// <summary>Opens the dates editor (tray item and the page's <c>dates.open</c>).</summary>
    public void OpenDates() => _ui.Post(_ =>
    {
        if (DatesRequested is { } h) h();
    }, null);

    private void OpenDataFolder()
    {
        Directory.CreateDirectory(_opt.DataDir);
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_opt.DataDir}\"") { UseShellExecute = true });
    }

    // ---- shutdown --------------------------------------------------------------------------

    protected override void ExitThreadCore()
    {
        _exiting = true;
        Log.Info("quit");
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _displayDebounce.Dispose();
        _recreate.Dispose();
        _clickCheck.Dispose();
        _input.Dispose();
        _shell.Dispose();
        _guard.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _icon.Dispose();
        _dash?.Close();
        _dash?.Dispose();
        _dash = null;
        base.ExitThreadCore();
    }

    // ---- helpers ---------------------------------------------------------------------------

    /// <summary>A small dark tile with an amber bar, drawn at runtime so no binary asset is needed.</summary>
    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var tile = RoundedRect(new Rectangle(1, 1, 30, 30), 7);
            using var bg = new SolidBrush(Color.FromArgb(0x23, 0x23, 0x25));
            using var bar = new SolidBrush(Color.FromArgb(0xf2, 0xb2, 0x4c));
            using var dim = new SolidBrush(Color.FromArgb(0x85, 0x85, 0x8b));
            g.FillPath(bg, tile);
            g.FillRectangle(dim, 8, 10, 16, 3);
            g.FillRectangle(dim, 8, 15, 11, 3);
            g.FillRectangle(bar, 8, 20, 16, 3);
        }
        var h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private void OnHookWheel(double nx, double ny, int dx, int dy)
    {
        bool schedule;
        lock (_wheelGate)
        {
            _wheelX = nx;
            _wheelY = ny;
            _wheelDx += dx;
            _wheelDy += dy;
            schedule = !_wheelPending;
            _wheelPending = true;
        }
        if (schedule) _ui.Post(_ => FlushWheel(), null);
    }

    private void FlushWheel()
    {
        double nx, ny;
        int dx, dy;
        lock (_wheelGate)
        {
            nx = _wheelX;
            ny = _wheelY;
            dx = _wheelDx;
            dy = _wheelDy;
            _wheelDx = 0;
            _wheelDy = 0;
            _wheelPending = false;
        }
        if (_exiting || (dx == 0 && dy == 0)) return;
        Bridge.PostRaw(
            FormattableString.Invariant($"{{\"type\":\"wheel\",\"x\":{nx:0.####},\"y\":{ny:0.####},\"dx\":{dx},\"dy\":{dy}}}"));
    }

    /// <summary>Hidden top-level window that hears Explorer's "TaskbarCreated" broadcast after a restart.</summary>
    private sealed class ShellWatcher : NativeWindow, IDisposable
    {
        private readonly uint _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        private readonly Action _onRestart;

        public ShellWatcher(Action onRestart)
        {
            _onRestart = onRestart;
            CreateHandle(new CreateParams { Caption = "Sidedash.ShellWatcher" });
        }

        protected override void WndProc(ref Message m)
        {
            if (_taskbarCreated != 0 && m.Msg == (int)_taskbarCreated) _onRestart();
            base.WndProc(ref m);
        }

        public void Dispose() => DestroyHandle();
    }
}
