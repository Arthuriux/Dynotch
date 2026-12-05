using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Core.Transfer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Dynotch.App.Settings.Pages;

/// <summary>Phone ↔ PC transfers (spec §32): session lifetime, size limit, port and folder.</summary>
public sealed class PhonePage : SettingsPageBase
{
    private readonly InfoBar _status = new() { IsOpen = true, IsClosable = false, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _statusTimer;
    private readonly TextBlock _folder = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320, VerticalAlignment = VerticalAlignment.Center };

    public PhonePage() : base("Section_Phone")
    {
        var t = Current.Transfer;
        Paragraph(Loc.Get("Transfer_Intro"));
        Add(_status);
        Add(ActionButton("Transfer_Start", () => App.Current.ShowTransfer()));

        // Live "which phone is connected": the session raises Changed when a phone arrives; leaving is noticed by
        // the timer (only while this page is open).
        var module = App.Services.GetRequiredService<PhoneTransferModule>();
        _statusTimer = DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(3);
        _statusTimer.Tick += (_, _) => ShowStatus();
        TransferSession? watched = null;
        void Watch()
        {
            if (watched is not null)
            {
                watched.Changed -= OnSessionChanged;
            }

            watched = module.Session;
            if (watched is not null)
            {
                watched.Changed += OnSessionChanged;
            }

            ShowStatus();
        }

        void OnModuleChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Watch);
        module.SessionChanged += OnModuleChanged;
        Loaded += (_, _) => _statusTimer.Start();
        Unloaded += (_, _) =>
        {
            _statusTimer.Stop();
            module.SessionChanged -= OnModuleChanged;
            if (watched is not null)
            {
                watched.Changed -= OnSessionChanged;
            }
        };
        Watch();

        Header("Transfer_HeaderSession");
        Card("Transfer_Lifetime", Combo(new[] { 5, 10, 15, 30, 60 }.Select(m => (m, Loc.Format("Transfer_Minutes", m))), t.LifetimeMinutes,
            m => UpdateTransfer(x => x with { LifetimeMinutes = m })), "Transfer_Lifetime_Desc");
        Card("Transfer_MaxSize", Combo(new[] { 100, 500, 2048, 4096, 10240 }.Select(mb => (mb, ByteSize.Format((long)mb * 1024 * 1024))), t.MaxSizeMB,
            mb => UpdateTransfer(x => x with { MaxSizeMB = mb })));
        var port = Number(0, 65535, 1, t.Port, v => UpdateTransfer(x => x with { Port = (int)v }));
        Card("Transfer_Port", port, "Transfer_Port_Desc");

        Header("Transfer_HeaderFiles");
        var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folderRow.Children.Add(_folder);
        folderRow.Children.Add(ActionButton("Rec_ChangeFolder", () => _ = PickFolderAsync()));
        folderRow.Children.Add(ActionButton("Rec_ResetFolder", () =>
        {
            UpdateTransfer(x => x with { SaveFolder = string.Empty });
            ShowFolder();
        }));
        Card("Transfer_Folder", folderRow);
        ShowFolder();
        Card("Transfer_AddToTray", Toggle(t.AddToTray, on => UpdateTransfer(x => x with { AddToTray = on })));

        Header("Rec_HeaderPrivacy");
        Paragraph(Loc.Get("Transfer_PrivacyNote"));
    }

    private void OnSessionChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowStatus);

    private void ShowStatus()
    {
        var (link, text) = Dynotch.App.Transfer.PhoneStatus.Describe(App.Services.GetRequiredService<PhoneTransferModule>().Session);
        _status.Severity = link switch
        {
            Dynotch.App.Transfer.PhoneLink.Connected => InfoBarSeverity.Success,
            Dynotch.App.Transfer.PhoneLink.Left => InfoBarSeverity.Warning,
            _ => InfoBarSeverity.Informational,
        };
        _status.Message = text;
    }

    private void ShowFolder()
    {
        var folder = App.Services.GetRequiredService<PhoneTransferModule>().SaveFolder;
        _folder.Text = folder;
        ToolTipService.SetToolTip(_folder, folder);
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");
            var window = XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                UpdateTransfer(x => x with { SaveFolder = folder.Path });
                ShowFolder();
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Pick transfer folder");
        }
    }

    private void UpdateTransfer(Func<TransferSettings, TransferSettings> change) =>
        Update(s => s with { Transfer = change(s.Transfer) });
}
