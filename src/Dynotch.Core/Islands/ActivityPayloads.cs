namespace Dynotch.Core.Islands;

/// <summary>Payload for activities that count down to a moment (timers, Pomodoro).</summary>
public sealed record CountdownPayload(DateTimeOffset EndsAt)
{
    public TimeSpan Remaining(DateTimeOffset now) => EndsAt > now ? EndsAt - now : TimeSpan.Zero;
}

/// <summary>Payload for activities that count up from a moment (recording, stopwatch).</summary>
public sealed record StopwatchPayload(DateTimeOffset StartedAt)
{
    public TimeSpan Elapsed(DateTimeOffset now) => now > StartedAt ? now - StartedAt : TimeSpan.Zero;
}

public static class DurationFormatter
{
    /// <summary>Formats as m:ss or h:mm:ss (culture-neutral digits, as on a stopwatch).</summary>
    public static string Format(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes}:{value.Seconds:00}";
    }
}
