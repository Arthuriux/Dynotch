using Dynotch.Core.Displays;
using Microsoft.UI.Dispatching;

namespace Dynotch.App.Platform;

/// <summary>
/// Resolves which monitor hosts the island and notifies when that changes. The follow-cursor mode polls
/// cheaply (twice a second, only while that mode is active); follow-active-window is event driven (WinEvent hook).
/// </summary>
internal sealed class MonitorTracker : IDisposable
{
    private static readonly TimeSpan CursorPollInterval = TimeSpan.FromMilliseconds(500);

    private readonly Win32DisplayService _displays;
    private readonly nint _ownWindow;
    private readonly DispatcherQueueTimer _cursorTimer;
    private readonly Native.WinEventProc _winEventProc;
    private nint _hook;
    private MonitorMode _mode;
    private string _specific = string.Empty;
    private DisplayInfo? _candidate;

    public MonitorTracker(Win32DisplayService displays, DispatcherQueue dispatcher, nint ownWindow)
    {
        _displays = displays;
        _ownWindow = ownWindow;
        _cursorTimer = dispatcher.CreateTimer();
        _cursorTimer.Interval = CursorPollInterval;
        _cursorTimer.Tick += (_, _) => UpdateCandidate(_displays.GetDisplayUnderCursor());
        _winEventProc = OnForegroundChanged;
    }

    /// <summary>Raised when the dynamic candidate monitor changes.</summary>
    public event EventHandler? CandidateChanged;

    public void Configure(MonitorMode mode, string specificDeviceName)
    {
        _mode = mode;
        _specific = specificDeviceName;

        if (mode == MonitorMode.FollowCursor)
        {
            _candidate = _displays.GetDisplayUnderCursor();
            _cursorTimer.Start();
        }
        else
        {
            _cursorTimer.Stop();
        }

        if (mode == MonitorMode.FollowActiveWindow)
        {
            if (_hook == 0)
            {
                _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, 0, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            }

            _candidate = _displays.GetDisplayForWindow(Native.GetForegroundWindow());
        }
        else
        {
            Unhook();
        }
    }

    public DisplayInfo? Resolve() => MonitorSelector.Select(_displays.GetDisplays(), _mode, _specific, _candidate);

    private void OnForegroundChanged(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == 0 || hwnd == _ownWindow)
        {
            return;
        }

        UpdateCandidate(_displays.GetDisplayForWindow(hwnd));
    }

    private void UpdateCandidate(DisplayInfo? next)
    {
        if (next is null || next.DeviceName == _candidate?.DeviceName)
        {
            return;
        }

        _candidate = next;
        CandidateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Unhook()
    {
        if (_hook != 0)
        {
            Native.UnhookWinEvent(_hook);
            _hook = 0;
        }
    }

    public void Dispose()
    {
        _cursorTimer.Stop();
        Unhook();
    }
}
