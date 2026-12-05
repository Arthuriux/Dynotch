using Dynotch.Core.Themes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Island;

/// <summary>
/// Applies an <see cref="IslandTheme"/> to the island's named brushes. Brushes are recolored in place (never replaced),
/// so everything that references them — XAML StaticResource, code and widgets — updates at once.
/// </summary>
internal static class IslandPalette
{
    public static void Apply(ResourceDictionary resources, IslandTheme theme, bool highContrast = false)
    {
        var text = theme.TextColor;
        Set(resources, "IslandPrimaryText", text);
        // High contrast: secondary text at full strength (faded text fails the contrast it asks for).
        Set(resources, "IslandSecondaryText", highContrast ? text : theme.SecondaryTextColor);
        Set(resources, "IslandCardBrush", theme.CardColor);
        Set(resources, "IslandButtonBrush", theme.ButtonColor);
        Set(resources, "IslandBadgeBrush", text.WithAlpha(0x26));
        Set(resources, "IslandHoverBrush", text.WithAlpha(0x1A));
        Set(resources, "IslandSurfaceBrush", theme.BackgroundColor.WithAlpha(0xFF));
        Set(resources, "IslandAccentBrush", theme.AccentColor);
        Set(resources, "IslandAccentSoftBrush", theme.AccentColor.WithAlpha(0x59));

        // Button states (hover/pressed/disabled) derive from the text color so light themes stay readable.
        Set(resources, "ButtonBackgroundPointerOver", theme.HoverColor);
        Set(resources, "ButtonBackgroundPressed", text.WithAlpha(0x1A));
        Set(resources, "ButtonForegroundPointerOver", text.WithAlpha(0xFF));
        Set(resources, "ButtonForegroundPressed", text.WithAlpha(0xCC));
        Set(resources, "ButtonForegroundDisabled", text.WithAlpha(0x4D));
    }

    public static Color ToColor(ThemeColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static void Set(ResourceDictionary resources, string key, ThemeColor color)
    {
        if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = ToColor(color);
        }
    }
}
