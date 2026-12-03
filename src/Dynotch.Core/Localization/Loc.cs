using System.Globalization;
using System.Resources;

namespace Dynotch.Core.Localization;

/// <summary>
/// Access to localized UI strings (<c>Localization/Strings*.resx</c>). Missing translations fall back to English;
/// missing keys return <c>[key]</c> so they are visible during development instead of crashing.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources =
        new("Dynotch.Core.Localization.Strings", typeof(Loc).Assembly);

    /// <summary>Languages offered in Settings (BCP-47). Others fall back to English until translated.</summary>
    public static IReadOnlyList<string> SupportedLanguages { get; } =
        ["en", "es", "pt", "fr", "de", "ja", "zh-Hans", "it", "ru", "ar", "hi", "tr"];

    public static string Get(string key, CultureInfo? culture = null)
    {
        try
        {
            return Resources.GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? $"[{key}]";
        }
        catch (MissingManifestResourceException)
        {
            return $"[{key}]";
        }
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>Applies a user-selected language ("" = Windows default) to the process.</summary>
    public static void ApplyLanguage(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return;
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(tag);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
            // Keep the OS language.
        }
    }
}
