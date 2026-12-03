namespace Dynotch.Core.Themes;

/// <summary>
/// Visual theme of the island (spec §34). Colors are "#AARRGGBB". Derived colors (secondary text, card and button
/// surfaces, hover) are computed from <see cref="Text"/> so every theme stays readable, including light ones.
/// </summary>
public sealed record IslandTheme
{
    public const int MaxNameLength = 40;

    public required string Id { get; init; }

    /// <summary>Display name (for built-in themes the localized name is used).</summary>
    public required string Name { get; init; }

    public bool BuiltIn { get; init; }

    public string Background { get; init; } = "#FF0E0E12";

    /// <summary>Opacity of the background (0.4–1): "transparencia".</summary>
    public double BackgroundOpacity { get; init; } = 1.0;

    public string Border { get; init; } = "#22FFFFFF";

    public double BorderThickness { get; init; } = 1.0;

    public string Accent { get; init; } = "#FF64B5F6";

    /// <summary>Text and icons.</summary>
    public string Text { get; init; } = "#F2FFFFFF";

    public string ShadowColor { get; init; } = "#FF000000";

    /// <summary>0 = none … 1 = strong.</summary>
    public double ShadowIntensity { get; init; } = 0.35;

    /// <summary>Extent in DIP (0–12).</summary>
    public double ShadowSize { get; init; } = 6;

    /// <summary>Spring damping: 0.5 bouncy … 1 no bounce ("animación").</summary>
    public double Bounce { get; init; } = 0.74;

    /// <summary>Typography of the island.</summary>
    public string FontFamily { get; init; } = "Segoe UI Variable";

    public ThemeColor BackgroundColor => ThemeColor.Parse(Background, new(255, 14, 14, 18));
    public ThemeColor BorderColor => ThemeColor.Parse(Border, new(0x22, 255, 255, 255));
    public ThemeColor AccentColor => ThemeColor.Parse(Accent, new(255, 100, 181, 246));
    public ThemeColor TextColor => ThemeColor.Parse(Text, new(0xF2, 255, 255, 255));
    public ThemeColor ShadowTint => ThemeColor.Parse(ShadowColor, new(255, 0, 0, 0));

    public ThemeColor SecondaryTextColor => TextColor.WithAlpha(0x99);
    public ThemeColor CardColor => TextColor.WithAlpha(0x14);
    public ThemeColor ButtonColor => TextColor.WithAlpha(0x1F);
    public ThemeColor HoverColor => TextColor.WithAlpha(0x29);

    /// <summary>True for light backgrounds (built-in controls then use their light variants).</summary>
    public bool IsLight => BackgroundColor.Luminance > 0.6;

    /// <summary>Fonts offered by the editor (all ship with Windows 10/11).</summary>
    public static IReadOnlyList<string> Fonts { get; } =
        ["Segoe UI Variable", "Segoe UI", "Bahnschrift", "Cascadia Code", "Consolas", "Arial", "Georgia"];

    /// <summary>Repairs invalid values (imported or hand-edited themes).</summary>
    public IslandTheme Normalize() => this with
    {
        Id = string.IsNullOrWhiteSpace(Id) ? NewId() : Id.Trim(),
        Name = string.IsNullOrWhiteSpace(Name) ? "Custom" : Name.Trim()[..Math.Min(Name.Trim().Length, MaxNameLength)],
        Background = BackgroundColor.ToString(),
        Border = BorderColor.ToString(),
        Accent = AccentColor.ToString(),
        Text = TextColor.ToString(),
        ShadowColor = ShadowTint.ToString(),
        BackgroundOpacity = Clamp(BackgroundOpacity, 0.4, 1, 1),
        BorderThickness = Clamp(BorderThickness, 0, 4, 1),
        ShadowIntensity = Clamp(ShadowIntensity, 0, 1, 0.35),
        ShadowSize = Clamp(ShadowSize, 0, 12, 6),
        Bounce = Clamp(Bounce, 0.5, 1, 0.74),
        FontFamily = Fonts.Contains(FontFamily) ? FontFamily : Fonts[0],
    };

    public static string NewId() => "custom-" + Guid.NewGuid().ToString("N")[..10];

    private static double Clamp(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}
