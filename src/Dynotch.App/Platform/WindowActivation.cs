namespace Dynotch.App.Platform;

/// <summary>
/// Brings a window to the foreground in response to a user action.
/// </summary>
/// <remarks>
/// The island never activates (WS_EX_NOACTIVATE), so Windows' foreground-lock rules often refuse a plain
/// <c>SetForegroundWindow</c> for windows opened from it (e.g. Settings) and they end up behind the active app.
/// Only call this as the direct result of a user click/command.
/// </remarks>
internal static class WindowActivation
{
    private const int SW_RESTORE = 9;
    private const int SW_SHOW = 5;
    private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_SHOWWINDOW = 0x0040;
    private const long WS_EX_TOPMOST = 0x8;
    private static readonly nint HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;

    /// <returns>True when the window ended up in the foreground.</returns>
    public static bool BringToFront(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        Native.ShowWindow(hwnd, Native.IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
        if (Native.SetForegroundWindow(hwnd) && Native.GetForegroundWindow() == hwnd)
        {
            return true;
        }

        // Share the foreground thread's input state for a moment so the request is honoured.
        var foreground = Native.GetForegroundWindow();
        var foregroundThread = Native.GetWindowThreadProcessId(foreground, out _);
        var ownThread = Native.GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != ownThread
                       && Native.AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                Native.AttachThreadInput(ownThread, foregroundThread, false);
            }
        }

        if (Native.GetForegroundWindow() == hwnd)
        {
            return true;
        }

        // Last resort: at least raise it above other windows. A window that was already topmost (the island, region
        // selector, screen search) stays topmost; only a normal window is put back among normal windows.
        var wasTopmost = ((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        Native.SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        if (!wasTopmost)
        {
            Native.SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        }

        return false;
    }
}
