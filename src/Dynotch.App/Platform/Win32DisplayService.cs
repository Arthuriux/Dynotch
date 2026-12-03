using Dynotch.Core.Displays;
using Dynotch.Core.Layout;

namespace Dynotch.App.Platform;

/// <summary>Monitor enumeration through EnumDisplayMonitors / GetMonitorInfo / GetDpiForMonitor.</summary>
internal sealed class Win32DisplayService : IDisplayService
{
    public event EventHandler? DisplaysChanged;

    /// <summary>Called by the window message hook on WM_DISPLAYCHANGE / work-area / DPI changes.</summary>
    public void NotifyChanged() => DisplaysChanged?.Invoke(this, EventArgs.Empty);

    public IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var handles = new List<nint>();
        Native.EnumDisplayMonitors(0, 0, (nint h, nint _, ref Native.RECT _, nint _) =>
        {
            handles.Add(h);
            return true;
        }, 0);

        var list = new List<DisplayInfo>(handles.Count);
        for (var i = 0; i < handles.Count; i++)
        {
            if (FromHandle(handles[i], i + 1) is { } info)
            {
                list.Add(info);
            }
        }

        return list.OrderBy(d => d.Index).ToArray();
    }

    public DisplayInfo? GetDisplayFromPoint(int x, int y) =>
        Match(Native.MonitorFromPoint(new Native.POINT { X = x, Y = y }, Native.MONITOR_DEFAULTTONEAREST));

    public DisplayInfo? GetDisplayForWindow(nint hwnd) =>
        Match(Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST));

    public DisplayInfo? GetDisplayUnderCursor() =>
        Native.GetCursorPos(out var p) ? GetDisplayFromPoint(p.X, p.Y) : null;

    private DisplayInfo? Match(nint hmon)
    {
        var target = FromHandle(hmon, 0);
        return target is null ? null : GetDisplays().FirstOrDefault(d => d.DeviceName == target.DeviceName) ?? target;
    }

    private static DisplayInfo? FromHandle(nint hmon, int ordinal)
    {
        if (hmon == 0)
        {
            return null;
        }

        var mi = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>(), szDevice = string.Empty };
        if (!Native.GetMonitorInfo(hmon, ref mi))
        {
            return null;
        }

        var scale = Native.GetDpiForMonitor(hmon, Native.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
        var index = ParseIndex(mi.szDevice) ?? ordinal;
        return new DisplayInfo(
            mi.szDevice,
            index,
            ToRect(mi.rcMonitor),
            ToRect(mi.rcWork),
            scale,
            (mi.dwFlags & Native.MONITORINFOF_PRIMARY) != 0);
    }

    private static int? ParseIndex(string device)
    {
        var digits = new string(device.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());
        return int.TryParse(digits, out var n) ? n : null;
    }

    private static PixelRect ToRect(Native.RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}
