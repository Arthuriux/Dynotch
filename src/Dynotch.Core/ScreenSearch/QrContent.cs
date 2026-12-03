using System.Text;

namespace Dynotch.Core.ScreenSearch;

public enum QrKind
{
    Text,
    Url,
    Wifi,
}

/// <summary>Meaning of a QR code: a link, a Wi-Fi network ("WIFI:T:WPA;S:name;P:pass;;") or plain text.</summary>
public sealed record QrContent(QrKind Kind, string Raw, string? Url = null, string? Ssid = null, string? Password = null, string? Security = null, bool Hidden = false)
{
    public static QrContent Parse(string raw)
    {
        raw ??= string.Empty;
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("WIFI:", StringComparison.OrdinalIgnoreCase))
        {
            return ParseWifi(trimmed) ?? new QrContent(QrKind.Text, raw);
        }

        if (TextFinder.TryNormalizeUrl(trimmed, out var url) && !trimmed.Contains(' ') && !trimmed.Contains('\n'))
        {
            return new QrContent(QrKind.Url, raw, Url: url);
        }

        return new QrContent(QrKind.Text, raw);
    }

    /// <summary>Fields are "K:value;" with \ escaping ; , : " and \ (the de-facto ZXing format).</summary>
    private static QrContent? ParseWifi(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = text[5..];
        var key = new StringBuilder();
        var value = new StringBuilder();
        var inValue = false;
        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (c == '\\' && i + 1 < body.Length)
            {
                (inValue ? value : key).Append(body[++i]);
                continue;
            }

            if (!inValue && c == ':')
            {
                inValue = true;
            }
            else if (c == ';')
            {
                if (key.Length > 0)
                {
                    fields[key.ToString().Trim()] = value.ToString();
                }

                key.Clear();
                value.Clear();
                inValue = false;
            }
            else
            {
                (inValue ? value : key).Append(c);
            }
        }

        if (key.Length > 0 && inValue)
        {
            fields[key.ToString().Trim()] = value.ToString();
        }

        if (!fields.TryGetValue("S", out var ssid) || ssid.Length == 0)
        {
            return null;
        }

        fields.TryGetValue("P", out var password);
        fields.TryGetValue("T", out var security);
        var hidden = fields.TryGetValue("H", out var h) && h.Equals("true", StringComparison.OrdinalIgnoreCase);
        return new QrContent(QrKind.Wifi, text, Ssid: ssid, Password: string.IsNullOrEmpty(password) ? null : password,
            Security: string.IsNullOrEmpty(security) ? null : security, Hidden: hidden);
    }
}
