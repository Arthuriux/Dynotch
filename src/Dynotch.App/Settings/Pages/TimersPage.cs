using System.Globalization;
using Dynotch.App.Timers;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Core.Timers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Timers, alarms and Pomodoro (spec §27).</summary>
public sealed class TimersPage : SettingsPageBase
{
    public TimersPage() : base("Section_Timers")
    {
        var t = Current.Timers;

        Header("Timer_Settings_Alerts");
        var sounds = TimerSounds.All.Select(s => (s, s == TimerSounds.None ? Loc.Get("Timer_SoundNone") : Loc.Format("Timer_SoundN", s[^2..].TrimStart('0'))));
        var sound = Combo(sounds, t.Sound, v => UpdateTimers(x => x with { Sound = v }));
        var test = new Button { Content = Loc.Get("Timer_SoundTest"), VerticalAlignment = VerticalAlignment.Center };
        test.Click += (_, _) => App.Services.GetRequiredService<TimerAlerts>().Preview(Current.Timers.Sound);
        var soundRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        soundRow.Children.Add(sound);
        soundRow.Children.Add(test);
        Card("Timer_Sound", soundRow, "Timer_Sound_Desc");
        Card("Timer_Notification", Toggle(t.SystemNotification, on => UpdateTimers(x => x with { SystemNotification = on })), "Timer_Notification_Desc");

        Header("Timer_Pomodoro");
        Card("Timer_FocusMinutes", Number(1, 180, 1, t.FocusMinutes, v => UpdateTimers(x => x with { FocusMinutes = (int)v })));
        Card("Timer_ShortBreakMinutes", Number(1, 60, 1, t.ShortBreakMinutes, v => UpdateTimers(x => x with { ShortBreakMinutes = (int)v })));
        Card("Timer_LongBreakMinutes", Number(1, 120, 1, t.LongBreakMinutes, v => UpdateTimers(x => x with { LongBreakMinutes = (int)v })));
        Card("Timer_LongBreakEvery", Number(2, 12, 1, t.LongBreakEvery, v => UpdateTimers(x => x with { LongBreakEvery = (int)v })), "Timer_LongBreakEvery_Desc");
        Card("Timer_AutoStart", Toggle(t.AutoStartNext, on => UpdateTimers(x => x with { AutoStartNext = on })), "Timer_AutoStart_Desc");

        Header("Timer_Countdown");
        var presets = new TextBox
        {
            Text = string.Join(", ", t.Presets.Select(p => p.ToString(CultureInfo.CurrentCulture))),
            Width = 200,
            VerticalAlignment = VerticalAlignment.Center,
        };
        presets.LostFocus += (_, _) =>
        {
            var values = presets.Text
                .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) ? n : 0)
                .Where(n => n > 0)
                .ToArray();
            UpdateTimers(x => x with { Presets = values });
            // Show what the normalizer kept (range 1..1440, at most 6, sorted).
            presets.Text = string.Join(", ", Current.Timers.Presets.Select(p => p.ToString(CultureInfo.CurrentCulture)));
        };
        Card("Timer_Presets", presets, "Timer_Presets_Desc");
    }

    private void UpdateTimers(Func<TimerSettings, TimerSettings> change) =>
        Update(s => s with { Timers = change(s.Timers) });
}
