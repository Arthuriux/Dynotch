using Dynotch.App.Platform.Notifications;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Notifications;

namespace Dynotch.App.Island;

/// <summary>
/// A test notification for the island (Configuración → Notificaciones and Avanzado): shown exactly like a real one,
/// with the Dynotch icon, so the text size and icon options can be checked. It never reaches the notification list,
/// Windows or the history.
/// </summary>
internal static class NotificationPreview
{
    private const string GroupKey = "dynotch.preview";
    private static byte[]? s_icon;

    public static async void Post(IslandStateMachine states)
    {
        try
        {
            s_icon ??= await LoadIconAsync();
            var notification = new IslandNotification(
                0, GroupKey, "Dynotch", Loc.Get("SimText_NotificationTitle"), Loc.Get("SimText_NotificationBody"), DateTimeOffset.Now, s_icon);
            states.Post(new IslandActivity
            {
                Id = "sim.notification",
                Kind = IslandActivityKind.Notification,
                Priority = IslandPriority.High,
                Duration = TimeSpan.FromSeconds(6),
                RequestsPeek = true,
                Title = notification.Title,
                Subtitle = notification.Body,
                Payload = new NotificationGroup(GroupKey, [notification]),
            });
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Test notification");
        }
    }

    private static async Task<byte[]?> LoadIconAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Dynotch.ico");
        return File.Exists(path) ? await IconTrimmer.TrimAsync(await File.ReadAllBytesAsync(path)) : null;
    }
}
