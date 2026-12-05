using System.Text.RegularExpressions;

namespace Dynotch.Core.Transfer;

/// <summary>The phone connected to a transfer session: a readable name from its browser, its LAN address and times.</summary>
public sealed partial record PhoneDevice(string Name, string Address, DateTimeOffset FirstSeen, DateTimeOffset LastSeen)
{
    /// <summary>The session page polls every 4 s; three missed polls mean the phone left.</summary>
    public static readonly TimeSpan ConnectedWindow = TimeSpan.FromSeconds(12);

    // Android: "...; Android 14; Pixel 7 Build/..." or "...; Android 13; SM-S918B) ..." (Chrome reduces it to "K").
    [GeneratedRegex(@"Android[^;)]*;\s*([^;)]+?)(?:\s+Build/[^;)]*)?\)", RegexOptions.IgnoreCase)]
    private static partial Regex AndroidModel();

    public static string NameFrom(string? userAgent)
    {
        var ua = userAgent ?? string.Empty;
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase))
        {
            return "iPhone";
        }

        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase))
        {
            return "iPad";
        }

        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase))
        {
            var model = AndroidModel().Match(ua) is { Success: true } m ? m.Groups[1].Value.Trim() : string.Empty;
            // Reduced user agents report "K" instead of the model.
            return model.Length > 1 && !model.Equals("wv", StringComparison.OrdinalIgnoreCase) && model.Length <= 40 ? $"Android · {model}" : "Android";
        }

        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows";
        }

        if (ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase))
        {
            return "Mac";
        }

        return ua.Contains("Linux", StringComparison.OrdinalIgnoreCase) ? "Linux" : "?";
    }
}
