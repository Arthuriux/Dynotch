using Dynotch.Core.Layout;

namespace Dynotch.Tests.Layout;

public class IslandPlacementCalculatorTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Work = new(0, 0, 1920, 1032); // bottom taskbar

    private static PlacementInput Input(IslandAnchor anchor, IslandStyle style, double scale = 1, double margin = 10, double pad = 20) =>
        new(Monitor, Work, scale, anchor, style, margin, new DipSize(500, 300), pad);

    [Fact]
    public void Floating_top_center_is_centered_with_margin_and_shadow_padding()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.TopCenter, IslandStyle.Floating));
        // Top padding is limited to the 10 DIP margin so the window never crosses the monitor edge.
        Assert.Equal(new DipThickness(20, 10, 20, 20), r.Padding);
        Assert.Equal(new DipSize(540, 330), r.CanvasSize);
        // Island area x = (1920-500)/2 = 710, minus 20 padding.
        Assert.Equal(new PixelRect(690, 0, 540, 330), r.WindowRect);
        Assert.True(r.Edge.IsNone);
    }

    [Fact]
    public void Notch_top_has_no_margin_and_no_padding_on_fused_edge()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.TopCenter, IslandStyle.Notch));
        Assert.Equal(new DipThickness(20, 0, 20, 20), r.Padding);
        Assert.Equal(0, r.WindowRect.Y);
        Assert.Equal(new EdgeVector(0, -1), r.Edge);
    }

    [Fact]
    public void Floating_bottom_uses_work_area()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.BottomRight, IslandStyle.Floating));
        // island area right edge = 1920 - 10; bottom = 1032 - 10.
        Assert.Equal(1920 - 10 - 500 - 20, r.WindowRect.X);
        Assert.Equal(1032 - 10 - 300 - 20, r.WindowRect.Y);
        Assert.Equal(new Alignment(1, 1), r.Alignment);
    }

    [Fact]
    public void Notch_bottom_uses_full_monitor()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.BottomCenter, IslandStyle.Notch));
        Assert.Equal(1080, r.WindowRect.Bottom);
    }

    [Theory]
    [InlineData(IslandAnchor.CenterLeft, -1, 0)]
    [InlineData(IslandAnchor.CenterRight, 1, 0)]
    [InlineData(IslandAnchor.BottomLeft, 0, 1)]
    public void Notch_edges(IslandAnchor anchor, int ex, int ey)
    {
        var r = IslandPlacementCalculator.Compute(Input(anchor, IslandStyle.Notch));
        Assert.Equal(new EdgeVector(ex, ey), r.Edge);
    }

    [Fact]
    public void Scales_to_physical_pixels()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.TopLeft, IslandStyle.Floating, scale: 1.5));
        // Margin 10 DIP = 15 px; edge padding limited to the margin, so the window starts at the monitor origin.
        Assert.Equal(new PixelRect(0, 0, 795, 495), r.WindowRect);
    }

    [Fact]
    public void Respects_monitor_origin_on_secondary_displays()
    {
        var input = Input(IslandAnchor.TopCenter, IslandStyle.Notch) with
        {
            MonitorBounds = new PixelRect(-2560, 200, 2560, 1440),
            WorkArea = new PixelRect(-2560, 200, 2560, 1400),
        };
        var r = IslandPlacementCalculator.Compute(input);
        Assert.Equal(200, r.WindowRect.Y);
        Assert.Equal(-2560 + ((2560 - 500) / 2) - 20, r.WindowRect.X);
    }

    [Fact]
    public void Clamps_island_to_small_monitors()
    {
        var input = Input(IslandAnchor.TopCenter, IslandStyle.Floating) with
        {
            MonitorBounds = new PixelRect(0, 0, 400, 300),
            WorkArea = new PixelRect(0, 0, 400, 300),
        };
        var r = IslandPlacementCalculator.Compute(input);
        Assert.True(r.CanvasSize.Width <= 400);
        Assert.True(r.CanvasSize.Height <= 300);
    }

    [Fact]
    public void IslandRect_aligns_inside_canvas()
    {
        var r = IslandPlacementCalculator.Compute(Input(IslandAnchor.TopCenter, IslandStyle.Floating));
        var rect = r.IslandRect(new DipSize(200, 36));
        Assert.Equal(new DipRect(20 + 150, 10, 200, 36), rect);

        var br = IslandPlacementCalculator.Compute(Input(IslandAnchor.BottomRight, IslandStyle.Floating));
        var rect2 = br.IslandRect(new DipSize(200, 36));
        Assert.Equal(new DipRect(20 + 300, 20 + 264, 200, 36), rect2);
    }

    [Fact]
    public void Invalid_scale_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IslandPlacementCalculator.Compute(Input(IslandAnchor.TopCenter, IslandStyle.Floating, scale: 0)));
    }
}
