using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Dynotch.Core.Privacy;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using Dynotch.App.Platform.Audio;
using NAudio.CoreAudioApi.Interfaces;

namespace Dynotch.App.Platform.Privacy;

/// <summary>
/// Who is capturing right now, straight from the documented capture APIs (newer Windows builds stopped updating the
/// consent store in the registry: they keep the usage in a protected database instead).
/// <list type="bullet">
/// <item>Microphone: Core Audio sessions on every capture endpoint; an active, non-system session is a process
/// recording. Session creation and state changes are pushed by Windows.</item>
/// <item>Camera: Media Foundation's sensor activity monitor (<c>MFCreateSensorActivityMonitor</c>, Windows 10 1903+),
/// which reports the processes streaming from each camera.</item>
/// </list>
/// No polling. Everything is best effort: a failure only disables that source.
/// </summary>
internal sealed partial class LiveCaptureMonitor : IDisposable
{
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly Dictionary<(PrivacyResource, int), DateTimeOffset> _firstSeen = [];
    private MMDeviceEnumerator? _enumerator;
    private DeviceNotifications.IMMDeviceEnumerator? _rawEnumerator;
    private EndpointNotifications? _endpointNotifications;
    private SessionNotifications? _sessionNotifications;
    private readonly List<(AudioSessionManager Reader, IAudioSessionManager2? Notifier)> _managers = [];
    private readonly List<(AudioSessionControl Session, SessionEvents Events)> _sessions = [];
    private CameraCallback? _cameraCallback;
    private IMFSensorActivityMonitor? _cameraMonitor;
    private bool _mfStarted;
    private HashSet<int> _cameraProcesses = [];
    private bool _running;

    public LiveCaptureMonitor(ILogger logger) => _logger = logger;

    /// <summary>A capture started or stopped, or a device came or went. Raised on a background thread.</summary>
    public event EventHandler? Changed;

    public void Start()
    {
        // Core Audio session notifications must be registered from the multithreaded apartment.
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            Task.Run(StartCore).Wait();
            return;
        }

        StartCore();
    }

    private void StartCore()
    {
        lock (_gate)
        {
            if (_running)
            {
                return;
            }

            _running = true;
            StartAudio();
            StartCamera();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
            StopAudio();
            StopCamera();
            _firstSeen.Clear();
        }
    }

    /// <summary>Processes capturing now, with the time each was first seen capturing.</summary>
    public IReadOnlyList<(PrivacyResource Resource, int ProcessId, DateTimeOffset Since)> Snapshot()
    {
        lock (_gate)
        {
            if (!_running)
            {
                return [];
            }

            var now = new HashSet<(PrivacyResource, int)>();
            foreach (var pid in AudioCapturingProcesses())
            {
                now.Add((PrivacyResource.Microphone, pid));
            }

            foreach (var pid in _cameraProcesses)
            {
                now.Add((PrivacyResource.Camera, pid));
            }

            foreach (var gone in _firstSeen.Keys.Where(k => !now.Contains(k)).ToList())
            {
                _firstSeen.Remove(gone);
            }

            var result = new List<(PrivacyResource, int, DateTimeOffset)>();
            foreach (var key in now)
            {
                if (!_firstSeen.TryGetValue(key, out var since))
                {
                    since = DateTimeOffset.Now;
                    _firstSeen[key] = since;
                }

                result.Add((key.Item1, key.Item2, since));
            }

            return result;
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Capture change handler failed.");
        }
    }

    // ------------------------------------------------------------ microphone

    private void StartAudio()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _rawEnumerator = (DeviceNotifications.IMMDeviceEnumerator)new DeviceNotifications.MMDeviceEnumeratorComObject();
            _endpointNotifications = new EndpointNotifications(this);
            _sessionNotifications = new SessionNotifications(this);
            Marshal.ThrowExceptionForHR(_rawEnumerator.RegisterEndpointNotificationCallback(_endpointNotifications));
            AttachEndpoints();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Microphone capture sessions are unavailable.");
            StopAudio();
        }
    }

    /// <summary>Subscribes to session creation and to the state of every session, on every active capture endpoint.</summary>
    private void AttachEndpoints()
    {
        if (_enumerator is null || _rawEnumerator is null)
        {
            return;
        }

        foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            try
            {
                var reader = device.AudioSessionManager;
                _managers.Add((reader, NotifierFor(device.ID)));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Capture endpoint skipped.");
            }
        }

        TrackSessions();
    }

    /// <summary>
    /// IAudioSessionManager2 of a device with this monitor registered for new sessions (NAudio keeps that part
    /// internal). Windows sends creation notifications only after one session enumeration, done here.
    /// </summary>
    private IAudioSessionManager2? NotifierFor(string deviceId)
    {
        if (_rawEnumerator is null || _sessionNotifications is null || _rawEnumerator.GetDevice(deviceId, out var raw) < 0 || raw == 0)
        {
            return null;
        }

        try
        {
            var device = (IMMDevice)Marshal.GetObjectForIUnknown(raw);
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, CLSCTX_ALL, 0, out var activated) < 0 || activated is not IAudioSessionManager2 manager)
            {
                return null;
            }

            if (manager.GetSessionEnumerator(out var sessions) >= 0 && sessions != 0)
            {
                Marshal.Release(sessions);
            }

            return manager.RegisterSessionNotification(_sessionNotifications) >= 0 ? manager : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No session notifications for a capture endpoint.");
            return null;
        }
        finally
        {
            Marshal.Release(raw);
        }
    }

    /// <summary>(Re)registers state events on every non-system session.</summary>
    private void TrackSessions()
    {
        UntrackSessions();
        foreach (var (reader, _) in _managers)
        {
            try
            {
                reader.RefreshSessions();
                var sessions = reader.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try
                    {
                        if (session.IsSystemSoundsSession)
                        {
                            session.Dispose();
                            continue;
                        }

                        var events = new SessionEvents(this);
                        session.RegisterEventClient(events);
                        _sessions.Add((session, events));
                    }
                    catch (Exception)
                    {
                        session.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Capture sessions could not be tracked.");
            }
        }
    }

    private void UntrackSessions()
    {
        foreach (var (session, events) in _sessions)
        {
            try
            {
                session.UnRegisterEventClient(events);
            }
            catch (Exception)
            {
                // Device already gone.
            }

            session.Dispose();
        }

        _sessions.Clear();
    }

    private void DetachEndpoints()
    {
        UntrackSessions();
        foreach (var (reader, notifier) in _managers)
        {
            if (notifier is not null && _sessionNotifications is not null)
            {
                try
                {
                    notifier.UnregisterSessionNotification(_sessionNotifications);
                }
                catch (Exception)
                {
                    // Device already gone.
                }

                Marshal.ReleaseComObject(notifier);
            }

            reader.Dispose();
        }

        _managers.Clear();
    }

    private IEnumerable<int> AudioCapturingProcesses()
    {
        var pids = new HashSet<int>();
        foreach (var (reader, _) in _managers)
        {
            try
            {
                reader.RefreshSessions();
                var sessions = reader.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try
                    {
                        if (!session.IsSystemSoundsSession && session.State == AudioSessionState.AudioSessionStateActive
                            && session.GetProcessID is var pid && pid != 0)
                        {
                            pids.Add((int)pid);
                        }
                    }
                    finally
                    {
                        session.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Capture sessions could not be read.");
            }
        }

        return pids;
    }

    /// <summary>A device came or went: rebuild everything. Never called from inside a Core Audio callback.</summary>
    private void OnEndpointsChanged()
    {
        lock (_gate)
        {
            if (!_running || _enumerator is null)
            {
                return;
            }

            DetachEndpoints();
            AttachEndpoints();
        }

        RaiseChanged();
    }

    /// <summary>A new session: watch its state too. Never called from inside a Core Audio callback.</summary>
    private void OnSessionCreated()
    {
        lock (_gate)
        {
            if (!_running)
            {
                return;
            }

            TrackSessions();
        }

        RaiseChanged();
    }

    private void StopAudio()
    {
        DetachEndpoints();
        if (_rawEnumerator is not null)
        {
            try
            {
                if (_endpointNotifications is not null)
                {
                    _rawEnumerator.UnregisterEndpointNotificationCallback(_endpointNotifications);
                }
            }
            catch (Exception)
            {
                // Shutting down.
            }

            Marshal.ReleaseComObject(_rawEnumerator);
            _rawEnumerator = null;
        }

        _endpointNotifications = null;
        _sessionNotifications = null;
        _enumerator?.Dispose();
        _enumerator = null;
    }

    private sealed class SessionEvents(LiveCaptureMonitor owner) : IAudioSessionEventsHandler
    {
        public void OnStateChanged(AudioSessionState state) => owner.RaiseChanged();

        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) => owner.RaiseChanged();

        public void OnVolumeChanged(float volume, bool isMuted)
        {
        }

        public void OnDisplayNameChanged(string displayName)
        {
        }

        public void OnIconPathChanged(string iconPath)
        {
        }

        public void OnChannelVolumeChanged(uint channelCount, nint newVolumes, uint channelIndex)
        {
        }

        public void OnGroupingParamChanged(ref Guid groupingId)
        {
        }
    }

    private sealed class EndpointNotifications(LiveCaptureMonitor owner) : DeviceNotifications.IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState) => Refresh();

        public int OnDeviceAdded(string deviceId) => Refresh();

        public int OnDeviceRemoved(string deviceId) => Refresh();

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId) => 0;

        public int OnPropertyValueChanged(string deviceId, DeviceNotifications.PropertyKey key) => 0;

        private int Refresh()
        {
            ThreadPool.QueueUserWorkItem(_ => owner.OnEndpointsChanged());
            return 0;
        }
    }

    private sealed class SessionNotifications(LiveCaptureMonitor owner) : IAudioSessionNotification
    {
        public int OnSessionCreated(nint newSession)
        {
            ThreadPool.QueueUserWorkItem(_ => owner.OnSessionCreated());
            return 0;
        }
    }

    private const int CLSCTX_ALL = 0x17;

    // ------------------------------------------------------------ camera

    private void StartCamera()
    {
        try
        {
            var hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
            if (hr < 0)
            {
                _logger.LogInformation("Media Foundation is unavailable (0x{Hr:X8}); camera activity is not monitored.", hr);
                return;
            }

            _mfStarted = true;
            _cameraCallback = new CameraCallback(this);
            var unknown = ComWrappers.GetOrCreateComInterfaceForObject(_cameraCallback, CreateComInterfaceFlags.None);
            nint callback = 0, monitorPtr = 0;
            try
            {
                var iid = typeof(IMFSensorActivitiesReportCallback).GUID;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out callback));
                hr = MFCreateSensorActivityMonitor(callback, out monitorPtr);
                if (hr < 0 || monitorPtr == 0)
                {
                    _logger.LogInformation("The camera activity monitor is unavailable (0x{Hr:X8}).", hr);
                    StopCamera();
                    return;
                }

                _cameraMonitor = (IMFSensorActivityMonitor)ComWrappers.GetOrCreateObjectForComInstance(monitorPtr, CreateObjectFlags.None);
            }
            finally
            {
                foreach (var ptr in new[] { monitorPtr, callback, unknown })
                {
                    if (ptr != 0)
                    {
                        Marshal.Release(ptr);
                    }
                }
            }

            var monitor = _cameraMonitor;
            hr = monitor.Start();
            if (hr < 0)
            {
                _logger.LogInformation("The camera activity monitor did not start (0x{Hr:X8}).", hr);
                StopCamera();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Camera activity is unavailable.");
            StopCamera();
        }
    }

    private void StopCamera()
    {
        if (_cameraMonitor is not null)
        {
            try
            {
                _cameraMonitor.Stop();
            }
            catch (Exception)
            {
                // Shutting down.
            }

            _cameraMonitor = null;
        }

        _cameraCallback = null;
        _cameraProcesses = [];
        if (_mfStarted)
        {
            MFShutdown();
            _mfStarted = false;
        }
    }

    /// <summary>Every report describes all cameras: it replaces the previous one.</summary>
    private void OnCameraReport(IMFSensorActivitiesReport report)
    {
        var pids = new HashSet<int>();
        try
        {
            if (report.GetCount(out var count) >= 0)
            {
                for (uint i = 0; i < count; i++)
                {
                    if (report.GetActivityReport(i, out var sensor) < 0 || sensor is null
                        || sensor.GetProcessCount(out var processes) < 0)
                    {
                        continue;
                    }

                    for (uint p = 0; p < processes; p++)
                    {
                        if (sensor.GetProcessActivity(p, out var activity) >= 0 && activity is not null
                            && activity.GetStreamingState(out var streaming) >= 0 && streaming != 0
                            && activity.GetProcessId(out var pid) >= 0 && pid != 0)
                        {
                            pids.Add((int)pid);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Camera activity report could not be read.");
            return;
        }

        lock (_gate)
        {
            if (!_running || _cameraProcesses.SetEquals(pids))
            {
                return;
            }

            _cameraProcesses = pids;
        }

        RaiseChanged();
    }

    [GeneratedComClass]
    private sealed partial class CameraCallback(LiveCaptureMonitor owner) : IMFSensorActivitiesReportCallback
    {
        public int OnActivitiesReport(IMFSensorActivitiesReport report)
        {
            owner.OnCameraReport(report);
            return 0;
        }
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------ native (declarations from mfidl.h)

    private const uint MF_VERSION = 0x0002_0070;
    private const uint MFSTARTUP_LITE = 0x1;

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    private static readonly StrategyBasedComWrappers ComWrappers = new();

    [DllImport("mfsensorgroup.dll")]
    private static extern int MFCreateSensorActivityMonitor(nint callback, out nint monitor);
}

[GeneratedComInterface]
[Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751")]
internal partial interface IMFSensorActivitiesReportCallback
{
    [PreserveSig] int OnActivitiesReport(IMFSensorActivitiesReport report);
}

[GeneratedComInterface]
[Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB")]
internal partial interface IMFSensorActivityMonitor
{
    [PreserveSig] int Start();

    [PreserveSig] int Stop();
}

[GeneratedComInterface]
[Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777")]
internal partial interface IMFSensorActivitiesReport
{
    [PreserveSig] int GetCount(out uint count);

    [PreserveSig] int GetActivityReport(uint index, out IMFSensorActivityReport? report);

    [PreserveSig] int GetActivityReportByDeviceName([MarshalAs(UnmanagedType.LPWStr)] string name, out IMFSensorActivityReport? report);
}

[GeneratedComInterface]
[Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD")]
internal partial interface IMFSensorActivityReport
{
    [PreserveSig] int GetFriendlyName(nint name, uint length, out uint written);

    [PreserveSig] int GetSymbolicLink(nint link, uint length, out uint written);

    [PreserveSig] int GetProcessCount(out uint count);

    [PreserveSig] int GetProcessActivity(uint index, out IMFSensorProcessActivity? activity);
}

[GeneratedComInterface]
[Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8")]
internal partial interface IMFSensorProcessActivity
{
    [PreserveSig] int GetProcessId(out uint processId);

    [PreserveSig] int GetStreamingState(out int streaming);

    [PreserveSig] int GetStreamingMode(out int mode);

    [PreserveSig] int GetReportTime(out long fileTime);
}

// Core Audio declarations (mmdeviceapi.h, audiopolicy.h) that NAudio keeps internal. Only the methods used are
// declared past the last one needed; earlier ones keep the vtable order.

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
}

[ComImport]
[Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated(nint newSession);
}

[ComImport]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(nint sessionGuid, int streamFlags, out nint control);

    [PreserveSig] int GetSimpleAudioVolume(nint sessionGuid, int streamFlags, out nint volume);

    [PreserveSig] int GetSessionEnumerator(out nint enumerator);

    [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification notification);

    [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification notification);
}
