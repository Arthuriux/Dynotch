using System.Runtime.InteropServices;
using Dynotch.App.Platform;
using Dynotch.Core.Displays;

namespace Dynotch.IntegrationTests;

/// <summary>Spec §55 "multi-monitor": the real monitor enumeration against what Windows reports directly.</summary>
public class MultiMonitorTests
{
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private const int SM_CMONITORS = 80;

    [Fact]
    public void Enumerates_every_monitor_with_exactly_one_primary()
    {
        var displays = new Win32DisplayService().GetDisplays();

        Assert.Equal(GetSystemMetrics(SM_CMONITORS), displays.Count);
        Assert.Single(displays, d => d.IsPrimary);
        Assert.Equal(displays.Count, displays.Select(d => d.DeviceName).Distinct().Count());
        // The primary monitor's top-left corner is the origin of the virtual screen.
        var primary = displays.Single(d => d.IsPrimary);
        Assert.Equal((0, 0), (primary.Bounds.X, primary.Bounds.Y));
    }

    [Fact]
    public void Geometry_is_consistent()
    {
        var displays = new Win32DisplayService().GetDisplays();
        foreach (var d in displays)
        {
            Assert.True(d.Bounds.Width > 0 && d.Bounds.Height > 0, d.DeviceName);
            Assert.InRange(d.Scale, 1.0, 5.0);
            // The work area (without the taskbar) lies inside the monitor.
            Assert.True(d.WorkArea.X >= d.Bounds.X && d.WorkArea.Y >= d.Bounds.Y, d.DeviceName);
            Assert.True(d.WorkArea.X + d.WorkArea.Width <= d.Bounds.X + d.Bounds.Width, d.DeviceName);
            Assert.True(d.WorkArea.Y + d.WorkArea.Height <= d.Bounds.Y + d.Bounds.Height, d.DeviceName);
        }

        // Monitors never overlap.
        for (var i = 0; i < displays.Count; i++)
        {
            for (var j = i + 1; j < displays.Count; j++)
            {
                var a = displays[i].Bounds;
                var b = displays[j].Bounds;
                var overlap = a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
                Assert.False(overlap, $"{displays[i].DeviceName} / {displays[j].DeviceName}");
            }
        }
    }

    [Fact]
    public void Point_lookup_finds_the_monitor_that_contains_it()
    {
        var service = new Win32DisplayService();
        foreach (var d in service.GetDisplays())
        {
            var center = service.GetDisplayFromPoint(d.Bounds.X + (d.Bounds.Width / 2), d.Bounds.Y + (d.Bounds.Height / 2));
            Assert.Equal(d.DeviceName, center?.DeviceName);
        }

        // A point far outside every monitor resolves to the nearest one instead of nothing.
        Assert.NotNull(service.GetDisplayFromPoint(-1_000_000, -1_000_000));
    }

    [Fact]
    public void Selection_modes_always_resolve_on_this_machine()
    {
        var displays = new Win32DisplayService().GetDisplays();
        Assert.True(MonitorSelector.Select(displays, MonitorMode.Primary, null, null)!.IsPrimary);
        // A monitor that was unplugged falls back instead of leaving the island nowhere.
        Assert.NotNull(MonitorSelector.Select(displays, MonitorMode.Specific, @"\\.\DISPLAY_GONE", null));
    }
}
