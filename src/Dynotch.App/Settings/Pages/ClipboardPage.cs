using Dynotch.Core.Clipboard;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

public sealed class ClipboardPage : SettingsPageBase
{
    private static readonly int[] Presets = [50, 100, 250, 500];

    public ClipboardPage() : base("Section_Clipboard")
    {
        var c = Current.Clipboard;

        Header("Clip_Header");
        Card("Clip_Enabled", Toggle(c.Enabled, on => UpdateClipboard(s => s with { Enabled = on })), "Clip_Enabled_Desc");
        Card("Clip_Peek", Toggle(c.PeekOnCopy, on => UpdateClipboard(s => s with { PeekOnCopy = on })));
        Card("Clip_Images", Toggle(c.CaptureImages, on => UpdateClipboard(s => s with { CaptureImages = on })));
        Card("Clip_Files", Toggle(c.CaptureFiles, on => UpdateClipboard(s => s with { CaptureFiles = on })));

        // Limit: presets or a custom value.
        var custom = Number(ClipboardSettings.MinLimit, ClipboardSettings.MaxLimit, 10, c.Limit,
            v => UpdateClipboard(s => s with { Limit = (int)v }));
        var isPreset = Presets.Contains(c.Limit);
        var options = Presets.Select(p => (p, p.ToString(System.Globalization.CultureInfo.CurrentCulture))).ToList();
        options.Add((-1, Loc.Get("Clip_LimitCustom")));
        Card("Clip_Limit", Combo(options, isPreset ? c.Limit : -1, v =>
        {
            CustomCard!.Visibility = v == -1 ? Visibility.Visible : Visibility.Collapsed;
            if (v > 0)
            {
                UpdateClipboard(s => s with { Limit = v });
            }
        }));
        CustomCard = Card("Clip_LimitCustomValue", custom);
        CustomCard.Visibility = isPreset ? Visibility.Collapsed : Visibility.Visible;

        Header("Clip_Data");
        Card("Clip_Keep", Toggle(c.KeepHistory, on => UpdateClipboard(s => s with { KeepHistory = on })), "Clip_Keep_Desc");
        Add(ActionButton("Clip_ClearHistory", () => _ = ConfirmClearAsync()));
    }

    private Border? CustomCard { get; set; }

    private void UpdateClipboard(Func<ClipboardSettings, ClipboardSettings> change) =>
        Update(s => s with { Clipboard = change(s.Clipboard) });

    private async Task ConfirmClearAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("Clip_ClearHistory"),
            Content = Loc.Get("Clip_ClearConfirm"),
            PrimaryButtonText = Loc.Get("Common_Ok"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.Services.GetRequiredService<ClipboardModule>().Clear();
        }
    }
}
