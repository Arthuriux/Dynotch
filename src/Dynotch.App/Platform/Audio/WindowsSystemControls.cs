using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Dynotch.Core.ControlCenter;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.Devices.Radios;
using RadioKind = Dynotch.Core.ControlCenter.RadioKind;

namespace Dynotch.App.Platform.Audio;

/// <summary>
/// Windows side of the control center: brightness (WMI for built-in panels, DDC/CI for external monitors), dark mode,
/// Wi‑Fi / Bluetooth radios and system actions. Every call is guarded: an unsupported feature reports "unavailable".
/// </summary>
internal sealed partial class WindowsSystemControls : ISystemControls
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly ILogger _logger;
    private readonly SemaphoreSlim _brightnessLock = new(1, 1);
    private int _pendingBrightness = -1;

    public WindowsSystemControls(ILogger<WindowsSystemControls> logger) => _logger = logger;

    // ------------------------------------------------------------ brightness

    public Task<int?> GetBrightnessAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        await _brightnessLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return WmiBrightness() ?? DdcBrightness();
        }
        finally
        {
            _brightnessLock.Release();
        }
    }, cancellationToken);

    /// <summary>
    /// DDC/CI takes ~50 ms per monitor, so while a slider moves only the last value is applied ("latest wins").
    /// </summary>
    public async Task<bool> SetBrightnessAsync(int percent, CancellationToken cancellationToken = default)
    {
        Interlocked.Exchange(ref _pendingBrightness, Math.Clamp(percent, 0, 100));
        if (!await _brightnessLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return true; // the running loop picks the new value up
        }

        try
        {
            var ok = true;
            await Task.Run(() =>
            {
                int value;
                while ((value = Interlocked.Exchange(ref _pendingBrightness, -1)) >= 0)
                {
                    ok = SetWmiBrightness(value) | SetDdcBrightness(value);
                }
            }, cancellationToken).ConfigureAwait(false);
            return ok;
        }
        finally
        {
            _brightnessLock.Release();
        }
    }

    private int? WmiBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (var o in searcher.Get())
            {
                using (o)
                {
                    return Convert.ToInt32(o["CurrentBrightness"], System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            // No built-in panel (desktop PCs): expected.
        }

        return null;
    }

    private bool SetWmiBrightness(int percent)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            var any = false;
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    o.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)percent]);
                    any = true;
                }
            }

            return any;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private int? DdcBrightness()
    {
        int? result = null;
        ForEachPhysicalMonitor(handle =>
        {
            if (result is null && GetMonitorBrightness(handle, out var min, out var current, out var max) && max > min)
            {
                result = (int)Math.Round((current - min) * 100.0 / (max - min));
            }
        });
        return result;
    }

    private bool SetDdcBrightness(int percent)
    {
        var any = false;
        ForEachPhysicalMonitor(handle =>
        {
            if (GetMonitorBrightness(handle, out var min, out _, out var max) && max > min)
            {
                any |= SetMonitorBrightness(handle, (uint)(min + Math.Round((max - min) * percent / 100.0)));
            }
        });
        return any;
    }

    private void ForEachPhysicalMonitor(Action<nint> action)
    {
        var monitors = new List<nint>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            monitors.Add(m);
            return true;
        }, 0);

        foreach (var monitor in monitors)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0)
            {
                continue;
            }

            var physical = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical))
            {
                continue;
            }

            try
            {
                foreach (var p in physical)
                {
                    try
                    {
                        action(p.hPhysicalMonitor);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "DDC/CI call failed for {Monitor}.", p.szPhysicalMonitorDescription);
                    }
                }
            }
            finally
            {
                DestroyPhysicalMonitors(count, physical);
            }
        }
    }

    // ------------------------------------------------------------ dark mode

    public bool? IsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int light ? light == 0 : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Theme could not be read.");
            return null;
        }
    }

    /// <summary>The same two values Settings → Personalization → Colors writes, then the change broadcast it sends.</summary>
    public bool SetDarkMode(bool dark)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey);
            var value = dark ? 0 : 1;
            key.SetValue("AppsUseLightTheme", value, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", value, RegistryValueKind.DWord);
            // Apps (and Explorer) re-read the theme on this broadcast; off the UI thread, hung windows are skipped.
            _ = Task.Run(() => SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "ImmersiveColorSet",
                SMTO_ABORTIFHUNG, 1000, out _));
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Theme could not be changed.");
            return false;
        }
    }

    // ------------------------------------------------------------ radios

    public async Task<bool?> GetRadioAsync(RadioKind kind, CancellationToken cancellationToken = default)
    {
        try
        {
            return await FindRadioAsync(kind).ConfigureAwait(false) is { } radio ? radio.State == RadioState.On : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Radio {Kind} could not be read.", kind);
            return null;
        }
    }

    public async Task<bool> SetRadioAsync(RadioKind kind, bool on, CancellationToken cancellationToken = default)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed || await FindRadioAsync(kind).ConfigureAwait(false) is not { } radio)
            {
                return false;
            }

            var status = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
            if (status != RadioAccessStatus.Allowed)
            {
                _logger.LogInformation("Windows did not allow changing the {Kind} radio ({Status}).", kind, status);
            }

            return status == RadioAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Radio {Kind} could not be changed.", kind);
            return false;
        }
    }

    private static async Task<Radio?> FindRadioAsync(RadioKind kind)
    {
        var wanted = kind == RadioKind.WiFi ? Windows.Devices.Radios.RadioKind.WiFi : Windows.Devices.Radios.RadioKind.Bluetooth;
        var radios = await Radio.GetRadiosAsync();
        return radios.FirstOrDefault(r => r.Kind == wanted);
    }

    // ------------------------------------------------------------ actions

    public bool Execute(SystemAction action)
    {
        var system = Environment.SystemDirectory;
        switch (action)
        {
            case SystemAction.Lock:
                return LockWorkStation();
            case SystemAction.Sleep:
                return SetSuspendState(false, false, false);
            case SystemAction.Shutdown:
                // "/hybrid" = what the Start menu does (fast startup).
                return Run(Path.Combine(system, "shutdown.exe"), "/s /hybrid /t 0");
            case SystemAction.Restart:
                return Run(Path.Combine(system, "shutdown.exe"), "/r /t 0");
            case SystemAction.SignOut:
                return ExitWindowsEx(EWX_LOGOFF, SHTDN_REASON_FLAG_PLANNED);
            case SystemAction.Screenshot:
                return Shell("ms-screenclip:");
            case SystemAction.OpenSettings:
                return Shell("ms-settings:");
            case SystemAction.OpenTaskManager:
                return Shell(Path.Combine(system, "taskmgr.exe"));
            case SystemAction.OpenExplorer:
                return Shell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            case SystemAction.OpenSoundSettings:
                return Shell("ms-settings:sound");
            case SystemAction.OpenCameraSettings:
                return Shell("ms-settings:privacy-webcam");
            case SystemAction.OpenMicrophoneSettings:
                return Shell("ms-settings:privacy-microphone");
            case SystemAction.OpenNetworkSettings:
                return Shell("ms-settings:network-wifi");
            case SystemAction.OpenBluetoothSettings:
                return Shell("ms-settings:bluetooth");
            case SystemAction.OpenDisplaySettings:
                return Shell("ms-settings:display");
            default:
                return false;
        }
    }

    private bool Shell(string target)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open {Target}.", target);
            return false;
        }
    }

    private bool Run(string exe, string arguments)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true });
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not run {Exe}.", exe);
            return false;
        }
    }

    // ------------------------------------------------------------ native

    private const uint WM_SETTINGCHANGE = 0x001A;
    private static readonly nint HWND_BROADCAST = 0xFFFF;
    private const uint EWX_LOGOFF = 0;
    private const uint SHTDN_REASON_FLAG_PLANNED = 0x80000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public nint hPhysicalMonitor;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    private delegate bool MonitorEnumProc(nint monitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(nint monitor, out uint minimum, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(nint monitor, uint brightness);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);

    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
}
