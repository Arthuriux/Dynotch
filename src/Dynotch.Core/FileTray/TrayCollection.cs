namespace Dynotch.Core.FileTray;

/// <summary>Ordered set of tray items (newest first, unique by path). Thread-safe.</summary>
public sealed class TrayCollection
{
    public const int DefaultCapacity = 200;

    private readonly object _gate = new();
    private readonly List<TrayItem> _items = [];
    private readonly int _capacity;

    public TrayCollection(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<TrayItem> Items
    {
        get { lock (_gate) { return _items.ToArray(); } }
    }

    public int Count
    {
        get { lock (_gate) { return _items.Count; } }
    }

    /// <summary>Adds items (re-adding a path moves it to the top). Returns the items actually stored.</summary>
    public IReadOnlyList<TrayItem> Add(IEnumerable<TrayItem> items)
    {
        var added = new List<TrayItem>();
        lock (_gate)
        {
            foreach (var item in items)
            {
                _items.RemoveAll(i => string.Equals(i.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                _items.Insert(0, item);
                added.RemoveAll(i => string.Equals(i.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                added.Add(item);
            }

            if (_items.Count > _capacity)
            {
                _items.RemoveRange(_capacity, _items.Count - _capacity);
            }
        }

        if (added.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return added;
    }

    public bool Remove(string path)
    {
        bool removed;
        lock (_gate)
        {
            removed = _items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>Removes the items matching <paramref name="predicate"/>; returns how many.</summary>
    public int RemoveWhere(Func<TrayItem, bool> predicate)
    {
        int removed;
        lock (_gate)
        {
            removed = _items.RemoveAll(i => predicate(i));
        }

        if (removed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_items.Count == 0)
            {
                return;
            }

            _items.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
