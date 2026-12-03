namespace Dynotch.Core.Islands;

/// <summary>How the island reacts to the pointer.</summary>
public enum InteractionMode
{
    /// <summary>Expands as soon as the cursor reaches it.</summary>
    Hover,

    /// <summary>Expands only on click.</summary>
    Click,

    /// <summary>Expands after the cursor rests on it for <see cref="InteractionOptions.HoverDelay"/>.</summary>
    HoverDelay,

    /// <summary>Always expanded.</summary>
    AlwaysVisible,

    /// <summary>Hidden while there is nothing relevant; hover reveals it.</summary>
    Smart,
}

/// <summary>Timing options for <see cref="IslandInteractionController"/>.</summary>
public sealed record InteractionOptions
{
    public InteractionMode Mode { get; init; } = InteractionMode.Hover;

    /// <summary>Delay before expanding in <see cref="InteractionMode.HoverDelay"/> mode.</summary>
    public TimeSpan HoverDelay { get; init; } = TimeSpan.FromMilliseconds(350);

    /// <summary>Time the island stays open after the cursor leaves ("tiempo de permanencia").</summary>
    public TimeSpan Dwell { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>How long a peeking activity keeps the island expanded.</summary>
    public TimeSpan PeekDuration { get; init; } = TimeSpan.FromSeconds(3);
}

public sealed class IslandPresentationChangedEventArgs(IslandPresentation previous, IslandPresentation current) : EventArgs
{
    public IslandPresentation Previous { get; } = previous;
    public IslandPresentation Current { get; } = current;
}
