using Dynotch.Core.Layout;
using Dynotch.Core.Localization;
using Dynotch.Core.Recording;
using Windows.Graphics.Capture;

namespace Dynotch.App.Platform.Recording;

/// <summary>A capture source backed by Windows.Graphics.Capture, optionally cropped to a rectangle (regions).</summary>
internal sealed class WindowsCaptureSource : CaptureSource
{
    private readonly Func<GraphicsCaptureItem> _createItem;

    private WindowsCaptureSource(CaptureTarget kind, string displayName, Func<GraphicsCaptureItem> createItem, PixelRect? crop)
        : base(kind, displayName)
    {
        _createItem = createItem;
        Crop = crop;
    }

    /// <summary>Crop in pixels relative to the captured monitor (regions only).</summary>
    public PixelRect? Crop { get; }

    public GraphicsCaptureItem CreateItem() => _createItem();

    public static WindowsCaptureSource ForMonitor(CaptureTarget kind, nint hmonitor, int index) =>
        new(kind, Loc.Format("Rec_ScreenName", index), () => CaptureInterop.ItemForMonitor(hmonitor), null);

    public static WindowsCaptureSource ForItem(GraphicsCaptureItem item) =>
        new(CaptureTarget.Window, string.IsNullOrWhiteSpace(item.DisplayName) ? Loc.Get("Rec_TargetWindow") : item.DisplayName, () => item, null);

    public static WindowsCaptureSource ForRegion(nint hmonitor, PixelRect region) =>
        new(CaptureTarget.Region, Loc.Format("Rec_RegionName", region.Width, region.Height), () => CaptureInterop.ItemForMonitor(hmonitor), region);
}
