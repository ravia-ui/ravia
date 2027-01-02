using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>Directional and projected spotlight examples with an optional four-light workload.</summary>
public partial class ShadowGallery
{
    private bool _paused;
    private bool _cast = true;
    private bool _receive = true;
    private bool _project = true;
    private bool _perf;
    private int _filter = 1;
    private ShadowScene? _current;
    private double _start = -1;
    private double _elapsed;
    private bool _savedReset;
    private bool _capturing;
    private int _tail;
    private long _samples;
    private double _previous;
    private Vector2 _resolution;
    private (long Bytes, long Errors, float Requested, bool Reduced, bool OverBudget) _capture;
    private (int Lights, long Errors, bool Reduced) _displayed;
    private int _minLights;
    private int _maxLights;
    private float _minRatio;
    private float _maxRatio;
    private int _minSamples;
    private int _maxSamples;

    /// <summary>Show the spotlight example instead of the directional scene.</summary>
    [Parameter]
    public bool Spotlight { get; set; }

    /// <summary>Renderer shown in the sample viewport.</summary>
    public WebGPURenderer Renderer { get; } = new(new WebGPURendererParameters { Antialias = true });

    /// <summary>Whether the capture guard observed a fault or quality reduction.</summary>
    public bool InvalidRun { get; private set; }

    /// <summary>Whether the example has stopped requesting frames.</summary>
    public bool Paused => _paused;

    private ShadowScene Current => _current ??= CreateScene();

    private string FilterName => _filter switch { 0 => "Basic", 1 => "PCF", 2 => "PCFSoft", _ => "VSM" };

    private string Status
    {
        get
        {
            RendererRenderInfo info = Renderer.Info.Render;
            if (_perf)
            {
                if (_samples == 0) return $"{info.ShadowLights} maps · {info.Errors} errors · warm-up incomplete";
                return $"{_resolution.X}×{_resolution.Y} · {_capture.Bytes} B · {_capture.Errors} errors · " +
                    $"reduced {_capture.Reduced} · over budget {_capture.OverBudget} · " +
                    $"{_samples} ticks · {_minLights}–{_maxLights} shadows · requested DPR {_capture.Requested:F2} · DPR {_minRatio:F2}–{_maxRatio:F2} · {_minSamples}–{_maxSamples}× MSAA · {(InvalidRun ? "Invalid" : "Check presentation trace")}";
            }

            string maps = info.ShadowLights == 1 ? "1 map" : $"{info.ShadowLights} maps";
            string errors = info.Errors == 1 ? "1 error" : $"{info.Errors} errors";
            return $"{maps} · {errors} · bias {Current.Options.Bias:F4} · radius {Current.Options.Radius:F0}{(info.ShadowsDegraded ? " · reduced quality" : "")}";
        }
    }

    private ShadowScene CreateScene()
    {
        Renderer.ShadowMap.Enabled = true;
        Renderer.ShadowMap.Type = (ShadowMapType)_filter;
        Renderer.ToneMapping = Spotlight && !_perf ? ToneMapping.Neutral : ToneMapping.None;
        var scene = new ShadowScene(Spotlight, _perf);
        Start();
        return scene;
    }

    private void Start()
    {
        _start = -1;
        _tail = 0;
        _paused = false;
        if (_perf)
        {
            _savedReset = Renderer.Info.AutoReset;
            Renderer.Info.AutoReset = false;
            Renderer.Info.Reset();
            _capturing = true;
            _samples = 0;
            _capture = default;
            _elapsed = 0;
            _previous = 25;
            Renderer.Info.Render.LoopFaulted = false;
            _minLights = _minSamples = int.MaxValue;
            _maxLights = _maxSamples = 0;
            _minRatio = float.MaxValue;
            _maxRatio = 0;
            InvalidRun = false;
        }

        Renderer.SetAnimationLoop(this, static (page, time) => page.Tick(time));
    }

    private void Tick(double milliseconds)
    {
        try
        {
            if (_start < 0) _start = milliseconds - (_elapsed * 1000);
            double previous = _elapsed;
            _elapsed = (milliseconds - _start) / 1000;
            if (_perf && previous < 25 && _elapsed >= 25) Renderer.Info.Reset();
            Current.Move((float)_elapsed);
            RendererRenderInfo info = Renderer.Info.Render;
            long calls = info.FrameCalls;
            long draws = info.DrawCalls;
            long submits = Renderer.SubmitCount;
            Renderer.Render(Current.World, Current.Camera);
            var display = (info.ShadowLights, info.Errors, info.ShadowsDegraded);
            if (!_perf && display != _displayed)
            {
                _displayed = display;
                StateHasChanged();
            }

            if (_perf && _elapsed >= 25)
            {
                Vector2 resolution = default;
                Renderer.GetDrawingBufferSize(ref resolution);
                if (_samples == 0) _resolution = resolution;
                InvalidRun |= !resolution.Equals(_resolution) || resolution.X <= 0 || resolution.Y <= 0 ||
                    _elapsed - _previous > 0.25 || (_samples > 0 && _elapsed <= _previous);
                _samples++;
                _minLights = Math.Min(_minLights, info.ShadowLights);
                _maxLights = Math.Max(_maxLights, info.ShadowLights);
                _minSamples = Math.Min(_minSamples, info.SampleCount);
                _maxSamples = Math.Max(_maxSamples, info.SampleCount);
                _minRatio = Math.Min(_minRatio, info.PixelRatio);
                _maxRatio = Math.Max(_maxRatio, info.PixelRatio);
                InvalidRun |= info.FrameCalls != calls + 1 || info.DrawCalls <= draws || Renderer.SubmitCount != submits + 1 ||
                    info.Errors != 0 || info.LoopFaulted || info.Degraded || info.OverBudget || info.ShadowsDegraded ||
                    info.ShadowsOverBudget || info.ProjectorsOverflowed || info.ShadowLights != 4 || info.SampleCount != 4 ||
                    _minRatio != _maxRatio || info.PixelRatio != Renderer.GetPixelRatio();
                _capture = (info.TargetBytes, info.Errors, Renderer.GetPixelRatio(),
                    _capture.Reduced || info.Degraded || info.ShadowsDegraded,
                    _capture.OverBudget || info.OverBudget || info.ShadowsOverBudget);
                _previous = _elapsed;
            }

            if (_tail > 0 && --_tail == 0) Stop();
        }
        catch
        {
            InvalidRun = true;
            _tail = 0;
            _paused = true;
            RestoreReset();
            StateHasChanged();
            throw;
        }
    }

    private void RestoreReset()
    {
        if (!_capturing) return;
        Renderer.Info.AutoReset = _savedReset;
        _capturing = false;
    }

    private void Stop()
    {
        InvalidRun |= _perf && (_samples < 740 || _elapsed < 210);
        RestoreReset();
        Renderer.SetAnimationLoop(null);
        _paused = true;
        StateHasChanged();
    }

    /// <summary>Pause after observing pending producer errors, or resume the animation.</summary>
    public void TogglePause()
    {
        if (_paused) Start();
        else if (_perf)
        {
            InvalidRun |= _elapsed < 210;
            _tail = 2;
        }
        else Stop();
        StateHasChanged();
    }

    /// <summary>Switch between the example and the fixed four-light performance workload.</summary>
    public void Benchmark()
    {
        RestoreReset();
        _perf = !_perf;
        _tail = 0;
        _filter = 1;
        _cast = _receive = _project = true;
        _elapsed = 0;
        _current?.Dispose();
        _current = CreateScene();
        StateHasChanged();
    }

    private void Refresh()
    {
        if (_paused) Renderer.Render(Current.World, Current.Camera);
        StateHasChanged();
    }

    private void NextType()
    {
        _filter = (_filter + 1) % 4;
        Renderer.ShadowMap.Type = (ShadowMapType)_filter;
        Refresh();
    }

    private void Bias()
    {
        Current.Options.Bias = Current.Options.Bias == 0 ? (Spotlight ? -0.003f : 0.0001f) : 0;
        Refresh();
    }

    private void Radius()
    {
        Current.Options.Radius = Current.Options.Radius == 1 ? 5 : 1;
        Refresh();
    }

    private void Cast()
    {
        _cast = !_cast;
        foreach (Mesh mesh in Current.Objects) mesh.CastShadow = _cast;
        Refresh();
    }

    private void Receive()
    {
        _receive = !_receive;
        Current.Floor.ReceiveShadow = _receive;
        foreach (Mesh mesh in Current.Objects) mesh.ReceiveShadow = _receive;
        Refresh();
    }

    private void Project()
    {
        _project = !_project;
        Current.Beams[0].Map = _project ? Current.Grid : null;
        Refresh();
    }

    private void Purge()
    {
        Renderer.PurgeTextures();
        Refresh();
    }

    /// <summary>Release all resources owned by this route.</summary>
    public void Dispose()
    {
        RestoreReset();
        Renderer.SetAnimationLoop(null);
        _current?.Dispose();
        Renderer.Dispose();
    }
}

/// <summary>Preview factories for both examples.</summary>
public static class ShadowPreviews
{
    /// <summary>Directional shadow scene.</summary>
    [RaviaPreview(Name = "M10Shadows", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent Shadows() => new ShadowGallery();

    /// <summary>Spotlight with a projected pattern.</summary>
    [RaviaPreview(Name = "M10Spotlight", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent Spotlight() => new ShadowGallery { Spotlight = true };
}
