using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dynotch.Core.Updates;

/// <summary>A published Dynotch release, as read from GitHub.</summary>
/// <param name="Version">Version from the tag (v0.23.1 → 0.23.1).</param>
/// <param name="PageUrl">Release page (notes), opened in the browser.</param>
/// <param name="InstallerUrl">Download of the x64 installer, when the release has one.</param>
/// <param name="Sha256">Expected SHA-256 of the installer (hex). Without it the installer is never downloaded.</param>
public sealed record UpdateRelease(
    Version Version,
    string Tag,
    string PageUrl,
    string? InstallerName,
    string? InstallerUrl,
    long InstallerSize,
    string? Sha256)
{
    /// <summary>Whether this release can be downloaded and verified by the app (otherwise only its page is offered).</summary>
    public bool CanInstall => InstallerUrl is not null && Sha256 is not null && InstallerSize > 0;
}

/// <summary>Reads GitHub's "latest release" answer. Pure and tested; anything unexpected gives null.</summary>
public static partial class ReleaseParser
{
    /// <summary>Installer names produced by tools/build-installer: Dynotch-Setup-0.23.1-x64.exe.</summary>
    [GeneratedRegex(@"^Dynotch-Setup-[0-9][0-9A-Za-z.\-]*-x64\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex InstallerName();

    /// <summary>The release notes carry "SHA-256: `…`" (older releases, before GitHub listed asset digests).</summary>
    [GeneratedRegex(@"SHA-?256:?\s*`?([0-9A-Fa-f]{64})`?", RegexOptions.IgnoreCase)]
    private static partial Regex BodyHash();

    public static UpdateRelease? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || Bool(root, "draft") || Bool(root, "prerelease")
                || Text(root, "tag_name") is not { } tag || ParseVersion(tag) is not { } version
                || Text(root, "html_url") is not { } page || !IsGitHub(page))
            {
                return null;
            }

            string? name = null, url = null, hash = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (Text(asset, "name") is not { } assetName || !InstallerName().IsMatch(assetName)
                        || Text(asset, "browser_download_url") is not { } download || !IsGitHub(download))
                    {
                        continue;
                    }

                    name = assetName;
                    url = download;
                    size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
                    hash = Text(asset, "digest") is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                        ? Hex(digest["sha256:".Length..])
                        : null;
                    break;
                }
            }

            if (url is not null && hash is null && Text(root, "body") is { } body && BodyHash().Match(body) is { Success: true } m)
            {
                hash = Hex(m.Groups[1].Value);
            }

            return new UpdateRelease(version, tag, page, name, url, size, hash);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v0.23.1", "0.23.1", "v1.2" → version; suffixes (-beta, +build) are ignored. Null if not a version.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim().TrimStart('v', 'V');
        var cut = t.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0)
        {
            t = t[..cut];
        }

        if (!Version.TryParse(t, out var v) || t.Count(c => c == '.') is < 1 or > 2)
        {
            return null;
        }

        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Downloads only come from GitHub (the release page, its assets and their redirect are all https).</summary>
    private static bool IsGitHub(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);

    private static string? Hex(string value) =>
        value.Length == 64 && value.All(char.IsAsciiHexDigit) ? value.ToUpper(CultureInfo.InvariantCulture) : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString()) ? p.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
