namespace Dynotch.Core.SystemMonitor;

/// <summary>Fixed-size ring buffer of recent values (for sparkline graphs). Thread-safe.</summary>
public sealed class MetricHistory
{
    private readonly double[] _values;
    private readonly object _gate = new();
    private int _start;
    private int _count;

    public MetricHistory(int capacity = 60)
    {
        _values = new double[Math.Max(2, capacity)];
    }

    public int Capacity => _values.Length;

    public void Add(double value)
    {
        if (!double.IsFinite(value))
        {
            value = 0;
        }

        lock (_gate)
        {
            var index = (_start + _count) % _values.Length;
            _values[index] = value;
            if (_count < _values.Length)
            {
                _count++;
            }
            else
            {
                _start = (_start + 1) % _values.Length;
            }
        }
    }

    /// <summary>Oldest first.</summary>
    public double[] Snapshot()
    {
        lock (_gate)
        {
            var result = new double[_count];
            for (var i = 0; i < _count; i++)
            {
                result[i] = _values[(_start + i) % _values.Length];
            }

            return result;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _start = 0;
            _count = 0;
        }
    }
}
