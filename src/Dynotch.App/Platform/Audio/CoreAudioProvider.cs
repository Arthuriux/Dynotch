using System.Runtime.InteropServices;
using Dynotch.Core.Abstractions;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;

namespace Dynotch.App.Platform.Audio;

/// <summary>
/// Windows Core Audio (through NAudio): devices, default device, volume and mute, with change notifications.
/// Changing the default device uses <see cref="PolicyConfig"/>, the only way Windows offers (see there).
/// </summary>
internal sealed class CoreAudioProvider : IAudioProvider, DeviceNotifications.IMMNotificationClient, IDisposable
{
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly MMDeviceEnumerator _enumerator;
    private readonly DeviceNotifications.IMMDeviceEnumerator? _notifier;
    private readonly Dictionary<AudioFlow, (MMDevice Device, AudioEndpointVolumeNotificationDelegate Handler)> _watched = [];
    private int _refreshQueued;
    private bool _disposed;

    public CoreAudioProvider(ILogger<CoreAudioProvider> logger)
    {
        _logger = logger;
        _enumerator = new MMDeviceEnumerator();
        try
        {
            _notifier = (DeviceNotifications.IMMDeviceEnumerator)new DeviceNotifications.MMDeviceEnumeratorComObject();
            Marshal.ThrowExceptionForHR(_notifier.RegisterEndpointNotificationCallback(this));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Audio device notifications are unavailable.");
        }

        Rewatch();
    }

    public event EventHandler? DevicesChanged;

    public event EventHandler<AudioFlow>? LevelChanged;

    public IReadOnlyList<AudioEndpoint> GetDevices(AudioFlow flow)
    {
        try
        {
            lock (_gate)
            {
                var defaultId = DefaultDevice(flow)?.ID;
                return _enumerator.EnumerateAudioEndPoints(Map(flow), DeviceState.Active)
                    .Select(d => new AudioEndpoint(d.ID, d.FriendlyName, d.ID == defaultId))
                    .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Audio devices could not be listed.");
            return [];
        }
    }

    public AudioLevel? GetLevel(AudioFlow flow)
    {
        try
        {
            lock (_gate)
            {
                if (!_watched.TryGetValue(flow, out var w))
                {
                    return null;
                }

                var volume = w.Device.AudioEndpointVolume;
                return new AudioLevel(w.Device.ID, w.Device.FriendlyName, volume.MasterVolumeLevelScalar, volume.Mute);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Volume could not be read.");
            return null;
        }
    }

    public void SetVolume(AudioFlow flow, float volume)
    {
        try
        {
            lock (_gate)
            {
                if (_watched.TryGetValue(flow, out var w))
                {
                    w.Device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Volume could not be changed.");
        }
    }

    public void SetMuted(AudioFlow flow, bool muted)
    {
        try
        {
            lock (_gate)
            {
                if (_watched.TryGetValue(flow, out var w))
                {
                    w.Device.AudioEndpointVolume.Mute = muted;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mute could not be changed.");
        }
    }

    public bool TrySetDefault(string endpointId)
    {
        if (!PolicyConfig.TrySetDefault(endpointId, _logger))
        {
            return false;
        }

        // Confirm: the call can "succeed" without effect on unusual systems.
        Rewatch();
        lock (_gate)
        {
            return _watched.Values.Any(w => w.Device.ID == endpointId);
        }
    }

    // ------------------------------------------------------------ watching the default devices

    private MMDevice? DefaultDevice(AudioFlow flow)
    {
        var dataFlow = Map(flow);
        return _enumerator.HasDefaultAudioEndpoint(dataFlow, Role.Multimedia)
            ? _enumerator.GetDefaultAudioEndpoint(dataFlow, Role.Multimedia)
            : null;
    }

    /// <summary>Follows the current default devices (volume notifications are per device).</summary>
    private void Rewatch()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var flow in new[] { AudioFlow.Output, AudioFlow.Input })
            {
                MMDevice? device;
                try
                {
                    device = DefaultDevice(flow);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Default {Flow} device could not be read.", flow);
                    device = null;
                }

                if (_watched.TryGetValue(flow, out var old))
                {
                    if (device is not null && old.Device.ID == device.ID)
                    {
                        device.Dispose();
                        continue;
                    }

                    Unwatch(old);
                    _watched.Remove(flow);
                }

                if (device is null)
                {
                    continue;
                }

                var f = flow;
                AudioEndpointVolumeNotificationDelegate handler = _ => LevelChanged?.Invoke(this, f);
                try
                {
                    device.AudioEndpointVolume.OnVolumeNotification += handler;
                    _watched[flow] = (device, handler);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Volume notifications unavailable for {Device}.", device.FriendlyName);
                    device.Dispose();
                }
            }
        }
    }

    private static void Unwatch((MMDevice Device, AudioEndpointVolumeNotificationDelegate Handler) w)
    {
        try
        {
            w.Device.AudioEndpointVolume.OnVolumeNotification -= w.Handler;
        }
        catch (Exception)
        {
            // The device may be gone already.
        }

        w.Device.Dispose();
    }

    /// <summary>
    /// Device notifications arrive on a Core Audio thread that must not call back into Core Audio (documented
    /// deadlock), so the work moves to the pool; bursts (unplugging a headset raises several) collapse into one.
    /// </summary>
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            Interlocked.Exchange(ref _refreshQueued, 0);
            try
            {
                Rewatch();
                DevicesChanged?.Invoke(this, EventArgs.Empty);
                LevelChanged?.Invoke(this, AudioFlow.Output);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Audio refresh failed.");
            }
        });
    }

    int DeviceNotifications.IMMNotificationClient.OnDeviceStateChanged(string deviceId, int newState)
    {
        QueueRefresh();
        return 0;
    }

    int DeviceNotifications.IMMNotificationClient.OnDeviceAdded(string deviceId)
    {
        QueueRefresh();
        return 0;
    }

    int DeviceNotifications.IMMNotificationClient.OnDeviceRemoved(string deviceId)
    {
        QueueRefresh();
        return 0;
    }

    int DeviceNotifications.IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
    {
        if (role == (int)Role.Multimedia)
        {
            QueueRefresh();
        }

        return 0;
    }

    int DeviceNotifications.IMMNotificationClient.OnPropertyValueChanged(string deviceId, DeviceNotifications.PropertyKey key) => 0;

    private static DataFlow Map(AudioFlow flow) => flow == AudioFlow.Input ? DataFlow.Capture : DataFlow.Render;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var w in _watched.Values)
            {
                Unwatch(w);
            }

            _watched.Clear();
        }

        if (_notifier is not null)
        {
            try
            {
                _notifier.UnregisterEndpointNotificationCallback(this);
            }
            catch (Exception)
            {
            }

            Marshal.ReleaseComObject(_notifier);
        }

        _enumerator.Dispose();
    }
}

/// <summary>
/// Sets the default audio endpoint. Windows has no public API for this; <c>IPolicyConfig</c> is the interface its own
/// Sound control panel uses, unchanged since Windows 7 and relied on by tools such as EarTrumpet and SoundSwitch.
/// Any failure is reported (the caller then opens the sound settings) and never thrown.
/// </summary>
internal static class PolicyConfig
{
    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2,
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Only SetDefaultEndpoint is called; the others keep the vtable order.
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, nint format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool isDefault, nint format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, nint endpointFormat, nint mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool isDefault, nint defaultPeriod, nint minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, nint period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, nint mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, nint mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool fxStore, nint key, nint value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool fxStore, nint key, nint value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool visible);
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    public static bool TrySetDefault(string endpointId, ILogger logger)
    {
        object? client = null;
        try
        {
            client = new PolicyConfigClient();
            if (client is not IPolicyConfig policy)
            {
                logger.LogWarning("IPolicyConfig is not available on this Windows.");
                return false;
            }

            foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
            {
                var hr = policy.SetDefaultEndpoint(endpointId, role);
                if (hr < 0)
                {
                    logger.LogWarning("SetDefaultEndpoint({Role}) failed: 0x{Hr:X8}.", role, hr);
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The default audio device could not be changed.");
            return false;
        }
        finally
        {
            if (client is not null && Marshal.IsComObject(client))
            {
                Marshal.ReleaseComObject(client);
            }
        }
    }
}

/// <summary>
/// Core Audio device notifications (mmdeviceapi.h), declared here because NAudio keeps its own copy internal. Only the
/// registration methods of <c>IMMDeviceEnumerator</c> are used; the others keep the vtable order.
/// </summary>
internal static class DeviceNotifications
{
    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out nint endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out nint device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumeratorComObject
    {
    }
}
