using Dynotch.Core.Music;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Dynotch.App.Platform.Music;

// NAudio 3 marks the classic capture classes obsolete in favour of a new builder API; see AudioCapture.
#pragma warning disable CS0618

/// <summary>Records a few seconds of what the PC is playing (WASAPI loopback) as 16 kHz mono 16-bit samples.</summary>
internal sealed class LoopbackSampler : ILoopbackSampler
{
    public const int SampleRate = 16000;
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00AA00389B71");

    public async Task<AudioClip> CaptureAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using var capture = new WasapiLoopbackCapture(device);
        var format = capture.WaveFormat;
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                      || (format is WaveFormatExtensible ext && ext.SubFormat == FloatSubFormat);
        var bytesPerSample = format.BitsPerSample / 8;
        var channels = Math.Max(1, format.Channels);
        var step = (double)format.SampleRate / SampleRate;
        var output = new List<short>((int)(duration.TotalSeconds * SampleRate) + SampleRate);
        var gate = new object();
        double position = 0; // fractional source frame for the next output sample
        long frameIndex = 0;  // absolute index of the first frame of the current packet

        capture.DataAvailable += (_, e) =>
        {
            var data = e.BufferSpan[..e.BytesRecorded];
            var frameBytes = bytesPerSample * channels;
            var frames = frameBytes == 0 ? 0 : data.Length / frameBytes;
            lock (gate)
            {
                // Nearest-sample decimation of the mono mix (enough for fingerprinting).
                while (position < frameIndex + frames)
                {
                    var f = (int)(position - frameIndex);
                    double sum = 0;
                    for (var c = 0; c < Math.Min(channels, 2); c++)
                    {
                        var o = (f * frameBytes) + (c * bytesPerSample);
                        sum += isFloat ? BitConverter.ToSingle(data.Slice(o, 4))
                            : bytesPerSample == 2 ? BitConverter.ToInt16(data.Slice(o, 2)) / 32768.0
                            : bytesPerSample == 3 ? ((data[o] << 8) | (data[o + 1] << 16) | (data[o + 2] << 24)) / 2147483648.0
                            : BitConverter.ToInt32(data.Slice(o, 4)) / 2147483648.0;
                    }

                    var mono = Math.Clamp(sum / Math.Min(channels, 2), -1, 1);
                    output.Add((short)(mono * short.MaxValue));
                    position += step;
                }

                frameIndex += frames;
            }
        };

        capture.StartRecording();
        try
        {
            // Loopback delivers nothing while the PC is silent; stop at the wall-clock duration regardless.
            await Task.Delay(duration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            capture.StopRecording();
        }

        lock (gate)
        {
            return new AudioClip(output.ToArray(), SampleRate);
        }
    }
}
