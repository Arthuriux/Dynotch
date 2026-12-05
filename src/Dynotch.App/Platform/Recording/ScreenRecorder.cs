using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.Core.Layout;
using Dynotch.Core.Recording;
using Microsoft.Extensions.Logging;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Dynotch.App.Platform.Recording;

/// <summary>
/// Records a <see cref="WindowsCaptureSource"/> to MP4 (H.264 + AAC) with Windows.Graphics.Capture and the
/// Media Foundation transcoder (hardware encoder when available). One instance records one session at a time.
/// </summary>
internal sealed class ScreenRecorder(ILogger<ScreenRecorder> log) : IScreenCaptureProvider
{
    private Session? _session;

    public event EventHandler<string>? Interrupted;

    public double MicrophoneLevel => _session?.MicrophoneLevel ?? 0;

    public bool HasMicrophone => _session?.HasMicrophone ?? false;

    public IReadOnlyList<string> Warnings => _session?.Warnings ?? [];

    public async Task StartAsync(CaptureSource source, RecordingOptions options, CancellationToken cancellationToken = default)
    {
        if (_session is not null)
        {
            throw new InvalidOperationException("A recording is already running.");
        }

        if (source is not WindowsCaptureSource windowsSource)
        {
            throw new ArgumentException("Unsupported capture source.", nameof(source));
        }

        if (!GraphicsCaptureSession.IsSupported())
        {
            throw new NotSupportedException("Windows.Graphics.Capture is not supported on this system.");
        }

        var session = new Session(windowsSource, options, log);
        session.Interrupted += (_, reason) => Interrupted?.Invoke(this, reason);
        try
        {
            await session.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            DeleteIfEmpty(session.OutputPath); // a failed start must not leave a 0-byte video behind
            throw;
        }

        _session = session;
    }

    private void DeleteIfEmpty(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && new FileInfo(path).Length == 0)
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "Could not remove an empty recording file.");
        }
    }

    public void Pause() => _session?.SetPaused(true);

    public void Resume() => _session?.SetPaused(false);

    public async Task<RecordingResult> StopAsync()
    {
        var session = _session ?? throw new InvalidOperationException("No recording is running.");
        try
        {
            return await session.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _session = null;
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One recording: capture → latest-frame texture → constant-rate frames → MediaStreamSource → transcoder.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private const int MaxQueuedVideo = 30;
        private const int MaxQueuedAudio = 200;

        private readonly WindowsCaptureSource _source;
        private readonly RecordingOptions _options;
        private readonly ILogger _log;
        private readonly object _d3dLock = new();
        private readonly Stopwatch _clock = new();
        private readonly BlockingCollection<VideoFrame> _video = new(new ConcurrentQueue<VideoFrame>());
        private readonly BlockingCollection<AudioChunk> _audioQueue = new(new ConcurrentQueue<AudioChunk>());
        private readonly List<string> _warnings = [];

        private ID3D11Device? _device;
        private ID3D11DeviceContext? _context;
        private IDirect3DDevice? _winrtDevice;
        private ID3D11Texture2D? _latest;
        private ID3D11RenderTargetView? _latestView;
        private GraphicsCaptureItem? _item;
        private Direct3D11CaptureFramePool? _pool;
        private GraphicsCaptureSession? _capture;
        private AudioCapture? _audio;
        private IRandomAccessStream? _stream;
        private Task? _transcode;
        private Thread? _ticker;
        private Windows.Graphics.SizeInt32 _poolSize;
        private PixelRect? _crop;
        private int _width, _height;
        private volatile bool _hasFrame;
        private volatile bool _stopping;
        private volatile bool _paused;
        private TimeSpan _lastVideoTime;
        private bool _timerResolutionRaised;
        private int _interrupted;

        public Session(WindowsCaptureSource source, RecordingOptions options, ILogger log)
        {
            _source = source;
            _options = options;
            _log = log;
        }

        public event EventHandler<string>? Interrupted;

        public double MicrophoneLevel => _paused ? 0 : _audio?.MicrophoneLevel ?? 0;

        public bool HasMicrophone => _audio?.HasMicrophone ?? false;

        public IReadOnlyList<string> Warnings => _warnings;

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            (_device, _context, _winrtDevice) = CaptureInterop.CreateDevice();
            _item = _source.CreateItem();
            var itemSize = _item.Size;
            if (itemSize.Width <= 0 || itemSize.Height <= 0)
            {
                throw new InvalidOperationException("The capture target has no size.");
            }

            // Input size: the region (clamped to the monitor) or the whole item; even dimensions for H.264.
            if (_source.Crop is { } crop)
            {
                var x = Math.Clamp(crop.X, 0, itemSize.Width - 2);
                var y = Math.Clamp(crop.Y, 0, itemSize.Height - 2);
                var (w, h) = RecordingFiles.EvenSize(Math.Min(crop.Width, itemSize.Width - x), Math.Min(crop.Height, itemSize.Height - y));
                _crop = new PixelRect(x, y, w, h);
                (_width, _height) = (w, h);
            }
            else
            {
                (_width, _height) = RecordingFiles.EvenSize(itemSize.Width, itemSize.Height);
            }

            _latest = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)_width, (uint)_height, 1, 1,
                BindFlags.RenderTarget | BindFlags.ShaderResource));
            _latestView = _device.CreateRenderTargetView(_latest);
            lock (_d3dLock)
            {
                _context!.ClearRenderTargetView(_latestView, new Color4(0, 0, 0, 1));
            }

            // Audio first: its availability decides whether the file has an audio track.
            if (_options.Audio != CaptureAudio.None)
            {
                _audio = new AudioCapture(_options.Audio, _options.MicrophoneId, () => _clock.Elapsed, OnAudio, _log);
                _warnings.AddRange(_audio.Warnings);
                if (!_audio.HasAudio)
                {
                    _audio.Dispose();
                    _audio = null;
                }
            }

            var (outWidth, outHeight) = RecordingFiles.OutputSize(_width, _height);
            var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)_width, (uint)_height);
            input.FrameRate.Numerator = (uint)_options.FrameRate;
            input.FrameRate.Denominator = 1;
            input.PixelAspectRatio.Numerator = 1;
            input.PixelAspectRatio.Denominator = 1;
            var videoDescriptor = new VideoStreamDescriptor(input);
            var mss = _audio is null
                ? new MediaStreamSource(videoDescriptor)
                : new MediaStreamSource(videoDescriptor, new AudioStreamDescriptor(
                    AudioEncodingProperties.CreatePcm(AudioCapture.SampleRate, AudioCapture.Channels, 16)));
            mss.BufferTime = TimeSpan.Zero;
            mss.CanSeek = false;
            mss.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
            mss.SampleRequested += OnSampleRequested;

            // Start from the system's complete MP4/H.264 profile (codec profile, level hints...) and adjust it.
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio = _audio is null ? null : AudioEncodingProperties.CreateAac(AudioCapture.SampleRate, AudioCapture.Channels, 192_000);
            profile.Video.Width = (uint)outWidth;
            profile.Video.Height = (uint)outHeight;
            profile.Video.Bitrate = RecordingFiles.VideoBitrate(outWidth, outHeight, _options.FrameRate, _options.Quality);
            profile.Video.FrameRate.Numerator = (uint)_options.FrameRate;
            profile.Video.FrameRate.Denominator = 1;
            profile.Video.PixelAspectRatio.Numerator = 1;
            profile.Video.PixelAspectRatio.Denominator = 1;

            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(_options.OutputPath)).AsTask(cancellationToken).ConfigureAwait(false);
            var file = await folder.CreateFileAsync(Path.GetFileName(_options.OutputPath), CreationCollisionOption.GenerateUniqueName)
                .AsTask(cancellationToken).ConfigureAwait(false);
            OutputPath = file.Path;
            _stream = await file.OpenAsync(FileAccessMode.ReadWrite).AsTask(cancellationToken).ConfigureAwait(false);

            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(mss, _stream, profile).AsTask(cancellationToken).ConfigureAwait(false);
            if (!prepared.CanTranscode)
            {
                throw new InvalidOperationException($"The encoder cannot be used ({prepared.FailureReason}).");
            }

            // Capture.
            _poolSize = itemSize;
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, itemSize);
            _pool.FrameArrived += OnFrameArrived;
            _capture = _pool.CreateCaptureSession(_item);
            if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            {
                _capture.IsCursorCaptureEnabled = _options.ShowCursor;
            }

            _item.Closed += (_, _) => Interrupt("The captured window was closed.");

            RaiseTimerResolution();
            _clock.Start();
            _capture.StartCapture();
            _audio?.Start();
            _ticker = new Thread(Tick) { IsBackground = true, Name = "Dynotch frame ticker", Priority = ThreadPriority.AboveNormal };
            _ticker.Start();
            _transcode = prepared.TranscodeAsync().AsTask();
            _ = _transcode.ContinueWith(t =>
            {
                if (t.IsFaulted && !_stopping)
                {
                    _log.LogError(t.Exception, "Encoder failed while recording.");
                    Interrupt("The encoder stopped.");
                }
            }, TaskScheduler.Default);

            _log.LogInformation("Capture started: {W}x{H} -> {OW}x{OH} @ {Fps} fps, {Bitrate} bps, audio: {Audio}.",
                _width, _height, outWidth, outHeight, _options.FrameRate, profile.Video.Bitrate, _audio is null ? "none" : _options.Audio.ToString());
        }

        public string OutputPath { get; private set; } = string.Empty;

        public void SetPaused(bool paused)
        {
            if (_paused == paused)
            {
                return;
            }

            _paused = paused;
            _audio?.SetPaused(paused);
            if (paused)
            {
                _clock.Stop();
            }
            else
            {
                _clock.Start();
            }
        }

        public async Task<RecordingResult> StopAsync()
        {
            _stopping = true;
            _clock.Stop();
            var end = _clock.Elapsed;
            try
            {
                _capture?.Dispose();
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Capture session dispose failed.");
            }

            _ticker?.Join(TimeSpan.FromSeconds(2));
            if (_lastVideoTime == TimeSpan.Zero && _device is not null && _latest is not null)
            {
                // Stopped before the first frame was encoded (an immediate stop): Media Foundation fails a file with no
                // samples, so write one frame (the latest capture, or black) and keep the recording valid.
                EmitFrame(TimeSpan.Zero, TimeSpan.FromSeconds(1.0 / _options.FrameRate));
            }

            _audio?.Stop(end);
            _video.CompleteAdding();
            _audioQueue.CompleteAdding();

            if (_transcode is not null)
            {
                var finished = await Task.WhenAny(_transcode, Task.Delay(TimeSpan.FromSeconds(60))).ConfigureAwait(false);
                if (finished != _transcode)
                {
                    throw new TimeoutException("The encoder did not finish in time.");
                }

                await _transcode.ConfigureAwait(false); // rethrows encoder errors
            }

            _stream?.Dispose();
            _stream = null;
            return new RecordingResult(OutputPath, _lastVideoTime > TimeSpan.Zero ? _lastVideoTime : end,
                RecordingFiles.OutputSize(_width, _height).Width, RecordingFiles.OutputSize(_width, _height).Height);
        }

        private void Interrupt(string reason)
        {
            if (Interlocked.Exchange(ref _interrupted, 1) == 0 && !_stopping)
            {
                Interrupted?.Invoke(this, reason);
            }
        }

        // ------------------------------------------------------------ capture

        private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            try
            {
                using var frame = sender.TryGetNextFrame();
                if (frame is null || _stopping)
                {
                    return;
                }

                var content = frame.ContentSize;
                if (content.Width != _poolSize.Width || content.Height != _poolSize.Height)
                {
                    // Window resized: new buffers at the new size; the output keeps its size (black where empty).
                    _poolSize = content;
                    sender.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, content);
                    lock (_d3dLock)
                    {
                        _context!.ClearRenderTargetView(_latestView, new Color4(0, 0, 0, 1));
                    }
                }

                using var texture = CaptureInterop.TextureFrom(frame.Surface);
                var desc = texture.Description;
                var maxW = (int)Math.Min(desc.Width, (uint)Math.Max(0, content.Width));
                var maxH = (int)Math.Min(desc.Height, (uint)Math.Max(0, content.Height));
                Box box;
                if (_crop is { } c)
                {
                    var right = Math.Min(c.Right, maxW);
                    var bottom = Math.Min(c.Bottom, maxH);
                    if (right <= c.X || bottom <= c.Y)
                    {
                        return;
                    }

                    box = new Box(c.X, c.Y, 0, right, bottom, 1);
                }
                else
                {
                    box = new Box(0, 0, 0, Math.Min(maxW, _width), Math.Min(maxH, _height), 1);
                    if (box.Right <= 0 || box.Bottom <= 0)
                    {
                        return;
                    }
                }

                lock (_d3dLock)
                {
                    _context!.CopySubresourceRegion(_latest!, 0, 0, 0, 0, texture, 0, box);
                }

                _hasFrame = true;
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Frame copy failed.");
                if (ex is COMException { HResult: unchecked((int)0x887A0005) or unchecked((int)0x887A0007) })
                {
                    Interrupt("The graphics device was lost."); // DXGI_ERROR_DEVICE_REMOVED / _RESET
                }
            }
        }

        /// <summary>Emits the latest frame at a constant rate (screens only deliver frames when something changes).</summary>
        private void Tick()
        {
            var frameDuration = TimeSpan.FromSeconds(1.0 / _options.FrameRate);
            long index = 0;
            while (!_stopping)
            {
                try
                {
                    if (_paused || !_hasFrame)
                    {
                        Thread.Sleep(5);
                        continue;
                    }

                    var elapsed = _clock.Elapsed;
                    var due = frameDuration * index;
                    if (elapsed < due)
                    {
                        Thread.Sleep(Math.Max(1, (int)(due - elapsed).TotalMilliseconds));
                        continue;
                    }

                    if (elapsed - due > frameDuration * 3)
                    {
                        // Fell behind (system busy): skip ahead instead of bursting frames.
                        index = (long)(elapsed / frameDuration);
                        due = frameDuration * index;
                    }

                    EmitFrame(due, frameDuration);
                    index++;
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Frame ticker failed.");
                    Thread.Sleep(20);
                }
            }
        }

        private void EmitFrame(TimeSpan timestamp, TimeSpan duration)
        {
            if (_video.Count >= MaxQueuedVideo)
            {
                return; // the encoder is behind: drop this frame rather than grow memory
            }

            using var copy = _device!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)_width, (uint)_height, 1, 1,
                BindFlags.RenderTarget | BindFlags.ShaderResource));
            lock (_d3dLock)
            {
                _context!.CopyResource(copy, _latest!);
            }

            var surface = CaptureInterop.SurfaceFrom(copy); // holds its own reference to the texture
            if (!_video.TryAdd(new VideoFrame(surface, timestamp, duration)))
            {
                surface.Dispose();
                return;
            }

            _lastVideoTime = timestamp + duration;
        }

        private void OnAudio(byte[] pcm, TimeSpan timestamp, TimeSpan duration)
        {
            if (_audioQueue.IsAddingCompleted || _audioQueue.Count >= MaxQueuedAudio)
            {
                return;
            }

            _audioQueue.TryAdd(new AudioChunk(pcm, timestamp, duration));
        }

        // ------------------------------------------------------------ encoder pull

        private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
        {
            try
            {
                if (args.Request.StreamDescriptor is VideoStreamDescriptor)
                {
                    if (_video.TryTake(out var frame, Timeout.Infinite))
                    {
                        var sample = MediaStreamSample.CreateFromDirect3D11Surface(frame.Surface, frame.Timestamp);
                        sample.Duration = frame.Duration;
                        sample.Processed += (_, _) => frame.Surface.Dispose();
                        args.Request.Sample = sample;
                    }
                    else
                    {
                        args.Request.Sample = null; // end of stream
                    }
                }
                else if (_audioQueue.TryTake(out var chunk, Timeout.Infinite))
                {
                    var sample = MediaStreamSample.CreateFromBuffer(chunk.Pcm.AsBuffer(), chunk.Timestamp);
                    sample.Duration = chunk.Duration;
                    args.Request.Sample = sample;
                }
                else
                {
                    args.Request.Sample = null;
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Sample request failed.");
                args.Request.Sample = null;
            }
        }

        // ------------------------------------------------------------ cleanup

        private void RaiseTimerResolution()
        {
            // 1 ms sleep granularity while recording so frames are evenly spaced (restored when the session ends).
            _timerResolutionRaised = timeBeginPeriod(1) == 0;
        }

        public async ValueTask DisposeAsync()
        {
            _stopping = true;
            _clock.Stop();
            try
            {
                _capture?.Dispose();
                _pool?.Dispose();
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Capture dispose failed.");
            }

            _ticker?.Join(TimeSpan.FromSeconds(2));
            if (!_video.IsAddingCompleted)
            {
                _video.CompleteAdding();
            }

            if (!_audioQueue.IsAddingCompleted)
            {
                _audioQueue.CompleteAdding();
            }

            if (_transcode is not null)
            {
                await Task.WhenAny(_transcode, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            }

            while (_video.TryTake(out var pending))
            {
                pending.Surface.Dispose();
            }

            _audio?.Dispose();
            _stream?.Dispose();
            _latestView?.Dispose();
            _latest?.Dispose();
            _winrtDevice?.Dispose();
            _context?.Dispose();
            _device?.Dispose();
            _video.Dispose();
            _audioQueue.Dispose();
            if (_timerResolutionRaised)
            {
                timeEndPeriod(1);
                _timerResolutionRaised = false;
            }
        }

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint period);

        private sealed record VideoFrame(IDirect3DSurface Surface, TimeSpan Timestamp, TimeSpan Duration);

        private sealed record AudioChunk(byte[] Pcm, TimeSpan Timestamp, TimeSpan Duration);
    }
}
