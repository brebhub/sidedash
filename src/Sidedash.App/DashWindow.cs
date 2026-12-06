using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Sidedash.App;

/// <summary>
/// The borderless, never-activating window that fills the side monitor and hosts the page.
/// It lives on the desktop layer (WorkerW) when possible, else pinned to the bottom of the window stack.
/// </summary>
internal sealed class DashWindow : Form
{
    public const string HostName = "sidedash.local";
    public const string StartUrl = "https://" + HostName + "/index.html";
    private static readonly Color Background = Color.FromArgb(0x0f, 0x0f, 0x10);

    private readonly WebView2 _web;
    private readonly string _webDir;
    private readonly string _userDataDir;
    private readonly bool _allowWorkerW;
    private bool _attached;
    private Rectangle _screenBounds;
    private int _monitorDpi;
    private int _attachFailures;
    private readonly System.Windows.Forms.Timer _attachRetry = new();

    // At login Explorer may not have the desktop ready yet: retry the WorkerW attach after 5 s, then 30 s.
    private static readonly int[] AttachRetryDelaysMs = [5_000, 30_000];

    /// <summary>Raised once the WebView2 core exists and the start page is navigating.</summary>
    public event Action<CoreWebView2>? CoreReady;

    /// <summary>Raised when a delayed WorkerW attach retry is due; the owner should re-place the window.</summary>
    public event Action? AttachRetryDue;

    /// <summary>Raised when the page host gets keyboard focus (the focus guard undoes it).</summary>
    public event Action? WebFocused;

    /// <summary>Raised when the WebView2 browser process died: the whole control is gone and the owner must rebuild this window.</summary>
    public event Action? BrowserFailed;

    public DashWindow(string webDir, string userDataDir, bool allowWorkerW)
    {
        _webDir = webDir;
        _userDataDir = userDataDir;
        _allowWorkerW = allowWorkerW;

        Text = "Sidedash";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Background;
        AutoScaleMode = AutoScaleMode.None;

        _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Background };
        _web.GotFocus += (_, _) => WebFocused?.Invoke();
        Controls.Add(_web);

        _attachRetry.Tick += (_, _) =>
        {
            _attachRetry.Stop();
            AttachRetryDue?.Invoke();
        };
    }

    /// <summary>True when parented to the desktop WorkerW (false: HWND_BOTTOM fallback).</summary>
    public bool OnDesktopLayer => _attached;

    /// <summary>Last bounds the window was placed at, in screen coordinates.</summary>
    private CoreWebView2Environment? _env;

    public Rectangle ScreenBounds => _screenBounds;

    public CoreWebView2? Core => _web.CoreWebView2;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            cp.ExStyle &= ~Native.WS_EX_APPWINDOW;
            return cp;
        }
    }

    public async Task InitializeAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _userDataDir);
            _env = env;
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            if (!_screenBounds.IsEmpty) ApplyZoom();
            core.SetVirtualHostNameToFolderMapping(HostName, _webDir, CoreWebView2HostResourceAccessKind.DenyCors);
            core.AddWebResourceRequestedFilter("https://wallpaper." + HostName + "/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => ServeWallpaper(core, e);
#if DEBUG
            const bool dev = true;
#else
            const bool dev = false;
#endif
            core.Settings.AreDevToolsEnabled = dev;
            core.Settings.AreDefaultContextMenusEnabled = dev;
            core.Settings.AreBrowserAcceleratorKeysEnabled = dev;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            try { core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; }
            catch (Exception) { }
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.FrameCreated += (_, e) => AttachYouTubeFrameCleaner(e.Frame);
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("https://" + HostName + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.ProcessFailed += (_, e) => OnProcessFailed(core, e);
            CoreReady?.Invoke(core);
            core.Navigate(StartUrl);
            Log.Info("WebView2 ready, navigating to " + StartUrl);
        }
        catch (Exception ex)
        {
            // Fire-and-forget caller: log everything (runtime missing, bad web folder, COM failures).
            Log.Error("WebView2 failed to start", ex);
        }
    }

    /// <summary>
    /// A dead or hung renderer: reload the page in place (<c>page.ready</c> then makes the bridge re-post every card).
    /// A dead browser process: nothing in this control works any more, so ask the owner to rebuild the window.
    /// Other helper processes (GPU, utility) are restarted by WebView2 itself.
    /// </summary>
    private void OnProcessFailed(CoreWebView2 core, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                Log.Error($"WebView2 browser process exited ({e.Reason}); rebuilding the dash");
                BrowserFailed?.Invoke();
                break;

            case CoreWebView2ProcessFailedKind.RenderProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
            case CoreWebView2ProcessFailedKind.FrameRenderProcessExited:
                Log.Error($"WebView2 {e.ProcessFailedKind} ({e.Reason}); reloading the page");
                try { core.Reload(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    Log.Error("WebView2 reload failed", ex);
                }
                break;

            default:
                Log.Info($"WebView2 process failed: {e.ProcessFailedKind} ({e.Reason}); WebView2 restarts it");
                break;
        }
    }

    public void Reload()
    {
        if (Core is { } core) core.Navigate(StartUrl);
    }

    /// <summary>Shows the window over exactly <paramref name="bounds"/> (screen coordinates), without activating it.</summary>
    public void PlaceOn(Rectangle bounds)
    {
        _screenBounds = bounds;
        var hwnd = Handle;

        if (!_attached || !DesktopLayer.IsAttached(hwnd))
        {
            _attached = _allowWorkerW && DesktopLayer.Attach(hwnd);
            if (!_attached)
            {
                Log.Info("desktop layer: using HWND_BOTTOM fallback");
                if (_allowWorkerW && _attachFailures < AttachRetryDelaysMs.Length && !_attachRetry.Enabled)
                {
                    _attachRetry.Interval = AttachRetryDelaysMs[_attachFailures++];
                    Log.Info($"desktop layer: will retry the WorkerW attach in {_attachRetry.Interval / 1000} s");
                    _attachRetry.Start();
                }
            }
            else
            {
                _attachRetry.Stop();
            }
        }

        if (_attached)
        {
            // Child coordinates are relative to the WorkerW, which spans the virtual screen.
            var r = new Native.RECT { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom };
            Native.MapWindowPoints(IntPtr.Zero, Native.GetParent(hwnd), ref r, 2);
            Native.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }
        else
        {
            Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        if (!Visible) Show();
        ApplyZoom();
        Log.Info($"placed on {Fmt(bounds)}; window rect {Fmt(Native.RectOf(hwnd))}; layer={(_attached ? "WorkerW" : "bottom")}; " +
                 $"monitor dpi {_monitorDpi}, window dpi {Native.GetDpiForWindow(hwnd)}, zoom {_web.ZoomFactor:0.###}");
    }

    /// <summary>
    /// The page is laid out in logical pixels (1280×720 on the side monitor at 150%). As a child of the desktop the
    /// window inherits the desktop's DPI rather than the monitor's, so zoom WebView2 by the difference.
    /// </summary>
    private void ApplyZoom()
    {
        if (IsDisposed || _web.IsDisposed) return;
        var r = new Native.RECT { Left = _screenBounds.Left, Top = _screenBounds.Top, Right = _screenBounds.Right, Bottom = _screenBounds.Bottom };
        var monitor = Native.MonitorFromRect(ref r, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (Native.GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out var dpi, out _) != 0 || dpi == 0) return;
        _monitorDpi = (int)dpi;
        if (_web.CoreWebView2 is null) return;
        var windowDpi = Native.GetDpiForWindow(Handle);
        if (windowDpi == 0) return;
        var zoom = (double)dpi / windowDpi;
        try
        {
            if (Math.Abs(_web.ZoomFactor - zoom) > 0.001) _web.ZoomFactor = zoom;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            Log.Info($"applyZoom skipped (WebView2 controller unavailable): {ex.Message}");
        }
    }

    /// <summary>Hides the window while the side monitor is absent.</summary>
    public void HideUntilMonitor()
    {
        if (Visible) Hide();
        Log.Info("monitor absent: window hidden, waiting for it");
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case Native.WM_MOUSEACTIVATE:
                m.Result = new IntPtr(Native.MA_NOACTIVATE);
                return;

            case Native.WM_DPICHANGED when !_attached && !_screenBounds.IsEmpty:
                // Fallback mode is a top-level window: moving onto the 150% monitor makes WinForms rescale it
                // to a suggested rect. The monitor's bounds are what we want, so put them back.
                base.WndProc(ref m);
                Native.SetWindowPos(Handle, IntPtr.Zero, _screenBounds.X, _screenBounds.Y, _screenBounds.Width, _screenBounds.Height,
                    Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
                return;

            case Native.WM_WINDOWPOSCHANGING when !_attached && IsHandleCreated:
                // Fallback mode: keep the window at the bottom of the stack whenever anything reorders it.
                var pos = Marshal.PtrToStructure<Native.WINDOWPOS>(m.LParam);
                if ((pos.flags & Native.SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = Native.HWND_BOTTOM;
                    pos.flags |= Native.SWP_NOACTIVATE;
                    Marshal.StructureToPtr(pos, m.LParam, false);
                }
                break;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _attachRetry.Dispose();
        base.Dispose(disposing);
    }

    private static void ServeWallpaper(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Sidedash");

            if (e.Request.Uri.EndsWith("/video", StringComparison.OrdinalIgnoreCase))
            {
                var vidPath = Path.Combine(dataDir, "custom-bg.mp4");
                if (!File.Exists(vidPath))
                {
                    e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
                    return;
                }
                var fs = new FileStream(vidPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                e.Response = core.Environment.CreateWebResourceResponse(fs, 200, "OK", "Content-Type: video/mp4\r\nAccept-Ranges: bytes\r\nCache-Control: no-store");
                return;
            }

            var customBg = Path.Combine(dataDir, "custom-bg.jpg");
            var path = File.Exists(customBg)
                ? customBg
                : Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (!File.Exists(path))
            {
                e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
                return;
            }
            var bytes = File.ReadAllBytes(path);
            var mime = bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 ? "image/png" : "image/jpeg";
            var ms = new MemoryStream(bytes, writable: false);
            e.Response = core.Environment.CreateWebResourceResponse(ms, 200, "OK", $"Content-Type: {mime}\r\nCache-Control: no-store");
        }
        catch (Exception ex)
        {
            Log.Error("wallpaper: serve failed", ex);
            e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 500, "Error", "");
        }
    }

    /// <summary>
    /// Strips all YouTube embed UI (play button, vignette, title, logo, pause overlay) inside the
    /// music-video iframe and exposes a direct &lt;video&gt; phase-lock sync bridge to the parent page.
    /// </summary>
    private static void AttachYouTubeFrameCleaner(CoreWebView2Frame frame)
    {
        frame.DOMContentLoaded += async (_, _) => await InjectYouTubeCleanerAsync(frame);
        frame.NavigationCompleted += async (_, _) => await InjectYouTubeCleanerAsync(frame);
    }

    private static async Task InjectYouTubeCleanerAsync(CoreWebView2Frame frame)
    {
        try
        {
            if (frame.Name != "npVidFrame") return;
            await frame.ExecuteScriptAsync(YouTubeCleanScript);
        }
        catch { }
    }

    private const string YouTubeCleanScript = """
        (function(){
          if (window.__sdClean) return;
          window.__sdClean = true;
          var st = document.createElement('style');
          st.textContent = [
            'html,body,#player,.html5-video-player,.html5-video-container{width:100%!important;height:100%!important;margin:0!important;padding:0!important;background:#000!important;overflow:hidden!important;}',
            'body *:not(video):not(:has(video)){display:none!important;opacity:0!important;visibility:hidden!important;pointer-events:none!important;}',
            'video.html5-main-video{display:block!important;opacity:1!important;visibility:visible!important;position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;left:0!important;top:0!important;object-fit:cover!important;object-position:50% 42%!important;z-index:2147483647!important;filter:contrast(1.08) brightness(0.97) saturate(1.06)!important;}'
          ].join('');
          (document.head || document.documentElement).appendChild(st);

          var readySent = false;
          function getVid() { return document.querySelector('video.html5-main-video'); }
          function forceHd() {
            var p = document.getElementById('movie_player');
            if (!p) return;
            try {
              if (typeof p.setPlaybackQualityRange === 'function') p.setPlaybackQualityRange('hd1080', 'highres');
              if (typeof p.setPlaybackQuality === 'function') p.setPlaybackQuality('hd1080');
            } catch {}
          }
          function hookVid() {
            forceHd();
            var v = getVid();
            if (!v || v.__sdHooked) return;
            v.__sdHooked = true;
            v.muted = true;
            var notify = function() {
              if (!readySent && v.readyState >= 3 && !v.paused && v.videoWidth > 0 && v.currentTime > 0) {
                readySent = true;
                forceHd();
                requestAnimationFrame(function() {
                  requestAnimationFrame(function() {
                    try { window.parent.postMessage(JSON.stringify({ type: 'sdVidReady' }), '*'); } catch {}
                  });
                });
              }
              if (readySent && isFinite(v.duration) && v.duration > 1 && v.currentTime >= v.duration - 0.35) {
                try { v.pause(); } catch {}
                try { window.parent.postMessage(JSON.stringify({ type: 'sdVidEnded' }), '*'); } catch {}
              }
            };
            v.addEventListener('playing', notify);
            v.addEventListener('timeupdate', notify);
            v.addEventListener('ended', function() {
              try { window.parent.postMessage(JSON.stringify({ type: 'sdVidEnded' }), '*'); } catch {}
            });
            if (!v.paused && v.readyState >= 3 && v.videoWidth > 0 && v.currentTime > 0) notify();
          }
          hookVid();
          setInterval(hookVid, 150);

          window.addEventListener('message', function(e) {
            if (!e.data || typeof e.data !== 'string') return;
            var m;
            try { m = JSON.parse(e.data); } catch { return; }
            if (!m || m.type !== 'sdSync') return;
            var v = getVid();
            if (!v) return;
            v.muted = true;
            if (!m.playing) {
              v.playbackRate = 1.0;
              if (!v.paused) try { v.pause(); } catch {}
              return;
            }
            if (isFinite(v.duration) && v.duration > 0 && typeof m.pos === 'number') {
              var target = Math.min(m.pos, Math.max(0, v.duration - 0.5));
              var diff = target - v.currentTime;
              if (Math.abs(diff) > 1.2) {
                v.playbackRate = 1.0;
                try { v.currentTime = target; } catch {}
              } else if (Math.abs(diff) > 0.10) {
                v.playbackRate = Math.max(0.94, Math.min(1.06, 1.0 + diff * 0.14));
              } else if (v.playbackRate !== 1.0) {
                v.playbackRate = 1.0;
              }
            }
            if (v.paused) v.play().catch(function(){});
          });
        })();
        """;

    public async void OpenYouTubeSignIn()
    {
        try
        {
            var env = _env ?? await CoreWebView2Environment.CreateAsync(null, _userDataDir);
            var form = new Form
            {
                Text = "Sign in to YouTube — Sidedash",
                Width = 980,
                Height = 720,
                StartPosition = FormStartPosition.CenterScreen,
            };
            var wv = new WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(wv);
            form.Show();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.Navigate("https://accounts.google.com/ServiceLogin?continue=https://www.youtube.com");
        }
        catch (Exception ex)
        {
            Log.Error("youtube sign-in window failed", ex);
        }
    }

    private static string Fmt(Rectangle r) => $"({r.X},{r.Y} {r.Width}x{r.Height})";
}
