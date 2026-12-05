using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Transfer;

/// <summary>
/// Phone ↔ PC transfers over the local network (spec §32): one session at a time, started by the user, with expiry,
/// size limit and confirmation before receiving. Received files can be added to the file tray.
/// </summary>
public sealed class PhoneTransferModule : IIslandModule
{
    public const string ModuleId = "dynotch.transfer";
    public const string ActivityId = "dynotch.transfer";

    private readonly IPhoneTransferProvider _server;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly string _defaultFolder;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _expiry;

    public PhoneTransferModule(IPhoneTransferProvider server, IslandStateMachine states, SettingsService settings, string defaultFolder,
        TimeProvider? time = null, ILogger<PhoneTransferModule>? logger = null)
    {
        _server = server ?? throw new ArgumentNullException(nameof(server));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFolder);
        _defaultFolder = defaultFolder;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    public TransferSession? Session { get; private set; }

    /// <summary>Where received files are saved.</summary>
    public string SaveFolder => string.IsNullOrWhiteSpace(_settings.Current.Transfer.SaveFolder) ? _defaultFolder : _settings.Current.Transfer.SaveFolder;

    /// <summary>Asks the user about an incoming file (set by the UI).</summary>
    public Func<IncomingFile, CancellationToken, Task<bool>>? Confirm { get; set; }

    /// <summary>A file was received (path). The app can add it to the file tray.</summary>
    public event EventHandler<string>? FileReceived;

    /// <summary>A session started, ended or changed.</summary>
    public event EventHandler? SessionChanged;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => CloseSessionAsync();

    /// <summary>Starts (or returns the running) session. Throws when there is no local network.</summary>
    public async Task<TransferSession> OpenSessionAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Session is { IsActive: true } running)
            {
                return running;
            }

            var s = _settings.Current.Transfer;
            var session = new TransferSession(TimeSpan.FromMinutes(s.LifetimeMinutes), (long)s.MaxSizeMB * 1024 * 1024, SaveFolder, _time)
            {
                ConfirmAsync = ConfirmIncomingAsync,
            };
            session.Completed += OnCompleted;
            await _server.StartAsync(session, s.Port, cancellationToken).ConfigureAwait(false);
            Session = session;
            _expiry = _time.CreateTimer(_ => _ = CloseSessionAsync(), null, TimeSpan.FromMinutes(s.LifetimeMinutes), Timeout.InfiniteTimeSpan);
            _states.Post(new IslandActivity
            {
                Id = ActivityId,
                Kind = IslandActivityKind.FileDrop,
                Priority = IslandPriority.Low,
                Duration = TimeSpan.FromMinutes(s.LifetimeMinutes),
                Glyph = "",
                Title = Loc.Get("Transfer_Active"),
                Subtitle = Loc.Get("Transfer_ActiveDetail"),
                Payload = new CountdownPayload(session.ExpiresAt),
            });
            _logger.LogInformation("Transfer session opened ({Minutes} min, max {Mb} MB).", s.LifetimeMinutes, s.MaxSizeMB);
            SessionChanged?.Invoke(this, EventArgs.Empty);
            return session;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseSessionAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _expiry?.Dispose();
            _expiry = null;
            if (Session is null)
            {
                return;
            }

            Session.Close();
            Session.Completed -= OnCompleted;
            Session = null;
            await _server.StopAsync().ConfigureAwait(false);
            _states.Dismiss(ActivityId);
            _logger.LogInformation("Transfer session closed.");
        }
        finally
        {
            _gate.Release();
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> ConfirmIncomingAsync(IncomingFile file, CancellationToken cancellationToken)
    {
        var confirm = Confirm;
        if (confirm is null)
        {
            return false; // no UI to ask: never receive silently
        }

        return await confirm(file, cancellationToken).ConfigureAwait(false);
    }

    private void OnCompleted(object? sender, TransferRecord record)
    {
        if (record.Direction != TransferDirection.Received || record.SavedPath is null)
        {
            return;
        }

        _states.Post(new IslandActivity
        {
            Id = ActivityId + ".received",
            Kind = IslandActivityKind.FileDrop,
            Priority = IslandPriority.Normal,
            Duration = TimeSpan.FromSeconds(5),
            RequestsPeek = true,
            Glyph = "",
            Title = Loc.Get("Transfer_Received"),
            Subtitle = $"{record.Name} · {ByteSize.Format(record.SizeBytes)}",
        });
        if (_settings.Current.Transfer.AddToTray)
        {
            FileReceived?.Invoke(this, record.SavedPath);
        }
    }
}
