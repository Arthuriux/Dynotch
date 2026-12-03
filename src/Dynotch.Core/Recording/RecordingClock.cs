namespace Dynotch.Core.Recording;

/// <summary>Elapsed recording time that stops while paused. Thread-safe.</summary>
public sealed class RecordingClock
{
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private TimeSpan _accumulated;
    private DateTimeOffset? _runningSince;

    public RecordingClock(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsRunning
    {
        get { lock (_gate) { return _runningSince is not null; } }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_gate)
            {
                return _runningSince is { } since ? _accumulated + Positive(_time.GetUtcNow() - since) : _accumulated;
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            _runningSince ??= _time.GetUtcNow();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_runningSince is { } since)
            {
                _accumulated += Positive(_time.GetUtcNow() - since);
                _runningSince = null;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _accumulated = TimeSpan.Zero;
            _runningSince = null;
        }
    }

    private static TimeSpan Positive(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;
}

/// <summary>Island payload of the recording activity. Immutable snapshot that keeps counting while running.</summary>
public sealed record RecordingPayload(RecordingState State, TimeSpan ElapsedAtSnapshot, DateTimeOffset SnapshotAt, string SourceName)
{
    public TimeSpan Elapsed(DateTimeOffset now) =>
        State == RecordingState.Recording && now > SnapshotAt ? ElapsedAtSnapshot + (now - SnapshotAt) : ElapsedAtSnapshot;
}

/// <summary>Payload of the "recording saved" message: clicking it opens the library.</summary>
public sealed record RecordingSavedPayload(string Path);
