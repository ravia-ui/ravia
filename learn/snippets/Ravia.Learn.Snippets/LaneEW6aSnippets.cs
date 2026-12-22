using Ravia.Bridge;
using Ravia.Diagnostics;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class LaneEW6aSnippets
{
    #region CoreFxAndLightScene
    public sealed class CoreFxCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(180f),
                Padding = Edges.All(16f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, stableKey: 1u);

            // Attach a 4-corner Coons/bilinear Mesh Gradient with anti-banding IGN dither.
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                topLeft: ColorToken.FromHexRgba(0x0F172AFFu),
                topRight: ColorToken.FromHexRgba(0x312E81FFu),
                bottomRight: ColorToken.FromHexRgba(0x0C4A6EFFu),
                bottomLeft: ColorToken.FromHexRgba(0x1E1B4BFFu),
                warp: 0.25f,
                dither: true);
            b.AttachFxDescriptor(rootIdx, in mesh);

            // Attach a scoped 2.5D SDF light scene (0% idle CPU when lights are static).
            LightSceneDesc lightScene = LightSceneDesc.Default with
            {
                AmbientIntensity = 0.15f,
                ShadowSoftness = 8f,
                Flags = LightSceneFlags.EnableShadows
                    | LightSceneFlags.EnableSpecular
                    | LightSceneFlags.AutoCollectChildOccluders
                    | LightSceneFlags.ClipToSceneBounds,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(160f, 70f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 80f, radius: 360f, intensity: 0.9f),
            ];
            b.AttachLightScene(rootIdx, in lightScene, lights);

            // Attach Liquid Glass refraction + analytic Gaussian inner shadow onto a foreground card.
            Style cardStyle = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(96f),
                BorderRadius = Corners.All(18f),
                Background = ColorToken.FromHexRgba(0xFFFFFF18u),
            };
            uint cardIdx = b.OpenBox(in cardStyle, selfId.Value, stableKey: 2u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f, dispersion: 0.12f);
            b.AttachFxDescriptor(cardIdx, in glass);

            ReadOnlySpan<InnerShadow> innerShadows =
            [
                new InnerShadow(0f, 2f, 10f, 0f, ColorToken.FromHexRgba(0x00000044u)),
            ];
            b.AttachInnerShadows(cardIdx, innerShadows);
            b.CloseBox();

            b.CloseBox();
        }
    }
    #endregion

    #region SystemMaterialAndPolicy
    public static bool CanAnimateVisualFx(
        in AccessibilityPreferences preferences,
        RenderCapabilities capabilities,
        float intensity) =>
        FxFallbackPolicy.ShouldAnimateFx(
            in preferences,
            capabilities,
            RenderCapabilities.ProceduralFx,
            intensity);

    public static void EmitRegionSystemMaterial(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint stableKey)
    {
        Style sidebarStyle = Style.Default with
        {
            Width = Dimension.Px(240f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.Transparent,
        };

        // Emits OS behind-window vibrancy when RenderCapabilities.SystemMaterial is enabled and
        // an ISystemMaterialProvider is attached; degrades to opaque Surface otherwise.
        using FrameContainerScope scope = b.ScopeSystemMaterial(
            in sidebarStyle,
            WindowMaterial.Sidebar,
            fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
            componentId: selfId.Value,
            stableKey: stableKey);
        _ = scope;
    }
    #endregion

    #region FxGoldenStripAndM14Tests
    public static async Task VerifyFxStripAndM14FallbackAsync(
        ISystemMaterialProvider? materialProvider,
        CancellationToken ct)
    {
        await using RaviaTestHost<CoreFxCard> host = RaviaTestHost.Create(
            new CoreFxCard(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 180f,
                EnableGpuRendering = true,
                SystemMaterialProvider = materialProvider,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        // Deterministic 4-frame horizontal golden strip PNG at pinned (t, seed).
        FxFrameStrip strip = await host.CaptureFrameStripAsync(
            frameTimesSeconds: [0.0f, 0.25f, 0.50f, 1.0f],
            seed: 42f,
            options: new FxFrameStripOptions
            {
                ClockMode = FxClockMode.DescriptorOverride,
                TileGapPx = 2,
            },
            ct: ct);
        byte[] stripPng = strip.ToPngBytes();

        // ReducedMotion and LowPowerMode freeze animated FX at bit-identical static phase.
        _ = await host.AssertReducedMotionStaticPhaseAsync(t0: 0.0f, t1: 1.5f, seed: 42f, ct: ct);
        _ = await host.AssertLowPowerStaticPhaseAsync(t0: 0.0f, t1: 1.5f, seed: 42f, ct: ct);

        // M14 capability-disabled fallback check: readable, opaque, 0 idle GPU submissions.
        CapabilityFallbackReport m14Report = await host.AssertCapabilityDisabledFallbackAsync(
            disabledCapabilities: RenderCapabilities.AllGpu,
            idleChecks: 5,
            ct: ct);

        _ = (stripPng.Length, m14Report.IdleFramesSubmitted, m14Report.HasOpaqueFallbackPixels);
    }
    #endregion

    #region DiagnosticsFxTelemetry
    public static async Task QueryFxProfilerTelemetryAsync(Uri endpoint, CancellationToken ct)
    {
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(endpoint, ct: ct);

        DiagnosticsProfilerFramesSnapshot frames = await driver.GetProfilerFramesAsync(limit: 30, ct: ct);
        DiagnosticsVramBreakdown vram = await driver.GetVramBreakdownAsync(ct);

        DiagnosticsFrameTimingRecord? latest = frames.Frames.Length > 0 ? frames.Frames[^1] : null;
        _ = (
            latest?.FxPassCount,
            latest?.BackdropBlurCount,
            latest?.LightSceneCount,
            vram.FxStagingBytes,
            vram.ComputeShadersSupported,
            vram.ViewportPipelineCount,
            vram.ViewportBufferCount);
    }
    #endregion
}
