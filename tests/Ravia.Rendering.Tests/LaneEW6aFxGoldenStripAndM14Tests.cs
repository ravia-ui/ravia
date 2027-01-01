using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Headless GPU &amp; zero-GC verification suite for <c>M13e</c> (<c>E6a</c>):
/// deterministic <c>(frameTimeSeconds, seed)</c> multi-frame golden strips (<see cref="FxClockMode.DescriptorOverride"/>
/// and <see cref="FxClockMode.VirtualClock"/>), <see cref="GpuFxKind.LiquidGlass"/> grain-<c>Seed</c> preservation,
/// GPU cached-batch cleanup across <see cref="RaviaTestHost.SetTheme"/>, <c>ReducedMotion</c>/<c>LowPowerMode</c>
/// static-phase freezing, <c>ReducedTransparency</c> &amp; real <c>&lt;SystemMaterial&gt;</c> underlay degradation,
/// decay-to-idle assertions, and <c>M14</c> capability-disabled legibility/interactivity/zero-idle evidence.
/// </summary>
public sealed class LaneEW6aFxGoldenStripAndM14Tests
{
    [Fact]
    public async Task CaptureFrameStrip_DescriptorOverrideAndVirtualClock_DeterministicAndGpuCacheClean()
    {
        var scene = new AnimatedAuroraAndGlassScene();
        await using RaviaTestHost<AnimatedAuroraAndGlassScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 240f,
                LogicalHeight = 140f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            });

        // Capture clean baseline (scene's own t=0.0s, Seed=0f) before multi-frame strip override.
        RgbaImage cleanBaseline = await host.CaptureScreenshotAsync();

        float[] times = [0.0f, 0.35f, 0.70f, 1.05f];

        // 1. DescriptorOverride captures 4 stitched tiles (width = 4*240 + 3*2 = 966, height = 140).
        FxFrameStrip strip1 = await host.CaptureFrameStripAsync(
            times,
            seed: 42f,
            new FxFrameStripOptions { ClockMode = FxClockMode.DescriptorOverride, TileGapPx = 2 });

        Assert.Equal(4, strip1.Frames.Count);
        Assert.Equal((4 * 240) + (3 * 2), strip1.StripImage.Width);
        Assert.Equal(140, strip1.StripImage.Height);
        Assert.Equal(FxClockMode.DescriptorOverride, strip1.ClockMode);

        // Separator divider pixels match DefaultGapRgba8 (#334155FF).
        Assert.Equal((0x33, 0x41, 0x55, 0xFF), strip1.StripImage.ReadPixel(240, 70));

        // Pure-C# PNG encode/decode round-trips cleanly.
        byte[] stripPng = strip1.ToPngBytes();
        RgbaImage decoded = PngCodec.Decode(stripPng);
        Assert.Equal(strip1.StripImage.Width, decoded.Width);
        Assert.Equal(strip1.StripImage.Height, decoded.Height);

        // Animated procedural FX advances visibly between t0 and t3.
        ImageDiffReport t0VsT3 = ImageDiffer.Compare(
            strip1.Frames[0],
            strip1.Frames[3],
            new ImageDiffOptions { MaxChannelDelta = 0, MaxDiffPixelRatio = 0.0 });
        Assert.False(t0VsT3.Passed, "Expected animated procedural FX tiles to differ between t=0.0s and t=1.05s.");

        // Bit-identical determinism across repeated capture at identical (times, seed).
        FxFrameStrip strip2 = await host.CaptureFrameStripAsync(
            times,
            seed: 42f,
            new FxFrameStripOptions { ClockMode = FxClockMode.DescriptorOverride, TileGapPx = 2 });
        ImageDiffReport repeatDiff = ImageDiffer.Compare(
            strip1.StripImage,
            strip2.StripImage,
            new ImageDiffOptions { MaxChannelDelta = 0, MaxDiffPixelRatio = 0.0 });
        Assert.True(repeatDiff.Passed, $"Expected bit-identical strip rerun, got diffPixels={repeatDiff.DiffPixelCount}.");

        // LiquidGlass Seed (grainIntensity = 0.15f) must NOT be patched by PRNG seed=42f during GPU render.
        // AnimatedAuroraAndGlassScene has 2 FX descriptors (Aurora + LiquidGlass); only Aurora may be patched.
        Assert.Equal(1, host.Renderer.LastAppliedFxPatchedCount);

        ReadOnlySpan<GpuFxDescriptor> activeFxs = host.Arena.ActiveFxDescriptors;
        bool foundGlass = false;
        for (int i = 0; i < activeFxs.Length; i++)
        {
            if (activeFxs[i].Kind == GpuFxKind.LiquidGlass)
            {
                foundGlass = true;
                Assert.Equal(0.15f, activeFxs[i].Seed, precision: 3);
            }
        }

        Assert.True(foundGlass, "Expected LiquidGlass descriptor in arena.");

        // Dedicated glass-only GPU pixel proof: seed=0f vs seed=42f must produce bit-identical pixels
        // and patch 0 descriptors (if LiquidGlass.Seed were overwritten, grainIntensity would saturate to 1.0).
        await using (RaviaTestHost<LiquidGlassOnlyScene> glassHost = RaviaTestHost.Create(
            new LiquidGlassOnlyScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 180f,
                LogicalHeight = 100f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            }))
        {
            FxFrameStrip glassSeed0 = await glassHost.CaptureFrameStripAsync([0.0f], seed: 0f);
            Assert.Equal(0, glassHost.Renderer.LastAppliedFxPatchedCount);
            FxFrameStrip glassSeed42 = await glassHost.CaptureFrameStripAsync([0.0f], seed: 42f);
            Assert.Equal(0, glassHost.Renderer.LastAppliedFxPatchedCount);

            ImageDiffReport glassDiff = ImageDiffer.Compare(
                glassSeed0.Frames[0],
                glassSeed42.Frames[0],
                new ImageDiffOptions { MaxChannelDelta = 0, MaxDiffPixelRatio = 0.0 });
            Assert.True(glassDiff.Passed, $"LiquidGlass grainIntensity was corrupted by PRNG seed override (diffPixels={glassDiff.DiffPixelCount}).");
        }

        // GPU cache cleanliness: after strip capture ends (last tile was t=1.05s, seed=42f), SetTheme()
        // must redraw the clean baseline scene (t=0.0s, seed=0f) rather than replaying stale strip batches.
        ThemePalette dark = ThemePalettes.Dark;
        _ = host.SetTheme(in dark);
        RgbaImage postStripBaseline = await host.CaptureScreenshotAsync();
        ImageDiffReport vsCleanBaseline = ImageDiffer.Compare(
            postStripBaseline,
            cleanBaseline,
            new ImageDiffOptions { MaxChannelDelta = 2, MaxDiffPixelRatio = 0.002 });
        Assert.True(vsCleanBaseline.Passed, $"Expected SetTheme redraw to match clean t=0 baseline, not stale t=1.05 strip tile (diff={vsCleanBaseline.DiffPixelCount}).");

        ImageDiffReport vsLastStripTile = ImageDiffer.Compare(
            postStripBaseline,
            strip1.Frames[3],
            new ImageDiffOptions { MaxChannelDelta = 0, MaxDiffPixelRatio = 0.0 });
        Assert.False(vsLastStripTile.Passed, "Expected post-strip SetTheme redraw to differ from stale last strip tile (t=1.05s, seed=42f).");

        // 2. VirtualClock mode steps virtual clock monotonically (including non-zero t[0]) while capturing strip.
        double clockBefore = host.VirtualClockSeconds;
        FxFrameStrip vcStrip = await host.CaptureFrameStripAsync(
            [0.25f, 0.50f],
            seed: 7f,
            new FxFrameStripOptions { ClockMode = FxClockMode.VirtualClock, TileGapPx = 0 });
        Assert.Equal(2, vcStrip.Frames.Count);
        Assert.Equal(2 * 240, vcStrip.StripImage.Width);
        Assert.True(host.VirtualClockSeconds >= clockBefore + 0.49, $"Expected virtual clock to advance by >=0.50s from t[0]=0.25s..0.50s, got delta={host.VirtualClockSeconds - clockBefore:F3}s.");
    }

    [Fact]
    public async Task ReducedMotionAndLowPower_FreezeTimeVaryingFxAtStaticPhase_RestoresPrefs()
    {
        var scene = new AnimatedAuroraAndGlassScene();
        AccessibilityPreferences initialPrefs = AccessibilityPreferences.Default;
        await using RaviaTestHost<AnimatedAuroraAndGlassScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 200f,
                LogicalHeight = 120f,
                DpiScale = 1f,
                EnableGpuRendering = true,
                InitialAccessibilityPreferences = initialPrefs,
            });

        ImageDiffReport rmDiff = await host.AssertReducedMotionStaticPhaseAsync(t0: 0.0f, t1: 2.25f, seed: 42f);
        Assert.True(rmDiff.Passed);
        Assert.Equal(0, rmDiff.DiffPixelCount);
        Assert.Equal(initialPrefs, host.Controller.AccessibilityPreferences);

        ImageDiffReport lpDiff = await host.AssertLowPowerStaticPhaseAsync(t0: 0.0f, t1: 2.25f, seed: 42f);
        Assert.True(lpDiff.Passed);
        Assert.Equal(0, lpDiff.DiffPixelCount);
        Assert.Equal(initialPrefs, host.Controller.AccessibilityPreferences);
    }

    [Fact]
    public async Task ReducedTransparencyAndCoolingDecay_RealSystemMaterialDegradeAndZeroIdle()
    {
        var nativeBackend = new FakeNativeHostBackend();
        var materialProvider = new FakeSystemMaterialProvider();
        var scene = new M14FxAndSystemMaterialFixture();

        await using RaviaTestHost<M14FxAndSystemMaterialFixture> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 360f,
                LogicalHeight = 220f,
                DpiScale = 1f,
                EnableGpuRendering = true,
                NativeHostBackend = nativeBackend,
                SystemMaterialProvider = materialProvider,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        // 1. ReducedTransparency proves real NativeHostUnderlayCount transition (>0 -> 0),
        //    opaque fallback pixels, clean VisualLinter contrast, and 0 idle GPU submissions.
        ReducedTransparencyReport rt = await host.AssertReducedTransparencyFallbackAsync();
        Assert.True(rt.InitialNativeHostUnderlayCount > 0, "Expected live <SystemMaterial> NativeHost underlay before ReducedTransparency.");
        Assert.Equal(0, rt.FallbackNativeHostUnderlayCount);
        Assert.True(rt.DegradedSurfaceNodeCount > 0);
        Assert.True(rt.HasOpaqueFallbackPixels);
        Assert.Equal(0, rt.VisualLintViolations);
        Assert.Equal(0, rt.IdleFramesSubmitted);

        // 2. Cooling / decaying FX settles cleanly to intensity <= 1e-3f and releases animation leases.
        var coolingScene = new CoolingGlowComponent();
        await using RaviaTestHost<CoolingGlowComponent> coolingHost = RaviaTestHost.Create(
            coolingScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 200f,
                LogicalHeight = 120f,
                EnableGpuRendering = false,
            });

        // Vacuous guard: requireInitiallyActive fails if never triggered.
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            coolingHost.AssertZeroIdleTicksAfterDecayAsync(maxDecaySeconds: 2f, requireInitiallyActive: true));

        // Trigger cooling pulse and verify smooth decay to 0 idle submissions.
        coolingScene.TriggerHeatPulse(coolingHost);
        FxDecayReport decay = await coolingHost.AssertZeroIdleTicksAfterDecayAsync(
            maxDecaySeconds: 2.0f,
            stepSeconds: 1f / 60f,
            idleChecks: 5,
            requireInitiallyActive: true);

        Assert.True(decay.WasInitiallyActive);
        Assert.True(decay.StepsToSettle > 0);
        Assert.Equal(0, decay.IdleFramesSubmitted);
        Assert.False(coolingHost.Controller.HasActiveAnimations);
    }

    [Fact]
    public async Task M14CapabilityDisabledFixture_FxAndSystemMaterial_ReadableInteractiveAndZeroIdle()
    {
        var nativeBackend = new FakeNativeHostBackend();
        var materialProvider = new FakeSystemMaterialProvider();
        var scene = new M14FxAndSystemMaterialFixture();

        await using RaviaTestHost<M14FxAndSystemMaterialFixture> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 360f,
                LogicalHeight = 220f,
                DpiScale = 1f,
                EnableGpuRendering = true,
                NativeHostBackend = nativeBackend,
                SystemMaterialProvider = materialProvider,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        // Verify live NativeHost underlay exists when AllGpu is active.
        Assert.True(CountNativeHosts(host.Arena) > 0);

        // M14 compatibility check: force ALL GPU visual-FX & SystemMaterial capabilities off.
        CapabilityFallbackReport report = await host.AssertCapabilityDisabledFallbackAsync(
            disabledCapabilities: RenderCapabilities.AllGpu,
            interactiveControlTarget: UiTarget.ByKey("m14-action-btn"),
            idleChecks: 5);

        Assert.Equal(RenderCapabilities.AllGpu, report.DisabledCapabilities);
        Assert.Equal(RenderCapabilities.None, report.RemainingCapabilities);
        Assert.True(report.InitialNativeHostUnderlayCount > 0);
        Assert.Equal(0, report.FallbackNativeHostUnderlayCount);
        Assert.True(report.DegradedSurfaceNodeCount >= 2);
        Assert.True(report.HasOpaqueFallbackPixels);
        Assert.True(report.InteractiveControlHitTestable);
        Assert.Equal(0, report.VisualLintViolations);
        Assert.Equal(0, report.IdleFramesSubmitted);

        // Prior capabilities restored cleanly in finally.
        Assert.Equal(RenderCapabilities.AllGpu, host.ActiveCapabilities);

        // Also prove interactive button remains clickable under InitialRenderCapabilities = None.
        await using RaviaTestHost<M14FxAndSystemMaterialFixture> cpuCapsHost = RaviaTestHost.Create(
            new M14FxAndSystemMaterialFixture(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 360f,
                LogicalHeight = 220f,
                EnableGpuRendering = false,
                NativeHostBackend = nativeBackend,
                SystemMaterialProvider = materialProvider,
                InitialRenderCapabilities = RenderCapabilities.None,
            });

        Assert.Equal(RenderCapabilities.None, cpuCapsHost.ActiveCapabilities);
        Assert.Equal(0, CountNativeHosts(cpuCapsHost.Arena));

        // Non-vacuous UiTreeProjector degraded fallback check: transparent glass card & MeshGradient banner
        // must project their resolved SurfaceElevated fallback (distinct from AppBackground).
        UiTreeSnapshot disabledTree = cpuCapsHost.GetTree();
        UiTreeNode? glassCardNode = FindNodeByTestId(disabledTree, "m14-glass-card");
        UiTreeNode? meshBannerNode = FindNodeByTestId(disabledTree, "m14-mesh-banner");
        Assert.NotNull(glassCardNode);
        Assert.NotNull(meshBannerNode);
        string expectedElevatedHex = UiTreeProjector.FormatHexRgba(
            cpuCapsHost.Arena.ActivePalette.Resolve(ColorToken.FromTheme(ThemeColorId.SurfaceElevated)));
        Assert.NotEqual(disabledTree.AppBackgroundHex, expectedElevatedHex);
        Assert.Equal(expectedElevatedHex, glassCardNode.EffectiveBackgroundHex);
        Assert.Equal(expectedElevatedHex, meshBannerNode.EffectiveBackgroundHex);

        await cpuCapsHost.TapAsync(UiTarget.ByKey("m14-action-btn"));
        Assert.Equal(1, cpuCapsHost.Root.ClickCount);
        cpuCapsHost.AssertIdleZeroRenders(5);

        // Non-vacuous VisualLinter contrast proof: dark text (#0F172AFF) on a transparent card with light
        // BackdropFallbackColor (#F8FAFCFF) over dark AppBackground ONLY passes WCAG contrast when
        // UiTreeProjector resolves the degraded BackdropFallbackColor (fails against dark AppBackground!).
        await using RaviaTestHost<LightFallbackOverDarkBackgroundFixture> contrastHost = RaviaTestHost.Create(
            new LightFallbackOverDarkBackgroundFixture(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 280f,
                LogicalHeight = 140f,
                DpiScale = 1f,
                EnableGpuRendering = true,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });
        CapabilityFallbackReport contrastReport = await contrastHost.AssertCapabilityDisabledFallbackAsync(
            disabledCapabilities: RenderCapabilities.BackdropBlur | RenderCapabilities.LiquidGlass,
            idleChecks: 3);
        Assert.True(contrastReport.DegradedSurfaceNodeCount >= 1);
        Assert.True(contrastReport.HasOpaqueFallbackPixels);
        Assert.Equal(0, contrastReport.VisualLintViolations);

        // Occluded interactive control must fail hit-test identity verification under AssertCapabilityDisabledFallbackAsync.
        await using RaviaTestHost<OccludedButtonFixture> occludedHost = RaviaTestHost.Create(
            new OccludedButtonFixture(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 240f,
                LogicalHeight = 120f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            });
        RaviaAssertionException occludedEx = await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            occludedHost.AssertCapabilityDisabledFallbackAsync(
                disabledCapabilities: RenderCapabilities.AllGpu,
                interactiveControlTarget: UiTarget.ByKey("occluded-btn"),
                idleChecks: 2));
        Assert.Contains("occluded", occludedEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestingHotPath_ZeroGcSteadyState_SetRenderCapabilitiesAndFxOverrideAndMemoization()
    {
        var scene = new MemoizedFxParentScene();
        await using RaviaTestHost<MemoizedFxParentScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 240f,
                LogicalHeight = 140f,
                EnableGpuRendering = false,
            });

        // 1. SetRenderCapabilities steady-state zero-GC verification.
        bool toggle = false;
        host.AssertZeroGc(
            h =>
            {
                toggle = !toggle;
                _ = h.SetRenderCapabilities(toggle ? RenderCapabilities.AllGpu : RenderCapabilities.StandardGpu);
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "RaviaTestHost.SetRenderCapabilities");

        // 2. Deterministic FX override in TestFrameRenderer allocates 0 B in steady state and restores stored
        //    TimeSeconds / Seed without polluting memoized child subtrees.
        _ = host.StepFrame();
        int rendersBeforeOverride = scene.ChildRenderCount;
        _ = host.StepFrame();
        Assert.Equal(rendersBeforeOverride, scene.ChildRenderCount);

        float phase = 0f;
        try
        {
            host.AssertZeroGc(
                h =>
                {
                    phase += 0.25f;
                    h.Renderer.SetFxOverride(new TestFxOverrideState(phase, 99f, overrideTime: true, overrideSeed: true));
                    h.Controller.MarkDirty();
                    _ = h.StepFrame();
                },
                warmupFrames: 4,
                measuredFrames: 20,
                label: "TestFrameRenderer.SetFxOverride + RenderFrame");
        }
        finally
        {
            host.Renderer.ClearFxOverride();
        }

        // Stored descriptor values in arena remain untouched after override restore.
        Assert.Equal(0f, host.Arena.ActiveFxDescriptors[0].TimeSeconds, precision: 4);
        Assert.Equal(11f, host.Arena.ActiveFxDescriptors[0].Seed, precision: 4);

        // 3. Full multi-frame GPU strip capture preserves child memoization and leaves arena descriptors clean.
        FxFrameStrip strip = await host.CaptureFrameStripAsync([0f, 0.5f, 1.0f], seed: 77f);
        Assert.Equal(3, strip.FrameTimesSeconds.Length);
        Assert.Equal(0f, host.Arena.ActiveFxDescriptors[0].TimeSeconds, precision: 4);
        Assert.Equal(11f, host.Arena.ActiveFxDescriptors[0].Seed, precision: 4);

        int rendersAfterStrip = scene.ChildRenderCount;
        _ = host.StepFrame();
        Assert.Equal(rendersAfterStrip, scene.ChildRenderCount);
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "MemoizedFxParentScene steady-state");
    }

    [Fact]
    public void FrameStripComposer_ValidatesInputsAndComposesUniformTiles()
    {
        Assert.Throws<ArgumentException>(() => FrameStripComposer.ComposeHorizontal([]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FrameStripComposer.ComposeHorizontal([new RgbaImage(4, 4, new byte[64])], tileGapPx: -1));
        Assert.Throws<ArgumentException>(() =>
            FrameStripComposer.ComposeHorizontal([new RgbaImage(4, 4, new byte[64]), new RgbaImage(6, 4, new byte[96])]));

        byte[] red = new byte[4 * 4 * 4];
        byte[] blue = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
        {
            red[i * 4] = 255;
            red[(i * 4) + 3] = 255;
            blue[(i * 4) + 2] = 255;
            blue[(i * 4) + 3] = 255;
        }

        RgbaImage strip = FrameStripComposer.ComposeHorizontal(
            [new RgbaImage(4, 4, red), new RgbaImage(4, 4, blue)],
            tileGapPx: 2,
            gapRgba8: 0x112233FFu);

        Assert.Equal(10, strip.Width);
        Assert.Equal(4, strip.Height);
        Assert.Equal((255, 0, 0, 255), strip.ReadPixel(0, 0));
        Assert.Equal((0x11, 0x22, 0x33, 255), strip.ReadPixel(4, 0));
        Assert.Equal((0, 0, 255, 255), strip.ReadPixel(6, 0));
    }

    [Fact]
    public void TestFontOverrideScene_ForwardsInvalidateSystemMaterialProvider()
    {
        var nativeBackend = new FakeNativeHostBackend();
        var materialProvider = new FakeSystemMaterialProvider { IsSupported = true };

        using RaviaTestHost<M14FxAndSystemMaterialFixture> host = RaviaTestHost.Create(
            new M14FxAndSystemMaterialFixture(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 360f,
                LogicalHeight = 220f,
                UseDeterministicTestFont = true,
                NativeHostBackend = nativeBackend,
                SystemMaterialProvider = materialProvider,
            });

        Assert.True(CountNativeHosts(host.Arena) > 0);
        materialProvider.IsSupported = false;
        host.Controller.InvalidateSystemMaterialProvider();
        _ = host.Pump();
        Assert.Equal(0, CountNativeHosts(host.Arena));
    }

    private static int CountNativeHosts(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int count = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.NativeHost && !nodes[i].Style.IsDisplayNone)
            {
                count++;
            }
        }

        return count;
    }

    private sealed class AnimatedAuroraAndGlassScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center,
                Background = ColorToken.FromHexRgba(0x0B1120FFu),
            };
            uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, 1u);

            GpuFxDescriptor aurora = new()
            {
                Kind = GpuFxKind.Aurora,
                LayerMode = GpuFxLayerMode.Fill,
                Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
                TimeSeconds = 0f,
                Seed = 1f,
                Intensity = 1f,
                Param0 = 1.5f,
                Param1 = 0.8f,
                Color0 = ColorToken.FromHexRgba(0x0EA5E9FFu),
                Color1 = ColorToken.FromHexRgba(0x8B5CF6FFu),
                Color2 = ColorToken.FromHexRgba(0x10B981FFu),
                Color3 = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            b.AttachFxDescriptor(rootIdx, in aurora);

            Style glassStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(70f),
                BorderRadius = Corners.All(14f),
                Background = ColorToken.FromHexRgba(0xFFFFFF18u),
            };
            uint glassIdx = b.Box(in glassStyle, selfId.Value, 2u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 10f, refractionStrength: 0.3f, grainIntensity: 0.15f);
            b.AttachFxDescriptor(glassIdx, in glass);

            b.CloseBox();
        }
    }

    private sealed class M14FxAndSystemMaterialFixture : RaviaComponent
    {
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                GapColumn = 12f,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            // Region 1: <SystemMaterial> sidebar with opaque fallback surface.
            Style sidebarStyle = Style.Default with
            {
                Width = Dimension.Px(130f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(10f),
                BorderRadius = Corners.All(10f),
                Background = ColorToken.Transparent,
            };
            _ = b.OpenSystemMaterial(
                in sidebarStyle,
                WindowMaterial.Sidebar,
                fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: selfId.Value,
                stableKey: 2u);
            Style titleStyle = Style.Default with
            {
                FontSize = 14f,
                LineHeight = 18f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in titleStyle, "Sidebar"u8, selfId.Value, 3u);
            b.CloseSystemMaterial();

            // Region 2: Liquid Glass + backdrop blur card with high-contrast label & interactive button.
            Style cardStyle = Style.Default with
            {
                FlexGrow = 1f,
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.SpaceBetween,
                Padding = Edges.All(12f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.Transparent,
            };
            uint cardIdx = b.OpenBox(in cardStyle, selfId.Value, 4u);
            b.SetTestId(cardIdx, selfId.Value, 4u, "m14-glass-card");

            // Attach explicit opaque backdrop fallback color + Liquid Glass.
            b.ApplyNodeEffectPatch(
                cardIdx,
                new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropFallbackColor,
                    backdropBlurPx: 16f,
                    backdropFallbackColor: ColorToken.FromTheme(ThemeColorId.SurfaceElevated)));
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 12f, refractionStrength: 0.3f);
            b.AttachFxDescriptor(cardIdx, in glass);

            // Region 3 (child banner inside card): standalone MeshGradient fill FX without NodeEffectExt,
            // verifying FX_LAYER_FILL ThemeAwareFallback degrades to Color0 even without a backdrop effect.
            Style fxBannerStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(44f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Padding = new Edges(0f, 8f, 0f, 8f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.Transparent,
            };
            uint bannerIdx = b.OpenBox(in fxBannerStyle, selfId.Value, 8u);
            b.SetTestId(bannerIdx, selfId.Value, 8u, "m14-mesh-banner");
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                ColorToken.FromHexRgba(0x1E293BFFu),
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x1E1B4BFFu));
            b.AttachFxDescriptor(bannerIdx, in mesh);
            _ = b.Text(in titleStyle, "Readable Card"u8, selfId.Value, 5u);
            b.CloseBox();

            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(36f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center,
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            Style btnTextStyle = Style.Default with
            {
                FontSize = 13f,
                LineHeight = 16f,
                FontWeight = 600,
                TextColor = ColorToken.FromHexRgba(0x0B1120FFu),
            };
            uint btnIdx = b.OpenBox(
                in btnStyle,
                selfId.Value,
                stableKey: 6u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.SetTestId(btnIdx, selfId.Value, 6u, "m14-action-btn");
            _ = b.Text(in btnTextStyle, "Action"u8, selfId.Value, 7u);
            b.CloseBox();

            b.CloseBox();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
                StateHasChanged();
            }
        }
    }

    private sealed class CoolingGlowComponent : RaviaComponent
    {
        private float _targetIntensity;
        private float _durationSeconds;

        public void TriggerHeatPulse(RaviaTestHost host)
        {
            // Snap heat intensity to 1.0f first, then begin cooling tween back to 0.0f.
            _targetIntensity = 1.0f;
            _durationSeconds = 0f;
            StateHasChanged();
            _ = host.Pump();

            _targetIntensity = 0.0f;
            _durationSeconds = 0.35f;
            StateHasChanged();
            _ = host.Pump();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            EasingCurve curve = EasingCurve.EaseOut;
            float intensity = b.UseTween(selfId, key: 1u, _targetIntensity, _durationSeconds, in curve, out bool isAnimating);
            _ = isAnimating;
            Style style = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(80f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint idx = b.Box(in style, selfId.Value, 1u);
            if (intensity > FxFallbackPolicy.MinAnimatedIntensity)
            {
                GpuFxDescriptor glow = new()
                {
                    Kind = GpuFxKind.NeonHeatGlow,
                    LayerMode = GpuFxLayerMode.Overlay,
                    Flags = GpuFxFlags.TimeAnimated,
                    Intensity = intensity,
                    Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
                };
                b.AttachFxDescriptor(idx, in glow);
            }
        }
    }

    private sealed class MemoizedFxChild : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style style = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(60f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint idx = b.Box(in style, selfId.Value, 1u);
            GpuFxDescriptor desc = new()
            {
                Kind = GpuFxKind.Waves,
                LayerMode = GpuFxLayerMode.Fill,
                Flags = GpuFxFlags.TimeAnimated,
                TimeSeconds = 0f,
                Seed = 11f,
                Intensity = 1f,
                Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
            };
            b.AttachFxDescriptor(idx, in desc);
        }
    }

    private sealed class MemoizedFxParentScene : RaviaComponent
    {
        private MemoizedFxChild? _child;

        public int ChildRenderCount => _child?.RenderCount ?? 0;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 2u, 0u, out MemoizedFxChild? child, out ComponentId childId))
            {
                child = new MemoizedFxChild();
                childId = b.MountChild(selfId, 2u, 0u, child);
            }

            _child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class FakeSystemMaterialProvider : ISystemMaterialProvider
    {
        private readonly FakeSurface _surface = new();

        public bool IsSupported { get; set; } = true;

        public bool TryAcquireMaterialSurface(
            ComponentId componentId,
            uint stableKey,
            WindowMaterial material,
            [MaybeNullWhen(false)] out INativeHostSurface surface)
        {
            if (!IsSupported || material == WindowMaterial.None)
            {
                surface = null;
                return false;
            }

            surface = _surface;
            return true;
        }

        private sealed class FakeSurface : INativeHostSurface
        {
            public nint NativeLayerHandle => new(42);
        }
    }

    private static UiTreeNode? FindNodeByTestId(UiTreeSnapshot tree, string testId)
    {
        var stack = new Stack<UiTreeNode>(Math.Max(4, tree.TotalNodeCount));
        for (int i = tree.Roots.Count - 1; i >= 0; i--)
        {
            stack.Push(tree.Roots[i]);
        }

        while (stack.Count > 0)
        {
            UiTreeNode cur = stack.Pop();
            if (string.Equals(cur.TestId, testId, StringComparison.Ordinal))
            {
                return cur;
            }

            for (int c = cur.Children.Count - 1; c >= 0; c--)
            {
                stack.Push(cur.Children[c]);
            }
        }

        return null;
    }

    private sealed class LiquidGlassOnlyScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                Background = ColorToken.FromHexRgba(0x1E3A8AFFu),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style glassStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromHexRgba(0xFFFFFF24u),
            };
            uint glassIdx = b.Box(in glassStyle, selfId.Value, 2u);
            b.ApplyNodeEffectPatch(
                glassIdx,
                new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropFallbackColor,
                    backdropBlurPx: 14f,
                    backdropFallbackColor: ColorToken.FromHexRgba(0x1E293BFFu)));
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(
                bevelWidthPx: 10f,
                refractionStrength: 0.3f,
                grainIntensity: 0.15f);
            b.AttachFxDescriptor(glassIdx, in glass);

            b.CloseBox();
        }
    }

    private sealed class LightFallbackOverDarkBackgroundFixture : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style card = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center,
                BorderRadius = Corners.All(10f),
                Background = ColorToken.Transparent,
            };
            uint cardIdx = b.OpenBox(in card, selfId.Value, 2u);
            b.ApplyNodeEffectPatch(
                cardIdx,
                new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropFallbackColor,
                    backdropBlurPx: 12f,
                    backdropFallbackColor: ColorToken.FromHexRgba(0xF8FAFCFFu)));
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 8f, refractionStrength: 0.25f);
            b.AttachFxDescriptor(cardIdx, in glass);

            // Dark text (#0F172AFF) requires light #F8FAFCFF fallback to pass WCAG contrast over dark AppBackground.
            Style darkText = Style.Default with
            {
                FontSize = 14f,
                LineHeight = 18f,
                FontWeight = 600,
                TextColor = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.Text(in darkText, "Light Fallback Surface"u8, selfId.Value, 3u);
            b.CloseBox();
            b.CloseBox();
        }
    }

    private sealed class OccludedButtonFixture : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style btn = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(20f, float.NaN, float.NaN, 20f),
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            uint btnIdx = b.Box(in btn, selfId.Value, 2u, interaction: InteractionFlags.Clickable, eventSlotId: 1);
            b.SetTestId(btnIdx, selfId.Value, 2u, "occluded-btn");

            // Full-cover sibling occluder painted on top of the button.
            Style blocker = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.Box(in blocker, selfId.Value, 3u, interaction: InteractionFlags.Clickable, eventSlotId: 2);

            b.CloseBox();
        }
    }

    private sealed class FakeNativeHostBackend : INativeHostBackend
    {
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) => surface.OnAttached(1);
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) => surface.OnPlacementUpdated(in placement);
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) => surface.OnDetached();
        public void SetUnderlayModeActive(bool active) { }
    }
}
