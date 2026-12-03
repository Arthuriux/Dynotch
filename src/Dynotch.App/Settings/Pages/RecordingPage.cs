using Dynotch.App.Platform.Recording;
using Dynotch.App.Recording;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Localization;
using Dynotch.Core.Recording;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Dynotch.App.Settings.Pages;

/// <summary>Screen recording (spec §14): what to record, audio, quality and where files go.</summary>
public sealed class RecordingPage : SettingsPageBase
{
    private readonly TextBlock _folder = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320, VerticalAlignment = VerticalAlignment.Center };

    public RecordingPage() : base("Section_Recording")
    {
        var r = Current.Recording;
        var controller = App.Services.GetRequiredService<RecordingController>();

        var shortcut = HotkeyBindings.Get(Current.Hotkeys, HotkeyAction.Recording);
        Paragraph(string.IsNullOrEmpty(shortcut) ? Loc.Get("Rec_Intro") : Loc.Format("Rec_IntroShortcut", shortcut));
        Add(ActionButton("Rec_OpenLibrary", controller.ShowLibrary));

        Header("Rec_HeaderCapture");
        Card("Rec_Target", Combo(new[]
        {
            (CaptureTarget.CurrentScreen, Loc.Get("Rec_TargetCurrent")),
            (CaptureTarget.Window, Loc.Get("Rec_TargetWindow")),
            (CaptureTarget.Region, Loc.Get("Rec_TargetRegion")),
        }, r.Target == CaptureTarget.Monitor ? CaptureTarget.CurrentScreen : r.Target, t => UpdateRec(x => x with { Target = t })), "Rec_Target_Desc");
        Card("Rec_Cursor", Toggle(r.ShowCursor, on => UpdateRec(x => x with { ShowCursor = on })));

        Header("Rec_HeaderAudio");
        Card("Rec_Audio", Combo(new[]
        {
            (CaptureAudio.System, Loc.Get("Rec_AudioSystem")),
            (CaptureAudio.Microphone, Loc.Get("Rec_AudioMic")),
            (CaptureAudio.Both, Loc.Get("Rec_AudioBoth")),
            (CaptureAudio.None, Loc.Get("Rec_AudioNone")),
        }, r.Audio, a => UpdateRec(x => x with { Audio = a })));
        var microphones = new List<(string Id, string Name)> { (string.Empty, Loc.Get("Rec_MicDefault")) };
        microphones.AddRange(AudioDevices.Microphones());
        if (!string.IsNullOrEmpty(r.MicrophoneId) && microphones.All(m => m.Id != r.MicrophoneId))
        {
            microphones.Add((r.MicrophoneId, Loc.Get("Rec_MicMissing")));
        }

        Card("Rec_Microphone", Combo(microphones.Select(m => (m.Id, m.Name)), r.MicrophoneId, id => UpdateRec(x => x with { MicrophoneId = id })), "Rec_Microphone_Desc");

        Header("Rec_HeaderVideo");
        Card("Rec_Fps", Combo(new[] { (30, "30 fps"), (60, "60 fps") }, r.FrameRate, f => UpdateRec(x => x with { FrameRate = f })), "Rec_Fps_Desc");
        Card("Rec_Quality", Combo(new[]
        {
            (RecordingQuality.Standard, Loc.Get("Rec_QualityStandard")),
            (RecordingQuality.High, Loc.Get("Rec_QualityHigh")),
            (RecordingQuality.Maximum, Loc.Get("Rec_QualityMax")),
        }, r.Quality, q => UpdateRec(x => x with { Quality = q })), "Rec_Quality_Desc");

        Header("Rec_HeaderFiles");
        var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folderRow.Children.Add(_folder);
        folderRow.Children.Add(ActionButton("Rec_ChangeFolder", () => _ = PickFolderAsync()));
        folderRow.Children.Add(ActionButton("Rec_ResetFolder", () =>
        {
            UpdateRec(x => x with { OutputFolder = string.Empty });
            ShowFolder();
        }));
        Card("Rec_Folder", folderRow);
        ShowFolder();
        Card("Rec_OpenAfter", Toggle(r.OpenLibraryAfterRecording, on => UpdateRec(x => x with { OpenLibraryAfterRecording = on })));

        Header("Rec_HeaderPrivacy");
        Paragraph(Loc.Get("Rec_PrivacyNote"));
    }

    private void ShowFolder()
    {
        var module = App.Services.GetRequiredService<RecordingModule>();
        _folder.Text = module.OutputFolder;
        ToolTipService.SetToolTip(_folder, module.OutputFolder);
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            picker.FileTypeFilter.Add("*");
            var window = XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id
                ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id)
                : 0;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                UpdateRec(x => x with { OutputFolder = folder.Path });
                ShowFolder();
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Pick recordings folder");
        }
    }

    private void UpdateRec(Func<RecordingSettings, RecordingSettings> change) =>
        Update(s => s with { Recording = change(s.Recording) });
}
