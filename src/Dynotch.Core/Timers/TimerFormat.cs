using System.Globalization;

namespace Dynotch.Core.Timers;

/// <summary>Clock-face text for timers: "25:34", "1:02:03".</summary>
public static class TimerFormat
{
    /// <summary>Minutes:seconds, with hours only when needed. Countdowns round up so "0:00" is shown only at the end.</summary>
    public static string Clock(TimeSpan value, bool roundUp = false)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        var seconds = roundUp ? (long)Math.Ceiling(value.TotalSeconds - 0.0005) : (long)Math.Floor(value.TotalSeconds);
        var h = seconds / 3600;
        var m = seconds / 60 % 60;
        var s = seconds % 60;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m:00}:{s:00}");
    }

    /// <summary>What a timer shows right now.</summary>
    public static string Clock(TimerItem timer, DateTimeOffset now) => Clock(timer.Display(now), roundUp: timer.CountsDown);

    /// <summary>A length in words-free form: "5 min", "1 h 30 min", "45 s".</summary>
    public static string Duration(TimeSpan value)
    {
        if (value.TotalMinutes < 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)value.TotalSeconds} s");
        }

        var h = (int)value.TotalHours;
        var m = value.Minutes;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }
}
