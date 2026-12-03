namespace Dynotch.Core.Notifications;

/// <summary>A user notification as shown by the island.</summary>
/// <param name="Id">System id (unique while the notification exists).</param>
/// <param name="AppId">App user model id of the sender (used to open/mute the app).</param>
/// <param name="AppName">Display name of the sender.</param>
/// <param name="Title">First text line (often the contact or chat name).</param>
/// <param name="Body">Remaining text.</param>
/// <param name="AppIcon">Encoded app logo, when Windows exposes one.</param>
public sealed record IslandNotification(
    uint Id,
    string AppId,
    string AppName,
    string? Title,
    string? Body,
    DateTimeOffset Time,
    byte[]? AppIcon)
{
    /// <summary>Messages from the same app and the same conversation/title are grouped.</summary>
    public string GroupKey => string.Join('\u001F', AppId, Title?.Trim() ?? string.Empty);
}

/// <summary>Notifications of one app + conversation, oldest first.</summary>
public sealed record NotificationGroup(string Key, IReadOnlyList<IslandNotification> Items)
{
    public IslandNotification Latest => Items[^1];
    public int Count => Items.Count;
    public string AppId => Latest.AppId;
    public string AppName => Latest.AppName;
    public string? Title => Latest.Title;
    public byte[]? AppIcon => Items.LastOrDefault(i => i.AppIcon is not null)?.AppIcon;
    public DateTimeOffset Time => Latest.Time;
}
