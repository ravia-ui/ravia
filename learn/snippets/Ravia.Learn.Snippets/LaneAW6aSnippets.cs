using System.Runtime.InteropServices;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Ravia Learn snippets for Wave 6A (<c>M13a.1</c>): WGSL Compute
/// <c>&lt;GpuViewport&gt;</c>, Liquid Glass / Mesh Gradient / InnerShadow, and scoped
/// 2.5D SDF <c>&lt;LightScene&gt;</c>.
/// </summary>
public static class LaneAW6aSnippets
{
    #region w6a-compute-viewport
    [StructLayout(LayoutKind.Sequential)]
    private struct StepUniforms
    {
        public float DeltaSeconds;
        public uint Count;
        public float Pad0;
        public float Pad1;
    }

    public sealed class MinimalComputeViewport : IGpuViewport
    {
        private const string ComputeWgsl = """
            struct Params { dt: f32, count: u32, p0: f32, p1: f32 };
            @group(0) @binding(0) var<uniform> u: Params;
            @group(0) @binding(1) var<storage, read_write> values: array<f32>;

            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
                if (gid.x < u.count) {
                    values[gid.x] = values[gid.x] + u.dt;
                }
            }
            """;

        private GpuComputePipelineHandle _computePipeline;
        private GpuBufferHandle _storageBuffer;
        private uint _epoch;

        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public void OnGpuDeviceLost()
        {
            _computePipeline = GpuComputePipelineHandle.None;
            _storageBuffer = GpuBufferHandle.None;
            _epoch = 0;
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
                _storageBuffer = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.Vertex, 256u * 4u);
                GpuComputePipelineDescriptor desc = GpuComputePipelineDescriptor.Create<StepUniforms>(
                    ComputeWgsl,
                    entryPoint: "cs_main",
                    storageBufferCount: 1u,
                    storageBufferReadOnlyMask: 0u);
                _computePipeline = context.CreateComputePipeline(in desc);
                _epoch = context.DeviceEpoch;
            }

            var uniforms = new StepUniforms { DeltaSeconds = 0.016f, Count = 256u };
            context.SetUniform(in uniforms);
            context.DispatchCompute(_computePipeline, _storageBuffer, workgroupsX: 4u);
        }
    }
    #endregion

    #region w6a-glass-and-light-scene
    public static void BuildGlassAndLightScene(ref FrameBuilder ui)
    {
        uint sceneNode = ui.OpenBox(Style.Default with
        {
            Width = Dimension.Px(400f),
            Height = Dimension.Px(240f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderRadius = Corners.All(16f),
        });

        GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
            ColorToken.FromHexRgba(0x0F172AFFu),
            ColorToken.FromHexRgba(0x1D4ED8FFu),
            ColorToken.FromHexRgba(0x7C3AEDFFu),
            ColorToken.FromHexRgba(0x0E7490FFu),
            warp: 0.2f);
        ui.AttachFxDescriptor(sceneNode, in mesh);

        LightSceneDesc scene = LightSceneDesc.Default with
        {
            AmbientIntensity = 0.2f,
            Flags = LightSceneFlags.EnableShadows
                | LightSceneFlags.EnableSpecular
                | LightSceneFlags.AutoCollectChildOccluders
                | LightSceneFlags.ClipToSceneBounds,
        };
        ReadOnlySpan<LightSource> lights =
        [
            LightSource.Point(120f, 80f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 64f, radius: 320f),
        ];
        ui.AttachLightScene(sceneNode, in scene, lights);

        uint glassCard = ui.OpenBox(Style.Default with
        {
            Width = Dimension.Px(180f),
            Height = Dimension.Px(96f),
            BorderRadius = Corners.All(18f),
            Background = ColorToken.FromHexRgba(0xFFFFFF24u),
        });
        StyleOverride glassBlur = StyleOverride.Empty.WithBackdropBlur(12f);
        ui.ApplyStyleOverrideEffects(glassCard, in glassBlur);
        GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f);
        ui.AttachFxDescriptor(glassCard, in glass);
        ReadOnlySpan<InnerShadow> shadows =
        [
            new InnerShadow(0f, 3f, 10f, 0f, ColorToken.FromHexRgba(0x00000040u)),
        ];
        ui.AttachInnerShadows(glassCard, shadows);
        ui.CloseBox();

        ui.CloseBox();
    }
    #endregion
}
