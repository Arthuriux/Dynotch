using Dynotch.App.Platform;
using Dynotch.App.Platform.Recording;
using Dynotch.Core.Layout;
using Dynotch.Core.Recording;
using Microsoft.Extensions.Logging.Abstractions;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §55 "recording": real Windows.Graphics.Capture + Media Foundation recordings of the primary monitor. The
/// videos go to a temporary folder and are deleted at the end (they contain the screen).
/// </summary>
public sealed class RecordingIntegrationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dynotch-it-" + Guid.NewGuid().ToString("N"));

    public RecordingIntegrationTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static nint PrimaryMonitor() => Native.MonitorFromPoint(new Native.POINT { X = 0, Y = 0 }, Native.MONITOR_DEFAULTTONEAREST);

    private RecordingOptions Options(string name, CaptureAudio audio) =>
        new(Path.Combine(_folder, name), audio, 30, RecordingQuality.Standard, ShowCursor: false, MicrophoneId: null);

    private static async Task<(uint Width, uint Height, TimeSpan Duration, bool HasAudio)> Inspect(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var video = await file.Properties.GetVideoPropertiesAsync();
        var profile = await MediaEncodingProfile.CreateFromFileAsync(file);
        return (video.Width, video.Height, video.Duration, profile.Audio is not null);
    }

    private static bool HasRenderDevice()
    {
        using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        return enumerator.HasDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
    }

    [Fact]
    public async Task Records_the_primary_monitor_to_a_playable_mp4()
    {
        var recorder = new ScreenRecorder(NullLogger<ScreenRecorder>.Instance);
        var options = Options("screen.mp4", CaptureAudio.None);
        await recorder.StartAsync(WindowsCaptureSource.ForMonitor(CaptureTarget.Monitor, PrimaryMonitor(), 1), options);
        await Task.Delay(2000);
        var result = await recorder.StopAsync();

        Assert.Equal(options.OutputPath, result.Path);
        Assert.True(new FileInfo(result.Path).Length > 1024);
        Assert.InRange(result.Duration.TotalSeconds, 1.5, 3.5);
        var (width, height, duration, hasAudio) = await Inspect(result.Path);
        Assert.Equal((uint)result.Width, width);
        Assert.Equal((uint)result.Height, height);
        Assert.True(width % 2 == 0 && height % 2 == 0, "H.264 needs even dimensions");
        Assert.InRange(duration.TotalSeconds, 1.0, 4.0);
        Assert.False(hasAudio);
    }

    [Fact]
    public async Task Region_with_system_audio_and_pause()
    {
        var recorder = new ScreenRecorder(NullLogger<ScreenRecorder>.Instance);
        var options = Options("region.mp4", CaptureAudio.System);
        // An odd-sized region: the recorder rounds it to even dimensions.
        await recorder.StartAsync(WindowsCaptureSource.ForRegion(PrimaryMonitor(), new PixelRect(10, 10, 641, 361)), options);
        await Task.Delay(1500);
        recorder.Pause();
        await Task.Delay(1500);
        recorder.Resume();
        await Task.Delay(1000);
        var result = await recorder.StopAsync();

        // The paused second and a half is not part of the video.
        Assert.InRange(result.Duration.TotalSeconds, 2.0, 3.3);
        var (width, height, duration, hasAudio) = await Inspect(result.Path);
        Assert.Equal((640u, 360u), (width, height));
        Assert.InRange(duration.TotalSeconds, 1.8, 3.5);
        // System audio (WASAPI loopback) is always present as a track, silent or not, when a render device exists.
        Assert.Equal(HasRenderDevice(), hasAudio);
    }

    [Fact]
    public async Task Stop_without_start_and_double_start_are_rejected()
    {
        var recorder = new ScreenRecorder(NullLogger<ScreenRecorder>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(recorder.StopAsync);
        await Assert.ThrowsAsync<ArgumentException>(() => recorder.StartAsync(new CaptureSource(CaptureTarget.Monitor, "x"), Options("x.mp4", CaptureAudio.None)));

        var source = WindowsCaptureSource.ForMonitor(CaptureTarget.Monitor, PrimaryMonitor(), 1);
        await recorder.StartAsync(source, Options("a.mp4", CaptureAudio.None));
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => recorder.StartAsync(source, Options("b.mp4", CaptureAudio.None)));
        }
        finally
        {
            await recorder.StopAsync();
        }

        Assert.False(File.Exists(Path.Combine(_folder, "b.mp4")));
    }
}
