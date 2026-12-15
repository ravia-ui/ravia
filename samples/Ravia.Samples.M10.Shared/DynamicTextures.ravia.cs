using Ravia.Three.Components;
using Ravia.Video;
using THREE = Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>Independent demand-driven video and explicitly redrawn Canvas maps.</summary>
public partial class DynamicTextures
{
    private static readonly THREE.Color Backdrop = 0x111827;
    private readonly CanvasPath _play = CanvasPath.ParseSvg("M 32 26 L 32 102 L 96 64 Z");
    private readonly THREE.CanvasTexture _label;
    private THREE.VideoTexture? _film;
    private bool _playing = true;
    private bool _synthetic;
    private int _revision;
    private int _drawCount;
    private string? _clipPath;

    /// <summary>Creates the offscreen label. The video player starts after host parameters arrive.</summary>
    public DynamicTextures()
    {
        _label = new THREE.CanvasTexture(512, 128, DrawLabel) { ColorSpace = THREE.ColorSpace.SRGB };
    }

    /// <summary>Optional platform factory for local files on Android.</summary>
    [Parameter]
    public IVideoPlayerFactory? Factory { get; set; }

    /// <summary>The mounted canvas and its renderer.</summary>
    public ThreeCanvas? Canvas;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (_film is not null) return;
        _synthetic = Factory is null && !OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS();
        OpenFilm();
    }

    private void OpenFilm()
    {
        IVideoPlayerFactory factory = _synthetic ? RaviaVideo.CreateSyntheticFactory() : Factory ?? RaviaVideo.CreateDefaultFactory();
        string source = _synthetic ? "synthetic://nv12" : _clipPath ??= ExtractClip();
        var film = new THREE.VideoTexture(factory, source) { Muted = true, Loop = true };
        _film?.Dispose();
        _film = film;
        if (_playing) film.Play();
    }

    private static string ExtractClip()
    {
        using Stream source = typeof(DynamicTextures).Assembly.GetManifestResourceStream("Assets/sample-clip.mp4")
            ?? throw new InvalidOperationException("The embedded M10 sample clip is missing.");
        string path = Path.Combine(Path.GetTempPath(), $"ravia-m10-{Guid.NewGuid():N}.mp4");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(output);
        return path;
    }

    private void DrawLabel(ref CanvasDrawContext context)
    {
        _drawCount++;
        context.FillRect(0, 0, 512, 128, ColorToken.FromHexRgba(0x233359ff));
        context.FillPath(_play, ColorToken.FromHexRgba((_revision & 1) == 0 ? 0x62ead4ff : 0xffc857ff));
        context.DrawText(120, 40, 380, 36, ColorToken.FromHexRgba(0xffffffff), $"Canvas · {_revision}", fontWeight: 700);
    }

    // Take a snapshot on user input. Continuous stats rendering would wake the paused view.
    private static float CameraDistance => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() ? 7.5f : 5f;
    private string Mode => _synthetic ? "Synthetic" : "Local";
    private string Playback => _film?.State switch
    {
        VideoPlaybackState.Ready => "Ready",
        VideoPlaybackState.Playing => "Playing",
        VideoPlaybackState.Paused => "Paused",
        VideoPlaybackState.Ended => "Ended",
        VideoPlaybackState.Error => "Error",
        _ => "Loading"
    };
    private long Frames => _film?.FrameVersion ?? 0;
    private long Imports => _film?.ZeroCopyImportCount ?? 0;
    private long Errors => Canvas?.State?.Renderer.Info.Render.Errors ?? 0;

    private void TogglePlayback()
    {
        _playing = !_playing;
        if (_playing) _film?.Play();
        else _film?.Pause();
        StateHasChanged();
    }

    private void Restart() => _film?.Seek(0);

    private void SwitchSource()
    {
        _synthetic = !_synthetic;
        OpenFilm();
        StateHasChanged();
    }

    private void Redraw()
    {
        _revision++;
        _label.NeedsUpdate = true;
    }

    private void Inspect() => StateHasChanged();

    private void Purge() => Canvas?.State?.Renderer.PurgeTextures();

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _film?.Dispose();
        _label.Dispose();
        if (_clipPath is not null) File.Delete(_clipPath);
        base.OnUnmount();
    }
}
