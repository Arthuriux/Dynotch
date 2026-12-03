using Dynotch.Core.Abstractions;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.SystemMonitor;

/// <summary>
/// Samples <see cref="ISystemMonitor"/> only while someone needs it (spec §48): views call <see cref="Acquire"/> when
/// they become visible and dispose the lease when hidden. With no leases there is no timer and no sampling.
/// </summary>
public sealed class SystemMonitorService : IDisposable
{
    public const int HistoryLength = 60;
    public static readonly TimeSpan LatencyInterval = TimeSpan.FromSeconds(5);

    private readonly ISystemMonitor _monitor;
    private readonly ILatencyProbe? _latency;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, MetricHistory> _histories = new(StringComparer.Ordinal);

    private ITimer? _timer;
    private int _leases;
    private DateTimeOffset _lastLatency = DateTimeOffset.MinValue;
    private double? _latencyMs;
    private bool _latencyRunning;

    public SystemMonitorService(ISystemMonitor monitor, SettingsService settings, ILatencyProbe? latency = null,
        TimeProvider? time = null, ILogger<SystemMonitorService>? logger = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _latency = latency;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _settings.Changed += (_, e) =>
        {
            if (e.Previous.SystemMonitor.IntervalSeconds != e.Current.SystemMonitor.IntervalSeconds)
            {
                Restart();
            }
        };
    }

    /// <summary>A new sample is available (raised on a background thread).</summary>
    public event EventHandler<SystemMetrics>? Updated;

    public SystemMetrics? Latest { get; private set; }

    public bool IsSampling
    {
        get { lock (_gate) { return _timer is not null; } }
    }

    /// <summary>History of a series (see <see cref="Series"/>), oldest first.</summary>
    public double[] History(string series)
    {
        lock (_gate)
        {
            return _histories.TryGetValue(series, out var h) ? h.Snapshot() : [];
        }
    }

    /// <summary>Starts sampling (if not already) until the returned lease is disposed.</summary>
    public IDisposable Acquire()
    {
        lock (_gate)
        {
            _leases++;
            if (_timer is null)
            {
                StartTimer();
            }
        }

        return new Lease(this);
    }

    private void Release()
    {
        lock (_gate)
        {
            _leases = Math.Max(0, _leases - 1);
            if (_leases == 0)
            {
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

    private void Restart()
    {
        lock (_gate)
        {
            if (_timer is not null)
            {
                _timer.Dispose();
                StartTimer();
            }
        }
    }

    private void StartTimer()
    {
        var interval = TimeSpan.FromSeconds(_settings.Current.SystemMonitor.IntervalSeconds);
        _timer = _time.CreateTimer(_ => Tick(), null, TimeSpan.Zero, interval);
    }

    internal void Tick()
    {
        SystemMetrics sample;
        try
        {
            sample = _monitor.Sample() with { LatencyMs = _latencyMs };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "System sampling failed.");
            return;
        }

        lock (_gate)
        {
            Latest = sample;
            Add(Series.Cpu, sample.CpuPercent);
            Add(Series.Ram, sample.RamPercent);
            Add(Series.Gpu, sample.GpuPercent ?? 0);
            Add(Series.Disk, sample.DiskPercent ?? 0);
            Add(Series.NetDown, sample.NetDownBytesPerSec);
            Add(Series.NetUp, sample.NetUpBytesPerSec);
        }

        MaybeMeasureLatency(_time.GetUtcNow());
        Updated?.Invoke(this, sample);
    }

    private void Add(string series, double value)
    {
        if (!_histories.TryGetValue(series, out var h))
        {
            _histories[series] = h = new MetricHistory(HistoryLength);
        }

        h.Add(value);
    }

    /// <summary>Opt-in only: pings the configured host every few seconds while sampling.</summary>
    private void MaybeMeasureLatency(DateTimeOffset now)
    {
        var settings = _settings.Current.SystemMonitor;
        if (!settings.LatencyEnabled || _latency is null || string.IsNullOrWhiteSpace(settings.LatencyHost))
        {
            _latencyMs = null;
            return;
        }

        if (_latencyRunning || now - _lastLatency < LatencyInterval)
        {
            return;
        }

        _latencyRunning = true;
        _lastLatency = now;
        _ = Task.Run(async () =>
        {
            try
            {
                _latencyMs = await _latency.MeasureAsync(settings.LatencyHost).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _latencyMs = null;
                _logger.LogDebug(ex, "Latency probe failed.");
            }
            finally
            {
                _latencyRunning = false;
            }
        });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }

        _monitor.Dispose();
    }

    /// <summary>Names of the recorded series.</summary>
    public static class Series
    {
        public const string Cpu = "cpu";
        public const string Ram = "ram";
        public const string Gpu = "gpu";
        public const string Disk = "disk";
        public const string NetDown = "netdown";
        public const string NetUp = "netup";
    }

    private sealed class Lease(SystemMonitorService owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Release();
            }
        }
    }
}
