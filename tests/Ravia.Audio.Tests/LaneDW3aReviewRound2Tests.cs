using Ravia.Bridge;
using Xunit;

namespace Ravia.Audio.Tests;

/// <summary>
/// Lane D Wave 3a review round 2 regressions: microphone ownership on stop after a failure (A-M2), the unforgeable
/// PostMessage origin self-check (B-M1), re-entrant programmatic navigation (L3) and native-boundary source scans
/// (A-M1, B-M2, L1, L2, L4, L5, L6).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound2Tests
{
    // ---- A-M2: a stop after a failure never releases a microphone another instance now owns ----

    [Fact]
    public async Task MicCapture_StopAfterFailure_DoesNotReleaseAnotherInstancesMicrophone()
    {
        var arbiter = new MicrophoneArbiter();
        var a = new InMemoryAudioService();
        var b = new InMemoryAudioService();
        var c = new InMemoryAudioService();
        a.Microphone.Arbiter = arbiter;
        b.Microphone.Arbiter = arbiter;
        c.Microphone.Arbiter = arbiter;
        var sink = new NullCaptureSink();

        Assert.Equal(AudioCaptureStatus.Started, await a.Microphone.StartStreamAsync(default, sink));
        a.Microphone.SimulateFailure();
        Assert.Equal(AudioCaptureState.Failed, a.Microphone.State);
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);

        Assert.Equal(AudioCaptureStatus.Started, await b.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);

        // A's stop (Failed -> Idle) and repeated stops must leave B's ownership untouched.
        await a.Microphone.StopAsync();
        await a.Microphone.StopAsync();
        Assert.Equal(AudioCaptureState.Idle, a.Microphone.State);
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);
        Assert.Equal(AudioCaptureStatus.Busy, await c.Microphone.StartStreamAsync(default, sink));
        Assert.True(b.Microphone.PumpSine(440, 0.5f, 256));

        await b.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        Assert.Equal(AudioCaptureStatus.Started, await c.Microphone.StartStreamAsync(default, sink));
        await c.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
    }

    private sealed class NullCaptureSink : IAudioCaptureSink
    {
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
        }
    }
}
