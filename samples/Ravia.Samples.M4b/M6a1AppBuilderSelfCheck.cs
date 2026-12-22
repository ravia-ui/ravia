using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Samples.M4b;

/// <summary>
/// Release NativeAOT self-check verifying <see cref="RaviaAppBuilder"/>, custom <see cref="IRaviaPlugin"/>,
/// two-phase <see cref="RaviaAppBuilder.ReplaceBridgeService{TService}(TService, bool)"/> override precedence,
/// <c>0 B</c> steady-state GC <see cref="RaviaBridgeServices.TryGetService{TService}"/>, and
/// <see cref="ExternalTextureHost"/> headless RGBA8 compositing with zero trim/AOT warnings.
/// </summary>
internal static class M6a1AppBuilderSelfCheck
{
    private interface IAotPluginService
    {
        int Tag { get; }
    }

    private sealed class AotPluginService(int tag) : IAotPluginService
    {
        public int Tag => tag;
    }

    private sealed class AotCheckPlugin(List<string> events) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context)
        {
            events.Add("plugin:register");
            context.Bridge.RegisterOrUpdateDefault<IAotPluginService>(new AotPluginService(42));
            context.Bridge.RegisterOrUpdateDefault<IFileDialog>(UnsupportedFileDialog.Instance);
        }

        public void Dispose() => events.Add("plugin:dispose");
    }

    private sealed class AotRootComponent(IFileDialog fileDialog, IAotPluginService pluginService, List<string> events) : RaviaComponent
    {
        public IFileDialog ResolvedDialog { get; } = fileDialog;
        public IAotPluginService ResolvedPlugin { get; } = pluginService;
        public IGpuViewport? TextureViewport { get; set; }

        public override void OnUnmount() => events.Add("root:unmount");

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in rootStyle, selfId.Value);
            if (TextureViewport is not null)
            {
                Style vpStyle = new() { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
                _ = b.OpenGpuViewport(in vpStyle, TextureViewport, selfId.Value, stableKey: 77u);
                b.CloseGpuViewport();
            }

            b.CloseCol();
        }
    }

    public static void RunAotSelfCheck()
    {
        var events = new List<string>();
        var fakeDialog = new InMemoryFileDialog();
        fakeDialog.EnqueueOpenResult(FileDialogResult.Selected("/aot/verified"));

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 AOT Self-Check")
            .UseInitialSize(128f, 128f)
            .ReplaceBridgeService<IFileDialog>(fakeDialog)
            .UsePlugin(new AotCheckPlugin(events))
            .UseRoot(sp => new AotRootComponent(
                RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(AotRootComponent)),
                RaviaServiceLookup.GetRequired<IAotPluginService>(sp, typeof(AotRootComponent)),
                events));

        RaviaAppConfiguration config = builder.BuildConfiguration();
        using var hostContext = new HeadlessBridgeHostContext(config.Title, config.LogicalWidth, config.LogicalHeight);
        using var externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction, 4UL * 1024 * 1024);
        hostContext.AttachExternalTextureHost(externalTextures);
        var bridge = new RaviaBridgeServices();
        var pluginDisposables = new List<IDisposable>();

        _ = config.ApplyToHost(hostContext, bridge, externalTextures, pluginDisposables);

        ComponentScene<RaviaComponent> scene = ComponentSceneFactory.CreateDeferred(config);
        using var arena = new FrameArena();
        using var gpuContext = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var viewportManager = new GpuViewportManager(headless);

        scene.AttachBridge(bridge);
        scene.AttachViewportManager(viewportManager);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        var root = (AotRootComponent)scene.Root;
        if (!ReferenceEquals(root.ResolvedDialog, fakeDialog) ||
            !ReferenceEquals(bridge.FileDialog, fakeDialog) ||
            root.ResolvedPlugin.Tag != 42)
        {
            throw new InvalidOperationException("M6a1 AOT self-check failed: bridge override or Constructor DI mismatch.");
        }

        ExternalTextureId texId = externalTextures.RegisterTexture();
        if (!externalTextures.TryGetViewport(texId, out IGpuViewport? vp))
        {
            throw new InvalidOperationException("M6a1 AOT self-check failed: TryGetViewport returned false.");
        }

        root.TextureViewport = vp;

        Span<byte> rgba = stackalloc byte[4 * 4 * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 20;
            rgba[i + 1] = 180;
            rgba[i + 2] = 240;
            rgba[i + 3] = 255;
        }

        var renderer = new AotHeadlessFrameRenderer(gpuContext, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));
        _ = externalTextures.PublishRgba8(texId, rgba, 4, 4, 16);
        _ = controller.StepIfDirty();

        // Warmup O(1) slot lookup + steady-state RGBA8 publish & cached redraw.
        for (int i = 0; i < 4; i++)
        {
            _ = bridge.TryGetService<IAotPluginService>(out IAotPluginService? warmSvc);
            _ = warmSvc;
            _ = externalTextures.PublishRgba8(texId, rgba, 4, 4, 16);
            _ = controller.StepIfDirty();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            if (!bridge.TryGetService<IAotPluginService>(out IAotPluginService? svc) || svc.Tag != 42)
            {
                throw new InvalidOperationException("M6a1 AOT self-check failed: TryGetService<T> lookup error.");
            }

            if (!externalTextures.PublishRgba8(texId, rgba, 4, 4, 16))
            {
                throw new InvalidOperationException("M6a1 AOT self-check failed: PublishRgba8 failed.");
            }

            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        if (gcDelta != 0)
        {
            throw new InvalidOperationException($"M6a1 AOT self-check failed: steady-state allocated {gcDelta} B (expected 0 B).");
        }

        // Idle check: no publish => 0 redraws.
        int framesBeforeIdle = controller.TotalPresentedFrames;
        _ = controller.StepIfDirty();
        if (controller.TotalPresentedFrames != framesBeforeIdle)
        {
            throw new InvalidOperationException("M6a1 AOT self-check failed: unexpected idle frame.");
        }

        // Verify 5-stage teardown ordering.
        scene.UnmountScene();
        scene.AttachViewportManager(null);
        scene.AttachBridge(null);
        for (int i = pluginDisposables.Count - 1; i >= 0; i--)
        {
            pluginDisposables[i].Dispose();
        }

        bridge.Dispose();
        _ = externalTextures.UnregisterTexture(texId);

        if (events.Count != 3 || events[0] != "plugin:register" || events[1] != "root:unmount" || events[2] != "plugin:dispose")
        {
            throw new InvalidOperationException($"M6a1 AOT self-check failed: unexpected lifecycle order [{string.Join(", ", events)}].");
        }
    }

    private sealed class AotHeadlessFrameRenderer(RaviaGpuContext context, RaviaHeadlessRenderer headless) : IFrameRenderer
    {
        private ThemePalette _palette = default;

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            headless.RenderFrame(context, arena, in _palette, out cachedFrameGeneration);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return headless.RenderFrame(context, arena, in _palette, out cachedFrameGeneration);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => headless.SetThemeAndRedraw(in _palette);

        public bool TryRedrawCached(out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, out stats);

        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats);

        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _palette = palette;
            return headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats);
        }
    }
}
