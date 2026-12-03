using System.Text.Json.Serialization;

namespace Dynotch.Core.Productivity;

public enum TaskPriority
{
    None,
    Low,
    Medium,
    High,
}

/// <summary>The three task views of spec §25.</summary>
public enum TaskView
{
    Today,
    Upcoming,
    Completed,
}

/// <summary>A local task (spec §25). Dates are local calendar dates; the reminder is an exact moment.</summary>
public sealed record TaskItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Title { get; init; } = string.Empty;

    public TaskPriority Priority { get; init; }

    /// <summary>Due day (no time), or null for "no date".</summary>
    public DateOnly? Due { get; init; }

    /// <summary>When to remind, or null.</summary>
    public DateTimeOffset? RemindAt { get; init; }

    /// <summary>The reminder for <see cref="RemindAt"/> already went off.</summary>
    public bool Reminded { get; init; }

    public bool Completed { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    [JsonIgnore]
    public bool HasPendingReminder => !Completed && !Reminded && RemindAt is not null;
}

/// <summary>Colors a note can take (spec §26). Stored by name: never rename.</summary>
public enum NoteColor
{
    Default,
    Yellow,
    Green,
    Blue,
    Pink,
    Purple,
}

/// <summary>A quick note (spec §26). The first line works as its title.</summary>
public sealed record NoteItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Text { get; init; } = string.Empty;

    public NoteColor Color { get; init; }

    public bool Pinned { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    [JsonIgnore]
    public string Title => FirstLine(Text);

    [JsonIgnore]
    public string Preview
    {
        get
        {
            var text = Text.Trim();
            var newline = text.IndexOf('\n');
            return newline < 0 ? string.Empty : string.Join(' ', text[(newline + 1)..].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        }
    }

    internal static string FirstLine(string text)
    {
        var t = text.Trim();
        var newline = t.IndexOf('\n');
        return (newline < 0 ? t : t[..newline]).Trim();
    }
}

public enum QuickLaunchKind
{
    App,
    Folder,
    File,
    Url,
}

/// <summary>A pinned app, folder, file or URL (spec §29).</summary>
public sealed record QuickLaunchItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public QuickLaunchKind Kind { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>Program, folder or file path, or the URL.</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>Command-line arguments (apps only).</summary>
    public string Arguments { get; init; } = string.Empty;

    /// <summary>Optional image (png, ico, jpg) to use instead of the target's own icon.</summary>
    public string? IconPath { get; init; }
}

public interface ITaskStore
{
    Task<IReadOnlyList<TaskItem>> LoadAsync(CancellationToken cancellationToken = default);

    Task UpsertAsync(TaskItem task, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface INoteStore
{
    Task<IReadOnlyList<NoteItem>> LoadAsync(CancellationToken cancellationToken = default);

    Task UpsertAsync(NoteItem note, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IQuickLaunchStore
{
    Task<IReadOnlyList<QuickLaunchItem>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves the whole list in this order (it is short).</summary>
    Task SaveAsync(IReadOnlyList<QuickLaunchItem> items, CancellationToken cancellationToken = default);
}
