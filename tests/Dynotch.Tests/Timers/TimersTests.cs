using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Dynotch.Core.Timers;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Timers;

public class TimersModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class MemoryStore : ITimerStore
    {
        public List<TimerItem> Saved { get; set; } = [];

        public Task<IReadOnlyList<TimerItem>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TimerItem>>(Saved.ToArray());

        public Task SaveAsync(IReadOnlyList<TimerItem> timers, CancellationToken cancellationToken = default)
        {
            Saved = timers.ToList();
            return Task.CompletedTask;
        }
    }

    private static (TimersModule Module, FakeTimeProvider Time, IslandStateMachine States, SettingsService Settings, MemoryStore Store) Rig(MemoryStore? store = null)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        store ??= new MemoryStore();
        return (new TimersModule(states, settings, store, time), time, states, settings, store);
    }

    [Fact]
    public async Task Countdown_shows_in_the_island_and_finishes()
    {
        var (module, time, states, _, store) = Rig();
        await module.StartAsync(default);
        TimerItem? finished = null;
        module.Finished += (_, t) => finished = t;

        var timer = module.StartCountdown(TimeSpan.FromMinutes(25));
        Assert.Equal(IslandActivityKind.Timer, states.Current?.Kind);
        Assert.Equal("25:00", TimerFormat.Clock(((TimerPayload)states.Current!.Payload!).Timer, time.GetUtcNow()));

        time.Advance(TimeSpan.FromSeconds(26));
        Assert.Equal("24:34", TimerFormat.Clock(module.Timers[0], time.GetUtcNow()));
        Assert.Null(finished);

        time.Advance(TimeSpan.FromMinutes(25)); // the 250 ms check fires on the fake clock
        Assert.NotNull(finished);
        Assert.Equal(timer.Id, finished!.Id);
        Assert.Equal(TimerState.Finished, module.Timers[0].State);
        Assert.Equal(IslandPriority.High, states.Current?.Priority);
        Assert.Single(store.Saved);

        // A finished timer leaves the island by itself.
        time.Advance(TimersModule.FinishedVisibleFor + TimeSpan.FromSeconds(1));
        Assert.Empty(module.Timers);
        Assert.Null(states.Current);
    }

    [Fact]
    public async Task Pause_stops_the_clock_and_resume_continues()
    {
        var (module, time, _, _, _) = Rig();
        await module.StartAsync(default);
        var t = module.StartCountdown(TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromSeconds(20));
        module.Pause(t.Id);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(TimerState.Paused, module.Timers[0].State);
        Assert.Equal(TimeSpan.FromSeconds(40), module.Timers[0].Remaining(time.GetUtcNow()));

        module.Resume(t.Id);
        time.Advance(TimeSpan.FromSeconds(39));
        Assert.Equal(TimerState.Running, module.Timers[0].State);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimerState.Finished, module.Timers[0].State);
    }

    [Fact]
    public async Task Stopwatch_counts_up_and_never_finishes()
    {
        var (module, time, _, _, _) = Rig();
        await module.StartAsync(default);
        module.StartStopwatch("Run");
        time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(62));
        var w = module.Timers[0];
        Assert.Equal(TimerState.Running, w.State);
        Assert.Equal("1:01:02", TimerFormat.Clock(w, time.GetUtcNow()));
        Assert.Equal("Run", w.Label);
    }

    [Fact]
    public async Task Alarm_rings_at_the_next_occurrence()
    {
        var (module, time, _, _, _) = Rig();
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        await module.StartAsync(default);

        var later = module.SetAlarm(new TimeOnly(10, 30));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero), later.AlarmAt);
        var tomorrow = module.SetAlarm(new TimeOnly(9, 0)); // already passed today
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero), tomorrow.AlarmAt);

        var rang = new List<string>();
        module.Finished += (_, t) => rang.Add(t.Id);
        module.Pause(later.Id); // alarms cannot be paused
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal([later.Id], rang);
    }

    [Fact]
    public async Task Pomodoro_cycles_with_a_long_break()
    {
        var (module, time, _, settings, _) = Rig();
        settings.Update(s => s with { Timers = s.Timers with { FocusMinutes = 25, ShortBreakMinutes = 5, LongBreakMinutes = 15, LongBreakEvery = 2 } });
        await module.StartAsync(default);
        module.StartPomodoro();

        var phases = new List<PomodoroPhase>();
        for (var i = 0; i < 4; i++)
        {
            var p = module.Timers.Single();
            phases.Add(p.Phase);
            time.Advance(p.Duration + TimeSpan.FromSeconds(1));
        }

        Assert.Equal([PomodoroPhase.Focus, PomodoroPhase.ShortBreak, PomodoroPhase.Focus, PomodoroPhase.LongBreak], phases);
        Assert.Equal(2, module.Timers.Single().CompletedFocus);
        Assert.Equal(TimerState.Running, module.Timers.Single().State);
    }

    [Fact]
    public async Task Pomodoro_waits_when_auto_start_is_off()
    {
        var (module, time, _, settings, _) = Rig();
        settings.Update(s => s with { Timers = s.Timers with { AutoStartNext = false } });
        await module.StartAsync(default);
        module.StartPomodoro();
        time.Advance(TimeSpan.FromMinutes(26));
        Assert.Equal(TimerState.Finished, module.Timers.Single().State);

        module.NextPomodoroPhase();
        var p = module.Timers.Single();
        Assert.Equal(PomodoroPhase.ShortBreak, p.Phase);
        Assert.Equal(1, p.CompletedFocus);
        Assert.Equal(TimerState.Running, p.State);
    }

    [Fact]
    public async Task Cancel_removes_the_activity()
    {
        var (module, _, states, _, store) = Rig();
        await module.StartAsync(default);
        var t = module.StartCountdown(TimeSpan.FromMinutes(5));
        module.Cancel(t.Id);
        Assert.Empty(module.Timers);
        Assert.Null(states.Current);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task Restart_keeps_running_timers_and_drops_what_ended_while_closed()
    {
        var store = new MemoryStore();
        var (first, time, _, _, _) = Rig(store);
        await first.StartAsync(default);
        first.StartCountdown(TimeSpan.FromMinutes(1), "Tea");
        first.StartCountdown(TimeSpan.FromHours(2), "Oven");
        first.StartStopwatch();
        await first.StopAsync(default);

        // "Reopen" five minutes later with the same store: the 1-minute timer is not replayed.
        var second = new TimersModule(new IslandStateMachine(time), new SettingsService(new NullSettingsStore(), time), store, time);
        time.Advance(TimeSpan.FromMinutes(5));
        await second.StartAsync(default);
        Assert.Equal(2, second.Timers.Count);
        Assert.Contains(second.Timers, t => t.Label == "Oven" && t.Remaining(time.GetUtcNow()) == TimeSpan.FromMinutes(115));
        Assert.Contains(second.Timers, t => t.Kind == TimerKind.Stopwatch);
        Assert.Equal(2, store.Saved.Count);
    }
}

public class TimerFormatAndSettingsTests
{
    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59.2, "01:00")] // countdowns round up
    [InlineData(1534, "25:34")]
    [InlineData(3723, "1:02:03")]
    public void Clock_rounds_countdowns_up(double seconds, string expected) =>
        Assert.Equal(expected, TimerFormat.Clock(TimeSpan.FromSeconds(seconds), roundUp: true));

    [Fact]
    public void Normalizer_clamps_timer_settings()
    {
        var s = SettingsNormalizer.Normalize(new AppSettings
        {
            Timers = new TimerSettings { FocusMinutes = 0, ShortBreakMinutes = 500, LongBreakEvery = 1, Sound = "nope", Presets = [5, 5, 0, 99999, 1] },
        });
        Assert.Equal(1, s.Timers.FocusMinutes);
        Assert.Equal(60, s.Timers.ShortBreakMinutes);
        Assert.Equal(2, s.Timers.LongBreakEvery);
        Assert.Equal("Alarm01", s.Timers.Sound);
        Assert.Equal([1, 5], s.Timers.Presets);
    }

    [Fact]
    public void Sound_files_point_to_windows_media()
    {
        Assert.Null(TimerSounds.FilePath(TimerSounds.None, @"C:\Windows"));
        Assert.Equal(@"C:\Windows\Media\Alarm03.wav", TimerSounds.FilePath("alarm03", @"C:\Windows"));
    }
}
