namespace Dynotch.Core.Islands;

/// <summary>Visual size class of the island.</summary>
public enum IslandPresentation
{
    /// <summary>Not visible (still hit-testable for hover in Smart mode, unless hidden by the user).</summary>
    Hidden,

    /// <summary>Small capsule: time, icons, timers.</summary>
    Compact,

    /// <summary>Grown capsule with detailed information.</summary>
    Expanded,

    /// <summary>Large temporary panel (widgets, controls).</summary>
    Panel,
}
