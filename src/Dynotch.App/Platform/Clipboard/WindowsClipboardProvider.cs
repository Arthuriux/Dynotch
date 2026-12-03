using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.Core.Abstractions;
using Dynotch.Core.Clipboard;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using WinClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace Dynotch.App.Platform.Clipboard;

/// <summary>
/// <see cref="IClipboardProvider"/> for Windows: <c>AddClipboardFormatListener</c> delivers WM_CLIPBOARDUPDATE to the
/// island window (event driven, no polling); content is read with the WinRT clipboard API on the UI thread.
/// </summary>
internal sealed class WindowsClipboardProvider : IClipboardProvider
{
    /// <summary>Apps often write the clipboard several times in a row; wait for it to settle.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(180);
    private const long MaxImagePixels = 40_000_000;

    private readonly ILogger _logger;
    private readonly DispatcherQueue _ui;
    private DispatcherQueueTimer? _settleTimer;
    private nint _hwnd;
    private WindowSubclass? _subclass;
    private bool _listening;

    public WindowsClipboardProvider(ILogger<WindowsClipboardProvider> logger, DispatcherQueue ui)
    {
        _logger = logger;
        _ui = ui;
    }

    public event EventHandler<ClipboardCapture>? Captured;

    /// <summary>Connects the provider to the window that receives clipboard notifications (the island).</summary>
    public void Attach(nint hwnd, WindowSubclass subclass)
    {
        _hwnd = hwnd;
        _subclass = subclass;
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => OnUiAsync(() =>
    {
        if (_listening || _subclass is null)
        {
            return;
        }

        _settleTimer ??= CreateSettleTimer();
        _subclass.MessageReceived += OnMessage;
        if (!Native.AddClipboardFormatListener(_hwnd))
        {
            _subclass.MessageReceived -= OnMessage;
            throw new InvalidOperationException("AddClipboardFormatListener failed.");
        }

        _listening = true;
    });

    public Task StopAsync(CancellationToken cancellationToken = default) => OnUiAsync(() =>
    {
        if (!_listening)
        {
            return;
        }

        _settleTimer?.Stop();
        Native.RemoveClipboardFormatListener(_hwnd);
        if (_subclass is not null)
        {
            _subclass.MessageReceived -= OnMessage;
        }

        _listening = false;
    });

    private DispatcherQueueTimer CreateSettleTimer()
    {
        var timer = _ui.CreateTimer();
        timer.Interval = Settle;
        timer.IsRepeating = false;
        timer.Tick += async (_, _) =>
        {
            try
            {
                if (await ReadAsync() is { } capture)
                {
                    Captured?.Invoke(this, capture);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Clipboard read failed.");
            }
        };
        return timer;
    }

    private void OnMessage(object? sender, WindowMessageEventArgs e)
    {
        if (e.Message == Native.WM_CLIPBOARDUPDATE)
        {
            _settleTimer?.Stop();
            _settleTimer?.Start();
        }
    }

    /// <summary>Reads the clipboard (UI thread). Returns null for sensitive, empty or unsupported content.</summary>
    private async Task<ClipboardCapture?> ReadAsync()
    {
        if (ClipboardPrivacy.IsSensitive(_hwnd))
        {
            _logger.LogDebug("Clipboard content marked as sensitive was skipped.");
            return null;
        }

        var view = WinClipboard.GetContent();
        if (view.Contains(StandardDataFormats.StorageItems))
        {
            var items = await view.GetStorageItemsAsync();
            var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
            return paths.Length == 0 ? null : new ClipboardCapture(ClipboardItemKind.Files, null, paths, null, 0, 0);
        }

        if (view.Contains(StandardDataFormats.Bitmap))
        {
            return await ReadImageAsync(view);
        }

        if (view.Contains(StandardDataFormats.Text))
        {
            var text = await view.GetTextAsync();
            return new ClipboardCapture(ClipboardItemKind.Text, text, null, null, 0, 0);
        }

        if (view.Contains(StandardDataFormats.WebLink))
        {
            var uri = await view.GetWebLinkAsync();
            return new ClipboardCapture(ClipboardItemKind.Text, uri?.AbsoluteUri, null, null, 0, 0);
        }

        return null;
    }

    /// <summary>Normalizes any clipboard bitmap (DIB, PNG…) to PNG.</summary>
    private async Task<ClipboardCapture?> ReadImageAsync(DataPackageView view)
    {
        var reference = await view.GetBitmapAsync();
        using var source = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(source);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > MaxImagePixels)
        {
            return null;
        }

        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var buffer = new Windows.Storage.Streams.Buffer((uint)output.Size);
        output.Seek(0);
        var read = await output.ReadAsync(buffer, (uint)output.Size, InputStreamOptions.None);
        return new ClipboardCapture(ClipboardItemKind.Image, null, null, read.ToArray(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }

    public Task<bool> SetAsync(ClipboardEntry entry, CancellationToken cancellationToken = default) => OnUiAsync(async () =>
    {
        var package = await BuildPackageAsync(entry);
        if (package is null)
        {
            return false;
        }

        WinClipboard.SetContent(package);
        WinClipboard.Flush(); // keep the data available after Dynotch exits
        return true;
    });

    /// <summary>Builds a data package for an entry (also used for drag and drop). Null when its files are gone.</summary>
    internal static async Task<DataPackage?> BuildPackageAsync(ClipboardEntry entry)
    {
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        switch (entry.Kind)
        {
            case ClipboardItemKind.Text:
                package.SetText(entry.Text ?? string.Empty);
                break;
            case ClipboardItemKind.Link:
                package.SetText(entry.Text ?? string.Empty);
                if (Uri.TryCreate(entry.Text?.Trim(), UriKind.Absolute, out var uri))
                {
                    package.SetWebLink(uri);
                }

                break;
            case ClipboardItemKind.Image:
                if (entry.ImagePath is null || !File.Exists(entry.ImagePath))
                {
                    return null;
                }

                var imageFile = await StorageFile.GetFileFromPathAsync(entry.ImagePath);
                package.SetBitmap(RandomAccessStreamReference.CreateFromFile(imageFile));
                package.SetStorageItems([imageFile]);
                break;
            case ClipboardItemKind.Files:
                var items = new List<IStorageItem>();
                foreach (var path in entry.FilePaths ?? [])
                {
                    if (File.Exists(path))
                    {
                        items.Add(await StorageFile.GetFileFromPathAsync(path));
                    }
                    else if (Directory.Exists(path))
                    {
                        items.Add(await StorageFolder.GetFolderFromPathAsync(path));
                    }
                }

                if (items.Count == 0)
                {
                    return null;
                }

                package.SetStorageItems(items);
                break;
        }

        return package;
    }

    private Task OnUiAsync(Action action) => OnUiAsync(() =>
    {
        action();
        return Task.FromResult(true);
    });

    private Task<T> OnUiAsync<T>(Func<Task<T>> action)
    {
        if (_ui.HasThreadAccess)
        {
            return action();
        }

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
        try
        {
            await StopAsync();
        }
        catch (Exception)
        {
        }
    }
}
