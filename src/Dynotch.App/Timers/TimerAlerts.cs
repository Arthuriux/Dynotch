using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Core.Timers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Dynotch.App.Timers;

/// <summary>
/// What happens when a timer ends (spec §27): the configured Windows alarm sound and a Windows notification. The
/// sound loops until the timer is dismissed or restarted, for at most <see cref="MaxRing"/>; a Pomodoro phase change
/// plays it once.
/// </summary>
internal sealed class TimerAlerts : IDisposable
{
    public static readonly TimeSpan MaxRing = TimeSpan.FromSeconds(60);

    private readonly TimersModule _timers;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private MediaPlayer? _player;
    private string? _ringingId;
    private CancellationTokenSource? _ringLimit;

    public TimerAlerts(TimersModule timers, SettingsService settings, ILogger<TimerAlerts>? logger = null)
    {
        _timers = timers;
        _settings = settings;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _timers.Finished += OnFinished;
        _timers.Changed += OnChanged;
    }

    /// <summary>Shows a Windows notification (title, text); set by the app once the tray icon exists.</summary>
    public Func<string, string, bool>? Notify { get; set; }

    /// <summary>Plays <paramref name="sound"/> once (the "Test" button in Settings).</summary>
    public void Preview(string sound)
    {
        Stop();
        Play(sound, loop: false, ringingId: null);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _ringLimit?.Cancel();
            _ringLimit = null;
            _ringingId = null;
            if (_player is not null)
            {
                try
                {
                    _player.Pause();
                    _player.Source = null;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Stopping the timer sound failed.");
                }
            }
        }
    }

    private void OnFinished(object? sender, TimerItem timer)
    {
        var settings = _settings.Current.Timers;

        // A Pomodoro that moves on by itself just chimes; anything that waits for the user rings until dismissed.
        var keepsRunning = timer.Kind == TimerKind.Pomodoro && settings.AutoStartNext;
        Play(settings.Sound, loop: !keepsRunning, ringingId: keepsRunning ? null : timer.Id);

        if (settings.SystemNotification && Notify is { } notify)
        {
            var (title, text) = Describe(timer);
            try
            {
                notify(title, text);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The timer notification could not be shown.");
            }
        }
    }

    /// <summary>Stops the ring once its timer was dismissed, restarted or moved to the next Pomodoro phase.</summary>
    private void OnChanged(object? sender, EventArgs e)
    {
        string? id;
        lock (_gate)
        {
            id = _ringingId;
        }

        if (id is not null && _timers.Timers.FirstOrDefault(t => t.Id == id) is not { State: TimerState.Finished })
        {
            Stop();
        }
    }

    private void Play(string sound, bool loop, string? ringingId)
    {
        var path = TimerSounds.FilePath(sound, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (path is null || !File.Exists(path))
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                _ringLimit?.Cancel();
                _player ??= new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Alerts, AutoPlay = false };
                _player.IsLoopingEnabled = loop;
                _player.Source = MediaSource.CreateFromUri(new Uri(path));
                _player.Play();
                _ringingId = ringingId;
                if (loop)
                {
                    var limit = _ringLimit = new CancellationTokenSource();
                    _ = Task.Delay(MaxRing, limit.Token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled)
                        {
                            Stop();
                        }
                    }, TaskScheduler.Default);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The timer sound could not be played.");
            }
        }
    }

    private static (string Title, string Text) Describe(TimerItem timer)
    {
        var text = timer.Label ?? string.Empty;
        return timer.Kind switch
        {
            TimerKind.Alarm => (Loc.Get("Timer_AlarmRinging"), text),
            TimerKind.Pomodoro => (Loc.Get(timer.Phase == PomodoroPhase.Focus ? "Timer_FocusDone" : "Timer_BreakDone"), text),
            _ => (Loc.Get("Timer_Done"), text.Length > 0 ? text : TimerFormat.Duration(timer.Duration)),
        };
    }

    public void Dispose()
    {
        _timers.Finished -= OnFinished;
        _timers.Changed -= OnChanged;
        Stop();
        _player?.Dispose();
        _player = null;
    }
}
