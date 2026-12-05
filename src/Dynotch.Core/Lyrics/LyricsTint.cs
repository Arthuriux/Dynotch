using Dynotch.Core.Themes;

namespace Dynotch.Core.Lyrics;

/// <summary>
/// The lyrics background color from the album art's dominant color (spec §9). Only the hue is kept: saturation and
/// lightness are fixed, so every song gets a background of the same strength and the text stays readable. Covers
/// without a clear color (black, gray, white video thumbnails) give no tint: the island theme shows instead.
/// </summary>
public static class LyricsTint
{
    /// <summary>Below this saturation (or near black/white) a cover has no usable hue.</summary>
    public const double MinSaturation = 0.18;

    private const double Saturation = 0.55;
    private const double Lightness = 0.32;

    public static ThemeColor? From(ThemeColor dominant)
    {
        double r = dominant.R / 255.0, g = dominant.G / 255.0, b = dominant.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var delta = max - min;
        if (delta < 1e-6 || lightness < 0.08 || lightness > 0.94)
        {
            return null;
        }

        var saturation = delta / (1 - Math.Abs((2 * lightness) - 1));
        if (saturation < MinSaturation)
        {
            return null;
        }

        double hue;
        if (max == r)
        {
            hue = ((g - b) / delta) % 6;
        }
        else if (max == g)
        {
            hue = ((b - r) / delta) + 2;
        }
        else
        {
            hue = ((r - g) / delta) + 4;
        }

        hue = (hue * 60 + 360) % 360;
        return FromHsl(hue, Saturation, Lightness);
    }

    private static ThemeColor FromHsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs((2 * l) - 1)) * s;
        var x = c * (1 - Math.Abs((h / 60 % 2) - 1));
        var m = l - (c / 2);
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return new ThemeColor(255, B(r + m), B(g + m), B(b + m));
    }
}
