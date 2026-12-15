// Ported from three.js r186 (src/renderers/common/Info.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: render/memory counters only (no compute, points, timestamps or texture memory yet). Additions:
// Render.Culled/Errors/SampleCount/PixelRatio/TargetBytes/Degraded/OverBudget/LoopFaulted. Reset at the start of
// every <ThreeView> frame when AutoReset (three.js resets in its rAF tick).
namespace Ravia.Three;

/// <summary>Statistics of a <see cref="WebGPURenderer"/> (three.js <c>renderer.info</c>).</summary>
public sealed class RendererInfo
{
    internal RendererInfo()
    {
    }

    /// <summary>
    /// The info flags of the last submit (native <c>INFO_*</c> bits, plus <see cref="Interop.ThreeAbi.InfoTexturesOverBudget"/>
    /// OR'ed in by C#, plan F2b D10).
    /// </summary>
    internal uint Flags { get; set; }

    /// <summary>Whether <see cref="Reset"/> runs automatically at the start of every view frame (default <see langword="true"/>).</summary>
    public bool AutoReset { get; set; } = true;

    /// <summary>Number of view frames rendered.</summary>
    public long Frame { get; internal set; }

    /// <summary>Total render calls of the renderer (three.js <c>info.calls</c>).</summary>
    public long Calls { get; internal set; }

    /// <summary>Render statistics.</summary>
    public RendererRenderInfo Render { get; } = new();

    /// <summary>Resident GPU resources.</summary>
    public RendererMemoryInfo Memory { get; } = new();

    /// <summary>Resets the per-frame counters (draw calls, triangles, lines, frame calls, culled, errors).</summary>
    public void Reset()
    {
        Render.FrameCalls = 0;
        Render.DrawCalls = 0;
        Render.Triangles = 0;
        Render.Lines = 0;
        Render.Culled = 0;
        Render.Errors = 0;
    }
}

/// <summary>Render statistics of a <see cref="WebGPURenderer"/> (three.js <c>renderer.info.render</c>).</summary>
public sealed class RendererRenderInfo
{
    internal RendererRenderInfo()
    {
    }

    /// <summary>Total render calls.</summary>
    public long Calls { get; internal set; }

    /// <summary>Render calls since the last reset.</summary>
    public long FrameCalls { get; internal set; }

    /// <summary>Draw calls since the last reset (a transparent double-sided mesh counts twice).</summary>
    public long DrawCalls { get; internal set; }

    /// <summary>Triangles drawn since the last reset (r186: drawn index count / 3, wireframe meshes included).</summary>
    public long Triangles { get; internal set; }

    /// <summary>Lines drawn since the last reset (lines/line segments; none render yet).</summary>
    public long Lines { get; internal set; }

    /// <summary>Objects rejected by frustum culling since the last reset (Ravia addition).</summary>
    public long Culled { get; internal set; }

    /// <summary>Invalid records skipped or pipelines that failed since the last reset (Ravia addition).</summary>
    public long Errors { get; internal set; }

    /// <summary>Effective sample count of the scene targets (1 or 4; 1 when the target budget ladder stepped down).</summary>
    public int SampleCount { get; internal set; } = 1;

    /// <summary>Effective pixel ratio of the scene targets (below the requested one when the budget ladder reduced it).</summary>
    public float PixelRatio { get; internal set; } = 1;

    /// <summary>Bytes this renderer's scene, shadow and projector targets reserve from the process target budget.</summary>
    public long TargetBytes { get; internal set; }

    /// <summary>Whether shadow or projection quality was reduced.</summary>
    public bool ShadowsDegraded { get; internal set; }

    /// <summary>Whether the target budget limited shadow resources.</summary>
    public bool ShadowsOverBudget { get; internal set; }

    /// <summary>Whether some projections could not get a layer.</summary>
    public bool ProjectorsOverflowed { get; internal set; }

    /// <summary>Whether tiled lighting was active.</summary>
    public bool TiledLighting { get; internal set; }

    /// <summary>Lights with complete depth maps in the last encoded frame.</summary>
    public int ShadowLights { get; internal set; }

    /// <summary>Whether the scene targets took any budget ladder step (fewer samples or a lower pixel ratio).</summary>
    public bool Degraded { get; internal set; }

    /// <summary>
    /// Whether even the ladder floor (1×, half the requested pixel ratio) exceeds the budget; the scene is still
    /// rendered at the floor (never omitted).
    /// </summary>
    public bool OverBudget { get; internal set; }

    /// <summary>Whether the animation loop threw and was cleared by its <see cref="ThreeView"/>.</summary>
    public bool LoopFaulted { get; internal set; }
}

/// <summary>Resident GPU resources of a <see cref="WebGPURenderer"/> (three.js <c>renderer.info.memory</c>).</summary>
public sealed class RendererMemoryInfo
{
    internal RendererMemoryInfo()
    {
    }

    /// <summary>Geometries with uploaded GPU buffers.</summary>
    public long Geometries { get; internal set; }

    /// <summary>Materials known to the native renderer.</summary>
    public long Materials { get; internal set; }

    /// <summary>Textures resident in the native renderer (three.js <c>info.memory.textures</c>).</summary>
    public long Textures { get; internal set; }

    /// <summary>GPU bytes of this renderer's resident textures (mip chains included, plan F2b D10 formula).</summary>
    public long TextureBytes { get; internal set; }

    /// <summary>Bytes reserved by this renderer for staged uploads and texture preparation.</summary>
    public long TextureWorkBytes { get; internal set; }

    /// <summary>
    /// Whether a texture drawn by the last render was skipped by the process texture budget (it samples a 1 × 1 default
    /// until bytes are freed; <see cref="WebGPURenderer.MaxTextureBytes"/>).
    /// </summary>
    public bool TexturesOverBudget { get; internal set; }
}
