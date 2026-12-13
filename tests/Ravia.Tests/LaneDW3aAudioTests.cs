using System.Runtime.InteropServices;
using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3a Pass 3 — Must-Fail #6 (sound effects, player, focus, idle) and #7 (microphone permission gate, PCM
/// dispatch, UI notifier, microphone arbitration with the camera).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aAudioTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ravia-lanedw3a-audio-" + Guid.NewGuid().ToString("N"));

    public LaneDW3aAudioTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- MF #6: sound effects ----

    [Fact]
    public async Task SoundEffects_RejectNew_RefusesVoiceBeyondPolyphony_AndUnloadedIds()
    {
        var audio = new InMemoryAudioService(maxPolyphony: 4);
        SoundEffectLoadResult tap = await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("tap.wav")));
        Assert.True(tap.Succeeded);
        Assert.Equal(SoundEffectLoadStatus.Loaded, tap.Status);

        for (int i = 0; i < 4; i++)
        {
            Assert.True(audio.SoundEffects.Play(tap.Id));
        }

        Assert.Equal(4, audio.SoundEffects.ActiveVoices);
        Assert.False(audio.SoundEffects.Play(tap.Id)); // MaxPolyphony + 1
        Assert.Equal(0, audio.SoundEffects.StolenCount);

        Assert.False(audio.SoundEffects.Play(new SoundEffectId(999)));
        Assert.False(audio.SoundEffects.Play(SoundEffectId.None));
        audio.SoundEffects.Unload(tap.Id);
        audio.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.False(audio.SoundEffects.Play(tap.Id));
    }

    [Fact]
    public async Task SoundEffects_StealOldest_ReusesOldestVoice()
    {
        var audio = new InMemoryAudioService(maxPolyphony: 2);
        audio.SoundEffects.VoicePolicy = SoundEffectVoicePolicy.StealOldest;
        SoundEffectId id = (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("tick.wav")))).Id;
        Assert.True(audio.SoundEffects.Play(id));
        audio.AdvanceTime(TimeSpan.FromMilliseconds(10));
        Assert.True(audio.SoundEffects.Play(id));
        Assert.True(audio.SoundEffects.Play(id));
        Assert.Equal(1, audio.SoundEffects.StolenCount);
        Assert.Equal(2, audio.SoundEffects.ActiveVoices);
    }

    [Fact]
    public void SoundEffectVoicePool_StealsOldestStream_ReleasesAndCopies()
    {
        var pool = new SoundEffectVoicePool(2);
        Assert.True(pool.TryAcquire(0, SoundEffectVoicePolicy.RejectNew, out int v0, out int stolen));
        Assert.Equal(0, stolen);
        pool.Commit(v0, 11, 100);
        Assert.True(pool.TryAcquire(5, SoundEffectVoicePolicy.RejectNew, out int v1, out _));
        pool.Commit(v1, 12, 200);
        Assert.False(pool.TryAcquire(10, SoundEffectVoicePolicy.RejectNew, out _, out _));
        Assert.True(pool.TryAcquire(10, SoundEffectVoicePolicy.StealOldest, out int v2, out stolen));
        Assert.Equal(11, stolen);
        Assert.Equal(v0, v2);
        pool.Commit(v2, 13, 300);

        Span<int> streams = stackalloc int[4];
        Assert.Equal(2, pool.CopyActiveStreams(10, streams));
        Assert.True(pool.ReleaseStream(12));
        Assert.False(pool.ReleaseStream(12));
        Assert.Equal(1, pool.ActiveCount(10));
        Assert.Equal(0, pool.ActiveCount(301));
        pool.Clear();
        Assert.Equal(0, pool.ActiveCount(0));
        Assert.Equal(1, new SoundEffectVoicePool(0).Capacity);
        Assert.Equal(32, new SoundEffectVoicePool(100).Capacity);
    }

    [Fact]
    public async Task SoundEffects_LoadStatuses_NotFoundUnsupportedAndTooLarge()
    {
        var audio = new InMemoryAudioService();
        Assert.Equal(SoundEffectLoadStatus.NotFound, (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Path.Combine(_dir, "missing.wav")))).Status);
        Assert.Equal(SoundEffectLoadStatus.UnsupportedFormat, (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("notes.txt")))).Status);

        // 6 s of 48 kHz stereo 16-bit PCM decodes to ~1.1 MiB, past the ~1 MiB SoundPool budget.
        audio.SoundEffects.DecodedBudgetBytes = SoundClipBudget.DefaultBudgetBytes;
        audio.SoundEffects.FormatProbe = static _ => (6_000_000, 48_000, 2);
        Assert.Equal(SoundEffectLoadStatus.TooLarge, (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("long.wav")))).Status);
        audio.SoundEffects.FormatProbe = static _ => (500_000, 48_000, 2);
        Assert.True((await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("short.wav")))).Succeeded);
    }

    [Fact]
    public void SoundClipBudget_SixSecondStereo48k_IsTooLarge()
    {
        Assert.Equal(1_152_000, SoundClipBudget.EstimateDecodedBytes(6_000_000, 48_000, 2));
        Assert.False(SoundClipBudget.Fits(6_000_000, 48_000, 2));
        Assert.True(SoundClipBudget.Fits(5_000_000, 48_000, 2));
        Assert.True(SoundClipBudget.Fits(10_000_000, 48_000, 1));
        Assert.Equal(0, SoundClipBudget.EstimateDecodedBytes(0, 48_000, 2));
    }

    [Fact]
    public void AudioClipSource_ValidatesFileUris()
    {
        string path = Clip("a.wav");
        AudioClipSource source = AudioClipSource.FromUri(new Uri(path));
        Assert.True(source.TryGetLocalPath(out string local));
        Assert.Equal(path, local);
        Assert.Equal(SoundEffectLoadStatus.Loaded, source.Validate());
        Assert.Equal(AudioClipSource.FromFile(path), source);
        Assert.Equal(SoundEffectLoadStatus.NotFound, AudioClipSource.FromUri(new Uri("https://example.com/a.wav")).Validate()); // clips are local only
        Assert.Equal(SoundEffectLoadStatus.NotFound, default(AudioClipSource).Validate());

        Assert.True(AudioMediaSource.FromUri(new Uri("https://example.com/a.mp3")) is { IsLocalFile: false });
        Assert.True(AudioMediaSource.FromFile(path).IsLocalFile);
        _ = Assert.Throws<ArgumentException>(() => AudioMediaSource.FromUri(new Uri("ftp://example.com/a.mp3")));
    }

    [Fact]
    public async Task SfxEngine_LazyStart_IdleStopAfterTwoSeconds_PlayCancelsDeadline()
    {
        var audio = new InMemoryAudioService();
        InMemorySoundEffects sfx = audio.SoundEffects;
        SoundEffectId id = (await sfx.LoadAsync(AudioClipSource.FromFile(Clip("tap.wav")))).Id;
        Assert.False(sfx.IsEngineRunning);

        Assert.True(sfx.Play(id));
        Assert.True(sfx.IsEngineRunning);
        Assert.Equal(1, sfx.EngineStartCount);

        // Voice ends at 200 ms → stop armed for 2.2 s; a play at 1.5 s cancels it.
        audio.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Assert.Equal(2200, sfx.IdlePolicy.StopDeadlineMs);
        audio.AdvanceTime(TimeSpan.FromMilliseconds(1200));
        Assert.True(sfx.Play(id));
        Assert.Equal(-1, sfx.IdlePolicy.StopDeadlineMs);
        Assert.Equal(1, sfx.EngineStartCount);

        audio.AdvanceTime(TimeSpan.FromMilliseconds(2100));
        Assert.True(sfx.IsEngineRunning);
        audio.AdvanceTime(TimeSpan.FromMilliseconds(200));
        Assert.False(sfx.IsEngineRunning);
        Assert.Equal(1, sfx.EngineStopCount);

        // A configuration change restarts only a running engine.
        Assert.False(sfx.SimulateConfigurationChange());
        Assert.True(sfx.Play(id));
        Assert.True(sfx.SimulateConfigurationChange());
        Assert.Equal(3, sfx.EngineStartCount);
        sfx.StopAll();
        Assert.Equal(0, sfx.ActiveVoices);
    }

    [Fact]
    public void SfxEngineIdlePolicy_PureRules()
    {
        var policy = new SfxEngineIdlePolicy();
        Assert.Equal(TimeSpan.FromSeconds(2), policy.IdleTimeout);
        Assert.True(policy.OnPlay(0));
        Assert.False(policy.OnPlay(10));
        Assert.Equal(-1, policy.OnVoiceFinished(1, 100));
        Assert.Equal(2100, policy.OnVoiceFinished(0, 100));
        Assert.False(policy.OnIdleDeadline(0, 2000));
        Assert.False(policy.OnIdleDeadline(1, 2100)); // a voice still playing keeps it alive
        Assert.True(policy.OnIdleDeadline(0, 2100));
        Assert.False(policy.IsRunning);
        Assert.False(policy.OnConfigurationChange(wasRunning: false));
        Assert.True(policy.OnPlay(3000));
        Assert.True(policy.OnConfigurationChange(wasRunning: true));
    }

    // ---- MF #6: player state machine + ticks ----

    [Fact]
    public async Task Player_PositionTicksOnlyWhilePlaying()
    {
        var audio = new InMemoryAudioService();
        using InMemoryAudioPlayer player = audio.CreatePlayer(new AudioPlayerOptions(TimeSpan.FromMilliseconds(250)));
        var states = new List<AudioPlayerState>();
        int positions = 0;
        player.StateChanged += states.Add;
        player.PositionChanged += _ => positions++;

        Assert.Equal(0, player.PendingTickCount);
        Assert.True(await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://example.com/stream.mp3"))));
        Assert.Equal(AudioPlayerState.Ready, player.State);
        Assert.Equal(0, player.PendingTickCount);
        audio.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.Equal(0, positions);

        player.Play();
        Assert.Equal(1, player.PendingTickCount);
        Assert.True(audio.Session.IsActive);
        Assert.Equal(AudioSessionCategory.Playback, audio.Session.Category);
        audio.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.Equal(4, positions);
        Assert.Equal(1.0, player.PositionSeconds, 3);

        player.SimulateBuffering(stalled: true);
        Assert.Equal(0, player.PendingTickCount);
        audio.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.Equal(4, positions);
        player.SimulateBuffering(stalled: false);

        player.Pause();
        Assert.Equal(0, player.PendingTickCount);
        audio.AdvanceTime(TimeSpan.FromSeconds(5));
        Assert.Equal(4, positions);

        player.Seek(179.5);
        player.Play();
        audio.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.Equal(AudioPlayerState.Ended, player.State);
        Assert.Equal(0, player.PendingTickCount);
        Assert.Equal(
            [AudioPlayerState.Opening, AudioPlayerState.Ready, AudioPlayerState.Playing, AudioPlayerState.Buffering,
             AudioPlayerState.Playing, AudioPlayerState.Paused, AudioPlayerState.Playing, AudioPlayerState.Ended],
            states);

        player.FailNextOpen = true;
        Assert.False(await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://example.com/bad.mp3"))));
        Assert.Equal(AudioPlayerState.Failed, player.State);
        Assert.NotNull(player.LastError);
    }

    [Fact]
    public void PlaybackTickGate_StartsOnPlayingStopsOtherwise()
    {
        var gate = new PlaybackTickGate(TimeSpan.FromMilliseconds(250));
        Assert.Equal(250, gate.IntervalMilliseconds);
        Assert.Equal(PlaybackTickTransition.None, gate.OnStateChanged(AudioPlayerState.Ready));
        Assert.Equal(PlaybackTickTransition.Start, gate.OnStateChanged(AudioPlayerState.Playing));
        Assert.Equal(PlaybackTickTransition.None, gate.OnStateChanged(AudioPlayerState.Playing));
        Assert.Equal(PlaybackTickTransition.Stop, gate.OnStateChanged(AudioPlayerState.Buffering));
        Assert.Equal(PlaybackTickTransition.Start, gate.OnStateChanged(AudioPlayerState.Playing));
        Assert.Equal(PlaybackTickTransition.Stop, gate.Reset());
        Assert.Equal(PlaybackTickTransition.None, gate.Reset());
        Assert.Equal(TimeSpan.FromMilliseconds(50), new AudioPlayerOptions(TimeSpan.FromMilliseconds(1)).EffectivePositionUpdateInterval);
        Assert.Equal(AudioPlayerOptions.DefaultPositionUpdateInterval, default(AudioPlayerOptions).EffectivePositionUpdateInterval);
    }

    // ---- MF #6: focus policy ----

    [Fact]
    public void AudioFocusCodes_MapAndroidValues()
    {
        Assert.Equal(AudioFocusChange.Gain, AudioFocusCodes.Map(1));
        Assert.Equal(AudioFocusChange.Loss, AudioFocusCodes.Map(-1));
        Assert.Equal(AudioFocusChange.LossTransient, AudioFocusCodes.Map(-2));
        Assert.Equal(AudioFocusChange.LossTransientCanDuck, AudioFocusCodes.Map(-3));
        Assert.Equal(AudioFocusChange.Unknown, AudioFocusCodes.Map(7));
        Assert.True(AudioFocusCodes.TryToInterruption(AudioFocusChange.Gain, out AudioInterruption gain));
        Assert.Equal(AudioInterruptionKind.Ended, gain.Kind);
        Assert.True(gain.ShouldResume);
        Assert.True(AudioFocusCodes.TryToInterruption(AudioFocusChange.LossTransientCanDuck, out AudioInterruption duck));
        Assert.Equal(AudioInterruptionKind.Duck, duck.Kind);
        Assert.False(AudioFocusCodes.TryToInterruption(AudioFocusChange.Unknown, out _));
    }

    [Fact]
    public async Task FocusPolicy_TransientLossPausesAndResumes_PermanentLossAndUserPauseDoNot()
    {
        var audio = new InMemoryAudioService();
        using InMemoryAudioPlayer player = audio.CreatePlayer();
        _ = await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://example.com/a.mp3")));
        player.Play();

        audio.SimulateFocusChange(AudioFocusCodes.LossTransient);
        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.True(player.FocusPolicy.ResumeArmed);
        audio.SimulateFocusChange(AudioFocusCodes.Gain);
        Assert.Equal(AudioPlayerState.Playing, player.State);

        // Duck to 20 % and restore.
        player.Volume = 0.5f;
        audio.SimulateFocusChange(AudioFocusCodes.LossTransientCanDuck);
        Assert.Equal(0.1f, player.Volume, 3);
        Assert.Equal(AudioPlayerState.Playing, player.State);
        audio.SimulateFocusChange(AudioFocusCodes.Gain);
        Assert.Equal(0.5f, player.Volume, 3);

        // A user pause during a transient loss disarms the resume.
        audio.SimulateFocusChange(AudioFocusCodes.LossTransient);
        player.Pause();
        audio.SimulateFocusChange(AudioFocusCodes.Gain);
        Assert.Equal(AudioPlayerState.Paused, player.State);

        // Permanent loss never resumes.
        player.Play();
        audio.SimulateFocusChange(AudioFocusCodes.Loss);
        Assert.Equal(AudioPlayerState.Paused, player.State);
        audio.SimulateFocusChange(AudioFocusCodes.Gain);
        Assert.Equal(AudioPlayerState.Paused, player.State);

        // iOS: interruption ended without ShouldResume stays paused; WasSuspended is ignored; unplugging pauses.
        player.Play();
        audio.SimulateInterruption(new AudioInterruption(AudioInterruptionKind.Began, false, WasSuspended: true));
        Assert.Equal(AudioPlayerState.Playing, player.State);
        audio.SimulateInterruption(new AudioInterruption(AudioInterruptionKind.Began, false, false));
        audio.SimulateInterruption(new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: false, false));
        Assert.Equal(AudioPlayerState.Paused, player.State);
        player.Play();
        audio.SimulateRouteChange(new AudioRouteChange(AudioRouteChangeReason.NewDeviceAvailable, AudioOutputPort.Headphones));
        Assert.Equal(AudioPlayerState.Playing, player.State);
        audio.SimulateRouteChange(new AudioRouteChange(AudioRouteChangeReason.OldDeviceUnavailable, AudioOutputPort.BuiltInSpeaker));
        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.False(player.FocusPolicy.ResumeArmed);
    }

    [Fact]
    public void FocusPolicy_PureDecisions()
    {
        var policy = new AudioFocusPolicy();
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began, false, false), isPlaying: false));
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, true, false), isPlaying: false));
        Assert.Equal(AudioFocusAction.Pause, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began, false, false), isPlaying: true));
        Assert.True(policy.ResumeArmed);
        policy.Reset();
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, true, false), isPlaying: false));
        Assert.Equal(AudioFocusAction.Duck, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Duck, false, false), isPlaying: true));
        Assert.True(policy.IsDucked);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Duck, false, false), isPlaying: true));
        Assert.Equal(AudioFocusAction.Unduck, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, true, false), isPlaying: true));
        Assert.Equal(AudioFocusAction.None, policy.OnFocusChange(AudioFocusChange.Unknown, true));
        Assert.Equal(AudioFocusAction.None, policy.OnRouteChange(new AudioRouteChange(AudioRouteChangeReason.CategoryChange, AudioOutputPort.Unknown), true));
    }

    // ---- MF #6: Now Playing binder ----

    [Fact]
    public async Task NowPlayingBinder_MapsCommands_PublishesState_DisposeUnsubscribes()
    {
        var audio = new InMemoryAudioService();
        using InMemoryAudioPlayer player = audio.CreatePlayer();
        _ = await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://example.com/a.mp3")));
        var binder = new NowPlayingBinder(audio.NowPlaying, player, new NowPlayingInfo("Song", "Artist"), RemoteCommands.Transport | RemoteCommands.NextTrack);
        int next = 0;
        binder.NextTrackRequested += () => next++;
        Assert.Equal(1, audio.NowPlaying.SubscriberCount);
        Assert.Equal(180, audio.NowPlaying.Current!.Value.DurationSeconds);
        Assert.Equal(0f, audio.NowPlaying.Current!.Value.PlaybackRate);

        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.Play)));
        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.Equal(1f, audio.NowPlaying.Current!.Value.PlaybackRate);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.TogglePlayPause)));
        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.TogglePlayPause)));
        Assert.Equal(AudioPlayerState.Playing, player.State);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.ChangePlaybackPosition, PositionSeconds: 42)));
        Assert.Equal(42, player.PositionSeconds, 3);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.SkipForward, IntervalSeconds: 10)));
        Assert.Equal(52, player.PositionSeconds, 3);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.SkipBackward)));
        Assert.Equal(37, player.PositionSeconds, 3);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.NextTrack)));
        Assert.Equal(1, next);
        Assert.False(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.PreviousTrack))); // not enabled
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.Pause)));
        Assert.Equal(AudioPlayerState.Paused, player.State);
        Assert.True(audio.SimulateRemoteCommand(new RemoteCommandEvent(RemoteCommands.Stop)));
        Assert.Equal(AudioPlayerState.Ready, player.State);

        binder.Dispose();
        binder.Dispose();
        Assert.Equal(0, audio.NowPlaying.SubscriberCount);
        Assert.Equal(RemoteCommands.None, audio.NowPlaying.EnabledCommands);
        Assert.Null(audio.NowPlaying.Current);
        int updates = audio.NowPlaying.UpdateCount;
        player.Play();
        Assert.Equal(updates, audio.NowPlaying.UpdateCount);
    }

    // ---- MF #7: permission gate ----

    [Fact]
    public async Task MicGate_DeniedPermissions_ReturnsPermissionDenied_WithoutNativeFallback()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        var permissions = new InMemoryPermissions();
        permissions.SetStatus(AppPermission.Microphone, AppPermissionStatus.Denied);
        permissions.SetRequestResult(AppPermission.Microphone, AppPermissionStatus.Denied);
        audio.Microphone.Permissions = permissions;
        var sink = new CountingSink();

        Assert.Equal(AudioCaptureStatus.PermissionDenied, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(0, audio.Microphone.NativeFallbackCalls);
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);

        permissions.SetStatus(AppPermission.Microphone, AppPermissionStatus.Restricted);
        Assert.Equal(AudioCaptureStatus.PermissionDenied, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(0, audio.Microphone.NativeFallbackCalls);

        permissions.SetStatus(AppPermission.Microphone, AppPermissionStatus.Granted);
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(0, audio.Microphone.NativeFallbackCalls);
        await audio.Microphone.StopAsync();
    }

    [Fact]
    public async Task MicGate_UnsupportedPermissions_UsesNativeFallback()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        audio.Microphone.Permissions = new InMemoryPermissions { IsSupported = false };
        var sink = new CountingSink();
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(1, audio.Microphone.NativeFallbackCalls);
        await audio.Microphone.StopAsync();

        audio.DenyMicrophone = true;
        Assert.Equal(AudioCaptureStatus.PermissionDenied, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(2, audio.Microphone.NativeFallbackCalls);

        // No permissions service at all → fallback; Unavailable status → fallback.
        audio.DenyMicrophone = false;
        audio.Microphone.Permissions = null;
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(3, audio.Microphone.NativeFallbackCalls);
        await audio.Microphone.StopAsync();

        var unavailable = new InMemoryPermissions();
        unavailable.SetStatus(AppPermission.Microphone, AppPermissionStatus.Unavailable);
        Assert.True(await MicrophonePermissionGate.EnsureAsync(unavailable, static _ => ValueTask.FromResult(true), default));
        Assert.True(MicrophonePermissionGate.IsGranted(AppPermissionStatus.Limited));
        Assert.False(MicrophonePermissionGate.IsGranted(AppPermissionStatus.Denied));

        audio.Microphone.SimulateUnavailable = true;
        Assert.Equal(AudioCaptureStatus.Unavailable, await audio.Microphone.StartStreamAsync(default, sink));
    }

    // ---- MF #7: dispatch ----

    [Fact]
    public unsafe void Dispatcher_DeliversExactByteCount_AndSwallowsSinkExceptions()
    {
        var sink = new CountingSink();
        var meter = new AudioLevelMeter();
        void* data = NativeMemory.AllocZeroed(1024 * 2 * 4);
        try
        {
            Assert.True(AudioCaptureDispatcher.Dispatch(sink, meter, data, 1024, 2, 48_000, AudioSampleFormat.Float32, 7, 1));
            Assert.Equal(1024 * 2 * 4, sink.LastBytes);
            Assert.Equal(1024, sink.LastInfo.FrameCount);
            Assert.Equal(48_000, sink.LastInfo.SampleRate);
            Assert.Equal(1, meter.UpdateCount);

            Assert.True(AudioCaptureDispatcher.Dispatch(sink, meter, data, 1024, 1, 16_000, AudioSampleFormat.Int16, 8, 2));
            Assert.Equal(1024 * 2, sink.LastBytes);

            long faults = AudioCaptureDispatcher.SinkFaultCount;
            var throwing = new ThrowingSink();
            Assert.True(AudioCaptureDispatcher.Dispatch(throwing, meter, data, 256, 1, 48_000, AudioSampleFormat.Int16, 9, 3)); // swallowed
            Assert.Equal(faults + 1, AudioCaptureDispatcher.SinkFaultCount);
            Assert.True(AudioCaptureDispatcher.Dispatch(null, meter, data, 256, 1, 48_000, AudioSampleFormat.Int16, 9, 3)); // meter only
            Assert.Equal(4, meter.UpdateCount);
            Assert.False(AudioCaptureDispatcher.Dispatch(sink, meter, data, 0, 1, 48_000, AudioSampleFormat.Int16, 9, 3));
            Assert.False(AudioCaptureDispatcher.Dispatch(sink, meter, new byte[10], new AudioBufferInfo(16, 1, 48_000, AudioSampleFormat.Int16, 0, 0)));
            Assert.False(AudioCaptureDispatcher.Dispatch(sink, meter, null, 256, 1, 48_000, AudioSampleFormat.Int16, 9, 3));
        }
        finally
        {
            NativeMemory.Free(data);
        }
    }

    [Theory]
    [InlineData(AudioSampleFormat.Int16, 1)]
    [InlineData(AudioSampleFormat.Float32, 2)]
    public async Task Capture_SineWave_RmsIsPoint707(AudioSampleFormat format, int channels)
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        var sink = new CountingSink();
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(new AudioCaptureOptions(48_000, channels, format, 960), sink));
        Assert.True(audio.Microphone.PumpSine(1000, 1f, 4800));
        Assert.InRange(audio.Microphone.Level.Rms, 0.697f, 0.717f);
        Assert.InRange(audio.Microphone.Level.Peak, 0.99f, 1.0f);
        Assert.InRange(audio.Microphone.Level.RmsDecibels, -3.2f, -2.8f);
        Assert.Equal(4800 * channels * AudioCaptureOptions.BytesPerSample(format), sink.LastBytes);
        Assert.Equal(1, sink.LastInfo.Sequence);
        await audio.Microphone.StopAsync();
        Assert.Equal(0f, audio.Microphone.Level.Rms);
        Assert.False(audio.Microphone.PumpSine(1000, 1f, 480));
    }

    [Fact]
    public void CaptureOptions_Normalize_ClampsValues()
    {
        AudioCaptureOptions n = new AudioCaptureOptions(1, 9, (AudioSampleFormat)9, 1).Normalize();
        Assert.Equal(8_000, n.SampleRate);
        Assert.Equal(1, n.Channels);
        Assert.Equal(AudioSampleFormat.Int16, n.Format);
        Assert.Equal(128, n.BufferFrames);
        Assert.Equal(48_000, default(AudioCaptureOptions).Normalize().SampleRate);
        Assert.Equal(4096, new AudioBufferInfo(1024, 2, 48_000, AudioSampleFormat.Int16, 0, 0).ByteCount);
    }

    // ---- MF #7: UI notifier ----

    [Fact]
    public void UiNotifier_ThousandWorkerSignals_ExactlyOnePost_RunsOnPosterThread_RateLimited()
    {
        var audio = new InMemoryAudioService { ManualPoster = new ManualUiPoster() };
        var owner = new object();
        int uiCalls = 0;
        int uiThread = -1;
        using AudioUiNotifier notifier = audio.CreateUiNotifier(owner, o =>
        {
            Assert.Same(owner, o);
            uiCalls++;
            uiThread = Environment.CurrentManagedThreadId;
        });

        var worker = new Thread(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                _ = notifier.Signal();
            }
        });
        worker.Start();
        worker.Join();

        Assert.Equal(1, audio.ManualPoster.PostCount);
        Assert.Equal(1, notifier.PostCount);
        Assert.True(notifier.IsPending);
        Assert.Equal(0, uiCalls);

        Assert.Equal(1, audio.ManualPoster.Drain());
        Assert.Equal(1, uiCalls);
        Assert.Equal(Environment.CurrentManagedThreadId, uiThread);
        Assert.Equal(audio.ManualPoster.LastDrainThreadId, uiThread);
        Assert.False(notifier.IsPending);

        // Drained but < 33 ms later: still refused.
        audio.AdvanceTime(TimeSpan.FromMilliseconds(32));
        Assert.False(notifier.Signal());
        audio.AdvanceTime(TimeSpan.FromMilliseconds(1));
        Assert.True(notifier.Signal());
        Assert.Equal(2, audio.ManualPoster.PostCount);

        // ≥ 33 ms but not drained: refused.
        audio.AdvanceTime(TimeSpan.FromMilliseconds(100));
        Assert.False(notifier.Signal());
        notifier.Dispose();
        Assert.Equal(1, audio.ManualPoster.Drain());
        Assert.Equal(1, uiCalls); // disposed before drain → the queued run is a no-op
        Assert.False(notifier.Signal());
    }

    [Fact]
    public void UiNotifier_PosterRefusal_ResetsPending()
    {
        long now = 1000;
        bool accept = false;
        int runs = 0;
        var notifier = new AudioUiNotifier(new object(), _ => runs++, a =>
        {
            if (accept)
            {
                a();
            }

            return accept;
        }, () => now);
        Assert.False(notifier.Signal());
        Assert.False(notifier.IsPending);
        accept = true;
        Assert.True(notifier.Signal());
        Assert.Equal(1, runs);
        _ = Assert.Throws<ArgumentNullException>(() => new AudioUiNotifier(null!, _ => { }, _ => true));
    }

    [Fact]
    public void AudioMainThread_PostsThroughCapturedContext_ThenHostThenInline()
    {
        var inline = new AudioMainThread();
        int ran = 0;
        SynchronizationContext? previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            inline = new AudioMainThread();
            Assert.False(inline.HasContext);
            Assert.True(inline.Post(() => ran++));
            Assert.Equal(1, ran);
            inline.RequestFrame(); // no context → no-op

            var ctx = new QueueingContext();
            SynchronizationContext.SetSynchronizationContext(ctx);
            inline.CaptureCurrentContext();
            Assert.True(inline.HasContext);
            Assert.True(inline.Post(() => ran++));
            Assert.Equal(1, ran);
            inline.RequestFrame();
            inline.RequestFrame(); // coalesced
            Assert.Equal(2, ctx.Count);
            ctx.Drain();
            Assert.Equal(2, ran);
            inline.RequestFrame();
            Assert.Equal(1, ctx.Count);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    // ---- MF #7: arbiter (audio half) ----

    [Fact]
    public async Task MicrophoneArbiter_CameraRecordingWithAudio_MakesAudioCaptureBusy_UntilRelease()
    {
        var arbiter = new MicrophoneArbiter();
        var camera = new InMemoryCameraService { Arbiter = arbiter, OutputDirectory = _dir };
        using var session = (InMemoryCameraSession)camera.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video });
        await session.StartAsync();
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = arbiter;
        var sink = new CountingSink();

        // Recording without audio never acquires the microphone.
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        await audio.Microphone.StopAsync();
        _ = await session.StopRecordingAsync();

        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.Equal(AudioCaptureStatus.Busy, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
        _ = await session.StopRecordingAsync();

        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);
        Assert.Equal(AudioCaptureStatus.Busy, await audio.Microphone.StartStreamAsync(default, sink)); // already streaming
        Assert.Equal(CameraCaptureStatus.MicrophoneBusy, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));

        // A playback start while the mic streams does not switch the session to Playback.
        using InMemoryAudioPlayer player = audio.CreatePlayer();
        _ = await player.OpenAsync(AudioMediaSource.FromFile(Clip("a.mp3")));
        player.Play();
        Assert.False(audio.Session.IsActive);

        audio.Microphone.SimulateFailure();
        Assert.Equal(AudioCaptureState.Failed, audio.Microphone.State);
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        await audio.Microphone.StopAsync();
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
    }

    // ---- Service surface ----

    [Fact]
    public async Task Services_UnsupportedFallbacks_AndPluginRegistration()
    {
        IAudioService unsupported = UnsupportedAudioService.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.Equal(SoundEffectLoadStatus.Unsupported, (await unsupported.SoundEffects.LoadAsync(AudioClipSource.FromFile(Clip("x.wav")))).Status);
        Assert.False(unsupported.SoundEffects.Play(new SoundEffectId(1)));
        Assert.False(unsupported.NowPlaying.IsSupported);
        Assert.Equal(AudioCaptureStatus.Unavailable, await unsupported.Microphone.StartStreamAsync(default, new CountingSink()));
        Assert.False(await unsupported.Session.ActivateAsync(AudioSessionCategory.Playback));
        using IAudioPlayer player = unsupported.CreatePlayer();
        Assert.False(await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://example.com/a.mp3"))));

        var bridge = new RaviaBridgeServices();
        Assert.False(bridge.GetAudio().IsSupported);
        var audio = new InMemoryAudioService();
        bridge.RegisterOrUpdateDefault<IAudioService>(audio, ownsLifetime: false);
        Assert.Same(audio, bridge.GetAudio());
    }

    private string Clip(string name)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }

    private sealed class CountingSink : IAudioCaptureSink
    {
        public int LastBytes { get; private set; }

        public AudioBufferInfo LastInfo { get; private set; }

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            LastBytes = interleavedPcm.Length;
            LastInfo = info;
        }
    }

    private sealed class ThrowingSink : IAudioCaptureSink
    {
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info) =>
            throw new InvalidOperationException("sink failure");
    }

    private sealed class QueueingContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public int Count => _queue.Count;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public void Drain()
        {
            while (_queue.TryDequeue(out (SendOrPostCallback Callback, object? State) item))
            {
                item.Callback(item.State);
            }
        }
    }
}
