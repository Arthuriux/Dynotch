namespace Dynotch.Core.Recording;

/// <summary>A saved recording.</summary>
public sealed record RecordingEntry(string Path, DateTimeOffset CreatedAt, TimeSpan Duration, long SizeBytes, int Width, int Height)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>Persists the library (the <c>Recordings</c> table).</summary>
public interface IRecordingStore
{
    Task<IReadOnlyList<RecordingEntry>> LoadAsync(CancellationToken cancellationToken = default);

    Task UpsertAsync(RecordingEntry entry, CancellationToken cancellationToken = default);

    Task DeleteAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>
/// The list of recordings made with Dynotch (newest first). Files that were moved or deleted outside Dynotch
/// disappear from the list the next time it is read. Thread-safe.
/// </summary>
public sealed class RecordingLibrary
{
    private readonly IRecordingStore _store;
    private readonly IRecordingFileSystem _files;
    private readonly object _gate = new();
    private List<RecordingEntry> _items = [];

    public RecordingLibrary(IRecordingStore store, IRecordingFileSystem files)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    public event EventHandler? Changed;

    /// <summary>Recordings whose file still exists, newest first.</summary>
    public IReadOnlyList<RecordingEntry> Items
    {
        get
        {
            List<RecordingEntry> missing;
            IReadOnlyList<RecordingEntry> result;
            lock (_gate)
            {
                missing = _items.Where(i => !_files.FileExists(i.Path)).ToList();
                if (missing.Count > 0)
                {
                    _items = _items.Except(missing).ToList();
                }

                result = _items.ToArray();
            }

            foreach (var m in missing)
            {
                _ = SafeAsync(() => _store.DeleteAsync(m.Path));
            }

            return result;
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _items = stored.OrderByDescending(s => s.CreatedAt).ToList();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task AddAsync(RecordingEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _items.RemoveAll(i => PathEquals(i.Path, entry.Path));
            _items.Insert(0, entry);
        }

        await SafeAsync(() => _store.UpsertAsync(entry)).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves the file to the Recycle Bin and forgets it.</summary>
    public async Task DeleteAsync(RecordingEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_files.FileExists(entry.Path))
        {
            _files.Recycle(entry.Path); // throws if the file is in use: the entry stays
        }

        lock (_gate)
        {
            _items.RemoveAll(i => PathEquals(i.Path, entry.Path));
        }

        await SafeAsync(() => _store.DeleteAsync(entry.Path)).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Renames the file (same folder). Returns the updated entry, or null when the name is invalid or taken.</summary>
    public async Task<RecordingEntry?> RenameAsync(RecordingEntry entry, string newName)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var clean = RecordingFiles.CleanName(newName);
        if (clean is null)
        {
            return null;
        }

        var folder = System.IO.Path.GetDirectoryName(entry.Path) ?? string.Empty;
        var target = System.IO.Path.Combine(folder, clean + RecordingFiles.Extension);
        if (string.Equals(target, entry.Path, StringComparison.Ordinal))
        {
            return entry;
        }

        // Case-only renames are allowed (same file); anything else must not overwrite.
        if (_files.FileExists(target) && !PathEquals(target, entry.Path))
        {
            return null;
        }

        _files.Move(entry.Path, target);
        var renamed = entry with { Path = target };
        lock (_gate)
        {
            var index = _items.FindIndex(i => PathEquals(i.Path, entry.Path));
            if (index >= 0)
            {
                _items[index] = renamed;
            }
        }

        await SafeAsync(() => _store.DeleteAsync(entry.Path)).ConfigureAwait(false);
        await SafeAsync(() => _store.UpsertAsync(renamed)).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return renamed;
    }

    private static bool PathEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static async Task SafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The library list is a convenience: a database hiccup must never lose the recording itself.
        }
    }
}
