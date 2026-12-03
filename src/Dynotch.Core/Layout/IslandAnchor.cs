namespace Dynotch.Core.Layout;

/// <summary>Where the island sits on its monitor.</summary>
public enum IslandAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    CenterLeft,
    CenterRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

/// <summary>Visual attachment style.</summary>
public enum IslandStyle
{
    /// <summary>Fused to the screen edge (no margin, edge-side corners hidden).</summary>
    Notch,

    /// <summary>Floats separated from the edge by a margin.</summary>
    Floating,
}

/// <summary>Alignment factors: 0 = start, 0.5 = center, 1 = end.</summary>
public readonly record struct Alignment(double X, double Y);

/// <summary>Unit vector pointing to the screen edge the notch is fused to ((0,-1) = top). Zero for floating islands.</summary>
public readonly record struct EdgeVector(int X, int Y)
{
    public static EdgeVector None => default;
    public bool IsNone => X == 0 && Y == 0;
}

public static class IslandAnchorExtensions
{
    public static Alignment ToAlignment(this IslandAnchor anchor) => anchor switch
    {
        IslandAnchor.TopLeft => new(0, 0),
        IslandAnchor.TopCenter => new(0.5, 0),
        IslandAnchor.TopRight => new(1, 0),
        IslandAnchor.CenterLeft => new(0, 0.5),
        IslandAnchor.CenterRight => new(1, 0.5),
        IslandAnchor.BottomLeft => new(0, 1),
        IslandAnchor.BottomCenter => new(0.5, 1),
        IslandAnchor.BottomRight => new(1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(anchor), anchor, null),
    };

    /// <summary>The edge a notch at this anchor attaches to.</summary>
    public static EdgeVector ToEdge(this IslandAnchor anchor) => anchor switch
    {
        IslandAnchor.TopLeft or IslandAnchor.TopCenter or IslandAnchor.TopRight => new(0, -1),
        IslandAnchor.BottomLeft or IslandAnchor.BottomCenter or IslandAnchor.BottomRight => new(0, 1),
        IslandAnchor.CenterLeft => new(-1, 0),
        IslandAnchor.CenterRight => new(1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(anchor), anchor, null),
    };
}
