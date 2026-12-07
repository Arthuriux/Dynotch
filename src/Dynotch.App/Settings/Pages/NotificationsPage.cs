using Dynotch.Core.Abstractions;
using Dynotch.Core.Localization;
using Dynotch.Core.Media;
using Dynotch.Core.Notifications;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

public sealed class NotificationsPage : SettingsPageBase
{
    public NotificationsPage() : base("Section_Notifications")
    {
        var module = App.Services.GetRequiredService<NotificationModule>();
        var provider = App.Services.GetRequiredService<INotificationProvider>();
        var n = Current.Notifications;

        Header("Notif_Header");
        Card("Notif_Enabled", Toggle(n.Enabled, on => Update(s => s with { Notifications = s.Notifications with { Enabled = on } })), "Notif_Enabled_Desc");
        Card("Notif_ShowPreview", Toggle(n.ShowPreview, on => Update(s => s with { Notifications = s.Notifications with { ShowPreview = on } })), "Notif_ShowPreview_Desc");
        Card("Notif_Peek", Toggle(n.PeekOnArrival, on => Update(s => s with { Notifications = s.Notifications with { PeekOnArrival = on } })));
        Card("Notif_TextSize", Combo(
            Enum.GetValues<NotificationTextSize>().Select(v => (v, Loc.Get($"Notif_TextSize_{v}"))),
            n.TextSize,
            v => Update(s => s with { Notifications = s.Notifications with { TextSize = v } })), "Notif_TextSize_Desc");
        Card("Notif_IconSize", Combo(
            Enum.GetValues<NotificationIconSize>().Select(v => (v, Loc.Get($"Notif_IconSize_{v}"))),
            n.IconSize,
            v => Update(s => s with { Notifications = s.Notifications with { IconSize = v } })));
        Card("Notif_IconBackground", Combo(
            Enum.GetValues<NotificationIconBackground>().Select(v => (v, Loc.Get($"Notif_IconBackground_{v}"))),
            n.IconBackground,
            v => Update(s => s with { Notifications = s.Notifications with { IconBackground = v } })), "Notif_IconBackground_Desc");
        Card("Notif_FitToMessage", Toggle(n.FitToMessage, on => Update(s => s with { Notifications = s.Notifications with { FitToMessage = on } })), "Notif_FitToMessage_Desc");
        Card("Notif_EarlierMessages", Combo(
            Enumerable.Range(0, 4).Select(v => (v, v == 0 ? Loc.Get("Notif_EarlierMessages_None") : Loc.Format("Notif_EarlierMessages_Count", v))),
            n.EarlierMessages,
            v => Update(s => s with { Notifications = s.Notifications with { EarlierMessages = v } })), "Notif_EarlierMessages_Desc");
        Card("Notif_ShowActions", Toggle(n.ShowActions, on => Update(s => s with { Notifications = s.Notifications with { ShowActions = on } })), "Notif_ShowActions_Desc");
        var states = App.Services.GetRequiredService<Dynotch.Core.Islands.IslandStateMachine>();
        Card("Notif_Test", ActionButton("Notif_TestButton", () => Island.NotificationPreview.Post(states)), "Notif_Test_Desc");

        if (n.Enabled)
        {
            var status = new InfoBar { IsOpen = true, IsClosable = false, Margin = new Thickness(0, 8, 0, 0) };
            if (module.Access is NotificationAccess.Denied or NotificationAccess.Unavailable)
            {
                status.Severity = InfoBarSeverity.Warning;
                status.Message = Loc.Get("Notif_AccessDenied");
            }
            else
            {
                status.Severity = InfoBarSeverity.Informational;
                status.Message = Loc.Get(provider.IsRealTime ? "Notif_RealTime" : "Notif_Polling");
            }

            Add(status);
        }

        Header("Notif_Apps");
        Paragraph(Loc.Get("Notif_Apps_Desc"));

        // Apps seen this session plus muted ones (which no longer appear in the center).
        var apps = new Dictionary<string, string>(module.Center.Apps, StringComparer.OrdinalIgnoreCase);
        foreach (var muted in n.MutedApps)
        {
            apps.TryAdd(muted, MediaAppNames.Friendly(muted));
        }

        if (apps.Count == 0)
        {
            Paragraph(Loc.Get("Notif_NoApps"));
            return;
        }

        foreach (var (appId, name) in apps.OrderBy(a => a.Value, StringComparer.CurrentCultureIgnoreCase))
        {
            var toggle = Toggle(!n.IsMuted(appId), on =>
            {
                if (on)
                {
                    module.Unmute(appId);
                }
                else
                {
                    module.Mute(appId);
                }
            });
            AddAppCard(name, toggle);
        }
    }

    private void AddAppCard(string name, FrameworkElement toggle)
    {
        var grid = new Grid { MinHeight = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(toggle, 1);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(toggle);
        Add(new Border
        {
            Child = grid,
            Padding = new Thickness(16, 4, 16, 4),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = SettingsWindow.ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
        });
    }
}
