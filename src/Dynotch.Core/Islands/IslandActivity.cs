namespace Dynotch.Core.Islands;

/// <summary>
/// Something that wants to be shown by the island (a song, a notification, a running timer...).
/// Activities are immutable; post a new instance with the same <see cref="Id"/> to update one.
/// </summary>
public sealed record IslandActivity
{
    /// <summary>Stable identifier. Posting an activity with an existing id replaces it.</summary>
    public required string Id { get; init; }

    public required IslandActivityKind Kind { get; init; }

    public IslandPriority Priority { get; init; } = IslandPriority.Normal;

    /// <summary>How long the activity stays active. <c>null</c> = until dismissed.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>When true the island briefly expands ("peeks") when this activity becomes current.</summary>
    public bool RequestsPeek { get; init; }

    /// <summary>Already-localized primary text.</summary>
    public string? Title { get; init; }

    /// <summary>Already-localized secondary text.</summary>
    public string? Subtitle { get; init; }

    /// <summary>Icon glyph (Segoe Fluent Icons code point) or null for the default of the kind.</summary>
    public string? Glyph { get; init; }

    /// <summary>Module-specific data used by the view that renders this activity.</summary>
    public object? Payload { get; init; }
}
