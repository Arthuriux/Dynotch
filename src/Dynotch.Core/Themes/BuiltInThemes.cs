namespace Dynotch.Core.Themes;

/// <summary>The 14 presets of spec §34 (original palettes).</summary>
public static class BuiltInThemes
{
    public const string DefaultId = "midnight";

    public static IReadOnlyList<IslandTheme> All { get; } =
    [
        Make("midnight", "Midnight"),
        Make("carbon", "Carbon", bg: "#FF1C1C1E", border: "#26FFFFFF", accent: "#FFB0B0B8", shadow: 0.3),
        Make("glass", "Glass", bg: "#FF20232B", opacity: 0.72, border: "#59FFFFFF", accent: "#FFA6D8FF", shadow: 0.25),
        Make("frost", "Frost", bg: "#FF2B3542", opacity: 0.85, border: "#66CFE8FF", accent: "#FFBDE6FF", text: "#FFF4FAFF", shadow: 0.25),
        Make("emerald", "Emerald", bg: "#FF0C1F17", border: "#3334D399", accent: "#FF34D399", shadowColor: "#FF0B3D2A", shadow: 0.5),
        Make("crimson", "Crimson", bg: "#FF220C10", border: "#33FB7185", accent: "#FFFB7185", shadowColor: "#FF4C0519", shadow: 0.5),
        Make("ocean", "Ocean", bg: "#FF0A1A2F", border: "#3338BDF8", accent: "#FF38BDF8", shadowColor: "#FF082F49", shadow: 0.5),
        Make("violet", "Violet", bg: "#FF1A1030", border: "#33A78BFA", accent: "#FFA78BFA", shadowColor: "#FF2E1065", shadow: 0.5),
        Make("mono", "Mono", bg: "#FF000000", border: "#00000000", borderThickness: 0, accent: "#FFFFFFFF", shadow: 0.2),
        Make("light", "Light", bg: "#FFF7F7F9", border: "#1F000000", accent: "#FF2563EB", text: "#E6111114", shadow: 0.25, shadowSize: 8),
        Make("aurora", "Aurora", bg: "#FF0B1020", border: "#4D5EEAD4", accent: "#FF5EEAD4", shadowColor: "#FF8B5CF6", shadow: 0.7, shadowSize: 9),
        Make("minimal", "Minimal", bg: "#FF111111", border: "#00000000", borderThickness: 0, accent: "#FFDDDDDD", shadow: 0, bounce: 1.0),
        Make("cyber", "Cyber", bg: "#FF05060A", border: "#FF00F0FF", borderThickness: 1.5, accent: "#FF00F0FF", text: "#FFE6FEFF",
            shadowColor: "#FF00F0FF", shadow: 0.8, shadowSize: 8, font: "Cascadia Code", bounce: 0.6),
        Make("custom", "Custom", accent: "#FFF59E0B"),
    ];

    public static IslandTheme Default => All[0];

    public static IslandTheme? Find(string? id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    private static IslandTheme Make(string id, string name, string bg = "#FF0E0E12", double opacity = 1.0, string border = "#22FFFFFF",
        double borderThickness = 1.0, string accent = "#FF64B5F6", string text = "#F2FFFFFF", string shadowColor = "#FF000000",
        double shadow = 0.35, double shadowSize = 6, string font = "Segoe UI Variable", double bounce = 0.74) => new()
    {
        Id = id,
        Name = name,
        BuiltIn = true,
        Background = bg,
        BackgroundOpacity = opacity,
        Border = border,
        BorderThickness = borderThickness,
        Accent = accent,
        Text = text,
        ShadowColor = shadowColor,
        ShadowIntensity = shadow,
        ShadowSize = shadowSize,
        FontFamily = font,
        Bounce = bounce,
    };
}
