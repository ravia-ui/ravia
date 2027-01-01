using Ravia.Bridge;
using Xunit;

namespace Ravia.Camera.Tests;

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

    // ---- L1 / M1: exclusive arbitration — one owner's release never frees a microphone another instance uses ----

    [Fact]
    public async Task MicrophoneArbiter_SecondCameraSessionWithAudio_IsMicrophoneBusy_AndFirstReleaseIsClean()
    {
        var arbiter = new MicrophoneArbiter();
        Assert.True(arbiter.TryAcquire(MicrophoneClient.CameraRecording));
        Assert.False(arbiter.TryAcquire(MicrophoneClient.CameraRecording)); // not re-entrant
        Assert.False(arbiter.Release(MicrophoneClient.AudioCapture));
        Assert.True(arbiter.Release(MicrophoneClient.CameraRecording));
        Assert.False(arbiter.Release(MicrophoneClient.CameraRecording)); // double release is a no-op

        var service = new InMemoryCameraService { Arbiter = arbiter, OutputDirectory = _dir };
        var video = new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video };
        using var first = (InMemoryCameraSession)service.CreateSession(video);
        using var second = (InMemoryCameraSession)service.CreateSession(video);
        await first.StartAsync();
        await second.StartAsync();

        Assert.Equal(CameraCaptureStatus.Succeeded, await first.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.Equal(CameraCaptureStatus.MicrophoneBusy, await second.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.False(second.IsRecording);
        Assert.Equal(MicrophoneClient.CameraRecording, arbiter.Owner);

        _ = await first.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        Assert.Equal(CameraCaptureStatus.Succeeded, await second.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        _ = await second.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
    }
}
