namespace Sidedash.App;

/// <summary>
/// Safety net for the "never takes focus" rule: remembers the last foreground window that isn't
/// Sidedash, and hands the foreground back to it if a dash event pulled the foreground away.
/// (WS_EX_NOACTIVATE, MA_NOACTIVATE and the input forwarder already keep focus where it is; this is the backstop.)
/// <para>
/// On the desktop layer the dash is a child window, so when it activates, the foreground window Windows
/// reports is its root (Progman/WorkerW), never the dash. That root counts as "stolen" only if it became
/// foreground at or after the dash event and the app being restored was foreground before the event, so a
/// deliberate click on the desktop earlier is left alone.
/// </para>
/// </summary>
internal sealed class FocusGuard : IDisposable
{
    private readonly Func<IntPtr> _dash;
    private readonly Native.WinEventProc _proc; // kept alive for the native hook
    private readonly IntPtr _hook;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private IntPtr _last;
    private long _lastAt;
    private IntPtr _rootFg;
    private long _rootFgAt = long.MinValue;
    private long _suppressRestoreUntil = long.MinValue;

    public FocusGuard(Func<IntPtr> dashHandle)
    {
        _dash = dashHandle;
        _last = Native.GetForegroundWindow();
        _lastAt = Environment.TickCount64;
        _proc = OnForeground;
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        if (_hook == IntPtr.Zero) Log.Error("focus guard: SetWinEventHook failed");
    }

    /// <summary>
    /// Call after a dash event (forwarded click, WebView2 focus, page command) that happened at
    /// <paramref name="eventTick"/> (<see cref="Environment.TickCount64"/>). Gives the foreground back if that
    /// event took it.
    /// </summary>
    public void RestoreIfStolen(long eventTick)
    {
        if (Environment.TickCount64 < _suppressRestoreUntil) return;
        var dash = _dash();
        if (dash == IntPtr.Zero) return;
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return;

        var root = Native.GetAncestor(dash, Native.GA_ROOT);
        var attached = root != IntPtr.Zero && root != dash;
        var stolen = IsDash(dash, fg) ||
                     (attached && fg == root && fg == _rootFg && _rootFgAt >= eventTick && _lastAt < eventTick);
        if (!stolen || _last == IntPtr.Zero || !Native.IsWindow(_last)) return;

        var ok = HandBack(_last);
        Log.Info($"focus guard: a dash event took the foreground ({Native.ClassOf(fg)}), handed back to {Native.ClassOf(_last)} (ok={ok})");
    }

    /// <summary>For triggers without a precise time: treats the last second as the event window.</summary>
    public void RestoreIfStolen() => RestoreIfStolen(Environment.TickCount64 - 1000);

    /// <summary>Intentionally brings a target desktop app (matched by process name prefix) to the foreground and suppresses FocusGuard restore briefly so it does not undo the switch.</summary>
    public bool FocusAppByProcessName(string processPrefix)
    {
        IntPtr found = IntPtr.Zero;
        uint foundPid = 0;
        string foundTitle = "";
        var sb = new System.Text.StringBuilder(256);
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd)) return true;
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == _ownPid) return true;
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
                if (!proc.ProcessName.StartsWith(processPrefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { return true; }

            var rect = Native.RectOf(hwnd);
            if (rect.Width < 200 || rect.Height < 150) return true;
            sb.Clear();
            Native.GetWindowText(hwnd, sb, sb.Capacity);
            found = hwnd;
            foundPid = pid;
            foundTitle = sb.ToString();
            return false;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero)
        {
            Log.Info($"focus guard: no visible window found for process '{processPrefix}'");
            return false;
        }

        var beforeFg = Native.GetForegroundWindow();
        _suppressRestoreUntil = Environment.TickCount64 + 2500;
        _last = found;
        _lastAt = Environment.TickCount64;

        Native.AllowSetForegroundWindow(-1);
        if (foundPid != 0) Native.AllowSetForegroundWindow((int)foundPid);
        if (Native.IsIconic(found)) Native.ShowWindow(found, Native.SW_RESTORE);

        // Attach to current foreground thread + SendInput nudge + topmost pulse fallback so Windows Foreground Lock yields
        var curTid = Native.GetCurrentThreadId();
        var fgTid = beforeFg != IntPtr.Zero ? Native.GetWindowThreadProcessId(beforeFg, out _) : 0;
        var tgtTid = Native.GetWindowThreadProcessId(found, out _);
        var attachedFg = fgTid != 0 && fgTid != curTid && Native.AttachThreadInput(curTid, fgTid, true);
        var attachedTgt = tgtTid != 0 && tgtTid != curTid && Native.AttachThreadInput(curTid, tgtTid, true);
        bool ok;
        try
        {
            Native.BringWindowToTop(found);
            ok = HandBack(found);
            if (Native.GetForegroundWindow() != found)
            {
                Native.SetWindowPos(found, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
                Native.SetWindowPos(found, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
                ok = HandBack(found);
            }
        }
        finally
        {
            if (attachedTgt) Native.AttachThreadInput(curTid, tgtTid, false);
            if (attachedFg) Native.AttachThreadInput(curTid, fgTid, false);
        }

        var nowFg = Native.GetForegroundWindow();
        Log.Info($"focus guard: focused '{processPrefix}' ('{foundTitle}') before=0x{beforeFg:X} target=0x{found:X} after=0x{nowFg:X} ok={ok} fgMatch={nowFg == found}");
        return nowFg == found;
    }

    private void OnForeground(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        var dash = _dash();
        if (dash != IntPtr.Zero)
        {
            if (IsDash(dash, hwnd)) return;
            var root = Native.GetAncestor(dash, Native.GA_ROOT);
            if (root != dash && hwnd == root)
            {
                // The desktop that hosts the dash: maybe a deliberate desktop click, maybe a steal. Decided later.
                _rootFg = hwnd;
                _rootFgAt = Environment.TickCount64;
                return;
            }
        }

        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == _ownPid) return; // our own dialogs may take focus; they are not "the app he was using"
        _last = hwnd;
        _lastAt = Environment.TickCount64;
    }

    /// <summary>
    /// A background process may not take the foreground (foreground lock), and plain SetForegroundWindow fails
    /// here. A zero-length mouse input (no movement, no buttons) makes this process the source of the last input
    /// event, which is what the lock checks; then SetForegroundWindow is allowed. Same trick PowerToys uses.
    /// </summary>
    private static bool HandBack(IntPtr target)
    {
        if (Native.SetForegroundWindow(target)) return true;
        var nudge = new[] { new Native.MOUSE_INPUT { type = 0, mi = new Native.MOUSEINPUT { dwFlags = Native.MOUSEEVENTF_MOVE } } };
        Native.SendInput(1, nudge, System.Runtime.InteropServices.Marshal.SizeOf<Native.MOUSE_INPUT>());
        return Native.SetForegroundWindow(target);
    }

    private static bool IsDash(IntPtr dash, IntPtr hwnd) => hwnd == dash || Native.IsChild(dash, hwnd);

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
    }
}
