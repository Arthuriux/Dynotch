using System.Globalization;

namespace Dynotch.Core.Widgets;

/// <summary>One row of the world clock.</summary>
/// <param name="DayOffset">-1 yesterday, 0 today, +1 tomorrow relative to the local date.</param>
/// <param name="HoursFromLocal">Difference with the local time zone (e.g. +1, -6, 5.5).</param>
public sealed record WorldClockRow(string TimeZoneId, string City, DateTime LocalTime, int DayOffset, double HoursFromLocal);

/// <summary>World clock math (time zones by IANA id, e.g. "America/New_York"; Windows ids are accepted too).</summary>
public static class WorldClock
{
    public const string ZonesSettingKey = "zones";
    public const int MaxZones = 6;

    /// <summary>Spec §28 example: New York, London, Tokyo (plus the local zone shown first by the widget).</summary>
    public static IReadOnlyList<string> DefaultZones { get; } = ["America/New_York", "Europe/London", "Asia/Tokyo"];

    public static IReadOnlyList<string> ParseZones(string? setting) =>
        string.IsNullOrWhiteSpace(setting)
            ? DefaultZones
            : setting.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxZones)
                .ToArray();

    public static string FormatZones(IEnumerable<string> zones) => string.Join(';', zones.Take(MaxZones));

    public static TimeZoneInfo? Find(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Computes the rows; unknown zones are skipped.</summary>
    public static IReadOnlyList<WorldClockRow> Compute(DateTimeOffset utcNow, IEnumerable<string> zoneIds, TimeZoneInfo local)
    {
        ArgumentNullException.ThrowIfNull(local);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, local);
        var rows = new List<WorldClockRow>();
        foreach (var id in zoneIds)
        {
            if (Find(id) is not { } zone)
            {
                continue;
            }

            var there = TimeZoneInfo.ConvertTime(utcNow, zone);
            rows.Add(new WorldClockRow(
                id,
                CityName(id),
                there.DateTime,
                Math.Sign((there.Date - localNow.Date).Days),
                (there.Offset - localNow.Offset).TotalHours));
        }

        return rows;
    }

    /// <summary>"America/New_York" → "New York"; "America/Argentina/Buenos_Aires" → "Buenos Aires".</summary>
    public static string CityName(string zoneId)
    {
        var last = zoneId.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? zoneId;
        return last.Replace('_', ' ');
    }

    /// <summary>"+1 h", "-6 h", "+5:30 h", "" for zero.</summary>
    public static string FormatOffset(double hours)
    {
        if (Math.Abs(hours) < 0.01)
        {
            return string.Empty;
        }

        var sign = hours > 0 ? "+" : "-";
        var abs = Math.Abs(hours);
        var whole = (int)abs;
        var minutes = (int)Math.Round((abs - whole) * 60);
        return minutes == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}{whole} h")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}{whole}:{minutes:00} h");
    }

    /// <summary>IANA ids of the system's time zones (for the picker), with their display names.</summary>
    public static IReadOnlyList<(string Id, string DisplayName)> AvailableZones()
    {
        var list = new List<(string, string)>();
        foreach (var tz in TimeZoneInfo.GetSystemTimeZones())
        {
            var id = TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, out var iana) ? iana : tz.Id;
            list.Add((id, tz.DisplayName));
        }

        return list.DistinctBy(z => z.Item1, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
