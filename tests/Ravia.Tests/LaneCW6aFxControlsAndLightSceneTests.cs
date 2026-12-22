using System.Reflection;
using System.Runtime.InteropServices;
using Ravia.Fx;
using Ravia.Navigation;
using Ravia.Testing;
using Ravia.Web;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneCW6aFxControlsAndLightSceneTests
{
    private static void RenderFrame(
        ComponentHost host,
        FrameArena arena,
        ComponentId root,
        in InteractionSnapshot interaction = default,
        bool isHtmlFallback = false)
    {
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(1024f, 680f, 1f);
        if (isHtmlFallback)
        {
            b.SetHtmlFallback(true);
        }

        b.AttachContext(in interaction, host);
        host.RenderRoot(ref b, root);
        host.PruneUnvisitedChildren();
    }

    private sealed class AllFxCompositeHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate SceneChildrenDelegate = RenderSceneChildren;
        private static readonly RenderFragmentDelegate FillButtonDelegate = RenderFillButton;

        public bool Animated { get; set; } = true;
        public bool ShimmerActive { get; set; } = true;
        public bool ShowSecondLight { get; set; } = true;
        public bool FollowPointer { get; set; } = true;
        public float Intensity { get; set; } = 1f;
        public float? TimeSeconds { get; set; }
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(800f), Height = Dimension.Px(600f) };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 10u, 10u, out LightScene? scene, out ComponentId sceneId))
            {
                scene = new LightScene();
                sceneId = b.MountChild(selfId, 10u, 10u, scene);
            }

            bool scChanged = false;
            if (RaviaParameterComparer.HasChanged(scene.MaxOccluders, 64, out int mo)) { scene.MaxOccluders = mo; scChanged = true; }
            if (RaviaParameterComparer.HasChanged(scene.FollowPointer, FollowPointer, out bool fp)) { scene.FollowPointer = fp; scChanged = true; }
            if (RaviaParameterComparer.HasChanged(scene.AriaLabel, "Composite light scene", out string? al)) { scene.AriaLabel = al; scChanged = true; }
            scene.ChildContent = new RenderFragment(this, selfId, SceneChildrenDelegate);
            b.RenderChild(scene, sceneId, scChanged, forceRender: true);

            b.CloseBox();
        }

        private static void RenderSceneChildren(object rawOwner, scoped ref FrameBuilder fb, ComponentId oid, uint scope)
        {
            _ = scope;
            var owner = (AllFxCompositeHost)rawOwner;

            if (!fb.TryGetChild(oid, 11u, 11u, out SceneLight? keyLight, out ComponentId keyId))
            {
                keyLight = new SceneLight { Kind = LightKind.Point, X = 100f, Y = 80f, Radius = 400f, Intensity = 0.9f };
                keyId = fb.MountChild(oid, 11u, 11u, keyLight);
            }

            fb.RenderChild(keyLight, keyId, paramsChanged: false);

            if (owner.ShowSecondLight)
            {
                if (!fb.TryGetChild(oid, 12u, 12u, out SceneLight? spot, out ComponentId spotId))
                {
                    spot = new SceneLight { Kind = LightKind.Spot, X = 300f, Y = 120f, Radius = 500f, Intensity = 0.8f, ConeCosOuter = 0.7f };
                    spotId = fb.MountChild(oid, 12u, 12u, spot);
                }

                fb.RenderChild(spot, spotId, paramsChanged: false);
            }

            if (!fb.TryGetChild(oid, 13u, 13u, out SceneOccluder? occ, out ComponentId occId))
            {
                occ = new SceneOccluder { X = 40f, Y = 40f, Width = 120f, Height = 80f, CornerRadius = 12f, Elevation = 10f };
                occId = fb.MountChild(oid, 13u, 13u, occ);
            }

            fb.RenderChild(occ, occId, paramsChanged: false);

            if (!fb.TryGetChild(oid, 14u, 14u, out FxFill? fill, out ComponentId fillId))
            {
                fill = new FxFill { Spec = FxSpec.Aurora(), AriaLabel = "Aurora fill", TestId = "cmp-aurora" };
                fillId = fb.MountChild(oid, 14u, 14u, fill);
            }

            bool fillChanged = false;
            if (RaviaParameterComparer.HasChanged(fill.Animated, owner.Animated, out bool fa)) { fill.Animated = fa; fillChanged = true; }
            if (RaviaParameterComparer.HasChanged(fill.Intensity, owner.Intensity, out float fi)) { fill.Intensity = fi; fillChanged = true; }
            if (RaviaParameterComparer.HasChanged(fill.TimeSeconds, owner.TimeSeconds, out float? ft)) { fill.TimeSeconds = ft; fillChanged = true; }
            fill.ChildContent = new RenderFragment(owner, oid, FillButtonDelegate);
            fb.RenderChild(fill, fillId, fillChanged);

            if (!fb.TryGetChild(oid, 15u, 15u, out GlassCard? glass, out ComponentId glassId))
            {
                glass = new GlassCard
                {
                    Variant = GlassCardVariant.Liquid,
                    InnerShadow = new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000066u)),
                    FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    AriaLabel = "Glass card",
                    TestId = "cmp-glass",
                };
                glassId = fb.MountChild(oid, 15u, 15u, glass);
            }

            fb.RenderChild(glass, glassId, paramsChanged: false);

            if (!fb.TryGetChild(oid, 16u, 16u, out Shimmer? shimmer, out ComponentId shimmerId))
            {
                shimmer = new Shimmer { AriaLabel = "Loading bar", TestId = "cmp-shimmer" };
                shimmerId = fb.MountChild(oid, 16u, 16u, shimmer);
            }

            bool shChanged = false;
            if (RaviaParameterComparer.HasChanged(shimmer.Active, owner.ShimmerActive, out bool sa)) { shimmer.Active = sa; shChanged = true; }
            if (RaviaParameterComparer.HasChanged(shimmer.Intensity, owner.Intensity, out float si)) { shimmer.Intensity = si; shChanged = true; }
            if (RaviaParameterComparer.HasChanged(shimmer.TimeSeconds, owner.TimeSeconds, out float? st)) { shimmer.TimeSeconds = st; shChanged = true; }
            fb.RenderChild(shimmer, shimmerId, shChanged);

            if (!fb.TryGetChild(oid, 17u, 17u, out FxLayer? layer, out ComponentId layerId))
            {
                layer = new FxLayer
                {
                    Spec = FxSpec.Sparkles(),
                    LayerMode = GpuFxLayerMode.Overlay,
                    AriaLabel = "Sparkles overlay",
                    TestId = "cmp-layer",
                };
                layerId = fb.MountChild(oid, 17u, 17u, layer);
            }

            bool layerChanged = false;
            if (RaviaParameterComparer.HasChanged(layer.Animated, owner.Animated, out bool la)) { layer.Animated = la; layerChanged = true; }
            if (RaviaParameterComparer.HasChanged(layer.Intensity, owner.Intensity, out float li)) { layer.Intensity = li; layerChanged = true; }
            if (RaviaParameterComparer.HasChanged(layer.TimeSeconds, owner.TimeSeconds, out float? lt)) { layer.TimeSeconds = lt; layerChanged = true; }
            fb.RenderChild(layer, layerId, layerChanged);
        }

        private static void RenderFillButton(object rawOwner, scoped ref FrameBuilder b2, ComponentId oid, uint scope)
        {
            _ = rawOwner;
            _ = scope;
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with { MinWidth = Dimension.Px(100f), MinHeight = Dimension.Px(44f) };
            _ = b2.OpenButton(in btnStyle, oid.Value, 900u, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, 1);
            _ = b2.Text(Style.Default, "Action"u8);
            b2.CloseButton();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    // ───────────────────────────── Must-Fail #3 ─────────────────────────────
    [Fact]
    public void MustFail3_AllRaviaFxComponents_AllocateZeroBytesSteadyStateGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var rootComp = new AllFxCompositeHost();
        ComponentId root = host.MountRoot(rootComp);

        for (int i = 0; i < 4; i++)
        {
            _ = host.Animations.Step(1f / 60f, host);
            RenderFrame(host, arena, root);
        }

        uint lightSceneCompId = 0;
        for (int i = 0; i < (int)arena.NodeCount; i++)
        {
            if ((arena.ActiveNodes[i].InteractionFlags & InteractionFlags.PointerMove) != 0)
            {
                lightSceneCompId = arena.ActiveNodes[i].ComponentId;
                break;
            }
        }

        Assert.NotEqual(0u, lightSceneCompId);

        float px = 120f;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            px += 4f;
            _ = host.DispatchEvent(new ComponentId(lightSceneCompId), 1, new UiEvent(UiEventKind.PointerMove, pointerX: px, pointerY: 160f));
            _ = host.Animations.Step(1f / 60f, host);
            RenderFrame(host, arena, root);
        });
    }

    // ───────────────────────────── Must-Fail #4 ─────────────────────────────
    [Fact]
    public void MustFail4_ZeroIdleCpuAndLeaseDiscipline_StaticReducedMotionLowPowerHtmlFallbackAnd60sClock()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();

        var staticFill = new FxFill { Spec = FxSpec.Halftone() };
        ComponentId staticRoot = host.MountRoot(staticFill);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);

        staticFill.Spec = FxSpec.Plastic();
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);

        staticFill.Spec = FxSpec.MeshGradient(
            ColorToken.FromHexRgba(0x111111FFu), ColorToken.FromHexRgba(0x222222FFu),
            ColorToken.FromHexRgba(0x333333FFu), ColorToken.FromHexRgba(0x444444FFu));
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);

        // Animated FxFill holds 1 lease and advances > 1.0s without wrap loss (60.0f repeat period).
        staticFill.Spec = FxSpec.Aurora();
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(1, host.Animations.ActiveCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);

        for (int i = 0; i < 30; i++)
        {
            _ = host.Animations.Step(0.05f, host);
        }

        RenderFrame(host, arena, staticRoot);
        Assert.True(arena.ActiveFxDescriptors[0].TimeSeconds > 1.4f,
            $"Expected > 1.4s elapsed without wrap loss, got {arena.ActiveFxDescriptors[0].TimeSeconds}.");

        // PrefersReducedMotion freezes at t = 0 and releases lease.
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);

        // Resuming from ReducedMotion restarts cleanly at t = 0 (no sudden jump).
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(1, host.Animations.ActiveCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);

        // LowPowerMode releases lease immediately.
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(lowPowerMode: true));
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);

        // IsHtmlFallback releases lease immediately even in normal preferences.
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        RenderFrame(host, arena, staticRoot, isHtmlFallback: true);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);

        // Intensity <= 1e-3f, Animated = false, and explicit TimeSeconds release leases.
        RenderFrame(host, arena, staticRoot, isHtmlFallback: false);
        Assert.Equal(1, host.Animations.ActiveCount);

        staticFill.Intensity = 0.0005f;
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);

        staticFill.Intensity = 1f;
        staticFill.Animated = false;
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);

        staticFill.Animated = true;
        staticFill.TimeSeconds = 2.75f;
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(2.75f, arena.ActiveFxDescriptors[0].TimeSeconds);

        // Spec.Descriptor.Intensity == 0 (via WithIntensity(0f) or RingGlow(..., intensity: 0f)) must release leases & omit descriptor.
        staticFill.TimeSeconds = null;
        staticFill.Spec = FxSpec.Aurora().WithIntensity(0f);
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0u, arena.FxDescriptorCount);

        staticFill.Spec = FxSpec.RingGlow(pulseHz: 2f, intensity: 0f);
        host.MarkComponentDirty(staticRoot);
        RenderFrame(host, arena, staticRoot);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0u, arena.FxDescriptorCount);
    }

    // ───────────────────────────── Must-Fail #5 ─────────────────────────────
    [Fact]
    public void MustFail5_M14CapabilityDisabled_FullAndPartial_EmitsOpaqueSubstitutesPreservesFocusAndReleasesLeases()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new AllFxCompositeHost();
        ComponentId root = host.MountRoot(comp);

        arena.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        RenderFrame(host, arena, root);
        Assert.True(arena.FxDescriptorCount > 0);
        Assert.True(arena.LightSceneCount > 0);
        Assert.True(host.Animations.HasActiveAnimations);

        // 1. Full M14 capability-disabled mode (`RenderCapabilities.None`).
        arena.SetRenderCapabilities(RenderCapabilities.None);
        RenderFrame(host, arena, root);
        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.Equal(0u, arena.InnerShadowCount);
        Assert.Equal(0u, arena.LightSceneCount);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);

        bool foundButton = false;
        uint btnCompId = 0;
        for (int i = 0; i < (int)arena.NodeCount; i++)
        {
            if ((arena.ActiveNodes[i].Style.Flags & StyleFlags.RoleButton) != 0)
            {
                foundButton = true;
                btnCompId = arena.ActiveNodes[i].ComponentId;
                break;
            }
        }

        Assert.True(foundButton);
        Assert.True(host.DispatchEvent(new ComponentId(btnCompId), 1, new UiEvent(UiEventKind.Click)));
        Assert.Equal(1, comp.ClickCount);

        // 2. Partial capability matrix: sharp-glass (`BackdropBlur=1, LiquidGlass=0, BackdropBlurPx=0, BackdropSaturation=1`).
        using var glassArena = new FrameArena();
        var glassHost = new ComponentHost();
        var sharpGlass = new GlassCard
        {
            BackdropBlurPx = 0f,
            BackdropSaturation = 1f,
            InnerShadow = new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000080u)),
            FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            AriaLabel = "Sharp glass card",
            TestId = "sharp-glass",
        };
        ComponentId glassRoot = glassHost.MountRoot(sharpGlass);
        glassArena.SetRenderCapabilities(RenderCapabilities.BackdropBlur);
        RenderFrame(glassHost, glassArena, glassRoot);

        Assert.Equal(0u, glassArena.FxDescriptorCount);
        Assert.Equal(0u, glassArena.InnerShadowCount);
        Assert.True(FxFallbackPolicy.IsOpaque(glassArena.ActiveNodes[0].Style.Background, in glassArena.ActivePalette),
            "Sharp glass with LiquidGlass=0 and BackdropBlurPx=0 must fall back to guaranteed-opaque fill.");

        // 3. Partial capability: LiquidGlass=1, InnerShadow=0 -> emits LiquidGlass but 0 InnerShadows.
        glassArena.SetRenderCapabilities(RenderCapabilities.LiquidGlass);
        RenderFrame(glassHost, glassArena, glassRoot);
        Assert.Equal(1u, glassArena.FxDescriptorCount);
        Assert.Equal(0u, glassArena.InnerShadowCount);

        // 4. ReducedTransparency degrades GlassCard to opaque fallback fill.
        glassArena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        _ = glassHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));
        RenderFrame(glassHost, glassArena, glassRoot);
        Assert.Equal(0u, glassArena.FxDescriptorCount);
        Assert.True(FxFallbackPolicy.IsOpaque(glassArena.ActiveNodes[0].Style.Background, in glassArena.ActivePalette));

        // 5. Partial capability: MeshGradient=1, DitherAndGrain=0 -> emits MeshGradient with Dither & Grain flags cleared.
        using var meshArena = new FrameArena();
        var meshHost = new ComponentHost();
        var meshFill = new FxFill
        {
            Spec = FxSpec.MeshGradient(
                ColorToken.FromHexRgba(0x102030FFu), ColorToken.FromHexRgba(0x203040FFu),
                ColorToken.FromHexRgba(0x304050FFu), ColorToken.FromHexRgba(0x405060FFu),
                dither: true,
                grainIntensity: 0.2f),
        };
        ComponentId meshRoot = meshHost.MountRoot(meshFill);
        meshArena.SetRenderCapabilities(RenderCapabilities.MeshGradient);
        RenderFrame(meshHost, meshArena, meshRoot);
        Assert.Equal(1u, meshArena.FxDescriptorCount);
        Assert.Equal(GpuFxFlags.None, meshArena.ActiveFxDescriptors[0].Flags & (GpuFxFlags.Dither | GpuFxFlags.Grain));

        // 6. GlassCard StyleOverride.FxPatch (WithLiquidGlass / WithInnerShadow) must NOT leak under RenderCapabilities.None.
        using var patchArena = new FrameArena();
        var patchHost = new ComponentHost();
        var patchedGlass = new GlassCard
        {
            Style = StyleOverride.Empty
                .WithLiquidGlass()
                .WithInnerShadow(new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000080u))),
            FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        ComponentId patchRoot = patchHost.MountRoot(patchedGlass);
        patchArena.SetRenderCapabilities(RenderCapabilities.None);
        RenderFrame(patchHost, patchArena, patchRoot);
        Assert.Equal(0u, patchArena.FxDescriptorCount);
        Assert.Equal(0u, patchArena.InnerShadowCount);

        // 7. Translucent theme palette slot (ThemeColorId.AccentMuted) on FxFill/Shimmer under RenderCapabilities.None
        // must be upgraded to a guaranteed-opaque fallback fill against the active palette.
        using var translucentArena = new FrameArena();
        var translucentHost = new ComponentHost();
        var translucentFill = new FxFill
        {
            Spec = FxSpec.Aurora(),
            Style = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentMuted)),
            FallbackColor = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        ComponentId translucentRoot = translucentHost.MountRoot(translucentFill);
        translucentArena.SetRenderCapabilities(RenderCapabilities.None);
        RenderFrame(translucentHost, translucentArena, translucentRoot);
        Assert.True(
            FxFallbackPolicy.IsOpaque(translucentArena.ActiveNodes[0].Style.Background, in translucentArena.ActivePalette),
            "Translucent ThemeColorId.AccentMuted background must be replaced by an opaque fallback when ProceduralFx is disabled.");
    }

    // ───────────────────────────── Must-Fail #6 ─────────────────────────────
    private sealed class NestedLightSceneHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate OuterChildrenDelegate = RenderOuterChildren;
        private static readonly RenderFragmentDelegate InnerChildrenDelegate = RenderInnerChildren;
        private static readonly RenderFragmentDelegate OccluderChildDelegate = RenderOccluderChild;

        public int MaxOccluders { get; set; } = 64;
        public bool ShowConditionalLight { get; set; } = true;
        public bool EmitEmptyOuter { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out LightScene? outer, out ComponentId outerId))
            {
                outer = new LightScene();
                outerId = b.MountChild(selfId, 1u, 1u, outer);
            }

            outer.MaxOccluders = MaxOccluders;
            outer.AmbientIntensity = EmitEmptyOuter ? 0f : 0.1f;
            outer.FollowPointer = !EmitEmptyOuter;
            outer.ChildContent = new RenderFragment(this, selfId, OuterChildrenDelegate);
            b.RenderChild(outer, outerId, paramsChanged: true, forceRender: true);
        }

        private static void RenderOuterChildren(object rawOwner, scoped ref FrameBuilder fb, ComponentId oid, uint scope)
        {
            _ = scope;
            var o = (NestedLightSceneHost)rawOwner;
            if (!o.EmitEmptyOuter)
            {
                if (!fb.TryGetChild(oid, 2u, 2u, out SceneLight? l1, out ComponentId l1Id))
                {
                    l1 = new SceneLight { X = 10f, Y = 20f };
                    l1Id = fb.MountChild(oid, 2u, 2u, l1);
                }

                fb.RenderChild(l1, l1Id, false);

                if (o.ShowConditionalLight)
                {
                    if (!fb.TryGetChild(oid, 3u, 3u, out SceneLight? l2, out ComponentId l2Id))
                    {
                        l2 = new SceneLight { X = 200f, Y = 50f };
                        l2Id = fb.MountChild(oid, 3u, 3u, l2);
                    }

                    fb.RenderChild(l2, l2Id, false);
                }

                if (!fb.TryGetChild(oid, 4u, 4u, out SceneOccluder? nodeOcc, out ComponentId occId))
                {
                    nodeOcc = new SceneOccluder { Elevation = 14f, Opacity = 0.9f };
                    occId = fb.MountChild(oid, 4u, 4u, nodeOcc);
                }

                nodeOcc.ChildContent = new RenderFragment(o, oid, OccluderChildDelegate);
                fb.RenderChild(nodeOcc, occId, false);
            }

            if (!fb.TryGetChild(oid, 5u, 5u, out LightScene? inner, out ComponentId innerId))
            {
                inner = new LightScene { AmbientIntensity = 0.05f, FollowPointer = false };
                innerId = fb.MountChild(oid, 5u, 5u, inner);
            }

            inner.ChildContent = new RenderFragment(o, oid, InnerChildrenDelegate);
            fb.RenderChild(inner, innerId, false, forceRender: true);
        }

        private static void RenderOccluderChild(object rawOwner, scoped ref FrameBuilder b2, ComponentId oid, uint scope)
        {
            _ = rawOwner;
            _ = oid;
            _ = scope;
            _ = b2.Text(Style.Default, "Occluded"u8);
        }

        private static void RenderInnerChildren(object rawOwner, scoped ref FrameBuilder b3, ComponentId oid, uint scope)
        {
            _ = rawOwner;
            _ = scope;
            if (!b3.TryGetChild(oid, 6u, 6u, out SceneLight? innerLight, out ComponentId ilId))
            {
                innerLight = new SceneLight { X = 55f, Y = 66f };
                ilId = b3.MountChild(oid, 6u, 6u, innerLight);
            }

            b3.RenderChild(innerLight, ilId, false);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public void MustFail6_LightScene_CapsPointerParkingZeroGhostFramesNestedIsolationAndHtmlSuppression()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new NestedLightSceneHost();
        ComponentId root = host.MountRoot(comp);

        // 1. Outer (2 lights + 1 node-bound occluder) and nested inner (1 light) stay isolated.
        RenderFrame(host, arena, root);
        Assert.Equal(2u, arena.LightSceneCount);
        Assert.Equal(3u, arena.LightSourceCount);
        Assert.Equal(1u, arena.LightOccluderCount);
        Assert.NotEqual(ElementNode.NoneIndex, arena.ActiveLightOccluders[0].TargetNodeIndex);

        ElementNode outerNode = arena.ActiveNodes[0];
        Assert.Equal(InteractionFlags.PointerMove, outerNode.InteractionFlags);

        // 2. PointerMove parks viewport-space light (SceneLocalCoords == false) and preserves child lights.
        Assert.True(host.DispatchEvent(new ComponentId(outerNode.ComponentId), 1, new UiEvent(UiEventKind.PointerMove, pointerX: 250f, pointerY: 180f)));
        RenderFrame(host, arena, root);
        Assert.Equal(4u, arena.LightSourceCount);
        LightSource ptrLight = arena.ActiveLightSources[3];
        Assert.Equal(250f, ptrLight.X);
        Assert.Equal(180f, ptrLight.Y);
        Assert.Equal(LightSourceFlags.None, ptrLight.Flags & LightSourceFlags.SceneLocalCoords);

        // 3. Unmounting conditional SceneLight removes it on THE VERY SAME FRAME (0 ghost frames).
        comp.ShowConditionalLight = false;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(3u, arena.LightSourceCount);

        // 4. MaxOccluders == 0 clears AutoCollectChildOccluders and caps explicit occluders to 0.
        comp.MaxOccluders = 0;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(0u, arena.LightOccluderCount);
        Assert.Equal(LightSceneFlags.None, arena.ActiveLightScenes[1].Flags & LightSceneFlags.AutoCollectChildOccluders);

        // 5. Empty outer scene (0 lights, AmbientIntensity == 0) skips AttachLightScene.
        comp.EmitEmptyOuter = true;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.LightSceneCount);

        // 6. Programmatic > 8 lights & > MaxOccluders caps enforced cleanly.
        using var capArena = new FrameArena();
        var capHost = new ComponentHost();
        var manyLights = new LightSource[12];
        for (int i = 0; i < manyLights.Length; i++)
        {
            manyLights[i] = LightSource.Point(i * 10f, 10f, ColorToken.FromTheme(ThemeColorId.Accent));
        }

        var manyOccluders = new LightOccluder[100];
        for (int i = 0; i < manyOccluders.Length; i++)
        {
            manyOccluders[i] = LightOccluder.FromRect(i, 0f, 10f, 10f);
        }

        var capScene = new LightScene { MaxOccluders = 64, Lights = manyLights, Occluders = manyOccluders, FollowPointer = true };
        ComponentId capRoot = capHost.MountRoot(capScene);
        RenderFrame(capHost, capArena, capRoot);
        Assert.Equal(8u, capArena.LightSourceCount);
        Assert.Equal(64u, capArena.LightOccluderCount);

        // 7. PointerMove suppressed under IsHtmlFallback, LowPowerMode, PrefersReducedMotion, !SdfLighting, and PointerLightIntensity == 0.
        RenderFrame(capHost, capArena, capRoot, isHtmlFallback: true);
        Assert.Equal(InteractionFlags.None, capArena.ActiveNodes[0].InteractionFlags);

        _ = capHost.SetAccessibilityPreferences(new AccessibilityPreferences(lowPowerMode: true));
        RenderFrame(capHost, capArena, capRoot, isHtmlFallback: false);
        Assert.Equal(InteractionFlags.None, capArena.ActiveNodes[0].InteractionFlags);

        _ = capHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        RenderFrame(capHost, capArena, capRoot, isHtmlFallback: false);
        Assert.Equal(InteractionFlags.None, capArena.ActiveNodes[0].InteractionFlags);

        _ = capHost.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        capArena.SetRenderCapabilities(RenderCapabilities.AllGpu & ~RenderCapabilities.SdfLighting);
        RenderFrame(capHost, capArena, capRoot, isHtmlFallback: false);
        Assert.Equal(InteractionFlags.None, capArena.ActiveNodes[0].InteractionFlags);

        capArena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        capScene.PointerLightIntensity = 0f;
        capHost.MarkComponentDirty(capRoot);
        RenderFrame(capHost, capArena, capRoot, isHtmlFallback: false);
        Assert.Equal(InteractionFlags.None, capArena.ActiveNodes[0].InteractionFlags);

        // 8. Child button hover/exit via InteractionController keeps pointer light parked (no Hoverable leave-clear).
        var interaction = new InteractionController();
        using var hoverArena = new FrameArena();
        var hoverHost = new ComponentHost();
        var composite = new AllFxCompositeHost { Animated = false, ShimmerActive = false };
        ComponentId hoverRoot = hoverHost.MountRoot(composite);
        RenderFrame(hoverHost, hoverArena, hoverRoot);

        // Assign deterministic layout boxes for LightScene + descendants and child button so HitTester hits both.
        Span<LayoutBox> boxes1 = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(hoverArena.ActiveLayoutBoxes), (int)hoverArena.NodeCount);
        uint childBtnIdx = ElementNode.NoneIndex;
        for (int i = 0; i < (int)hoverArena.NodeCount; i++)
        {
            if ((hoverArena.ActiveNodes[i].Style.Flags & StyleFlags.RoleButton) != 0)
            {
                boxes1[i] = new LayoutBox(100f, 100f, 120f, 44f, 120f, 44f);
                childBtnIdx = (uint)i;
            }
            else
            {
                boxes1[i] = new LayoutBox(0f, 0f, 800f, 600f, 800f, 600f);
            }
        }

        Assert.NotEqual(ElementNode.NoneIndex, childBtnIdx);
        _ = interaction.HandlePointerMove(hoverArena, hoverHost, 150f, 120f);
        RenderFrame(hoverHost, hoverArena, hoverRoot);
        Assert.True(hoverArena.LightSourceCount >= 3u);

        // Move off child button to empty area inside scene, then outside scene: pointer light stays parked!
        Span<LayoutBox> boxes2 = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(hoverArena.ActiveLayoutBoxes), (int)hoverArena.NodeCount);
        for (int i = 0; i < (int)hoverArena.NodeCount; i++)
        {
            boxes2[i] = i == (int)childBtnIdx
                ? new LayoutBox(100f, 100f, 120f, 44f, 120f, 44f)
                : new LayoutBox(0f, 0f, 800f, 600f, 800f, 600f);
        }

        _ = interaction.HandlePointerMove(hoverArena, hoverHost, 20f, 20f);
        _ = interaction.HandlePointerMove(hoverArena, hoverHost, 950f, 950f);
        RenderFrame(hoverHost, hoverArena, hoverRoot);
        LightSource parked = hoverArena.ActiveLightSources[(int)hoverArena.LightSourceCount - 1];
        Assert.Equal(20f, parked.X);
        Assert.Equal(20f, parked.Y);
    }

    // ───────────────────────────── Must-Fail #7 ─────────────────────────────
    private sealed class WebFxParityRoot : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate CardChildDelegate = RenderCardChild;
        private static readonly RenderFragmentDelegate LightChildDelegate = RenderLightChildren;

        public RenderCapabilities Capabilities { get; set; } = RenderCapabilities.AllGpu;

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.Text(Style.Default, "unused"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.SetRenderCapabilities(Capabilities);
            _ = b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, "flex-col gap-3"u8);

            if (!b.TryGetChild(selfId, 10u, 10u, out GlassCard? glass, out ComponentId glassId))
            {
                glass = new GlassCard
                {
                    Variant = GlassCardVariant.Liquid,
                    InnerShadow = new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000066u)),
                    FallbackColor = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    AriaLabel = "Web Glass Card",
                    TestId = "web-glass",
                    ChildContent = new RenderFragment(this, selfId, CardChildDelegate),
                };
                glassId = b.MountChild(selfId, 10u, 10u, glass);
            }

            b.RenderChild(glass, glassId, false);

            if (!b.TryGetChild(selfId, 11u, 11u, out Shimmer? shimmer, out ComponentId shimmerId))
            {
                shimmer = new Shimmer { Active = true, TimeSeconds = 0f, AriaLabel = "Web Shimmer", TestId = "web-shimmer" };
                shimmerId = b.MountChild(selfId, 11u, 11u, shimmer);
            }

            b.RenderChild(shimmer, shimmerId, false);

            if (!b.TryGetChild(selfId, 12u, 12u, out FxFill? aurora, out ComponentId auroraId))
            {
                aurora = new FxFill { Spec = FxSpec.Aurora(), Animated = false, AriaLabel = "Web Aurora", TestId = "web-aurora" };
                auroraId = b.MountChild(selfId, 12u, 12u, aurora);
            }

            b.RenderChild(aurora, auroraId, false);

            if (!b.TryGetChild(selfId, 13u, 13u, out FxLayer? sparkles, out ComponentId sparklesId))
            {
                sparkles = new FxLayer { Spec = FxSpec.Sparkles(), Animated = false, AriaLabel = "Web Sparkles Layer", TestId = "web-layer" };
                sparklesId = b.MountChild(selfId, 13u, 13u, sparkles);
            }

            b.RenderChild(sparkles, sparklesId, false);

            if (!b.TryGetChild(selfId, 14u, 14u, out LightScene? lightScene, out ComponentId lightSceneId))
            {
                lightScene = new LightScene
                {
                    MaxOccluders = 64,
                    FollowPointer = true,
                    AriaLabel = "Web Light Scene",
                    TestId = "web-light-scene",
                    ChildContent = new RenderFragment(this, selfId, LightChildDelegate),
                };
                lightSceneId = b.MountChild(selfId, 14u, 14u, lightScene);
            }

            b.RenderChild(lightScene, lightSceneId, false);

            b.CloseElement();
        }

        private static void RenderCardChild(object rawOwner, scoped ref FrameBuilder fb, ComponentId oid, uint scope)
        {
            _ = rawOwner;
            _ = scope;
            _ = fb.Text(Style.Default, "Glass Body Text"u8, oid.Value, 100u);
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with { MinWidth = Dimension.Px(96f), MinHeight = Dimension.Px(44f) };
            _ = fb.OpenButton(in btnStyle, oid.Value, 101u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            _ = fb.Text(Style.Default, "Glass Action"u8, oid.Value, 102u);
            fb.CloseButton();
        }

        private static void RenderLightChildren(object rawOwner, scoped ref FrameBuilder fb, ComponentId oid, uint scope)
        {
            _ = rawOwner;
            _ = scope;
            if (!fb.TryGetChild(oid, 20u, 20u, out SceneLight? light, out ComponentId lightId))
            {
                light = new SceneLight { Kind = LightKind.Point, X = 60f, Y = 40f, Radius = 300f, Intensity = 0.8f };
                lightId = fb.MountChild(oid, 20u, 20u, light);
            }

            fb.RenderChild(light, lightId, false);

            if (!fb.TryGetChild(oid, 21u, 21u, out SceneOccluder? occ, out ComponentId occId))
            {
                occ = new SceneOccluder { X = 10f, Y = 10f, Width = 80f, Height = 50f, Elevation = 8f };
                occId = fb.MountChild(oid, 21u, 21u, occ);
            }

            fb.RenderChild(occ, occId, false);
            _ = fb.Text(Style.Default, "Illuminated Copy"u8, oid.Value, 200u);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public void MustFail7_RaviaWebHost_GracefulHtmlCssDegradationAndZeroGc()
    {
        var rootComp = new WebFxParityRoot();
        using var backend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(backend);

        // 1. AllGpu HTML projection emits backdrop-filter, inset box-shadow, ravia-shimmer gradient & animation,
        //    radial-gradient, ARIA labels, and preserves child text & focusable button content across all 5 components.
        webHost.MountRoot(rootComp);
        string htmlGpu = backend.RenderHtmlSnapshot();
        Assert.Contains("backdrop-filter:blur(", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("inset 0px 3px 8px", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("linear-gradient(110deg", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("animation:ravia-shimmer", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("radial-gradient(", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Web Glass Card\"", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Web Light Scene\"", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("Glass Body Text", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("Glass Action", htmlGpu, StringComparison.Ordinal);
        Assert.Contains("Illuminated Copy", htmlGpu, StringComparison.Ordinal);

        // 2. PrefersReducedTransparency degrades GlassCard to opaque fallback without backdrop-filter while preserving child content.
        _ = webHost.UpdateMediaPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));
        rootComp.Refresh();
        webHost.RenderFrame();
        string htmlReducedTransparency = backend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", htmlReducedTransparency, StringComparison.Ordinal);
        Assert.Contains("background-color:", htmlReducedTransparency, StringComparison.Ordinal);
        Assert.Contains("Glass Body Text", htmlReducedTransparency, StringComparison.Ordinal);
        Assert.Contains("Glass Action", htmlReducedTransparency, StringComparison.Ordinal);

        // 3. RenderCapabilities.None degrades cleanly to opaque background colors without backdrop-filter or shimmer animation.
        _ = webHost.UpdateMediaPreferences(AccessibilityPreferences.Default);
        rootComp.Capabilities = RenderCapabilities.None;
        rootComp.Refresh();
        webHost.RenderFrame();
        string htmlDegraded = backend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", htmlDegraded, StringComparison.Ordinal);
        Assert.DoesNotContain("animation:ravia-shimmer", htmlDegraded, StringComparison.Ordinal);
        Assert.Contains("background-color:", htmlDegraded, StringComparison.Ordinal);
        Assert.Contains("Glass Body Text", htmlDegraded, StringComparison.Ordinal);
        Assert.Contains("Illuminated Copy", htmlDegraded, StringComparison.Ordinal);

        // 4. Steady-state 0 B GC through RaviaWebHost across all 5 components.
        rootComp.Capabilities = RenderCapabilities.AllGpu;
        for (int w = 0; w < 4; w++)
        {
            rootComp.Refresh();
            webHost.RenderFrame();
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            rootComp.Refresh();
            webHost.RenderFrame();
        });
    }

    // ───────────────────────────── Must-Fail #8 ─────────────────────────────
    [Fact]
    public async Task MustFail8_M4bGalleryLightLabPreview22ItemShell_ZeroVisualLinterIssuesOptInIsolationAndAotSelfCheck()
    {
        // 1. Verify opt-in isolation: neither Ravia nor Ravia.Controls references Ravia.Fx.
        AssemblyName[] raviaRefs = typeof(FrameArena).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(raviaRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));
        AssemblyName[] controlsRefs = typeof(Ravia.Controls.AdaptiveScaffold).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(controlsRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));

        // 2. Load compiled M4b assembly, run NativeAOT self-check, and lint /fx-gallery, /light-lab, preview, & 22-item shell.
        string? repoRoot = TryFindRepoRoot();
        Assert.NotNull(repoRoot);
        string debugDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "net11.0", "Ravia.Samples.M4b.dll");
        string releaseDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Release", "net11.0", "Ravia.Samples.M4b.dll");
        string? m4bDll = File.Exists(debugDll) && File.Exists(releaseDll)
            ? (File.GetLastWriteTimeUtc(debugDll) >= File.GetLastWriteTimeUtc(releaseDll) ? debugDll : releaseDll)
            : File.Exists(debugDll) ? debugDll : File.Exists(releaseDll) ? releaseDll : null;
        Assert.True(m4bDll is not null, $"Build samples/Ravia.Samples.M4b before running Must-Fail #8 (missing '{debugDll}').");

        Assembly m4bAsm = Assembly.LoadFrom(m4bDll);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M13FxAndLightGallerySelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var previewRoot = (RaviaComponent)previewsType
            .GetMethod("CreateM13FxAndLightGalleryPreview", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        using (RaviaTestHost<RaviaComponent> previewHost = RaviaTestHost.Create(previewRoot, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f }))
        {
            _ = previewHost.PumpAndSettle();
            await LintAcrossAsync(previewHost, "M13FxAndLightGalleryPreview", viewports, themes, allRules, settle: null);
        }

        Type lightLabType = m4bAsm.GetType("Ravia.Samples.M4b.M13LightLabPage", throwOnError: true)!;
        var lightLabRoot = (RaviaComponent)Activator.CreateInstance(lightLabType)!;
        using (RaviaTestHost<RaviaComponent> lightHost = RaviaTestHost.Create(lightLabRoot, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f }))
        {
            _ = lightHost.PumpAndSettle();
            await LintAcrossAsync(lightHost, "M13LightLabPage", viewports, themes, allRules, settle: null);
        }

        var shellRoot = (RaviaComponent)previewsType
            .GetMethod("CreateWiredShell", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        var shellController = (ShellNavigationController)shellRoot.GetType().GetProperty("Shell")!.GetValue(shellRoot)!;
        Assert.Equal(22, shellController.BranchCount);
        Assert.True(shellController.FindBranchIndex("fx-gallery") >= 0);
        int lightLabBranchIdx = shellController.FindBranchIndex("light-lab");
        Assert.True(lightLabBranchIdx >= 0);
        Assert.True(shellController.TrySelectBranchSync(lightLabBranchIdx));
        var localization = (ILocalization)m4bAsm
            .GetType("Ravia.Samples.M4b.DemoLocalization", throwOnError: true)!
            .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        object appInfo = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.AppInfoService", throwOnError: true)!)!;
        object auditTracker = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.ScopedAuditTracker", throwOnError: true)!)!;
        object showcaseStrings = Activator.CreateInstance(
            m4bAsm.GetType("Ravia.Samples.M4b.ShowcaseStrings", throwOnError: true)!,
            localization)!;
        Type scopedSessionInterface = m4bAsm.GetType("Ravia.Samples.M4b.IScopedSessionService", throwOnError: true)!;
        Type scopedSessionImpl = m4bAsm.GetType("Ravia.Samples.M4b.ScopedSessionService", throwOnError: true)!;
        var shellServices = new MapServiceProvider(new Dictionary<Type, object>
        {
            [m4bAsm.GetType("Ravia.Samples.M4b.IAppInfoService", throwOnError: true)!] = appInfo,
            [m4bAsm.GetType("Ravia.Samples.M4b.IScopedAuditTracker", throwOnError: true)!] = auditTracker,
            [m4bAsm.GetType("Ravia.Samples.M4b.ScopedAuditTracker", throwOnError: true)!] = auditTracker,
            [typeof(ILocalization)] = localization,
            [m4bAsm.GetType("Ravia.Samples.M4b.ShowcaseStrings", throwOnError: true)!] = showcaseStrings,
        });
        Func<RaviaServiceScopeHandle> scopeFactory = () =>
        {
            object session = Activator.CreateInstance(scopedSessionImpl, auditTracker)!;
            var scopedProvider = new MapServiceProvider(new Dictionary<Type, object>
            {
                [scopedSessionInterface] = session,
            }, shellServices);
            return RaviaServiceScopeHandle.From(
                new DisposableScope(scopedProvider, session as IDisposable),
                static s => s.Provider);
        };
        using (RaviaTestHost<RaviaComponent> shellHost = RaviaTestHost.Create(
            shellRoot,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                Services = shellServices,
                ServiceScopeFactory = scopeFactory,
                Localization = localization,
            }))
        {
            // Pre-existing M4bDemoShell branches (e.g. ControlsShowcaseView spinner/marquee) keep looping
            // animations active under ShellNavHost keep-alive; pump bounded frames like RaviaPreviewRunner.
            SettleOptions shellSettle = new() { MaxFrames = 10, ThrowOnTimeout = false };
            _ = shellHost.PumpAndSettle(shellSettle);
            await LintAcrossAsync(shellHost, "M4bDemoShell(22-item)", viewports, themes, allRules, shellSettle);
        }
    }

    private sealed class MapServiceProvider(Dictionary<Type, object> services, IServiceProvider? fallback = null) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? instance) ? instance : fallback?.GetService(serviceType);
    }

    private sealed class DisposableScope(IServiceProvider provider, IDisposable? inner) : IDisposable
    {
        public IServiceProvider Provider { get; } = provider;

        public void Dispose() => inner?.Dispose();
    }

    private static async Task LintAcrossAsync<TScene>(
        RaviaTestHost<TScene> host,
        string name,
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules,
        SettleOptions? settle)
        where TScene : RaviaComponent
    {
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await host.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.PumpAndSettle(settle);
                VisualLintReport report = host.RunVisualLint(rules);
                Assert.False(report.HasViolations, $"{name} failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    private static string? TryFindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }
}
