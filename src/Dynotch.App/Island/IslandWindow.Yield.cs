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
    private const double LineHotHeight = 9;
    private const double LineWidthFactor = 0.5;
    private const double LineHotWidthFactor = 0.62;
    private static readonly TimeSpan AltPoll = TimeSpan.FromMilliseconds(60);

    private ForegroundWatcher? _foreground;
    private DispatcherQueueTimer? _lineHoverTimer;
    private DispatcherQueueTimer? _altTimer;
    private bool _overMaximized;
    private bool _pointerInside;
    private bool _altThrough;
    private bool _lineHot; // the pointer rests on the line: it grows a little while the hover delay runs
    private readonly Dictionary<uint, string> _processNames = [];

    /// <summary>The resting island is a thin line now (Compact or the hidden hover footprint).</summary>
    private bool LineMode => _overMaximized && _settings.Current.Island.YieldToMaximized;

    private void InitializeYield()
    {
        _lineHoverTimer = _dispatcher.CreateTimer();
        _lineHoverTimer.IsRepeating = false;
        _lineHoverTimer.Tick += (_, _) =>
        {
            _lineHot = false;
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

    /// <summary>The foreground window is maximized or full screen on the island's monitor, and is one of the chosen apps.</summary>
    private bool ForegroundIsMaximizedHere()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == 0 || foreground == Hwnd || !Native.IsWindowVisible(foreground) || Native.IsIconic(foreground))
        {
            return false;
        }

        var monitor = Native.MonitorFromWindow(foreground, Native.MONITOR_DEFAULTTONEAREST);
        if (monitor != Native.MonitorFromWindow(Hwnd, Native.MONITOR_DEFAULTTONEAREST) || !(Native.IsZoomed(foreground) || CoversMonitor(foreground, monitor)))
        {
            return false;
        }

        var name = new StringBuilder(64);
        _ = Native.GetClassName(foreground, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false; // the desktop and the taskbar
        }

        var s = _settings.Current.Island;
        return YieldRules.Applies(s.YieldApps, s.YieldAppList, ProcessName(HostedWindow(foreground)));
    }

    /// <summary>
    /// Store apps (Configuración, Calculadora, Fotos…) live inside a frame window that belongs to
    /// ApplicationFrameHost; the app itself owns the CoreWindow inside it.
    /// </summary>
    private static nint HostedWindow(nint window)
    {
        var name = new StringBuilder(64);
        if (Native.GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "ApplicationFrameWindow")
        {
            return window;
        }

        var core = Native.FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
        return core != 0 ? core : window;
    }

    /// <summary>Full screen (a browser video, a game in a borderless window): the window covers the whole monitor.</summary>
    private static bool CoversMonitor(nint window, nint monitor)
    {
        var info = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>() };
        if (!Native.GetWindowRect(window, out var r) || !Native.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        var m = info.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    /// <summary>"chrome" for a Chrome window (cached per process: foreground changes are frequent).</summary>
    private string? ProcessName(nint window)
    {
        _ = Native.GetWindowThreadProcessId(window, out var pid);
        if (pid == 0)
        {
            return null;
        }

        if (_processNames.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            if (_processNames.Count > 64)
            {
                _processNames.Clear();
            }

            return _processNames[pid] = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Settings changed (apps or the option itself): the line may start or stop applying.</summary>
    private void RefreshYield()
    {
        _processNames.Clear();
        UpdateOverMaximized();
    }

    /// <summary>The chosen line color, or the theme accent.</summary>
    private Dynotch.Core.Themes.ThemeColor LineColor()
    {
        var accent = _themes.Effective.AccentColor;
        var chosen = _settings.Current.Island.LineColor;
        return string.IsNullOrWhiteSpace(chosen) ? accent : Dynotch.Core.Themes.ThemeColor.Parse(chosen, accent);
    }

    /// <summary>The line: half the compact width, a few pixels high.</summary>
    private DipSize LineSize()
    {
        var s = _settings.Current.Island;
        var factor = _lineHot ? LineHotWidthFactor : LineWidthFactor;
        return new DipSize(Math.Max(48, CompactWidthSetting() * s.Scale * factor), _lineHot ? LineHotHeight : LineHeight);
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
            if (_lineHoverTimer is { } timer)
            {
                timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.Island.LineDelayMs, 0, 3000));
                timer.Start(); // only a pointer that rests on the line opens it
            }

            _lineHot = true;          // meanwhile the line grows a little: "it is here, keep resting"
            ApplyPresentation(_shown, animate: true);
            return false;
        }

        return true;
    }

    private void YieldOnPointerExited()
    {
        _pointerInside = false;
        _lineHoverTimer?.Stop();
        if (_lineHot)
        {
            _lineHot = false;
            ApplyPresentation(_shown, animate: true);
        }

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
