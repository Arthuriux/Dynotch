namespace Dynotch.Core.Notifications;

/// <summary>
/// In-memory store of current notifications, grouped by app and conversation. Thread-safe.
/// Nothing is persisted: notification content never leaves memory (spec §43).
/// </summary>
public sealed class NotificationCenter
{
    public const int DefaultCapacity = 200;

    private readonly object _gate = new();
    private readonly List<IslandNotification> _items = [];
    private readonly int _capacity;

    public NotificationCenter(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public event EventHandler? Changed;

    /// <summary>Groups, most recent activity first.</summary>
    public IReadOnlyList<NotificationGroup> Groups
    {
        get
        {
            lock (_gate)
            {
                return BuildGroups();
            }
        }
    }

    public int Count
    {
        get { lock (_gate) { return _items.Count; } }
    }

    /// <summary>Apps that sent notifications (id → name), for the mute settings.</summary>
    public IReadOnlyDictionary<string, string> Apps
    {
        get
        {
            lock (_gate)
            {
                return _items.GroupBy(i => i.AppId, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Last().AppName, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>Adds (or replaces, same id) a notification and returns its group.</summary>
    public NotificationGroup Add(IslandNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        NotificationGroup group;
        lock (_gate)
        {
            _items.RemoveAll(i => i.Id == notification.Id);
            _items.Add(notification);
            _items.Sort((a, b) => a.Time.CompareTo(b.Time));
            while (_items.Count > _capacity)
            {
                _items.RemoveAt(0);
            }

            group = GroupFor(notification.GroupKey)!;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return group;
    }

    /// <summary>Removes one notification; returns its (possibly now empty → null) group key and remaining group.</summary>
    public (string Key, NotificationGroup? Remaining)? Remove(uint id)
    {
        (string, NotificationGroup?)? result;
        lock (_gate)
        {
            var item = _items.Find(i => i.Id == id);
            if (item is null)
            {
                return null;
            }

            _items.Remove(item);
            result = (item.GroupKey, GroupFor(item.GroupKey));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    /// <summary>Removes a whole group and returns the ids it contained.</summary>
    public IReadOnlyList<uint> RemoveGroup(string key)
    {
        List<uint> ids;
        lock (_gate)
        {
            ids = _items.Where(i => i.GroupKey == key).Select(i => i.Id).ToList();
            _items.RemoveAll(i => i.GroupKey == key);
        }

        if (ids.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return ids;
    }

    /// <summary>Removes everything from an app (e.g. when it is muted).</summary>
    public IReadOnlyList<uint> RemoveApp(string appId)
    {
        List<uint> ids;
        lock (_gate)
        {
            ids = _items.Where(i => string.Equals(i.AppId, appId, StringComparison.OrdinalIgnoreCase)).Select(i => i.Id).ToList();
            _items.RemoveAll(i => string.Equals(i.AppId, appId, StringComparison.OrdinalIgnoreCase));
        }

        if (ids.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return ids;
    }

    public IReadOnlyList<uint> Clear()
    {
        List<uint> ids;
        lock (_gate)
        {
            ids = _items.Select(i => i.Id).ToList();
            _items.Clear();
        }

        if (ids.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return ids;
    }

    public NotificationGroup? GetGroup(string key)
    {
        lock (_gate)
        {
            return GroupFor(key);
        }
    }

    private NotificationGroup? GroupFor(string key)
    {
        var items = _items.Where(i => i.GroupKey == key).ToArray();
        return items.Length == 0 ? null : new NotificationGroup(key, items);
    }

    private NotificationGroup[] BuildGroups() =>
        _items.GroupBy(i => i.GroupKey)
            .Select(g => new NotificationGroup(g.Key, g.ToArray()))
            .OrderByDescending(g => g.Time)
            .ToArray();
}
