namespace Dynotch.Core.Notifications;

/// <summary>Set difference between two snapshots of notification ids (used when the platform has to be polled).</summary>
public static class NotificationDiff
{
    public static (IReadOnlyList<uint> Added, IReadOnlyList<uint> Removed) Compute(IReadOnlyCollection<uint> known, IReadOnlyCollection<uint> current)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(current);
        var knownSet = known as ISet<uint> ?? new HashSet<uint>(known);
        var currentSet = current as ISet<uint> ?? new HashSet<uint>(current);
        var added = current.Where(id => !knownSet.Contains(id)).Distinct().ToArray();
        var removed = known.Where(id => !currentSet.Contains(id)).Distinct().ToArray();
        return (added, removed);
    }
}
