using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.App.Platform;
using Dynotch.Core.Localization;
using Dynotch.Core.Transfer;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;
using ZXing;

namespace Dynotch.App.Transfer;

/// <summary>
/// Phone ↔ PC session window: QR code + 6-digit code, expiry, files offered to the phone, confirmation of incoming
/// files and the list of transfers. Closing the window ends the session.
/// </summary>
internal sealed class TransferWindow : Window
{
    private readonly PhoneTransferModule _module;
    private readonly TransferSession _session;
    private readonly Grid _root = new();
    private readonly TextBlock _expires = new();
    private readonly StackPanel _offered = new() { Spacing = 4 };
    private readonly StackPanel _records = new() { Spacing = 4 };
    private readonly DispatcherQueueTimer _clock;
    private readonly TextBlock _device = new();
    private readonly SemaphoreSlim _dialogs = new(1, 1);

    public TransferWindow(PhoneTransferModule module, TransferSession session)
    {
        _module = module;
        _session = session;
        Title = Loc.Get("Transfer_Title");
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else
        {
            _root.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Dynotch.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        var scale = Native.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(820 * scale), (int)(640 * scale)));

        var columns = new Grid { ColumnSpacing = 28, Padding = new Thickness(28, 22, 28, 22) };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: QR, code, expiry.
        var left = new StackPanel { Spacing = 10, Width = 280 };
        left.Children.Add(new TextBlock { Text = Loc.Get("Transfer_Title"), Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] });
        left.Children.Add(new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Child = new Image { Source = QrImage(session.Url!.AbsoluteUri), Width = 240, Height = 240, Stretch = Stretch.Uniform },
        });
        left.Children.Add(Caption(Loc.Get("Transfer_ScanHint")));
        var code = new TextBlock
        {
            Text = Loc.Format("Transfer_CodeLine", session.Code[..3] + " " + session.Code[3..]),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            IsTextSelectionEnabled = true,
        };
        left.Children.Add(code);
        left.Children.Add(new TextBlock { Text = Loc.Format("Transfer_CodeUrl", session.CodeUrl!.AbsoluteUri), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 12 });
        _expires.Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        left.Children.Add(_expires);
        _device.Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        _device.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(_device, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        left.Children.Add(_device);
        var close = new Button { Content = Loc.Get("Transfer_Close"), HorizontalAlignment = HorizontalAlignment.Stretch };
        close.Click += (_, _) => Close();
        left.Children.Add(close);
        columns.Children.Add(left);

        // Right: send to phone + history.
        var right = new StackPanel { Spacing = 10 };
        right.Children.Add(Header("Transfer_ToPhone"));
        right.Children.Add(Caption(Loc.Get("Transfer_ToPhoneHint")));
        var pick = new Button { Content = Loc.Get("Transfer_PickFiles") };
        pick.Click += async (_, _) => await PickFilesAsync();
        right.Children.Add(pick);
        right.Children.Add(_offered);
        right.Children.Add(Header("Transfer_FromPhone"));
        right.Children.Add(Caption(Loc.Format("Transfer_FromPhoneHint", ByteSize.Format(session.MaxBytes), session.DestinationFolder)));
        var openFolder = new Button { Content = Loc.Get("Transfer_OpenFolder") };
        openFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(session.DestinationFolder);
            FileOpener.Open(session.DestinationFolder);
        };
        right.Children.Add(openFolder);
        right.Children.Add(_records);
        right.Children.Add(Caption(Loc.Get("Transfer_FirewallNote")));
        var scroll = new ScrollViewer { Content = right };
        Grid.SetColumn(scroll, 1);
        columns.Children.Add(scroll);
        _root.Children.Add(columns);
        Content = _root;

        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        _session.Changed += OnSessionChanged;
        _module.Confirm = ConfirmAsync;
        Closed += (_, _) =>
        {
            _clock.Stop();
            _session.Changed -= OnSessionChanged;
            _module.Confirm = null;
            _ = _module.CloseSessionAsync();
        };
        Tick();
        Refresh();
    }

    private static TextBlock Header(string key) => new()
    {
        Text = Loc.Get(key),
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        Margin = new Thickness(0, 8, 0, 0),
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    /// <summary>QR code (ZXing matrix → bitmap with 4 px per module).</summary>
    private static WriteableBitmap QrImage(string text)
    {
        var writer = new BarcodeWriterGeneric { Format = BarcodeFormat.QR_CODE, Options = { Width = 1, Height = 1, Margin = 1 } };
        var matrix = writer.Encode(text);
        const int px = 6;
        var size = matrix.Width * px;
        var bitmap = new WriteableBitmap(size, size);
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var v = matrix[x / px, y / px] ? (byte)0 : (byte)255;
                var o = ((y * size) + x) * 4;
                pixels[o] = pixels[o + 1] = pixels[o + 2] = v;
                pixels[o + 3] = 255;
            }
        }

        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels, 0, pixels.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    private void Tick()
    {
        var remaining = _session.Remaining;
        _expires.Text = _session.IsActive
            ? Loc.Format("Transfer_ExpiresIn", Dynotch.Core.Islands.DurationFormatter.Format(remaining))
            : Loc.Get("Transfer_Expired");
        // Feedback: which phone is on the page right now.
        var (link, text) = PhoneStatus.Describe(_session);
        _device.Text = (link == PhoneLink.Connected ? "● " : "○ ") + text;
        if (!_session.IsActive)
        {
            _clock.Stop();
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _offered.Children.Clear();
        foreach (var file in _session.Offered)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = $"{file.Name} · {ByteSize.Format(file.SizeBytes)}", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var remove = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(8, 4, 8, 4) };
            AutomationProperties.SetName(remove, Loc.Get("Transfer_StopSharing"));
            ToolTipService.SetToolTip(remove, Loc.Get("Transfer_StopSharing"));
            remove.Click += (_, _) => _session.RemoveOffer(file.Id);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            _offered.Children.Add(row);
        }

        _records.Children.Clear();
        foreach (var record in _session.Records.Take(20))
        {
            var glyph = record.Direction == TransferDirection.Received ? "" : "";
            var text = $"{record.Name} · {ByteSize.Format(record.SizeBytes)} · {record.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}";
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
            row.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis });
            if (record.SavedPath is { } path)
            {
                var show = new HyperlinkButton { Content = Loc.Get("Rec_ShowInFolder"), Padding = new Thickness(4, 0, 4, 0) };
                show.Click += (_, _) => FileOpener.Reveal(path);
                row.Children.Add(show);
            }

            _records.Children.Add(row);
        }
    }

    private async Task PickFilesAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            foreach (var file in files)
            {
                var info = new FileInfo(file.Path);
                if (info.Exists)
                {
                    _session.Offer(info.FullName, info.Name, info.Length);
                }
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Pick files for phone");
        }
    }

    /// <summary>Asks before receiving (spec §32). Runs on the UI thread; times out with the server.</summary>
    private Task<bool> ConfirmAsync(IncomingFile file, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherQueue.TryEnqueue(async () =>
        {
            await _dialogs.WaitAsync();
            try
            {
                if (cancellationToken.IsCancellationRequested || !_session.IsActive)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                Activate();
                WindowActivation.BringToFront(WindowNative.GetWindowHandle(this));
                var dialog = new ContentDialog
                {
                    XamlRoot = _root.XamlRoot,
                    Title = Loc.Get("Transfer_ConfirmTitle"),
                    Content = Loc.Format("Transfer_ConfirmBody", file.FileName, ByteSize.Format(file.SizeBytes), file.FromAddress),
                    PrimaryButtonText = Loc.Get("Transfer_Accept"),
                    CloseButtonText = Loc.Get("Transfer_Reject"),
                    DefaultButton = ContentDialogButton.Close,
                };
                using var registration = cancellationToken.Register(() => DispatcherQueue.TryEnqueue(dialog.Hide));
                var result = await dialog.ShowAsync();
                tcs.TrySetResult(result == ContentDialogResult.Primary && !cancellationToken.IsCancellationRequested);
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, "Confirm incoming file");
                tcs.TrySetResult(false);
            }
            finally
            {
                _dialogs.Release();
            }
        });
        return tcs.Task;
    }
}
