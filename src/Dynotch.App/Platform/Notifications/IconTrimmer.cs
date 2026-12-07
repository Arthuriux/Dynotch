using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Dynotch.App.Platform.Notifications;

/// <summary>
/// Windows app logos are drawn small in the middle of a large transparent square (Start menu tiles add their own
/// padding). For the island the transparent margin is cropped, so the drawing fills the space it is given.
/// </summary>
internal static class IconTrimmer
{
    private const byte VisibleAlpha = 24;

    /// <summary>The image cropped to its visible pixels (as PNG), or the original bytes when there is nothing to crop.</summary>
    public static async Task<byte[]> TrimAsync(byte[] image)
    {
        try
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(image.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            var data = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            int width = (int)decoder.PixelWidth, height = (int)decoder.PixelHeight;
            if (Bounds(pixels, width, height) is not { } box || (box.Width >= width - 2 && box.Height >= height - 2))
            {
                return image; // fully transparent, or already tight
            }

            // Keep it square (icons are drawn on a square) and leave a hair of margin.
            var side = Math.Min(Math.Max(box.Width, box.Height) + 2, Math.Min(width, height));
            var x = Math.Clamp(box.X + (box.Width / 2) - (side / 2), 0, width - side);
            var y = Math.Clamp(box.Y + (box.Height / 2) - (side / 2), 0, height - side);

            var cropped = new byte[side * side * 4];
            for (var row = 0; row < side; row++)
            {
                Array.Copy(pixels, (((y + row) * width) + x) * 4, cropped, row * side * 4, side * 4);
            }

            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)side, (uint)side, 96, 96, cropped);
            await encoder.FlushAsync();
            var bytes = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(bytes.AsBuffer(), (uint)output.Size, InputStreamOptions.None);
            return bytes;
        }
        catch (Exception)
        {
            return image; // not a format we can read: show it as it is
        }
    }

    /// <summary>Smallest rectangle holding every pixel that is not (almost) transparent; null if none.</summary>
    internal static (int X, int Y, int Width, int Height)? Bounds(byte[] bgra, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (bgra[(((y * width) + x) * 4) + 3] < VisibleAlpha)
                {
                    continue;
                }

                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }

        return right < 0 ? null : (left, top, right - left + 1, bottom - top + 1);
    }
}
