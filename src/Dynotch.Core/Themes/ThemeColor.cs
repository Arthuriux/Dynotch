using System.Globalization;

namespace Dynotch.Core.Themes;

/// <summary>ARGB color stored as "#AARRGGBB" (or "#RRGGBB").</summary>
public readonly record struct ThemeColor(byte A, byte R, byte G, byte B)
{
    public static bool TryParse(string? text, out ThemeColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var hex = text.Trim().TrimStart('#');
        if (hex.Length == 6)
        {
            hex = "FF" + hex;
        }

        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
        {
            return false;
        }

        color = new ThemeColor((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static ThemeColor Parse(string? text, ThemeColor fallback) => TryParse(text, out var c) ? c : fallback;

    public ThemeColor WithAlpha(byte alpha) => this with { A = alpha };

    public ThemeColor WithOpacity(double opacity) => this with { A = (byte)Math.Clamp(Math.Round(A * opacity), 0, 255) };

    /// <summary>Relative luminance (0 dark … 1 light), ignoring alpha.</summary>
    public double Luminance => ((0.2126 * R) + (0.7152 * G) + (0.0722 * B)) / 255.0;

    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}
