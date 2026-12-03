using Dynotch.Core.Discord;
using Dynotch.Core.Localization;
using Dynotch.Core.Music;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Discord voice controls (spec §33): the user's own Discord application, authorization and status.</summary>
public sealed class DiscordPage : SettingsPageBase
{
    private readonly DiscordModule _discord;
    private readonly InfoBar _status = new() { IsOpen = true, IsClosable = false, Margin = new Thickness(0, 0, 0, 8) };

    public DiscordPage() : base("Section_Discord")
    {
        _discord = App.Services.GetRequiredService<DiscordModule>();
        var secrets = App.Services.GetRequiredService<ISecretStore>();
        var d = Current.Discord;

        Paragraph(Loc.Get("Discord_Intro"));
        Add(_status);
        var enabled = Toggle(d.Enabled, on => UpdateDiscord(x => x with { Enabled = on }));
        Card("Discord_Enabled", enabled, "Discord_Enabled_Desc");

        Header("Discord_Step1");
        Paragraph(Loc.Get("Discord_Step1_Desc"));
        Add(new HyperlinkButton { Content = Loc.Get("Discord_OpenPortal"), NavigateUri = new Uri("https://discord.com/developers/applications") });
        var clientId = new TextBox { Text = d.ClientId, Width = 260, PlaceholderText = "123456789012345678" };
        clientId.LostFocus += (_, _) => UpdateDiscord(x => x with { ClientId = clientId.Text });
        Card("Discord_ClientId", clientId);
        var secret = new PasswordBox { Width = 260, Password = secrets.Get(DiscordModule.SecretSecret) ?? string.Empty };
        void SaveSecret()
        {
            try
            {
                secrets.Set(DiscordModule.SecretSecret, secret.Password);
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, "Save Discord secret");
            }
        }

        secret.LostFocus += (_, _) => SaveSecret();
        Card("Discord_Secret", secret, "Discord_Secret_Desc");
        var redirect = new TextBox { Text = d.RedirectUri, Width = 260 };
        redirect.LostFocus += (_, _) => UpdateDiscord(x => x with { RedirectUri = redirect.Text });
        Card("Discord_Redirect", redirect, "Discord_Redirect_Desc");

        Header("Discord_Step2");
        Paragraph(Loc.Get("Discord_Step2_Desc"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(ActionButton("Discord_Connect", () =>
        {
            // Pressing "Connect" means the user wants the feature: save what is typed (LostFocus may not have fired yet)
            // and switch it on, instead of silently doing nothing while it is off.
            SaveSecret();
            UpdateDiscord(x => x with { ClientId = clientId.Text, RedirectUri = redirect.Text, Enabled = true });
            enabled.IsOn = true;
            _ = _discord.ConnectAsync(interactive: true);
            ShowStatus();
        }));
        row.Children.Add(ActionButton("Discord_SignOut", () => _ = _discord.SignOutAsync()));
        Add(row);

        Header("Discord_Limits");
        Paragraph(Loc.Get("Discord_Limits_Desc"));

        ShowStatus();
        _discord.Changed += OnChanged;
        Unloaded += (_, _) => _discord.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowStatus);

    private void ShowStatus()
    {
        var (severity, key) = _discord.Status switch
        {
            DiscordStatus.Disabled => (InfoBarSeverity.Informational, "Discord_StatusDisabled"),
            DiscordStatus.NotConfigured => (InfoBarSeverity.Warning, "Discord_StatusNotConfigured"),
            DiscordStatus.DiscordNotRunning => (InfoBarSeverity.Warning, "Discord_StatusNotRunning"),
            DiscordStatus.NeedsAuthorization => (InfoBarSeverity.Informational, "Discord_StatusNeedsAuth"),
            DiscordStatus.Authorizing => (InfoBarSeverity.Informational, "Discord_StatusAuthorizing"),
            DiscordStatus.Ready => (InfoBarSeverity.Success, "Discord_StatusReady"),
            DiscordStatus.InVoice => (InfoBarSeverity.Success, "Discord_StatusInVoice"),
            _ => (InfoBarSeverity.Error, "Discord_StatusError"),
        };
        _status.Severity = severity;
        _status.Message = _discord.Status == DiscordStatus.Error && _discord.LastError is { } error
            ? Loc.Format(key, error)
            : Loc.Get(key);
    }

    private void UpdateDiscord(Func<DiscordSettings, DiscordSettings> change) => Update(s => s with { Discord = change(s.Discord) });
}
