using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Video.Web;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bAudioTests
{
    private sealed class CapturingSink : IAudioCaptureSink
    {
        public int BufferCount;
        public int LastByteCount;
        public AudioBufferInfo LastInfo;

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            BufferCount++;
            LastByteCount = interleavedPcm.Length;
            LastInfo = info;
        }
    }

    // MF-3: SFX SoundEffectVoicePool (RejectNew / StealOldest), SoundClipBudget (TooLarge), SfxEngineIdlePolicy
    [Fact]
    public async Task SoundEffects_EnforcesVoicePoolBudgetAndIdleSuspend()
    {
        using var interop = new InMemoryWebAudioInterop();
        interop.ConfigureClip("/sfx/tap.wav", decodedBytes: 8_192, durationMs: 200);
        interop.ConfigureClip("/sfx/huge.wav", decodedBytes: SoundClipBudget.DefaultBudgetBytes + 4096, durationMs: 5000);
        interop.MarkUrlNotFound("/sfx/missing.wav");

        var opts = new WebAudioOptions
        {
            MaxPolyphony = 2,
            VoicePolicy = SoundEffectVoicePolicy.RejectNew,
            SoundEffectIdleTimeout = TimeSpan.FromMilliseconds(500),
        };
        using var service = new BrowserAudioService(interop, opts);

        SoundEffectLoadResult ok = await service.SoundEffects.LoadAsync(WebAudioClipSource.FromUrl("/sfx/tap.wav"));
        SoundEffectLoadResult huge = await service.SoundEffects.LoadAsync(WebAudioClipSource.FromUrl("/sfx/huge.wav"));
        SoundEffectLoadResult missing = await service.SoundEffects.LoadAsync(WebAudioClipSource.FromUrl("/sfx/missing.wav"));

        Assert.True(ok.Succeeded);
        Assert.Equal(SoundEffectLoadStatus.TooLarge, huge.Status);
        Assert.Equal(SoundEffectLoadStatus.NotFound, missing.Status);

        Assert.True(service.SoundEffects.Play(ok.Id));
        Assert.True(service.SoundEffects.Play(ok.Id));
        Assert.False(service.SoundEffects.Play(ok.Id)); // RejectNew when 2/2 busy
        Assert.Equal(2, service.SoundEffects.ActiveVoices);
        Assert.False(interop.IsAudioContextSuspended);

        // Advance past clip duration -> voices end, JS one-shot idle timer armed automatically;
        // advance past idle timeout -> AudioContext suspends automatically (0.0% idle CPU)!
        interop.AdvanceMilliseconds(250);
        Assert.Equal(0, service.SoundEffects.ActiveVoices);
        Assert.False(interop.IsAudioContextSuspended);
        interop.AdvanceMilliseconds(600);
        Assert.True(interop.IsAudioContextSuspended);
        Assert.True(interop.SuspendCount >= 1);

        // StealOldest policy
        using var stealService = new BrowserAudioService(
            interop,
            new WebAudioOptions { MaxPolyphony = 1, VoicePolicy = SoundEffectVoicePolicy.StealOldest });
        SoundEffectLoadResult stealClip = await stealService.SoundEffects.LoadAsync(WebAudioClipSource.FromUrl("/sfx/tap.wav"));
        Assert.True(stealService.SoundEffects.Play(stealClip.Id));
        Assert.True(stealService.SoundEffects.Play(stealClip.Id)); // steals oldest cleanly
        Assert.Equal(1, stealService.SoundEffects.ActiveVoices);
    }

    // MF-3: Streaming player (WebAudioMediaSource relative & asset:// URLs, PlaybackTickGate 0% idle when paused,
    // NowPlayingBinder remote commands, and __raviaMediaSessionOwner isolation with Video)
    [Fact]
    public async Task StreamingPlayer_MediaSourceNormalizationTickGateAndNowPlayingBinder()
    {
        using var interop = new InMemoryWebAudioInterop();
        var bridge = new RaviaBridgeServices();
        int wakeups = 0;
        bridge.UseWebAudio(new WebAudioOptions { EnableMediaSession = true, PauseOnPageHidden = true }, interop);
        bridge.SetWebAudioAfterEventCallback(() => wakeups++);

        IAudioService audio = bridge.GetAudio();
        Assert.True(audio.IsSupported);

        using IAudioPlayer player = audio.CreatePlayer(new AudioPlayerOptions(TimeSpan.FromMilliseconds(100)));
        var browserPlayer = Assert.IsType<BrowserAudioPlayer>(player);

        // Relative URL normalization via WebAudioMediaSource.FromUrl
        AudioMediaSource relSource = WebAudioMediaSource.FromUrl("/audio/track.mp3");
        Assert.True(await player.OpenAsync(relSource));
        Assert.Equal("/audio/track.mp3", interop.GetPlayerUrl(browserPlayer.PlayerId));
        Assert.Equal(AudioPlayerState.Ready, player.State);
        Assert.False(browserPlayer.IsPositionTicking);

        double lastPos = -1;
        player.PositionChanged += p => lastPos = p;

        // While paused/ready, simulated position ticks are ignored (PlaybackTickGate = off)
        interop.SimulatePlayerPosition(browserPlayer.PlayerId, 5.0);
        Assert.Equal(-1, lastPos);

        // NowPlayingBinder remote transport commands drive player
        using var binder = new NowPlayingBinder(
            audio.NowPlaying,
            player,
            new NowPlayingInfo("Ravia Symphony", Artist: "Ravia Orchestra", DurationSeconds: 120));
        Assert.Equal("Ravia Symphony", interop.LastNowPlayingTitle);
        Assert.Equal("audio", interop.MediaSessionOwner);

        interop.SimulateRemoteCommand(RemoteCommands.Play);
        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.True(browserPlayer.IsPositionTicking);
        Assert.True(wakeups > 0);

        interop.SimulatePlayerPosition(browserPlayer.PlayerId, 12.5);
        Assert.Equal(12.5, lastPos, precision: 2);

        // Scrub via remote MediaSession command
        interop.SimulateRemoteCommand(RemoteCommands.ChangePlaybackPosition, 42.0);
        Assert.Equal(42.0, player.PositionSeconds, precision: 2);

        // Video unmount must NOT wipe Audio's MediaSession when owned by 'audio'
        using var videoInterop = new InMemoryWebVideoInterop { MediaSessionOwner = "audio" };
        videoInterop.DetachPlayer(99u);
        Assert.Equal("audio", videoInterop.MediaSessionOwner);

        // Page visibility hidden pauses when PauseOnPageHidden=true, and resumes on visible
        interop.SimulateVisibilityChange(hidden: true);
        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.False(browserPlayer.IsPositionTicking);
        interop.SimulateVisibilityChange(hidden: false);
        Assert.Equal(AudioPlayerState.Playing, player.State);

        // Explicit pause turns tick gate off
        player.Pause();
        Assert.False(browserPlayer.IsPositionTicking);
    }

    // MF-3 & MF-5: AudioWorklet PCM dispatch via MemoryView updates AudioLevelMeter at 0 B steady-state GC
    [Fact]
    public async Task MicrophoneCapture_DispatchesPcmAndReleasesArbiterCleanly()
    {
        using var interop = new InMemoryWebAudioInterop();
        using var service = new BrowserAudioService(interop);
        var sink = new CapturingSink();

        try
        {
            AudioCaptureStatus started = await service.Microphone.StartStreamAsync(
                new AudioCaptureOptions(SampleRate: 48000, Channels: 1, Format: AudioSampleFormat.Int16, BufferFrames: 256),
                sink);
            Assert.Equal(AudioCaptureStatus.Started, started);
            Assert.Equal(AudioCaptureState.Streaming, service.Microphone.State);
            Assert.Equal(MicrophoneClient.AudioCapture, MicrophoneArbiter.Shared.Owner);

            // Prepare a non-silent Int16 PCM buffer (256 frames * 2 bytes = 512 bytes)
            byte[] pcm = new byte[256 * 2];
            for (int i = 0; i < 256; i++)
            {
                short sample = (short)(i % 2 == 0 ? 16000 : -16000);
                pcm[i * 2] = (byte)(sample & 0xFF);
                pcm[(i * 2) + 1] = (byte)((sample >> 8) & 0xFF);
            }

            // Warm up once, then verify 0 B steady-state GC on PCM dispatch!
            interop.SimulateMicPcm(pcm, frameCount: 256, sampleRate: 48000, channels: 1);
            Assert.Equal(1, sink.BufferCount);
            Assert.True(service.Microphone.Level.Peak > 0.4f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
            {
                interop.SimulateMicPcm(pcm, frameCount: 256, sampleRate: 48000, channels: 1);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
            Assert.Equal(21, sink.BufferCount);
            Assert.Equal(512, sink.LastByteCount);

            await service.Microphone.StopAsync();
            Assert.Equal(AudioCaptureState.Idle, service.Microphone.State);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);

            // Cancelled StartStreamAsync must reset State back to Idle and leave MicrophoneArbiter free
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                _ = await service.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink, cts.Token));
            Assert.Equal(AudioCaptureState.Idle, service.Microphone.State);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
        }
        finally
        {
            await service.Microphone.StopAsync();
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
        }
    }
}
