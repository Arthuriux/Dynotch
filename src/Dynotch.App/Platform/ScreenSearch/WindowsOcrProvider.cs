using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.Core.Layout;
using Dynotch.Core.ScreenSearch;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Dynotch.App.Platform.ScreenSearch;

/// <summary>Windows.Media.Ocr: on-device text recognition with the language packs installed in Windows.</summary>
internal sealed class WindowsOcrProvider : IOcrProvider
{
    public IReadOnlyList<(string Tag, string Name)> AvailableLanguages
    {
        get
        {
            try
            {
                return OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.NativeName)).ToArray();
            }
            catch (Exception)
            {
                return [];
            }
        }
    }

    public async Task<Dynotch.Core.ScreenSearch.OcrResult> RecognizeAsync(ScreenImage image, string? language, CancellationToken cancellationToken = default)
    {
        OcrEngine? engine = null;
        if (!string.IsNullOrEmpty(language))
        {
            try
            {
                engine = OcrEngine.TryCreateFromLanguage(new Language(language));
            }
            catch (ArgumentException)
            {
                engine = null; // unknown tag: fall back to the profile languages
            }
        }

        engine ??= OcrEngine.TryCreateFromUserProfileLanguages()
                   ?? throw new InvalidOperationException("No OCR language is installed in Windows.");

        // Small UI text is recognized much better at 2×; very large selections are reduced to the engine limit.
        var max = (int)OcrEngine.MaxImageDimension;
        double scale = 1;
        if (image.Width * 2 <= max && image.Height * 2 <= max && (long)image.Width * image.Height <= 2_500_000)
        {
            scale = 2;
        }
        else if (image.Width > max || image.Height > max)
        {
            scale = Math.Min((double)max / image.Width, (double)max / image.Height);
        }

        var input = scale == 1 ? image : ImageScaler.Resize(image, scale);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(input.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, input.Width, input.Height,
            BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);

        var lines = result.Lines.Select(line => new Dynotch.Core.ScreenSearch.OcrLine(
            line.Text,
            line.Words.Select(w => new Dynotch.Core.ScreenSearch.OcrWord(w.Text, new PixelRect(
                (int)Math.Floor(w.BoundingRect.X / scale),
                (int)Math.Floor(w.BoundingRect.Y / scale),
                (int)Math.Ceiling(w.BoundingRect.Width / scale),
                (int)Math.Ceiling(w.BoundingRect.Height / scale)))).ToArray())).ToArray();
        return new Dynotch.Core.ScreenSearch.OcrResult(lines, engine.RecognizerLanguage?.LanguageTag);
    }
}

/// <summary>Bilinear resize of BGRA images (CPU; selections are small).</summary>
internal static class ImageScaler
{
    public static ScreenImage Resize(ScreenImage source, double scale)
    {
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var dst = new byte[w * h * 4];
        var src = source.Bgra;
        var sw = source.Width;
        var sh = source.Height;
        for (var y = 0; y < h; y++)
        {
            var fy = Math.Clamp(((y + 0.5) / scale) - 0.5, 0, sh - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, sh - 1);
            var ty = fy - y0;
            for (var x = 0; x < w; x++)
            {
                var fx = Math.Clamp(((x + 0.5) / scale) - 0.5, 0, sw - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, sw - 1);
                var tx = fx - x0;
                var o = ((y * w) + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    var a = src[(((y0 * sw) + x0) * 4) + c];
                    var b = src[(((y0 * sw) + x1) * 4) + c];
                    var cc = src[(((y1 * sw) + x0) * 4) + c];
                    var d = src[(((y1 * sw) + x1) * 4) + c];
                    var top = a + ((b - a) * tx);
                    var bottom = cc + ((d - cc) * tx);
                    dst[o + c] = (byte)Math.Clamp(Math.Round(top + ((bottom - top) * ty)), 0, 255);
                }
            }
        }

        return new ScreenImage(dst, w, h);
    }
}
