using System.Runtime.InteropServices;

namespace Ravia.Samples.M3a;

/// <summary>
/// Custom zero-GC WGSL offscreen <see cref="IGpuViewport"/> rendering an interactive procedural shader
/// with pan, zoom, shader mode switching, and opt-in 120 Hz vsync animation (0.0% idle CPU when paused).
/// </summary>
public sealed class ProceduralShaderViewport : IGpuViewport
{
    private const string WgslResourceName = "Ravia.Samples.M3a.Shaders.procedural.wgsl";

    private static string LoadWgslSource()
    {
        using Stream stream = typeof(ProceduralShaderViewport).Assembly.GetManifestResourceStream(WgslResourceName)
            ?? throw new InvalidOperationException($"Missing embedded WGSL shader resource '{WgslResourceName}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderUniforms
    {
        public float WidthPx;
        public float HeightPx;
        public float TimeSeconds;
        public float Zoom;
        public float PanX;
        public float PanY;
        public float Mode;
        public float Reserved;
    }

    private IGpuViewportInvalidationHost? _invalidationHost;
    private GpuPipelineHandle _pipeline;
    private uint _pipelineEpoch;
    private float _timeSeconds;
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;
    private float _mode;
    private bool _animating;

    /// <inheritdoc />
    public GpuViewportOptions Options => GpuViewportOptions.Default;

    /// <inheritdoc />
    public bool WantsAnimationTick => _animating;

    /// <inheritdoc />
    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _invalidationHost = host;

    /// <summary>Toggles continuous 120 Hz animation (0.0% idle CPU when <c>false</c>).</summary>
    public void SetAnimating(bool animating)
    {
        _animating = animating;
        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Selects shader visualization mode (<c>0</c> Plasma, <c>1</c> Rings, <c>2</c> Grid).</summary>
    public void SetMode(int mode)
    {
        _mode = mode;
        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Applies a pan delta and schedules a zero-relayout cached viewport redraw.</summary>
    public void ApplyPan(float dx, float dy)
    {
        _panX += dx;
        _panY += dy;
        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Applies a scroll zoom delta and returns the clamped zoom factor.</summary>
    public float ApplyZoomDelta(float scrollDeltaY)
    {
        _zoom = Math.Clamp(_zoom * (1f - (scrollDeltaY * 0.002f)), 0.35f, 4.0f);
        _invalidationHost?.RequestRedraw();
        return _zoom;
    }

    /// <summary>Resets pan and zoom back to defaults.</summary>
    public void ResetCamera()
    {
        _panX = 0f;
        _panY = 0f;
        _zoom = 1.0f;
        _invalidationHost?.RequestRedraw();
    }

    /// <inheritdoc />
    public void Tick(float deltaTimeSeconds)
    {
        if (!_animating)
        {
            return;
        }

        _timeSeconds += deltaTimeSeconds;
        _invalidationHost?.RequestRedraw();
    }

    /// <inheritdoc />
    public void OnGpuDeviceLost()
    {
        _pipeline = GpuPipelineHandle.None;
        _pipelineEpoch = 0;
    }

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        if (!_pipeline.IsValid || _pipelineEpoch != context.DeviceEpoch)
        {
            var desc = GpuPipelineDescriptor.Fullscreen<ShaderUniforms>(
                LoadWgslSource(),
                vertexEntry: "vs_main",
                fragmentEntry: "fs_main");
            _pipeline = context.CreatePipeline(in desc);
            _pipelineEpoch = context.DeviceEpoch;
        }

        var uniforms = new ShaderUniforms
        {
            WidthPx = context.PhysicalWidth,
            HeightPx = context.PhysicalHeight,
            TimeSeconds = _timeSeconds,
            Zoom = _zoom,
            PanX = _panX,
            PanY = _panY,
            Mode = _mode,
            Reserved = 0f,
        };

        context.Clear(0.05f, 0.08f, 0.14f, 1.0f);
        context.SetPipeline(_pipeline);
        context.SetUniform(in uniforms);
        context.Draw(vertexCount: 3);
    }
}
