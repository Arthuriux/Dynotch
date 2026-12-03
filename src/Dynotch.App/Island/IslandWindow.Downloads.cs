using Dynotch.App.Platform;
using Dynotch.Core.Browser;
using Microsoft.UI.Xaml;

namespace Dynotch.App.Island;

/// <summary>Browser download shown by the island (spec §31): progress, speed, time left and actions.</summary>
public sealed partial class IslandWindow
{
    private BrowserDownloadsModule? _downloads;

    private void InitializeDownloads(BrowserDownloadsModule downloads)
    {
        _downloads = downloads;
        SetButton(DownloadCancel, "Download_Cancel");
        SetButton(DownloadOpen, "Download_Open");
        SetButton(DownloadFolder, "Rec_ShowInFolder");
    }

    private BrowserDownload? CurrentDownload() =>
        _states.Current?.Payload is DownloadPayload p ? _downloads?.Find(p.Download.Key) ?? p.Download : null;

    private void RefreshDownload()
    {
        var d = CurrentDownload();
        ExpandedDownload.Visibility = d is null ? Visibility.Collapsed : Visibility.Visible;
        if (d is null)
        {
            return;
        }

        var done = d.State == DownloadState.Completed;
        var paused = d.State == DownloadState.Paused;
        DownloadTitle.Text = d.FileName;
        DownloadDetail.Text = done
            ? $"{Dynotch.Core.Localization.Loc.Get("Download_Completed")} · {d.Browser}"
            : $"{BrowserDownloadsModule.Describe(d)} · {d.Browser}";
        DownloadProgress.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        DownloadProgress.IsIndeterminate = !done && d.TotalBytes <= 0;
        DownloadProgress.Value = d.Progress;
        DownloadGlyph.Text = done ? "" : paused ? "" : "";

        DownloadPause.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        DownloadPause.Content = paused ? "" : "";
        DownloadPause.IsEnabled = !paused || d.CanResume;
        SetButton(DownloadPause, paused ? "Rec_Resume" : "Rec_Pause");
        DownloadCancel.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        var hasFile = done && d.Path is not null;
        DownloadOpen.Visibility = hasFile ? Visibility.Visible : Visibility.Collapsed;
        DownloadFolder.Visibility = hasFile ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDownloadPause(object sender, RoutedEventArgs e)
    {
        if (CurrentDownload() is { } d && _downloads is not null)
        {
            _ = d.State == DownloadState.Paused ? _downloads.ResumeAsync(d.Key) : _downloads.PauseAsync(d.Key);
        }
    }

    private void OnDownloadCancel(object sender, RoutedEventArgs e)
    {
        if (CurrentDownload() is { } d && _downloads is not null)
        {
            _ = _downloads.CancelAsync(d.Key);
        }
    }

    /// <summary>Opens the downloaded file; programs and scripts are only revealed, never run (FileOpener).</summary>
    private void OnDownloadOpen(object sender, RoutedEventArgs e)
    {
        if (CurrentDownload() is { Path: { } path })
        {
            FileOpener.Open(path);
        }
    }

    private void OnDownloadFolder(object sender, RoutedEventArgs e)
    {
        if (CurrentDownload() is { Path: { } path })
        {
            FileOpener.Reveal(path);
        }
    }
}
