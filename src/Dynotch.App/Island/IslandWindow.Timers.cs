using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Timers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>
/// Timers (spec §27): the compact capsule shows the time ("25:34"), the expanded view has pause/stop, and the panel
/// page starts countdowns, the stopwatch, Pomodoro and alarms and lists the active ones.
/// </summary>
public sealed partial class IslandWindow
{
    private const string GlyphCountdown = "";
    private const string GlyphStopwatch = "";
    private const string GlyphAlarm = "";
    private const string GlyphPomodoro = "";

    private TimersModule? _timers;
    private StackPanel _timerPresets = null!;
    private NumberBox _timerMinutes = null!;
    private TimePicker _alarmTime = null!;
    private StackPanel _timerList = null!;
    private bool _timerBlink;

    /// <summary>Per-row updaters: the list is rebuilt only when timers change; every second only texts move.</summary>
    private readonly List<Action<DateTimeOffset>> _timerRowUpdates = [];

    private void InitializeTimers(TimersModule timers)
    {
        _timers = timers;
        SetButtonLabel(TimersButton, "Timer_Title");
        SetButton(TimerStop, "Timer_Stop");
        BuildTimersPage();
        timers.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Timers)
            {
                RefreshTimersPage();
            }

            UpdateTickTimer();
        });
    }

    private void OnTimersViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Timers ? PanelPage.Home : PanelPage.Timers);

    internal static string GlyphFor(TimerItem timer) => timer.Kind switch
    {
        TimerKind.Stopwatch => GlyphStopwatch,
        TimerKind.Alarm => GlyphAlarm,
        TimerKind.Pomodoro => GlyphPomodoro,
        _ => GlyphCountdown,
    };

    internal static string TimerName(TimerItem timer) => timer.Label ?? timer.Kind switch
    {
        TimerKind.Stopwatch => Loc.Get("Timer_Stopwatch"),
        TimerKind.Alarm => Loc.Get("Timer_Alarm"),
        TimerKind.Pomodoro => Loc.Get($"Timer_Phase_{timer.Phase}"),
        _ => Loc.Get("Timer_Countdown"),
    };

    /// <summary>The module's current copy of a timer (the activity payload is a snapshot of the last change).</summary>
    private TimerItem? CurrentTimer() =>
        _states.Current?.Payload is TimerPayload p ? _timers?.Timers.FirstOrDefault(t => t.Id == p.Timer.Id) ?? p.Timer : null;

    /// <summary>A running timer to show next to the music; the one that ends first wins.</summary>
    private TimerItem? RunningTimer()
    {
        if (_timers is null)
        {
            return null;
        }

        var now = _timers.Now;
        return _timers.Timers
            .Where(t => t.State != TimerState.Paused)
            .OrderBy(t => t.State == TimerState.Finished ? 0 : 1)
            .ThenBy(t => t.CountsDown ? t.Remaining(now) : TimeSpan.MaxValue)
            .FirstOrDefault();
    }

    private bool TimerNeedsTick() =>
        _timers is not null && _timers.Timers.Any(t => t.State != TimerState.Paused) &&
        (_panelView == PanelPage.Timers && _shown == IslandPresentation.Panel
         || _shown != IslandPresentation.Hidden && (CurrentTimer() is not null || _states.Current?.Payload is Dynotch.Core.Media.MediaSnapshot));

    /// <summary>Compact capsule: glyph + name, time on the right. A ringing timer blinks (steady with reduced motion).</summary>
    private void ApplyTimerCompact(TimerItem snapshot, DateTimeOffset now)
    {
        var timer = _timers?.Timers.FirstOrDefault(t => t.Id == snapshot.Id) ?? snapshot;
        CompactGlyph.Text = timer.State == TimerState.Paused ? "" : GlyphFor(timer);
        CompactTitle.Text = TimerName(timer);
        CompactTrailing.Text = timer.State == TimerState.Finished && timer.Kind == TimerKind.Alarm
            ? (timer.AlarmAt ?? now).ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)
            : TimerFormat.Clock(timer, now);
        CompactGlyph.Opacity = TimerGlyphOpacity(timer);
    }

    private double TimerGlyphOpacity(TimerItem timer) =>
        timer.State == TimerState.Finished && !ReduceMotion && _timerBlink ? 0.3 : 1.0;

    /// <summary>Expanded view of the current timer activity.</summary>
    private void RefreshTimer(DateTimeOffset now)
    {
        if (_panelView == PanelPage.Timers && _timers is not null)
        {
            var utc = _timers.Now;
            foreach (var update in _timerRowUpdates)
            {
                update(utc);
            }
        }

        var timer = CurrentTimer();
        ExpandedTimer.Visibility = timer is null ? Visibility.Collapsed : Visibility.Visible;
        if (timer is null)
        {
            return;
        }

        var finished = timer.State == TimerState.Finished;
        var paused = timer.State == TimerState.Paused;
        _timerBlink = finished && !_timerBlink;

        TimerGlyph.Text = GlyphFor(timer);
        TimerGlyph.Foreground = new SolidColorBrush(KindColor(Dynotch.Core.Islands.IslandActivityKind.Timer));
        TimerGlyph.Opacity = TimerGlyphOpacity(timer);
        TimerTime.Text = finished
            ? Loc.Get(timer.Kind == TimerKind.Alarm ? "Timer_AlarmRinging" : "Timer_Done")
            : TimerFormat.Clock(timer, now);
        TimerDetail.Text = TimerDetailText(timer, now);
        var progress = timer.Progress(now);
        TimerProgress.Visibility = progress is null || finished ? Visibility.Collapsed : Visibility.Visible;
        TimerProgress.Value = progress ?? 0;

        // Ringing: only "dismiss". Otherwise pause/resume (alarms cannot be paused) and stop.
        TimerPause.Visibility = finished || timer.Kind == TimerKind.Alarm ? Visibility.Collapsed : Visibility.Visible;
        TimerPause.Content = paused ? "" : "";
        SetButton(TimerPause, paused ? "Rec_Resume" : "Rec_Pause");
        TimerStop.Content = finished ? "" : "";
        SetButton(TimerStop, finished ? "Timer_Dismiss" : "Timer_Stop");
    }

    private static string TimerDetailText(TimerItem timer, DateTimeOffset now)
    {
        var name = TimerName(timer);
        return timer.Kind switch
        {
            TimerKind.Alarm when timer.AlarmAt is { } at =>
                $"{name} · {at.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)}",
            TimerKind.Pomodoro => $"{name} · {Loc.Format("Timer_PomodoroCount", timer.CompletedFocus)}",
            TimerKind.Countdown when timer.Label is not null => $"{name} · {TimerFormat.Duration(timer.Duration)}",
            TimerKind.Countdown => TimerFormat.Duration(timer.Duration),
            _ => timer.State == TimerState.Paused ? $"{name} · {Loc.Get("Rec_Paused")}" : name,
        };
    }

    private void OnTimerPause(object sender, RoutedEventArgs e)
    {
        if (CurrentTimer() is { } t)
        {
            _timers?.TogglePause(t.Id);
        }
    }

    private void OnTimerStop(object sender, RoutedEventArgs e)
    {
        if (CurrentTimer() is { } t)
        {
            _timers?.Cancel(t.Id);
        }
    }

    // ------------------------------------------------------------ panel page

    private void BuildTimersPage()
    {
        PanelTimers.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelTimers.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelTimers.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Row 0: countdown presets + custom minutes.
        var countdown = new Grid { ColumnSpacing = 8 };
        countdown.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        countdown.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        countdown.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _timerPresets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        // In a narrow panel the presets ran under the minutes box: they now clip and scroll sideways instead.
        countdown.Children.Add(new ScrollViewer
        {
            Content = _timerPresets,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        _timerMinutes = new NumberBox
        {
            Minimum = 1,
            Maximum = 1440,
            Value = 20,
            Width = 96,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_timerMinutes, Loc.Get("Timer_Minutes"));
        ToolTipService.SetToolTip(_timerMinutes, Loc.Get("Timer_Minutes"));
        Grid.SetColumn(_timerMinutes, 1);
        countdown.Children.Add(_timerMinutes);
        var start = PillButton("", Loc.Get("Timer_Start"));
        start.Click += (_, _) =>
        {
            if (!double.IsNaN(_timerMinutes.Value) && _timerMinutes.Value >= 1)
            {
                _timers?.StartCountdown(TimeSpan.FromMinutes(Math.Min(_timerMinutes.Value, 1440)));
            }
        };
        Grid.SetColumn(start, 2);
        countdown.Children.Add(start);
        PanelTimers.Children.Add(countdown);

        // Row 1: stopwatch, Pomodoro, alarm.
        var tools = new Grid { ColumnSpacing = 8 };
        Grid.SetRow(tools, 1);
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stopwatch = PillButton(GlyphStopwatch, Loc.Get("Timer_Stopwatch"));
        stopwatch.Click += (_, _) => _timers?.StartStopwatch();
        tools.Children.Add(stopwatch);
        var pomodoro = PillButton(GlyphPomodoro, Loc.Get("Timer_Pomodoro"));
        pomodoro.Click += (_, _) => _timers?.StartPomodoro();
        Grid.SetColumn(pomodoro, 1);
        tools.Children.Add(pomodoro);
        _alarmTime = new TimePicker
        {
            MinuteIncrement = 1,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            Time = DateTime.Now.TimeOfDay.Add(TimeSpan.FromMinutes(30)) is var t ? new TimeSpan(t.Hours, t.Minutes, 0) : default,
        };
        AutomationProperties.SetName(_alarmTime, Loc.Get("Timer_AlarmTime"));
        Grid.SetColumn(_alarmTime, 2);
        tools.Children.Add(_alarmTime);
        var alarm = PillButton(GlyphAlarm, Loc.Get("Timer_SetAlarm"));
        alarm.Click += (_, _) => _timers?.SetAlarm(TimeOnly.FromTimeSpan(_alarmTime.Time));
        Grid.SetColumn(alarm, 3);
        tools.Children.Add(alarm);
        PanelTimers.Children.Add(tools);
        // Narrow panel: the tool buttons keep only their icon (the name stays in the tooltip), leaving the alarm time room.
        _timerToolLabels.AddRange(new[] { start, stopwatch, pomodoro, alarm }.Select(b => (TextBlock)((StackPanel)b.Content).Children[1]));
        PanelTimers.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < TimerLabelsBelow;
            foreach (var label in _timerToolLabels)
            {
                label.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            }
        };

        // Row 2: active timers.
        _timerList = new StackPanel { Spacing = 6 };
        var scroll = new ScrollViewer { Content = _timerList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2);
        PanelTimers.Children.Add(scroll);
    }

    private Button PillButton(string glyph, string text)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        content.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        var button = new Button
        {
            Content = content,
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
        return button;
    }

    /// <summary>Width (DIP) of the timers page below which its tool buttons show only their icon.</summary>
    private const double TimerLabelsBelow = 560;
    private readonly List<TextBlock> _timerToolLabels = [];

    private void RefreshTimersPage()
    {
        if (_timers is null)
        {
            return;
        }

        // Presets follow the settings.
        var presets = _settings.Current.Timers.Presets;
        if (_timerPresets.Tag as IReadOnlyList<int> != presets)
        {
            _timerPresets.Tag = presets;
            _timerPresets.Children.Clear();
            foreach (var minutes in presets)
            {
                var text = TimerFormat.Duration(TimeSpan.FromMinutes(minutes));
                var b = PillButton(GlyphCountdown, text);
                b.Click += (_, _) => _timers?.StartCountdown(TimeSpan.FromMinutes(minutes));
                AutomationProperties.SetName(b, Loc.Format("Timer_StartPreset", text));
                _timerPresets.Children.Add(b);
            }
        }

        var now = _timers.Now;
        var timers = _timers.Timers;
        _timerList.Children.Clear();
        _timerRowUpdates.Clear();
        if (timers.Count == 0)
        {
            _timerList.Children.Add(new TextBlock
            {
                Text = Loc.Get("Timer_None"),
                FontSize = 12,
                Margin = new Thickness(2, 6, 0, 0),
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
            return;
        }

        foreach (var timer in timers)
        {
            _timerList.Children.Add(TimerRow(timer, now));
        }
    }

    private Grid TimerRow(TimerItem timer, DateTimeOffset now)
    {
        var finished = timer.State == TimerState.Finished;
        var paused = timer.State == TimerState.Paused;
        var row = new Grid
        {
            ColumnSpacing = 12,
            Padding = new Thickness(14, 8, 8, 8),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            Text = GlyphFor(timer),
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(KindColor(Dynotch.Core.Islands.IslandActivityKind.Timer)),
        });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        info.Children.Add(new TextBlock
        {
            Text = TimerName(timer),
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        var detail = new TextBlock
        {
            Text = finished ? Loc.Get(timer.Kind == TimerKind.Alarm ? "Timer_AlarmRinging" : "Timer_Done") : TimerDetailText(timer, now),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        };
        info.Children.Add(detail);
        ProgressBar? bar = null;
        if (timer.Progress(now) is { } progress && !finished)
        {
            info.Children.Add(bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 1,
                Value = progress,
                MinHeight = 3,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = (Brush)Root.Resources["IslandAccentBrush"],
                Background = (Brush)Root.Resources["IslandButtonBrush"],
            });
        }

        Grid.SetColumn(info, 1);
        row.Children.Add(info);

        var time = new TextBlock
        {
            Text = finished ? "00:00" : TimerFormat.Clock(timer, now),
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = paused ? 0.6 : 1,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        Grid.SetColumn(time, 2);
        row.Children.Add(time);
        if (!finished && !paused)
        {
            _timerRowUpdates.Add(t =>
            {
                time.Text = TimerFormat.Clock(timer, t);
                if (bar is not null)
                {
                    bar.Value = timer.Progress(t) ?? 0;
                }
            });
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (finished && timer.Kind == TimerKind.Countdown)
        {
            buttons.Children.Add(SmallButton("", "Timer_Restart", () => _timers?.Restart(timer.Id)));
        }
        else if (timer.Kind == TimerKind.Pomodoro && (finished || !paused))
        {
            buttons.Children.Add(SmallButton("", "Timer_NextPhase", () => _timers?.NextPomodoroPhase()));
        }

        if (!finished && timer.Kind != TimerKind.Alarm)
        {
            buttons.Children.Add(SmallButton(paused ? "" : "", paused ? "Rec_Resume" : "Rec_Pause", () => _timers?.TogglePause(timer.Id)));
        }

        buttons.Children.Add(SmallButton(finished ? "" : "", finished ? "Timer_Dismiss" : "Timer_Stop", () => _timers?.Cancel(timer.Id)));
        Grid.SetColumn(buttons, 3);
        row.Children.Add(buttons);
        return row;
    }

    private Button SmallButton(string glyph, string key, Action onClick)
    {
        var b = new Button { Style = (Style)Root.Resources["IslandMediaButton"], Content = glyph };
        SetButton(b, key);
        b.Click += (_, _) => onClick();
        return b;
    }
}
