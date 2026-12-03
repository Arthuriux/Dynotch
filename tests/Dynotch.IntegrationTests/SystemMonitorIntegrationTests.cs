using System.Runtime.InteropServices;
using Dynotch.App.Platform.SystemMonitor;

namespace Dynotch.IntegrationTests;

/// <summary>Spec §55 "system monitor": the real PDH/Win32 sampler against what Windows reports directly.</summary>
public class SystemMonitorIntegrationTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [Fact]
    public async Task Samples_are_within_physical_limits()
    {
        using var monitor = new WindowsSystemMonitor();
        monitor.Sample(); // rate counters need two samples
        await Task.Delay(1100);
        var m = monitor.Sample();

        Assert.InRange(m.CpuPercent, 0, 100);
        Assert.True(m.CpuMhz is null or > 0);
        Assert.True(m.TemperatureC is null or > -50 and < 150);
        Assert.True(m.GpuPercent is null or >= 0 and <= 100);
        Assert.True(m.DiskPercent is null or >= 0 and <= 100);
        Assert.True(m.DiskReadBytesPerSec is null or >= 0);
        Assert.True(m.NetDownBytesPerSec >= 0 && m.NetUpBytesPerSec >= 0);
        Assert.True(Math.Abs((DateTimeOffset.Now - m.Timestamp).TotalSeconds) < 5);
    }

    [Fact]
    public void Memory_matches_GlobalMemoryStatusEx()
    {
        using var monitor = new WindowsSystemMonitor();
        var m = monitor.Sample();
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        Assert.True(GlobalMemoryStatusEx(ref status));

        Assert.Equal((long)status.ullTotalPhys, m.RamTotalBytes);
        Assert.InRange(m.RamUsedBytes, 1, m.RamTotalBytes);
        // Used memory moves between the two reads; 10 % of the total is a generous bound.
        var used = (long)(status.ullTotalPhys - status.ullAvailPhys);
        Assert.True(Math.Abs(used - m.RamUsedBytes) < m.RamTotalBytes / 10, $"{used} vs {m.RamUsedBytes}");
    }

    [Fact]
    public void Busy_cpu_is_visible()
    {
        using var monitor = new WindowsSystemMonitor();
        monitor.Sample();
        // Keep every core busy for ~1.2 s; the next sample must show load (other processes can only add to it).
        var until = DateTime.UtcNow.AddMilliseconds(1200);
        Parallel.For(0, Environment.ProcessorCount, _ =>
        {
            var x = 0.0;
            while (DateTime.UtcNow < until)
            {
                x += Math.Sqrt(x + 1);
            }
        });
        Assert.True(monitor.Sample().CpuPercent > 30);
    }
}
