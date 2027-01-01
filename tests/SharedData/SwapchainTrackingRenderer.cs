using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Headless renderer recording <c>SetTransparentSwapchain</c> requests (mirrors <c>VideoAndNativeHostTests</c>).</summary>
internal sealed class SwapchainTrackingRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless) : IFrameRenderer
{
    private readonly RaviaApp.HeadlessFrameRenderer _inner = new(ctx, headless, null);
    private bool _renderedAny;

    public bool TransparentSwapchainEnabled { get; private set; }
    public bool TransparentEnabledBeforeFirstRender { get; private set; }
    public int TransparentTrueRequests { get; private set; }
    public bool SupportTransparentSwapchain { get; set; } = true;

    public void Resize(uint physicalWidth, uint physicalHeight) => _inner.Resize(physicalWidth, physicalHeight);
    public void SetTheme(in ThemePalette palette) => _inner.SetTheme(in palette);
    public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        _renderedAny = true;
        return _inner.RenderFrame(arena, out cachedFrameGeneration);
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _renderedAny = true;
        return _inner.RenderFrame(arena, in palette, out cachedFrameGeneration);
    }

    public bool ComputeLayoutOnly(FrameArena arena) => _inner.ComputeLayoutOnly(arena);
    public RaviaRenderStats RedrawCached() => _inner.RedrawCached();
    public bool TryRedrawCached(out RaviaRenderStats stats) => _inner.TryRedrawCached(out stats);
    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
        _inner.TryRedrawCached(expectedFrameGeneration, out stats);
    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats) =>
        _inner.TryRedrawCached(expectedFrameGeneration, in palette, out stats);

    public bool SetTransparentSwapchain(bool enabled)
    {
        if (enabled)
        {
            TransparentTrueRequests++;
        }

        if (enabled && !SupportTransparentSwapchain)
        {
            return false;
        }

        TransparentSwapchainEnabled = enabled;
        if (enabled && !_renderedAny)
        {
            TransparentEnabledBeforeFirstRender = true;
        }

        return true;
    }
}
