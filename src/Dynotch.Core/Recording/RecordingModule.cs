using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Recording;

public enum RecordingState
{
    Idle,
    Starting,
    Recording,
    Paused,
    Stopping,
}

/// <summary>
/// Screen recording (spec §14). Only ever started by an explicit user action (spec §43: no background capture).
/// While recording, the island shows a minimal capsule (Critical priority) with the duration and controls; when the
/// recording ends the file is added to the library.
/// </summary>
public sealed class RecordingModule : IIslandModule
{
    public const string ModuleId = "dynotch.recording";
    public const string ActivityId = "dynotch.recording";
    public const string MessageActivityId = "dynotch.recording.message";
    public static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(6);

    private readonly IScreenCaptureProvider _recorder;
    private readonly IRecordingFileSystem _files;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly string _defaultFolder;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly RecordingClock _clock;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private readonly object _gate = new();

    private RecordingState _state = RecordingState.Idle;
    private CaptureSource? _source;
    private string? _path;
    private DateTimeOffset _startedAt;

    public RecordingModule(IScreenCaptureProvider recorder, RecordingLibrary library, IRecordingFileSystem files,
        IslandStateMachine states, SettingsService settings, string defaultFolder,
        TimeProvider? time = null, ILogger<RecordingModule>? logger = null)
    {
        _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        Library = library ?? throw new ArgumentNullException(nameof(library));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFolder);
        _defaultFolder = defaultFolder;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _clock = new RecordingClock(_time);
        _recorder.Interrupted += OnInterrupted;
    }

    public string Id => ModuleId;

    public RecordingLibrary Library { get; }

    public RecordingState State
    {
        get { lock (_gate) { return _state; } }
    }

    /// <summary>True from the moment a capture starts until its file is finalized (the island must stay hidden from it).</summary>
    public bool IsCapturing => State is RecordingState.Starting or RecordingState.Recording or RecordingState.Paused or RecordingState.Stopping;

    public TimeSpan Elapsed => _clock.Elapsed;

    public double MicrophoneLevel => State == RecordingState.Recording ? _recorder.MicrophoneLevel : 0;

    public bool HasMicrophone => IsCapturing && _recorder.HasMicrophone;

    /// <summary>The folder new recordings go to.</summary>
    public string OutputFolder
    {
        get
        {
            var configured = _settings.Current.Recording.OutputFolder;
            return string.IsNullOrWhiteSpace(configured) ? _defaultFolder : configured;
        }
    }

    public string DefaultFolder => _defaultFolder;

    /// <summary>Raised (on any thread) whenever <see cref="State"/> changes.</summary>
    public event EventHandler<RecordingState>? StateChanged;

    /// <summary>A recording was saved and added to the library.</summary>
    public event EventHandler<RecordingEntry>? Saved;

    public async Task StartAsync(CancellationToken cancellationToken) =>
        await Library.LoadAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>App shutdown: a running recording is finalized, never lost.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (State is RecordingState.Recording or RecordingState.Paused)
        {
            await StopRecordingAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Starts recording <paramref name="source"/>. Returns false (and tells the user why) when it cannot.</summary>
    public async Task<bool> StartRecordingAsync(CaptureSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!await _transition.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return false; // another start/stop is in progress
        }

        try
        {
            if (State != RecordingState.Idle)
            {
                return false;
            }

            var settings = _settings.Current.Recording;
            var folder = OutputFolder;
            try
            {
                _files.EnsureFolder(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _logger.LogWarning(ex, "Recording folder {Folder} is not usable.", folder);
                ShowMessage(Loc.Get("Rec_ErrorTitle"), Loc.Get("Rec_ErrorFolder"), error: true);
                return false;
            }

            if (_files.FreeSpace(folder) is { } free && free < RecordingFiles.MinimumFreeSpace)
            {
                ShowMessage(Loc.Get("Rec_ErrorTitle"), Loc.Get("Rec_ErrorDiskFull"), error: true);
                return false;
            }

            var path = RecordingFiles.UniquePath(folder, RecordingFiles.DefaultBaseName(_time.GetLocalNow()), _files.FileExists);
            var options = new RecordingOptions(path, settings.Audio, RecordingFiles.NormalizeFrameRate(settings.FrameRate),
                settings.Quality, settings.ShowCursor, string.IsNullOrEmpty(settings.MicrophoneId) ? null : settings.MicrophoneId);

            SetState(RecordingState.Starting);
            _states.Dismiss(MessageActivityId);
            try
            {
                await _recorder.StartAsync(source, options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not start recording {Source}.", source.Kind);
                SetState(RecordingState.Idle);
                ShowMessage(Loc.Get("Rec_ErrorTitle"), Loc.Get("Rec_ErrorStart"), error: true);
                return false;
            }

            lock (_gate)
            {
                _source = source;
                _path = path;
                _startedAt = _time.GetUtcNow();
            }

            _clock.Reset();
            _clock.Start();
            SetState(RecordingState.Recording);
            _logger.LogInformation("Recording started ({Kind}, audio {Audio}, {Fps} fps).", source.Kind, options.Audio, options.FrameRate);
            foreach (var warning in _recorder.Warnings)
            {
                _logger.LogWarning("Recording warning: {Warning}", warning);
            }

            return true;
        }
        finally
        {
            _transition.Release();
        }
    }

    public void TogglePause()
    {
        switch (State)
        {
            case RecordingState.Recording:
                _recorder.Pause();
                _clock.Pause();
                SetState(RecordingState.Paused);
                break;
            case RecordingState.Paused:
                _recorder.Resume();
                _clock.Start();
                SetState(RecordingState.Recording);
                break;
        }
    }

    /// <summary>Stops and saves. Returns the library entry, or null when nothing was saved.</summary>
    public async Task<RecordingEntry?> StopRecordingAsync()
    {
        await _transition.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State is not (RecordingState.Recording or RecordingState.Paused))
            {
                return null;
            }

            _clock.Pause();
            SetState(RecordingState.Stopping);
            RecordingResult result;
            try
            {
                result = await _recorder.StopAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Recording could not be finalized.");
                SetState(RecordingState.Idle);
                ShowMessage(Loc.Get("Rec_ErrorTitle"), Loc.Get("Rec_ErrorSave"), error: true);
                return null;
            }

            DateTimeOffset startedAt;
            lock (_gate)
            {
                startedAt = _startedAt;
                _source = null;
                _path = null;
            }

            long size = 0;
            try
            {
                size = _files.SizeOf(result.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not read the size of {Path}.", result.Path);
            }

            var duration = result.Duration > TimeSpan.Zero ? result.Duration : _clock.Elapsed;
            var entry = new RecordingEntry(result.Path, startedAt, duration, size, result.Width, result.Height);
            await Library.AddAsync(entry).ConfigureAwait(false);
            SetState(RecordingState.Idle);
            _logger.LogInformation("Recording saved ({Duration}, {Size} bytes).", duration, size);

            _states.Post(new IslandActivity
            {
                Id = MessageActivityId,
                Kind = IslandActivityKind.Recording,
                Priority = IslandPriority.Normal,
                Duration = MessageDuration,
                RequestsPeek = true,
                Glyph = "", // check mark
                Title = Loc.Get("Rec_Saved"),
                Subtitle = $"{entry.Name} · {DurationFormatter.Format(duration)}",
                Payload = new RecordingSavedPayload(entry.Path),
            });
            Saved?.Invoke(this, entry);
            return entry;
        }
        finally
        {
            _transition.Release();
        }
    }

    private void OnInterrupted(object? sender, string reason)
    {
        _logger.LogWarning("Capture interrupted: {Reason}", reason);
        if (State is RecordingState.Recording or RecordingState.Paused)
        {
            _ = StopRecordingAsync();
        }
    }

    private void SetState(RecordingState state)
    {
        CaptureSource? source;
        lock (_gate)
        {
            if (_state == state)
            {
                return;
            }

            _state = state;
            source = _source;
        }

        if (state is RecordingState.Idle or RecordingState.Starting)
        {
            _states.Dismiss(ActivityId);
        }
        else
        {
            _states.Post(new IslandActivity
            {
                Id = ActivityId,
                Kind = IslandActivityKind.Recording,
                Priority = IslandPriority.Critical,
                RequestsPeek = state == RecordingState.Stopping,
                Title = Loc.Get(state switch
                {
                    RecordingState.Paused => "Rec_Paused",
                    RecordingState.Stopping => "Rec_Saving",
                    _ => "Rec_Recording",
                }),
                Subtitle = source?.DisplayName,
                Payload = new RecordingPayload(state, _clock.Elapsed, _time.GetUtcNow(), source?.DisplayName ?? string.Empty),
            });
        }

        StateChanged?.Invoke(this, state);
    }

    private void ShowMessage(string title, string subtitle, bool error) =>
        _states.Post(new IslandActivity
        {
            Id = MessageActivityId,
            Kind = IslandActivityKind.Recording,
            Priority = error ? IslandPriority.High : IslandPriority.Normal,
            Duration = MessageDuration,
            RequestsPeek = true,
            Glyph = error ? "" : null, // error badge
            Title = title,
            Subtitle = subtitle,
        });
}
