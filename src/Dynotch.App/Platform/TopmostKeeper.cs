namespace Dynotch.App.Platform;

/// <summary>
/// Keeps the island above every normal window. Being topmost once is not enough: another topmost window (overlays,
/// taskbar tools, wallpaper apps) that is activated later goes above it, and nothing puts the island back. On every
/// foreground change (a WinEvent, no polling) the island is moved to the top of the topmost band again, without being
/// activated or shown. Apps in exclusive full screen still cover it: Windows gives them the whole display.
/// </summary>
internal sealed class TopmostKeeper : IDisposable
{
    private static readonly nint HWND_TOPMOST = -1;

    private readonly nint _hwnd;
    private readonly Native.WinEventProc _proc; // kept alive while the hook exists
    private nint _hook;

    public TopmostKeeper(nint hwnd)
    {
        _hwnd = hwnd;
        _proc = OnForegroundChanged;
        // Out of context: called on this (UI) thread's message loop.
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, 0, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        Raise();
    }

    /// <summary>Moves the island to the top of the topmost band (and restores the flag if something removed it).</summary>
    public void Raise() =>
        Native.SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private void OnForegroundChanged(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd != _hwnd)
        {
            Raise();
        }
    }

    public void Dispose()
    {
        if (_hook != 0)
        {
            Native.UnhookWinEvent(_hook);
            _hook = 0;
        }
    }
}
