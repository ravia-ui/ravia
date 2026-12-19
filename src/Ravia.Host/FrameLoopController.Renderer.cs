namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    /// <summary>
    /// Active renderer identity, requested policy, and live <see cref="RenderCapabilities"/> mask
    /// combining <see cref="IFrameRenderer.RendererInfo"/> with the arena's current capabilities (0 B GC).
    /// </summary>
    public RaviaRendererInfo RendererInfo =>
        _renderer.RendererInfo.WithActiveCapabilities(_arena.ActiveCapabilities);

    /// <summary>
    /// Number of active CPU pixel buffers held by the attached renderer (<c>0</c> on GPU backends, 0 B GC).
    /// </summary>
    public int ActiveCpuPixelBufferCount => _renderer.ActiveCpuPixelBufferCount;
}
