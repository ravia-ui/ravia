using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests.Viewports;

public sealed class GpuViewportPipelineTests
{
    private const string TwoColorWgsl = """
        struct Uniforms {
            top_color: vec4<f32>,
            bottom_color: vec4<f32>,
        };
        @group(0) @binding(0) var<uniform> u: Uniforms;
        struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32> };

        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> VsOut {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            var o: VsOut;
            o.pos = vec4<f32>(p[idx], 0.0, 1.0);
            o.uv = vec2<f32>(o.pos.x * 0.5 + 0.5, 0.5 - o.pos.y * 0.5);
            return o;
        }

        @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
            return select(u.bottom_color, u.top_color, in.uv.y < 0.5);
        }
        """;

    private const string MeshDepthWgsl = """
        struct VsIn { @location(0) pos: vec3<f32>, @location(1) col: vec4<f32> };
        struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) col: vec4<f32> };
        @vertex fn vs_main(v: VsIn) -> VsOut {
            var o: VsOut;
            o.pos = vec4<f32>(v.pos, 1.0);
            o.col = v.col;
            return o;
        }
        @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> { return in.col; }
        """;

    private const string SolidBgDepthWgsl = """
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            return vec4<f32>(p[idx], 0.99, 1.0);
        }
        @fragment fn fs_main() -> @location(0) vec4<f32> {
            return vec4<f32>(0.0, 0.0, 1.0, 1.0);
        }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct TwoColorUniforms
    {
        public float TopR, TopG, TopB, TopA;
        public float BotR, BotG, BotB, BotA;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshVertex
    {
        public float X, Y, Z;
        public float R, G, B, A;
    }

    [Fact]
    public void Headless_Shader_RoundedClip_FlipY_Premul_Border_Overlay_And_A11y()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(96, 96);
        using var vpManager = new GpuViewportManager(headless);

        var viewport = new TwoColorViewport(
            new GpuViewportOptions(
                GpuViewportDepthFormat.None,
                1,
                GpuViewportFlags.FlipY | GpuViewportFlags.PremultipliedAlpha),
            new TwoColorUniforms
            {
                // Premultiplied 50% red on top; opaque green on bottom.
                TopR = 0.5f,
                TopG = 0f,
                TopB = 0f,
                TopA = 0.5f,
                BotR = 0f,
                BotG = 1f,
                BotB = 0f,
                BotA = 1f,
            });

        var root = new ViewportWithOverlayRoot(viewport);
        var scene = new ComponentScene<ViewportWithOverlayRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessReadbackRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(96f, 96f, 1f));

        FrameStepResult step = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(1, viewport.RenderCount);

        // 1. Rounded corner (1, 1) outside rounded-xl (12px) should show app background (black 0,0,0) and NOT viewport green.
        int corner = ((1 * 96) + 1) * 4;
        Assert.True(pixels[corner + 1] < 20, $"Corner pixel should be clipped by rounded-xl, got G={pixels[corner + 1]}");

        // 2. Border pixel at top center (48, 0) should show yellow border (255, 255, 0) over viewport.
        int borderPx = 48 * 4;
        Assert.True(pixels[borderPx] > 200 && pixels[borderPx + 1] > 200 && pixels[borderPx + 2] < 40);

        // 3. FlipY: upper-right interior (76, 20) samples texture bottom => opaque green (0, 255, 0).
        int upperRight = ((20 * 96) + 76) * 4;
        Assert.True(pixels[upperRight + 1] > 240 && pixels[upperRight] < 15,
            $"Expected FlipY green at upper-right, got RGBA=({pixels[upperRight]},{pixels[upperRight + 1]},{pixels[upperRight + 2]},{pixels[upperRight + 3]})");

        // 4. PremultipliedAlpha + FlipY: lower-right interior (76, 76) samples texture top => 50% red over black (~128, 0, 0).
        int lowerRight = ((76 * 96) + 76) * 4;
        Assert.True(pixels[lowerRight] is >= 115 and <= 140 && pixels[lowerRight + 1] < 15,
            $"Expected unpremultiplied 50% red over black, got RGBA=({pixels[lowerRight]},{pixels[lowerRight + 1]},{pixels[lowerRight + 2]},{pixels[lowerRight + 3]})");

        // 5. Direct `.ravia` child overlay button at top-left (16, 16) composites cleanly ON TOP (white 255,255,255).
        int overlayPx = ((16 * 96) + 16) * 4;
        Assert.True(pixels[overlayPx] > 240 && pixels[overlayPx + 1] > 240 && pixels[overlayPx + 2] > 240);

        // 6. AccessibilityTreeBuilder must classify interactive <GpuViewport> as Group AND keep its child <Button>!
        AccessibilityTree a11y = controller.BuildAccessibilityTree();
        bool hasViewportGroup = false;
        bool hasHudButton = false;
        foreach (AccessibilityNode node in a11y.Nodes)
        {
            if (node.Role == AccessibilityRole.Group && node.Label == "Interactive WGSL Viewport")
            {
                hasViewportGroup = true;
            }
            else if (node.Role == AccessibilityRole.Button && node.Label == "HUD Action")
            {
                hasHudButton = true;
            }
        }

        Assert.True(hasViewportGroup);
        Assert.True(hasHudButton);
    }

    [Fact]
    public void Headless_Mesh_VertexIndex_Depth24Plus_AlwaysNoWrite_And_DepthMismatch()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless);

        var meshVp = new DepthMeshViewport();
        var root = new SingleViewportRoot(meshVp);
        var scene = new ComponentScene<SingleViewportRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessReadbackRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controller.StepIfDirty();

        // Corner (4, 4) => blue from AlwaysNoWrite background pass.
        int corner = ((4 * 64) + 4) * 4;
        Assert.True(pixels[corner + 2] > 240 && pixels[corner] < 15);

        // Center (32, 32) => near green triangle wins Depth24Plus test over far red triangle drawn second.
        int center = ((32 * 64) + 32) * 4;
        Assert.True(pixels[center + 1] > 240 && pixels[center] < 15,
            $"Expected near green triangle to win depth test, got RGBA=({pixels[center]},{pixels[center + 1]},{pixels[center + 2]},{pixels[center + 3]})");

        // Verify depth-mode mismatch returns RaviaStatus.InvalidArgument cleanly when executing a
        // GpuDepthMode.None pipeline against a Depth24Plus viewport surface.
        GpuViewportHandle depthHandle = headless.CreateViewport(
            new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.None));
        headless.ResizeViewport(depthHandle, 16, 16);
        var noDepthDesc = GpuPipelineDescriptor.Fullscreen(SolidBgDepthWgsl, depthMode: GpuDepthMode.None);
        GpuPipelineHandle badPipe = headless.CreatePipeline(in noDepthDesc);
        try
        {
            GpuDrawCommand[] badCmds =
            [
                new GpuDrawCommand
                {
                    Pipeline = badPipe,
                    VertexOrIndexCount = 3,
                    InstanceCount = 1,
                },
            ];
            var mismatchEx = Assert.Throws<RaviaNativeException>(() =>
                headless.ExecuteViewportPass(
                    depthHandle,
                    badCmds,
                    ReadOnlySpan<byte>.Empty,
                    0f, 0f, 0f, 1f,
                    1f,
                    GpuLoadOp.Clear,
                    GpuDepthLoadOp.Clear));
            Assert.Equal(RaviaStatus.InvalidArgument, mismatchEx.Status);
        }
        finally
        {
            headless.DestroyPipeline(badPipe);
            headless.DestroyViewport(depthHandle);
        }
    }

    [Fact]
    public void TextInputHover_DoesNotDispatchPointerMove_And_OptionsChangeRecreatesSurface()
    {
        // 1. Verify hovering over an unpressed <TextInput> (which sets PointerCapture, NOT PointerMove)
        //    never dispatches UiEventKind.PointerMove.
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var probe = new TextInputHoverProbe();
        var probeScene = new ComponentScene<TextInputHoverProbe>(probe);
        FrameBuilder probeBuilder = arena.BeginFrame(200f, 60f, 1f);
        probeScene.Render(ref probeBuilder, ViewportMetrics.FromLogical(200f, 60f, 1f));
        gpuCtx.ComputeLayout(arena);

        probeScene.InteractionController.HandlePointerMove(arena, probeScene.Host, 20f, 20f);
        probeScene.InteractionController.HandlePointerMove(arena, probeScene.Host, 30f, 20f);
        Assert.Equal(0, probe.PointerMoveCount);

        // 2. Verify dynamic GpuViewportOptions change (DepthFormat None -> Depth24Plus) recreates surface cleanly.
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless);
        var mutableVp = new MutableOptionsViewport();
        var root = new SingleViewportRoot(mutableVp);
        var scene = new ComponentScene<SingleViewportRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessReadbackRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controller.StepIfDirty();
        ulong bytesWithoutDepth = vpManager.GetStats().ResidentBytes;
        Assert.True(bytesWithoutDepth > 0);

        mutableVp.EnableDepth = true;
        mutableVp.RequestRedraw();
        _ = controller.StepIfDirty();
        ulong bytesWithDepth = vpManager.GetStats().ResidentBytes;
        Assert.True(bytesWithDepth > bytesWithoutDepth, "Enabling Depth24Plus should allocate depth attachment bytes");
    }

    [Fact]
    public void CachedViewportRedraw_Tick_ThemeCoalesce_TransientRenderFailed_And_IdleZero()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless);

        var vp = new TwoColorViewport(
            GpuViewportOptions.Default,
            new TwoColorUniforms { TopR = 1f, TopA = 1f, BotR = 1f, BotA = 1f });
        var root = new SingleViewportRoot(vp);
        var scene = new ComponentScene<SingleViewportRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessReadbackRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: FullRender.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, root.RenderCalls);
        Assert.Equal(1, controller.FullRenderCount);

        // Idle when nothing dirty.
        Assert.False(controller.IsDirty);
        Assert.False(controller.HasActiveAnimations);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Enable 120 Hz viewport animation: TickAnimations steps viewport WITHOUT dirtying layout!
        vp.SetAnimating(true);
        Assert.True(controller.HasActiveAnimations);
        Assert.True(controller.TickAnimations(1f / 120f));
        vp.Uniforms = new TwoColorUniforms { TopG = 1f, TopA = 1f, BotG = 1f, BotA = 1f };

        FrameStepResult cachedStep = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, cachedStep.Kind);
        Assert.Equal(1, root.RenderCalls); // Zero .ravia Render() calls!
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(1, controller.CachedRedrawCount);
        Assert.True(pixels[1] > 240 && pixels[0] < 15); // Updated to green!

        // Coalesce simultaneous ThemeDirty + ViewportDirty into 1 single cached present!
        int cachedBefore = controller.CachedRedrawCount;
        controller.SwapThemePalette(ThemePalettes.Light);
        vp.Uniforms = new TwoColorUniforms { TopB = 1f, TopA = 1f, BotB = 1f, BotA = 1f };
        vp.RequestRedraw();
        FrameStepResult coalesced = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, coalesced.Kind);
        Assert.Equal(cachedBefore + 1, controller.CachedRedrawCount);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.False(controller.IsDirty);

        // Transient RenderFailed on cached redraw preserves dirty state for retry!
        vp.SetAnimating(false);
        vp.RequestRedraw();
        renderer.FailNextCachedRedraw = true;
        Assert.Throws<RaviaNativeException>(() => controller.StepIfDirty());
        Assert.True(controller.IsDirty); // Preserved!
        renderer.FailNextCachedRedraw = false;
        Assert.Equal(FrameStepKind.CachedViewportRedraw, controller.StepIfDirty().Kind);
        Assert.False(controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
    }

    [Fact]
    public void Lifecycle_Memoization_Purge_DeviceLost_Budget_BadWgsl_NullViewport_And_MobileDrag()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless1 = new RaviaHeadlessRenderer(64, 64);
        using var headless2 = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless1);

        // 1. Bad WGSL returns RaviaStatus.ShaderCompileFailed cleanly.
        var badDesc = GpuPipelineDescriptor.Fullscreen("invalid @@@ wgsl");
        var badEx = Assert.Throws<RaviaNativeException>(() => headless1.CreatePipeline(in badDesc));
        Assert.Equal(RaviaStatus.ShaderCompileFailed, badEx.Status);

        // 2. BudgetExceeded enforced cleanly.
        headless1.SetViewportBudget(4096);
        GpuViewportHandle budgetVp = headless1.CreateViewport(GpuViewportOptions.Default);
        var budgetEx = Assert.Throws<RaviaNativeException>(() => headless1.ResizeViewport(budgetVp, 64, 64));
        Assert.Equal(RaviaStatus.BudgetExceeded, budgetEx.Status);
        headless1.DestroyViewport(budgetVp);
        headless1.SetViewportBudget(16UL * 1024 * 1024);

        // 3. Memoized child holding <GpuViewport> + Android SuspendSurface/ResumeSurface + Background purge.
        var vp = new TwoColorViewport(
            GpuViewportOptions.Default,
            new TwoColorUniforms { TopR = 1f, TopA = 1f, BotR = 1f, BotA = 1f });
        var root = new MemoizedViewportParent(vp);
        var scene = new ComponentScene<MemoizedViewportParent>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels1 = new byte[headless1.RequiredBufferLength];
        var renderer1 = new HeadlessReadbackRenderer(gpuCtx, headless1, pixels1);
        var controller = new FrameLoopController(scene, arena, renderer1, ViewportMetrics.FromLogical(64f, 64f, 1f));
        _ = controller.StepIfDirty();
        Assert.True(pixels1[0] > 240);
        Assert.True(vpManager.GetStats().ResidentBytes > 0);

        // Background purge drops offscreen VRAM to 0 and recovers cleanly on foreground resume.
        controller.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);
        controller.HandleLifecycleChanged(AppLifecycleState.Active);
        _ = controller.StepIfDirty();
        Assert.True(vpManager.GetStats().ResidentBytes > 0);
        Assert.True(pixels1[0] > 240);

        // Android SuspendSurface -> RebindBackend(headless2) -> ResumeSurface (with memoized clean child!).
        int lostBefore = vp.DeviceLostCount;
        vpManager.RebindBackend(null);
        controller.SuspendSurface();
        Assert.True(vp.DeviceLostCount > lostBefore);

        byte[] pixels2 = new byte[headless2.RequiredBufferLength];
        var renderer2 = new HeadlessReadbackRenderer(gpuCtx, headless2, pixels2);
        vpManager.RebindBackend(headless2);
        controller.ResumeSurface(renderer2);
        _ = controller.StepIfDirty();
        Assert.True(pixels2[0] > 240, "Memoized child viewport must patch handle and render on resumed device");

        // 4. Mobile TouchScrollGestureRecognizer bypasses 8pt scroll cancellation on PointerMove+PointerCapture <GpuViewport>.
        var touch = new TouchScrollGestureRecognizer(controller);
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 20f, 20f, 0.0)));
        Assert.True(controller.HasRawPointerMoveCapture);
        // Move > 25pt (well past 8pt slop) — must deliver PointerMove, NOT cancel capture!
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 50f, 50f, 0.016)));
        Assert.True(root.ChildMoveCount > 0);
        Assert.True(controller.HasRawPointerMoveCapture);
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 50f, 50f, 0.032)));
        Assert.False(controller.HasRawPointerMoveCapture);

        // 5. Null Viewport renders cleanly without crashing or allocating native handles.
        root.SetViewport(null);
        _ = controller.StepIfDirty();
        Assert.Equal(0u, vpManager.GetStats().ActiveViewportCount);
    }

    private sealed class HeadlessReadbackRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _ctx;
        private readonly RaviaHeadlessRenderer _headless;
        private readonly byte[] _pixels;
        private ThemePalette _palette = ThemePalettes.Dark;

        public bool FailNextCachedRedraw { get; set; }

        public HeadlessReadbackRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless, byte[] pixels)
        {
            _ctx = ctx;
            _headless = headless;
            _pixels = pixels;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _ctx.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            _headless.RenderFrame(_ctx, arena, in _palette, _pixels);

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            _headless.RenderFrame(_ctx, arena, in _palette, out cachedFrameGeneration, _pixels);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return _headless.RenderFrame(_ctx, arena, in palette, out cachedFrameGeneration, _pixels);
        }

        public RaviaRenderStats RedrawCached() =>
            _headless.SetThemeAndRedraw(in _palette, _pixels);

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            if (FailNextCachedRedraw)
            {
                throw new RaviaNativeException("simulated_occluded", RaviaStatus.RenderFailed);
            }

            return _headless.TrySetThemeAndRedraw(in _palette, out stats, _pixels);
        }

        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
        {
            if (FailNextCachedRedraw)
            {
                throw new RaviaNativeException("simulated_occluded", RaviaStatus.RenderFailed);
            }

            return _headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats, _pixels);
        }

        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            if (FailNextCachedRedraw)
            {
                throw new RaviaNativeException("simulated_occluded", RaviaStatus.RenderFailed);
            }

            _palette = palette;
            return _headless.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats, _pixels);
        }
    }

    private sealed class TwoColorViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;
        private GpuPipelineHandle _pipe;
        private uint _epoch;
        private bool _animating;

        public TwoColorViewport(GpuViewportOptions options, TwoColorUniforms uniforms)
        {
            Options = options;
            Uniforms = uniforms;
        }

        public GpuViewportOptions Options { get; }
        public TwoColorUniforms Uniforms { get; set; }
        public int RenderCount { get; private set; }
        public int DeviceLostCount { get; private set; }
        public bool WantsAnimationTick => _animating;

        public void SetAnimating(bool animating) => _animating = animating;
        public void RequestRedraw() => _host?.RequestRedraw();
        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

        public void Tick(float deltaTimeSeconds)
        {
            _ = deltaTimeSeconds;
            if (_animating)
            {
                _host?.RequestRedraw();
            }
        }

        public void OnGpuDeviceLost()
        {
            DeviceLostCount++;
            _pipe = GpuPipelineHandle.None;
            _epoch = 0;
        }

        public void Render(ref GpuViewportRenderContext ctx)
        {
            RenderCount++;
            if (!_pipe.IsValid || _epoch != ctx.DeviceEpoch)
            {
                var desc = GpuPipelineDescriptor.Fullscreen<TwoColorUniforms>(TwoColorWgsl);
                _pipe = ctx.CreatePipeline(in desc);
                _epoch = ctx.DeviceEpoch;
            }

            TwoColorUniforms u = Uniforms;
            ctx.Clear(0f, 0f, 0f, 0f);
            ctx.SetPipeline(_pipe);
            ctx.SetUniform(in u);
            ctx.Draw(3);
        }
    }

    private sealed class DepthMeshViewport : IGpuViewport
    {
        private GpuPipelineHandle _bgPipe;
        private GpuPipelineHandle _meshPipe;
        private GpuBufferHandle _vb;
        private GpuBufferHandle _ib;
        private uint _epoch;

        public GpuViewportOptions Options => new(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.None);

        public void OnGpuDeviceLost()
        {
            _bgPipe = GpuPipelineHandle.None;
            _meshPipe = GpuPipelineHandle.None;
            _vb = GpuBufferHandle.None;
            _ib = GpuBufferHandle.None;
            _epoch = 0;
        }

        public void Render(ref GpuViewportRenderContext ctx)
        {
            if (!_meshPipe.IsValid || _epoch != ctx.DeviceEpoch)
            {
                var bgDesc = GpuPipelineDescriptor.Fullscreen(
                    SolidBgDepthWgsl,
                    blendMode: GpuBlendMode.Replace,
                    depthMode: GpuDepthMode.AlwaysNoWrite);
                _bgPipe = ctx.CreatePipeline(in bgDesc);

                var attrs = new[]
                {
                    new GpuVertexAttribute(GpuVertexFormat.Float32x3, 0, 0),
                    new GpuVertexAttribute(GpuVertexFormat.Float32x4, 12, 1),
                };
                var meshDesc = GpuPipelineDescriptor.Mesh(
                    MeshDepthWgsl,
                    attrs,
                    vertexStride: 28,
                    blendMode: GpuBlendMode.Replace,
                    depthMode: GpuDepthMode.LessWrite);
                _meshPipe = ctx.CreatePipeline(in meshDesc);

                ReadOnlySpan<MeshVertex> verts =
                [
                    new MeshVertex { X = -0.8f, Y = -0.8f, Z = 0.2f, R = 0f, G = 1f, B = 0f, A = 1f },
                    new MeshVertex { X = 0.8f, Y = -0.8f, Z = 0.2f, R = 0f, G = 1f, B = 0f, A = 1f },
                    new MeshVertex { X = 0.0f, Y = 0.8f, Z = 0.2f, R = 0f, G = 1f, B = 0f, A = 1f },
                    new MeshVertex { X = -0.8f, Y = -0.8f, Z = 0.8f, R = 1f, G = 0f, B = 0f, A = 1f },
                    new MeshVertex { X = 0.8f, Y = -0.8f, Z = 0.8f, R = 1f, G = 0f, B = 0f, A = 1f },
                    new MeshVertex { X = 0.0f, Y = 0.8f, Z = 0.8f, R = 1f, G = 0f, B = 0f, A = 1f },
                ];
                ReadOnlySpan<ushort> indices = [0, 1, 2, 3, 4, 5];
                _vb = ctx.CreateBuffer(GpuBufferUsage.Vertex, verts);
                _ib = ctx.CreateBuffer(GpuBufferUsage.Index, indices);
                _epoch = ctx.DeviceEpoch;
            }

            ctx.Clear(0f, 0f, 0f, 1f, clearDepth: 1f);
            ctx.SetPipeline(_bgPipe);
            ctx.SetVertexBuffer(GpuBufferHandle.None);
            ctx.Draw(3);

            ctx.SetPipeline(_meshPipe);
            ctx.SetVertexBuffer(_vb);
            ctx.SetIndexBuffer(_ib, GpuIndexFormat.Uint16);
            ctx.DrawIndexed(6);
        }
    }

    private sealed class ViewportWithOverlayRoot(IGpuViewport viewport) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromHexRgba(0x000000FFu),
            };
            b.OpenBox(in rootStyle, selfId.Value, 1u);

            Style vpStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromHexRgba(0x000000FFu),
                BorderWidth = 2f,
                BorderColor = ColorToken.FromHexRgba(0xFFFF00FFu),
                BorderRadius = Corners.All(12f),
                Overflow = OverflowMode.Clip,
            };
            b.OpenGpuViewport(
                in vpStyle,
                viewport,
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.PointerMove | InteractionFlags.PointerCapture,
                eventSlotId: 1,
                ariaLabel: "Interactive WGSL Viewport");

            Style btnStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(top: 10f, right: float.NaN, bottom: float.NaN, left: 10f),
                Width = Dimension.Px(20f),
                Height = Dimension.Px(20f),
                Background = ColorToken.FromHexRgba(0xFFFFFFFFu),
            };
            uint btnNode = b.OpenButton(in btnStyle, selfId.Value, 20u, eventSlotId: 2);
            b.SetAccessibilityLabel(btnNode, selfId.Value, 20u, "HUD Action");
            b.CloseButton();

            b.CloseGpuViewport();
            b.CloseBox();
        }
    }

    private sealed class SingleViewportRoot(IGpuViewport viewport) : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            Style vpStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenGpuViewport(in vpStyle, viewport, selfId.Value, 10u);
            b.CloseGpuViewport();
        }
    }

    private sealed class MemoizedViewportParent : RaviaComponent
    {
        private IGpuViewport? _viewport;
        private MemoizedViewportChild? _child;

        public MemoizedViewportParent(IGpuViewport? viewport) => _viewport = viewport;

        public int ChildMoveCount => _child?.MoveCount ?? 0;

        public void SetViewport(IGpuViewport? viewport)
        {
            _viewport = viewport;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenBox(in rootStyle, selfId.Value, 1u);

            if (!b.TryGetChild<MemoizedViewportChild>(selfId, 1u, 0u, out MemoizedViewportChild? child, out ComponentId childId))
            {
                child = new MemoizedViewportChild();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            _child = child;
            bool changed = !ReferenceEquals(child.Viewport, _viewport);
            if (changed)
            {
                child.Viewport = _viewport;
            }

            b.RenderChild(child, childId, changed);
            b.CloseBox();
        }
    }

    private sealed class MemoizedViewportChild : RaviaComponent
    {
        public IGpuViewport? Viewport { get; set; }
        public int MoveCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style vpStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenGpuViewport(
                in vpStyle,
                Viewport,
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.PointerMove | InteractionFlags.PointerCapture,
                eventSlotId: 1);
            b.CloseGpuViewport();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.PointerMove)
            {
                MoveCount++;
            }
        }
    }

    private sealed class TextInputHoverProbe : RaviaComponent
    {
        public int PointerMoveCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(60f),
            };
            b.TextInput(
                in rootStyle,
                value: "hello",
                hasControlledValue: true,
                componentId: selfId.Value,
                stableKey: 1u,
                eventSlotId: 1);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind == UiEventKind.PointerMove)
            {
                PointerMoveCount++;
            }
        }
    }

    private sealed class MutableOptionsViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;
        public bool EnableDepth { get; set; }

        public GpuViewportOptions Options => new(
            EnableDepth ? GpuViewportDepthFormat.Depth24Plus : GpuViewportDepthFormat.None,
            1,
            GpuViewportFlags.None);

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;
        public void RequestRedraw() => _host?.RequestRedraw();

        public void Render(ref GpuViewportRenderContext ctx)
        {
            ctx.Clear(0.1f, 0.2f, 0.3f, 1f, clearDepth: 1f);
        }
    }
}
