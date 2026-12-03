using Dynotch.Core.Displays;
using Dynotch.Core.Layout;

namespace Dynotch.Tests.Settings;

public class MonitorSelectorTests
{
    private static readonly DisplayInfo D1 = new(@"\\.\DISPLAY1", 1, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true);
    private static readonly DisplayInfo D2 = new(@"\\.\DISPLAY2", 2, new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1400), 1.5, false);
    private static readonly IReadOnlyList<DisplayInfo> All = [D2, D1];

    [Fact]
    public void Primary() => Assert.Same(D1, MonitorSelector.Select(All, MonitorMode.Primary, null, null));

    [Fact]
    public void Specific_matches_case_insensitively() =>
        Assert.Same(D2, MonitorSelector.Select(All, MonitorMode.Specific, @"\\.\display2", null));

    [Fact]
    public void Specific_missing_falls_back_to_primary() =>
        Assert.Same(D1, MonitorSelector.Select(All, MonitorMode.Specific, @"\\.\DISPLAY9", null));

    [Fact]
    public void Follow_uses_candidate_or_primary()
    {
        Assert.Same(D2, MonitorSelector.Select(All, MonitorMode.FollowCursor, null, D2 with { Scale = 2 }));
        Assert.Same(D1, MonitorSelector.Select(All, MonitorMode.FollowActiveWindow, null, null));
    }

    [Fact]
    public void Empty_returns_null() => Assert.Null(MonitorSelector.Select([], MonitorMode.Primary, null, null));
}
