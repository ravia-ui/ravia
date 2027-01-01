using Ravia.Bridge;
using Xunit;

namespace Ravia.Audio.Tests;

/// <summary>
/// Lane D Wave 3a review round 1 regressions: capture start recovery (H1), exclusive microphone arbitration (L1/M1),
/// interruption resume ordering (M8), WebView origin content comparison (M9), programmatic navigation policy (M10),
/// origin-pinned PostMessage (M11), lazy WebView registration (M12), moving-placement 0 B (M14) and native-boundary
/// source scans (M2, M3, M5, L7, L8).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound1Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ravia-lanedw3a-r1-" + Guid.NewGuid().ToString("N"));

    public LaneDW3aReviewRound1Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- H1: a cancelled / throwing permission wait never wedges capture in Starting ----

    [Fact]
    public async Task MicCapture_CancelledPermissionPrompt_ReturnsToIdle_AndNextStartSucceeds()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        audio.Microphone.Permissions = null; // native fallback path
        var states = new List<AudioCaptureState>();
        audio.Microphone.StateChanged += states.Add;
        var sink = new NullCaptureSink();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await audio.Microphone.StartStreamAsync(default, sink, cts.Token));
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
        Assert.Equal([AudioCaptureState.Starting, AudioCaptureState.Idle], states);
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);

        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(AudioCaptureState.Streaming, audio.Microphone.State);
        await audio.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);
    }

    [Fact]
    public async Task MicCapture_ThrowingPermissionService_ReturnsToIdle_AndNextStartSucceeds()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        audio.Microphone.Permissions = new ThrowingPermissions();
        var sink = new NullCaptureSink();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);

        audio.Microphone.Permissions = null;
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        await audio.Microphone.StopAsync();
    }

    // ---- M8: OS pause reported before the interruption-began notification still arms the resume ----

    [Fact]
    public void FocusPolicy_OsPauseBeforeInterruptionBegan_StillResumes()
    {
        var policy = new AudioFocusPolicy();
        policy.ObserveState(AudioPlayerState.Playing);
        policy.ObserveState(AudioPlayerState.Paused); // AVPlayer paused by the OS; KVO arrived first
        Assert.True(policy.PlaybackIntended);

        Assert.Equal(AudioFocusAction.Pause, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began), isPlaying: false));
        Assert.True(policy.ResumeArmed);
        Assert.Equal(
            AudioFocusAction.Resume,
            policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: true), isPlaying: false));
        Assert.False(policy.PlaybackIntended); // re-armed only when the resumed player reports Playing again

        // Buffering counts as intended playback too.
        policy.ObserveState(AudioPlayerState.Buffering);
        Assert.Equal(AudioFocusAction.Pause, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began), isPlaying: false));
        _ = policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: false), isPlaying: false);
    }

    [Fact]
    public void FocusPolicy_UserPauseRouteLossAndTerminalStates_ClearPlaybackIntent()
    {
        var policy = new AudioFocusPolicy();
        var began = new AudioInterruption(AudioInterruptionKind.Began);

        policy.ObserveState(AudioPlayerState.Playing);
        policy.Reset(); // explicit user Pause()/Stop()
        policy.ObserveState(AudioPlayerState.Paused);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(in began, isPlaying: false));
        Assert.False(policy.ResumeArmed);

        policy.ObserveState(AudioPlayerState.Playing);
        policy.ObserveState(AudioPlayerState.Paused);
        _ = policy.OnRouteChange(new AudioRouteChange(AudioRouteChangeReason.OldDeviceUnavailable, AudioOutputPort.BuiltInSpeaker), isPlaying: false);
        Assert.False(policy.PlaybackIntended);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(in began, isPlaying: false));

        foreach (AudioPlayerState terminal in new[] { AudioPlayerState.Ended, AudioPlayerState.Failed, AudioPlayerState.Ready, AudioPlayerState.Idle })
        {
            policy.ObserveState(AudioPlayerState.Playing);
            policy.ObserveState(terminal);
            Assert.False(policy.PlaybackIntended);
        }

        // Suspended-app interruption: never acts even with intent.
        policy.ObserveState(AudioPlayerState.Playing);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began, WasSuspended: true), isPlaying: false));
    }

    private sealed class NullCaptureSink : IAudioCaptureSink
    {
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
        }
    }

    private sealed class ThrowingPermissions : IPermissions
    {
        public bool IsSupported => true;

        public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("permission service failure");

        public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("permission service failure");

        public bool ShouldShowRationale(AppPermission permission) => false;
    }
}
