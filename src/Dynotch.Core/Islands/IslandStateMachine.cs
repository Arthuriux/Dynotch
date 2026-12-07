namespace Dynotch.Core.Islands;

/// <summary>
/// Arbitrates which <see cref="IslandActivity"/> the island shows.
/// </summary>
/// <remarks>
/// <para>Rules:</para>
/// <list type="bullet">
/// <item>The current activity is the one with the highest <see cref="IslandPriority"/>; ties go to the most recently posted.</item>
/// <item>Re-posting an activity that is already active updates it in place and keeps its place among equals: a Discord
/// call that refreshes on every speaker change must not push away a notification that arrived after it. A re-post
/// that asks to be shown (<see cref="IslandActivity.RequestsPeek"/>, e.g. a new song) counts as new and goes in front.</item>
/// <item>Lower-priority activities wait in the queue and resurface when higher ones expire or are dismissed.</item>
/// <item>Activities with a <see cref="IslandActivity.Duration"/> expire automatically (driven by <see cref="TimeProvider"/>).</item>
/// </list>
/// <para>Thread-safe. <see cref="StateChanged"/> may be raised on a thread-pool thread (timer expiry);
/// UI subscribers must marshal to their dispatcher.</para>
/// </remarks>
public sealed class IslandStateMachine : IDisposable
{
    private sealed class Entry(IslandActivity activity, long sequence, long version, ITimer? timer)
    {
        public IslandActivity Activity { get; } = activity;

        /// <summary>Order among equal priorities (when it was first posted, or last re-posted asking to be shown).</summary>
        public long Sequence { get; } = sequence;

        /// <summary>Changes on every post; the expiry timer only removes the version it was created for.</summary>
        public long Version { get; } = version;

        public ITimer? Timer { get; } = timer;
    }

    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _sequence;
    private IslandActivity? _current;
    private bool _disposed;

    public IslandStateMachine(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Raised whenever the current activity changes or is updated in place.</summary>
    public event EventHandler<IslandStateChangedEventArgs>? StateChanged;

    public IslandActivity? Current
    {
        get { lock (_gate) { return _current; } }
    }

    public IslandActivityKind CurrentKind => Current?.Kind ?? IslandActivityKind.Idle;

    /// <summary>All active activities, ordered by precedence (current first).</summary>
    public IReadOnlyList<IslandActivity> Active
    {
        get
        {
            lock (_gate)
            {
                return Ordered().Select(e => e.Activity).ToArray();
            }
        }
    }

    /// <summary>Adds or replaces an activity.</summary>
    public void Post(IslandActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentException.ThrowIfNullOrWhiteSpace(activity.Id);
        if (activity.Duration is { } d && d <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(activity), "Duration must be positive or null.");
        }

        IslandStateChangedEventArgs? change;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var version = ++_sequence;
            var order = version;
            if (_entries.TryGetValue(activity.Id, out var existing))
            {
                existing.Timer?.Dispose();
                if (!activity.RequestsPeek)
                {
                    order = existing.Sequence; // an update keeps its place
                }
            }

            ITimer? timer = null;
            if (activity.Duration is { } duration)
            {
                var id = activity.Id;
                timer = _time.CreateTimer(_ => Expire(id, version), null, duration, Timeout.InfiniteTimeSpan);
            }

            _entries[activity.Id] = new Entry(activity, order, version, timer);
            change = Evaluate(IslandStateChangeReason.Activated);
        }

        Raise(change);
    }

    /// <summary>Removes an activity. Returns false when it was not active.</summary>
    public bool Dismiss(string id)
    {
        IslandStateChangedEventArgs? change;
        lock (_gate)
        {
            if (!_entries.Remove(id, out var entry))
            {
                return false;
            }

            entry.Timer?.Dispose();
            change = Evaluate(IslandStateChangeReason.Dismissed);
        }

        Raise(change);
        return true;
    }

    /// <summary>Removes every activity.</summary>
    public void Clear()
    {
        IslandStateChangedEventArgs? change;
        lock (_gate)
        {
            foreach (var e in _entries.Values)
            {
                e.Timer?.Dispose();
            }

            _entries.Clear();
            change = Evaluate(IslandStateChangeReason.Cleared);
        }

        Raise(change);
    }

    public bool IsActive(string id)
    {
        lock (_gate) { return _entries.ContainsKey(id); }
    }

    private void Expire(string id, long version)
    {
        IslandStateChangedEventArgs? change;
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(id, out var entry) || entry.Version != version)
            {
                return; // replaced or already removed
            }

            _entries.Remove(id);
            entry.Timer?.Dispose();
            change = Evaluate(IslandStateChangeReason.Expired);
        }

        Raise(change);
    }

    private IEnumerable<Entry> Ordered() =>
        _entries.Values
            .OrderByDescending(e => e.Activity.Priority)
            .ThenByDescending(e => e.Sequence);

    /// <summary>Must be called under the lock. Returns the change to raise (outside the lock), if any.</summary>
    private IslandStateChangedEventArgs? Evaluate(IslandStateChangeReason reason)
    {
        var previous = _current;
        var next = Ordered().FirstOrDefault()?.Activity;
        _current = next;

        if (ReferenceEquals(previous, next))
        {
            // e.g. a lower-priority activity was queued or replaced: what is shown did not change.
            return null;
        }

        if (previous is not null && next is not null && previous.Id == next.Id)
        {
            return new IslandStateChangedEventArgs(previous, next, IslandStateChangeReason.Updated);
        }

        return new IslandStateChangedEventArgs(previous, next, reason);
    }

    private void Raise(IslandStateChangedEventArgs? change)
    {
        if (change is not null)
        {
            StateChanged?.Invoke(this, change);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var e in _entries.Values)
            {
                e.Timer?.Dispose();
            }

            _entries.Clear();
            _current = null;
        }
    }
}
