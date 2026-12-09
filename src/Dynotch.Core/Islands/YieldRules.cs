namespace Dynotch.Core.Islands;

/// <summary>Over which apps the island steps aside (becomes a thin line) when their window is maximized or full screen.</summary>
public enum YieldApps
{
    /// <summary>Only the apps in the list (browsers by default).</summary>
    Listed,

    /// <summary>Any maximized or full-screen app.</summary>
    All,

    /// <summary>Any app except those in the list.</summary>
    AllExceptListed,
}

/// <summary>The app list (process names, "chrome;msedge"), kept as one string so settings compare by value.</summary>
public static class YieldRules
{
    public const string DefaultList = "brave;chrome;msedge;firefox;opera;vivaldi";

    public static IReadOnlyList<string> Parse(string? list) =>
        (list ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Normalize)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static string Format(IEnumerable<string> apps) => string.Join(';', Parse(string.Join(';', apps)));

    /// <summary>"Chrome.exe" → "chrome".</summary>
    public static string Normalize(string name)
    {
        var n = name.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            n = n[..^4];
        }

        return n.Replace(";", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
    }

    /// <summary>Whether the island steps aside over <paramref name="processName"/>.</summary>
    public static bool Applies(YieldApps mode, string? list, string? processName)
    {
        if (mode == YieldApps.All)
        {
            return true;
        }

        var listed = processName is { Length: > 0 } && Parse(list).Contains(Normalize(processName), StringComparer.OrdinalIgnoreCase);
        return mode == YieldApps.Listed ? listed : !listed;
    }
}
