using Ravia.Camera;

namespace Ravia.Samples.M8c2a;

/// <summary>CameraLab: real lens list (pre-permission), runtime lens switching, photo and 30 s recordings.</summary>
public partial class CameraLab
{
    private static readonly TimeSpan s_maxRecording = TimeSpan.FromSeconds(30);

    private CameraView? _camera;
    private IReadOnlyList<CameraDeviceInfo> _devices = [];
    private bool _devicesLoaded;
    private int _lensIndex = -1;
    private string? _deviceId;
    private bool _active = true;
    private bool _recording;
    private bool _includeAudio = true;
    private CameraState _state = CameraState.Idle;
    private string _status = "ready";
    private string? _devicesLine;
    private string? _lensLabel;
    private CachedEnumText<CameraState> _stateText;
    private CachedEnumText<CameraCapabilities> _capsText;

    private CameraCapabilities Capabilities => _camera?.Session?.Capabilities ?? CameraCapabilities.None;

    // Built once per lens / device-list change, not per frame (0 B steady state); the status line is an inline
    // @($"...") in CameraLab.ravia.
    private string LensLabel => _lensLabel ??= _lensIndex < 0 || _lensIndex >= _devices.Count
        ? "Lens: default"
        : $"Lens: {_devices[_lensIndex].DisplayName} ({_devices[_lensIndex].Lens})";

    private string DevicesLine => _devicesLine ??= BuildDevicesLine();

    private string BuildDevicesLine()
    {
        EnsureDevices();
        if (_devices.Count == 0)
        {
            return "No cameras reported by ICameraService.";
        }

        var parts = new string[_devices.Count];
        for (int i = 0; i < _devices.Count; i++)
        {
            CameraDeviceInfo d = _devices[i];
            string focal = d.Equivalent35mmFocalLength > 0f ? $" {d.Equivalent35mmFocalLength:0}mm" : string.Empty;
            parts[i] = $"{d.DisplayName} [{d.Facing}/{d.Lens}{focal}{(d.IsVirtual ? " virtual" : string.Empty)}]";
        }

        return $"{_devices.Count} lens(es): {string.Join(" · ", parts)}";
    }

    private void EnsureDevices()
    {
        if (_devicesLoaded)
        {
            return;
        }

        _devicesLoaded = true;
        // Enumeration works before camera permission is granted (D18).
        _devices = Bridge.TryGetService<ICameraService>(out ICameraService? service)
            ? service.GetAvailableDevices()
            : [];
    }

    private void RefreshDevices()
    {
        _devicesLoaded = false;
        _devicesLine = null;
        _lensLabel = null;
        EnsureDevices();
        StateHasChanged();
    }

    private void NextLens()
    {
        EnsureDevices();
        if (_devices.Count == 0)
        {
            return;
        }

        // A DeviceId-only change switches lenses without recreating the session (LensSwitching).
        _lensIndex = (_lensIndex + 1) % _devices.Count;
        _deviceId = _devices[_lensIndex].DeviceId;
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
            ? $"photo {result.Width}x{result.Height} → {result.FilePath}"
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

    private void ToggleActive()
    {
        _active = !_active;
        StateHasChanged();
    }

    private void HandleRecordingCompleted(CameraRecordingResult result)
    {
        _recording = false;
        _status = result.Status == CameraCaptureStatus.Succeeded
            ? $"video {result.Duration.TotalSeconds:0.0}s ({result.StopReason}, dropped {result.DroppedFrames}) → {result.FilePath}"
            : $"video {result.Status} {result.ErrorMessage}";
        StateHasChanged();
    }

    private void HandleStateChanged(CameraState state)
    {
        _state = state;
        StateHasChanged();
    }
}
