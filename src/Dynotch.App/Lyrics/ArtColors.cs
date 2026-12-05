using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace Dynotch.App.Lyrics;

/// <summary>Dominant color of album art (spec §9: dynamic background), computed on a 24×24 downscale.</summary>
internal static class ArtColors
{
    public static async Task<Color?> DominantAsync(byte[]? image)
    {
        if (image is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(image.AsBuffer());
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform { ScaledWidth = 24, ScaledHeight = 24, InterpolationMode = BitmapInterpolationMode.Linear };
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            return Dominant(data.DetachPixelData());
        }
        catch (Exception ex)
        {
            App.LogTrace($"Album art color unavailable: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// Buckets pixels by coarse color (4 bits per channel) weighting saturated ones higher, so a colorful cover
    /// gives its main hue rather than a muddy average. Returns the bucket's mean color.
    /// </summary>
    internal static Color? Dominant(byte[] bgra)
    {
        var weight = new Dictionary<int, (double W, double R, double G, double B)>();
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = bgra[i + 3];
            if (a < 128)
            {
                continue;
            }

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var saturation = max == 0 ? 0 : (max - min) / (double)max;
            var w = 0.25 + saturation + (max > 40 && max < 235 ? 0.25 : 0);
            var key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
            var e = weight.GetValueOrDefault(key);
            weight[key] = (e.W + w, e.R + (r * w), e.G + (g * w), e.B + (b * w));
        }

        if (weight.Count == 0)
        {
            return null;
        }

        var best = weight.Values.MaxBy(v => v.W);
        return Color.FromArgb(255, (byte)(best.R / best.W), (byte)(best.G / best.W), (byte)(best.B / best.W));
    }
}
