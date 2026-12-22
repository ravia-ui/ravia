using System.Runtime.InteropServices;

namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>
/// Isolated <c>M13a.2</c> (<c>visual-fx-glass-light</c>) parity scenario exercising Liquid Glass,
/// Fluted Glass, Tier-1 Mesh Gradient, analytic <see cref="InnerShadow"/>, Tier-2 procedural FX,
/// scoped 2.5D SDF <c>&lt;LightScene&gt;</c>, and a demand-driven WGSL compute <c>&lt;GpuViewport&gt;</c>
/// with <c>WantsAnimationTick =&gt; false</c> (0.0% idle CPU, 0 B steady-state GC, zero <c>Ravia.Fx</c> dependency).
/// </summary>
public sealed class ParityVisualFxGlassLightScenario : RaviaComponent, IParityScenarioComponent
{
    private const ushort ToggleSlotId = 1;

    private readonly DemandComputeViewport _viewport = new();
    private bool _boosted;
    private int _toggleCount;

    /// <inheritdoc />
    public string GetParityStateSummary() =>
        _boosted ? $"visual-fx-glass-light=boosted:{_toggleCount}" : $"visual-fx-glass-light=default:{_toggleCount}";

    /// <summary>Toggles the interactive FX/glass intensity preset and marks the compute viewport dirty.</summary>
    public void ToggleFxPreset()
    {
        _boosted = !_boosted;
        _toggleCount++;
        _viewport.SetIntensity(_boosted ? 1.0f : 0.45f);
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ToggleSlotId && e.Kind == UiEventKind.Click)
        {
            ToggleFxPreset();
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 10f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        uint rootNode = b.OpenCol(in rootStyle, selfId.Value, 1u);
        b.SetAccessibilityLabel(rootNode, selfId.Value, 1u, "p:root");

        Style whiteLabelStyle = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu) };
        Style primaryLabelStyle = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };

        // Row 1: Mesh Gradient + Aurora Procedural + InnerShadow cards.
        Style rowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(74f),
            GapColumn = 10f,
        };
        b.OpenRow(in rowStyle, selfId.Value, 2u);

        Style meshStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        uint meshNode = b.OpenBox(in meshStyle, selfId.Value, 3u);
        b.SetAccessibilityLabel(meshNode, selfId.Value, 3u, "p:mesh-card");
        GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
            ColorToken.FromHexRgba(0x0F172AFFu),
            ColorToken.FromHexRgba(_boosted ? 0x2563EBFFu : 0x1D4ED8FFu),
            ColorToken.FromHexRgba(0x7C3AEDFFu),
            ColorToken.FromHexRgba(0x0891B2FFu),
            warp: _boosted ? 0.35f : 0.18f);
        b.AttachFxDescriptor(meshNode, in mesh);
        var ditherGrain = new GpuFxDescriptor
        {
            Kind = GpuFxKind.DitherGrain,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = GpuFxFlags.Dither | GpuFxFlags.Grain,
            Intensity = _boosted ? 0.14f : 0.08f,
            Param0 = 0.08f,
        };
        b.AttachFxDescriptor(meshNode, in ditherGrain);
        b.Text(in whiteLabelStyle, "Mesh Gradient"u8, selfId.Value, 4u);
        b.CloseBox();

        Style procStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromHexRgba(0x0B1021FFu),
        };
        uint procNode = b.OpenBox(in procStyle, selfId.Value, 5u);
        b.SetAccessibilityLabel(procNode, selfId.Value, 5u, "p:fx-proc-card");
        var aurora = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Aurora,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
            TimeSeconds = _boosted ? 2.0f : 0.75f,
            Intensity = _boosted ? 1.0f : 0.75f,
            Param0 = 1.2f,
            Param1 = 0.6f,
            Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
            Color1 = ColorToken.FromHexRgba(0xA855F7FFu),
            Color2 = ColorToken.FromHexRgba(0x34D399FFu),
        };
        b.AttachFxDescriptor(procNode, in aurora);
        b.Text(in whiteLabelStyle, "Aurora FX"u8, selfId.Value, 6u);
        b.CloseBox();

        Style innerStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(12f),
            BorderWidth = 2f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        uint innerNode = b.OpenBox(in innerStyle, selfId.Value, 7u);
        b.SetAccessibilityLabel(innerNode, selfId.Value, 7u, "p:inner-shadow-card");
        ReadOnlySpan<InnerShadow> innerShadows =
        [
            new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000048u)),
            new InnerShadow(0f, -2f, 5f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)),
        ];
        b.AttachInnerShadows(innerNode, innerShadows);
        var shimmer = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Shimmer,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = GpuFxFlags.TimeAnimated,
            TimeSeconds = _boosted ? 0.6f : 0.25f,
            Intensity = 0.55f,
            Param0 = 0.25f,
            Color0 = ColorToken.FromHexRgba(0xFFFFFF66u),
        };
        b.AttachFxDescriptor(innerNode, in shimmer);
        b.Text(in primaryLabelStyle, "Inner Shadow"u8, selfId.Value, 8u);
        b.CloseBox();

        b.CloseRow();

        // Row 2: Scoped 2.5D SDF <LightScene> hosting Liquid Glass + Fluted Glass auto-occluders.
        Style lightSceneStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(120f),
            Padding = Edges.All(12f),
            GapColumn = 12f,
            BorderRadius = Corners.All(14f),
            Background = ColorToken.FromHexRgba(0x0F172AFFu),
        };
        uint sceneNode = b.OpenRow(in lightSceneStyle, selfId.Value, 9u);
        b.SetAccessibilityLabel(sceneNode, selfId.Value, 9u, "p:light-scene");

        LightSceneDesc sceneDesc = LightSceneDesc.Default with
        {
            AmbientIntensity = _boosted ? 0.30f : 0.20f,
            Flags = LightSceneFlags.EnableShadows
                | LightSceneFlags.EnableSpecular
                | LightSceneFlags.AutoCollectChildOccluders
                | LightSceneFlags.ClipToSceneBounds,
        };
        ReadOnlySpan<LightSource> lights =
        [
            LightSource.Point(140f, 36f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 64f, radius: 340f),
            LightSource.Point(420f, 84f, ColorToken.FromHexRgba(0xA855F7FFu), z: 48f, radius: 280f),
        ];
        b.AttachLightScene(sceneNode, in sceneDesc, lights);

        Style glassStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(16f),
            Background = ColorToken.FromHexRgba(0xFFFFFF22u),
        };
        uint glassNode = b.OpenBox(in glassStyle, selfId.Value, 10u);
        b.SetAccessibilityLabel(glassNode, selfId.Value, 10u, "p:glass-card");
        StyleOverride glassBlur = StyleOverride.Empty.WithBackdropBlur(_boosted ? 16f : 10f);
        b.ApplyStyleOverrideEffects(glassNode, in glassBlur);
        GpuFxDescriptor liquidGlass = GpuFxDescriptor.LiquidGlass(
            bevelWidthPx: 14f,
            refractionStrength: _boosted ? 0.45f : 0.30f,
            rimTint: ColorToken.FromTheme(ThemeColorId.Accent));
        b.AttachFxDescriptor(glassNode, in liquidGlass);
        var borderBeam = new GpuFxDescriptor
        {
            Kind = GpuFxKind.BorderBeam,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = GpuFxFlags.TimeAnimated,
            TimeSeconds = _boosted ? 1.0f : 0.4f,
            Intensity = 0.85f,
            Param0 = 2f,
            Param1 = 0.25f,
            Color0 = ColorToken.FromTheme(ThemeColorId.Accent),
            Color1 = ColorToken.FromHexRgba(0xA855F7FFu),
        };
        b.AttachFxDescriptor(glassNode, in borderBeam);
        b.Text(in whiteLabelStyle, "Liquid Glass"u8, selfId.Value, 11u);
        b.CloseBox();

        Style flutedStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(14f),
            Background = ColorToken.FromHexRgba(0xFFFFFF1Cu),
        };
        uint flutedNode = b.OpenBox(in flutedStyle, selfId.Value, 12u);
        b.SetAccessibilityLabel(flutedNode, selfId.Value, 12u, "p:fluted-card");
        GpuFxDescriptor flutedGlass = GpuFxDescriptor.FlutedGlass(
            frequency: _boosted ? 28f : 16f,
            amplitude: 0.28f) with
        {
            Color0 = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        b.AttachFxDescriptor(flutedNode, in flutedGlass);
        b.Text(in whiteLabelStyle, "Fluted Glass"u8, selfId.Value, 13u);
        b.CloseBox();

        b.CloseRow();

        // Row 3: Demand-driven WGSL Compute <GpuViewport> + interactive FX preset toggle button.
        Style bottomRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(96f),
            GapColumn = 10f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in bottomRow, selfId.Value, 14u);

        Style vpStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Percent(100f),
            BorderRadius = Corners.All(12f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromHexRgba(0x0B1120FFu),
        };
        _ = b.OpenGpuViewport(in vpStyle, _viewport, selfId.Value, 15u, ariaLabel: "p:compute-vp");
        b.CloseGpuViewport();

        Style btnStyle = Style.Default with
        {
            Width = Dimension.Px(148f),
            Height = Dimension.Px(40f),
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
        };
        uint btnNode = b.OpenButton(in btnStyle, selfId.Value, 16u, eventSlotId: ToggleSlotId);
        b.SetAccessibilityLabel(btnNode, selfId.Value, 16u, "p:fx-toggle");
        var ringGlow = new GpuFxDescriptor
        {
            Kind = GpuFxKind.RingGlow,
            LayerMode = GpuFxLayerMode.Overlay,
            Intensity = _boosted ? 0.9f : 0.45f,
            Param0 = 4f,
            Color0 = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        b.AttachFxDescriptor(btnNode, in ringGlow);
        b.Text(in whiteLabelStyle, _boosted ? "Preset: Boosted"u8 : "Preset: Default"u8, selfId.Value, 17u);
        b.CloseButton();

        b.CloseRow();
        b.CloseCol();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComputeParams
    {
        public float Intensity;
        public uint Count;
        public float Pad0;
        public float Pad1;
    }

    private sealed class DemandComputeViewport : IGpuViewport
    {
        private const string ComputeWgsl = """
            struct Params { intensity: f32, count: u32, p0: f32, p1: f32 };
            @group(0) @binding(0) var<uniform> u: Params;
            @group(0) @binding(1) var<storage, read_write> data: array<f32>;
            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
                if (gid.x < u.count) {
                    data[gid.x] = u.intensity;
                }
            }
            """;

        private const string RenderWgsl = """
            @vertex fn vs_main(@builtin(vertex_index) vid: u32) -> @builtin(position) vec4<f32> {
                var p = array<vec2<f32>, 3>(vec2<f32>(-1.0, -1.0), vec2<f32>(3.0, -1.0), vec2<f32>(-1.0, 3.0));
                return vec4<f32>(p[vid], 0.0, 1.0);
            }
            @fragment fn fs_main() -> @location(0) vec4<f32> {
                return vec4<f32>(0.12, 0.24, 0.44, 1.0);
            }
            """;

        private IGpuViewportInvalidationHost? _invalidationHost;
        private GpuComputePipelineHandle _computePipeline;
        private GpuPipelineHandle _renderPipeline;
        private GpuBufferHandle _storageBuffer;
        private uint _epoch;
        private float _intensity = 0.45f;

        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public bool WantsAnimationTick => false;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _invalidationHost = host;

        public void SetIntensity(float intensity)
        {
            _intensity = intensity;
            _invalidationHost?.RequestRedraw(this);
        }

        public void OnGpuDeviceLost()
        {
            _computePipeline = GpuComputePipelineHandle.None;
            _renderPipeline = GpuPipelineHandle.None;
            _storageBuffer = GpuBufferHandle.None;
            _epoch = 0u;
        }

        public void Render(ref GpuViewportRenderContext context)
        {
            context.Clear(0.06f, 0.09f, 0.16f, 1.0f);
            if (_epoch != context.DeviceEpoch || !_renderPipeline.IsValid)
            {
                GpuPipelineDescriptor renderDesc = GpuPipelineDescriptor.Fullscreen(RenderWgsl);
                _renderPipeline = context.CreatePipeline(in renderDesc);
                if (context.SupportsCompute)
                {
                    _storageBuffer = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.Vertex, 64u * 4u);
                    GpuComputePipelineDescriptor computeDesc = GpuComputePipelineDescriptor.Create<ComputeParams>(
                        ComputeWgsl,
                        entryPoint: "cs_main",
                        storageBufferCount: 1u,
                        storageBufferReadOnlyMask: 0u);
                    _computePipeline = context.CreateComputePipeline(in computeDesc);
                }

                _epoch = context.DeviceEpoch;
            }

            if (context.SupportsCompute && _computePipeline.IsValid && _storageBuffer.IsValid)
            {
                var parms = new ComputeParams { Intensity = _intensity, Count = 64u };
                context.SetUniform(in parms);
                context.DispatchCompute(_computePipeline, _storageBuffer, workgroupsX: 1u);
            }

            if (_renderPipeline.IsValid)
            {
                context.ClearUniform();
                context.SetPipeline(_renderPipeline);
                context.Draw(3u);
            }
        }
    }
}
