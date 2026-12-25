using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Headless frame harness for viewport tests: a <see cref="RaviaHeadlessRenderer"/> + <see cref="GpuViewportManager"/>
/// + <see cref="FrameLoopController"/> rendering one root component and reading every frame back into
/// <see cref="Pixels"/> (RGBA8, row-major).
/// </summary>
internal sealed class HeadlessHarness : IDisposable
{
    private readonly FrameArena _arena = new();
    private readonly RaviaGpuContext _gpu = new();

    /// <summary>Hosts <paramref name="viewport"/> in a full-size <c>&lt;GpuViewport&gt;</c>.</summary>
    public HeadlessHarness(IGpuViewport viewport, int width, int height)
        : this(new SingleViewportRoot(viewport), width, height)
    {
    }

    /// <summary>Hosts <paramref name="root"/> as the scene root.</summary>
    public HeadlessHarness(RaviaComponent root, int width, int height, float dpi = 1f)
    {
        Headless = new RaviaHeadlessRenderer((uint)width, (uint)height);
        Manager = new GpuViewportManager(Headless);
        Pixels = new byte[Headless.RequiredBufferLength];
        Width = width;
        Height = height;
        var scene = new ComponentScene<RaviaComponent>(root);
        Scene = scene;
        scene.AttachViewportManager(Manager);
        Controller = new FrameLoopController(
            scene,
            _arena,
            new ReadbackRenderer(_gpu, Headless, Pixels),
            ViewportMetrics.FromLogical(width / dpi, height / dpi, dpi));
    }

    /// <summary>The layout and font context, for tests that attach it as the text service like a real host.</summary>
    public RaviaGpuContext Gpu => _gpu;

    public RaviaHeadlessRenderer Headless { get; }

    /// <summary>The component scene (tests unmount it to exercise a full host teardown).</summary>
    public ComponentScene<RaviaComponent> Scene { get; }

    /// <summary>The frame arena (tests read <see cref="FrameArena.NodeCount"/>).</summary>
    public FrameArena Arena => _arena;

    public GpuViewportManager Manager { get; }

    public byte[] Pixels { get; }

    public int Width { get; }

    public int Height { get; }

    public FrameLoopController Controller { get; }

    /// <summary>Returns the RGBA of pixel (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public byte[] Pixel(int x, int y)
    {
        int i = ((y * Width) + x) * 4;
        return Pixels[i..(i + 4)];
    }

    public void Dispose()
    {
        Manager.Dispose();
        Headless.Dispose();
        _gpu.Dispose();
        _arena.Dispose();
    }
}

/// <summary>A root component holding one full-size <c>&lt;GpuViewport&gt;</c>.</summary>
internal sealed class SingleViewportRoot(IGpuViewport viewport) : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style vpStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
        };
        b.OpenGpuViewport(in vpStyle, viewport, selfId.Value, 10u);
        b.CloseGpuViewport();
    }
}

/// <summary>An <see cref="IFrameRenderer"/> rendering through <see cref="RaviaHeadlessRenderer"/> into a pixel buffer.</summary>
internal sealed class ReadbackRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless, byte[] pixels) : IFrameRenderer
{
    private ThemePalette _palette = ThemePalettes.Dark;

    public void Resize(uint physicalWidth, uint physicalHeight)
    {
    }

    public void SetTheme(in ThemePalette palette) => _palette = palette;

    public bool ComputeLayoutOnly(FrameArena arena)
    {
        ctx.ComputeLayout(arena);
        return true;
    }

    public RaviaRenderStats RenderFrame(FrameArena arena) => headless.RenderFrame(ctx, arena, in _palette, pixels);

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
        headless.RenderFrame(ctx, arena, in _palette, out cachedFrameGeneration, pixels);

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _palette = palette;
        return headless.RenderFrame(ctx, arena, in palette, out cachedFrameGeneration, pixels);
    }

    public RaviaRenderStats RedrawCached() => headless.SetThemeAndRedraw(in _palette, pixels);

    public bool TryRedrawCached(out RaviaRenderStats stats) => headless.TrySetThemeAndRedraw(in _palette, out stats, pixels);

    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
        headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats, pixels);

    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
    {
        _palette = palette;
        return headless.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats, pixels);
    }
}
