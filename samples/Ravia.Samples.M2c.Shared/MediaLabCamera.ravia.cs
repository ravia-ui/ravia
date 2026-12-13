using Ravia.Camera;

namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Media Lab camera section (Lane D Wave 3a Pass 2): logical lens list (available before camera permission), runtime
/// lens switching, photos and 30 s recordings with an optional microphone track.
/// </summary>
public partial class MediaLabCamera
{
    private static readonly TimeSpan s_maxRecording = TimeSpan.FromSeconds(30);

    private CameraView? _camera;
    private IReadOnlyList<CameraDeviceInfo>? _devices;
    private int _lensIndex = -1;
    private string? _deviceId;
    private bool _recording;
    private bool _includeAudio = true;
    private bool _previewOnly;
    private CameraState _state = CameraState.Idle;
    private string _status = "ready";
    private string? _devicesLine;
    private string? _lensLabel;
    private CachedEnumText<CameraState> _stateText;
    private CachedEnumText<CameraCapabilities> _capsText;

    private IReadOnlyList<CameraDeviceInfo> Devices => _devices ??=
        Bridge.TryGetService<ICameraService>(out ICameraService? service) ? service.GetAvailableDevices() : [];

    // Changing CaptureModes recreates the session; DeviceId alone switches lenses in place.
    private CameraCaptureModes Modes => _previewOnly ? CameraCaptureModes.Preview : CameraCaptureModes.Photo | CameraCaptureModes.Video;

    // Built once per lens / device-list change, not per frame (0 B steady state); the status and caps lines are inline
    // @($"...") in MediaLabCamera.ravia.
    private string LensLabel => _lensLabel ??= _lensIndex < 0 || _lensIndex >= Devices.Count
        ? "Lens: default"
        : $"Lens: {Devices[_lensIndex].Lens} ({Devices[_lensIndex].Facing})";

    private string DevicesLine => _devicesLine ??= BuildDevicesLine();

    private string BuildDevicesLine()
    {
        IReadOnlyList<CameraDeviceInfo> devices = Devices;
        if (devices.Count == 0)
        {
            return "No cameras reported by ICameraService.";
        }

        var parts = new string[devices.Count];
        for (int i = 0; i < devices.Count; i++)
        {
            CameraDeviceInfo d = devices[i];
            parts[i] = d.Equivalent35mmFocalLength > 0f
                ? $"{d.Lens} {d.Equivalent35mmFocalLength:0}mm"
                : $"{d.Lens} {d.Facing}";
        }

        return $"{devices.Count} lens(es): {string.Join(" · ", parts)}";
    }

    private void NextLens()
    {
        IReadOnlyList<CameraDeviceInfo> devices = Devices;
        if (devices.Count == 0)
        {
            return;
        }

        // A DeviceId-only change switches lenses without recreating the session.
        _lensIndex = (_lensIndex + 1) % devices.Count;
        _deviceId = devices[_lensIndex].DeviceId;
        _lensLabel = null;
        StateHasChanged();
    }

    private async void Snap()
    {
        if (_camera is null)
        {
            return;
        }

        CameraPhotoResult result = await _camera.CapturePhotoAsync(new CameraPhotoOptions(Flash: CameraFlashMode.Auto));
        _status = result.Status == CameraCaptureStatus.Succeeded
            ? $"photo {result.Width}x{result.Height} → {Path.GetFileName(result.FilePath)}"
            : $"photo {result.Status} {result.ErrorMessage}";
        StateHasChanged();
    }

    private async void ToggleRecording()
    {
        if (_camera is null)
        {
            return;
        }

        if (!_recording)
        {
            CameraCaptureStatus status = await _camera.StartRecordingAsync(
                new CameraRecordingOptions(IncludeAudio: _includeAudio, MaxDuration: s_maxRecording));
            _recording = status == CameraCaptureStatus.Succeeded;
            _status = _recording ? "recording…" : $"record {status}";
        }
        else
        {
            _status = "finishing…";
            _ = await _camera.StopRecordingAsync();
        }

        StateHasChanged();
    }

    private void ToggleAudio()
    {
        _includeAudio = !_includeAudio;
        StateHasChanged();
    }

    private void ToggleModes()
    {
        _previewOnly = !_previewOnly;
        StateHasChanged();
    }

    private void HandleRecordingCompleted(CameraRecordingResult result)
    {
        _recording = false;
        _status = result.Status == CameraCaptureStatus.Succeeded
            ? $"video {result.Duration.TotalSeconds:0.0}s ({result.StopReason}) → {Path.GetFileName(result.FilePath)}"
            : $"video {result.Status} {result.ErrorMessage}";
        StateHasChanged();
    }

    private void HandleStateChanged(CameraState state)
    {
        _state = state;
        StateHasChanged();
    }
}
