using Dynotch.App.Platform;
using Dynotch.App.Platform.ScreenSearch;
using Dynotch.App.Recording;
using Dynotch.Core.ScreenSearch;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Dynotch.App.ScreenSearch;

/// <summary>Starts screen search: freezes the monitor under the pointer (without Dynotch in it) and opens the overlay.</summary>
internal sealed class ScreenSearchController(
    ScreenSearchAnalyzer analyzer,
    SettingsService settings,
    Win32DisplayService displays,
    RecordingController capture,
    ILogger<ScreenSearchController> log)
{
    private ScreenSearchWindow? _window;

    /// <summary>Pictures\Dynotch unless the user chose another folder.</summary>
    public string SaveFolder
    {
        get
        {
            var configured = settings.Current.ScreenSearch.SaveFolder;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured;
            }

            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(pictures))
            {
                pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            }

            return Path.Combine(pictures, "Dynotch");
        }
    }

    public async Task StartAsync()
    {
        if (_window is not null)
        {
            _window.Activate();
            return;
        }

        var display = displays.GetDisplayUnderCursor() ?? displays.GetDisplays().FirstOrDefault();
        if (display is null)
        {
            return;
        }

        try
        {
            Core.ScreenSearch.ScreenImage image;
            using (capture.HideFromCapture())
            {
                await Task.Delay(120); // let the island finish collapsing
                image = await Task.Run(() => ScreenGrabber.Capture(display.Bounds));
            }

            _window = new ScreenSearchWindow(display, image, analyzer, settings, SaveFolder);
            MemoryTrim.AfterClose(_window); // the frozen screenshot is several MB
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            capture.ExcludeFromCapture(hwnd);
            _window.Closed += (_, _) =>
            {
                capture.ForgetWindow(hwnd);
                _window = null;
            };
            log.LogInformation("Screen search opened on {Device}.", display.DeviceName);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Screen search could not start.");
        }
    }
}
