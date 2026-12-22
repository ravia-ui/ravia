using System.Reflection;
using Ravia.Controls;
using Ravia.Fx;
using Ravia.Samples.M14;
using Ravia.Samples.M14.C;
using Ravia.Testing;
using Ravia.Web;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 7B Slice C7a (<c>M14c</c>) blocking tests (Must-Fail #4–#8):
/// Accessible static <c>Ravia.Fx</c> substitutes (all 5 components + 13 procedural specs + MeshGradient),
/// <see cref="CapabilityView"/> bounds parity, unmount, DRM preview suppression, <c>RaviaWebHost</c> HTML parity,
/// <c>0 B</c> steady-state GC, <c>0.0%</c> idle CPU, <see cref="M14ShowcaseShell"/> Lane C tab, opt-in isolation,
/// and live <c>tiny-skia</c> CPU↔GPU parity.
/// </summary>
public sealed class LaneCW7aFxAndCapabilityFallbackTests
{
    private static readonly VisualLintOptions AllVisualLintRules = new() { Rules = VisualLintRule.All };

    private static readonly byte[] s_minimalPng1x1 =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    ];

    private static FxSpec[] CreateAll14FillSpecs() =>
    [
        FxSpec.LiquidMetal(),
        FxSpec.Aurora(),
        FxSpec.Metaballs(),
        FxSpec.Voronoi(),
        FxSpec.Swirl(),
        FxSpec.Waves(),
        FxSpec.Halftone(),
        FxSpec.Plastic(),
        FxSpec.NeonHeatGlow(heat: 1.2f, coolingRate: 2.0f),
        FxSpec.Pulses(),
        FxSpec.Electric(),
        FxSpec.Fire(),
        FxSpec.Sparkles(),
        FxSpec.MeshGradient(
            ColorToken.FromHexRgba(0x0A1224FFu),
            ColorToken.FromHexRgba(0x1E3A8AFFu),
            ColorToken.FromHexRgba(0x0F766EFFu),
            ColorToken.FromHexRgba(0x1E1B4BFFu)),
    ];

    // ───────────────────────────── Must-Fail #4 ─────────────────────────────
    private sealed class AllFxFallbackScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_adaptiveChildThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Theme Adaptive Copy"u8);
        };

        private static readonly RenderFragmentDelegate s_brandedChildThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromHexRgba(0xF8FAFCFFu) };
            _ = b.Text(in t, "Branded Dark Copy"u8);
        };

        private static readonly RenderFragmentDelegate s_lightChildThunk = static (o, ref b, id, _) =>
        {
            if (!b.TryGetChild(id, 91u, 0u, out SceneLight? light, out ComponentId lightId))
            {
                light = new SceneLight { X = 80f, Y = 40f, Radius = 300f, Intensity = 0.8f };
                lightId = b.MountChild(id, 91u, 0u, light);
            }

            b.RenderChild(light, lightId, false);

            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(36f),
                Padding = new Edges(6f, 12f, 6f, 12f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, id.Value, 92u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.SetTestId(idx, id.Value, 92u, "fx-light-child-btn");
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Light Scene Button"u8);
            b.CloseBox();
        };

        public FxSpec ActiveSpec { get; set; } = FxSpec.Aurora();
        public ColorToken ExplicitFallback { get; set; }
        public bool UseBrandedLightText { get; set; }
        public bool IncludeAllFiveComponents { get; set; }
        public RenderCapabilities? OverrideCapabilities { get; set; }
        public int LightButtonClicks { get; private set; }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (OverrideCapabilities.HasValue)
            {
                b.Arena?.SetRenderCapabilities(OverrideCapabilities.Value);
            }

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 10u, 0u, out FxFill? fill, out ComponentId fillId))
            {
                fill = new FxFill();
                fillId = b.MountChild(selfId, 10u, 0u, fill);
            }

            fill.Spec = ActiveSpec;
            fill.FallbackColor = ExplicitFallback;
            fill.Animated = true;
            fill.AriaLabel = "Primary FX fill";
            fill.TestId = "fx-primary-fill";
            fill.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithPadding(Edges.All(10f));
            fill.ChildContent = new RenderFragment(this, selfId, UseBrandedLightText ? s_brandedChildThunk : s_adaptiveChildThunk);
            b.RenderChild(fill, fillId, paramsChanged: true, forceRender: true);

            if (IncludeAllFiveComponents)
            {
                if (!b.TryGetChild(selfId, 11u, 0u, out FxLayer? fillLayer, out ComponentId fillLayerId))
                {
                    fillLayer = new FxLayer();
                    fillLayerId = b.MountChild(selfId, 11u, 0u, fillLayer);
                }

                fillLayer.Spec = FxSpec.NeonHeatGlow(heat: 1.4f, coolingRate: 2.0f);
                fillLayer.LayerMode = GpuFxLayerMode.Fill;
                fillLayer.PulseNonce = 1;
                fillLayer.AriaLabel = "Cooling FX layer";
                fillLayer.TestId = "fx-layer-fill";
                fillLayer.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithPadding(Edges.All(8f));
                fillLayer.ChildContent = new RenderFragment(this, selfId, s_adaptiveChildThunk);
                b.RenderChild(fillLayer, fillLayerId, paramsChanged: true, forceRender: true);

                if (!b.TryGetChild(selfId, 12u, 0u, out FxLayer? overlayLayer, out ComponentId overlayLayerId))
                {
                    overlayLayer = new FxLayer();
                    overlayLayerId = b.MountChild(selfId, 12u, 0u, overlayLayer);
                }

                overlayLayer.Spec = FxSpec.Sparkles();
                overlayLayer.LayerMode = GpuFxLayerMode.Overlay;
                overlayLayer.AriaLabel = "Overlay FX layer";
                overlayLayer.TestId = "fx-layer-overlay";
                overlayLayer.Style = StyleOverride.Empty
                    .WithWidth(Dimension.Percent(100f))
                    .WithPadding(Edges.All(8f))
                    .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));
                overlayLayer.ChildContent = new RenderFragment(this, selfId, s_adaptiveChildThunk);
                b.RenderChild(overlayLayer, overlayLayerId, paramsChanged: true, forceRender: true);

                if (!b.TryGetChild(selfId, 13u, 0u, out GlassCard? glass, out ComponentId glassId))
                {
                    glass = new GlassCard();
                    glassId = b.MountChild(selfId, 13u, 0u, glass);
                }

                glass.Variant = GlassCardVariant.Fluted;
                glass.InnerShadow = new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000066u));
                glass.AriaLabel = "Degraded glass card";
                glass.TestId = "fx-glass-card";
                glass.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithPadding(Edges.All(10f));
                glass.ChildContent = new RenderFragment(this, selfId, s_adaptiveChildThunk);
                b.RenderChild(glass, glassId, paramsChanged: true, forceRender: true);

                if (!b.TryGetChild(selfId, 14u, 0u, out Shimmer? shimmer, out ComponentId shimmerId))
                {
                    shimmer = new Shimmer();
                    shimmerId = b.MountChild(selfId, 14u, 0u, shimmer);
                }

                shimmer.Active = true;
                shimmer.AriaLabel = "Loading rows";
                shimmer.TestId = "fx-shimmer";
                shimmer.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(14f));
                b.RenderChild(shimmer, shimmerId, paramsChanged: true, forceRender: true);

                if (!b.TryGetChild(selfId, 15u, 0u, out LightScene? lightScene, out ComponentId lightSceneId))
                {
                    lightScene = new LightScene();
                    lightSceneId = b.MountChild(selfId, 15u, 0u, lightScene);
                }

                lightScene.FollowPointer = true;
                lightScene.AriaLabel = "Interactive light scene";
                lightScene.TestId = "fx-light-scene";
                lightScene.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithPadding(Edges.All(10f));
                lightScene.ChildContent = new RenderFragment(this, selfId, s_lightChildThunk);
                b.RenderChild(lightScene, lightSceneId, paramsChanged: true, forceRender: true);
            }

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                LightButtonClicks++;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public async Task MustFail4_AllRaviaFxControlsAnd13Specs_CpuHighContrastWebParity_ZeroLeasesAndFocus()
    {
        FxSpec[] allSpecs = CreateAll14FillSpecs();

        // 1. All 13 procedural specs + MeshGradient preserve Descriptor.Color0 verbatim and leave default FallbackColor == default.
        foreach (FxSpec spec in allSpecs)
        {
            Assert.True(spec.Descriptor.Color0.IsVisible, $"Spec {spec.Kind} must preserve Descriptor.Color0 for WGSL parity.");
            Assert.False(spec.FallbackColor.IsVisible, $"Spec {spec.Kind} must leave default FallbackColor unset.");
        }

        // 2. GPU mode keeps Descriptor.Color0 backing -> Light-theme dark TextPrimary over dark Aurora honestly fails VisualLinter (no blind spot!).
        var gpuScene = new AllFxFallbackScene { ActiveSpec = FxSpec.Aurora(), UseBrandedLightText = false };
        using (RaviaTestHost<AllFxFallbackScene> gpuHost = RaviaTestHost.Create(
            gpuScene,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f, InitialRenderCapabilities = RenderCapabilities.AllGpu }))
        {
            await gpuHost.SetThemeAsync(RaviaThemeMode.Light);
            _ = gpuHost.Pump();
            Assert.Equal(1u, gpuHost.Arena.FxDescriptorCount);
            ThemePalette lightPalette = ThemePalettes.Light;
            VisualLintReport gpuReport = VisualLinter.Analyze(gpuHost.GetTree(), gpuHost.Arena, gpuHost.ComponentHost, textMetrics: null, in lightPalette, AllVisualLintRules);
            Assert.Contains(gpuReport.Violations, static v => v.Rule == VisualLintRule.WcagContrast);
        }

        // 3. Under RenderCapabilities.None (CPU mode), all 14 specs resolve theme-safe SurfaceElevated -> 0 VisualLinter issues in Light & Dark!
        var cpuScene = new AllFxFallbackScene { IncludeAllFiveComponents = false };
        using (RaviaTestHost<AllFxFallbackScene> cpuHost = RaviaTestHost.CreateSoftwareOnly(cpuScene, 640f, 360f))
        {
            cpuHost.AssertNoWgpuInitialized();
            foreach (FxSpec spec in allSpecs)
            {
                cpuScene.ActiveSpec = spec;
                cpuScene.ExplicitFallback = default;
                cpuScene.UseBrandedLightText = false;
                cpuScene.Refresh();
                _ = cpuHost.Pump();

                Assert.Equal(0u, cpuHost.Arena.FxDescriptorCount);
                Assert.Equal(0, cpuHost.ComponentHost.Animations.ActiveCount);

                await cpuHost.SetThemeAsync(RaviaThemeMode.Dark);
                cpuHost.AssertNoVisualIssues(AllVisualLintRules);
                await cpuHost.SetThemeAsync(RaviaThemeMode.Light);
                cpuHost.AssertNoVisualIssues(AllVisualLintRules);
            }

            // Explicit dark FallbackColor override survives CPU mode AND Light High Contrast (protects M13FxGalleryPage).
            cpuScene.ActiveSpec = FxSpec.Aurora();
            cpuScene.ExplicitFallback = ColorToken.FromHexRgba(0x0A1224FFu);
            cpuScene.UseBrandedLightText = true;
            cpuScene.Refresh();
            _ = cpuHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
            await cpuHost.SetThemeAsync(RaviaThemeMode.Light);
            cpuHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 4. All 5 Ravia.Fx components under RenderCapabilities.None and PrefersHighContrast:
        //    0 FxDescriptors, 0 InnerShadows, 0 LightScenes, 0 active leases, focus & click preserved, 0 visual issues.
        var allFiveScene = new AllFxFallbackScene { ActiveSpec = FxSpec.LiquidMetal(), IncludeAllFiveComponents = true };
        using (RaviaTestHost<AllFxFallbackScene> host5 = RaviaTestHost.CreateSoftwareOnly(allFiveScene, 800f, 600f))
        {
            host5.AssertNoWgpuInitialized();
            await host5.WaitForSettledAsync();

            Assert.Equal(0u, host5.Arena.FxDescriptorCount);
            Assert.Equal(0u, host5.Arena.InnerShadowCount);
            Assert.Equal(0u, host5.Arena.LightSceneCount);
            Assert.Equal(0, host5.ComponentHost.Animations.ActiveCount);

            await host5.SetThemeAsync(RaviaThemeMode.Dark);
            host5.AssertNoVisualIssues(AllVisualLintRules);
            await host5.SetThemeAsync(RaviaThemeMode.Light);
            host5.AssertNoVisualIssues(AllVisualLintRules);

            // Child button inside LightScene stays focusable and clickable.
            await host5.TapAsync(UiTarget.ByKey("fx-light-child-btn"));
            Assert.Equal(1, allFiveScene.LightButtonClicks);

            // High Contrast with AllGpu suppresses ALL decorative FX/lighting/inner-shadows, releases leases,
            // strips PointerMove on LightScene, and applies >= 2 pt BorderStrong on all 5 Ravia.Fx components.
            using RaviaTestHost<AllFxFallbackScene> hcGpuHost = RaviaTestHost.Create(
                new AllFxFallbackScene { ActiveSpec = FxSpec.LiquidMetal(), IncludeAllFiveComponents = true },
                new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f, InitialRenderCapabilities = RenderCapabilities.AllGpu });
            _ = hcGpuHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
            _ = hcGpuHost.Pump();
            Assert.Equal(0u, hcGpuHost.Arena.FxDescriptorCount);
            Assert.Equal(0u, hcGpuHost.Arena.InnerShadowCount);
            Assert.Equal(0u, hcGpuHost.Arena.LightSceneCount);
            Assert.Equal(0, hcGpuHost.ComponentHost.Animations.ActiveCount);

            string[] fxNodeIds = ["fx-primary-fill", "fx-layer-fill", "fx-layer-overlay", "fx-glass-card", "fx-shimmer", "fx-light-scene"];
            foreach (string id in fxNodeIds)
            {
                UiElementRef? el = await hcGpuHost.FindByKeyAsync(id);
                Assert.NotNull(el);
                ref readonly ElementNode rawNode = ref hcGpuHost.Arena.ActiveNodes[(int)el.NodeIndex];
                Assert.True(
                    rawNode.Style.BorderWidth >= 2f &&
                    rawNode.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderStrong),
                    $"High-Contrast {id} must apply >= 2 pt BorderStrong, got width={rawNode.Style.BorderWidth}.");
                if (id == "fx-light-scene")
                {
                    Assert.Equal(InteractionFlags.None, rawNode.InteractionFlags & InteractionFlags.PointerMove);
                }
            }
        }

        // 5. RaviaWebHost HTML parity: 0 B GC + High-Contrast FX suppression + ARIA roles.
        var webScene = new AllFxFallbackScene { ActiveSpec = FxSpec.Aurora(), IncludeAllFiveComponents = true };
        using var backend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(backend);
        webHost.MountRoot(webScene);
        _ = webHost.UpdateMediaPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        webScene.Refresh();
        webHost.RenderFrame();
        string htmlHc = backend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", htmlHc, StringComparison.Ordinal);
        Assert.DoesNotContain("animation:ravia-shimmer", htmlHc, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", htmlHc, StringComparison.Ordinal);
        Assert.Contains("role=\"group\"", htmlHc, StringComparison.Ordinal);

        for (int i = 0; i < 4; i++)
        {
            webScene.Refresh();
            webHost.RenderFrame();
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            webScene.Refresh();
            webHost.RenderFrame();
        });
    }

    // ───────────────────────────── Must-Fail #5 ─────────────────────────────
    private sealed class TrackedGpuChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int UnmountCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                FlexGrow = 1f,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };
            uint idx = b.OpenBox(in s, selfId.Value, 700u);
            b.SetTestId(idx, selfId.Value, 700u, "tracked-gpu-child");
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "GPU Pipeline Running"u8);
            b.CloseBox();
        }

        public override void OnUnmount()
        {
            UnmountCount++;
            base.OnUnmount();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    private sealed class CapabilityViewHarness : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_childThunk = static (o, ref b, id, _) =>
        {
            var h = (CapabilityViewHarness)o;
            if (!b.TryGetChild(id, 50u, 0u, out TrackedGpuChild? child, out ComponentId childId))
            {
                child = h.GpuChild;
                childId = b.MountChild(id, 50u, 0u, child);
            }

            b.RenderChild(child, childId, paramsChanged: true);
        };

        private static readonly RenderFragmentDelegate s_previewThunk = static (_, ref b, id, _) =>
        {
            Style box = Style.Default with
            {
                Width = Dimension.Px(48f),
                Height = Dimension.Px(48f),
                Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
                BorderRadius = Corners.All(6f),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };
            uint idx = b.OpenBox(in box, id.Value, 51u);
            b.SetTestId(idx, id.Value, 51u, "cap-preview-content");
            Style t = Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText) };
            _ = b.Text(in t, "IMG"u8);
            b.CloseBox();
        };

        private static readonly RenderFragmentDelegate s_actionsThunk = static (o, ref b, id, _) =>
        {
            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(44f),
                MinWidth = Dimension.Px(88f),
                Padding = new Edges(6f, 12f, 6f, 12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, id.Value, 52u, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, 1);
            b.SetTestId(idx, id.Value, 52u, "cap-fallback-action");
            Style t = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Export CSV"u8);
            b.CloseBox();
        };

        public TrackedGpuChild GpuChild { get; } = new();
        public RenderCapabilities Required { get; set; } = RenderCapabilities.ComputeShaders;
        public RenderCapabilities? ActiveCapabilitiesOverride { get; set; }
        public bool ForceUnavailable { get; set; }
        public bool IsProtected { get; set; }
        public bool UsePreviewContent { get; set; }
        public bool IncludePreviewImage { get; set; }
        public bool IncludeActions { get; set; } = true;
        public int FallbackActionClicks { get; private set; }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (ActiveCapabilitiesOverride.HasValue)
            {
                b.Arena?.SetRenderCapabilities(ActiveCapabilitiesOverride.Value);
            }

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 10u, 0u, out CapabilityView? cap, out ComponentId capId))
            {
                cap = new CapabilityView();
                capId = b.MountChild(selfId, 10u, 0u, cap);
            }

            cap.RequiredCapabilities = Required;
            cap.Unavailable = ForceUnavailable;
            cap.IsProtectedContent = IsProtected;
            cap.Title = IsProtected ? "Protected Video" : "Compute Fluid Viewport";
            cap.Description = IsProtected ? null : "GPU compute unavailable; using static preview.";
            cap.TestId = "cap-view-root";
            cap.PreviewImage = IncludePreviewImage ? ImageSource.FromBytes("cap-test-img", s_minimalPng1x1) : ImageSource.None;
            cap.PreviewImageAlt = "Static fluid preview";
            cap.PreviewContent = UsePreviewContent ? new RenderFragment(this, selfId, s_previewThunk) : default;
            cap.FallbackActions = IncludeActions ? new RenderFragment(this, selfId, s_actionsThunk) : default;
            cap.ChildContent = new RenderFragment(this, selfId, s_childThunk);
            cap.Style = StyleOverride.Empty
                .WithWidth(Dimension.Percent(100f))
                .WithHeight(Dimension.Px(200f))
                .WithOpacity(0.99f)
                .WithBorderRadius(Corners.All(12f));
            b.RenderChild(cap, capId, paramsChanged: true, forceRender: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                FallbackActionClicks++;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public async Task MustFail5_CapabilityView_BoundsParityUnmountDrmGuardStyleForwardingAndWebParity()
    {
        // 1. 0.0 px outer rect drift comparing GPU (available) vs CPU (unavailable) + StyleOverride forwarding.
        using RaviaTestHost<CapabilityViewHarness> gpuHost = RaviaTestHost.Create(
            new CapabilityViewHarness { UsePreviewContent = true, IncludeActions = true },
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f, InitialRenderCapabilities = RenderCapabilities.AllGpu });
        using RaviaTestHost<CapabilityViewHarness> cpuHost = RaviaTestHost.CreateSoftwareOnly(
            new CapabilityViewHarness { UsePreviewContent = true, IncludeActions = true },
            logicalWidth: 640f,
            logicalHeight: 360f);

        _ = gpuHost.Pump();
        _ = cpuHost.Pump();

        UiElementRef? gpuRect = await gpuHost.FindByKeyAsync("cap-view-root");
        UiElementRef? cpuRect = await cpuHost.FindByKeyAsync("cap-view-root");
        Assert.NotNull(gpuRect);
        Assert.NotNull(cpuRect);
        Assert.Equal(gpuRect.Bounds.X, cpuRect.Bounds.X, precision: 3);
        Assert.Equal(gpuRect.Bounds.Y, cpuRect.Bounds.Y, precision: 3);
        Assert.Equal(gpuRect.Bounds.Width, cpuRect.Bounds.Width, precision: 3);
        Assert.Equal(gpuRect.Bounds.Height, cpuRect.Bounds.Height, precision: 3);

        // StyleOverride VisualEffect (opacity 0.99f) forwarded on both GPU and CPU outer containers.
        bool cpuHasVfx = false;
        foreach (ref readonly ElementNode node in cpuHost.Arena.ActiveNodes)
        {
            if (node.Style.VisualEffectIndex != 0)
            {
                cpuHasVfx = true;
                break;
            }
        }

        Assert.True(cpuHasVfx, "CapabilityView must forward StyleOverride.VisualEffect on the unavailable outer box.");

        // 2. Live capability drop AllGpu -> None invokes OnUnmount() on mounted GPU ChildContent and stops rendering it.
        var dynamicHarness = new CapabilityViewHarness { ActiveCapabilitiesOverride = RenderCapabilities.AllGpu, IncludePreviewImage = true };
        using (RaviaTestHost<CapabilityViewHarness> dynHost = RaviaTestHost.Create(
            dynamicHarness,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f, InitialRenderCapabilities = RenderCapabilities.AllGpu }))
        {
            _ = dynHost.Pump();
            Assert.NotNull(await dynHost.FindByKeyAsync("tracked-gpu-child"));
            int rendersBeforeDrop = dynamicHarness.GpuChild.RenderCount;
            Assert.True(rendersBeforeDrop >= 1);
            Assert.Equal(0, dynamicHarness.GpuChild.UnmountCount);

            dynamicHarness.ActiveCapabilitiesOverride = null;
            _ = dynHost.SetRenderCapabilities(RenderCapabilities.None);
            Assert.Null(await dynHost.FindByKeyAsync("tracked-gpu-child"));
            Assert.Equal(1, dynamicHarness.GpuChild.UnmountCount);
            Assert.Equal(rendersBeforeDrop, dynamicHarness.GpuChild.RenderCount);

            // Non-protected PreviewImage emitted when unavailable.
            bool hasImageNode = false;
            foreach (ref readonly ElementNode node in dynHost.Arena.ActiveNodes)
            {
                if (node.Kind == ElementKind.Image)
                {
                    hasImageNode = true;
                    break;
                }
            }

            Assert.True(hasImageNode, "Non-protected CapabilityView must emit PreviewImage leaf when unavailable.");

            // Keyboard Tab + click on FallbackActions.
            await dynHost.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            await dynHost.TapAsync(UiTarget.ByKey("cap-fallback-action"));
            Assert.Equal(1, dynamicHarness.FallbackActionClicks);
        }

        // 3. Omitting FallbackActions produces ZERO focusable nodes (no empty focus stops).
        var noActionsHarness = new CapabilityViewHarness { IncludeActions = false, UsePreviewContent = true };
        using (RaviaTestHost<CapabilityViewHarness> noActHost = RaviaTestHost.CreateSoftwareOnly(noActionsHarness, 640f, 360f))
        {
            _ = noActHost.Pump();
            foreach (ref readonly ElementNode node in noActHost.Arena.ActiveNodes)
            {
                Assert.Equal(InteractionFlags.None, node.InteractionFlags & InteractionFlags.Focusable);
            }

            await noActHost.SetThemeAsync(RaviaThemeMode.Dark);
            noActHost.AssertNoVisualIssues(AllVisualLintRules);
            await noActHost.SetThemeAsync(RaviaThemeMode.Light);
            noActHost.AssertNoVisualIssues(AllVisualLintRules);
            _ = noActHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
            _ = noActHost.Pump();
            noActHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 4. Protected DRM guard: unconditionally suppresses PreviewContent AND PreviewImage across
        //    RenderCapabilities.None, partial missing capability, AND Unavailable == true!
        (RenderCapabilities Caps, bool ForceUnavail)[] drmModes =
        [
            (RenderCapabilities.None, false),
            (RenderCapabilities.ProceduralFx, false), // missing ComputeShaders
            (RenderCapabilities.AllGpu, true),        // explicit Unavailable = true
        ];
        foreach ((RenderCapabilities caps, bool forceUnavail) in drmModes)
        {
            var drmHarness = new CapabilityViewHarness
            {
                ActiveCapabilitiesOverride = caps,
                Required = RenderCapabilities.ComputeShaders,
                ForceUnavailable = forceUnavail,
                IsProtected = true,
                UsePreviewContent = true,
                IncludePreviewImage = true,
                IncludeActions = true,
            };
            using RaviaTestHost<CapabilityViewHarness> drmHost = RaviaTestHost.Create(
                drmHarness,
                new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f, InitialRenderCapabilities = caps });
            _ = drmHost.Pump();

            Assert.Null(await drmHost.FindByKeyAsync("tracked-gpu-child"));
            Assert.Null(await drmHost.FindByKeyAsync("cap-preview-content"));
            foreach (ref readonly ElementNode node in drmHost.Arena.ActiveNodes)
            {
                Assert.NotEqual(ElementKind.Image, node.Kind);
            }

            await drmHost.SetViewportAsync(390f, 844f, 1f, InputModality.Touch);
            await drmHost.SetThemeAsync(RaviaThemeMode.Light);
            drmHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 5. Real production RaviaWebHost HTML parity via b.IsHtmlFallback (NO ActiveCapabilitiesOverride!):
        //    role="group", role="status", aria-live="polite", 0 B steady-state GC.
        var webCap = new CapabilityViewHarness
        {
            ActiveCapabilitiesOverride = null,
            UsePreviewContent = true,
            IncludeActions = true,
        };
        using var backend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(backend);
        webHost.MountRoot(webCap);
        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("role=\"group\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-live=\"polite\"", html, StringComparison.Ordinal);
        Assert.Contains("CPU Fallback", html, StringComparison.Ordinal);
        Assert.Contains("Export CSV", html, StringComparison.Ordinal);

        for (int i = 0; i < 4; i++)
        {
            webCap.Refresh();
            webHost.RenderFrame();
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            webCap.Refresh();
            webHost.RenderFrame();
        });

        // 6. Dark literal Style.Background on default CapabilityView in Light CPU mode is overridden to SurfaceElevated (WCAG AA pass).
        var literalBgCap = new CapabilityView
        {
            RequiredCapabilities = RenderCapabilities.ComputeShaders,
            Title = "Literal Background Gate",
            Description = "Default fallback copy stays legible over literal dark Style background.",
            TestId = "cap-literal-bg",
            Style = StyleOverride.Empty
                .WithWidth(Dimension.Px(400f))
                .WithHeight(Dimension.Px(160f))
                .WithBackground(ColorToken.FromHexRgba(0x0A1224FFu)),
        };
        using (RaviaTestHost<CapabilityView> litHost = RaviaTestHost.CreateSoftwareOnly(literalBgCap, 640f, 360f))
        {
            await litHost.SetThemeAsync(RaviaThemeMode.Light);
            _ = litHost.Pump();
            litHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 7. Available GPU CapabilityView with no AriaLabel/Title does NOT emit "Unavailable view".
        var unlabeledGpuCap = new CapabilityView
        {
            RequiredCapabilities = RenderCapabilities.ComputeShaders,
            TestId = "cap-unlabeled-gpu",
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(200f)).WithHeight(Dimension.Px(100f)),
        };
        using (RaviaTestHost<CapabilityView> availHost = RaviaTestHost.Create(
            unlabeledGpuCap,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f, InitialRenderCapabilities = RenderCapabilities.AllGpu }))
        {
            _ = availHost.Pump();
            UiElementRef? availEl = await availHost.FindByKeyAsync("cap-unlabeled-gpu");
            Assert.NotNull(availEl);
            Assert.NotEqual("Unavailable view", availEl.AriaLabel);
        }
    }

    // ───────────────────────────── Must-Fail #6 ─────────────────────────────
    [Fact]
    public async Task MustFail6_ZeroGcAndZeroIdleCpu_AllControlsRichTextFxAndCapabilityView_SoftwareOnly()
    {
        using RaviaTestHost<LaneCShowcasePage> host = RaviaTestHost.CreateSoftwareOnly(
            new LaneCShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f);

        host.AssertNoWgpuInitialized();
        await host.WaitForSettledAsync();

        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 30);
        host.AssertIdleZeroRenders();
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
    }

    // ───────────────────────────── Must-Fail #7 ─────────────────────────────
    [Fact]
    public async Task MustFail7_M14ShowcaseShell_LaneCTab_InteractiveFlowOptInIsolationAndLearnSnippets()
    {
        // 1. Opt-in isolation: Ravia.Controls has zero assembly reference to Ravia.Fx.
        AssemblyName[] controlsRefs = typeof(CapabilityView).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(controlsRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));

        // 2. Mount M14ShowcaseShell directly at Lane C tab (initialTab: 2) under SoftwareOnly.
        using RaviaTestHost<M14ShowcaseShell> host = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 2, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f);

        host.AssertNoWgpuInitialized();
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("lane-c-status"));
        host.AssertIdleZeroRenders();

        // Interactive toggles: RTL, indeterminate progress, FX animation, Menu, ConfirmDialog, CapabilityView fallback button.
        await host.TapAsync(UiTarget.ByKey("lane-c-rtl-btn"));
        await host.WaitForSettledAsync();
        Assert.Contains("Dir=RTL", (await host.FindByKeyAsync("lane-c-status"))?.Text ?? string.Empty, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-c-rtl-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-progress-btn"));
        _ = host.Pump();
        await host.TapAsync(UiTarget.ByKey("lane-c-progress-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-fx-btn"));
        _ = host.Pump();
        await host.TapAsync(UiTarget.ByKey("lane-c-fx-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-menu-btn"));
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("lane-c-menu"));
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();

        var modalLintRules = new VisualLintOptions { Rules = VisualLintRule.All & ~VisualLintRule.InteractiveOverlap };
        await host.TapAsync(UiTarget.ByKey("lane-c-dialog-btn"));
        await host.WaitForSettledAsync();
        await host.SetThemeAsync(RaviaThemeMode.Light);
        host.AssertNoVisualIssues(modalLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        host.AssertNoVisualIssues(modalLintRules);
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();

        // Verify full VisualLintRule.All at rest in Light & Dark before scrolling.
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        // Scroll Section 4 (CapabilityView) into view and verify non-protected preview is present while DRM preview is suppressed.
        await host.ScrollUntilVisibleAsync(UiTarget.ByKey("lane-c-scroll"), UiTarget.ByKey("lane-c-cap-action-btn"));
        Assert.NotNull(await host.FindByKeyAsync("lane-c-cap-preview-img"));
        Assert.Null(await host.FindByKeyAsync("lane-c-cap-drm-img"));
        await host.TapAsync(UiTarget.ByKey("lane-c-cap-action-btn"));
        await host.WaitForSettledAsync();
        Assert.Contains("Snapshot Exported", (await host.FindByKeyAsync("lane-c-status"))?.Text ?? string.Empty, StringComparison.Ordinal);

        // While scrolled down, verify contrast, truncation, overlap, and touch targets on the scrolled-in Section 4 cards.
        var scrolledLintRules = new VisualLintOptions { Rules = VisualLintRule.All & ~VisualLintRule.ChildOverflow };
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(scrolledLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(scrolledLintRules);

        // 3. Verify LaneCShowcasePage ALSO passes Light & Dark VisualLinter in GPU (HardwareOnly) mode.
        using (RaviaTestHost<LaneCShowcasePage> gpuPageHost = RaviaTestHost.CreateHardwareOnly(
            new LaneCShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f))
        {
            await gpuPageHost.SetThemeAsync(RaviaThemeMode.Dark);
            await gpuPageHost.WaitForSettledAsync();
            gpuPageHost.AssertNoVisualIssues(AllVisualLintRules);

            await gpuPageHost.SetThemeAsync(RaviaThemeMode.Light);
            await gpuPageHost.WaitForSettledAsync();
            gpuPageHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 4. Verify LaneCW7aSnippets.cs covers PreviewImage, PreviewContent, protected mode, and CreateSoftwareOnly linting.
        string? repoRoot = FindWorktreeRoot();
        Assert.NotNull(repoRoot);
        string snippetPath = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets", "LaneCW7aSnippets.cs");
        Assert.True(File.Exists(snippetPath), $"Missing snippet file: {snippetPath}");
        string snippetSource = await File.ReadAllTextAsync(snippetPath);
        Assert.Contains("CreateComputeFallbackWithPreviewImage", snippetSource, StringComparison.Ordinal);
        Assert.Contains("CreateComputeFallbackWithPreviewContent", snippetSource, StringComparison.Ordinal);
        Assert.Contains("CreateProtectedMediaFallback", snippetSource, StringComparison.Ordinal);
        Assert.Contains("VerifySoftwareFallbackHost", snippetSource, StringComparison.Ordinal);
    }

    private static string? FindWorktreeRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    // ───────────────────────────── Must-Fail #8 ─────────────────────────────
    private sealed class ControlsAndFxParityScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_fxTextThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromHexRgba(0xF8FAFCFFu) };
            _ = b.Text(in t, "FX Substitute Region"u8);
        };

        private static readonly RenderFragmentDelegate s_glassTextThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "GlassCard Region"u8);
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            // Standard 2D controls region (must match pixel-for-pixel within SW3 budget).
            Style card = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 12f,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(10f),
            };
            _ = b.OpenBox(in card);

            if (!b.TryGetChild(selfId, 10u, 0u, out Checkbox? chk, out ComponentId chkId))
            {
                chk = new Checkbox { Value = true, Label = "2D Parity Checkbox" };
                chkId = b.MountChild(selfId, 10u, 0u, chk);
            }

            b.RenderChild(chk, chkId, false);

            if (!b.TryGetChild(selfId, 11u, 0u, out ProgressBar? bar, out ComponentId barId))
            {
                bar = new ProgressBar { Value = 60.0, Animated = false, Style = StyleOverride.Empty.WithWidth(Dimension.Px(220f)) };
                barId = b.MountChild(selfId, 11u, 0u, bar);
            }

            b.RenderChild(bar, barId, false);
            b.CloseBox();

            // Structurally identical FxFill + GlassCard (auto-excluded by CollectGpuOnlyFxExclusions).
            if (!b.TryGetChild(selfId, 12u, 0u, out FxFill? fxFill, out ComponentId fxFillId))
            {
                fxFill = new FxFill
                {
                    Spec = FxSpec.Aurora(),
                    FallbackColor = ColorToken.FromHexRgba(0x0A1224FFu),
                    Animated = false,
                    TimeSeconds = 0f,
                    Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(80f)).WithPadding(Edges.All(12f)),
                    ChildContent = new RenderFragment(this, selfId, s_fxTextThunk),
                };
                fxFillId = b.MountChild(selfId, 12u, 0u, fxFill);
            }

            b.RenderChild(fxFill, fxFillId, false);

            if (!b.TryGetChild(selfId, 13u, 0u, out GlassCard? glass, out ComponentId glassId))
            {
                glass = new GlassCard
                {
                    Variant = GlassCardVariant.Liquid,
                    Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(80f)).WithPadding(Edges.All(12f)),
                    ChildContent = new RenderFragment(this, selfId, s_glassTextThunk),
                };
                glassId = b.MountChild(selfId, 13u, 0u, glass);
            }

            b.RenderChild(glass, glassId, false);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    private sealed class CapabilityViewParityScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_gpuBodyThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                FlexGrow = 1f,
                Background = ColorToken.FromHexRgba(0x1D4ED8FFu),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenBox(in s);
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu) };
            _ = b.Text(in t, "GPU Compute Active"u8);
            b.CloseBox();
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            // Surrounding 2D control strip that must match pixel-for-pixel outside CapabilityView exclusion.
            Style header = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(56f),
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                JustifyContent = JustifyContent.Center,
            };
            _ = b.OpenBox(in header);
            Style hText = Style.Default with { FontSize = 15f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in hText, "Surrounding 2D Parity Header"u8);
            b.CloseBox();

            if (!b.TryGetChild(selfId, 20u, 0u, out CapabilityView? cap, out ComponentId capId))
            {
                cap = new CapabilityView
                {
                    RequiredCapabilities = RenderCapabilities.ComputeShaders,
                    Title = "Parity Compute View",
                    Description = "CPU static fallback surface.",
                    TestId = "parity-cap",
                    Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(180f)),
                    ChildContent = new RenderFragment(this, selfId, s_gpuBodyThunk),
                };
                capId = b.MountChild(selfId, 20u, 0u, cap);
            }

            b.RenderChild(cap, capId, false);
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public async Task MustFail8_LiveTinySkiaCpuGpuParity_ControlsFxSceneAndCapabilityViewExclusion()
    {
        // (a) Structurally identical controls + FxFill + GlassCard scene via live tiny-skia (cpuPixelProducerFactory: null).
        CpuGpuComparisonSessionResult result = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new ControlsAndFxParityScene(),
            logicalWidth: 640f,
            logicalHeight: 360f,
            dpiScale: 1f,
            budget: PixelParityBudget.Sw3Default,
            cpuPixelProducerFactory: null,
            autoCollectGpuFxExclusions: true);

        Assert.False(result.CpuInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, result.CpuInfo.ActiveBackend);
        Assert.True(result.LayoutReport.Passed, result.LayoutReport.Summary);
        Assert.Equal(0f, result.LayoutReport.MaxObservedDriftPx);
        Assert.True(result.PixelReport.Passed, result.PixelReport.ToSummaryJson().FailureSummary);

        // (b) CapabilityView GPU↔CPU 0.0 px outer-rect drift + exclusion-backed surrounding 2D pixel parity.
        using RaviaTestHost<CapabilityViewParityScene> gpuHost = RaviaTestHost.CreateHardwareOnly(
            new CapabilityViewParityScene(),
            logicalWidth: 640f,
            logicalHeight: 360f,
            dpiScale: 1f,
            useDeterministicTestFont: true,
            eagerActivate: true);
        using RaviaTestHost<CapabilityViewParityScene> cpuHost = RaviaTestHost.CreateSoftwareOnly(
            new CapabilityViewParityScene(),
            logicalWidth: 640f,
            logicalHeight: 360f,
            dpiScale: 1f,
            cpuPixelProducerFactory: null,
            useDeterministicTestFont: true,
            eagerActivate: true);

        cpuHost.AssertNoWgpuInitialized();
        await gpuHost.WaitForSettledAsync();
        await cpuHost.WaitForSettledAsync();

        UiElementRef? gpuCap = await gpuHost.FindByKeyAsync("parity-cap");
        UiElementRef? cpuCap = await cpuHost.FindByKeyAsync("parity-cap");
        Assert.NotNull(gpuCap);
        Assert.NotNull(cpuCap);
        Assert.Equal(gpuCap.Bounds.X, cpuCap.Bounds.X, precision: 3);
        Assert.Equal(gpuCap.Bounds.Y, cpuCap.Bounds.Y, precision: 3);
        Assert.Equal(gpuCap.Bounds.Width, cpuCap.Bounds.Width, precision: 3);
        Assert.Equal(gpuCap.Bounds.Height, cpuCap.Bounds.Height, precision: 3);

        RgbaImage gpuImg = await gpuHost.CaptureScreenshotAsync();
        RgbaImage cpuImg = await cpuHost.CaptureScreenshotAsync();
        PixelParityBudget capBudget = PixelParityBudget.Sw3Default with
        {
            ExclusionRegions =
            [
                new ParityExclusionRegion(
                    "parity-cap",
                    gpuCap.Bounds,
                    "CapabilityView intentionally replaces GPU-only child subtree with CPU fallback surface.",
                    IsPhysicalPixels: false),
            ],
        };
        PixelParityReport capPixelReport = CpuGpuParityComparer.Compare(gpuImg, cpuImg, capBudget, dpiScale: 1f);
        Assert.True(capPixelReport.Passed, capPixelReport.ToSummaryJson().FailureSummary);
    }
}
