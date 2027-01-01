using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Xunit;
using static Ravia.Tests.LaneDW3aAudioTestsSupport;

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

    private string Clip(string name)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }
}
