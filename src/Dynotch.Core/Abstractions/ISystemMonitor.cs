using Dynotch.Core.SystemMonitor;

namespace Dynotch.Core.Abstractions;

/// <summary>
/// Samples system performance. Stateful: rates (CPU %, bytes/s) are computed from the previous call, so the first
/// sample may report zeros. Metrics the platform cannot provide are null — never estimated or invented.
/// </summary>
public interface ISystemMonitor : IDisposable
{
    SystemMetrics Sample();
}

/// <summary>Optional network latency probe (sends traffic to an external host: opt-in only).</summary>
public interface ILatencyProbe
{
    Task<double?> MeasureAsync(string host, CancellationToken cancellationToken = default);
}
