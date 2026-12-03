using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Dynotch.Core.Privacy;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Dynotch.App.Platform.Privacy;

/// <summary>
/// Which apps use the microphone and camera, from two sources merged:
/// <list type="bullet">
/// <item>The live capture APIs (<see cref="LiveCaptureMonitor"/>): audio capture sessions and Media Foundation's
/// camera activity monitor. Newer Windows builds (entries marked <c>PersistedInDatabase</c>) no longer update the
/// registry while an app captures, so this is the main source there.</item>
/// <item>Windows' capability consent store in the registry, which older builds still update in real time. Changes
/// are pushed by <c>RegNotifyChangeKeyValue</c>.</item>
/// </list>
/// The apps found in use are watched so a crash (which leaves "in use" behind) is noticed when the process exits.
/// No polling.
/// </summary>
internal sealed class ConsentStorePrivacyProvider : IPrivacyUsageProvider, IDisposable
{
    private const string StorePath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private static readonly (PrivacyResource Resource, string Key)[] Capabilities =
    [
        (PrivacyResource.Microphone, "microphone"),
        (PrivacyResource.Camera, "webcam"),
    ];

    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Process> _watchedProcesses = [];
    private RegistryKey? _store;
    private AutoResetEvent? _signal;
    private RegisteredWaitHandle? _wait;
    private Timer? _debounce;
    private LiveCaptureMonitor? _live;
    private bool _started;

    public ConsentStorePrivacyProvider(ILogger<ConsentStorePrivacyProvider> logger) => _logger = logger;

    public event EventHandler? Changed;

    public void Start()
    {
        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _debounce = new Timer(_ => RaiseChanged(), null, Timeout.Infinite, Timeout.Infinite);
            _live = new LiveCaptureMonitor(_logger);
            // Session and camera events come in bursts (a call opens several streams): settle like registry changes.
            _live.Changed += (_, _) => { lock (_gate) { _debounce?.Change(250, Timeout.Infinite); } };
            _live.Start();

            try
            {
                _store = Registry.CurrentUser.OpenSubKey(StorePath, writable: false);
                if (_store is null)
                {
                    _logger.LogInformation("The capability consent store does not exist; only the live capture APIs are used.");
                    return;
                }

                _signal = new AutoResetEvent(false);
                Arm();
                _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => OnRegistryChanged(), null, Timeout.Infinite, executeOnlyOnce: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The capability consent store could not be watched.");
                StopStoreLocked();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopLocked();
        }
    }

    private void StopLocked()
    {
        _started = false;
        _live?.Dispose();
        _live = null;
        StopStoreLocked();
        _debounce?.Dispose();
        _debounce = null;
        foreach (var p in _watchedProcesses.Values)
        {
            p.Dispose();
        }

        _watchedProcesses.Clear();
    }

    private void StopStoreLocked()
    {
        _wait?.Unregister(null);
        _wait = null;
        _store?.Dispose(); // closing the key also cancels the pending notification
        _store = null;
        _signal?.Dispose();
        _signal = null;
    }

    /// <summary>One notification per call: re-armed after every change.</summary>
    private void Arm()
    {
        if (_store is null || _signal is null)
        {
            return;
        }

        var hr = RegNotifyChangeKeyValue(_store.Handle, true,
            REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC, _signal.SafeWaitHandle, true);
        if (hr != 0)
        {
            _logger.LogWarning("RegNotifyChangeKeyValue failed: {Error}.", hr);
        }
    }

    private void OnRegistryChanged()
    {
        lock (_gate)
        {
            Arm();
            // Apps write start and stop values separately: settle for a moment before reading.
            _debounce?.Change(250, Timeout.Infinite);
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
            _logger.LogWarning(ex, "Privacy refresh failed.");
        }
    }

    // ------------------------------------------------------------ reading

    public IReadOnlyList<ConsentEntry> ReadEntries()
    {
        var live = LiveEntries();
        var registry = ReadRegistryEntries();
        // A live capture supersedes the registry record of the same app (frozen on newer builds).
        return live.Concat(registry.Where(r => !live.Any(l => l.Resource == r.Resource
            && string.Equals(l.KeyName, r.KeyName, StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    /// <summary>Processes capturing now, keyed like the consent store (package family name, or path with '#').</summary>
    private List<ConsentEntry> LiveEntries()
    {
        var list = new List<ConsentEntry>();
        LiveCaptureMonitor? live;
        lock (_gate)
        {
            live = _live;
        }

        foreach (var (resource, pid, since) in live?.Snapshot() ?? [])
        {
            if (KeyOf(pid) is { } key && list.All(e => e.Resource != resource || !string.Equals(e.KeyName, key.Name, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(new ConsentEntry(resource, key.Name, key.Packaged, since.ToFileTime(), 0));
            }
        }

        return list;
    }

    internal static (string Name, bool Packaged)? KeyOf(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var length = 256u;
            var family = new StringBuilder((int)length);
            if (GetPackageFamilyName(handle, ref length, family) == 0 && family.Length > 0)
            {
                return (family.ToString(), true);
            }

            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? (buffer.ToString().Replace('\\', '#'), false) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private List<ConsentEntry> ReadRegistryEntries()
    {
        var list = new List<ConsentEntry>();
        using var store = Registry.CurrentUser.OpenSubKey(StorePath, writable: false);
        if (store is null)
        {
            return list;
        }

        foreach (var (resource, name) in Capabilities)
        {
            using var capability = store.OpenSubKey(name);
            if (capability is null)
            {
                continue;
            }

            foreach (var app in capability.GetSubKeyNames())
            {
                if (app.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var nonPackaged = capability.OpenSubKey(app);
                    foreach (var exe in nonPackaged?.GetSubKeyNames() ?? [])
                    {
                        Add(list, resource, nonPackaged!, exe, packaged: false);
                    }
                }
                else
                {
                    Add(list, resource, capability, app, packaged: true);
                }
            }
        }

        return list;
    }

    private static void Add(List<ConsentEntry> list, PrivacyResource resource, RegistryKey parent, string name, bool packaged)
    {
        try
        {
            using var key = parent.OpenSubKey(name);
            if (key?.GetValue("LastUsedTimeStart") is long start)
            {
                list.Add(new ConsentEntry(resource, name, packaged, start, key.GetValue("LastUsedTimeStop") is long stop ? stop : 0));
            }
        }
        catch (Exception)
        {
            // A key removed while reading: skip it.
        }
    }

    // ------------------------------------------------------------ is the app really there?

    public bool IsRunningSinceStart(ConsentEntry entry)
    {
        if (entry.StartedAt is not { } startedAt)
        {
            return false;
        }

        var candidates = entry.ExePath is { } path
            ? Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))
            : Process.GetProcesses();
        var found = false;
        foreach (var process in candidates)
        {
            var keep = false;
            try
            {
                if (found || !Matches(process, entry))
                {
                    continue;
                }

                // A process that started after the use began cannot be the one using it (stale "in use" from a crash).
                if (TryStartTime(process) is { } processStart && processStart > startedAt + TimeSpan.FromSeconds(2))
                {
                    continue;
                }

                found = true;
                keep = Watch(process);
            }
            finally
            {
                if (!keep)
                {
                    process.Dispose();
                }
            }
        }

        return found;
    }

    private static bool Matches(Process process, ConsentEntry entry)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
        if (handle == 0)
        {
            return false;
        }

        try
        {
            if (entry.ExePath is { } path)
            {
                var buffer = new StringBuilder(1024);
                var size = buffer.Capacity;
                return QueryFullProcessImageName(handle, 0, buffer, ref size)
                       && string.Equals(buffer.ToString(), path, StringComparison.OrdinalIgnoreCase);
            }

            var length = 256u;
            var family = new StringBuilder((int)length);
            return GetPackageFamilyName(handle, ref length, family) == 0
                   && string.Equals(family.ToString(), entry.PackageFamilyName, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static DateTimeOffset? TryStartTime(Process process)
    {
        try
        {
            return new DateTimeOffset(process.StartTime);
        }
        catch (Exception)
        {
            return null; // not allowed to read it: accept the entry
        }
    }

    /// <summary>When an app in use exits (even by crashing), the indicators refresh.</summary>
    private bool Watch(Process process)
    {
        lock (_gate)
        {
            if (!_started || _watchedProcesses.ContainsKey(process.Id))
            {
                return false;
            }

            try
            {
                process.EnableRaisingEvents = true;
                var id = process.Id;
                process.Exited += (_, _) =>
                {
                    lock (_gate)
                    {
                        if (_watchedProcesses.Remove(id, out var p))
                        {
                            p.Dispose();
                        }

                        _debounce?.Change(250, Timeout.Infinite);
                    }
                };
                _watchedProcesses[id] = process;
                return true;
            }
            catch (Exception)
            {
                return false; // no SYNCHRONIZE access: the registry change will still refresh
            }
        }
    }

    // ------------------------------------------------------------ names

    public string DisplayName(ConsentEntry entry) => _names.GetOrAdd(entry.KeyName, _ => ResolveName(entry));

    private string ResolveName(ConsentEntry entry)
    {
        try
        {
            if (entry.ExePath is { } path && File.Exists(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                var name = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription : info.ProductName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name.Trim();
                }
            }
            else if (entry.PackageFamilyName is { } family)
            {
                var package = new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, family).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(package?.DisplayName))
                {
                    return package.DisplayName;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No display name for {App}.", entry.KeyName);
        }

        return entry.FallbackName;
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------ native

    private const int REG_NOTIFY_CHANGE_NAME = 0x1;
    private const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;
    private const int REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool watchSubtree, int filter, SafeWaitHandle evt, bool asynchronous);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFamilyName(nint process, ref uint length, StringBuilder name);
}
