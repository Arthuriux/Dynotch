using Dynotch.App.Platform;
using Dynotch.App.Platform.Recording;
using Dynotch.Core.Displays;
using Dynotch.Core.Recording;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.Graphics.Capture;

namespace Dynotch.App.Recording;

/// <summary>
/// UI side of recording: resolves what to record (monitor under the cursor, chosen monitor, system window picker,
/// drawn region), hides Dynotch's own windows from the capture, and opens the library afterwards.
/// </summary>
internal sealed class RecordingController
{
    private readonly RecordingModule _module;
    private readonly SettingsService _settings;
    private readonly Win32DisplayService _displays;
    private readonly DispatcherQueue _dispatcher;
    private readonly ILogger _log;
    private readonly HashSet<nint> _excluded = [];
    private RecordingsWindow? _library;
    private bool _choosing;
    private int _temporaryHolds;

    public RecordingController(RecordingModule module, SettingsService settings, Win32DisplayService displays, DispatcherQueue dispatcher,
        ILogger<RecordingController> log)
    {
        _module = module;
        _settings = settings;
        _displays = displays;
        _dispatcher = dispatcher;
        _log = log;
        _module.StateChanged += (_, state) => _dispatcher.TryEnqueue(() => ApplyExclusion(state != RecordingState.Idle || _temporaryHolds > 0));
        _module.Saved += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_settings.Current.Recording.OpenLibraryAfterRecording)
            {
                ShowLibrary();
            }
        });
    }

    /// <summary>Owner window for the system picker (the island).</summary>
    public nint OwnerWindow { get; set; }

    public RecordingModule Module => _module;

    /// <summary>Registers a Dynotch window that must never appear in recordings (spec §14).</summary>
    public void ExcludeFromCapture(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        _excluded.Add(hwnd);
        if (_module.IsCapturing || _temporaryHolds > 0)
        {
            SetAffinity(hwnd, exclude: true);
        }
    }

    public void ForgetWindow(nint hwnd) => _excluded.Remove(hwnd);

    /// <summary>Hides Dynotch's windows from screen captures until disposed (e.g. while taking a still for screen search).</summary>
    public IDisposable HideFromCapture()
    {
        _temporaryHolds++;
        ApplyExclusion(true);
        return new Hold(this);
    }

    private sealed class Hold(RecordingController owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owner._temporaryHolds--;
            owner.ApplyExclusion(owner._module.IsCapturing || owner._temporaryHolds > 0);
        }
    }

    /// <summary>Shortcut / tray: stop when recording, otherwise record the default target.</summary>
    public void Toggle()
    {
        if (_module.State is RecordingState.Recording or RecordingState.Paused)
        {
            _ = _module.StopRecordingAsync();
        }
        else if (_module.State == RecordingState.Idle)
        {
            _ = StartAsync(_settings.Current.Recording.Target);
        }
    }

    /// <summary>Starts recording <paramref name="target"/>. <paramref name="display"/> picks the monitor for <see cref="CaptureTarget.Monitor"/>.</summary>
    public async Task StartAsync(CaptureTarget target, DisplayInfo? display = null)
    {
        if (_choosing || _module.State != RecordingState.Idle)
        {
            return;
        }

        _choosing = true;
        try
        {
            var source = await ResolveAsync(target, display);
            if (source is null)
            {
                return; // cancelled
            }

            // Hide Dynotch before the first frame is captured.
            ApplyExclusion(true);
            if (!await _module.StartRecordingAsync(source))
            {
                ApplyExclusion(_module.IsCapturing);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not prepare the recording.");
            ApplyExclusion(_module.IsCapturing);
        }
        finally
        {
            _choosing = false;
        }
    }

    public void ShowLibrary()
    {
        if (_library is null)
        {
            _library = new RecordingsWindow(_module.Library, _module);
            MemoryTrim.AfterClose(_library);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_library);
            ExcludeFromCapture(hwnd);
            _library.Closed += (_, _) =>
            {
                ForgetWindow(hwnd);
                _library = null;
            };
        }

        _library.Activate();
        WindowActivation.BringToFront(WinRT.Interop.WindowNative.GetWindowHandle(_library));
    }

    private async Task<CaptureSource?> ResolveAsync(CaptureTarget target, DisplayInfo? display)
    {
        switch (target)
        {
            case CaptureTarget.Window:
            {
                var picker = new GraphicsCapturePicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerWindow);
                var item = await picker.PickSingleItemAsync();
                return item is null ? null : WindowsCaptureSource.ForItem(item);
            }

            case CaptureTarget.Region:
            {
                var screen = _displays.GetDisplayUnderCursor() ?? _displays.GetDisplays().FirstOrDefault();
                if (screen is null)
                {
                    return null;
                }

                var rect = await RegionSelector.PickAsync(screen);
                if (rect is null)
                {
                    return null;
                }

                await Task.Delay(200); // let the overlay disappear from the screen
                return WindowsCaptureSource.ForRegion(MonitorHandle(screen), rect.Value);
            }

            default:
            {
                var screen = (target == CaptureTarget.Monitor ? display : null)
                             ?? _displays.GetDisplayUnderCursor()
                             ?? _displays.GetDisplays().FirstOrDefault();
                return screen is null ? null : WindowsCaptureSource.ForMonitor(target, MonitorHandle(screen), screen.Index);
            }
        }
    }

    private static nint MonitorHandle(DisplayInfo display)
    {
        var b = display.Bounds;
        return Native.MonitorFromPoint(new Native.POINT { X = b.X + (b.Width / 2), Y = b.Y + (b.Height / 2) }, Native.MONITOR_DEFAULTTONEAREST);
    }

    private void ApplyExclusion(bool exclude)
    {
        foreach (var hwnd in _excluded)
        {
            SetAffinity(hwnd, exclude);
        }
    }

    private void SetAffinity(nint hwnd, bool exclude)
    {
        if (!Native.SetWindowDisplayAffinity(hwnd, exclude ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE))
        {
            // Windows 10 before 2004 has no WDA_EXCLUDEFROMCAPTURE.
            _log.LogWarning("SetWindowDisplayAffinity failed for {Hwnd} (error {Error}).", hwnd, System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
    }
}
