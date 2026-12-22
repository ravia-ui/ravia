using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A6b (<c>M13a.2</c>) verification for WebGPU binary ABI parity, Liquid/Fluted Glass,
/// Dual-Kawase blur segmentation, M14 capability-disabled fallback parity, Tier-1/Tier-2 Visual FX,
/// analytic <see cref="InnerShadow"/>, <c>O(1)</c> theme swap replay, and WGSL/asset packaging.
/// </summary>
public sealed class LaneAW6bWebGpuFxAndGlassTests
{
    [Fact]
    public void AbiStructSizesAndOffsets_MatchNativeAndWgslContracts()
    {
        Assert.Equal(16, Unsafe.SizeOf<ViewportUniform>());
        Assert.Equal(8u, WebGpuPrimitiveInstance.KindQuadAsymmetric);
        Assert.Equal(9u, WebGpuPrimitiveInstance.KindInnerShadow);

        Assert.Equal(112, Unsafe.SizeOf<WebGpuFxInstance>());
        Assert.Equal(WebGpuFxInstance.SizeBytes, Unsafe.SizeOf<WebGpuFxInstance>());

        Assert.Equal(64, Unsafe.SizeOf<WebGpuLightSource>());
        Assert.Equal(32, Unsafe.SizeOf<WebGpuLightOccluder>());
        Assert.Equal(4736, Unsafe.SizeOf<WebGpuLightSceneUniform>());
        Assert.Equal(WebGpuLightSceneUniform.SizeBytes, Unsafe.SizeOf<WebGpuLightSceneUniform>());
        Assert.Equal(128, (int)Marshal.OffsetOf<WebGpuLightSceneUniform>(nameof(WebGpuLightSceneUniform.LightsBytes)));
        Assert.Equal(640, (int)Marshal.OffsetOf<WebGpuLightSceneUniform>(nameof(WebGpuLightSceneUniform.OccludersBytes)));

        Assert.Equal(176, Unsafe.SizeOf<WebGpuBlurPassParams>());
        Assert.Equal(192, Unsafe.SizeOf<WebGpuBackdropBlurUpload>());
        Assert.Equal(16, Unsafe.SizeOf<WebGpuRenderCommand>());

        WebGpuBlurPassParams def = WebGpuBlurPassParams.CreateDefault();
        Assert.Equal(1f, def.InvA);
        Assert.Equal(0f, def.InvB);
        Assert.Equal(0f, def.InvC);
        Assert.Equal(1f, def.InvD);
    }

    [Fact]
    public async Task LiquidAndFlutedGlass_EmitSharpAndBlurredSegments_OverlayPortal_Cap16_AndFallbackParity()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-glass", 800f, 600f, 2f));
        host.MountRoot<GlassAndBlurComponent>();

        Assert.Equal(1, backend.ExtendedSubmitCount);
        // 0: Blurred Liquid Glass (+ linear gradient), 1: Sharp Liquid Glass, 2: Sharp Fluted Glass,
        // 3: M6c plain BackdropFilter, 4: OverlayPortal Liquid Glass.
        Assert.Equal(5, backend.LastBackdropBlurCount);

        ReadOnlySpan<WebGpuBackdropBlurUpload> blurs = backend.LastBackdropBlurs;
        // 0: Blurred Liquid Glass
        Assert.Equal(1f, blurs[0].Params.GlassKind);
        Assert.True(blurs[0].KawaseLevels is >= 1u and <= 4u);
        Assert.True(blurs[0].Params.GlassParam0 > 0f);
        Assert.True(blurs[0].Params.GlassParam1 > 0f);
        Assert.Equal(1f, blurs[0].Params.InvA);
        Assert.Equal(1f, blurs[0].Params.InvD);

        // 1: Sharp (levels == 0) Liquid Glass
        Assert.Equal(1f, blurs[1].Params.GlassKind);
        Assert.Equal(0u, blurs[1].KawaseLevels);

        // 2: Sharp (levels == 0) Fluted Glass
        Assert.Equal(2f, blurs[2].Params.GlassKind);
        Assert.Equal(0u, blurs[2].KawaseLevels);
        Assert.True(blurs[2].Params.GlassParam0 >= 10f);

        // 3: M6c plain BackdropFilter (GlassKind == 0, KawaseLevels >= 1)
        Assert.Equal(0f, blurs[3].Params.GlassKind);
        Assert.True(blurs[3].KawaseLevels >= 1u);

        // 4: OverlayPortal Liquid Glass (emitted inside the 16-pass cap!)
        Assert.Equal(1f, blurs[4].Params.GlassKind);

        // Non-degraded frame has gradientSlot != 0 on the gradient-backed Liquid Glass card.
        bool sawNonZeroGradientSlot = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind is WebGpuPrimitiveInstance.KindQuad or WebGpuPrimitiveInstance.KindQuadAsymmetric &&
                ((inst.PackedMeta >> 24) & 0xFFu) != 0u)
            {
                sawNonZeroGradientSlot = true;
                break;
            }
        }

        Assert.True(sawNonZeroGradientSlot, "Non-degraded Liquid Glass card must bind its gradient slot.");

        int blurCmdCount = 0;
        foreach (WebGpuRenderCommand cmd in backend.LastCommands)
        {
            if (cmd.Kind == WebGpuRenderCommandKind.BackdropBlurSegment)
            {
                blurCmdCount++;
            }
        }

        Assert.Equal(5, blurCmdCount);
        Assert.Equal(5, host.GetM13Metrics().BackdropBlurCount);

        // ReducedTransparency degrades all glass/blur to opaque solid fills with gradientSlot == 0,
        // preserving M6c SurfaceElevated vs M13 Surface fallback slots.
        host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));
        _ = host.RenderFrame();
        Assert.Equal(0, backend.LastBackdropBlurCount);
        Assert.Equal(0, host.GetM13Metrics().BackdropBlurCount);
        Assert.Equal(5, host.GetM13Metrics().DegradedBackdropCount);
        bool sawM6cSurfaceElevated = false;
        bool sawM13Surface = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind is WebGpuPrimitiveInstance.KindQuad or WebGpuPrimitiveInstance.KindQuadAsymmetric)
            {
                uint gradientSlot = (inst.PackedMeta >> 24) & 0xFFu;
                Assert.Equal(0u, gradientSlot);
                uint fillSlot = (inst.PackedMeta >> 8) & 0x7Fu;
                if (fillSlot == (uint)ThemeColorId.SurfaceElevated) sawM6cSurfaceElevated = true;
                if (fillSlot == (uint)ThemeColorId.Surface) sawM13Surface = true;
            }
        }

        Assert.True(sawM6cSurfaceElevated, "M6c plain BackdropFilter fallback must resolve ThemeColorId.SurfaceElevated.");
        Assert.True(sawM13Surface, "M13 Liquid/Fluted Glass transparent fallback must resolve ThemeColorId.Surface.");

        // Restoring transparency re-enables blur; disabling BackdropBlur + LiquidGlass capabilities also degrades cleanly.
        host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu & ~(RenderCapabilities.BackdropBlur | RenderCapabilities.LiquidGlass));
        _ = host.RenderFrame();
        Assert.Equal(0, backend.LastBackdropBlurCount);
        Assert.Equal(0, host.GetM13Metrics().BackdropBlurCount);
    }

    [Fact]
    public async Task BackdropBlurCap_LimitsToSixteenPassesPerFrame_AndSupportsOverlayPortal()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-cap16", 800f, 600f, 1f));
        host.MountRoot<TwentyGlassAndOverlayComponent>();

        Assert.Equal(WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame, backend.LastBackdropBlurCount);
        Assert.Equal(16, host.GetM13Metrics().BackdropBlurCount);
    }

    [Fact]
    public async Task Tier1AndAll13ProceduralShaders_InnerShadows_MotionFreeze_AndCapabilityPreservation()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);

        // SetRenderCapabilities BEFORE InitializeAsync must be preserved after InitializeAsync & NotifyDeviceRestored.
        RenderCapabilities noProc = RenderCapabilities.StandardGpu & ~RenderCapabilities.ProceduralFx;
        host.SetRenderCapabilities(noProc);
        Assert.True(await host.InitializeAsync("w6b-fx", 900f, 700f, 2f));
        Assert.Equal(noProc, host.ActiveCapabilities);

        host.MountRoot<AllFxAndInnerShadowComponent>();
        // Tier-1 FX (5) emitted, Tier-2 Procedural (13) suppressed by capability gate.
        int tier1Count = CountCommands(backend.LastCommands, WebGpuRenderCommandKind.FxCore);
        int tier2Count = CountCommands(backend.LastCommands, WebGpuRenderCommandKind.FxProcedural);
        Assert.True(tier1Count > 0);
        Assert.Equal(0, tier2Count);

        // Device restore must preserve caller's capability mask.
        host.NotifyDeviceLost("test");
        host.NotifyDeviceRestored();
        Assert.Equal(noProc, host.ActiveCapabilities);

        // Enable full capabilities: all 5 Tier-1 + all 13 Tier-2 + 3 border-inset InnerShadows emit.
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        _ = host.RenderFrame();

        Assert.Equal(19, backend.LastFxInstanceCount);
        Assert.True(CountCommands(backend.LastCommands, WebGpuRenderCommandKind.FxCore) > 0);
        Assert.True(CountCommands(backend.LastCommands, WebGpuRenderCommandKind.FxProcedural) > 0);
        WebGpuM13Metrics fxMetrics = host.GetM13Metrics();
        Assert.Equal(6, fxMetrics.FxCoreInstanceCount);
        Assert.Equal(13, fxMetrics.FxProceduralInstanceCount);

        int innerShadowCount = 0;
        float firstInnerX = 0f;
        float hostQuadX = 0f;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind == WebGpuPrimitiveInstance.KindInnerShadow)
            {
                innerShadowCount++;
                if (innerShadowCount == 1)
                {
                    firstInnerX = inst.RectX;
                }
            }
            else if (kind == WebGpuPrimitiveInstance.KindQuad && inst.Param0 > 0f)
            {
                hostQuadX = inst.RectX;
            }
        }

        Assert.Equal(3, innerShadowCount);
        Assert.Equal(3, host.GetM13Metrics().InnerShadowInstanceCount);
        // Inner shadow rect is inset inside the 4px (8 physical px at 2x DPI) border.
        Assert.True(firstInnerX > hostQuadX, $"Expected inner shadow X ({firstInnerX}) to be inset from quad X ({hostQuadX}).");

        // Verify all 13 procedural GpuFxKind values (16..28) were emitted.
        var seenProceduralKinds = new HashSet<uint>();
        foreach (WebGpuFxInstance fx in backend.LastFxInstances)
        {
            uint fxKind = fx.Meta0 & 0xFFu;
            if (fxKind >= (uint)GpuFxKind.LiquidMetal)
            {
                _ = seenProceduralKinds.Add(fxKind);
            }
        }

        Assert.Equal(13, seenProceduralKinds.Count);

        // ReducedMotion and LowPowerMode freeze FX time to 0.
        host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        _ = host.RenderFrame();
        foreach (WebGpuFxInstance fx in backend.LastFxInstances)
        {
            Assert.Equal(0f, fx.TimeSeconds);
        }

        host.SetAccessibilityPreferences(new AccessibilityPreferences(lowPowerMode: true));
        _ = host.RenderFrame();
        foreach (WebGpuFxInstance fx in backend.LastFxInstances)
        {
            Assert.Equal(0f, fx.TimeSeconds);
        }

        // Disabling all FX + InnerShadow capabilities suppresses all FX/InnerShadows, emits ThemeAwareFallback
        // solid quad for transparent-bg MeshGradient, and keeps idle NeedsFrame == false.
        host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        host.SetRenderCapabilities(RenderCapabilities.None);
        _ = host.RenderFrame();
        Assert.Equal(0, backend.LastFxInstanceCount);
        Assert.Equal(0, host.GetM13Metrics().InnerShadowInstanceCount);
        Assert.False(host.NeedsFrame);
        bool sawTransparentMeshFallbackQuad = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind == WebGpuPrimitiveInstance.KindQuad && inst.PackedFillColor == 0x112233FFu)
            {
                sawTransparentMeshFallbackQuad = true;
                break;
            }
        }

        Assert.True(sawTransparentMeshFallbackQuad, "Disabled FX_LAYER_FILL on transparent node must emit ThemeAwareFallback quad.");

        // Regression: rotated FX & Liquid Glass near clip boundary uses transformed physical AABB (not local rect).
        using var rotBackend = new MockWebGpuBackend();
        using var rotHost = new RaviaWebGpuHost(rotBackend);
        Assert.True(await rotHost.InitializeAsync("w6b-rot", 200f, 200f, 1f));
        rotHost.MountRoot<RotatedEdgeFxComponent>();
        Assert.Equal(1, rotBackend.LastFxInstanceCount);
        Assert.Equal(1, rotBackend.LastBackdropBlurCount);
    }

    [Fact]
    public async Task ThemeSwap_ReplaysExtendedFrameWithUpdatedGlassRim_AtZeroRelayouts()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-theme", 800f, 600f, 1f));
        host.SetThemePalette(ThemePalettes.Dark);
        host.MountRoot<ThemeGlassComponent>();

        int submitsBefore = backend.SubmittedFrameCount;
        int layoutsBefore = host.LayoutPassCount;
        Assert.Equal(1, backend.LastBackdropBlurCount);
        float darkRimR = backend.LastBackdropBlurs[0].Params.RimColorR;
        float darkRimG = backend.LastBackdropBlurs[0].Params.RimColorG;
        float darkRimB = backend.LastBackdropBlurs[0].Params.RimColorB;

        // Swap to Light theme -> O(1) UploadThemePaletteAndReplay with 0 full frame re-submits & 0 relayouts!
        host.SetThemePalette(ThemePalettes.Light);
        Assert.True(host.RenderFrame());
        Assert.Equal(submitsBefore, backend.SubmittedFrameCount);
        Assert.Equal(layoutsBefore, host.LayoutPassCount);
        Assert.Equal(1, backend.ThemeReplayWithBlurCount);
        Assert.Equal(1, backend.LastBackdropBlurCount);

        float lightRimR = backend.LastBackdropBlurs[0].Params.RimColorR;
        float lightRimG = backend.LastBackdropBlurs[0].Params.RimColorG;
        float lightRimB = backend.LastBackdropBlurs[0].Params.RimColorB;
        Assert.True(
            MathF.Abs(darkRimR - lightRimR) > 0.001f ||
            MathF.Abs(darkRimG - lightRimG) > 0.001f ||
            MathF.Abs(darkRimB - lightRimB) > 0.001f,
            "Theme swap must update theme-indexed glass rim color.");

        // Combined 2D <Canvas> + Liquid Glass re-emits without relayout via SubmitExtendedFrame.
        using var backend2 = new MockWebGpuBackend();
        using var host2 = new RaviaWebGpuHost(backend2);
        Assert.True(await host2.InitializeAsync("w6b-theme-canvas", 800f, 600f, 1f));
        host2.SetThemePalette(ThemePalettes.Dark);
        host2.MountRoot<CombinedCanvasAndGlassComponent>();
        int submitsBefore2 = backend2.SubmittedFrameCount;
        int layoutsBefore2 = host2.LayoutPassCount;
        host2.SetThemePalette(ThemePalettes.Light);
        Assert.True(host2.RenderFrame());
        Assert.Equal(submitsBefore2 + 1, backend2.SubmittedFrameCount);
        Assert.Equal(layoutsBefore2, host2.LayoutPassCount);
        Assert.Equal(1, backend2.LastBackdropBlurCount);

        // Literal-rim glass (HasThemeDependentBackdropGlass == false) takes direct UploadThemePalette replay path.
        using var backend3 = new MockWebGpuBackend();
        using var host3 = new RaviaWebGpuHost(backend3);
        Assert.True(await host3.InitializeAsync("w6b-theme-lit", 800f, 600f, 1f));
        host3.SetThemePalette(ThemePalettes.Dark);
        host3.MountRoot<LiteralRimGlassComponent>();
        int submitsBefore3 = backend3.SubmittedFrameCount;
        int layoutsBefore3 = host3.LayoutPassCount;
        host3.SetThemePalette(ThemePalettes.Light);
        Assert.True(host3.RenderFrame());
        Assert.Equal(submitsBefore3, backend3.SubmittedFrameCount);
        Assert.Equal(layoutsBefore3, host3.LayoutPassCount);
        Assert.Equal(1, backend3.ThemeOnlyUploadCount);
        Assert.Equal(0, backend3.ThemeReplayWithBlurCount);
    }

    [Fact]
    public void WgslShadersAndTargets_ContainAllM13AssetsAndParityTokens()
    {
        string repoRoot = LocateWorktreeRoot();
        string wwwroot = Path.Combine(repoRoot, "src", "Ravia.WebGpu", "wwwroot");
        string targetsPath = Path.Combine(repoRoot, "src", "Ravia.WebGpu", "buildTransitive", "Ravia.WebGpu.targets");

        string primitivesWgsl = File.ReadAllText(Path.Combine(wwwroot, "ravia-primitives.wgsl"));
        Assert.Contains("kind == 9u", primitivesWgsl, StringComparison.Ordinal);

        string blurWgsl = File.ReadAllText(Path.Combine(wwwroot, "ravia-blur-kawase.wgsl"));
        Assert.Contains("fn fs_kawase_downsample", blurWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_kawase_upsample", blurWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_backdrop_composite", blurWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_scene_blit", blurWgsl, StringComparison.Ordinal);
        Assert.Contains("refract(view_i, n3_screen, 1.0 / ior_g)", blurWgsl, StringComparison.Ordinal);

        string fxCoreWgsl = File.ReadAllText(Path.Combine(wwwroot, "ravia-fx-core.wgsl"));
        Assert.Contains("const MAX_RGB: f32 = 1.0;", fxCoreWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_main", fxCoreWgsl, StringComparison.Ordinal);

        string fxProcWgsl = File.ReadAllText(Path.Combine(wwwroot, "ravia-fx-procedural.wgsl"));
        Assert.Contains("const MAX_RGB: f32 = 1.0;", fxProcWgsl, StringComparison.Ordinal);
        Assert.Contains("case 17u", fxProcWgsl, StringComparison.Ordinal); // Aurora
        Assert.Contains("case 28u", fxProcWgsl, StringComparison.Ordinal); // Sparkles

        string lightWgsl = File.ReadAllText(Path.Combine(wwwroot, "ravia-light-sdf.wgsl"));
        Assert.Contains("const MAX_RGB: f32 = 1.0;", lightWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_light_floor", lightWgsl, StringComparison.Ordinal);
        Assert.Contains("fn fs_light_specular", lightWgsl, StringComparison.Ordinal);
        Assert.Contains("end_fade", lightWgsl, StringComparison.Ordinal);

        string targets = File.ReadAllText(targetsPath);
        string[] expectedAssets =
        [
            "ravia-webgpu-fx.js",
            "ravia-webgpu-viewport.js",
            "ravia-blur-kawase.wgsl",
            "ravia-fx-core.wgsl",
            "ravia-fx-procedural.wgsl",
            "ravia-light-sdf.wgsl",
        ];
        foreach (string asset in expectedAssets)
        {
            Assert.Contains(asset, targets, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(wwwroot, asset)), $"Missing static web asset: {asset}");
        }
    }

    private static int CountCommands(ReadOnlySpan<WebGpuRenderCommand> commands, WebGpuRenderCommandKind kind)
    {
        int count = 0;
        for (int i = 0; i < commands.Length; i++)
        {
            if (commands[i].Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    private static string LocateWorktreeRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "src", "Ravia.WebGpu", "Ravia.WebGpu.csproj")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate Ravia.WebGpu project root from test base directory.");
    }

    private sealed class GlassAndBlurComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(600f),
                Height = Dimension.Px(400f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // 1. Blurred Liquid Glass with linear gradient (verifies gradientSlot == 0 on degradation)
            Style g1 = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(70f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.Transparent,
            };
            uint n1 = b.OpenBox(in g1, selfId.Value, 2u);
            GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0x2563EB44u), ColorToken.FromHexRgba(0x7C3AED44u));
            _ = b.TryAttachGradient(n1, in grad);
            StyleOverride blur1 = StyleOverride.Empty.WithBackdropBlur(14f);
            b.ApplyStyleOverrideEffects(n1, in blur1);
            GpuFxDescriptor liquid = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 12f, refractionStrength: 0.35f);
            b.AttachFxDescriptor(n1, in liquid);
            b.CloseBox();

            // 2. Sharp (levels == 0) Liquid Glass (transparent bg -> M13 Surface fallback)
            Style g2 = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(70f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.Transparent,
            };
            uint n2 = b.OpenBox(in g2, selfId.Value, 3u);
            b.AttachFxDescriptor(n2, in liquid);
            b.CloseBox();

            // 3. Sharp (levels == 0) Fluted Glass
            Style g3 = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(70f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromHexRgba(0xFFFFFF18u),
            };
            uint n3 = b.OpenBox(in g3, selfId.Value, 4u);
            GpuFxDescriptor fluted = GpuFxDescriptor.FlutedGlass(frequency: 16f, amplitude: 0.3f);
            b.AttachFxDescriptor(n3, in fluted);
            b.CloseBox();

            // 4. M6c plain BackdropFilter (transparent bg -> SurfaceElevated fallback)
            Style g4 = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(60f),
                BorderRadius = Corners.All(10f),
                Background = ColorToken.Transparent,
            };
            uint n4 = b.OpenBox(in g4, selfId.Value, 5u);
            b.ApplyStyleOverrideEffects(n4, in blur1);
            b.CloseBox();

            // 5. OverlayPortal Liquid Glass (within 16-pass cap)
            uint portalNode = b.OpenOverlay(in g2, componentId: selfId.Value, stableKey: 6u);
            b.AttachFxDescriptor(portalNode, in liquid);
            b.CloseOverlay();

            b.CloseCol();
        }
    }

    private sealed class TwentyGlassAndOverlayComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                FlexWrap = FlexWrap.Wrap,
                Width = Dimension.Px(800f),
                Height = Dimension.Px(600f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenRow(in root, selfId.Value, 1u);

            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass();
            Style card = Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(40f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };

            for (uint i = 0; i < 19u; i++)
            {
                uint n = b.OpenBox(in card, selfId.Value, 10u + i);
                b.AttachFxDescriptor(n, in glass);
                b.CloseBox();
            }

            // 20th inside OverlayPortal
            uint portalNode = b.OpenOverlay(in card, componentId: selfId.Value, stableKey: 100u);
            b.AttachFxDescriptor(portalNode, in glass);
            b.CloseOverlay();

            b.CloseRow();
        }
    }

    private sealed class AllFxAndInnerShadowComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                FlexWrap = FlexWrap.Wrap,
                Width = Dimension.Px(880f),
                Height = Dimension.Px(660f),
                GapRow = 6f,
                GapColumn = 6f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenRow(in root, selfId.Value, 1u);

            Style tile = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(60f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };

            // 5 Tier-1 FX (Kinds 3..7) + transparent-bg MeshGradient exercising FX_LAYER_FILL ThemeAwareFallback
            EmitFxTile(ref b, in tile, selfId.Value, 10u, GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x112233FFu),
                ColorToken.FromHexRgba(0x224466FFu),
                ColorToken.FromHexRgba(0x336699FFu),
                ColorToken.FromHexRgba(0x4488CCFFu)));
            Style transparentTile = tile with { Background = ColorToken.Transparent };
            EmitFxTile(ref b, in transparentTile, selfId.Value, 15u, GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x112233FFu),
                ColorToken.FromHexRgba(0x224466FFu),
                ColorToken.FromHexRgba(0x336699FFu),
                ColorToken.FromHexRgba(0x4488CCFFu)));
            EmitFxTile(ref b, in tile, selfId.Value, 11u, MakeFx(GpuFxKind.DitherGrain, GpuFxLayerMode.Overlay));
            EmitFxTile(ref b, in tile, selfId.Value, 12u, MakeFx(GpuFxKind.Shimmer, GpuFxLayerMode.Overlay));
            EmitFxTile(ref b, in tile, selfId.Value, 13u, MakeFx(GpuFxKind.BorderBeam, GpuFxLayerMode.Overlay));
            EmitFxTile(ref b, in tile, selfId.Value, 14u, MakeFx(GpuFxKind.RingGlow, GpuFxLayerMode.Overlay));

            // All 13 Tier-2 Procedural shaders (Kinds 16..28)
            for (byte k = (byte)GpuFxKind.LiquidMetal; k <= (byte)GpuFxKind.Sparkles; k++)
            {
                EmitFxTile(ref b, in tile, selfId.Value, 20u + k, MakeFx((GpuFxKind)k, GpuFxLayerMode.Fill));
            }

            // Bordered box with 3 InnerShadows
            Style innerTile = tile with
            {
                BorderWidth = 4f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            };
            uint innerNode = b.OpenBox(in innerTile, selfId.Value, 80u);
            ReadOnlySpan<InnerShadow> shadows =
            [
                new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000040u)),
                new InnerShadow(0f, -2f, 4f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)),
                new InnerShadow(2f, 0f, 8f, 1f, ColorToken.FromHexRgba(0x38BDF840u)),
            ];
            b.AttachInnerShadows(innerNode, shadows);
            b.CloseBox();

            b.CloseRow();
        }

        private static GpuFxDescriptor MakeFx(GpuFxKind kind, GpuFxLayerMode layer) =>
            new()
            {
                Kind = kind,
                LayerMode = layer,
                Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
                TimeSeconds = 1.25f,
                Intensity = 1.0f,
                Param0 = 1.5f,
                Param1 = 0.5f,
                Param2 = 0.3f,
                Param3 = 0.2f,
                Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
                Color1 = ColorToken.FromHexRgba(0xA855F7FFu),
                Color2 = ColorToken.FromHexRgba(0x34D399FFu),
                Color3 = ColorToken.FromHexRgba(0x0F172AFFu),
            };

        private static void EmitFxTile(ref FrameBuilder b, in Style tile, uint compId, uint key, in GpuFxDescriptor desc)
        {
            uint n = b.OpenBox(in tile, compId, key);
            b.AttachFxDescriptor(n, in desc);
            b.CloseBox();
        }
    }

    private sealed class ThemeGlassComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenBox(in root, selfId.Value, 1u);

            Style card = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(100f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint n = b.OpenBox(in card, selfId.Value, 2u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(rimTint: ColorToken.FromTheme(ThemeColorId.TextPrimary));
            b.AttachFxDescriptor(n, in glass);
            b.CloseBox();

            b.CloseBox();
        }
    }

    private sealed class CombinedCanvasAndGlassComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(80f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint cn, out _, out _, selfId.Value, 2u);
            ctx.DrawText(4f, 4f, 180f, 14f, ColorToken.FromTheme(ThemeColorId.Accent), "Canvas"u8);
            b.CommitCanvasCommands(cn, ctx);
            b.EndCanvas();

            Style card = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(14f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint gn = b.OpenBox(in card, selfId.Value, 3u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(rimTint: ColorToken.FromTheme(ThemeColorId.TextPrimary));
            b.AttachFxDescriptor(gn, in glass);
            b.CloseBox();

            b.CloseCol();
        }
    }

    private sealed class LiteralRimGlassComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenBox(in root, selfId.Value, 1u);

            Style card = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(100f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint n = b.OpenBox(in card, selfId.Value, 2u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(rimTint: ColorToken.FromHexRgba(0xFFFFFF88u));
            b.AttachFxDescriptor(n, in glass);
            b.CloseBox();

            b.CloseBox();
        }
    }

    private sealed class RotatedEdgeFxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            // Clip box at [0, 0, 200, 100]; rotated 45 deg 100x20 bar placed just below clip bottom (Y = 108)
            // has local [py, py+ph] = [108, 128] outside clip [0, 100], while its rotated AABB extends to Y ~= 75 inside clip!
            Style root = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(100f),
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenBox(in root, selfId.Value, 1u);

            Style bar = Style.Default with
            {
                Margin = new Edges(108f, 0f, 0f, 50f),
                Width = Dimension.Px(100f),
                Height = Dimension.Px(20f),
                Background = ColorToken.FromHexRgba(0xFFFFFF22u),
            };
            VisualEffect rot = VisualEffect.Identity with { RotationRadians = MathF.PI * 0.25f };
            b.AttachVisualEffect(ref bar, in rot);
            uint n = b.OpenBox(in bar, selfId.Value, 2u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass();
            b.AttachFxDescriptor(n, in glass);
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x112233FFu),
                ColorToken.FromHexRgba(0x224466FFu),
                ColorToken.FromHexRgba(0x336699FFu),
                ColorToken.FromHexRgba(0x4488CCFFu));
            b.AttachFxDescriptor(n, in mesh);
            b.CloseBox();

            b.CloseBox();
        }
    }
}
