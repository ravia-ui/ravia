namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    /// <summary>
    /// Active renderer identity, requested policy, and live <see cref="RenderCapabilities"/> mask
    /// combining <see cref="IFrameRenderer.RendererInfo"/> with the arena's current capabilities (0 B GC).
    /// </summary>
    public RaviaRendererInfo RendererInfo =>
        _renderer.RendererInfo.WithActiveCapabilities(_arena.ActiveCapabilities);
}
