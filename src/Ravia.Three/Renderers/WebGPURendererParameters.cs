// Ported from three.js r186 (src/renderers/webgpu/WebGPURenderer.js, src/renderers/common/Renderer.js constructor
// parameters), MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan F1b B8): a sealed class with init properties so `new WebGPURenderer()` keeps r186's
// `alpha: true` default. Not ported: canvas, context, logarithmicDepthBuffer, reversedDepthBuffer, forceWebGL,
// powerPreference, trackTimestamp, multiview, outputBufferType (later milestones).
namespace Ravia.Three;

/// <summary>Construction parameters of a <see cref="WebGPURenderer"/> (three.js <c>WebGPURenderer</c> options).</summary>
public sealed class WebGPURendererParameters
{
    /// <summary>Whether the default output is multisampled (4× MSAA). Default <see langword="false"/>.</summary>
    public bool Antialias { get; init; }

    /// <summary>Whether the drawing buffer is transparent (clear alpha 0). Default <see langword="true"/>.</summary>
    public bool Alpha { get; init; } = true;

    /// <summary>MSAA sample count; any value above 0 requests 4× (the only supported count). Default 0.</summary>
    public int Samples { get; init; }

    /// <summary>Whether a depth buffer is used. Default <see langword="true"/> (the native renderer always has one).</summary>
    public bool Depth { get; init; } = true;

    /// <summary>
    /// This renderer's own cap on its scene-target bytes (plan L4/B11); <see langword="null"/> applies only the
    /// process-wide <see cref="WebGPURenderer.MaxTargetBytes"/>. Both caps feed the same quality ladder.
    /// </summary>
    public long? MaxTargetBytes { get; init; }
}
