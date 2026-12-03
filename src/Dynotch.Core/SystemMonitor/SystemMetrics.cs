using System.Globalization;

namespace Dynotch.Core.SystemMonitor;

/// <summary>One sample of system performance. Null = not available on this PC.</summary>
public sealed record SystemMetrics
{
    public DateTimeOffset Timestamp { get; init; }

    public double CpuPercent { get; init; }
    public double? CpuMhz { get; init; }

    /// <summary>ACPI thermal zone temperature (°C) when Windows exposes it.</summary>
    public double? TemperatureC { get; init; }

    public long RamUsedBytes { get; init; }
    public long RamTotalBytes { get; init; }
    public double RamPercent => RamTotalBytes <= 0 ? 0 : 100.0 * RamUsedBytes / RamTotalBytes;
    public long RamAvailableBytes => Math.Max(0, RamTotalBytes - RamUsedBytes);

    public double? GpuPercent { get; init; }
    public long? GpuMemoryUsedBytes { get; init; }

    public double? DiskPercent { get; init; }
    public double? DiskReadBytesPerSec { get; init; }
    public double? DiskWriteBytesPerSec { get; init; }

    public double NetDownBytesPerSec { get; init; }
    public double NetUpBytesPerSec { get; init; }

    public double? LatencyMs { get; init; }
}

/// <summary>Metric families (widgets and the "choose what to show" setting).</summary>
public enum MetricKind { Cpu, Ram, Gpu, Disk, Network }

/// <summary>Culture-aware formatting of metric values.</summary>
public static class MetricFormat
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(double bytes)
    {
        if (!double.IsFinite(bytes) || bytes < 0)
        {
            bytes = 0;
        }

        var unit = 0;
        while (bytes >= 1024 && unit < Units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }

        var format = unit == 0 ? "0" : bytes < 10 ? "0.0" : "0";
        return bytes.ToString(format, CultureInfo.CurrentCulture) + " " + Units[unit];
    }

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Percent(double value) =>
        Math.Clamp(value, 0, 100).ToString("0", CultureInfo.CurrentCulture) + " %";

    public static string Ghz(double mhz) => (mhz / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz";

    public static string Celsius(double c) => c.ToString("0", CultureInfo.CurrentCulture) + " °C";
}
