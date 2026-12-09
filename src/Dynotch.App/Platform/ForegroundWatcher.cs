namespace Dynotch.App.Platform;

/// <summary>
/// Tells when the foreground window changes or is maximized/restored/moved (WinEvent hooks, no polling), so the island
/// can tell whether a maximized window sits under it. Callbacks run on the UI thread (out-of-context hooks).
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    private readonly Native.WinEventProc _proc; // kept alive while the hooks exist
    private readonly List<nint> _hooks = [];

    public ForegroundWatcher()
    {
        _proc = OnEvent;
        _hooks.Add(Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, 0, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT));
        _hooks.Add(Native.SetWinEventHook(Native.EVENT_SYSTEM_MINIMIZEEND - 1, Native.EVENT_SYSTEM_MINIMIZEEND, 0, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT));
        _hooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE, 0, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT));
    }

    public event EventHandler? Changed;

    private void OnEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // Location changes come for every object (caret, cursor, controls): only the foreground window itself counts.
        if (eventType == Native.EVENT_OBJECT_LOCATIONCHANGE && (idObject != Native.OBJID_WINDOW || hwnd != Native.GetForegroundWindow()))
        {
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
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
    }
}
