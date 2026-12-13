namespace Ravia.Three;

/// <summary>
/// three.js <c>WebGLRenderer</c> name kept for porting existing code: Ravia has a single native renderer, so this is
/// a <see cref="WebGPURenderer"/> (output follows r186 <c>WebGPURenderer</c>).
/// </summary>
[Obsolete("Use WebGPURenderer.")]
public sealed class WebGLRenderer : WebGPURenderer
{
    /// <summary>Creates a renderer with the given parameters (r186 defaults when <see langword="null"/>).</summary>
    public WebGLRenderer(WebGPURendererParameters? parameters = null)
        : base(parameters)
    {
    }
}
