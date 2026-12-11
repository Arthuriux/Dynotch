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

/// <summary>An app of the list: its process name and, when known, its exe (for the icon and the name shown).</summary>
public sealed record YieldApp(string Name, string? Path = null);

/// <summary>
/// The app list ("chrome|C:\…\chrome.exe;msedge"), kept as one string so settings compare by value. The process name
/// decides; the path only gives the icon and the display name.
/// </summary>
public static class YieldRules
{
    public const string DefaultList = "brave;chrome;msedge;firefox;opera;vivaldi";

    /// <summary>The apps, one per process name (the first path wins), sorted by name.</summary>
    public static IReadOnlyList<YieldApp> Entries(string? list) =>
        (list ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e =>
            {
                var bar = e.IndexOf('|');
                var name = Normalize(bar < 0 ? e : e[..bar]);
                var path = bar < 0 ? null : e[(bar + 1)..].Trim();
                return new YieldApp(name, string.IsNullOrEmpty(path) || !System.IO.Path.IsPathFullyQualified(path) ? null : path);
            })
            .Where(a => a.Name.Length > 0)
            .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(a => a.Path is not null) ?? g.First())
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Just the process names.</summary>
    public static IReadOnlyList<string> Parse(string? list) => Entries(list).Select(a => a.Name).ToArray();

    public static string Format(IEnumerable<YieldApp> apps) =>
        string.Join(';', Entries(string.Join(';', apps.Select(a => a.Path is null ? a.Name : $"{a.Name}|{a.Path}")))
            .Select(a => a.Path is null ? a.Name : $"{a.Name}|{a.Path}"));

    /// <summary>A name to show when the exe gives none: "chrome" → "Chrome".</summary>
    public static string DisplayName(string name) =>
        name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>"Chrome.exe" → "chrome".</summary>
    public static string Normalize(string name)
    {
        var n = name.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            n = n[..^4];
        }

        return n.Replace(";", string.Empty, StringComparison.Ordinal).Replace("|", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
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
