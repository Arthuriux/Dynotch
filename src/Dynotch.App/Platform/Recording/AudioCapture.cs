using Dynotch.Core.Localization;
using Dynotch.Core.Recording;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Dynotch.App.Platform.Recording;

// NAudio 3 marks the classic WasapiCapture/WasapiLoopbackCapture as obsolete in favour of a new builder API. The classic
// classes are the long-proven ones and still fully supported; migrate when the new API has settled.
#pragma warning disable CS0618

/// <summary>
/// Captures system audio (WASAPI loopback) and/or a microphone and mixes them into 48 kHz stereo 16-bit PCM.
/// </summary>
/// <remarks>
/// Every packet is placed on a shared timeline at the moment it arrived (recording clock), so the audio stays in sync
/// with the video even across silences (loopback delivers nothing while nothing plays) and pauses. A pump thread
/// emits the timeline in 20 ms chunks, a little behind real time to absorb jitter.
/// </remarks>
internal sealed class AudioCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    private const int ChunkFrames = SampleRate / 50;                       // 20 ms
    private static readonly TimeSpan Latency = TimeSpan.FromMilliseconds(120);
    private const int TimelineFrames = SampleRate * 4;                     // 4 s ring
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00AA00389B71");
    private static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00AA00389B71");

    private readonly Func<TimeSpan> _clock;
    private readonly Action<byte[], TimeSpan, TimeSpan> _output;
    private readonly ILogger _log;
    private readonly List<Source> _sources = [];
    private readonly float[] _timeline = new float[TimelineFrames * Channels];
    private readonly object _gate = new();
    private readonly List<string> _warnings = [];
    private Thread? _pump;
    private volatile bool _running;
    private volatile bool _paused;
    private long _emitted; // frames already handed to the encoder
    private double _micLevel;

    public AudioCapture(CaptureAudio mode, string? microphoneId, Func<TimeSpan> clock, Action<byte[], TimeSpan, TimeSpan> output, ILogger log)
    {
        _clock = clock;
        _output = output;
        _log = log;

        if (mode is CaptureAudio.System or CaptureAudio.Both)
        {
            TryAdd(() =>
            {
                using var enumerator = new MMDeviceEnumerator();
                var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                return new WasapiLoopbackCapture(device);
            }, isMicrophone: false, "Rec_WarnSystemAudio");
        }

        if (mode is CaptureAudio.Microphone or CaptureAudio.Both)
        {
            TryAdd(() =>
            {
                using var enumerator = new MMDeviceEnumerator();
                MMDevice? device = null;
                if (!string.IsNullOrEmpty(microphoneId))
                {
                    try
                    {
                        device = enumerator.GetDevice(microphoneId);
                        if (device.State != DeviceState.Active)
                        {
                            device = null;
                        }
                    }
                    catch (Exception)
                    {
                        device = null; // unplugged: use the default microphone
                    }
                }

                device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return new WasapiCapture(device);
            }, isMicrophone: true, "Rec_WarnMicrophone");
        }
    }

    /// <summary>At least one source could be opened.</summary>
    public bool HasAudio => _sources.Count > 0;

    public bool HasMicrophone => _sources.Any(s => s.IsMicrophone);

    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Peak level of the microphone (0–1), decaying smoothly.</summary>
    public double MicrophoneLevel => Volatile.Read(ref _micLevel);

    public void Start()
    {
        _running = true;
        foreach (var source in _sources.ToArray())
        {
            try
            {
                source.Capture.StartRecording();
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Audio source could not start (microphone: {Mic}).", source.IsMicrophone);
                _warnings.Add(Loc.Get(source.IsMicrophone ? "Rec_WarnMicrophone" : "Rec_WarnSystemAudio"));
                source.Failed = true;
            }
        }

        _pump = new Thread(Pump) { IsBackground = true, Name = "Dynotch audio pump", Priority = ThreadPriority.AboveNormal };
        _pump.Start();
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        if (paused)
        {
            Volatile.Write(ref _micLevel, 0);
        }
    }

    /// <summary>Stops the devices and emits the remaining audio up to <paramref name="end"/>.</summary>
    public void Stop(TimeSpan end)
    {
        if (!_running)
        {
            return;
        }

        foreach (var source in _sources)
        {
            try
            {
                source.Capture.StopRecording();
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Audio source stop failed.");
            }
        }

        _running = false;
        _pump?.Join(TimeSpan.FromSeconds(2));
        EmitUntil(Frames(end)); // flush: the audio track ends where the video ends
    }

    public void Dispose()
    {
        _running = false;
        foreach (var source in _sources)
        {
            try
            {
                source.Capture.Dispose();
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Audio source dispose failed.");
            }
        }

        _sources.Clear();
    }

    private void TryAdd(Func<WasapiCapture> create, bool isMicrophone, string warningKey)
    {
        try
        {
            var capture = create();
            var format = capture.WaveFormat;
            var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                          || (format is WaveFormatExtensible ext && ext.SubFormat == FloatSubFormat);
            var isPcm = format.Encoding == WaveFormatEncoding.Pcm
                        || (format is WaveFormatExtensible ext2 && ext2.SubFormat == PcmSubFormat);
            if (!(isFloat && format.BitsPerSample == 32) && !(isPcm && format.BitsPerSample is 16 or 24 or 32))
            {
                _log.LogWarning("Unsupported audio format {Format}.", format);
                capture.Dispose();
                _warnings.Add(Loc.Get(warningKey));
                return;
            }

            var source = new Source(capture, isMicrophone, format.SampleRate, format.Channels, format.BitsPerSample, isFloat);
            capture.DataAvailable += (_, e) => OnData(source, e);
            _sources.Add(source);
            _log.LogInformation("Audio source ready ({Kind}): {Rate} Hz, {Channels} ch, {Bits} bit {Type}.",
                isMicrophone ? "microphone" : "system", format.SampleRate, format.Channels, format.BitsPerSample, isFloat ? "float" : "PCM");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Audio source unavailable (microphone: {Mic}).", isMicrophone);
            _warnings.Add(Loc.Get(warningKey));
        }
    }

    private void OnData(Source source, WaveInEventArgs e)
    {
        if (!_running || _paused || e.BytesRecorded <= 0)
        {
            return;
        }

        var frames = source.Decode(e.BufferSpan[..e.BytesRecorded], out var peak);
        if (source.IsMicrophone)
        {
            var previous = Volatile.Read(ref _micLevel);
            Volatile.Write(ref _micLevel, Math.Max(peak, previous * 0.8));
        }

        var resampled = source.Resample(frames);
        var count = resampled.Length / Channels;
        if (count == 0)
        {
            return;
        }

        // Where this packet belongs: it ended "now", so it started (count) frames ago.
        var expected = Frames(_clock()) - count;
        lock (_gate)
        {
            // Continue seamlessly unless the source drifted or resumed after a silence (> 40 ms away).
            if (source.NextFrame < 0 || Math.Abs(expected - source.NextFrame) > SampleRate / 25)
            {
                source.NextFrame = expected;
            }

            var start = source.NextFrame;
            for (var i = 0; i < count; i++)
            {
                var frame = start + i;
                if (frame < _emitted || frame >= _emitted + TimelineFrames)
                {
                    continue; // too late (already emitted) or too far ahead
                }

                var slot = (int)(frame % TimelineFrames) * Channels;
                _timeline[slot] += resampled[i * 2];
                _timeline[slot + 1] += resampled[(i * 2) + 1];
            }

            source.NextFrame = start + count;
        }
    }

    private void Pump()
    {
        while (_running)
        {
            try
            {
                if (!_paused)
                {
                    EmitUntil(Frames(_clock() - Latency));
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Audio pump failed.");
            }

            Thread.Sleep(10);
        }
    }

    /// <summary>Hands complete 20 ms chunks up to <paramref name="target"/> to the encoder.</summary>
    private void EmitUntil(long target)
    {
        while (true)
        {
            byte[] pcm;
            long first;
            lock (_gate)
            {
                if (_emitted + ChunkFrames > target)
                {
                    return;
                }

                first = _emitted;
                pcm = new byte[ChunkFrames * Channels * 2];
                for (var i = 0; i < ChunkFrames; i++)
                {
                    var slot = (int)((first + i) % TimelineFrames) * Channels;
                    for (var c = 0; c < Channels; c++)
                    {
                        var v = Math.Clamp(_timeline[slot + c], -1f, 1f);
                        _timeline[slot + c] = 0;
                        var s = (short)(v * short.MaxValue);
                        var o = ((i * Channels) + c) * 2;
                        pcm[o] = (byte)s;
                        pcm[o + 1] = (byte)(s >> 8);
                    }
                }

                _emitted += ChunkFrames;
            }

            _output(pcm, TimeSpan.FromSeconds((double)first / SampleRate), TimeSpan.FromSeconds((double)ChunkFrames / SampleRate));
        }
    }

    private static long Frames(TimeSpan t) => t <= TimeSpan.Zero ? 0 : (long)(t.TotalSeconds * SampleRate);

    /// <summary>One device: decodes its native format into stereo float and resamples to 48 kHz (linear).</summary>
    private sealed class Source(WasapiCapture capture, bool isMicrophone, int rate, int channels, int bits, bool isFloat)
    {
        private float[] _decoded = [];
        private double _position; // fractional read position for the resampler
        private float _lastL, _lastR;

        public WasapiCapture Capture { get; } = capture;

        public bool IsMicrophone { get; } = isMicrophone;

        public bool Failed { get; set; }

        public long NextFrame { get; set; } = -1;

        /// <summary>Interleaved stereo floats at the device rate.</summary>
        public ReadOnlySpan<float> Decode(ReadOnlySpan<byte> data, out double peak)
        {
            var bytesPerSample = bits / 8;
            var frameBytes = bytesPerSample * channels;
            var frames = frameBytes == 0 ? 0 : data.Length / frameBytes;
            if (_decoded.Length < frames * 2)
            {
                _decoded = new float[frames * 2];
            }

            var max = 0f;
            for (var f = 0; f < frames; f++)
            {
                var baseOffset = f * frameBytes;
                var l = Read(data, baseOffset, bytesPerSample);
                var r = channels > 1 ? Read(data, baseOffset + bytesPerSample, bytesPerSample) : l;
                _decoded[f * 2] = l;
                _decoded[(f * 2) + 1] = r;
                max = Math.Max(max, Math.Max(Math.Abs(l), Math.Abs(r)));
            }

            peak = Math.Min(1.0, max);
            return _decoded.AsSpan(0, frames * 2);
        }

        private float Read(ReadOnlySpan<byte> data, int offset, int bytesPerSample)
        {
            if (isFloat)
            {
                return BitConverter.ToSingle(data.Slice(offset, 4));
            }

            return bytesPerSample switch
            {
                2 => BitConverter.ToInt16(data.Slice(offset, 2)) / 32768f,
                3 => ((data[offset] << 8) | (data[offset + 1] << 16) | (data[offset + 2] << 24)) / 2147483648f,
                _ => BitConverter.ToInt32(data.Slice(offset, 4)) / 2147483648f,
            };
        }

        /// <summary>Linear resampling to 48 kHz, continuous across packets.</summary>
        public float[] Resample(ReadOnlySpan<float> input)
        {
            var frames = input.Length / 2;
            if (rate == SampleRate)
            {
                return input.ToArray();
            }

            var step = (double)rate / SampleRate;
            var output = new List<float>((int)(frames / step) + 4);
            // _position is relative to the previous packet's last frame (index -1 = _lastL/_lastR).
            while (_position < frames - 1)
            {
                var i = (int)Math.Floor(_position);
                var t = (float)(_position - i);
                float l0, r0;
                if (i < 0)
                {
                    l0 = _lastL;
                    r0 = _lastR;
                }
                else
                {
                    l0 = input[i * 2];
                    r0 = input[(i * 2) + 1];
                }

                var l1 = input[(i + 1) * 2];
                var r1 = input[((i + 1) * 2) + 1];
                output.Add(l0 + ((l1 - l0) * t));
                output.Add(r0 + ((r1 - r0) * t));
                _position += step;
            }

            if (frames > 0)
            {
                _lastL = input[(frames - 1) * 2];
                _lastR = input[((frames - 1) * 2) + 1];
                _position -= frames;
            }

            return output.ToArray();
        }
    }
}
