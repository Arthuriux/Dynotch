using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.Core.Abstractions;
using Dynotch.Core.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Dynotch.App.Platform.Notifications;

/// <summary>
/// <see cref="INotificationProvider"/> over <see cref="UserNotificationListener"/>.
/// </summary>
/// <remarks>
/// Reading notifications works for unpackaged apps, but the real-time <c>NotificationChanged</c> event requires
/// package identity (it fails with 0x80070490 otherwise — verified on Windows 11). The provider therefore tries the
/// event first and, if unavailable, compares the current notification ids every <see cref="PollInterval"/>.
/// Notification text is never logged.
/// </remarks>
internal sealed class WindowsNotificationProvider : INotificationProvider
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(2);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>Time since the last keyboard/mouse input in this session.</summary>
    private static TimeSpan UserIdleFor()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }
    private const int MaxIconBytes = 512 * 1024;

    private readonly ILogger _logger;
    private readonly DispatcherQueue _ui;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly HashSet<uint> _known = [];
    private readonly Dictionary<string, byte[]?> _icons = new(StringComparer.OrdinalIgnoreCase);

    private UserNotificationListener? _listener;
    private CancellationTokenSource? _pollCts;
    private bool _subscribed;

    public WindowsNotificationProvider(ILogger<WindowsNotificationProvider> logger, DispatcherQueue uiDispatcher)
    {
        _logger = logger;
        _ui = uiDispatcher;
    }

    public event EventHandler<NotificationAddedEventArgs>? Added;

    public event EventHandler<uint>? Removed;

    public bool IsRealTime { get; private set; }

    public async Task<NotificationAccess> StartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _listener = UserNotificationListener.Current;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "UserNotificationListener is not available.");
            return NotificationAccess.Unavailable;
        }

        var status = _listener.GetAccessStatus();
        if (status == UserNotificationListenerAccessStatus.Unspecified)
        {
            // The docs require RequestAccessAsync to run on a UI thread.
            status = await RunOnUiAsync(() => _listener.RequestAccessAsync().AsTask()).ConfigureAwait(false);
        }

        if (status != UserNotificationListenerAccessStatus.Allowed)
        {
            return status == UserNotificationListenerAccessStatus.Denied ? NotificationAccess.Denied : NotificationAccess.Unspecified;
        }

        await SyncAsync(initial: true).ConfigureAwait(false);

        try
        {
            _listener.NotificationChanged += OnNotificationChanged;
            _subscribed = true;
            IsRealTime = true;
        }
        catch (COMException ex)
        {
            _logger.LogInformation("Real-time notification events unavailable (0x{HResult:X8}); polling every {Seconds}s.", ex.HResult, PollInterval.TotalSeconds);
            IsRealTime = false;
            StartPolling();
        }

        return NotificationAccess.Allowed;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        _pollCts?.Cancel();
        _pollCts?.Dispose();
        _pollCts = null;
        if (_subscribed && _listener is not null)
        {
            try
            {
                _listener.NotificationChanged -= OnNotificationChanged;
            }
            catch (COMException)
            {
            }

            _subscribed = false;
        }

        lock (_known)
        {
            _known.Clear();
        }

        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(uint id, CancellationToken cancellationToken = default)
    {
        try
        {
            _listener?.RemoveNotification(id);
            return Task.FromResult(_listener is not null);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "RemoveNotification failed.");
            return Task.FromResult(false);
        }
    }

    private void StartPolling()
    {
        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            // Adaptive (spec §48): every 2 s while the user is active; every 6 s after 2 min without input. The check
            // runs every 2 s, so a returning user gets fresh notifications within 2 s.
            using var timer = new PeriodicTimer(PollInterval);
            var skipped = 0;
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (UserIdleFor() > IdleThreshold && ++skipped < 3)
                    {
                        continue;
                    }

                    skipped = 0;
                    await SyncAsync(initial: false).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args) =>
        _ = SyncAsync(initial: false);

    /// <summary>Compares the system's current notifications with the known set and raises Added/Removed.</summary>
    private async Task SyncAsync(bool initial)
    {
        var listener = _listener;
        if (listener is null)
        {
            return;
        }

        await _syncLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false);
            var byId = new Dictionary<uint, UserNotification>();
            foreach (var n in current)
            {
                byId[n.Id] = n;
            }

            IReadOnlyList<uint> added, removed;
            lock (_known)
            {
                (added, removed) = NotificationDiff.Compute(_known.ToArray(), byId.Keys.ToArray());
                foreach (var id in added) _known.Add(id);
                foreach (var id in removed) _known.Remove(id);
            }

            foreach (var id in removed)
            {
                Removed?.Invoke(this, id);
            }

            var fresh = new List<IslandNotification>();
            foreach (var id in added)
            {
                if (await TryConvertAsync(byId[id]).ConfigureAwait(false) is { } converted)
                {
                    fresh.Add(converted);
                }
            }

            foreach (var n in fresh.OrderBy(n => n.Time))
            {
                Added?.Invoke(this, new NotificationAddedEventArgs(n, initial));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Notification sync failed.");
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private static readonly string OwnExe = Path.GetFileName(Environment.ProcessPath ?? "Dynotch.exe");

    internal static bool IsOwn(string appId, string appName) =>
        string.Equals(appName, "Dynotch", StringComparison.OrdinalIgnoreCase)
        || appId.EndsWith(OwnExe, StringComparison.OrdinalIgnoreCase);

    private async Task<IslandNotification?> TryConvertAsync(UserNotification un)
    {
        try
        {
            string appId, appName;
            try
            {
                appId = un.AppInfo?.AppUserModelId ?? string.Empty;
                appName = un.AppInfo?.DisplayInfo?.DisplayName ?? appId;
            }
            catch (Exception)
            {
                appId = string.Empty;
                appName = string.Empty;
            }

            // Dynotch's own notifications (finished timers, via the tray icon) must not come back as foreign ones.
            if (IsOwn(appId, appName))
            {
                return null;
            }

            var binding = un.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = binding?.GetTextElements()?.Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToArray() ?? [];
            var title = texts.Length > 0 ? texts[0] : null;
            var body = texts.Length > 1 ? string.Join(" ", texts.Skip(1)).Replace('\n', ' ') : null;

            return new IslandNotification(un.Id, appId, appName, title, body, un.CreationTime, await GetIconAsync(un, appId).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read a notification.");
            return null;
        }
    }

    /// <summary>App logos are cached per app (Win32 apps often expose none).</summary>
    private async Task<byte[]?> GetIconAsync(UserNotification un, string appId)
    {
        if (_icons.TryGetValue(appId, out var cached))
        {
            return cached;
        }

        byte[]? bytes = null;
        try
        {
            var reference = un.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(96, 96));
            using var stream = await reference.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (stream.Size is > 0 and <= MaxIconBytes)
            {
                var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
                var read = await stream.ReadAsync(buffer, (uint)stream.Size, Windows.Storage.Streams.InputStreamOptions.None).AsTask().ConfigureAwait(false);
                bytes = await IconTrimmer.TrimAsync(read.ToArray()).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // No logo available for this app.
        }

        _icons[appId] = bytes;
        return bytes;
    }

    private Task<T> RunOnUiAsync<T>(Func<Task<T>> action)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_ui.TryEnqueue(async () =>
            {
                try
                {
                    tcs.SetResult(await action());
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }))
        {
            tcs.SetException(new InvalidOperationException("UI dispatcher unavailable."));
        }

        return tcs.Task;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _syncLock.Dispose();
    }
}
