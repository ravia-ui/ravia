using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>Draws a triangle into a 4× MSAA viewport through the generic WGSL pipeline path.</summary>
public sealed class MsaaTriangleViewport : IGpuViewport
{
    private const string Wgsl = """
        struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) col: vec3<f32> };
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> VsOut {
            var p = array<vec2<f32>, 3>(vec2(0.0, 0.8), vec2(-0.8, -0.7), vec2(0.8, -0.7));
            var c = array<vec3<f32>, 3>(vec3(1.0, 0.3, 0.3), vec3(0.3, 1.0, 0.3), vec3(0.3, 0.3, 1.0));
            var o: VsOut;
            o.pos = vec4<f32>(p[idx], 0.5, 1.0);
            o.col = c[idx];
            return o;
        }
        @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> { return vec4<f32>(in.col, 1.0); }
        """;

    private GpuPipelineHandle _pipeline;

    /// <inheritdoc />
    public GpuViewportOptions Options { get; } = new(sampleCount: 4);

    /// <inheritdoc />
    public void OnGpuDeviceLost() => _pipeline = GpuPipelineHandle.None;

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        if (!_pipeline.IsValid)
        {
            _pipeline = context.CreatePipeline(GpuPipelineDescriptor.Fullscreen(Wgsl));
        }

        context.Clear(0.06f, 0.07f, 0.09f, 1f);
        context.SetPipeline(_pipeline);
        context.Draw(3);
    }
}

/// <summary>Renders through the built-in native <see cref="GpuNativeProducerKind.Clear"/> producer.</summary>
public sealed class ClearProducerViewport : IGpuViewport
{
    /// <inheritdoc />
    public GpuViewportOptions Options { get; } = new(GpuViewportDepthFormat.Depth24Plus, sampleCount: 4);

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        if (!context.IsNativeProducerAttached &&
            !context.AttachNativeProducer(GpuNativeProducerKind.Clear, GpuNativeProducerArgs.FromClear(0.15f, 0.45f, 0.85f, 1f)))
        {
            // Backend without native producers: fall back to a plain clear.
            context.Clear(0.4f, 0.4f, 0.4f, 1f);
            return;
        }

        context.RenderNativeProducer();
    }
}

/// <summary>
/// Renders through the <c>ravia_three</c> renderer as a <see cref="GpuNativeProducerKind.Three"/> producer
/// in the unified <c>ravia_native</c> engine. Falls back to a plain grey clear when native rendering is unavailable.
/// </summary>
public sealed class ThreeProducerViewport : IGpuViewport, IDisposable
{
    private readonly ThreeRenderer? _renderer;

    /// <summary>Creates the native renderer up front so the page can show whether it is available.</summary>
    public ThreeProducerViewport()
    {
        if (ThreeRenderer.TryCreate(out ThreeRenderer? renderer))
        {
            renderer.SetClearColor(0.42f, 0.16f, 0.62f, 1f);
            _renderer = renderer;
        }
    }

    /// <summary>Whether the unified native engine's <c>ravia_three</c> renderer is loaded and created.</summary>
    public bool IsAvailable => _renderer is not null;

    /// <inheritdoc />
    public GpuViewportOptions Options => GpuViewportOptions.Default;

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        if (_renderer is null || (!context.IsNativeProducerAttached && !_renderer.TryAttach(ref context)))
        {
            context.Clear(0.4f, 0.4f, 0.4f, 1f);
            return;
        }

        context.RenderNativeProducer();
    }

    /// <summary>Releases this handle to the native renderer (the viewport keeps it until it detaches).</summary>
    public void Dispose() => _renderer?.Dispose();
}

/// <summary>Clears to a color that gesture handlers move around.</summary>
public sealed class GestureColorViewport : IGpuViewport
{
    private IGpuViewportInvalidationHost? _host;
    private float _r = 0.2f;
    private float _g = 0.2f;
    private float _b = 0.2f;

    /// <inheritdoc />
    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

    /// <summary>Moves each channel by the given amount (clamped to <c>0..1</c>) and requests a redraw.</summary>
    public void Shift(float dr, float dg, float db)
    {
        _r = Math.Clamp(_r + dr, 0f, 1f);
        _g = Math.Clamp(_g + dg, 0f, 1f);
        _b = Math.Clamp(_b + db, 0f, 1f);
        _host?.RequestRedraw(this);
    }

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context) => context.Clear(_r, _g, _b, 1f);
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factories for the M10 sample.</summary>
public static class M10Previews
{
    /// <summary>Builds the M10.0 pre-wave seams page (MSAA, native producers incl. Ravia.Three, viewport gestures).</summary>
    [RaviaPreview(Name = "M10PrewaveSeams", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreatePrewaveSeams() => new PrewaveSeams();
}
