using Dynotch.Core.Layout;

namespace Dynotch.Core.Displays;

/// <summary>Snapshot of a connected monitor.</summary>
/// <param name="DeviceName">OS device name (e.g. <c>\\.\DISPLAY1</c>); the stable key we persist.</param>
/// <param name="Index">1-based ordinal used for display names.</param>
public sealed record DisplayInfo(
    string DeviceName,
    int Index,
    PixelRect Bounds,
    PixelRect WorkArea,
    double Scale,
    bool IsPrimary)
{
    public bool IsPortrait => Bounds.Height > Bounds.Width;
}

/// <summary>Which monitor hosts the island.</summary>
public enum MonitorMode
{
    Primary,
    Specific,
    FollowCursor,
    FollowActiveWindow,
}

/// <summary>Platform service that enumerates monitors. Implemented with Win32 in the app.</summary>
public interface IDisplayService
{
    IReadOnlyList<DisplayInfo> GetDisplays();

    /// <summary>Monitor containing the point (physical pixels), or nearest.</summary>
    DisplayInfo? GetDisplayFromPoint(int x, int y);

    /// <summary>Raised (debounced) when monitors, resolution, DPI, orientation or work area change.</summary>
    event EventHandler? DisplaysChanged;
}

/// <summary>Chooses the host monitor according to <see cref="MonitorMode"/>.</summary>
public static class MonitorSelector
{
    /// <param name="displays">Connected monitors.</param>
    /// <param name="mode">Selection mode.</param>
    /// <param name="specificDeviceName">Device name for <see cref="MonitorMode.Specific"/>.</param>
    /// <param name="dynamicCandidate">Monitor under the cursor / active window for the follow modes.</param>
    public static DisplayInfo? Select(
        IReadOnlyList<DisplayInfo> displays,
        MonitorMode mode,
        string? specificDeviceName,
        DisplayInfo? dynamicCandidate)
    {
        ArgumentNullException.ThrowIfNull(displays);
        if (displays.Count == 0)
        {
            return null;
        }

        var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];

        return mode switch
        {
            MonitorMode.Specific => displays.FirstOrDefault(d =>
                string.Equals(d.DeviceName, specificDeviceName, StringComparison.OrdinalIgnoreCase)) ?? primary,
            MonitorMode.FollowCursor or MonitorMode.FollowActiveWindow =>
                (dynamicCandidate is null ? null : displays.FirstOrDefault(d =>
                    string.Equals(d.DeviceName, dynamicCandidate.DeviceName, StringComparison.OrdinalIgnoreCase))) ?? primary,
            _ => primary,
        };
    }
}
