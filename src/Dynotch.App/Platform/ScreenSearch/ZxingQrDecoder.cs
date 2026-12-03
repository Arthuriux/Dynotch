using Dynotch.Core.ScreenSearch;
using ZXing;

namespace Dynotch.App.Platform.ScreenSearch;

/// <summary>QR detection with ZXing.Net (local, pure managed code).</summary>
internal sealed class ZxingQrDecoder : IQrDecoder
{
    public IReadOnlyList<string> Decode(ScreenImage image)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, TryInverted = true },
        };
        var source = new RGBLuminanceSource(image.Bgra, image.Width, image.Height, RGBLuminanceSource.BitmapFormat.BGRA32);
        var results = reader.DecodeMultiple(source);
        return results?.Select(r => r.Text).Where(t => !string.IsNullOrEmpty(t)).ToArray() ?? [];
    }
}
