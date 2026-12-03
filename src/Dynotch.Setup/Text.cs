using System.Globalization;

namespace Dynotch.Setup;

/// <summary>Installer strings (generated from tools/strings.py into Text.g.cs): Spanish or English per the UI language.</summary>
internal static partial class Text
{
    private static bool Spanish => UiLanguageIsSpanish();

    public static string Get(string key) =>
        Table.TryGetValue(key, out var t) ? (Spanish ? t.Es : t.En) : key;

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);

    // InvariantGlobalization keeps the exe small, so the UI language comes from Windows directly.
    private static bool UiLanguageIsSpanish()
    {
        var id = Native.GetUserDefaultUILanguage();
        return (id & 0x3FF) == 0x0A; // LANG_SPANISH, any region
    }
}
