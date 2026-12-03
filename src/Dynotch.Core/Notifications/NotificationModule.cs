using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Notifications;

/// <summary>
/// Shows Windows notifications in the island: each conversation (app + title) becomes a short-lived
/// <see cref="IslandActivityKind.Notification"/> activity (High priority, so it briefly interrupts media), and every
/// current notification is kept in the <see cref="Center"/> for the panel.
/// </summary>
public sealed class NotificationModule : IIslandModule, IDisposable
{
    public const string ModuleId = "dynotch.notifications";
    public const string ActivityPrefix = "notif:";

    /// <summary>How long a new notification occupies the island.</summary>
    public static readonly TimeSpan DisplayDuration = TimeSpan.FromSeconds(6);

    private readonly INotificationProvider _provider;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;

    public NotificationModule(INotificationProvider provider, IslandStateMachine states, SettingsService settings, ILogger<NotificationModule>? logger = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    public NotificationCenter Center { get; } = new();

    public NotificationAccess Access { get; private set; } = NotificationAccess.Unspecified;

    public bool IsRunning { get; private set; }

    /// <summary>The user asked to open the sending app (the UI layer performs the launch).</summary>
    public event EventHandler<string>? OpenRequested;

    /// <summary>Raised when <see cref="Access"/> or <see cref="IsRunning"/> change.</summary>
    public event EventHandler? StatusChanged;

    public static string ActivityIdFor(string groupKey) => ActivityPrefix + groupKey;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _settings.Changed += OnSettingsChanged;
        if (_settings.Current.Notifications.Enabled)
        {
            await StartListeningAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        await StopListeningAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task StartListeningAsync(CancellationToken cancellationToken)
    {
        if (IsRunning)
        {
            return;
        }

        _provider.Added += OnAdded;
        _provider.Removed += OnRemoved;
        Access = await _provider.StartAsync(cancellationToken).ConfigureAwait(false);
        IsRunning = Access == NotificationAccess.Allowed;
        if (!IsRunning)
        {
            _provider.Added -= OnAdded;
            _provider.Removed -= OnRemoved;
        }

        _logger.LogInformation("Notifications: access {Access}, real-time events {RealTime}.", Access, _provider.IsRealTime);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task StopListeningAsync(CancellationToken cancellationToken)
    {
        _provider.Added -= OnAdded;
        _provider.Removed -= OnRemoved;
        if (IsRunning)
        {
            await _provider.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        IsRunning = false;
        foreach (var group in Center.Groups)
        {
            _states.Dismiss(ActivityIdFor(group.Key));
        }

        Center.Clear();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ events

    internal void OnAdded(object? sender, NotificationAddedEventArgs e)
    {
        try
        {
            var settings = _settings.Current.Notifications;
            if (settings.IsMuted(e.Notification.AppId))
            {
                return;
            }

            var group = Center.Add(e.Notification);
            if (!e.IsInitial)
            {
                _states.Post(BuildActivity(group, settings, peek: settings.PeekOnArrival));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process a notification.");
        }
    }

    internal void OnRemoved(object? sender, uint id)
    {
        var removed = Center.Remove(id);
        if (removed is not { } r)
        {
            return;
        }

        var activityId = ActivityIdFor(r.Key);
        if (r.Remaining is null)
        {
            _states.Dismiss(activityId);
        }
        else if (_states.IsActive(activityId))
        {
            _states.Post(BuildActivity(r.Remaining, _settings.Current.Notifications, peek: false));
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        var before = e.Previous.Notifications;
        var after = e.Current.Notifications;
        if (before == after)
        {
            return;
        }

        if (before.Enabled != after.Enabled)
        {
            _ = after.Enabled ? SafeAsync(StartListeningAsync) : SafeAsync(StopListeningAsync);
            return;
        }

        // Newly muted apps disappear right away.
        foreach (var app in after.MutedApps.Except(before.MutedApps, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var group in Center.Groups.Where(g => string.Equals(g.AppId, app, StringComparison.OrdinalIgnoreCase)))
            {
                _states.Dismiss(ActivityIdFor(group.Key));
            }

            Center.RemoveApp(app);
        }
    }

    private async Task SafeAsync(Func<CancellationToken, Task> action)
    {
        try
        {
            await action(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Notification listener state change failed.");
        }
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Dismisses a conversation in the island and removes it from the Action Center.</summary>
    public async Task DismissAsync(string groupKey)
    {
        _states.Dismiss(ActivityIdFor(groupKey));
        foreach (var id in Center.RemoveGroup(groupKey))
        {
            await TryRemoveFromSystemAsync(id).ConfigureAwait(false);
        }
    }

    public async Task DismissAllAsync()
    {
        foreach (var group in Center.Groups)
        {
            _states.Dismiss(ActivityIdFor(group.Key));
        }

        foreach (var id in Center.Clear())
        {
            await TryRemoveFromSystemAsync(id).ConfigureAwait(false);
        }
    }

    /// <summary>Asks the UI layer to open the app that sent this conversation.</summary>
    public void Open(string groupKey)
    {
        if (Center.GetGroup(groupKey) is { } group)
        {
            _states.Dismiss(ActivityIdFor(groupKey));
            OpenRequested?.Invoke(this, group.AppId);
        }
    }

    public void Mute(string appId) =>
        _settings.Update(s => s with
        {
            Notifications = s.Notifications with { MutedApps = [.. s.Notifications.MutedApps, appId] },
        });

    public void Unmute(string appId) =>
        _settings.Update(s => s with
        {
            Notifications = s.Notifications with
            {
                MutedApps = s.Notifications.MutedApps.Where(a => !string.Equals(a, appId, StringComparison.OrdinalIgnoreCase)).ToArray(),
            },
        });

    private async Task TryRemoveFromSystemAsync(uint id)
    {
        try
        {
            await _provider.RemoveAsync(id).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not remove notification from the system.");
        }
    }

    // ------------------------------------------------------------------ presentation

    internal static IslandActivity BuildActivity(NotificationGroup group, NotificationSettings settings, bool peek)
    {
        var latest = group.Latest;
        var sender = string.IsNullOrWhiteSpace(latest.Title) ? latest.AppName : latest.Title!;
        string? detail = settings.ShowPreview ? latest.Body : null;
        if (group.Count > 1)
        {
            var count = Loc.Format("Notif_NewMessages", group.Count);
            detail = detail is null ? count : $"{count} · {detail}";
        }

        return new IslandActivity
        {
            Id = ActivityIdFor(group.Key),
            Kind = IslandActivityKind.Notification,
            Priority = IslandPriority.High,
            Duration = DisplayDuration,
            RequestsPeek = peek,
            Title = string.Equals(sender, latest.AppName, StringComparison.Ordinal) ? sender : $"{latest.AppName} · {sender}",
            Subtitle = detail ?? (settings.ShowPreview ? null : Loc.Get("Notif_PreviewHidden")),
            Payload = group,
        };
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _provider.Added -= OnAdded;
        _provider.Removed -= OnRemoved;
    }
}
