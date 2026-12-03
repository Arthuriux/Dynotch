using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Dynotch.Core.Abstractions;
using Dynotch.Core.SystemMonitor;

namespace Dynotch.App.Platform.SystemMonitor;

/// <summary>
/// <see cref="ISystemMonitor"/> for Windows. CPU from GetSystemTimes; memory from GlobalMemoryStatusEx; frequency, GPU,
/// disk and thermal zone from performance counters (PDH); network from the interface statistics. Counters missing on
/// this PC (e.g. no thermal zone) yield null. GPU temperature has no documented vendor-neutral API, so it is not reported.
/// </summary>
internal sealed class WindowsSystemMonitor : ISystemMonitor
{
    private readonly object _gate = new();
    private readonly Pdh _pdh = new();
    private readonly nint _cpuFrequency;
    private readonly nint _cpuPerformance;
    private readonly nint _gpuUtilization;
    private readonly nint _gpuMemory;
    private readonly nint _diskIdle;
    private readonly nint _diskRead;
    private readonly nint _diskWrite;
    private readonly nint _thermal;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private ulong _lastIdle, _lastKernel, _lastUser;
    private long _lastNetDown, _lastNetUp;
    private double _lastNetTime;

    public WindowsSystemMonitor()
    {
        _cpuFrequency = _pdh.Add(@"\Processor Information(_Total)\Processor Frequency");
        _cpuPerformance = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
        _gpuUtilization = _pdh.Add(@"\GPU Engine(*engtype_3D)\Utilization Percentage");
        _gpuMemory = _pdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _diskIdle = _pdh.Add(@"\PhysicalDisk(_Total)\% Idle Time");
        _diskRead = _pdh.Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
        _diskWrite = _pdh.Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        _thermal = _pdh.Add(@"\Thermal Zone Information(*)\Temperature");
        _pdh.Collect(); // baseline for rate counters
        ReadCpu(out _lastIdle, out _lastKernel, out _lastUser);
        (_lastNetDown, _lastNetUp) = ReadNetwork();
        _lastNetTime = _clock.Elapsed.TotalSeconds;
    }

    public SystemMetrics Sample()
    {
        lock (_gate)
        {
            _pdh.Collect();

            // CPU: busy share of kernel+user time since the previous sample (kernel time includes idle).
            ReadCpu(out var idle, out var kernel, out var user);
            var total = (kernel - _lastKernel) + (user - _lastUser);
            var cpu = total == 0 ? 0 : 100.0 * (total - (idle - _lastIdle)) / total;
            (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);

            // Effective frequency = nominal × "% Processor Performance" (can exceed 100 % with turbo).
            double? mhz = _pdh.Value(_cpuFrequency) is { } nominal && _pdh.Value(_cpuPerformance) is { } perf
                ? nominal * perf / 100
                : null;

            var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            GlobalMemoryStatusEx(ref memory);

            var gpu = _pdh.Values(_gpuUtilization) is { } engines ? Math.Min(100, engines.Sum()) : (double?)null;
            var vram = _pdh.Values(_gpuMemory) is { Count: > 0 } adapters ? (long)adapters.Sum() : (long?)null;
            var diskIdle = _pdh.Value(_diskIdle);

            // Thermal zones report Kelvin; keep only plausible readings.
            var temps = _pdh.Values(_thermal)?.Select(k => k - 273.15).Where(c => c is > 0 and < 120).ToArray();

            var (down, up) = ReadNetwork();
            var now = _clock.Elapsed.TotalSeconds;
            var elapsed = Math.Max(0.001, now - _lastNetTime);
            var downRate = Math.Max(0, (down - _lastNetDown) / elapsed);
            var upRate = Math.Max(0, (up - _lastNetUp) / elapsed);
            (_lastNetDown, _lastNetUp, _lastNetTime) = (down, up, now);

            return new SystemMetrics
            {
                Timestamp = DateTimeOffset.Now,
                CpuPercent = Math.Clamp(cpu, 0, 100),
                CpuMhz = mhz,
                TemperatureC = temps is { Length: > 0 } ? temps.Max() : null,
                RamTotalBytes = (long)memory.TotalPhys,
                RamUsedBytes = (long)(memory.TotalPhys - memory.AvailPhys),
                GpuPercent = gpu,
                GpuMemoryUsedBytes = vram,
                DiskPercent = diskIdle is { } i ? Math.Clamp(100 - i, 0, 100) : null,
                DiskReadBytesPerSec = _pdh.Value(_diskRead),
                DiskWriteBytesPerSec = _pdh.Value(_diskWrite),
                NetDownBytesPerSec = downRate,
                NetUpBytesPerSec = upRate,
            };
        }
    }

    private static (long Down, long Up) ReadNetwork()
    {
        long down = 0, up = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                down += stats.BytesReceived;
                up += stats.BytesSent;
            }
        }
        catch (NetworkInformationException)
        {
        }

        return (down, up);
    }

    private static void ReadCpu(out ulong idle, out ulong kernel, out ulong user)
    {
        GetSystemTimes(out var i, out var k, out var u);
        idle = i;
        kernel = k;
        user = u;
    }

    public void Dispose() => _pdh.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);
}

/// <summary>ICMP latency (opt-in, see settings).</summary>
internal sealed class PingLatencyProbe : ILatencyProbe
{
    public async Task<double?> MeasureAsync(string host, CancellationToken cancellationToken = default)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(host, TimeSpan.FromSeconds(1), cancellationToken: cancellationToken).ConfigureAwait(false);
        return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
    }
}
