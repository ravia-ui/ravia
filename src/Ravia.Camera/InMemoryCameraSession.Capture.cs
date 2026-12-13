using System.Globalization;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Camera;

public sealed partial class InMemoryCameraService
{
    /// <summary>Capabilities granted to sessions (intersected with each session's <see cref="CameraOptions.CaptureModes"/>).</summary>
    public CameraCapabilities Capabilities { get; set; } =
        CameraCapabilities.Photo | CameraCapabilities.Video | CameraCapabilities.VideoWithAudio |
        CameraCapabilities.LensSwitching | CameraCapabilities.Flash;

    /// <summary>Microphone arbiter used for recordings with audio (default <see cref="MicrophoneArbiter.Shared"/>).</summary>
    public MicrophoneArbiter Arbiter { get; set; } = MicrophoneArbiter.Shared;

    /// <summary>Cache directory for default capture outputs (<c>null</c> = process temp directory).</summary>
    public string? OutputDirectory { get; set; }

    internal ReadOnlySpan<CameraDeviceInfo> Devices => _devices;
}

/// <summary>Photo/video capture and lens switching for the deterministic <see cref="InMemoryCameraSession"/>.</summary>
public sealed partial class InMemoryCameraSession
{
    private string? _activeDeviceId;
    private RecordingState? _recording;

    /// <inheritdoc />
    public event Action<CameraRecordingResult>? RecordingCompleted;

    /// <inheritdoc />
    public CameraCapabilities Capabilities
    {
        get
        {
            CameraCapabilities granted = _owner.Capabilities;
            CameraCaptureModes modes = Options.CaptureModes;
            CameraCapabilities caps = granted & CameraCapabilities.LensSwitching;
            if ((modes & CameraCaptureModes.Photo) != 0)
            {
                caps |= granted & (CameraCapabilities.Photo | CameraCapabilities.Flash);
            }

            if ((modes & CameraCaptureModes.Video) != 0)
            {
                caps |= granted & (CameraCapabilities.Video | CameraCapabilities.VideoWithAudio);
            }

            return caps;
        }
    }

    /// <inheritdoc />
    public string? ActiveDeviceId => _activeDeviceId;

    /// <inheritdoc />
    public bool IsRecording => _recording is not null;

    /// <summary>Number of successful <see cref="SwitchDeviceAsync"/> calls.</summary>
    public int SwitchCount { get; private set; }

    /// <summary>Number of successful <see cref="CapturePhotoAsync"/> calls.</summary>
    public int PhotoCount { get; private set; }

    /// <summary>Most recent finished recording, or <c>null</c>.</summary>
    public CameraRecordingResult? LastRecording { get; private set; }

    /// <summary>Options of the active recording (default when idle).</summary>
    public CameraRecordingOptions ActiveRecordingOptions => _recording?.Options ?? default;

    /// <inheritdoc />
    public ValueTask<CameraPhotoResult> CapturePhotoAsync(CameraPhotoOptions options = default, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((Capabilities & CameraCapabilities.Photo) == 0)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.Unsupported, null, 0, 0, default));
        }

        if (_disposed || State != CameraState.Running)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.NotRunning, null, 0, 0, default));
        }

        string path = CameraCapturePaths.Resolve(options.OutputPath, _owner.OutputDirectory, CameraCapturePaths.PhotoExtension(options.Format));
        int width = (int)Options.TargetWidth;
        int height = (int)Options.TargetHeight;
        WriteDeterministicFile(path, $"ravia-inmemory-photo {width}x{height} {options.Format} flash={options.Flash} device={_activeDeviceId}");
        PhotoCount++;
        return new(new CameraPhotoResult(CameraCaptureStatus.Succeeded, path, width, height, FrameOrientation));
    }

    /// <inheritdoc />
    public ValueTask<CameraCaptureStatus> StartRecordingAsync(CameraRecordingOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CameraCapabilities caps = Capabilities;
        if ((caps & CameraCapabilities.Video) == 0 ||
            (options.IncludeAudio && (caps & CameraCapabilities.VideoWithAudio) == 0))
        {
            return new(CameraCaptureStatus.Unsupported);
        }

        if (_disposed || State != CameraState.Running)
        {
            return new(CameraCaptureStatus.NotRunning);
        }

        if (_recording is not null)
        {
            return new(CameraCaptureStatus.Busy);
        }

        // D26: recording with audio takes the microphone first-owner-wins; without audio it never touches it.
        if (options.IncludeAudio && !_owner.Arbiter.TryAcquire(MicrophoneClient.CameraRecording))
        {
            return new(CameraCaptureStatus.MicrophoneBusy);
        }

        string path = CameraCapturePaths.Resolve(options.OutputPath, _owner.OutputDirectory, CameraCapturePaths.VideoExtension);
        _recording = new RecordingState(options, path);
        return new(CameraCaptureStatus.Succeeded);
    }

    /// <inheritdoc />
    public ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _recording is null
            ? new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None))
            : new(FinishRecording(CameraRecordingStopReason.Requested));
    }

    /// <inheritdoc />
    public ValueTask<bool> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed ||
            _recording is not null ||
            (Capabilities & CameraCapabilities.LensSwitching) == 0 ||
            !TryFindDevice(_owner, deviceId, out _))
        {
            return new(false);
        }

        _activeDeviceId = deviceId;
        SwitchCount++;
        return new(true);
    }

    /// <summary>
    /// Simulates a platform fault (for example an unsupported stream configuration after a lens switch): ends any
    /// recording with <see cref="CameraRecordingStopReason.Interrupted"/> and transitions to <see cref="CameraState.Faulted"/>.
    /// </summary>
    public void SimulateFault()
    {
        if (_disposed)
        {
            return;
        }

        InterruptRecording();
        TransitionTo(CameraState.Faulted);
    }

    /// <summary>
    /// Advances the simulated recording clock (and written size); auto-stops with
    /// <see cref="CameraRecordingStopReason.MaxDurationReached"/> / <see cref="CameraRecordingStopReason.MaxFileSizeReached"/>
    /// when a limit is hit. Returns <c>true</c> when the recording finished.
    /// </summary>
    public bool SimulateRecordingElapsed(TimeSpan elapsed, long writtenBytes = 0)
    {
        RecordingState? rec = _recording;
        if (rec is null)
        {
            return false;
        }

        rec.Elapsed += elapsed;
        rec.Bytes += Math.Max(0L, writtenBytes);
        if (rec.Options.MaxDuration > TimeSpan.Zero && rec.Elapsed >= rec.Options.MaxDuration)
        {
            rec.Elapsed = rec.Options.MaxDuration;
            _ = FinishRecording(CameraRecordingStopReason.MaxDurationReached);
            return true;
        }

        if (rec.Options.MaxFileSizeBytes > 0 && rec.Bytes >= rec.Options.MaxFileSizeBytes)
        {
            _ = FinishRecording(CameraRecordingStopReason.MaxFileSizeReached);
            return true;
        }

        return false;
    }

    private static string? ResolveInitialDevice(InMemoryCameraService owner, CameraOptions options)
    {
        if (options.DeviceId is not null && TryFindDevice(owner, options.DeviceId, out _))
        {
            return options.DeviceId;
        }

        foreach (CameraDeviceInfo device in owner.Devices)
        {
            if (device.Facing == options.Facing)
            {
                return device.DeviceId;
            }
        }

        return owner.Devices.Length > 0 ? owner.Devices[0].DeviceId : null;
    }

    private static bool TryFindDevice(InMemoryCameraService owner, string? deviceId, out CameraDeviceInfo info)
    {
        foreach (CameraDeviceInfo device in owner.Devices)
        {
            if (string.Equals(device.DeviceId, deviceId, StringComparison.Ordinal))
            {
                info = device;
                return true;
            }
        }

        info = default;
        return false;
    }

    private static void WriteDeterministicFile(string path, string payload) =>
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(payload));

    private void InterruptRecording()
    {
        if (_recording is not null)
        {
            _ = FinishRecording(CameraRecordingStopReason.Interrupted);
        }
    }

    private CameraRecordingResult FinishRecording(CameraRecordingStopReason reason)
    {
        RecordingState rec = _recording!;
        _recording = null;
        if (rec.Options.IncludeAudio)
        {
            _ = _owner.Arbiter.Release(MicrophoneClient.CameraRecording);
        }

        WriteDeterministicFile(
            rec.Path,
            string.Create(CultureInfo.InvariantCulture, $"ravia-inmemory-video {rec.Elapsed.TotalMilliseconds}ms audio={rec.Options.IncludeAudio}"));
        var result = new CameraRecordingResult(CameraCaptureStatus.Succeeded, rec.Path, rec.Elapsed, reason);
        LastRecording = result;
        RecordingCompleted?.Invoke(result);
        return result;
    }

    private sealed class RecordingState(CameraRecordingOptions options, string path)
    {
        public CameraRecordingOptions Options { get; } = options;
        public string Path { get; } = path;
        public TimeSpan Elapsed { get; set; }
        public long Bytes { get; set; }
    }
}
