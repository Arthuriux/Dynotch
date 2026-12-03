namespace Dynotch.Core.Clipboard;

/// <summary>
/// Clipboard history: newest first, duplicates collapse into one entry moved to the top, pinned entries are kept
/// regardless of the limit. Thread-safe.
/// </summary>
public sealed class ClipboardHistory
{
    private readonly object _gate = new();
    private readonly List<ClipboardEntry> _items = []; // newest first
    private int _limit;

    public ClipboardHistory(int limit = 100)
    {
        _limit = Math.Max(1, limit);
    }

    public event EventHandler? Changed;

    public int Limit
    {
        get { lock (_gate) { return _limit; } }
    }

    public int Count
    {
        get { lock (_gate) { return _items.Count; } }
    }

    /// <summary>Pinned first, then newest first.</summary>
    public IReadOnlyList<ClipboardEntry> Items
    {
        get { lock (_gate) { return Ordered().ToArray(); } }
    }

    public IReadOnlyList<ClipboardEntry> Query(ClipboardFilter filter, string? search)
    {
        lock (_gate)
        {
            return Ordered().Where(e => e.Matches(filter) && e.Matches(search)).ToArray();
        }
    }

    public bool ContainsHash(string hash)
    {
        lock (_gate) { return _items.Exists(e => e.Hash == hash); }
    }

    public ClipboardEntry? Get(string id)
    {
        lock (_gate) { return _items.Find(e => e.Id == id); }
    }

    /// <summary>Replaces the content (startup load). Returns entries trimmed by the limit.</summary>
    public IReadOnlyList<ClipboardEntry> Load(IEnumerable<ClipboardEntry> entries)
    {
        List<ClipboardEntry> trimmed;
        lock (_gate)
        {
            _items.Clear();
            foreach (var e in entries.OrderByDescending(e => e.CapturedAt))
            {
                if (_items.All(x => x.Hash != e.Hash))
                {
                    _items.Add(e);
                }
            }

            trimmed = Trim();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return trimmed;
    }

    /// <summary>
    /// Adds an entry. A duplicate (same content) is moved to the top keeping its id and pin.
    /// </summary>
    /// <returns>The stored entry, whether it was a duplicate, and entries evicted by the limit.</returns>
    public (ClipboardEntry Entry, bool WasDuplicate, IReadOnlyList<ClipboardEntry> Evicted) Add(ClipboardEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ClipboardEntry stored;
        bool duplicate;
        List<ClipboardEntry> evicted;
        lock (_gate)
        {
            var existing = _items.Find(e => e.Hash == entry.Hash);
            duplicate = existing is not null;
            if (existing is not null)
            {
                _items.Remove(existing);
                stored = existing with { CapturedAt = entry.CapturedAt };
            }
            else
            {
                stored = entry;
            }

            _items.Insert(0, stored);
            evicted = Trim();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return (stored, duplicate, evicted);
    }

    public ClipboardEntry? SetPinned(string id, bool pinned)
    {
        ClipboardEntry? updated;
        lock (_gate)
        {
            var i = _items.FindIndex(e => e.Id == id);
            if (i < 0 || _items[i].IsPinned == pinned)
            {
                return i < 0 ? null : _items[i];
            }

            updated = _items[i] with { IsPinned = pinned };
            _items[i] = updated;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public ClipboardEntry? Remove(string id)
    {
        ClipboardEntry? removed;
        lock (_gate)
        {
            removed = _items.Find(e => e.Id == id);
            if (removed is null)
            {
                return null;
            }

            _items.Remove(removed);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    /// <summary>Removes everything (optionally keeping pinned items) and returns what was removed.</summary>
    public IReadOnlyList<ClipboardEntry> Clear(bool keepPinned)
    {
        List<ClipboardEntry> removed;
        lock (_gate)
        {
            removed = _items.Where(e => !keepPinned || !e.IsPinned).ToList();
            _items.RemoveAll(removed.Contains);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    /// <summary>Changes the limit; returns entries evicted.</summary>
    public IReadOnlyList<ClipboardEntry> SetLimit(int limit)
    {
        List<ClipboardEntry> evicted;
        lock (_gate)
        {
            _limit = Math.Max(1, limit);
            evicted = Trim();
        }

        if (evicted.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return evicted;
    }

    private IEnumerable<ClipboardEntry> Ordered() =>
        _items.Where(e => e.IsPinned).Concat(_items.Where(e => !e.IsPinned));

    /// <summary>Keeps at most <see cref="_limit"/> unpinned entries (oldest go first). Caller holds the lock.</summary>
    private List<ClipboardEntry> Trim()
    {
        var evicted = new List<ClipboardEntry>();
        var unpinned = _items.Count(e => !e.IsPinned);
        for (var i = _items.Count - 1; i >= 0 && unpinned > _limit; i--)
        {
            if (!_items[i].IsPinned)
            {
                evicted.Add(_items[i]);
                _items.RemoveAt(i);
                unpinned--;
            }
        }

        return evicted;
    }
}
