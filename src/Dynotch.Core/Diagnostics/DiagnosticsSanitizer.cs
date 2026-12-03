using System.Text.RegularExpressions;

namespace Dynotch.Core.Diagnostics;

/// <summary>
/// Removes personal data from diagnostic text before it is exported (spec §49): the user's profile path and name,
/// e-mail addresses, Windows SIDs, IPv4 addresses and long token-like strings.
/// </summary>
public sealed partial class DiagnosticsSanitizer
{
    private readonly string? _profile;
    private readonly string? _userName;

    public DiagnosticsSanitizer(string? userProfilePath, string? userName)
    {
        _profile = string.IsNullOrWhiteSpace(userProfilePath) ? null : userProfilePath.TrimEnd('\\', '/');
        _userName = string.IsNullOrWhiteSpace(userName) || userName.Length < 3 ? null : userName;
    }

    public string Sanitize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (_profile is not null)
        {
            text = text.Replace(_profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        text = Email().Replace(text, "[email]");
        text = Sid().Replace(text, "[sid]");
        text = IPv4().Replace(text, "[ip]");
        text = Token().Replace(text, "[token]");

        if (_userName is not null)
        {
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(_userName)}(?![\p{{L}}\p{{N}}])", "[user]",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }

        return text;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Email();

    [GeneratedRegex(@"\bS-1-\d+(-\d+){1,14}\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Sid();

    /// <summary>IPv4 addresses. The first octet cannot be 0, so version numbers like "0.6.0.0" are kept.</summary>
    [GeneratedRegex(@"(?<![\d.])(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]\d?)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}(?![\d.])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IPv4();

    /// <summary>32+ chars of hex/base64-ish without spaces (keys, tokens, hashes).</summary>
    [GeneratedRegex(@"\b[A-Za-z0-9+/_\-]{32,}={0,2}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Token();
}
