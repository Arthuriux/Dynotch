using Dynotch.Core.Islands;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Timers;

/// <summary>
/// Countdowns, stopwatches, alarms and Pomodoro (spec §27). Every running timer is an island activity whose payload
/// the compact capsule shows ("25:34"). A light check runs only while something counts down; a finished timer raises
/// <see cref="Finished"/> (sound and Windows notification live in the app) and stays visible until dismissed.
/// </summary>
public sealed class TimersModule : IIslandModule, IAsyncDisposable
{
    public const string ActivityPrefix = "timer.";

    /// <summary>A finished timer leaves the island by itself after this long.</summary>
    public static readonly TimeSpan FinishedVisibleFor = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly ITimerStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private List<TimerItem> _timers = [];
    private ITimer? _check;

    public TimersModule(IslandStateMachine states, SettingsService settings, ITimerStore store, TimeProvider? time = null, ILogger<TimersModule>? logger = null)
    {
        _states = states;
        _settings = settings;
        _store = store;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => "dynotch.timers";

    /// <summary>The list changed (added, paused, finished…). Raised on a background thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A timer reached zero (or an alarm rang). Raised on a background thread.</summary>
    public event EventHandler<TimerItem>? Finished;

    public IReadOnlyList<TimerItem> Timers
    {
        get
        {
            lock (_gate)
            {
                return _timers.ToArray();
            }
        }
    }

    public DateTimeOffset Now => _time.GetUtcNow();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<TimerItem> stored;
        try
        {
            stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Timers could not be loaded.");
            stored = [];
        }

        var now = Now;
        var kept = new List<TimerItem>();
        foreach (var t in stored)
        {
            // What ended while Dynotch was closed is not replayed (no sound hours later); stopwatches keep counting.
            if (t.State == TimerState.Finished || t.IsDue(now))
            {
                _logger.LogInformation("Timer {Kind} ended while Dynotch was closed.", t.Kind);
                continue;
            }

            kept.Add(t);
        }

        lock (_gate)
        {
            _timers = kept;
        }

        PublishAll();
        UpdateCheck();
        if (kept.Count != stored.Count)
        {
            await SaveAsync().ConfigureAwait(false);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _check?.Dispose();
        _check = null;
        return SaveAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _saveLock.Dispose();
    }

    // ------------------------------------------------------------ commands

    public TimerItem StartCountdown(TimeSpan duration, string? label = null)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        return Add(new TimerItem
        {
            Id = NewId(), Kind = TimerKind.Countdown, Label = Clean(label), Duration = duration, RunningSince = Now, CreatedAt = Now,
        });
    }

    public TimerItem StartStopwatch(string? label = null) =>
        Add(new TimerItem { Id = NewId(), Kind = TimerKind.Stopwatch, Label = Clean(label), RunningSince = Now, CreatedAt = Now });

    /// <summary>Rings at the next <paramref name="localTime"/> (today, or tomorrow if that time already passed).</summary>
    public TimerItem SetAlarm(TimeOnly localTime, string? label = null) =>
        Add(new TimerItem
        {
            Id = NewId(), Kind = TimerKind.Alarm, Label = Clean(label), AlarmAt = NextOccurrence(localTime), RunningSince = Now, CreatedAt = Now,
        });

    /// <summary>A Pomodoro session; only one at a time (starting again restarts it).</summary>
    public TimerItem StartPomodoro()
    {
        lock (_gate)
        {
            _timers.RemoveAll(t => t.Kind == TimerKind.Pomodoro);
        }

        _states.Dismiss(ActivityPrefix + "pomodoro");
        return Add(new TimerItem
        {
            Id = "pomodoro", Kind = TimerKind.Pomodoro, Phase = PomodoroPhase.Focus, Duration = PhaseLength(PomodoroPhase.Focus),
            RunningSince = Now, CreatedAt = Now,
        });
    }

    public void Pause(string id) => Change(id, t => t.State == TimerState.Running && t.Kind != TimerKind.Alarm
        ? t with { State = TimerState.Paused, Accumulated = t.Elapsed(Now), RunningSince = null }
        : t);

    public void Resume(string id) => Change(id, t => t.State == TimerState.Paused
        ? t with { State = TimerState.Running, RunningSince = Now }
        : t);

    public void TogglePause(string id)
    {
        if (Find(id) is { } t)
        {
            if (t.State == TimerState.Running)
            {
                Pause(id);
            }
            else
            {
                Resume(id);
            }
        }
    }

    /// <summary>Removes a timer (running, paused or finished).</summary>
    public void Cancel(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _timers.RemoveAll(t => t.Id == id) > 0;
        }

        _states.Dismiss(ActivityPrefix + id);
        if (removed)
        {
            Saved();
        }
    }

    /// <summary>Pomodoro: starts the next phase now (after a finished phase without auto-start, or to skip one).</summary>
    public void NextPomodoroPhase()
    {
        if (Find("pomodoro") is not { } p)
        {
            return;
        }

        Replace(Advance(p, completedCurrent: p.State == TimerState.Finished || p.Phase != PomodoroPhase.Focus));
    }

    /// <summary>Restarts a countdown with its original length.</summary>
    public void Restart(string id) => Change(id, t => t.Kind is TimerKind.Countdown or TimerKind.Stopwatch
        ? t with { State = TimerState.Running, Accumulated = TimeSpan.Zero, RunningSince = Now, FinishedAt = null }
        : t);

    // ------------------------------------------------------------ checking

    /// <summary>Finishes what is due. Public for tests; normally called by the internal check.</summary>
    public void CheckNow()
    {
        var now = Now;
        List<TimerItem> due;
        List<TimerItem> expired;
        lock (_gate)
        {
            due = _timers.Where(t => t.IsDue(now)).ToList();
            expired = _timers.Where(t => t.State == TimerState.Finished && t.FinishedAt is { } at && now - at >= FinishedVisibleFor).ToList();
        }

        foreach (var t in expired)
        {
            Cancel(t.Id);
        }

        foreach (var t in due)
        {
            Finish(t, now);
        }
    }

    private void Finish(TimerItem timer, DateTimeOffset now)
    {
        _logger.LogInformation("Timer {Kind} finished.", timer.Kind);
        var finished = timer with
        {
            State = TimerState.Finished,
            Accumulated = timer.Kind == TimerKind.Alarm ? TimeSpan.Zero : timer.Duration,
            RunningSince = null,
            FinishedAt = now,
        };

        if (timer.Kind == TimerKind.Pomodoro && _settings.Current.Timers.AutoStartNext)
        {
            Replace(Advance(timer, completedCurrent: true));
        }
        else
        {
            Replace(finished);
        }

        Finished?.Invoke(this, finished);
    }

    private TimerItem Advance(TimerItem p, bool completedCurrent)
    {
        var completed = p.CompletedFocus + (completedCurrent && p.Phase == PomodoroPhase.Focus ? 1 : 0);
        var next = p.Phase != PomodoroPhase.Focus
            ? PomodoroPhase.Focus
            : completed > 0 && completed % _settings.Current.Timers.LongBreakEvery == 0 ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak;
        return p with
        {
            Phase = next, CompletedFocus = completed, Duration = PhaseLength(next), State = TimerState.Running,
            Accumulated = TimeSpan.Zero, RunningSince = Now, FinishedAt = null,
        };
    }

    private TimeSpan PhaseLength(PomodoroPhase phase)
    {
        var s = _settings.Current.Timers;
        return TimeSpan.FromMinutes(phase switch
        {
            PomodoroPhase.ShortBreak => s.ShortBreakMinutes,
            PomodoroPhase.LongBreak => s.LongBreakMinutes,
            _ => s.FocusMinutes,
        });
    }

    private DateTimeOffset NextOccurrence(TimeOnly localTime)
    {
        var zone = _time.LocalTimeZone;
        var nowLocal = TimeZoneInfo.ConvertTime(Now, zone);
        var candidate = nowLocal.Date + localTime.ToTimeSpan();
        if (candidate <= nowLocal.DateTime)
        {
            candidate = candidate.AddDays(1);
        }

        // A time skipped by a daylight-saving jump rings one hour later instead of throwing.
        while (zone.IsInvalidTime(candidate))
        {
            candidate = candidate.AddHours(1);
        }

        return new DateTimeOffset(candidate, zone.GetUtcOffset(candidate));
    }

    /// <summary>The 250 ms check runs only while something counts down or a finished timer is waiting to leave.</summary>
    private void UpdateCheck()
    {
        bool needed;
        lock (_gate)
        {
            needed = _timers.Any(t => (t.State == TimerState.Running && t.CountsDown) || t.State == TimerState.Finished);
        }

        if (needed && _check is null)
        {
            _check = _time.CreateTimer(_ => SafeCheck(), null, CheckInterval, CheckInterval);
        }
        else if (!needed && _check is not null)
        {
            _check.Dispose();
            _check = null;
        }
    }

    private void SafeCheck()
    {
        try
        {
            CheckNow();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Timer check failed.");
        }
    }

    // ------------------------------------------------------------ list + island

    private TimerItem Add(TimerItem timer)
    {
        lock (_gate)
        {
            _timers.Add(timer);
        }

        Publish(timer, peek: true);
        Saved();
        return timer;
    }

    private void Change(string id, Func<TimerItem, TimerItem> change)
    {
        if (Find(id) is { } t && change(t) is var updated && updated != t)
        {
            Replace(updated);
        }
    }

    private void Replace(TimerItem timer)
    {
        lock (_gate)
        {
            var i = _timers.FindIndex(t => t.Id == timer.Id);
            if (i < 0)
            {
                return;
            }

            _timers[i] = timer;
        }

        Publish(timer, peek: timer.State == TimerState.Finished || timer.Kind == TimerKind.Pomodoro);
        Saved();
    }

    private TimerItem? Find(string id)
    {
        lock (_gate)
        {
            return _timers.FirstOrDefault(t => t.Id == id);
        }
    }

    private void PublishAll()
    {
        foreach (var t in Timers)
        {
            Publish(t, peek: false);
        }
    }

    private void Publish(TimerItem timer, bool peek)
    {
        var finished = timer.State == TimerState.Finished;
        _states.Post(new IslandActivity
        {
            Id = ActivityPrefix + timer.Id,
            Kind = IslandActivityKind.Timer,
            // A ringing timer interrupts like a notification; a running one stays in the background of media.
            Priority = finished ? IslandPriority.High : IslandPriority.Normal,
            RequestsPeek = peek,
            Title = timer.Label,
            Payload = new TimerPayload(timer),
        });
    }

    private void Saved()
    {
        UpdateCheck();
        Changed?.Invoke(this, EventArgs.Empty);
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        try
        {
            await _saveLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await _store.SaveAsync(Timers).ConfigureAwait(false);
            }
            finally
            {
                _saveLock.Release();
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Timers could not be saved.");
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    private static string? Clean(string? label) =>
        string.IsNullOrWhiteSpace(label) ? null : label.Trim() is { Length: > 40 } l ? l[..40] : label.Trim();
}
