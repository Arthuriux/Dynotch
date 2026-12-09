using System.Text;
using Dynotch.App.Platform;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Dynotch.App.Island;

/// <summary>
/// Stepping aside for what is under the island, e.g. the browser tab in the middle of a maximized window:
/// <list type="bullet">
/// <item>Over a maximized window the resting island becomes a thin line at the edge; resting the pointer on the line
/// for a moment brings it back (passing over it on the way to a tab does not).</item>
/// <item>While Alt is held over the island it lets clicks through: its input region is emptied (the island is not drawn
/// either, so what is under it shows) until Alt is released.</item>
/// </list>
/// </summary>
public sealed partial class IslandWindow
{
    private const double LineHeight = 5;
    private const double LineWidthFactor = 0.5;
    private static readonly TimeSpan LineHoverDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan AltPoll = TimeSpan.FromMilliseconds(60);

    private ForegroundWatcher? _foreground;
    private DispatcherQueueTimer? _lineHoverTimer;
    private DispatcherQueueTimer? _altTimer;
    private bool _overMaximized;
    private bool _pointerInside;
    private bool _altThrough;

    /// <summary>The resting island is a thin line now (Compact or the hidden hover footprint).</summary>
    private bool LineMode => _overMaximized && _settings.Current.Island.YieldToMaximized;

    private void InitializeYield()
    {
        _lineHoverTimer = _dispatcher.CreateTimer();
        _lineHoverTimer.IsRepeating = false;
        _lineHoverTimer.Interval = LineHoverDelay;
        _lineHoverTimer.Tick += (_, _) =>
        {
            if (_pointerInside && !_altThrough)
            {
                _interaction.PointerEntered();
            }
        };

        _altTimer = _dispatcher.CreateTimer();
        _altTimer.Interval = AltPoll;
        _altTimer.Tick += (_, _) => CheckAlt();

        _foreground = new ForegroundWatcher();
        _foreground.Changed += (_, _) => UpdateOverMaximized();
        UpdateOverMaximized();
    }

    private void ShutdownYield()
    {
        _foreground?.Dispose();
        _foreground = null;
        _lineHoverTimer?.Stop();
        _altTimer?.Stop();
    }

    /// <summary>Re-evaluated on every foreground change, maximize/restore and when the setting changes.</summary>
    private void UpdateOverMaximized()
    {
        var over = ForegroundIsMaximizedHere();
        if (over == _overMaximized)
        {
            return;
        }

        _overMaximized = over;
        _log.LogDebug("Maximized window under the island: {Over}.", over);
        if (_shown is IslandPresentation.Compact or IslandPresentation.Hidden)
        {
            ApplyPresentation(_shown, animate: true);
        }
    }

    private bool ForegroundIsMaximizedHere()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == 0 || foreground == Hwnd || !Native.IsWindowVisible(foreground) || Native.IsIconic(foreground) || !Native.IsZoomed(foreground))
        {
            return false;
        }

        var name = new StringBuilder(64);
        _ = Native.GetClassName(foreground, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false; // the desktop and the taskbar
        }

        return Native.MonitorFromWindow(foreground, Native.MONITOR_DEFAULTTONEAREST) == Native.MonitorFromWindow(Hwnd, Native.MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>The line: half the compact width, a few pixels high.</summary>
    private DipSize LineSize()
    {
        var s = _settings.Current.Island;
        return new DipSize(Math.Max(48, CompactWidthSetting() * s.Scale * LineWidthFactor), LineHeight);
    }

    /// <summary>Pointer entered the island. False when the controller must not hear about it (yet).</summary>
    private bool YieldOnPointerEntered()
    {
        _pointerInside = true;
        if (_settings.Current.Island.AltClickThrough)
        {
            _altTimer?.Start();
            if (AltDown())
            {
                StartAltThrough();
                return false;
            }
        }

        if (LineMode && _shown is IslandPresentation.Compact or IslandPresentation.Hidden)
        {
            _lineHoverTimer?.Start(); // only a pointer that rests on the line opens it
            return false;
        }

        return true;
    }

    private void YieldOnPointerExited()
    {
        _pointerInside = false;
        _lineHoverTimer?.Stop();
        if (!_altThrough)
        {
            _altTimer?.Stop();
        }
    }

    private static bool AltDown() => (Native.GetAsyncKeyState(Native.VK_MENU) & 0x8000) != 0;

    private void CheckAlt()
    {
        var down = AltDown() && _settings.Current.Island.AltClickThrough;
        if (down && !_altThrough && _pointerInside)
        {
            StartAltThrough();
        }
        else if (!down && _altThrough)
        {
            _altThrough = false;
            _log.LogDebug("Alt released: the island takes clicks again.");
            SetRegion(_region); // the region it would have had
            if (!_pointerInside)
            {
                _altTimer?.Stop();
            }
        }
    }

    private void StartAltThrough()
    {
        _altThrough = true;
        _lineHoverTimer?.Stop();
        _log.LogDebug("Alt held over the island: clicks go through.");
        ApplyEmptyRegion();
        // The pointer is now over the window below: the island must not stay open for it.
        _pointerInside = false;
        _interaction.PointerExited();
        _altTimer?.Start(); // keeps polling until Alt is released
    }

    private void ApplyEmptyRegion()
    {
        var region = Native.CreateRectRgn(0, 0, 0, 0);
        if (Native.SetWindowRgn(Hwnd, region, true) == 0)
        {
            Native.DeleteObject(region);
        }
    }
}
