using Dynotch.Core.Discord;
using Dynotch.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Island;

/// <summary>Discord voice call in the island (spec §33): channel, members (speaking highlighted), mute, deafen, leave.</summary>
public sealed partial class IslandWindow
{
    private DiscordModule? _discord;

    private void InitializeDiscord(DiscordModule discord)
    {
        _discord = discord;
        SetButton(DiscordLeave, "Discord_Leave");
    }

    private void RefreshDiscord()
    {
        var voice = (_states.Current?.Payload as DiscordVoicePayload)?.Voice;
        ExpandedDiscord.Visibility = voice is null ? Visibility.Collapsed : Visibility.Visible;
        if (voice is null)
        {
            return;
        }

        DiscordChannel.Text = voice.ChannelName;
        DiscordGuild.Text = voice.GuildName is null
            ? Loc.Format("Discord_Members", voice.Members.Count)
            : $"{voice.GuildName} · {Loc.Format("Discord_Members", voice.Members.Count)}";
        DiscordGlyph.Text = voice.SelfDeaf ? "" : voice.SelfMute ? "" : "";

        DiscordMembers.Children.Clear();
        foreach (var m in voice.Members.Take(5))
        {
            DiscordMembers.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1, 6, 1),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(m.Speaking ? Color.FromArgb(255, 67, 181, 129) : Color.FromArgb(0, 0, 0, 0)),
                Background = (Brush)Root.Resources["IslandButtonBrush"],
                Child = new TextBlock
                {
                    Text = (m.Deafened || m.Muted ? "🔇 " : string.Empty) + m.Name, // muted speaker
                    FontSize = 10.5,
                    MaxWidth = 70,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)Root.Resources["IslandPrimaryText"],
                },
            });
        }

        if (voice.Members.Count > 5)
        {
            DiscordMembers.Children.Add(new TextBlock
            {
                Text = $"+{voice.Members.Count - 5}",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
        }

        DiscordMute.Opacity = voice.SelfMute ? 1 : 0.6;
        SetButton(DiscordMute, voice.SelfMute ? "Discord_Unmute" : "Discord_Mute");
        DiscordDeaf.Opacity = voice.SelfDeaf ? 1 : 0.6;
        SetButton(DiscordDeaf, voice.SelfDeaf ? "Discord_Undeafen" : "Discord_Deafen");
    }

    private void OnDiscordMute(object sender, RoutedEventArgs e) => _ = _discord?.ToggleMuteAsync();

    private void OnDiscordDeaf(object sender, RoutedEventArgs e) => _ = _discord?.ToggleDeafAsync();

    private void OnDiscordLeave(object sender, RoutedEventArgs e) => _ = _discord?.LeaveAsync();
}
