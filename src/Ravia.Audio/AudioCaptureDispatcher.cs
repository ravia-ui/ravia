namespace Ravia.Audio;

/// <summary>
/// Shared audio-thread dispatch used by every capture adapter: wraps native PCM memory in a span, updates the
/// <see cref="AudioLevelMeter"/> and invokes <see cref="IAudioCaptureSink.OnBuffer"/>. 0 B per buffer; sink exceptions are
/// swallowed (and counted) so a faulty sink can never tear down the native audio thread.
/// </summary>
public static class AudioCaptureDispatcher
{
    private static long s_sinkFaults;

    /// <summary>Total sink exceptions swallowed in this process (diagnostics).</summary>
    public static long SinkFaultCount => Interlocked.Read(ref s_sinkFaults);

    /// <summary>
    /// Dispatches one interleaved buffer of <paramref name="frameCount"/> × <paramref name="channels"/> samples located at
    /// <paramref name="data"/>. Returns <c>false</c> (without calling the sink) for empty or invalid buffers.
    /// </summary>
    public static unsafe bool Dispatch(
        IAudioCaptureSink? sink,
        AudioLevelMeter? meter,
        void* data,
        int frameCount,
        int channels,
        int sampleRate,
        AudioSampleFormat format,
        long timestampNanoseconds,
        long sequence)
    {
        if (data == null || frameCount <= 0 || channels <= 0)
        {
            return false;
        }

        var info = new AudioBufferInfo(frameCount, channels, sampleRate, format, timestampNanoseconds, sequence);
        return Dispatch(sink, meter, new ReadOnlySpan<byte>(data, info.ByteCount), in info);
    }

    /// <summary>Dispatches a managed or native span already sized to <see cref="AudioBufferInfo.ByteCount"/>.</summary>
    public static bool Dispatch(IAudioCaptureSink? sink, AudioLevelMeter? meter, ReadOnlySpan<byte> pcm, in AudioBufferInfo info)
    {
        int bytes = info.ByteCount;
        if (bytes <= 0 || pcm.Length < bytes)
        {
            return false;
        }

        ReadOnlySpan<byte> exact = pcm[..bytes];
        meter?.Update(exact, info.Format);
        if (sink is null)
        {
            return true;
        }

        try
        {
            sink.OnBuffer(exact, in info);
        }
        catch (Exception)
        {
            // Never let user code unwind into the native audio thread.
            _ = Interlocked.Increment(ref s_sinkFaults);
        }

        return true;
    }
}
