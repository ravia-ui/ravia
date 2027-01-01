using Ravia.Bridge;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6c1aVisualPolishTestsSupport;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c1aVisualPolishTests
{
    // -------------------------------------------------------------------------
    // Must-Fail #3: BackdropFilter live blur, saturate-0 / 1.5x, O(1) reduced-transparency fallback & Diagnostics patch
    // -------------------------------------------------------------------------

    [Fact]
    public void MustFail3_BackdropFilter_Blur_Saturate_ReducedTransparency_O1ThemeSwap_And_DiagnosticsParser()
    {
        const uint W = 160;
        const uint H = 120;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[renderer.RequiredBufferLength];
        InteractionSnapshot interaction = default;

        void RenderGlassFrame(
            float blurPx,
            float saturation,
            in AccessibilityPreferences prefs,
            in ThemePalette palette)
        {
            arena.SetAccessibilityPreferences(in prefs);
            FrameBuilder b = arena.BeginFrame(W, H, 1f, in interaction);

            Style root = Style.Default with
            {
                Width = Dimension.Px(W),
                Height = Dimension.Px(H),
                Direction = FlexDirection.Row,
            };
            _ = b.OpenRow(in root, 1u, 1u);
            // Left half: pure red (#FF0000); Right half: pure blue (#0000FF) — seam at x = 80.
            _ = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(H), Background = ColorToken.FromRgba(255, 0, 0, 255) }, 1u, 2u);
            _ = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(H), Background = ColorToken.FromRgba(0, 0, 255, 255) }, 1u, 3u);

            // Centered frosted glass overlay spanning the seam x=[40..120], y=[24..96].
            Style glass = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(24f, float.NaN, float.NaN, 40f),
                Width = Dimension.Px(80f),
                Height = Dimension.Px(72f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromRgba(255, 255, 255, 40),
            };
            uint glassNode = b.Box(in glass, 1u, 4u);
            NodeEffectPatch patch = new(
                NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackColor,
                backdropBlurPx: blurPx,
                backdropSaturation: saturation,
                backdropFallbackColor: ColorToken.FromTheme(ThemeColorId.Surface));
            b.ApplyNodeEffectPatch(glassNode, in patch);
            b.CloseRow();

            _ = renderer.RenderFrame(ctx, arena, in palette, rgba);
        }

        // (a) Live BackdropFilter blur + saturate-150: interior seam blends red + blue; exterior stays sharp pure red/blue.
        ThemePalette dark = ThemePalettes.Dark;
        ThemePalette light = ThemePalettes.Light;
        AccessibilityPreferences normal = AccessibilityPreferences.Default;
        RenderGlassFrame(24f, 1.5f, in normal, in dark);
        var extLeft = SamplePixel(rgba, W, 10, 60);
        var extRight = SamplePixel(rgba, W, 150, 60);
        var seamMid = SamplePixel(rgba, W, 80, 60);
        Assert.True(extLeft.R > 245 && extLeft.B < 10, $"Expected sharp red exterior, got {extLeft}");
        Assert.True(extRight.B > 245 && extRight.R < 10, $"Expected sharp blue exterior, got {extRight}");
        Assert.True(seamMid.R > 40 && seamMid.B > 40, $"Expected blurred red+blue blend at seam, got {seamMid}");

        // (b) backdrop-saturate-0 produces grayscale inside the glass region (R ≈ G ≈ B).
        RenderGlassFrame(16f, 0f, in normal, in dark);
        var graySample = SamplePixel(rgba, W, 62, 60);
        Assert.True(Math.Abs(graySample.R - graySample.G) <= 3 && Math.Abs(graySample.G - graySample.B) <= 3,
            $"Expected grayscale pixel for backdrop-saturate-0, got {graySample}");

        // (c) PrefersReducedTransparency skips blur and uses O(1) theme-tagged fallback fill that updates via SetThemeAndRedraw!
        var reducedTransparency = new AccessibilityPreferences(prefersReducedTransparency: true);
        RenderGlassFrame(24f, 1.5f, in reducedTransparency, in dark);
        var darkFallback = SamplePixel(rgba, W, 80, 60);
        _ = renderer.SetThemeAndRedraw(in light, rgba);
        var lightFallback = SamplePixel(rgba, W, 80, 60);
        Assert.True(lightFallback.R > darkFallback.R + 100 && lightFallback.G > darkFallback.G + 100,
            $"Expected O(1) theme swap to update reduced-transparency fallback fill (dark={darkFallback}, light={lightFallback})");

        // (d) PrefersHighContrast also degrades glass cleanly.
        var highContrast = new AccessibilityPreferences(prefersHighContrast: true);
        RenderGlassFrame(24f, 1.5f, in highContrast, in dark);
        var hcFallback = SamplePixel(rgba, W, 80, 60);
        Assert.Equal(darkFallback, hcFallback);

        // (e) Diagnostics TailwindStylePatchParser parses live M6c.1a tokens and rejects invalid tokens.
        Assert.True(TailwindStylePatchParser.TryParseClasses("blur-3xl backdrop-blur-[24px] backdrop-saturate-150 ring-2 ring-accent", out StyleOverride parsed, out string? err), err);
        Assert.Equal(64f, parsed.Effects.ForegroundBlurPx);
        Assert.Equal(24f, parsed.Effects.BackdropBlurPx);
        Assert.Equal(1.5f, parsed.Effects.BackdropSaturation);
        Assert.Equal(2f, parsed.Effects.RingShadow.SpreadPx);

        Assert.True(TailwindStylePatchParser.TryParseClasses("blur-none backdrop-blur-none ring-0", out StyleOverride cleared, out err), err);
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0);
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0);
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.RingShadow) != 0);

        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-saturate-0", out StyleOverride desat, out err), err);
        Assert.Equal(0f, desat.Effects.BackdropSaturation);

        Assert.False(TailwindStylePatchParser.TryParseClasses("blur-[bad]", out StyleOverride _, out string? badErr));
        Assert.NotNull(badErr);
        Assert.False(TailwindStylePatchParser.TryParseClasses("backdrop-saturate-[bad]", out StyleOverride _, out badErr));
        Assert.NotNull(badErr);
    }

    [Fact]
    public void M6c1a_ValueTypes_Equality_ReducedMotionPool_And_DiagnosticsPresets_Coverage()
    {
        // HeroKey equality, hashing, prefix+id, non-ASCII, raw uint, None.
        HeroKey k1 = HeroKey.From("card-42");
        HeroKey k2 = HeroKey.From("card-42".AsSpan());
        HeroKey k3 = HeroKey.From("card-99");
        HeroKey kPrefix = HeroKey.From("item-", 42L);
        HeroKey kPrefix2 = HeroKey.From("item-", 43L);
        HeroKey kUnicode = HeroKey.From("café-🚀".AsSpan());
        HeroKey kRaw = HeroKey.From(0x1234_5678u);
        Assert.True(k1.IsValid);
        Assert.True(kPrefix.IsValid && kPrefix != kPrefix2);
        Assert.True(kUnicode.IsValid);
        Assert.Equal(0x1234_5678u, kRaw.Value);
        Assert.False(HeroKey.None.IsValid);
        Assert.Equal(HeroKey.None, HeroKey.From(string.Empty));
        Assert.Equal(HeroKey.None, HeroKey.From((string?)null));
        Assert.True(k1 == k2);
        Assert.True(k1 != k3);
        Assert.True(k1.Equals((object)k2));
        Assert.False(k1.Equals("not-a-key"));
        Assert.Equal(k1.GetHashCode(), k2.GetHashCode());

        // NodeEffectExt / ExtraShadow / ShadowLayer / NodeEffectPatch equality & merge coverage.
        var es1 = new ExtraShadow(1f, 2f, 8f, 1f, ColorToken.FromRgba(10, 20, 30, 128));
        var es2 = new ShadowLayer(1f, 2f, 8f, 1f, ColorToken.FromRgba(10, 20, 30, 128)).ToExtraShadow();
        var es3 = new ExtraShadow(0f, 4f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 64));
        Assert.True(es1.Color.IsVisible);
        Assert.False(default(ExtraShadow).Color.IsVisible);
        Assert.True(es1.Equals(es2));
        Assert.False(es1.Equals(es3));
        Assert.True(es1.Equals((object)es2));
        Assert.False(es1.Equals("other"));
        Assert.Equal(es1.GetHashCode(), es2.GetHashCode());

        var sl1 = new ShadowLayer(1f, 2f, 8f, 1f, ColorToken.FromRgba(10, 20, 30, 128));
        var sl2 = new ShadowLayer(1f, 2f, 8f, 1f, ColorToken.FromRgba(10, 20, 30, 128));
        Assert.True(sl1.Equals(sl2));
        Assert.True(sl1.Equals((object)sl2));
        Assert.Equal(sl1.GetHashCode(), sl2.GetHashCode());

        var fx1 = NodeEffectExt.Default with { BackdropBlurPx = 12f, BackdropSaturation = 1.5f, Flags = NodeEffectFlags.BackdropActive | NodeEffectFlags.HasBackdropSaturation };
        var fx2 = fx1;
        Assert.False(fx1.IsEmpty);
        Assert.True(NodeEffectExt.Default.IsEmpty);
        Assert.True(fx1.Equals(fx2));
        Assert.False(fx1.Equals(NodeEffectExt.Default));
        Assert.True(fx1.Equals((object)fx2));
        Assert.False(fx1.Equals("other"));
        Assert.Equal(fx1.GetHashCode(), fx2.GetHashCode());

        // NodeEffectPatch.Merge covering all masks: backdrop, saturation, fallback, foreground, clear, extra shadows, ring.
        var pBase = new NodeEffectPatch(
            NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackColor |
            NodeEffectPatchMask.BackdropFallbackSolid | NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.ExtraShadows | NodeEffectPatchMask.RingShadow,
            backdropBlurPx: 12f,
            backdropSaturation: 1.5f,
            backdropFallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
            backdropFallbackSolid: true,
            foregroundBlurPx: 8f,
            extraShadowCount: 1,
            extraShadow0: es1,
            ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
        var pClearAll = new NodeEffectPatch(
            NodeEffectPatchMask.ClearBackdrop | NodeEffectPatchMask.ClearForegroundBlur | NodeEffectPatchMask.ClearExtraShadows | NodeEffectPatchMask.RingShadow);
        NodeEffectPatch mergedClear = NodeEffectPatch.Merge(in pBase, in pClearAll);
        Assert.True((mergedClear.Mask & NodeEffectPatchMask.ClearBackdrop) != 0);
        Assert.True((mergedClear.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0);
        Assert.True((mergedClear.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);
        NodeEffectPatch mergedBack = NodeEffectPatch.Merge(in mergedClear, in pBase);
        Assert.Equal(12f, mergedBack.BackdropBlurPx);
        Assert.Equal(8f, mergedBack.ForegroundBlurPx);
        Assert.Equal(1, mergedBack.ExtraShadowCount);

        // Apply, overwrite, update, and clear patches sequentially on the SAME node in FrameArena (FrameBuilderState.M6c + FrameArena.M6c).
        using (var patchArena = new FrameArena())
        {
            InteractionSnapshot snap = default;
            FrameBuilder pb = patchArena.BeginFrame(200f, 200f, 1f, in snap);
            uint n = pb.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) }, 1u, 1u);
            pb.ApplyNodeEffectPatch(n, in pBase);
            Assert.True(patchArena.TryGetNodeEffect(n, out NodeEffectExt attached));
            Assert.Equal(12f, attached.BackdropBlurPx);
            Assert.True((attached.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);
            Assert.Equal((byte)2, attached.ExtraShadowCount); // 1 extra shadow + 1 ring shadow

            // Clear backdrop + foreground + extra shadows on existing node effect -> detaches NodeEffectExt completely!
            pb.ApplyNodeEffectPatch(n, in pClearAll);
            Assert.False(patchArena.TryGetNodeEffect(n, out _));

            // Direct AttachNodeEffect + ApplyStyleOverrideEffects + ring update preserving existing shadows.
            pb.AttachNodeEffect(n, in fx1, [es1]);
            Assert.True(patchArena.TryGetNodeEffect(n, out NodeEffectExt directFx));
            Assert.Equal((byte)1, directFx.ExtraShadowCount);
            NodeEffectPatch ringUpdate = new(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
            pb.ApplyNodeEffectPatch(n, in ringUpdate);
            Assert.True(patchArena.TryGetNodeEffect(n, out NodeEffectExt afterRing));
            Assert.Equal((byte)2, afterRing.ExtraShadowCount);

            StyleOverride fxOverride = StyleOverride.Empty.WithBlur(10f);
            pb.ApplyStyleOverrideEffects(n, in fxOverride);
            Assert.True(patchArena.TryGetNodeEffect(n, out NodeEffectExt afterOverride));
            Assert.Equal(10f, afterOverride.ForegroundBlurPx);

            // Display feature set + clear cycle.
            patchArena.SetDisplayFeature(true, new DisplayFeatureRect(400f, 0f, 20f, 700f, DisplayFeatureKind.Hinge));
            Assert.True(patchArena.HasDisplayFeature);
            patchArena.SetDisplayFeature(false, default);
            Assert.False(patchArena.HasDisplayFeature);

            // Out-of-bounds TryGetNodeEffect returns false cleanly.
            Assert.False(patchArena.TryGetNodeEffect(999u, out _));
            Assert.True(patchArena.ActiveExtraShadows.Length >= 2);
        }

        // Diagnostics live StyleOverride with HasEffects overrides compiled ApplyNodeEffectPatch.
        using (var diagArena = new FrameArena())
        {
            var diagHost = new ComponentHost();
            var diagRoot = new PlainNoA11yConsumerRoot();
            ComponentId rootId = diagHost.MountRoot(diagRoot);
            diagHost.SetDiagnosticsStyleOverride(rootId, 1u, StyleOverride.Empty.WithBlur(20f));
            InteractionSnapshot snap = default;
            diagHost.BeginRenderFrame();
            FrameBuilder db = diagArena.BeginFrame(200f, 200f, 1f, in snap, diagHost);
            uint dn = db.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) }, rootId.Value, 1u);
            NodeEffectPatch compiled = new(NodeEffectPatchMask.ForegroundBlur, foregroundBlurPx: 4f);
            db.ApplyNodeEffectPatch(dn, in compiled);
            Assert.True(diagArena.TryGetNodeEffect(dn, out NodeEffectExt overridden));
            Assert.Equal(20f, overridden.ForegroundBlurPx);
        }

        // AccessibilityPreferences clamping, equality & FramePacketFlags packing.
        var p1 = new AccessibilityPreferences(true, true, true, true, SystemColorScheme.Light, 99f);
        var p2 = new AccessibilityPreferences(true, true, true, true, SystemColorScheme.Light, 4f);
        var pNaN = new AccessibilityPreferences(osTextScale: float.NaN);
        var pLow = new AccessibilityPreferences(osTextScale: 0.1f);
        Assert.Equal(4f, p1.OsTextScale);
        Assert.Equal(1f, pNaN.OsTextScale);
        Assert.Equal(0.5f, pLow.OsTextScale);
        Assert.True(p1 == p2);
        Assert.True(p1 != pNaN);
        Assert.True(p1.Equals((object)p2));
        Assert.False(p1.Equals("other"));
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());
        Assert.Equal(
            FramePacketFlags.ReducedTransparency | FramePacketFlags.HighContrast | FramePacketFlags.ReducedMotion,
            p1.ToFramePacketFlags());

        // StyleOverride WithShadows 2/3/4, AddShadow up to 4 layers & 5th ignored, WithBackdropFallbackColor(forceSolid: true).
        StyleOverride four = StyleOverride.Empty
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: true)
            .AddShadow(new ShadowLayer(0f, 1f, 2f, 0f, ColorToken.FromRgba(0, 0, 0, 50)))
            .AddShadow(new ShadowLayer(0f, 2f, 4f, 0f, ColorToken.FromRgba(0, 0, 0, 40)))
            .AddShadow(new ShadowLayer(0f, 4f, 8f, 0f, ColorToken.FromRgba(0, 0, 0, 30)))
            .AddShadow(new ShadowLayer(0f, 8f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 20)))
            .AddShadow(new ShadowLayer(0f, 16f, 32f, 0f, ColorToken.FromRgba(0, 0, 0, 10)));
        Assert.Equal(3, four.Effects.ExtraShadowCount);
        Assert.True((four.Effects.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0);
        StyleOverride withSingle = StyleOverride.Empty.WithShadows(new ShadowLayer(0f, 1f, 2f, 0f, ColorToken.FromRgba(0, 0, 0, 50)));
        Assert.True((withSingle.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);
        StyleOverride withTwo = StyleOverride.Empty.WithShadows(sl1, shadow2: sl2);
        Assert.Equal(1, withTwo.Effects.ExtraShadowCount);
        StyleOverride withThree = StyleOverride.Empty.WithShadows(sl1, shadow3: sl2);
        Assert.Equal(1, withThree.Effects.ExtraShadowCount);

        // Diagnostics TailwindStylePatchParser all preset blur/backdrop/saturate/ring tokens.
        string[] tokens =
        [
            "blur-xs blur-sm blur blur-md blur-lg blur-xl blur-2xl blur-3xl blur-[10px] blur-[0px]",
            "backdrop-blur-xs backdrop-blur-sm backdrop-blur backdrop-blur-md backdrop-blur-lg backdrop-blur-xl backdrop-blur-2xl backdrop-blur-3xl backdrop-blur-[12px] backdrop-blur-[0px]",
            "backdrop-saturate-50 backdrop-saturate-100 backdrop-saturate-125 backdrop-saturate-150 backdrop-saturate-200 backdrop-saturate-[1.25] backdrop-saturate-[150%]",
            "ring ring-1 ring-2 ring-4 ring-accent ring-0",
        ];
        foreach (string t in tokens)
        {
            Assert.True(TailwindStylePatchParser.TryParseClasses(t, out StyleOverride so, out string? err), err);
            Assert.True(so.HasEffects);
        }

        // AnimationPool ReducedMotion: decorative loops pause, non-decorative loops run, active springs/tweens settle immediately.
        var pool = new AnimationPool();
        var owner = new ComponentId(1, 1);
        SpringConfig snappy = SpringConfig.Snappy;
        EasingCurve linear = EasingCurve.Linear;
        float val = pool.UseSpring(owner, 1u, 100f, in snappy, out _);
        Assert.Equal(100f, val);
        _ = pool.UseSpring(owner, 1u, 200f, in snappy, out _);
        _ = pool.UseTween(owner, 4u, 0f, 0.3f, in linear, out _);
        _ = pool.UseTween(owner, 4u, 50f, 0.3f, in linear, out _);
        Assert.True(pool.HasActiveAnimations);
        _ = pool.UseLoop(owner, 2u, 0f, 1f, 1f, in linear, LoopMode.Repeat, isDecorative: true);
        _ = pool.UseLoop(owner, 3u, 0f, 1f, 1f, in linear, LoopMode.Repeat, isDecorative: false);
        _ = pool.UseLoopPhase(owner, 5u, 1f, LoopMode.Repeat, isDecorative: true);
        pool.SetReducedMotion(true);
        Assert.True(pool.ReducedMotion);
        Assert.Equal(200f, pool.UseSpring(owner, 1u, 200f, in snappy, out _));
        Assert.Equal(50f, pool.UseTween(owner, 4u, 50f, 0.3f, in linear, out _));
        Assert.True(pool.HasActiveAnimations); // Non-decorative loop still active!
        pool.SetReducedMotion(false);
        Assert.False(pool.ReducedMotion);
    }

    // -------------------------------------------------------------------------
    // Round 1 Review Regression Tests (Fluent Effects, ReducedMotion Springs,
    // Diagnostics Container Effects + Ring Slot Isolation, Backdrop Saturation Clear,
    // First Post-Frame-1 Theme Redraw, Foldable Resize Preservation, Hero Gen & Gradient)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Round1_Review_Regressions_All_Pass()
    {
        // 1. StyleOverride fluent builders preserve Effects across chaining (Carbon #1).
        StyleOverride chainedBlur = StyleOverride.Empty
            .WithBlur(64f)
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(16f))
            .WithOpacity(0.8f);
        Assert.True(chainedBlur.HasEffects);
        Assert.Equal(64f, chainedBlur.Effects.ForegroundBlurPx);

        var sl1 = new ShadowLayer(0f, 2f, 4f, 0f, ColorToken.FromRgba(0, 0, 0, 80));
        var sl2 = new ShadowLayer(0f, 8f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 50));
        StyleOverride chainedShadows = StyleOverride.Empty
            .WithShadows(sl1, sl2)
            .WithWidth(Dimension.Px(120f))
            .WithHeight(Dimension.Px(80f));
        Assert.True(chainedShadows.HasEffects);
        Assert.Equal(1, chainedShadows.Effects.ExtraShadowCount);

        // 2. AnimationPool.KickSpring & SetSpringVelocity snap immediately under ReducedMotion (Neon #3).
        var pool = new AnimationPool();
        var owner = new ComponentId(7, 1);
        SpringConfig snappy = SpringConfig.Snappy;
        pool.SetReducedMotion(true);
        _ = pool.UseSpring(owner, 1u, 10f, in snappy, out _);
        pool.SetSpringVelocity(owner, 1u, 500f);
        Assert.False(pool.HasActiveAnimations);
        pool.KickSpring(owner, 1u, 10f, 25f, 300f, in snappy);
        Assert.False(pool.HasActiveAnimations);
        Assert.Equal(25f, pool.UseSpring(owner, 1u, 25f, in snappy, out _));

        // 3. Diagnostics live effects on OpenRow/OpenCol/OpenButton + ring slot isolation + saturation clear (Carbon #4a/#4b/Med #2).
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var root = new PlainNoA11yConsumerRoot();
            ComponentId rootId = host.MountRoot(root);
            host.SetDiagnosticsStyleOverride(rootId, 11u, StyleOverride.Empty.WithBlur(14f));
            host.SetDiagnosticsStyleOverride(rootId, 12u, StyleOverride.Empty.WithBackdropBlur(12f).WithBackdropSaturation(1.25f));
            var ring4Diag = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, ColorToken.FromTheme(ThemeColorId.Danger)));
            host.SetDiagnosticsStyleOverride(rootId, 13u, StyleOverride.Empty.WithEffectPatch(in ring4Diag));

            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(300f, 200f, 1f, in snap, host);

            uint rowN = b.OpenRow(Style.Default, rootId.Value, 11u);
            uint colN = b.OpenCol(Style.Default, rootId.Value, 12u);
            uint btnN = b.OpenButton(Style.Default, rootId.Value, 13u);
            b.CloseButton();
            b.CloseCol();

            Assert.True(arena.TryGetNodeEffect(rowN, out NodeEffectExt rowFx));
            Assert.Equal(14f, rowFx.ForegroundBlurPx);
            Assert.True(arena.TryGetNodeEffect(colN, out NodeEffectExt colFx));
            Assert.Equal(12f, colFx.BackdropBlurPx);
            Assert.True(arena.TryGetNodeEffect(btnN, out NodeEffectExt btnFx));
            Assert.Equal(1, btnFx.ExtraShadowCount);
            Assert.Equal(4f, arena.ActiveExtraShadows[btnFx.ExtraShadowStart].SpreadPx);

            // Ring replacement + ClearExtraShadows preserving ring + ring-0 preserving ExtraShadows.
            uint boxN = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) }, rootId.Value, 14u);
            var twoShadows = new NodeEffectPatch(
                NodeEffectPatchMask.ExtraShadows,
                extraShadowCount: 2,
                extraShadow0: new ExtraShadow(0f, 4f, 8f, 0f, ColorToken.FromRgba(0, 0, 0, 90)),
                extraShadow1: new ExtraShadow(0f, 10f, 18f, 0f, ColorToken.FromRgba(0, 0, 0, 60)));
            b.ApplyNodeEffectPatch(boxN, in twoShadows);
            var ring2 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
            b.ApplyNodeEffectPatch(boxN, in ring2);
            var ring4 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, ColorToken.FromTheme(ThemeColorId.Danger)));
            b.ApplyNodeEffectPatch(boxN, in ring4);

            Assert.True(arena.TryGetNodeEffect(boxN, out NodeEffectExt afterRing4));
            Assert.Equal(3, afterRing4.ExtraShadowCount);
            Assert.Equal(4f, arena.ActiveExtraShadows[afterRing4.ExtraShadowStart + 2].SpreadPx);

            // ClearExtraShadows (shadow-none) preserves the ring slot!
            var clearShadows = new NodeEffectPatch(NodeEffectPatchMask.ClearExtraShadows);
            b.ApplyNodeEffectPatch(boxN, in clearShadows);
            Assert.True(arena.TryGetNodeEffect(boxN, out NodeEffectExt afterClearShadows));
            Assert.Equal(1, afterClearShadows.ExtraShadowCount);
            Assert.Equal(4f, arena.ActiveExtraShadows[afterClearShadows.ExtraShadowStart].SpreadPx);

            // Re-add ExtraShadow, then clear ring (ring-0) -> ExtraShadow preserved!
            b.ApplyNodeEffectPatch(boxN, in twoShadows);
            var ring0 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: default);
            b.ApplyNodeEffectPatch(boxN, in ring0);
            Assert.True(arena.TryGetNodeEffect(boxN, out NodeEffectExt afterRing0));
            Assert.Equal(2, afterRing0.ExtraShadowCount);

            // BackdropSaturation = 1.0f with BackdropBlurPx == 0 clears BackdropActive.
            uint satN = b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) }, rootId.Value, 15u);
            var sat0 = new NodeEffectPatch(NodeEffectPatchMask.BackdropSaturation, backdropSaturation: 0f);
            b.ApplyNodeEffectPatch(satN, in sat0);
            Assert.True(arena.TryGetNodeEffect(satN, out NodeEffectExt satActive));
            Assert.True((satActive.Flags & NodeEffectFlags.BackdropActive) != 0);
            var sat100 = new NodeEffectPatch(NodeEffectPatchMask.BackdropSaturation, backdropSaturation: 1f);
            b.ApplyNodeEffectPatch(satN, in sat100);
            if (arena.TryGetNodeEffect(satN, out NodeEffectExt satReset))
            {
                Assert.True((satReset.Flags & NodeEffectFlags.BackdropActive) == 0);
            }

            b.CloseRow();

            // Diagnostics TailwindStylePatchParser shadow-none sets ClearExtraShadows.
            Assert.True(TailwindStylePatchParser.TryParseClasses("shadow-none", out StyleOverride shadowNoneOverride, out string? err), err);
            Assert.True(shadowNoneOverride.HasEffects);
            Assert.True((shadowNoneOverride.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);
        }

        // 4. FrameLoopController first post-Frame-1 SystemColorScheme-only flip with InitialAccessibilityPreferences == null takes CachedThemeRedraw (Neon #4).
        {
            var plainRoot = new PlainNoA11yConsumerRoot();
            using var host = RaviaTestHost.Create(plainRoot, new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                ThemeFollowMode = ThemeFollowMode.System,
                LightPalette = ThemePalettes.Light,
                DarkPalette = ThemePalettes.Dark,
                EnableGpuRendering = false,
                InitialAccessibilityPreferences = null,
            });
            int rendersBefore = plainRoot.RenderCount;
            FrameStepResult flipStep = host.SetAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light));
            Assert.Equal(FrameStepKind.CachedThemeRedraw, flipStep.Kind);
            Assert.Equal(rendersBefore, plainRoot.RenderCount);

            // 5. RaviaTestHost.SetViewportAsync preserves active foldable DisplayFeatureRect (Neon #5).
            var hinge = new DisplayFeatureRect(390f, 0f, 20f, 800f, DisplayFeatureKind.Hinge);
            _ = host.SetDisplayFeatures([hinge]);
            Assert.True(host.Controller.CurrentMetrics.HasDisplayFeature);
            await host.SetViewportAsync(820f, 800f, 2f);
            Assert.True(host.Controller.CurrentMetrics.HasDisplayFeature);
            Assert.Equal(hinge, host.Controller.CurrentMetrics.PrimaryDisplayFeature);
        }

        // 6. HeroFlightCoordinator TransitionGeneration isolation + <Hero> Gradient forwarding (Neon #6, #8).
        {
            var coord = new HeroFlightCoordinator();
            HeroKey k = HeroKey.From("concurrent-hero");
            coord.RegisterTarget(new ComponentId(1, 1), k, 10u, new HeroRouteContext(1u, 100u, isOutgoing: true, progress: 0.5f, transitionActive: true), currentFrame: 1u);
            coord.RegisterTarget(new ComponentId(2, 1), k, 11u, new HeroRouteContext(2u, 200u, isOutgoing: false, progress: 0.5f, transitionActive: true), currentFrame: 1u);
            using var heroArena = new FrameArena();
            InteractionSnapshot snap = default;
            FrameBuilder hb = heroArena.BeginFrame(300f, 200f, 1f, in snap);
            _ = hb.OpenCol(Style.Default);
            for (int i = 0; i < 12; i++)
            {
                _ = hb.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) });
            }

            // Different TransitionGenerations must NOT pair into a flight!
            coord.ApplyPostLayout(heroArena, currentFrame: 1u);
            Assert.False(heroArena.TryGetNodeEffect(11u, out NodeEffectExt dstFx) && (dstFx.Flags & NodeEffectFlags.HeroOverlay) != 0);
            coord.RestoreArenaAfterRender(heroArena);

            // <Hero> forwards StyleOverride.Gradient onto its wrapper node.
            var heroComp = new Hero
            {
                Key = k,
                Style = StyleOverride.Empty
                    .WithWidth(Dimension.Px(50f))
                    .WithHeight(Dimension.Px(50f))
                    .WithGradient(GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromTheme(ThemeColorId.Surface))),
            };
            hb.RenderOwned(heroComp, new ComponentId(3, 1));
            hb.CloseCol();
            Assert.True(heroArena.GradientCount >= 1u);
        }

        // 7. Round 2 regressions: RingColor vs RingShadow independent merge & apply, BackdropBlur=0 with saturation, AttachNodeEffect ring-bit reset.
        {
            ColorToken accent = ColorToken.FromTheme(ThemeColorId.Accent);
            ColorToken danger = ColorToken.FromTheme(ThemeColorId.Danger);
            var baseRing = new NodeEffectPatch(
                NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor,
                ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, accent));
            var spreadOnly4 = new NodeEffectPatch(
                NodeEffectPatchMask.RingShadow,
                ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, default));
            var colorOnlyDanger = new NodeEffectPatch(
                NodeEffectPatchMask.RingColor,
                ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, danger));

            // Merge preserves color on spread-only patch and preserves spread on color-only patch.
            NodeEffectPatch mergedSpread = NodeEffectPatch.Merge(in baseRing, in spreadOnly4);
            Assert.Equal(4f, mergedSpread.RingShadow.SpreadPx);
            Assert.Equal(accent, mergedSpread.RingShadow.Color);
            NodeEffectPatch mergedColor = NodeEffectPatch.Merge(in mergedSpread, in colorOnlyDanger);
            Assert.Equal(4f, mergedColor.RingShadow.SpreadPx);
            Assert.Equal(danger, mergedColor.RingShadow.Color);

            using var r2Arena = new FrameArena();
            InteractionSnapshot snap = default;
            FrameBuilder rb = r2Arena.BeginFrame(200f, 200f, 1f, in snap);
            _ = rb.OpenCol(Style.Default);

            // Runtime cascade: Style applies ring-2 ring-accent -> hover:ring-danger updates color only -> spread stays 2f!
            uint n1 = rb.Box(Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(40f) });
            rb.ApplyNodeEffectPatch(n1, in baseRing);
            rb.ApplyNodeEffectPatch(n1, in colorOnlyDanger);
            Assert.True(r2Arena.TryGetNodeEffect(n1, out NodeEffectExt n1Fx));
            Assert.Equal(1, n1Fx.ExtraShadowCount);
            Assert.Equal(2f, r2Arena.ActiveExtraShadows[n1Fx.ExtraShadowStart].SpreadPx);
            Assert.Equal(danger, r2Arena.ActiveExtraShadows[n1Fx.ExtraShadowStart].Color);

            // Spread-only patch preserves danger color!
            rb.ApplyNodeEffectPatch(n1, in spreadOnly4);
            Assert.True(r2Arena.TryGetNodeEffect(n1, out NodeEffectExt n1Fx2));
            Assert.Equal(4f, r2Arena.ActiveExtraShadows[n1Fx2.ExtraShadowStart].SpreadPx);
            Assert.Equal(danger, r2Arena.ActiveExtraShadows[n1Fx2.ExtraShadowStart].Color);

            // Direct AttachNodeEffect resets ring bit so subsequent RingShadow appends instead of overwriting extra shadow.
            var directShadow = new ExtraShadow(0f, 6f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 90));
            rb.AttachNodeEffect(n1, NodeEffectExt.Default, [directShadow]);
            rb.ApplyNodeEffectPatch(n1, in baseRing);
            Assert.True(r2Arena.TryGetNodeEffect(n1, out NodeEffectExt n1Fx3));
            Assert.Equal(2, n1Fx3.ExtraShadowCount);

            // Setting BackdropBlur = 0 while BackdropSaturation = 0.5f is active keeps BackdropActive set!
            uint n2 = rb.Box(Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(40f) });
            var satHalf = new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation, backdropBlurPx: 12f, backdropSaturation: 0.5f);
            var blurZero = new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 0f);
            rb.ApplyNodeEffectPatch(n2, in satHalf);
            rb.ApplyNodeEffectPatch(n2, in blurZero);
            Assert.True(r2Arena.TryGetNodeEffect(n2, out NodeEffectExt n2Fx));
            Assert.True((n2Fx.Flags & NodeEffectFlags.BackdropActive) != 0);

            rb.CloseCol();
        }

        // 8. External review regressions: HeroRouteScope depth overflow (> 4) returns default & restores cleanly on pop,
        //    and HeroFlightCoordinator rolls back destination HeroOverlay + VisualEffect if MaxVisualEffects exhausts on dst or src.
        {
            using var scopeArena = new FrameArena();
            InteractionSnapshot snap = default;
            FrameBuilder sb = scopeArena.BeginFrame(200f, 200f, 1f, in snap);
            Assert.False(sb.ActiveHeroRoute.IsValid);
            using (sb.PushHeroRouteLayer(1u, 101u, false, 0.5f, true))
            {
                Assert.Equal(101u, sb.ActiveHeroRoute.RouteLayerKey);
                using (sb.PushHeroRouteLayer(2u, 102u, false, 0.5f, true))
                {
                    Assert.Equal(102u, sb.ActiveHeroRoute.RouteLayerKey);
                    using (sb.PushHeroRouteLayer(3u, 103u, false, 0.5f, true))
                    {
                        Assert.Equal(103u, sb.ActiveHeroRoute.RouteLayerKey);
                        using (sb.PushHeroRouteLayer(4u, 104u, false, 0.5f, true))
                        {
                            Assert.Equal(104u, sb.ActiveHeroRoute.RouteLayerKey);
                            using (sb.PushHeroRouteLayer(5u, 105u, false, 0.5f, true))
                            {
                                // Overflow depth (> 4) must NOT leak stale depth-4 context 104.
                                Assert.False(sb.ActiveHeroRoute.IsValid);
                                Assert.Equal(0u, sb.ActiveHeroRoute.RouteLayerKey);
                                using (sb.PushHeroRouteLayer(6u, 106u, false, 0.5f, true))
                                {
                                    Assert.False(sb.ActiveHeroRoute.IsValid);
                                    Assert.Equal(0u, sb.ActiveHeroRoute.RouteLayerKey);
                                }
                                Assert.False(sb.ActiveHeroRoute.IsValid);
                            }

                            // Popping overflow depth cleanly restores depth 4.
                            Assert.True(sb.ActiveHeroRoute.IsValid);
                            Assert.Equal(104u, sb.ActiveHeroRoute.RouteLayerKey);
                        }

                        Assert.Equal(103u, sb.ActiveHeroRoute.RouteLayerKey);
                    }

                    Assert.Equal(102u, sb.ActiveHeroRoute.RouteLayerKey);
                }

                Assert.Equal(101u, sb.ActiveHeroRoute.RouteLayerKey);
            }

            Assert.False(sb.ActiveHeroRoute.IsValid);
        }

        foreach (int freeVisualSlots in new[] { 0, 1 })
        {
            using var gpu = new RaviaGpuContext();
            using var fullArena = new FrameArena();
            InteractionSnapshot snap = default;
            FrameBuilder fb = fullArena.BeginFrame(300f, 200f, 1f, in snap);
            _ = fb.OpenRow(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) });
            uint srcNode = fb.Box(Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(60f) });
            uint dstNode = fb.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) });

            // Consume MaxVisualEffects - freeVisualSlots slots so dst fails (0 free) or dst succeeds and src fails (1 free).
            VisualEffect nonIdentity = VisualEffect.Identity with { Opacity = 0.5f };
            Style dummy = Style.Default;
            int toFill = FrameArena.MaxVisualEffects - freeVisualSlots;
            for (int i = 0; i < toFill; i++)
            {
                dummy.VisualEffectIndex = 0;
                fb.AttachVisualEffect(ref dummy, in nonIdentity);
            }

            fb.CloseRow();
            gpu.ComputeLayout(fullArena);

            var coord = new HeroFlightCoordinator();
            HeroKey key = HeroKey.From("exhausted-hero");
            coord.RegisterTarget(new ComponentId(1, 1), key, srcNode, new HeroRouteContext(7u, 10u, isOutgoing: true, progress: 0.5f, transitionActive: true), currentFrame: 1u);
            coord.RegisterTarget(new ComponentId(2, 1), key, dstNode, new HeroRouteContext(7u, 20u, isOutgoing: false, progress: 0.5f, transitionActive: true), currentFrame: 1u);
            coord.ApplyPostLayout(fullArena, currentFrame: 1u);

            // Both dst HeroOverlay and VisualEffect must be rolled back cleanly — zero half-patched ghost state!
            Assert.False(fullArena.TryGetNodeEffect(dstNode, out NodeEffectExt dstFx) && (dstFx.Flags & NodeEffectFlags.HeroOverlay) != 0);
            Assert.Equal(0u, fullArena.ActiveNodes[(int)dstNode].Style.VisualEffectIndex);
            Assert.Equal(0u, fullArena.ActiveNodes[(int)srcNode].Style.VisualEffectIndex);
            coord.RestoreArenaAfterRender(fullArena);
        }
    }
}
