using Dynotch.Core.Modules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Productivity;

/// <summary>Quick notes (spec §26): create, edit, delete, pin, search, color and date, stored in SQLite.</summary>
public sealed class NotesModule : IIslandModule
{
    public const int MaxLength = 20_000;

    private readonly INoteStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly SerialWriter _writer;
    private List<NoteItem> _notes = [];

    public NotesModule(INoteStore store, TimeProvider? time = null, ILogger<NotesModule>? logger = null)
    {
        _store = store;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _writer = new SerialWriter(_logger, "A note");
    }

    public string Id => "dynotch.notes";

    public event EventHandler? Changed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _notes = stored.ToList();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notes could not be loaded.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync(CancellationToken cancellationToken) => FlushAsync();

    /// <summary>Pinned first, then most recently edited. With a query, only notes containing it (any case or accent).</summary>
    public IReadOnlyList<NoteItem> Search(string? query = null)
    {
        NoteItem[] all;
        lock (_gate)
        {
            all = _notes.ToArray();
        }

        return Filter(all, query);
    }

    public static IReadOnlyList<NoteItem> Filter(IEnumerable<NoteItem> notes, string? query)
    {
        var q = query?.Trim();
        var compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        const System.Globalization.CompareOptions options = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        return notes
            .Where(n => string.IsNullOrEmpty(q) || compare.IndexOf(n.Text, q, options) >= 0)
            .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.UpdatedAt).ToList();
    }

    public NoteItem? Find(string id)
    {
        lock (_gate)
        {
            return _notes.FirstOrDefault(n => n.Id == id);
        }
    }

    public NoteItem Create(string text = "", NoteColor color = NoteColor.Default)
    {
        var now = _time.GetUtcNow();
        var note = new NoteItem { Text = Clip(text), Color = color, CreatedAt = now, UpdatedAt = now };
        Apply(note);
        return note;
    }

    /// <summary>Saves new text. An unchanged note keeps its date.</summary>
    public void SetText(string id, string text)
    {
        if (Find(id) is { } note && note.Text != Clip(text))
        {
            Apply(note with { Text = Clip(text), UpdatedAt = _time.GetUtcNow() });
        }
    }

    public void SetColor(string id, NoteColor color)
    {
        if (Find(id) is { } note && note.Color != color)
        {
            Apply(note with { Color = color });
        }
    }

    public void SetPinned(string id, bool pinned)
    {
        if (Find(id) is { } note && note.Pinned != pinned)
        {
            Apply(note with { Pinned = pinned });
        }
    }

    public void Delete(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _notes.RemoveAll(n => n.Id == id) > 0;
        }

        if (removed)
        {
            Persist(store => store.DeleteAsync(id));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A note left empty after editing is not worth keeping.</summary>
    public void DeleteIfEmpty(string id)
    {
        if (Find(id) is { } note && string.IsNullOrWhiteSpace(note.Text))
        {
            Delete(id);
        }
    }

    private static string Clip(string text) => text.Length > MaxLength ? text[..MaxLength] : text;

    private void Apply(NoteItem note)
    {
        lock (_gate)
        {
            var index = _notes.FindIndex(n => n.Id == note.Id);
            if (index >= 0)
            {
                _notes[index] = note;
            }
            else
            {
                _notes.Add(note);
            }
        }

        Persist(store => store.UpsertAsync(note));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist(Func<INoteStore, Task> write) => _writer.Enqueue(() => write(_store));

    /// <summary>Completes when every change so far is saved.</summary>
    public Task FlushAsync() => _writer.FlushAsync();
}
