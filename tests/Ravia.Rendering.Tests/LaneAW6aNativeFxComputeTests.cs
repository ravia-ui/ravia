using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed unsafe class LaneAW6aNativeFxComputeTests
{
    private const string ComputeVertexWgsl = """
        struct Params { color: vec4<f32> };
        struct Vert { px: f32, py: f32, r: f32, g: f32, b: f32, a: f32 };
        @group(0) @binding(0) var<uniform> u: Params;
        @group(0) @binding(1) var<storage, read_write> verts: array<Vert>;

        @compute @workgroup_size(1)
        fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
            let positions = array<vec2<f32>, 3>(
                vec2<f32>(-1.0, -1.0),
                vec2<f32>(3.0, -1.0),
                vec2<f32>(-1.0, 3.0)
            );
            let i = gid.x;
            if (i < 3u) {
                verts[i] = Vert(positions[i].x, positions[i].y, u.color.r, u.color.g, u.color.b, u.color.a);
            }
        }
        """;

    private const string RenderVertexWgsl = """
        struct VIn { @location(0) pos: vec2<f32>, @location(1) col: vec4<f32> };
        struct VOut { @builtin(position) pos: vec4<f32>, @location(0) col: vec4<f32> };
        @vertex fn vs_main(v: VIn) -> VOut { return VOut(vec4<f32>(v.pos, 0.0, 1.0), v.col); }
        @fragment fn fs_main(i: VOut) -> @location(0) vec4<f32> { return i.col; }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorUniform
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    private sealed class TestComputeViewport : IGpuViewport
    {
        private static readonly GpuVertexAttribute[] Attrs =
        [
            new(GpuVertexFormat.Float32x2, 0u, 0u),
            new(GpuVertexFormat.Float32x4, 8u, 1u),
        ];

        private GpuComputePipelineHandle _computePipeline;
        private GpuPipelineHandle _renderPipeline;
        private GpuBufferHandle _vertexStorageBuffer;
        private uint _epoch;

        public ColorUniform Color = new() { R = 0.25f, G = 0.75f, B = 0.5f, A = 1.0f };
        public bool LastObservedSupportsCompute { get; private set; }
        public bool ForceAttemptComputeWhenUnsupported { get; set; }

        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public void OnGpuDeviceLost()
        {
            _computePipeline = GpuComputePipelineHandle.None;
            _renderPipeline = GpuPipelineHandle.None;
            _vertexStorageBuffer = GpuBufferHandle.None;
            _epoch = 0;
        }

        public void Render(ref GpuViewportRenderContext context)
        {
            LastObservedSupportsCompute = context.SupportsCompute;
            context.Clear(0.05f, 0.05f, 0.05f, 1.0f);
            if (!context.SupportsCompute && !ForceAttemptComputeWhenUnsupported)
            {
                return;
            }

            if (!_computePipeline.IsValid || _epoch != context.DeviceEpoch)
            {
                _vertexStorageBuffer = context.CreateBuffer(
                    GpuBufferUsage.Storage | GpuBufferUsage.Vertex,
                    3u * 24u);
                GpuComputePipelineDescriptor cdesc = GpuComputePipelineDescriptor.Create<ColorUniform>(
                    ComputeVertexWgsl,
                    entryPoint: "cs_main",
                    storageBufferCount: 1u,
                    storageBufferReadOnlyMask: 0u);
                _computePipeline = context.CreateComputePipeline(in cdesc);

                var rdesc = new GpuPipelineDescriptor
                {
                    WgslSource = RenderVertexWgsl,
                    VertexEntry = "vs_main",
                    FragmentEntry = "fs_main",
                    VertexAttributes = Attrs,
                    VertexStride = 24u,
                    Topology = GpuPrimitiveTopology.TriangleList,
                    BlendMode = GpuBlendMode.PremultipliedAlpha,
                    DepthMode = GpuDepthMode.None,
                    UniformSizeBytes = 0u,
                };
                _renderPipeline = context.CreatePipeline(in rdesc);
                _epoch = context.DeviceEpoch;
            }

            context.SetUniform(in Color);
            context.DispatchCompute(_computePipeline, _vertexStorageBuffer, workgroupsX: 3u);
            context.ClearUniform();
            context.SetPipeline(_renderPipeline);
            context.SetVertexBuffer(_vertexStorageBuffer);
            context.Draw(vertexCount: 3u);
        }
    }

    // Must-Fail Rows #1-#5 + O(1) theme swap across FX and LightScene
    [Fact]
    public void EndToEnd_GlassInnerShadowMeshLightAndNativeHostTint_RenderAndThemeSwap()
    {
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(160, 120);
        using var arena = new FrameArena();
        byte[] rgbaA = new byte[160 * 120 * 4];
        byte[] rgbaB = new byte[160 * 120 * 4];

        ThemePalette dark = ThemePalettes.Dark;
        BuildRichFxFrame(arena, RenderCapabilities.AllGpu, timeSeconds: 1.0f);
        RaviaRenderStats statsA = headless.RenderFrame(ctx, arena, in dark, rgbaA);
        Assert.True(statsA.DrawCalls >= 3);

        // O(1) theme swap without relayout updates theme-indexed FX & LightScene output cleanly.
        ThemePalette brightPalette = ThemePalettes.Light;
        RaviaRenderStats statsB = headless.SetThemeAndRedraw(in brightPalette, rgbaB);
        Assert.True(statsB.DrawCalls >= 3);
        Assert.NotEqual(rgbaA, rgbaB);

        // M14 capability-disabled fallback renders cleanly with zero crash and legible fill.
        byte[] rgbaDisabled = new byte[160 * 120 * 4];
        BuildRichFxFrame(arena, RenderCapabilities.None, timeSeconds: 1.0f);
        _ = headless.RenderFrame(ctx, arena, in dark, rgbaDisabled);
        Assert.NotEqual(rgbaA, rgbaDisabled);
    }

    // Must-Fail Row #6: WGSL Compute end-to-end + RenderCapabilities.ComputeShaders gating
    [Fact]
    public void GpuViewportCompute_EndToEndDispatchAndCapabilityDisabledGuard()
    {
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var arena = new FrameArena();
        using var manager = new GpuViewportManager(headless);
        var host = new ComponentHost();
        var viewport = new TestComputeViewport();
        byte[] rgba = new byte[64 * 64 * 4];
        ThemePalette dark = ThemePalettes.Dark;
        InteractionSnapshot emptyInteraction = default;

        Assert.True(headless.SupportsCompute);

        // Enabled path: compute writes green-cyan triangle vertices into Storage|Vertex buffer and renders it.
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        host.BeginRenderFrame();
        FrameBuilder ui = arena.BeginFrame(64f, 64f, 1f, in emptyInteraction, host);
        _ = ui.OpenBox(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) });
        _ = ui.OpenGpuViewport(
            Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) },
            viewport,
            componentId: 1,
            stableKey: 1);
        ui.CloseGpuViewport();
        ui.CloseBox();

        ctx.ComputeLayout(arena);
        manager.PrepareViewports(arena, host.ViewportSlots);
        _ = headless.RenderFrame(ctx, arena, in dark, rgba);

        Assert.True(viewport.LastObservedSupportsCompute);
        int mid = ((32 * 64) + 32) * 4;
        Assert.InRange(rgba[mid], 58, 70);      // R ~ 0.25 * 255 = 64
        Assert.InRange(rgba[mid + 1], 185, 198); // G ~ 0.75 * 255 = 191
        Assert.InRange(rgba[mid + 2], 122, 134); // B ~ 0.50 * 255 = 128

        // Capability-disabled path: SupportsCompute == false and CreateComputePipeline/DispatchCompute throw NotSupportedException.
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu & ~RenderCapabilities.ComputeShaders);
        viewport.ForceAttemptComputeWhenUnsupported = false;
        host.BeginRenderFrame();
        FrameBuilder uiOff = arena.BeginFrame(64f, 64f, 1f, in emptyInteraction, host);
        _ = uiOff.OpenBox(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) });
        _ = uiOff.OpenGpuViewport(
            Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) },
            viewport,
            componentId: 1,
            stableKey: 1);
        uiOff.CloseGpuViewport();
        uiOff.CloseBox();
        manager.RequestRedraw();
        ctx.ComputeLayout(arena);
        manager.PrepareViewports(arena, host.ViewportSlots);
        Assert.False(viewport.LastObservedSupportsCompute);

        viewport.ForceAttemptComputeWhenUnsupported = true;
        manager.RequestRedraw();
        Assert.Throws<NotSupportedException>(() => manager.PrepareViewports(arena, host.ViewportSlots));
    }

    // Must-Fail Row #8: Zero-GC steady-state render loop across Glass + FX + Procedural FX + LightScene + NativeHost tint + WGSL Compute
    [Fact]
    public void SteadyState_FullM13FxLightAndComputeLoop_AllocatesZeroManagedBytes()
    {
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(32, sizeof(NodeEffectExt));

        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var arena = new FrameArena();
        using var manager = new GpuViewportManager(headless);
        var host = new ComponentHost();
        var viewport = new TestComputeViewport();
        byte[] rgba = new byte[128 * 128 * 4];
        ThemePalette dark = ThemePalettes.Dark;
        InteractionSnapshot emptyInteraction = default;

        void RunOneFrame(float t)
        {
            arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
            host.BeginRenderFrame();
            FrameBuilder ui = arena.BeginFrame(128f, 128f, 1f, in emptyInteraction, host);
            uint root = ui.OpenBox(Style.Default with
            {
                Width = Dimension.Px(128f),
                Height = Dimension.Px(128f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            });

            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x14213DFFu),
                ColorToken.FromHexRgba(0x1E1B4BFFu),
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x164E63FFu),
                warp: 0.2f);
            ui.AttachFxDescriptor(root, in mesh);

            LightSceneDesc ls = LightSceneDesc.Default with
            {
                AmbientIntensity = 0.2f,
                Flags = LightSceneFlags.EnableShadows | LightSceneFlags.EnableSpecular | LightSceneFlags.ClipToSceneBounds,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(40f, 40f, ColorToken.FromTheme(ThemeColorId.Accent), z: 48f, radius: 140f, intensity: 1.2f),
            ];
            ui.AttachLightScene(root, in ls, lights);

            uint card = ui.OpenBox(Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(48f),
                BorderRadius = Corners.All(10f),
                Background = ColorToken.FromHexRgba(0xFFFFFF28u),
            });
            StyleOverride glassOv = StyleOverride.Empty.WithBackdropBlur(8f);
            ui.ApplyStyleOverrideEffects(card, in glassOv);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 10f, refractionStrength: 0.35f);
            ui.AttachFxDescriptor(card, in glass);
            ReadOnlySpan<InnerShadow> inner =
            [
                new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000044u)),
            ];
            ui.AttachInnerShadows(card, inner);
            ui.CloseBox();

            _ = ui.OpenGpuViewport(
                Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) },
                viewport,
                componentId: 42,
                stableKey: 7);
            ui.CloseGpuViewport();

            // Procedural FX node inside the zero-GC steady-state loop.
            uint procNode = ui.Box(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(20f) });
            var aurora = new GpuFxDescriptor
            {
                Kind = GpuFxKind.Aurora,
                LayerMode = GpuFxLayerMode.Fill,
                Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
                TimeSeconds = t,
                Seed = 2f,
                Intensity = 1f,
                Color0 = ColorToken.FromTheme(ThemeColorId.Accent),
                Color1 = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            ui.AttachFxDescriptor(procNode, in aurora);

            // Translucent NativeHost tint inside the zero-GC steady-state loop.
            _ = ui.OpenNativeHost(
                Style.Default with
                {
                    Width = Dimension.Px(64f),
                    Height = Dimension.Px(20f),
                    BorderRadius = Corners.All(6f),
                    Background = ColorToken.FromHexRgba(0xFF336666u),
                },
                host: null,
                componentId: 43,
                stableKey: 8);
            ui.CloseNativeHost();

            ui.CloseBox();

            viewport.Color.R = 0.25f + (0.1f * (t % 1f));
            manager.RequestRedraw();
            ctx.ComputeLayout(arena);
            manager.PrepareViewports(arena, host.ViewportSlots);
            _ = headless.RenderFrame(ctx, arena, in dark, rgba);
        }

        // Warm up pipelines, buffers, and JIT tiers.
        for (int i = 0; i < 4; i++)
        {
            RunOneFrame(i * 0.016f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            RunOneFrame((i + 4) * 0.016f);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private static void BuildRichFxFrame(FrameArena arena, RenderCapabilities caps, float timeSeconds)
    {
        arena.SetRenderCapabilities(caps);
        FrameBuilder ui = arena.BeginFrame(160f, 120f, 1f);
        uint root = ui.OpenBox(Style.Default with
        {
            Width = Dimension.Px(160f),
            Height = Dimension.Px(120f),
            Direction = FlexDirection.Row,
            GapColumn = 8f,
            Padding = Edges.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        });

        GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
            ColorToken.FromTheme(ThemeColorId.Accent),
            ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            ColorToken.FromTheme(ThemeColorId.Surface),
            ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            warp: 0.25f);
        ui.AttachFxDescriptor(root, in mesh);

        LightSceneDesc scene = LightSceneDesc.Default with
        {
            AmbientColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            AmbientIntensity = 0.2f,
            Flags = LightSceneFlags.EnableShadows
                | LightSceneFlags.EnableSpecular
                | LightSceneFlags.AutoCollectChildOccluders
                | LightSceneFlags.ClipToSceneBounds,
        };
        ReadOnlySpan<LightSource> lights =
        [
            LightSource.Point(32f, 32f, ColorToken.FromTheme(ThemeColorId.Accent), z: 48f, radius: 180f, intensity: 1.4f),
        ];
        ui.AttachLightScene(root, in scene, lights);

        uint glassCard = ui.OpenBox(Style.Default with
        {
            Width = Dimension.Px(64f),
            Height = Dimension.Px(96f),
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromHexRgba(0xFFFFFF22u),
        });
        StyleOverride glassOv = StyleOverride.Empty.WithBackdropBlur(10f);
        ui.ApplyStyleOverrideEffects(glassCard, in glassOv);
        GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 12f, refractionStrength: 0.4f);
        ui.AttachFxDescriptor(glassCard, in glass);
        ReadOnlySpan<InnerShadow> shadows =
        [
            new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000055u)),
        ];
        ui.AttachInnerShadows(glassCard, shadows);
        ui.CloseBox();

        // Translucent NativeHost tint test node
        _ = ui.OpenNativeHost(
            Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(96f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromHexRgba(0xFF336666u),
            },
            host: null,
            componentId: 9,
            stableKey: 3);
        ui.CloseNativeHost();

        // Procedural Aurora FX node
        uint fxNode = ui.Box(Style.Default with { Width = Dimension.Px(16f), Height = Dimension.Px(96f) });
        var aurora = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Aurora,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
            TimeSeconds = timeSeconds,
            Seed = 2f,
            Intensity = 1f,
            Color0 = ColorToken.FromTheme(ThemeColorId.Accent),
            Color1 = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        ui.AttachFxDescriptor(fxNode, in aurora);

        ui.CloseBox();
    }
}
