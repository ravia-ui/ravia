using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.RichText;

namespace Ravia.Samples.M4b;

/// <summary>
/// Release NativeAOT self-check verifying <c>M6a.2</c>: <c>UseCamera()</c>, <see cref="CameraView"/>,
/// <see cref="ExternalTextureHost.PublishAndroidHardwareBuffer"/> fallback latch and cleanup,
/// <see cref="RichDocument"/> Safe HTML/Markdown round-trips, and <see cref="RichTextEditor"/>
/// <c>0 B</c> steady-state render GC with zero trim/AOT warnings.
/// </summary>
internal static class M6a2NativePluginsSelfCheck
{
    private static int s_releasedAhbs;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ReleaseAhbCallback(nint context)
    {
        _ = context;
        Interlocked.Increment(ref s_releasedAhbs);
    }

    private static unsafe nint GetReleaseAhbPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &ReleaseAhbCallback;
        return (nint)fn;
    }

    private sealed class M6a2RootComponent(RichDocument doc) : RaviaComponent
    {
        public IGpuViewport? ProbeViewport { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapRow = 8f,
            };
            _ = b.OpenCol(in root, selfId.Value);
            if (ProbeViewport is not null)
            {
                Style vpStyle = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) };
                _ = b.OpenGpuViewport(in vpStyle, ProbeViewport, selfId.Value, 901u);
                b.CloseGpuViewport();
            }

            if (!b.TryGetChild(selfId, 1u, 0u, out CameraView? cam, out ComponentId camId))
            {
                cam = new CameraView { Active = true };
                camId = b.MountChild(selfId, 1u, 0u, cam);
            }

            b.RenderChild(cam, camId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor { Document = doc, Placeholder = "Write note..." };
                editorId = b.MountChild(selfId, 2u, 0u, editor);
            }

            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    public static void RunAotSelfCheck()
    {
        // 1. Verify Safe HTML XSS sanitization and Markdown round-trip without reflection.
        RichDocument doc = RichDocument.FromHtml(
            "<h1>Notes</h1><p><strong>Bold</strong> and <em>italic</em> <script>alert(1)</script><a href=\"javascript:evil()\">bad</a> <a href=\"https://ravia.dev\">ok</a></p>");
        string html = doc.ToHtml();
        if (html.Contains("<script>", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("javascript:", StringComparison.OrdinalIgnoreCase) ||
            !html.Contains("<strong>Bold</strong>", StringComparison.Ordinal) ||
            !html.Contains("https://ravia.dev", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M6a2 AOT self-check failed: unexpected Safe HTML output '{html}'.");
        }

        string md = doc.ToMarkdown();
        if (!md.Contains("# Notes", StringComparison.Ordinal) || !md.Contains("**Bold**", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M6a2 AOT self-check failed: unexpected Markdown output '{md}'.");
        }

        // 2. Verify UseCamera() + UseRichText() + ExternalTextureHost Android AHB fallback & cleanup.
        var camera = new InMemoryCameraService();
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a2 AOT Self-Check")
            .UseInitialSize(320f, 320f)
            .UseCamera(camera)
            .UseRichText()
            .UseRoot(_ => new M6a2RootComponent(doc));

        RaviaAppConfiguration config = builder.BuildConfiguration();
        using var hostContext = new HeadlessBridgeHostContext(config.Title, config.LogicalWidth, config.LogicalHeight);

        int closedFds = 0;
        Volatile.Write(ref s_releasedAhbs, 0);
        using var externalTextures = new ExternalTextureHost(
            hostContext.TryPostMainThreadAction,
            4UL * 1024 * 1024,
            closeFenceFd: _ => closedFds++);
        hostContext.AttachExternalTextureHost(externalTextures);

        var bridge = new RaviaBridgeServices();
        var pluginDisposables = new List<IDisposable>();
        _ = config.ApplyToHost(hostContext, bridge, externalTextures, pluginDisposables);

        if (!bridge.TryGetService<ICameraService>(out ICameraService? resolvedCam) || !ReferenceEquals(resolvedCam, camera))
        {
            throw new InvalidOperationException("M6a2 AOT self-check failed: UseCamera did not register ICameraService.");
        }

        ComponentScene<RaviaComponent> scene = ComponentSceneFactory.CreateDeferred(config);
        using var arena = new FrameArena();
        using var gpuContext = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 320);
        using var viewportManager = new GpuViewportManager(headless);

        scene.AttachBridge(bridge);
        scene.AttachViewportManager(viewportManager);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);
        var root = (M6a2RootComponent)scene.Root;

        // Verify AHB fallback latch & single cleanup on desktop (non-Android).
        ExternalTextureId ahbTexId = externalTextures.RegisterTexture();
        if (!externalTextures.TryGetViewport(ahbTexId, out IGpuViewport? ahbViewport))
        {
            throw new InvalidOperationException("M6a2 AOT self-check failed: TryGetViewport returned false.");
        }

        root.ProbeViewport = ahbViewport;
        bool published = externalTextures.PublishAndroidHardwareBuffer(
            ahbTexId,
            new nint(0x1234),
            width: 4,
            height: 4,
            fenceFd: 42,
            releaseCallback: GetReleaseAhbPtr(),
            releaseContext: new nint(0x1234));
        if (!published)
        {
            throw new InvalidOperationException("M6a2 AOT self-check failed: PublishAndroidHardwareBuffer returned false.");
        }

        var renderer = new AotHeadlessRendererAdapter(gpuContext, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 320f, 1f));
        _ = controller.StepIfDirty();

        int released = Volatile.Read(ref s_releasedAhbs);
        if (!externalTextures.IsAndroidHardwareBufferFallbackActive(ahbTexId) || closedFds != 1 || released != 1)
        {
            throw new InvalidOperationException(
                $"M6a2 AOT self-check failed: AHB fallback={externalTextures.IsAndroidHardwareBufferFallbackActive(ahbTexId)} closedFds={closedFds} released={released}.");
        }

        root.ProbeViewport = null;
        _ = externalTextures.UnregisterTexture(ahbTexId);

        // 3. Verify 0 B steady-state render GC for <CameraView> + <RichTextEditor>.
        for (int i = 0; i < 4; i++)
        {
            root.MarkDirty();
            _ = controller.StepIfDirty();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            root.MarkDirty();
            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        if (gcDelta != 0)
        {
            throw new InvalidOperationException($"M6a2 AOT self-check failed: steady-state render allocated {gcDelta} B (expected 0 B).");
        }

        // Clean teardown.
        scene.UnmountScene();
        scene.AttachViewportManager(null);
        scene.AttachBridge(null);
        for (int i = pluginDisposables.Count - 1; i >= 0; i--)
        {
            pluginDisposables[i].Dispose();
        }

        bridge.Dispose();
    }

    private sealed class AotHeadlessRendererAdapter(RaviaGpuContext context, RaviaHeadlessRenderer headless) : IFrameRenderer
    {
        private ThemePalette _palette;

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
