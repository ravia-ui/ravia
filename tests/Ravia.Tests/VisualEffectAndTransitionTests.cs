using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

public sealed class VisualEffectAndTransitionTests
{
    private sealed class CapturingNativeHostSurface : INativeHostSurface
    {
        public NativeHostPlacement LastPlacement { get; private set; }
        public int UpdateCount { get; private set; }

        public void OnPlacementUpdated(in NativeHostPlacement placement)
        {
            LastPlacement = placement;
            UpdateCount++;
        }
    }

    private sealed class MemoizedChildWithEffect : RaviaComponent
    {
        public int RenderCalls { get; private set; }
        public float Opacity { get; set; } = 0.5f;

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            Style s = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromHexRgba(0xFF00_00FFu),
            };
            var fx = new VisualEffect(10f, 5f, 1.25f, 1.25f, Opacity);
            b.AttachVisualEffect(ref s, in fx);
            _ = b.Box(in s, selfId.Value, 1u);
        }
    }

    private sealed class MemoParentComponent : RaviaComponent
    {
        public int Counter { get; set; }
        public MemoizedChildWithEffect? Child { get; private set; }

        public void Bump()
        {
            Counter++;
            StateHasChanged();
        }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // Emit an extra VisualEffect on frame 2+ before the memoized child so the child's VisualEffectIndex MUST rebase!
            for (int i = 0; i < Counter; i++)
            {
                Style prefixStyle = Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) };
                var prefixFx = new VisualEffect(i + 1f, 0f, 1f, 1f, 0.8f);
                b.AttachVisualEffect(ref prefixStyle, in prefixFx);
                _ = b.Box(in prefixStyle, selfId.Value, (uint)(10 + i));
            }

            if (!b.TryGetChild<MemoizedChildWithEffect>(selfId, 1u, 1u, out MemoizedChildWithEffect? child, out ComponentId childId))
            {
                child = new MemoizedChildWithEffect();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void StyleOverride_MotionFluentBuildersAndMaskedEquality_WorkCorrectly()
    {
        StyleOverride a = StyleOverride.None
            .WithOpacity(0.5f)
            .WithTranslate(12f, -8f)
            .WithScale(0.95f)
            .WithTransformOrigin(0f, 1f);

        StyleOverride b = StyleOverride.None
            .WithTransformOrigin(0f, 1f)
            .WithScaleX(0.95f)
            .WithScaleY(0.95f)
            .WithTranslateX(12f)
            .WithTranslateY(-8f)
            .WithOpacity(0.5f);

        Assert.True(a.HasVisualEffect);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // Masked equality ignores unmasked VisualEffect fields (default(VisualEffect) vs Identity drift).
        var rawA = new StyleOverride(Style.Default, StyleOverrideMask.Opacity, new VisualEffect(99f, 88f, 2f, 2f, 0.4f));
        var rawB = new StyleOverride(Style.Default, StyleOverrideMask.Opacity, VisualEffect.Identity with { Opacity = 0.4f });
        Assert.Equal(rawA, rawB);
        Assert.Equal(rawA.GetHashCode(), rawB.GetHashCode());

        // ApplyVisualEffectTo composes cleanly into an existing VisualEffect.
        VisualEffect fx = VisualEffect.Identity;
        a.ApplyVisualEffectTo(ref fx);
        Assert.Equal(0.5f, fx.Opacity);
        Assert.Equal(12f, fx.TranslateX);
        Assert.Equal(-8f, fx.TranslateY);
        Assert.Equal(0.95f, fx.ScaleX);
        Assert.Equal(0.95f, fx.ScaleY);
        Assert.Equal(0f, fx.OriginX);
        Assert.Equal(1f, fx.OriginY);

        // Merge preserves earlier fields and overrides masked ones.
        StyleOverride merged = StyleOverride.Merge(a, StyleOverride.None.WithOpacity(0.8f));
        VisualEffect fxMerged = VisualEffect.Identity;
        merged.ApplyVisualEffectTo(ref fxMerged);
        Assert.Equal(0.8f, fxMerged.Opacity);
        Assert.Equal(12f, fxMerged.TranslateX);

        // Verify masked inequality across every VisualEffect channel + VisualEffect/TransitionSpec value equality.
        Assert.NotEqual(StyleOverride.None.WithOpacity(0.5f), StyleOverride.None.WithOpacity(0.6f));
        Assert.NotEqual(StyleOverride.None.WithTranslateX(1f), StyleOverride.None.WithTranslateX(2f));
        Assert.NotEqual(StyleOverride.None.WithTranslateY(1f), StyleOverride.None.WithTranslateY(2f));
        Assert.NotEqual(StyleOverride.None.WithScaleX(1f), StyleOverride.None.WithScaleX(2f));
        Assert.NotEqual(StyleOverride.None.WithScaleY(1f), StyleOverride.None.WithScaleY(2f));
        Assert.NotEqual(StyleOverride.None.WithTransformOrigin(0f, 0f), StyleOverride.None.WithTransformOrigin(1f, 1f));

        VisualEffect nanFx = new(float.NaN, float.PositiveInfinity, -2f, float.NaN, 2f, float.NaN, float.NaN, float.NaN);
        VisualEffect clean = nanFx.Sanitize();
        Assert.Equal(0f, clean.TranslateX);
        Assert.Equal(0f, clean.TranslateY);
        Assert.Equal(-2f, clean.ScaleX);
        Assert.Equal(1f, clean.ScaleY);
        Assert.Equal(1f, clean.Opacity);
        Assert.Equal(0f, clean.RotationRadians);
        Assert.Equal(0.5f, clean.OriginX);
        Assert.Equal(0.5f, clean.OriginY);
        Assert.True(VisualEffect.Identity == new VisualEffect(0f, 0f, 1f, 1f, 1f));
        Assert.True(VisualEffect.Identity != clean);
        Assert.Equal(VisualEffect.Identity.GetHashCode(), new VisualEffect(0f, 0f, 1f, 1f, 1f).GetHashCode());

        var ts1 = new TransitionSpec(TransitionProperty.All, 0.2f, EasingCurve.EaseOut);
        var ts2 = new TransitionSpec(TransitionProperty.All, 0.2f, EasingCurve.EaseOut);
        var ts3 = new TransitionSpec(TransitionProperty.Colors, 0.15f, EasingCurve.Linear);
        Assert.True(ts1 == ts2);
        Assert.True(ts1 != ts3);
        Assert.Equal(ts1.GetHashCode(), ts2.GetHashCode());
        Assert.True(ts1.Equals((object)ts2));
    }

    [Fact]
    public void HitTester_TransformAwareChainOverlayAnchorAndResolveForNode_WorkCorrectly()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();

        // Build scene with translated clipped scroll container, visible translated overlay + anchor, and nested overlay.
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, 1u, 1u);

        Style scrollStyle = Style.Default with
        {
            Width = Dimension.Px(120f),
            Height = Dimension.Px(80f),
            BorderWidth = 2f,
            Overflow = OverflowMode.Scroll,
            OverflowY = OverflowAxis.Scroll,
        };
        b.AttachVisualEffect(ref scrollStyle, VisualEffect.Identity with { TranslateX = 40f, TranslateY = 30f });
        _ = b.OpenBox(in scrollStyle, 1u, 10u, InteractionFlags.Scrollable);
        uint anchorIdx = b.OpenBox(
            Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(30f) },
            1u,
            11u,
            InteractionFlags.Clickable);

        // Visible overlay anchored to anchorIdx and itself translated by (+20, +10).
        Style ovStyle = Style.Default with
        {
            Width = Dimension.Px(100f),
            Height = Dimension.Px(40f),
        };
        b.AttachVisualEffect(ref ovStyle, VisualEffect.Identity with { TranslateX = 20f, TranslateY = 10f });
        uint ovIdx = b.OpenOverlay(
            in ovStyle,
            OverlayPlacement.BottomStart,
            offsetPx: 10,
            dismissOnOutsideClick: true,
            trapFocus: false,
            occludesPointer: true,
            componentId: 1u,
            stableKey: 20u,
            interaction: InteractionFlags.Clickable | InteractionFlags.Scrollable,
            eventSlotId: 1);

        // Nested overlay inside the first overlay.
        Style nestedOvStyle = Style.Default with
        {
            Width = Dimension.Px(50f),
            Height = Dimension.Px(20f),
        };
        uint nestedOvIdx = b.OpenOverlay(
            in nestedOvStyle,
            OverlayPlacement.BottomStart,
            offsetPx: 6,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: 1u,
            stableKey: 21u,
            interaction: InteractionFlags.Clickable,
            eventSlotId: 2);
        b.CloseOverlay();

        b.CloseOverlay();
        b.CloseBox(); // anchorIdx
        b.CloseBox(); // scrollStyle
        b.CloseCol();

        ctx.ComputeLayout(arena);

        // HitTestChain hits translated scroll container at (60, 45) and misses untransformed (10, 10).
        Span<HitTestMatch> chain = stackalloc HitTestMatch[8];
        Assert.Equal(0, HitTester.HitTestChain(arena, 10f, 10f, InteractionFlags.Scrollable, chain));
        int count = HitTester.HitTestChain(arena, 60f, 45f, InteractionFlags.Scrollable, chain);
        Assert.Equal(1, count);
        Assert.Equal(10u, chain[0].StableKey);

        // Visible overlay is found by TryFindTopmostOverlay and IsOverlayVisible.
        Assert.True(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick, out HitTestMatch foundOv, requireEventSlot: true));
        Assert.Equal(ovIdx, foundOv.NodeIndex);
        Assert.True(HitTester.IsOverlayVisible(arena, ovIdx));

        // IsPointInsideOverlayOrAnchor checks transformed overlay, transformed anchor (42..102, 32..62), and nested overlay.
        LayoutBox ovBox = arena.ActiveLayoutBoxes[(int)ovIdx];
        LayoutBox nestedBox = arena.ActiveLayoutBoxes[(int)nestedOvIdx];
        Assert.True(HitTester.IsPointInsideOverlayOrAnchor(arena, ovIdx, ovBox.X + 20f + 10f, ovBox.Y + 10f + 10f));
        Assert.True(HitTester.IsPointInsideOverlayOrAnchor(arena, ovIdx, 60f, 45f));
        Assert.True(HitTester.IsPointInsideOverlayOrAnchor(arena, ovIdx, nestedBox.X + 10f, nestedBox.Y + 5f));
        Assert.False(HitTester.IsPointInsideOverlayOrAnchor(arena, ovIdx, 5f, 5f));

        // Transform2D.ResolveForNode computes the exact parent-chain transform for anchorIdx.
        uint[] parents = [ElementNode.NoneIndex, 0u, 1u, 2u, 3u];
        Transform2D resolved = Transform2D.ResolveForNode(arena.ActiveNodes, arena.ActiveLayoutBoxes, arena.ActiveVisualEffects, parents, anchorIdx);
        Assert.Equal(40f, resolved.TranslateX, 2);
        Assert.Equal(30f, resolved.TranslateY, 2);
    }

    [Fact]
    public void MemoizedSubtree_RebasesVisualEffectIndicesAcrossPingPongHalves()
    {
        var host = new ComponentHost();
        var parent = new MemoParentComponent();
        ComponentId rootId = host.MountRoot(parent);
        using var arena = new FrameArena();

        // Frame 1: child renders fresh with VisualEffectIndex == 1.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(300f, 200f, 1f);
        b1.AttachContext(default, host);
        host.RenderRoot(ref b1, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(1, parent.Child!.RenderCalls);
        Assert.Equal(1u, arena.VisualEffectCount);
        Assert.Equal(0.5f, arena.ActiveVisualEffects[0].Opacity);

        // Frame 2: parent adds 2 prefix VisualEffects and reuses memoized child -> child's VisualEffectIndex must rebase from 1 -> 3!
        parent.Bump();
        parent.Bump();
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(300f, 200f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(1, parent.Child.RenderCalls); // Memoized hit!
        Assert.Equal(1L, host.MemoizedSubtreeHitCount);
        Assert.Equal(3u, arena.VisualEffectCount);

        ElementNode rebasedChildNode = arena.ActiveNodes[^1];
        Assert.Equal(3u, rebasedChildNode.Style.VisualEffectIndex);
        VisualEffect rebasedFx = arena.ActiveVisualEffects[(int)(rebasedChildNode.Style.VisualEffectIndex - 1)];
        Assert.Equal(10f, rebasedFx.TranslateX);
        Assert.Equal(5f, rebasedFx.TranslateY);
        Assert.Equal(1.25f, rebasedFx.ScaleX);
        Assert.Equal(0.5f, rebasedFx.Opacity);
    }

    [Fact]
    public void TransformAwareConsumers_HitTesterNativeHostAndAccessibility_MatchVisualBoundsAndCullOpacityZero()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        var host = new ComponentHost();
        var nativeHosts = new NativeHostManager();
        host.AttachNativeHostManager(nativeHosts);
        var surface = new CapturingNativeHostSurface();

        // Build scene:
        // - Root (400x300)
        //   - Button A at (0,0, 100x40) translated by (+120, +60) -> visually at (120..220, 60..100)
        //   - NativeHost at (0,40, 100x50) inside a scaled+translated container
        //   - Opacity-0 container hosting an OverlayPortal (must be culled from HitTester, TryFindTopmostOverlay, Accessibility)
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        b.AttachContext(default, host);
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, 1u, 1u);

        Style btnStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
        b.AttachVisualEffect(ref btnStyle, VisualEffect.Identity with { TranslateX = 120f, TranslateY = 60f });
        uint btnIdx = b.OpenButton(in btnStyle, 1u, 10u, InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
        b.SetAccessibilityLabel(btnIdx, 1u, 10u, "Moved Button");
        b.CloseButton();

        // NativeHost translated by (+50, +30)
        Style hostWrapperStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };
        b.AttachVisualEffect(ref hostWrapperStyle, VisualEffect.Identity with { TranslateX = 50f, TranslateY = 30f });
        _ = b.OpenBox(in hostWrapperStyle, 1u, 20u);
        _ = b.OpenNativeHost(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) }, surface, 1u, 21u);
        b.CloseNativeHost();
        b.CloseBox();

        // Opacity-0 parent wrapping an OverlayPortal with FocusTrap & DismissOnOutsideClick
        Style hiddenWrap = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
        b.AttachVisualEffect(ref hiddenWrap, VisualEffect.Identity with { Opacity = 0f });
        _ = b.OpenBox(in hiddenWrap, 1u, 30u);
        Style ovStyle = Style.Default with
        {
            Width = Dimension.Px(200f),
            Height = Dimension.Px(100f),
            Flags = StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer | StyleFlags.OverlayFocusTrap | StyleFlags.OverlayDismissOnOutsideClick,
        };
        uint ovIdx = b.OpenBox(in ovStyle, 1u, 31u, InteractionFlags.Clickable, eventSlotId: 2);
        _ = b.OpenButton(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(30f) }, 1u, 32u, InteractionFlags.Clickable, eventSlotId: 3);
        b.CloseButton();
        b.CloseBox();
        b.CloseBox();

        b.CloseCol();

        ctx.ComputeLayout(arena);

        // HitTester must miss old untransformed position (50, 20) and hit translated position (160, 80).
        Assert.False(HitTester.HitTest(arena, 50f, 20f, InteractionFlags.Clickable).Found);
        HitTestMatch hit = HitTester.HitTest(arena, 160f, 80f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(10u, hit.StableKey);

        // OverlayPortal inside opacity-0 ancestor must be culled from TryFindTopmostOverlay, IsOverlayVisible, and IsPointInsideOverlayOrAnchor.
        Assert.False(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal, out _));
        Assert.False(HitTester.IsOverlayVisible(arena, ovIdx));
        LayoutBox hiddenOvBox = arena.ActiveLayoutBoxes[(int)ovIdx];
        Assert.False(HitTester.IsPointInsideOverlayOrAnchor(arena, ovIdx, hiddenOvBox.X + 10f, hiddenOvBox.Y + 10f));

        // NativeHostManager must project underlay bounds by (+50, +30) from (0,40) -> (50, 70).
        Assert.True(host.SyncNativeHosts(arena, hostVisible: true));
        Assert.True(surface.LastPlacement.IsVisible);
        Assert.Equal(50f, surface.LastPlacement.X, 1);
        Assert.Equal(70f, surface.LastPlacement.Y, 1);

        // AccessibilityTreeBuilder must report translated bounds (120, 60, 100, 40) and omit culled overlay focus trap.
        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, default);
        AccessibilityNode? btnNode = null;
        for (int i = 0; i < tree.Nodes.Length; i++)
        {
            if (tree.Nodes[i].StableKey == 10u)
            {
                btnNode = tree.Nodes[i];
            }

            Assert.NotEqual(32u, tree.Nodes[i].StableKey);
        }

        Assert.NotNull(btnNode);
        Assert.Equal(120f, btnNode!.Value.Bounds.X, 1);
        Assert.Equal(60f, btnNode.Value.Bounds.Y, 1);
        Assert.Equal(100f, btnNode.Value.Bounds.Width, 1);
        Assert.Equal(40f, btnNode.Value.Bounds.Height, 1);

        // Now hide NativeHost via opacity-0 ancestor -> NativeHostManager must report IsVisible == false.
        FrameBuilder bHidden = arena.BeginFrame(400f, 300f, 1f);
        bHidden.AttachContext(default, host);
        Style rootZero = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
        bHidden.AttachVisualEffect(ref rootZero, VisualEffect.Identity with { Opacity = 0f });
        _ = bHidden.OpenCol(in rootZero, 1u, 1u);
        _ = bHidden.OpenNativeHost(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) }, surface, 1u, 21u);
        bHidden.CloseNativeHost();
        bHidden.CloseCol();

        ctx.ComputeLayout(arena);
        Assert.False(host.SyncNativeHosts(arena, hostVisible: true));
        Assert.False(surface.LastPlacement.IsVisible);
    }

    [Fact]
    public void NativeLayoutCache_ZeroTaffyRelayoutsAcross60MotionFrames_AndHeadlessGpuPixelsMatch()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(100, 100);
        ThemePalette dark = ThemePalettes.Dark;

        // 60 frames animating Translate, Scale, Opacity, Rotation, Background, Shadow, and BorderRadius:
        // LayoutSolveCount MUST stay exactly 1!
        for (int frame = 0; frame < 60; frame++)
        {
            float t = frame / 59f;
            FrameBuilder b = arena.BeginFrame(100f, 100f, 1f);
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) });
            Style quadStyle = Style.Default with
            {
                Width = Dimension.Px(20f),
                Height = Dimension.Px(20f),
                Background = ColorToken.FromHexRgba(0xFF00_00FFu),
                BorderRadius = Corners.All(t * 8f),
                ShadowBlur = 2f + (t * 6f),
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };
            var fx = new VisualEffect(
                translateX: 40f * t,
                translateY: 30f * t,
                scaleX: 1f + (0.25f * t),
                scaleY: 1f + (0.25f * t),
                opacity: 0.5f + (0.5f * t),
                rotationRadians: t * MathF.PI);
            b.AttachVisualEffect(ref quadStyle, in fx);
            _ = b.Box(in quadStyle);
            b.CloseCol();

            _ = headless.RenderFrame(ctx, arena, in dark);
        }

        Assert.Equal(1UL, ctx.LayoutSolveCount);

        // Real layout width change MUST invalidate cache and increment LayoutSolveCount to 2.
        FrameBuilder b2 = arena.BeginFrame(100f, 100f, 1f);
        _ = b2.OpenCol(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) });
        Style shiftedStyle = Style.Default with
        {
            Width = Dimension.Px(24f),
            Height = Dimension.Px(20f),
            Background = ColorToken.FromHexRgba(0xFF00_00FFu),
        };
        b2.AttachVisualEffect(ref shiftedStyle, VisualEffect.Identity with { TranslateX = 50f, TranslateY = 50f });
        _ = b2.Box(in shiftedStyle);
        b2.CloseCol();

        byte[] rgba = new byte[100 * 100 * 4];
        _ = headless.RenderFrame(ctx, arena, in dark, rgba);
        Assert.Equal(2UL, ctx.LayoutSolveCount);

        // Verify translated red quad pixel at (60, 60) is red and origin (10, 10) is transparent.
        int hitIdx = ((60 * 100) + 60) * 4;
        int missIdx = ((10 * 100) + 10) * 4;
        Assert.True(rgba[hitIdx] > 240 && rgba[hitIdx + 3] > 240, $"Expected red pixel at (60,60), got [{rgba[hitIdx]},{rgba[hitIdx + 1]},{rgba[hitIdx + 2]},{rgba[hitIdx + 3]}]");
        Assert.Equal(0, rgba[missIdx + 3]);
    }

    [Fact]
    public void RotatedGeometry_HitTesterAccessibilityAndNativeHost_RespectRotationAndZeroGc()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        var host = new ComponentHost();
        var nativeHosts = new NativeHostManager();
        host.AttachNativeHostManager(nativeHosts);
        var surface = new CapturingNativeHostSurface();

        // 1. Transform2D direct affine checks: 90°, 180°, inverse round-trip, and singular matrix.
        var box100x20 = new LayoutBox(50f, 90f, 100f, 20f, 100f, 20f);
        Transform2D rot90 = Transform2D.Identity.Compose(
            VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f },
            in box100x20);
        Assert.False(rot90.IsAxisAligned);
        Assert.False(rot90.IsGeometricIdentity);
        Assert.Equal(1f, rot90.ScaleX, 3);
        Assert.Equal(1f, rot90.ScaleY, 3);
        Assert.Equal(MathF.PI * 0.5f, rot90.RotationRadians, 3);
        Assert.True(rot90.TryInverseTransformPoint(100f, 60f, out float localX, out float localY));
        Assert.Equal(60f, localX, 2);
        Assert.Equal(100f, localY, 2);

        Transform2D rot180 = Transform2D.Identity.Compose(
            VisualEffect.Identity with { RotationRadians = MathF.PI },
            in box100x20);
        Assert.False(rot180.IsAxisAligned);
        Assert.Equal(MathF.PI, MathF.Abs(rot180.RotationRadians), 2);

        var singular = new Transform2D(0f, 0f, 0f, 0f, 10f, 20f, 1f);
        Assert.False(singular.TryInverseTransformPoint(10f, 20f, out _, out _));
        var singularRot = new Transform2D(1f, 1f, 1f, 1f, 0f, 0f, 1f);
        Assert.False(singularRot.TryInverseTransformPoint(5f, 5f, out _, out _));

        // 2. Scene with:
        //    - Button A (100x20 at 50,90; center 100,100) rotated 90° -> covers [90..110] x [50..150]
        //    - Button B (40x40 at 200,80; center 220,100) rotated 45° -> diamond; AABB corner (200,80) must MISS
        //    - Container (200x200 at 0,0; center 100,100) rotated 90° wrapping a 40x20 NativeHost at (10,90)
        //      (local center (30,100) rotates 90° CW around (100,100) -> screen center (100,30) -> unrotated box [80..120] x [20..40])
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        b.AttachContext(default, host);
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, 1u, 1u);

        Style btnAStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(90f, float.NaN, float.NaN, 50f),
            Width = Dimension.Px(100f),
            Height = Dimension.Px(20f),
        };
        b.AttachVisualEffect(ref btnAStyle, VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f });
        uint btnAIdx = b.OpenButton(in btnAStyle, 1u, 101u, InteractionFlags.Clickable, eventSlotId: 1);
        b.SetAccessibilityLabel(btnAIdx, 1u, 101u, "Rotated Bar");
        b.CloseButton();

        Style btnBStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(80f, float.NaN, float.NaN, 200f),
            Width = Dimension.Px(40f),
            Height = Dimension.Px(40f),
        };
        b.AttachVisualEffect(ref btnBStyle, VisualEffect.Identity with { RotationRadians = MathF.PI * 0.25f });
        _ = b.OpenButton(in btnBStyle, 1u, 102u, InteractionFlags.Clickable, eventSlotId: 2);
        b.CloseButton();

        Style rotParentStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Width = Dimension.Px(200f),
            Height = Dimension.Px(200f),
        };
        b.AttachVisualEffect(ref rotParentStyle, VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f });
        _ = b.OpenBox(in rotParentStyle, 1u, 103u);
        Style nhStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(90f, float.NaN, float.NaN, 10f),
            Width = Dimension.Px(40f),
            Height = Dimension.Px(20f),
        };
        uint nhIdx = b.OpenNativeHost(in nhStyle, surface, 1u, 104u, InteractionFlags.Clickable, eventSlotId: 3);
        b.SetAccessibilityLabel(nhIdx, 1u, 104u, "Rotated NativeHost");
        b.CloseNativeHost();
        b.CloseBox();

        b.CloseCol();
        ctx.ComputeLayout(arena);

        // Button A (90° rotated 100x20 bar): (100, 60) hits; unrotated-only (60, 100) misses.
        HitTestMatch hitA = HitTester.HitTest(arena, 100f, 60f, InteractionFlags.Clickable);
        Assert.True(hitA.Found);
        Assert.Equal(101u, hitA.StableKey);
        Assert.False(HitTester.HitTest(arena, 60f, 100f, InteractionFlags.Clickable).Found);

        // HitTestChain matches inverse-rotated geometry too.
        Span<HitTestMatch> chain = stackalloc HitTestMatch[4];
        Assert.Equal(1, HitTester.HitTestChain(arena, 100f, 60f, InteractionFlags.Clickable, chain));
        Assert.Equal(101u, chain[0].StableKey);
        Assert.Equal(0, HitTester.HitTestChain(arena, 60f, 100f, InteractionFlags.Clickable, chain));

        // Button B (45° rotated 40x40 square): center (220, 100) hits; AABB corner (195, 75) misses.
        HitTestMatch hitB = HitTester.HitTest(arena, 220f, 100f, InteractionFlags.Clickable);
        Assert.True(hitB.Found);
        Assert.Equal(102u, hitB.StableKey);
        Assert.False(HitTester.HitTest(arena, 195f, 75f, InteractionFlags.Clickable).Found);

        // NativeHost under 90° rotated ancestor stays unrotated 40x20 at [80..120, 20..40]:
        // HitTester must hit (85, 30) (inside 40x20, outside 20x40) and miss (100, 12) (outside 40x20, inside 20x40).
        HitTestMatch hitNh = HitTester.HitTest(arena, 85f, 30f, InteractionFlags.Clickable);
        Assert.True(hitNh.Found);
        Assert.Equal(104u, hitNh.StableKey);
        Assert.False(HitTester.HitTest(arena, 100f, 12f, InteractionFlags.Clickable).Found);

        // AccessibilityTreeBuilder reports exact rotated 4-corner AABB for Button A (90, 50, 20, 100)
        // and unrotated centered box (80, 20, 40, 20) for NativeHost matching NativeHostManager.
        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, default);
        AccessibilityNode? a11yA = null;
        AccessibilityNode? a11yNh = null;
        for (int i = 0; i < tree.Nodes.Length; i++)
        {
            if (tree.Nodes[i].StableKey == 101u)
            {
                a11yA = tree.Nodes[i];
            }
            else if (tree.Nodes[i].StableKey == 104u)
            {
                a11yNh = tree.Nodes[i];
            }
        }

        Assert.NotNull(a11yA);
        Assert.Equal(90f, a11yA!.Value.Bounds.X, 1);
        Assert.Equal(50f, a11yA.Value.Bounds.Y, 1);
        Assert.Equal(20f, a11yA.Value.Bounds.Width, 1);
        Assert.Equal(100f, a11yA.Value.Bounds.Height, 1);

        Assert.NotNull(a11yNh);
        Assert.Equal(80f, a11yNh!.Value.Bounds.X, 1);
        Assert.Equal(20f, a11yNh.Value.Bounds.Y, 1);
        Assert.Equal(40f, a11yNh.Value.Bounds.Width, 1);
        Assert.Equal(20f, a11yNh.Value.Bounds.Height, 1);

        // NativeHost under 90° rotated ancestor moves to rotated center (100, 30) with unrotated 40x20 size -> (80, 20, 40, 20).
        Assert.True(host.SyncNativeHosts(arena, hostVisible: true));
        Assert.True(surface.LastPlacement.IsVisible);
        Assert.Equal(80f, surface.LastPlacement.X, 1);
        Assert.Equal(20f, surface.LastPlacement.Y, 1);
        Assert.Equal(40f, surface.LastPlacement.Width, 1);
        Assert.Equal(20f, surface.LastPlacement.Height, 1);

        // Steady-state rotated hit-testing must allocate 0 bytes on the GC heap.
        _ = HitTester.HitTest(arena, 100f, 60f, InteractionFlags.Clickable);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = HitTester.HitTest(arena, 100f, 60f, InteractionFlags.Clickable);
            _ = HitTester.HitTest(arena, 60f, 100f, InteractionFlags.Clickable);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }
}
