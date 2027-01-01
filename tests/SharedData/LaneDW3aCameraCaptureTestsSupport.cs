using Ravia.Camera;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW3aCameraCaptureTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW3aCameraCaptureTestsSupport
{
    /// <summary>Pre-capture (W1-era) session: implements only the original members plus counting event accessors.</summary>
    internal sealed class LegacySession(CameraCapabilities capabilities = CameraCapabilities.None) : ICameraSession
    {
        public int RecordingAdds { get; private set; }

        public int RecordingRemoves { get; private set; }

        public CameraState State { get; private set; } = CameraState.Idle;

        public CameraPreviewMode ActivePreviewMode => CameraPreviewMode.GpuViewport;

        public CameraFrameOrientation FrameOrientation => CameraFrameOrientation.Upright;

        public IGpuViewport? PreviewViewport => null;

        public INativeHostSurface? UnderlaySurface => null;

        CameraCapabilities ICameraSession.Capabilities => capabilities;

        public event Action<CameraState>? StateChanged { add { } remove { } }

        public event Action<BarcodeDetection>? BarcodeDetected { add { } remove { } }

        event Action<CameraRecordingResult>? ICameraSession.RecordingCompleted
        {
            add => RecordingAdds++;
            remove => RecordingRemoves++;
        }

        public ValueTask StartAsync(CancellationToken cancellationToken = default)
        {
            State = CameraState.Running;
            return ValueTask.CompletedTask;
        }

        public ValueTask StopAsync(CancellationToken cancellationToken = default)
        {
            State = CameraState.Paused;
            return ValueTask.CompletedTask;
        }

        public bool TrySetTorch(bool enabled) => false;

        public void Dispose()
        {
        }
    }
}
