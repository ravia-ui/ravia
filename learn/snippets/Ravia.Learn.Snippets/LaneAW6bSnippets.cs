using System.Runtime.InteropServices;
using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Ravia Learn snippets for Lane A6b (<c>M13a.2</c>):
/// <c>Ravia.WebGpu</c> Visual FX, Liquid/Fluted Glass, scoped 2.5D SDF <c>&lt;LightScene&gt;</c>,
/// custom WGSL Compute <c>&lt;GpuViewport&gt;</c>, and <see cref="RenderCapabilities"/> fallback parity.
/// </summary>
public static class LaneAW6bSnippets
{
    #region w6b-webgpu-fx-glass-light-compute
    [StructLayout(LayoutKind.Sequential)]
    private struct WebGpuComputeUniform
    {
        public float Phase;
        public uint ElementCount;
        public float Pad0;
        public float Pad1;
    }

    public sealed class WebGpuVisualFxCard : RaviaComponent
    {
        private readonly WebGpuComputeSampleViewport _viewport = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint sceneNode = b.OpenCol(in root, selfId.Value, 1u);

            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x1D4ED8FFu),
                ColorToken.FromHexRgba(0x7C3AEDFFu),
                ColorToken.FromHexRgba(0x0E7490FFu),
                warp: 0.22f);
            b.AttachFxDescriptor(sceneNode, in mesh);

            LightSceneDesc lightScene = LightSceneDesc.Default with
            {
                AmbientIntensity = 0.22f,
                Flags = LightSceneFlags.EnableShadows
                    | LightSceneFlags.EnableSpecular
                    | LightSceneFlags.AutoCollectChildOccluders
                    | LightSceneFlags.ClipToSceneBounds,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(160f, 64f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 64f, radius: 340f),
            ];
            b.AttachLightScene(sceneNode, in lightScene, lights);

            Style glassStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(92f),
                BorderRadius = Corners.All(18f),
                Background = ColorToken.FromHexRgba(0xFFFFFF24u),
            };
            uint glassNode = b.OpenBox(in glassStyle, selfId.Value, 2u);
            StyleOverride blur = StyleOverride.Empty.WithBackdropBlur(14f);
            b.ApplyStyleOverrideEffects(glassNode, in blur);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f);
            b.AttachFxDescriptor(glassNode, in glass);
            ReadOnlySpan<InnerShadow> shadows =
            [
                new InnerShadow(0f, 3f, 10f, 0f, ColorToken.FromHexRgba(0x00000044u)),
            ];
            b.AttachInnerShadows(glassNode, shadows);
            b.CloseBox();

            Style vpStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(96f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromHexRgba(0x0B1120FFu),
            };
            _ = b.OpenGpuViewport(in vpStyle, _viewport, selfId.Value, 3u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }

    public sealed class WebGpuComputeSampleViewport : IGpuViewport
    {
        private const string ComputeWgsl = """
            struct Params { phase: f32, count: u32, p0: f32, p1: f32 };
            @group(0) @binding(0) var<uniform> u: Params;
            @group(0) @binding(1) var<storage, read_write> outBuf: array<f32>;
            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
                if (gid.x < u.count) { outBuf[gid.x] = u.phase; }
            }
            """;

        private GpuComputePipelineHandle _computePipeline;
        private GpuBufferHandle _buffer;
        private uint _epoch;

        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public void OnGpuDeviceLost()
        {
            _computePipeline = GpuComputePipelineHandle.None;
            _buffer = GpuBufferHandle.None;
            _epoch = 0u;
        }

        public void Render(ref GpuViewportRenderContext context)
        {
            context.Clear(0.05f, 0.08f, 0.14f, 1.0f);
            if (!context.SupportsCompute)
            {
                return;
            }

            if (!_computePipeline.IsValid || _epoch != context.DeviceEpoch)
            {
                _buffer = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.Vertex, 64u * 4u);
                GpuComputePipelineDescriptor desc = GpuComputePipelineDescriptor.Create<WebGpuComputeUniform>(
                    ComputeWgsl,
                    entryPoint: "cs_main",
                    storageBufferCount: 1u,
                    storageBufferReadOnlyMask: 0u);
                _computePipeline = context.CreateComputePipeline(in desc);
                _epoch = context.DeviceEpoch;
            }

            var uniforms = new WebGpuComputeUniform { Phase = 1.0f, ElementCount = 64u };
            context.SetUniform(in uniforms);
            context.DispatchCompute(_computePipeline, _buffer, workgroupsX: 1u);
        }
    }

    public static async Task RunWebGpuVisualFxAndFallbackAsync()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        await host.InitializeAsync("ravia-webgpu-canvas", width: 800f, height: 600f, dpiScale: 2f);
        host.MountRoot<WebGpuVisualFxCard>();
        _ = host.RenderFrame();

        // Inspect M13 telemetry and toggle M14 capability fallback deterministically:
        WebGpuM13Metrics fullMetrics = host.GetM13Metrics();
        host.SetRenderCapabilities(RenderCapabilities.None);
        _ = host.RenderFrame();
        WebGpuM13Metrics fallbackMetrics = host.GetM13Metrics();
        _ = (fullMetrics, fallbackMetrics);
    }
    #endregion
}
