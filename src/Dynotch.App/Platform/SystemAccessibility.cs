using System.Runtime.InteropServices;
using Dynotch.Core.Themes;

namespace Dynotch.App.Platform;

/// <summary>
/// Windows accessibility preferences the island follows (spec §47): high-contrast themes and "Animation effects"
/// (Settings → Accessibility → Visual effects). Plain Win32 reads (the WinRT AccessibilitySettings events need a
/// CoreWindow, which a desktop app does not have); the island re-reads them on WM_SETTINGCHANGE.
/// </summary>
internal static partial class SystemAccessibility
{
    public const uint SPI_SETHIGHCONTRAST = 0x0043;
    private const uint SPI_GETHIGHCONTRAST = 0x0042;
    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    private const uint HCF_HIGHCONTRASTON = 0x1;
    private const int COLOR_WINDOW = 5;
    private const int COLOR_WINDOWTEXT = 8;
    private const int COLOR_HIGHLIGHT = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct HIGHCONTRAST
    {
        public uint cbSize;
        public uint dwFlags;
        public nint lpszDefaultScheme;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, ref HIGHCONTRAST value, uint winIni);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] ref bool value, uint winIni);

    [LibraryImport("user32.dll")]
    private static partial uint GetSysColor(int index);

    public static bool HighContrast
    {
        get
        {
            var hc = new HIGHCONTRAST { cbSize = (uint)Marshal.SizeOf<HIGHCONTRAST>() };
            return SystemParametersInfo(SPI_GETHIGHCONTRAST, hc.cbSize, ref hc, 0) && (hc.dwFlags & HCF_HIGHCONTRASTON) != 0;
        }
    }

    /// <summary>Windows "Animation effects" is off: the island behaves as with "Reduce motion".</summary>
    public static bool AnimationsOff
    {
        get
        {
            var enabled = true;
            return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0) && !enabled;
        }
    }

    /// <summary>
    /// The island theme in the system high-contrast colors: window background, window text, highlight as accent,
    /// a solid border and no shadow or translucency.
    /// </summary>
    public static IslandTheme ToHighContrast(IslandTheme theme)
    {
        static string Hex(int index)
        {
            var c = GetSysColor(index); // 0x00BBGGRR
            return new ThemeColor(255, (byte)c, (byte)(c >> 8), (byte)(c >> 16)).ToString();
        }

        var text = Hex(COLOR_WINDOWTEXT);
        return theme with
        {
            Background = Hex(COLOR_WINDOW),
            BackgroundOpacity = 1.0,
            Text = text,
            Border = text,
            BorderThickness = Math.Max(2, theme.BorderThickness),
            Accent = Hex(COLOR_HIGHLIGHT),
            ShadowIntensity = 0,
        };
    }
}
