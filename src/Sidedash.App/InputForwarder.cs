using System.Runtime.InteropServices;

namespace Sidedash.App;

/// <summary>
/// On the desktop layer the dash sits *under* Explorer's icon view (SHELLDLL_DefView/SysListView32), which
/// covers every monitor and receives all mouse input there. This forwards mouse input that lands on the bare
/// desktop over the dash to the page's input window, and swallows the clicks so the desktop doesn't react.
/// Posted messages never activate anything, so focus stays where it was.
/// <para>
/// Scope (ruling R8): the WH_MOUSE_LL hook lives on its own thread with its own message loop and reads only
/// the immutable <see cref="Scope"/> published by the UI thread. It is installed only while the cursor is on the
/// side monitor (polled every 100 ms with GetCursorPos), never while a full-screen game, "busy" or presentation
/// state is reported, and it is re-installed on every publish and whenever it looks like Windows dropped it.
/// </para>
/// </summary>
internal sealed class InputForwarder : IDisposable
{
    private const int PollMs = 100;
    private const int BusyCheckMs = 1000;
    private const int StallMs = 300;
    private const uint WM_NULL = 0x0000;

    /// <summary>Everything the hook thread needs, published atomically by the UI thread.</summary>
    private sealed record Scope(IntPtr Dash, Rectangle Bounds, IntPtr DashRoot, IntPtr IconHost);

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();
    private readonly Native.HookProc _proc; // kept alive for the native hook
    private volatile Scope? _scope;
    private volatile bool _rehook;
    private volatile bool _stopping;
    private uint _threadId;

    // ---- hook-thread state ----
    private IntPtr _hook;
    private long _installedAt;
    private long _lastHookEvent;
    private long _lastPoll;
    private long _busyCheckedAt = long.MinValue / 2;
    private bool _busy;
    private string _busyWhy = "";
    private bool _heldOffLogged;
    private bool _installFailLogged;
    private Native.POINT _lastCursor;
    private IntPtr _target;
    private bool _inside;
    private int _buttons; // MK_* of the buttons whose down we forwarded (and swallowed)

    /// <summary>
    /// Raised on the hook thread after a forwarded button-down, with its <see cref="Environment.TickCount64"/>.
    /// Subscribers must marshal to their own thread.
    /// </summary>
    public event Action<long>? Clicked;

    /// <summary>
    /// Raised on the hook thread for vertical/horizontal mouse wheel events over the dash:
    /// normalized dash coordinates (0..1, 0..1) and raw Win32 wheel deltas (dx &gt; 0 = right, dy &gt; 0 = up).
    /// Routed directly into the WebView2 page via Bridge so scrolling works reliably on inactive desktop-layer windows.
    /// </summary>
    public event Action<double, double, int, int>? Wheel;

    public InputForwarder()
    {
        _proc = OnHook;
        _thread = new Thread(Run) { IsBackground = true, Name = "Sidedash input forwarder" };
        _thread.Start();
        _started.Wait();
    }

    /// <summary>UI thread: the dash is on the desktop layer at <paramref name="bounds"/>. Always re-hooks.</summary>
    public void Publish(IntPtr dash, Rectangle bounds)
    {
        _scope = new Scope(dash, bounds, Native.GetAncestor(dash, Native.GA_ROOT), FindIconHost());
        _rehook = true;
        Wake();
    }

    /// <summary>UI thread: the dash is hidden or not on the desktop layer; no hook at all.</summary>
    public void Suspend()
    {
        _scope = null;
        Wake();
    }

    private void Wake() => Native.PostThreadMessage(_threadId, WM_NULL, IntPtr.Zero, IntPtr.Zero);

    // ---- hook thread ------------------------------------------------------------------------

    private void Run()
    {
        _threadId = Native.GetCurrentThreadId();
        _started.Set();
        while (!_stopping)
        {
            // Wakes for sent messages (which is how LL hook calls arrive), posted wake-ups, or the poll timeout.
            Native.MsgWaitForMultipleObjects(0, null, false, PollMs, Native.QS_ALLINPUT);
            while (Native.PeekMessage(out var msg, IntPtr.Zero, 0, 0, Native.PM_REMOVE))
            {
                if (msg.message == Native.WM_QUIT) { _stopping = true; break; }
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }
            if (_stopping) break;

            var now = Environment.TickCount64;
            if (!_rehook && now - _lastPoll < PollMs) continue;
            _lastPoll = now;
            try { Poll(now); }
            catch (Exception ex) { Log.Error("input forwarder poll", ex); }
        }
        Unhook("app quitting");
    }

    private void Poll(long now)
    {
        var scope = _scope;
        if (scope is null || !Native.IsWindowVisible(scope.Dash))
        {
            Unhook("dash not on the desktop layer");
            _heldOffLogged = false;
            _installFailLogged = false;
            return;
        }

        if (_rehook)
        {
            _rehook = false;
            Unhook("re-hook after placement");
        }

        Native.GetCursorPos(out var pt);
        var moved = pt.X != _lastCursor.X || pt.Y != _lastCursor.Y;
        _lastCursor = pt;

        if (!scope.Bounds.Contains(pt.X, pt.Y))
        {
            _heldOffLogged = false;
            _installFailLogged = false;
            if (_hook != IntPtr.Zero && _buttons == 0)
            {
                if (_inside) Leave();
                Unhook("cursor left the side monitor");
            }
            return;
        }

        if (Busy(now))
        {
            if (_hook != IntPtr.Zero)
            {
                if (_inside) Leave();
                _buttons = 0;
                Unhook($"held off: {_busyWhy}");
            }
            else if (!_heldOffLogged)
            {
                Log.Info($"input hook: held off: {_busyWhy}");
            }
            _heldOffLogged = true;
            return;
        }
        _heldOffLogged = false;

        // Windows silently drops LL hooks that time out. If the cursor moved but no event reached us, re-install.
        if (_hook != IntPtr.Zero && moved && now - _lastHookEvent > StallMs && now - _installedAt > StallMs)
            Unhook("hook stopped receiving input");

        if (_hook == IntPtr.Zero) Install(now);
    }

    private bool Busy(long now)
    {
        if (now - _busyCheckedAt < BusyCheckMs) return _busy;
        _busyCheckedAt = now;
        _busy = false;
        if (Native.SHQueryUserNotificationState(out var state) != 0) return false;
        // BUSY alone is not enough: a click-through overlay (the Sunshade dimmer) triggers it on every monitor.
        Rectangle? fg = null;
        var monitor = Rectangle.Empty;
        if (state == Native.QUNS_BUSY)
        {
            var h = Native.GetForegroundWindow();
            if (h != IntPtr.Zero && !IsDesktop(h))
            {
                fg = Native.RectOf(h);
                monitor = Screen.FromHandle(h).Bounds;
            }
        }
        _busyWhy = Sidedash.Core.Common.InputHoldOff.Reason(state, fg, monitor) ?? "";
        _busy = _busyWhy.Length > 0;
        return _busy;
    }

    /// <summary>The desktop itself (it spans every monitor but is never a full-screen app).</summary>
    private static bool IsDesktop(IntPtr h) =>
        Native.HasClass(h, "Progman") || Native.HasClass(h, "WorkerW") || Native.HasClass(h, "Shell_TrayWnd");

    private void Install(long now)
    {
        _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            // Poll retries every 100 ms: log the failure once, until an install succeeds or the cursor leaves the monitor.
            if (!_installFailLogged)
            {
                _installFailLogged = true;
                Log.Error($"input hook: SetWindowsHookEx failed ({Marshal.GetLastWin32Error()}); retrying quietly");
            }
            return;
        }
        _installFailLogged = false;
        _installedAt = now;
        _lastHookEvent = now;
        Log.Info("input hook: installed (cursor on the side monitor)");
    }

    private void Unhook(string why)
    {
        if (_hook == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _inside = false;
        _buttons = 0;
        Log.Info($"input hook: removed ({why})");
    }

    private IntPtr OnHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            _lastHookEvent = Environment.TickCount64;
            try
            {
                var scope = _scope;
                if (scope is not null && Forward(scope, (int)wParam, Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam)))
                    return new IntPtr(1); // swallowed: the desktop never sees this click
            }
            catch (Exception ex)
            {
                Log.Error("input forwarder", ex);
            }
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <summary>Forwards one mouse event if it belongs to the dash. Returns true to swallow it.</summary>
    private bool Forward(Scope scope, int msg, Native.MSLLHOOKSTRUCT info)
    {
        var inBounds = scope.Bounds.Contains(info.pt.X, info.pt.Y);
        if (!inBounds && _buttons == 0 && !_inside) return false;

        var overDash = inBounds && OnBareDesktop(scope, info.pt);
        if (_inside && !overDash) Leave();

        // A press that started on the dash keeps going to it until release, even if the pointer leaves.
        if (!overDash && _buttons == 0) return false;

        var target = Target(scope.Dash);
        if (target == IntPtr.Zero) return false;
        _inside = overDash;

        var client = info.pt;
        Native.ScreenToClient(target, ref client);
        var lp = Native.MakeLParam(client.X, client.Y);

        switch (msg)
        {
            case Native.WM_MOUSEMOVE:
                Native.PostMessage(target, msg, new IntPtr(Keys()), lp);
                return false; // never swallow moves, or the cursor would freeze

            case Native.WM_LBUTTONDOWN: return Press(target, msg, Native.MK_LBUTTON, lp, overDash);
            case Native.WM_RBUTTONDOWN: return Press(target, msg, Native.MK_RBUTTON, lp, overDash);
            case Native.WM_MBUTTONDOWN: return Press(target, msg, Native.MK_MBUTTON, lp, overDash);
            case Native.WM_LBUTTONUP: return Release(target, msg, Native.MK_LBUTTON, lp);
            case Native.WM_RBUTTONUP: return Release(target, msg, Native.MK_RBUTTON, lp);
            case Native.WM_MBUTTONUP: return Release(target, msg, Native.MK_MBUTTON, lp);

            case Native.WM_MOUSEWHEEL when overDash:
            case Native.WM_MOUSEHWHEEL when overDash:
                var delta = unchecked((short)(info.mouseData >> 16));
                if (delta != 0)
                {
                    var nx = Math.Clamp((info.pt.X - scope.Bounds.X) / (double)Math.Max(1, scope.Bounds.Width), 0.0, 1.0);
                    var ny = Math.Clamp((info.pt.Y - scope.Bounds.Y) / (double)Math.Max(1, scope.Bounds.Height), 0.0, 1.0);
                    int dx = 0, dy = 0;
                    if (msg == Native.WM_MOUSEHWHEEL) dx = delta;
                    else if ((Keys() & Native.MK_SHIFT) != 0) dx = -delta;
                    else dy = delta;
                    Wheel?.Invoke(nx, ny, dx, dy);
                }
                return true;
        }
        return false;
    }

    private bool Press(IntPtr target, int msg, int button, IntPtr lp, bool overDash)
    {
        if (!overDash) return false;
        _buttons |= button;
        Native.PostMessage(target, msg, new IntPtr(Keys()), lp);
        Clicked?.Invoke(Environment.TickCount64);
        return true;
    }

    private bool Release(IntPtr target, int msg, int button, IntPtr lp)
    {
        if ((_buttons & button) == 0) return false; // the press went elsewhere
        _buttons &= ~button;
        Native.PostMessage(target, msg, new IntPtr(Keys()), lp);
        return true;
    }

    private void Leave()
    {
        _inside = false;
        if (_target != IntPtr.Zero && Native.IsWindow(_target))
            Native.PostMessage(_target, Native.WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
    }

    private int Keys()
    {
        var k = _buttons;
        if (Native.GetAsyncKeyState(Native.VK_SHIFT) < 0) k |= Native.MK_SHIFT;
        if (Native.GetAsyncKeyState(Native.VK_CONTROL) < 0) k |= Native.MK_CONTROL;
        return k;
    }

    /// <summary>
    /// True when the topmost window at <paramref name="pt"/> belongs to the desktop itself (the icon view's
    /// top-level host or the window the dash is parented under), compared by cached handle.
    /// </summary>
    private static bool OnBareDesktop(Scope scope, Native.POINT pt)
    {
        var hit = Native.WindowFromPoint(pt);
        if (hit == IntPtr.Zero || hit == scope.Dash || Native.IsChild(scope.Dash, hit)) return false;
        var root = Native.GetAncestor(hit, Native.GA_ROOT);
        return root == scope.DashRoot || (scope.IconHost != IntPtr.Zero && root == scope.IconHost);
    }

    /// <summary>Chromium's input window inside the WebView2 host (re-found after reloads or renderer restarts).</summary>
    private IntPtr Target(IntPtr dash)
    {
        if (_target != IntPtr.Zero && Native.IsWindow(_target) && Native.IsChild(dash, _target)) return _target;
        IntPtr found = IntPtr.Zero;
        Native.EnumChildWindows(dash, (h, _) =>
        {
            if (!Native.HasClass(h, "Chrome_RenderWidgetHostHWND")) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        _target = found;
        return found;
    }

    /// <summary>The top-level window that hosts SHELLDLL_DefView (Progman on 24H2+, a WorkerW on older builds).</summary>
    private static IntPtr FindIconHost()
    {
        var progman = Native.FindWindow("Progman", null);
        if (progman != IntPtr.Zero && Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return progman;
        IntPtr host = IntPtr.Zero;
        Native.EnumWindows((top, _) =>
        {
            if (Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            host = top;
            return false;
        }, IntPtr.Zero);
        return host;
    }

    public void Dispose()
    {
        _stopping = true;
        _scope = null;
        Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _started.Dispose();
    }
}
