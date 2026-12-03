using Dynotch.Core.Notifications;

namespace Dynotch.Core.Abstractions;

/// <summary>Result of asking Windows for access to the user's notifications.</summary>
public enum NotificationAccess
{
    Allowed,
    Denied,
    Unspecified,

    /// <summary>The platform API is not available on this system.</summary>
    Unavailable,
}

public sealed class NotificationAddedEventArgs(IslandNotification notification, bool isInitial) : EventArgs
{
    public IslandNotification Notification { get; } = notification;

    /// <summary>True for notifications that already existed when listening started (no peek for these).</summary>
    public bool IsInitial { get; } = isInitial;
}

/// <summary>
/// Source of the user's toast notifications (Windows: UserNotificationListener).
/// Events may be raised on a background thread. Content is sensitive: never log or persist it.
/// </summary>
public interface INotificationProvider : IAsyncDisposable
{
    event EventHandler<NotificationAddedEventArgs>? Added;

    /// <summary>A notification disappeared (dismissed here, in the Action Center or by its app).</summary>
    event EventHandler<uint>? Removed;

    /// <summary>True when changes arrive through a system event; false when the provider has to poll.</summary>
    bool IsRealTime { get; }

    /// <summary>Requests access and starts listening. Existing notifications are reported with <c>IsInitial</c>.</summary>
    Task<NotificationAccess> StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes a notification from the system (Action Center). Returns false when not permitted.</summary>
    Task<bool> RemoveAsync(uint id, CancellationToken cancellationToken = default);
}
