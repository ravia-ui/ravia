using System.Runtime.InteropServices;

namespace Ravia.Audio;

/// <summary>
/// Lock-free peak/RMS meter updated on the audio thread by <see cref="AudioCaptureDispatcher"/> and read from any thread
/// (typically the UI thread inside an <see cref="AudioUiNotifier"/> callback). Updates and reads allocate 0 B.
/// </summary>
public sealed class AudioLevelMeter
{
    private float _peak;
    private float _rms;
    private long _updates;

    /// <summary>Absolute peak of the latest buffer, normalized to 0–1.</summary>
    public float Peak => Volatile.Read(ref _peak);

    /// <summary>Root-mean-square level of the latest buffer, normalized to 0–1 (a full-scale sine reads ≈ 0.707).</summary>
    public float Rms => Volatile.Read(ref _rms);

    /// <summary>RMS level in dBFS (−∞ for silence is reported as −120).</summary>
    public float RmsDecibels
    {
        get
        {
            float rms = Rms;
            return rms <= 1e-6f ? -120f : 20f * MathF.Log10(rms);
        }
    }

    /// <summary>Number of buffers measured since the last <see cref="Reset"/>.</summary>
    public long UpdateCount => Interlocked.Read(ref _updates);

    /// <summary>Measures one interleaved PCM buffer (audio thread, 0 B).</summary>
    public void Update(ReadOnlySpan<byte> interleavedPcm, AudioSampleFormat format)
    {
        float peak = 0f;
        double sumSquares = 0.0;
        int count;
        if (format == AudioSampleFormat.Float32)
        {
            ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(interleavedPcm);
            count = samples.Length;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                float a = MathF.Abs(s);
                if (a > peak)
                {
                    peak = a;
                }

                sumSquares += s * (double)s;
            }
        }
        else
        {
            ReadOnlySpan<short> samples = MemoryMarshal.Cast<byte, short>(interleavedPcm);
            count = samples.Length;
            const float scale = 1f / 32768f;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i] * scale;
                float a = MathF.Abs(s);
                if (a > peak)
                {
                    peak = a;
                }

                sumSquares += s * (double)s;
            }
        }

        float rms = count == 0 ? 0f : (float)Math.Sqrt(sumSquares / count);
        Volatile.Write(ref _peak, MathF.Min(peak, 1f));
        Volatile.Write(ref _rms, MathF.Min(rms, 1f));
        _ = Interlocked.Increment(ref _updates);
    }

    /// <summary>Resets the meter to silence.</summary>
    public void Reset()
    {
        Volatile.Write(ref _peak, 0f);
        Volatile.Write(ref _rms, 0f);
        _ = Interlocked.Exchange(ref _updates, 0);
    }
}
