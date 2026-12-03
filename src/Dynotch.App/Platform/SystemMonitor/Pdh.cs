using System.Runtime.InteropServices;

namespace Dynotch.App.Platform.SystemMonitor;

/// <summary>
/// Minimal wrapper over the Performance Data Helper API (pdh.dll), the documented source of Windows performance
/// counters (the same counters Task Manager and Performance Monitor read).
/// </summary>
internal sealed class Pdh : IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint PdhMoreData = 0x800007D2;
    private const uint FmtDouble = 0x00000200;
    private const uint FmtNoCap100 = 0x00008000;

    private nint _query;

    public Pdh()
    {
        if (PdhOpenQueryW(null, 0, out _query) != ErrorSuccess)
        {
            _query = 0;
        }
    }

    /// <summary>Adds a counter by its English path. Returns 0 when the counter does not exist on this PC.</summary>
    public nint Add(string path)
    {
        if (_query == 0)
        {
            return 0;
        }

        return PdhAddEnglishCounterW(_query, path, 0, out var counter) == ErrorSuccess ? counter : 0;
    }

    public bool Collect() => _query != 0 && PdhCollectQueryData(_query) == ErrorSuccess;

    /// <summary>Value of a single-instance counter, or null when not (yet) valid (rate counters need two samples).</summary>
    public double? Value(nint counter)
    {
        if (counter == 0 || PdhGetFormattedCounterValue(counter, FmtDouble | FmtNoCap100, out _, out var value) != ErrorSuccess)
        {
            return null;
        }

        return value.CStatus <= 1 && double.IsFinite(value.DoubleValue) ? value.DoubleValue : null;
    }

    /// <summary>Values of every instance of a wildcard counter (e.g. "\GPU Engine(*engtype_3D)\...").</summary>
    public IReadOnlyList<double>? Values(nint counter)
    {
        if (counter == 0)
        {
            return null;
        }

        uint size = 0;
        var status = PdhGetFormattedCounterArrayW(counter, FmtDouble | FmtNoCap100, ref size, out _, 0);
        if (status != PdhMoreData || size == 0)
        {
            return status == ErrorSuccess ? [] : null;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, FmtDouble | FmtNoCap100, ref size, out var count, buffer) != ErrorSuccess)
            {
                return null;
            }

            var itemSize = Marshal.SizeOf<CounterValueItem>();
            var values = new List<double>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterValueItem>(buffer + (i * itemSize));
                if (item.Value.CStatus <= 1 && double.IsFinite(item.Value.DoubleValue))
                {
                    values.Add(item.Value.DoubleValue);
                }
            }

            return values;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            PdhCloseQuery(_query);
            _query = 0;
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValueItem
    {
        public nint Name;
        public CounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out CounterValue value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
