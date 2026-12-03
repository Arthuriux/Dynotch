using Dynotch.Core.Abstractions;
using Dynotch.Core.Settings;
using Dynotch.Core.SystemMonitor;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.SystemMonitor;

public class MetricHistoryTests
{
    [Fact]
    public void Keeps_the_last_values_oldest_first()
    {
        var h = new MetricHistory(3);
        foreach (var v in new double[] { 1, 2, 3, 4, double.NaN })
        {
            h.Add(v);
        }

        Assert.Equal([3, 4, 0], h.Snapshot());
        h.Clear();
        Assert.Empty(h.Snapshot());
    }
}

public class MetricFormatTests
{
    [Fact]
    public void Formats_bytes_and_rates()
    {
        Assert.Equal("512 B", MetricFormat.Bytes(512));
        Assert.Equal((8.4).ToString("0.0") + " MB/s", MetricFormat.Rate(8.4 * 1024 * 1024));
        Assert.Equal("16 GB", MetricFormat.Bytes(16L * 1024 * 1024 * 1024));
        Assert.Equal("0 B", MetricFormat.Bytes(-5));
        Assert.Equal("100 %", MetricFormat.Percent(140));
    }

    [Fact]
    public void Ram_percent_and_available()
    {
        var m = new SystemMetrics { RamUsedBytes = 4, RamTotalBytes = 16 };
        Assert.Equal(25, m.RamPercent);
        Assert.Equal(12, m.RamAvailableBytes);
        Assert.Equal(0, new SystemMetrics().RamPercent);
    }
}

public class SystemMonitorServiceTests
{
    private sealed class FakeMonitor : ISystemMonitor
    {
        public int Samples;
        public bool Fail;
        public SystemMetrics Sample()
        {
            if (Fail)
            {
                throw new InvalidOperationException("pdh");
            }

            Samples++;
            return new SystemMetrics { CpuPercent = Samples * 10, RamUsedBytes = 1, RamTotalBytes = 2, NetDownBytesPerSec = 100 };
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeLatency : ILatencyProbe
    {
        public int Calls;
        public Task<double?> MeasureAsync(string host, CancellationToken c = default)
        {
            Calls++;
            return Task.FromResult<double?>(12);
        }
    }

    private sealed class NullStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private static (SystemMonitorService Svc, FakeMonitor Monitor, FakeTimeProvider Time, SettingsService Settings, FakeLatency Latency) Create()
    {
        var time = new FakeTimeProvider();
        var settings = new SettingsService(new NullStore(), time);
        var monitor = new FakeMonitor();
        var latency = new FakeLatency();
        return (new SystemMonitorService(monitor, settings, latency, time), monitor, time, settings, latency);
    }

    [Fact]
    public void Does_not_sample_without_leases()
    {
        var (svc, monitor, time, _, _) = Create();
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, monitor.Samples);
        Assert.False(svc.IsSampling);
    }

    [Fact]
    public void Samples_while_leased_and_stops_after_the_last_release()
    {
        var (svc, monitor, time, _, _) = Create();
        var a = svc.Acquire();
        var b = svc.Acquire();
        Assert.Equal(1, monitor.Samples); // immediate first sample
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(4, monitor.Samples);
        Assert.Equal([10, 20, 30, 40], svc.History(SystemMonitorService.Series.Cpu));
        Assert.Equal(50, svc.Latest!.RamPercent);

        a.Dispose();
        a.Dispose(); // idempotent
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(5, monitor.Samples);
        b.Dispose();
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(5, monitor.Samples);
        Assert.False(svc.IsSampling);
    }

    [Fact]
    public void Interval_setting_is_respected()
    {
        var (svc, monitor, time, settings, _) = Create();
        settings.Update(s => s with { SystemMonitor = s.SystemMonitor with { IntervalSeconds = 5 } });
        using var lease = svc.Acquire();
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, monitor.Samples);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, monitor.Samples);
    }

    [Fact]
    public async Task Latency_is_only_measured_when_opted_in()
    {
        var (svc, _, time, settings, latency) = Create();
        using (svc.Acquire())
        {
            time.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(0, latency.Calls);
        settings.Update(s => s with { SystemMonitor = s.SystemMonitor with { LatencyEnabled = true } });
        using (svc.Acquire())
        {
            time.Advance(TimeSpan.FromSeconds(1));
        }

        for (var i = 0; i < 100 && latency.Calls == 0; i++)
        {
            await Task.Delay(10); // measured on a background task
        }

        Assert.True(latency.Calls >= 1);
    }

    [Fact]
    public void Sampling_errors_do_not_stop_the_service()
    {
        var (svc, monitor, time, _, _) = Create();
        monitor.Fail = true;
        using var lease = svc.Acquire();
        time.Advance(TimeSpan.FromSeconds(2));
        monitor.Fail = false;
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, monitor.Samples);
        Assert.True(svc.IsSampling);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 5)]
    [InlineData(99, 5)]
    public void Normalizer_snaps_interval(int input, int expected) =>
        Assert.Equal(expected, SettingsNormalizer.Normalize(new AppSettings { SystemMonitor = new SystemMonitorSettings { IntervalSeconds = input } }).SystemMonitor.IntervalSeconds);

    [Theory]
    [InlineData("8.8.8.8", "8.8.8.8")]
    [InlineData("example.com", "example.com")]
    [InlineData("https://evil.com/x", "1.1.1.1")]
    [InlineData("a b", "1.1.1.1")]
    public void Normalizer_sanitizes_latency_host(string input, string expected) =>
        Assert.Equal(expected, SettingsNormalizer.Normalize(new AppSettings { SystemMonitor = new SystemMonitorSettings { LatencyHost = input } }).SystemMonitor.LatencyHost);
}
