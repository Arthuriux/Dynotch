namespace Dynotch.Core.Timers;

public enum TimerKind
{
    Countdown,
    Stopwatch,
    Alarm,
    Pomodoro,
}

public enum TimerState
{
    Running,
    Paused,
    Finished,
}

public enum PomodoroPhase
{
    Focus,
    ShortBreak,
    LongBreak,
}

/// <summary>
/// One timer (spec §27). Immutable and time-free: every value that changes with time is computed from "now", so it
/// can be stored, shown and tested without a ticking clock.
/// </summary>
public sealed record TimerItem
{
    public required string Id { get; init; }

    public required TimerKind Kind { get; init; }

    public TimerState State { get; init; } = TimerState.Running;

    /// <summary>User label (optional).</summary>
    public string? Label { get; init; }

    /// <summary>Total length: countdowns and Pomodoro phases. Zero for stopwatches and alarms.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Time counted in earlier running stretches (before the last pause).</summary>
    public TimeSpan Accumulated { get; init; }

    /// <summary>Start of the current running stretch; null while paused or finished.</summary>
    public DateTimeOffset? RunningSince { get; init; }

    /// <summary>Alarms: the moment they ring.</summary>
    public DateTimeOffset? AlarmAt { get; init; }

    public PomodoroPhase Phase { get; init; } = PomodoroPhase.Focus;

    /// <summary>Pomodoro: focus periods completed in this session.</summary>
    public int CompletedFocus { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it finished (finished timers are shown until dismissed).</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CountsDown => Kind != TimerKind.Stopwatch;

    public TimeSpan Elapsed(DateTimeOffset now) =>
        Accumulated + (RunningSince is { } since && now > since ? now - since : TimeSpan.Zero);

    public TimeSpan Remaining(DateTimeOffset now)
    {
        if (State == TimerState.Finished)
        {
            return TimeSpan.Zero;
        }

        var left = Kind == TimerKind.Alarm
            ? (AlarmAt ?? now) - now
            : Duration - Elapsed(now);
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>What the clock face shows: time left, or time elapsed for a stopwatch.</summary>
    public TimeSpan Display(DateTimeOffset now) => CountsDown ? Remaining(now) : Elapsed(now);

    public bool IsDue(DateTimeOffset now) => State == TimerState.Running && CountsDown && Remaining(now) <= TimeSpan.Zero;

    /// <summary>0..1 progress of a countdown or Pomodoro phase (null when it has no fixed length).</summary>
    public double? Progress(DateTimeOffset now) =>
        Duration > TimeSpan.Zero && Kind is TimerKind.Countdown or TimerKind.Pomodoro
            ? Math.Clamp(Elapsed(now) / Duration, 0, 1)
            : null;
}

/// <summary>Island payload of a timer activity: the compact capsule shows <see cref="TimerItem.Display"/>.</summary>
public sealed record TimerPayload(TimerItem Timer);

/// <summary>Persistence of the timers, so alarms and running timers survive a restart.</summary>
public interface ITimerStore
{
    Task<IReadOnlyList<TimerItem>> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(IReadOnlyList<TimerItem> timers, CancellationToken cancellationToken = default);
}
