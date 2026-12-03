using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dynotch.Core.Settings;

/// <summary>JSON (de)serialization of <see cref="AppSettings"/>. Never throws on bad input: falls back to defaults.</summary>
public static class SettingsSerializer
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, Options);

    /// <summary>Parses settings; returns normalized defaults when <paramref name="json"/> is empty or invalid.</summary>
    public static AppSettings Deserialize(string? json, out bool wasValid)
    {
        wasValid = false;
        if (string.IsNullOrWhiteSpace(json))
        {
            return SettingsNormalizer.Normalize(null);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<AppSettings>(json, Options);
            wasValid = parsed is not null;
            return SettingsNormalizer.Normalize(parsed);
        }
        catch (JsonException)
        {
            return SettingsNormalizer.Normalize(null);
        }
    }
}
