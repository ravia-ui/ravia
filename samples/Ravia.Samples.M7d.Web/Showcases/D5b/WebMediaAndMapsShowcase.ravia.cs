using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Video;

namespace Ravia.Samples.M7d.Web.Showcases.D5b;

/// <summary>
/// Unified Tab 9 showcase exercising all 4 Lane D Wave 5C opt-in Web media &amp; map packages
/// (<c>Ravia.Video.Web</c>, <c>Ravia.MapLibre.Web</c>, <c>Ravia.Audio.Web</c>, and <c>Ravia.Camera.Web</c>)
/// with <c>0 B</c> steady-state render allocations and full headless mock compatibility.
/// </summary>
public partial class WebMediaAndMapsShowcase : IDisposable
{
    private static readonly GeoPoint s_warsaw = new(52.2297, 21.0122);
    private static readonly GeoPoint s_sanFrancisco = new(37.7749, -122.4194);

    private readonly VideoController _videoController = new();
    private readonly MapLibreController _mapController;

    private string _videoSource = "https://cdn.example.invalid/ravia/demo.m3u8";
    private bool _videoPlaying;
    private bool _cameraActive;
    private string _videoPlayLabel = "Play Video";
    private string _cameraLabel = "Start Camera";
    private string _status = "Ready (idle 0% CPU)";
    private GeoPoint _warsawPoint = s_warsaw;
    private SoundEffectId _clickSfxId = SoundEffectId.None;
    private IAudioPlayer? _audioPlayer;
    private bool _disposed;

    /// <summary>Creates the showcase with default controllers (required for declarative <c>.ravia</c> instantiation).</summary>
    [RaviaActivator]
    public WebMediaAndMapsShowcase()
        : this(null)
    {
    }

    /// <summary>Creates the showcase with an optional pre-configured <see cref="MapLibreController"/>.</summary>
    public WebMediaAndMapsShowcase(MapLibreController? mapController)
    {
        _videoController.SetMuted(true);
        _mapController = mapController ?? new MapLibreController(center: s_sanFrancisco, zoom: 11.5);
    }

    /// <summary>When <c>true</c>, displays a hint explaining that MapLibre GL &amp; HTML5 Video DOM overlays run on <c>Ravia.Web</c>.</summary>
    [Parameter]
    public bool ShowWebGpuExternalSurfaceHint { get; set; }

    /// <summary>Video controller bound to the showcase <c>&lt;Video&gt;</c> element.</summary>
    public VideoController VideoController => _videoController;

    /// <summary>MapLibre controller bound to the showcase <c>&lt;MapLibreView&gt;</c> element.</summary>
    public MapLibreController MapController => _mapController;

    /// <summary>Current human-readable status label.</summary>
    public string Status => _status;

    /// <summary>Whether the camera preview section is currently mounted.</summary>
    public bool CameraActive => _cameraActive;

    /// <summary>Enables or disables the showcase camera preview section.</summary>
    public void SetCameraActive(bool active)
    {
        if (_cameraActive == active)
        {
            return;
        }

        _cameraActive = active;
        _cameraLabel = _cameraActive ? "Stop Camera" : "Start Camera";
        _status = _cameraActive ? "Camera preview active" : "Camera preview stopped";
        StateHasChanged();
    }

    private void OnToggleVideoClick()
    {
        _videoPlaying = !_videoPlaying;
        if (_videoPlaying)
        {
            _videoController.Play();
            _videoPlayLabel = "Pause Video";
            _status = "Video playing";
        }
        else
        {
            _videoController.Pause();
            _videoPlayLabel = "Play Video";
            _status = "Video paused";
        }

        StateHasChanged();
    }

    private void OnSeekVideoClick()
    {
        _videoController.Seek(_videoController.PositionSeconds + 10.0);
        _status = "Video seek +10s";
        StateHasChanged();
    }

    private void OnFlyToWarsawClick()
    {
        _mapController.FlyTo(s_warsaw, zoom: 13.0, pitch: 35.0, durationMs: 900);
        _status = "Map flying to Warsaw";
        StateHasChanged();
    }

    private void OnPlaySfxClick() => _ = PlaySfxAsync();

    /// <summary>Loads (once) and plays the demo Web Audio sound effect.</summary>
    public async Task PlaySfxAsync()
    {
        if (Audio is null || !Audio.IsSupported)
        {
            _status = "Audio unavailable";
            StateHasChanged();
            return;
        }

        if (!_clickSfxId.IsValid)
        {
            SoundEffectLoadResult loaded = await Audio.SoundEffects
                .LoadAsync(WebAudioClipSource.FromUrl("asset://audio/tap.wav"))
                .ConfigureAwait(false);
            if (!loaded.Succeeded)
            {
                _status = "SFX load failed";
                StateHasChanged();
                return;
            }

            _clickSfxId = loaded.Id;
        }

        bool played = Audio.SoundEffects.Play(_clickSfxId, volume: 0.85f, rate: 1f);
        _status = played ? "SFX played" : "SFX voices busy";
        StateHasChanged();
    }

    /// <summary>Opens and starts a streaming audio track via <see cref="WebAudioMediaSource.FromUrl"/>.</summary>
    public async Task StartStreamAsync(string url)
    {
        if (Audio is null || !Audio.IsSupported)
        {
            return;
        }

        _audioPlayer ??= Audio.CreatePlayer();
        bool ok = await _audioPlayer.OpenAsync(WebAudioMediaSource.FromUrl(url)).ConfigureAwait(false);
        if (ok)
        {
            _audioPlayer.Play();
            _status = "Streaming audio";
            StateHasChanged();
        }
    }

    private void OnToggleCameraClick()
    {
        _cameraActive = !_cameraActive;
        _cameraLabel = _cameraActive ? "Stop Camera" : "Start Camera";
        _status = _cameraActive ? "Camera preview active" : "Camera preview stopped";
        StateHasChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _audioPlayer?.Dispose();
        _audioPlayer = null;
        _mapController.Dispose();
    }
}
