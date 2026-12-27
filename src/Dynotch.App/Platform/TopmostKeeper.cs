using System.Runtime.InteropServices;
using System.Text;

namespace Dynotch.App.Platform;

/// <summary>
/// Keeps the island above every normal window. Being topmost once is not enough: another topmost window (overlays,
/// taskbar tools, wallpaper apps) shown later goes above it, and nothing puts the island back. The island is moved to
/// the top of the topmost band again, without being activated or shown:
/// <list type="bullet">
/// <item>on every foreground change;</item>
/// <item>shortly after any window is shown or reordered, when one ended up covering the island. This catches windows that
/// go on top without being activated, or just after being activated.</item>
/// </list>
/// All by WinEvents, no polling. Apps in exclusive full screen still cover it: Windows gives them the whole display.
/// </summary>
internal sealed class TopmostKeeper : IDisposable
{
    private static readonly nint HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;
    private const uint EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_REORDER = 0x8004;
    private const uint GW_HWNDPREV = 3;
    private const int DWMWA_CLOAKED = 14;
    private const long WS_EX_TOPMOST = 0x8;
    private const int CheckDelayMs = 120, BackOffMs = 5000, MaxRaisesInARow = 5;

    private readonly nint _hwnd;
    private readonly bool _ignoreOwnProcess;
    private readonly Action<string>? _log;
    private readonly Native.WinEventProc _proc; // kept alive while the hooks exist
    private readonly TimerProc _timerProc;
    private readonly List<nint> _hooks = [];
    private nint _timer;
    private int _raises;
    private long _lastRaise;

    /// <param name="ignoreOwnProcess">Dynotch's own windows (region selector, screen search) may cover the island.</param>
    public TopmostKeeper(nint hwnd, bool ignoreOwnProcess = true, Action<string>? log = null)
    {
        _log = log;
        _hwnd = hwnd;
        _ignoreOwnProcess = ignoreOwnProcess;
        _proc = OnEvent;
        _timerProc = OnTimer;
        // Out of context: called on this (UI) thread's message loop.
        foreach (var e in (uint[])[Native.EVENT_SYSTEM_FOREGROUND, EVENT_OBJECT_SHOW, EVENT_OBJECT_REORDER])
        {
            _hooks.Add(Native.SetWinEventHook(e, e, 0, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT));
        }

        Raise();
    }

    /// <summary>
    /// Moves the island to the top of the topmost band. When the window lost its topmost flag, Windows can still believe
    /// it is topmost: the call succeeds and changes nothing. Leaving the band explicitly and entering it again works.
    /// </summary>
    public void Raise()
    {
        Place(HWND_TOPMOST);
        if (!IsTopmost())
        {
            Place(HWND_NOTOPMOST);
            Place(HWND_TOPMOST);
            _log?.Invoke($"Always-on-top was lost; restored: {IsTopmost()}.");
        }
    }

    /// <summary>The island window itself changed (position, order or style): make sure it is still on top.</summary>
    public void CheckSoon() => Schedule(CheckDelayMs);

    private void Place(nint after) =>
        Native.SetWindowPos(_hwnd, after, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private bool IsTopmost() => ((long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    private void OnEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == _hwnd)
        {
            return;
        }

        if (eventType == Native.EVENT_SYSTEM_FOREGROUND)
        {
            Raise();
        }
        else if (hwnd != GetDesktopWindow() && GetAncestor(hwnd, 2) != hwnd)
        {
            return; // a control inside a window, not a window
        }

        Schedule(CheckDelayMs);
    }

    /// <summary>One check for a burst of events; one already pending is enough.</summary>
    private void Schedule(int delay)
    {
        if (_timer == 0 && _hooks.Count > 0)
        {
            _timer = SetTimer(0, 0, (uint)delay, _timerProc);
        }
    }

    private void OnTimer(nint hwnd, uint message, nint id, uint time)
    {
        KillTimer(0, _timer);
        _timer = 0;
        if (!IsCovered())
        {
            return;
        }

        // Another program may insist on being on top too: do not fight it in a loop, try again later.
        var now = Environment.TickCount64;
        _raises = now - _lastRaise < BackOffMs ? _raises + 1 : 1;
        if (_raises > MaxRaisesInARow)
        {
            Schedule(BackOffMs);
            return;
        }

        _lastRaise = now;
        Raise();
    }

    /// <summary>The island lost its topmost flag, or a visible window sits above it over its visible part.</summary>
    internal bool IsCovered()
    {
        if (!Native.IsWindowVisible(_hwnd) || !Native.GetWindowRect(_hwnd, out var area))
        {
            return false;
        }

        if (!IsTopmost())
        {
            return true;
        }

        if (GetWindowRgnBox(_hwnd, out var box) > 0) // relative to the window; the rest of it is not drawn
        {
            area = new Native.RECT { Left = area.Left + box.Left, Top = area.Top + box.Top, Right = area.Left + box.Right, Bottom = area.Top + box.Bottom };
        }

        var steps = 0;
        for (var w = GetWindow(_hwnd, GW_HWNDPREV); w != 0 && steps < 500; w = GetWindow(w, GW_HWNDPREV), steps++)
        {
            if (Native.IsWindowVisible(w) && Native.GetWindowRect(w, out var r)
                && r.Left < area.Right && r.Right > area.Left && r.Top < area.Bottom && r.Bottom > area.Top
                && !MayCover(w))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Menus, tooltips and drag images belong above everything for a moment; cloaked windows are not on screen.</summary>
    private bool MayCover(nint window)
    {
        _ = Native.GetWindowThreadProcessId(window, out var pid);
        if (_ignoreOwnProcess && pid == Environment.ProcessId)
        {
            return true;
        }

        if (DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return true;
        }

        var name = new StringBuilder(64);
        _ = Native.GetClassName(window, name, name.Capacity);
        return name.ToString() is "#32768" or "tooltips_class32" or "ComboLBox" or "SysDragImage" or "Xaml_WindowedPopupClass";
    }

    public void Dispose()
    {
        foreach (var hook in _hooks)
        {
            if (hook != 0)
            {
                Native.UnhookWinEvent(hook);
            }
        }

        _hooks.Clear();
        if (_timer != 0)
        {
            KillTimer(0, _timer);
            _timer = 0;
        }
    }

    private delegate void TimerProc(nint hwnd, uint message, nint id, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetTimer(nint hwnd, nint id, uint milliseconds, TimerProc proc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(nint hwnd, nint id);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(nint hwnd, out Native.RECT box);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
}
