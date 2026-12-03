namespace Dynotch.Core.Layout;

/// <summary>Inputs for <see cref="IslandPlacementCalculator"/>.</summary>
/// <param name="MonitorBounds">Full monitor rectangle in physical pixels.</param>
/// <param name="WorkArea">Monitor rectangle excluding the taskbar, physical pixels.</param>
/// <param name="Scale">DPI scale (1.0 = 96 DPI).</param>
/// <param name="Anchor">Position on the monitor.</param>
/// <param name="Style">Notch or floating.</param>
/// <param name="MarginDip">Distance to the edge (ignored for notch).</param>
/// <param name="MaxIslandSize">Largest size the island can reach (the panel), in DIPs.</param>
/// <param name="ShadowPaddingDip">Room reserved around the island for its shadow.</param>
public sealed record PlacementInput(
    PixelRect MonitorBounds,
    PixelRect WorkArea,
    double Scale,
    IslandAnchor Anchor,
    IslandStyle Style,
    double MarginDip,
    DipSize MaxIslandSize,
    double ShadowPaddingDip);

/// <summary>Insets inside the host window around the island area, in DIPs.</summary>
public readonly record struct DipThickness(double Left, double Top, double Right, double Bottom);

/// <summary>Where the host window goes and how the island is laid out inside it.</summary>
/// <param name="WindowRect">Host window rectangle in physical pixels.</param>
/// <param name="CanvasSize">Host window client size in DIPs.</param>
/// <param name="Padding">Shadow padding inside the canvas around the island area.</param>
/// <param name="Alignment">Alignment of the island inside its area.</param>
/// <param name="Edge">Edge the notch is fused to (none when floating).</param>
public sealed record PlacementResult(
    PixelRect WindowRect,
    DipSize CanvasSize,
    DipThickness Padding,
    Alignment Alignment,
    EdgeVector Edge)
{
    /// <summary>Rectangle (canvas DIPs) occupied by an island of the given size.</summary>
    public DipRect IslandRect(DipSize size)
    {
        var areaW = CanvasSize.Width - Padding.Left - Padding.Right;
        var areaH = CanvasSize.Height - Padding.Top - Padding.Bottom;
        var x = Padding.Left + ((areaW - size.Width) * Alignment.X);
        var y = Padding.Top + ((areaH - size.Height) * Alignment.Y);
        return new DipRect(x, y, size.Width, size.Height);
    }
}

/// <summary>Pure geometry for positioning the island host window on a monitor.</summary>
public static class IslandPlacementCalculator
{
    public static PlacementResult Compute(PlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Scale <= 0 || double.IsNaN(input.Scale))
        {
            throw new ArgumentOutOfRangeException(nameof(input), "Scale must be positive.");
        }

        var notch = input.Style == IslandStyle.Notch;
        var align = input.Anchor.ToAlignment();
        var edge = notch ? input.Anchor.ToEdge() : EdgeVector.None;

        // A notch is fused to the physical edge, so it uses the full monitor; floating islands avoid the taskbar.
        var area = notch ? input.MonitorBounds : input.WorkArea;
        var scale = input.Scale;
        var pad = Math.Max(0, input.ShadowPaddingDip);
        var marginDip = notch ? 0 : Math.Max(0, input.MarginDip);

        // On sides facing a screen edge the shadow padding may not exceed the margin, otherwise the host
        // window would bleed onto an adjacent monitor. A notch (margin 0) therefore gets none on its fused edge.
        var edgePad = Math.Min(pad, marginDip);
        var padding = new DipThickness(
            align.X == 0 ? edgePad : pad,
            align.Y == 0 ? edgePad : pad,
            align.X == 1 ? edgePad : pad,
            align.Y == 1 ? edgePad : pad);

        var maxAreaWDip = Math.Max(1, (area.Width / scale) - padding.Left - padding.Right);
        var maxAreaHDip = Math.Max(1, (area.Height / scale) - padding.Top - padding.Bottom);
        var islandAreaW = Math.Clamp(input.MaxIslandSize.Width, 1, maxAreaWDip);
        var islandAreaH = Math.Clamp(input.MaxIslandSize.Height, 1, maxAreaHDip);

        var canvas = new DipSize(
            padding.Left + islandAreaW + padding.Right,
            padding.Top + islandAreaH + padding.Bottom);

        var margin = marginDip * scale;
        var areaWpx = islandAreaW * scale;
        var areaHpx = islandAreaH * scale;

        // Position of the island area (not the window) on screen.
        var ix = align.X switch
        {
            0 => area.X + margin,
            1 => area.Right - margin - areaWpx,
            _ => area.X + ((area.Width - areaWpx) / 2),
        };
        var iy = align.Y switch
        {
            0 => area.Y + margin,
            1 => area.Bottom - margin - areaHpx,
            _ => area.Y + ((area.Height - areaHpx) / 2),
        };

        var window = new PixelRect(
            (int)Math.Round(ix - (padding.Left * scale)),
            (int)Math.Round(iy - (padding.Top * scale)),
            (int)Math.Ceiling(canvas.Width * scale),
            (int)Math.Ceiling(canvas.Height * scale));

        return new PlacementResult(window, canvas, padding, align, edge);
    }
}
