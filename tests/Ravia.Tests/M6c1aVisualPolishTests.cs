using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c1aVisualPolishTests
{
    private static (byte R, byte G, byte B, byte A) SamplePixel(byte[] rgba, uint width, int x, int y)
    {
        int i = ((y * (int)width) + x) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]);
    }

    // -------------------------------------------------------------------------
    // Must-Fail #1: ABI / NodeEffectExt / StyleOverride.M6c / ArenaOverlayCheckpoint
    // -------------------------------------------------------------------------

    [Fact]
    public void MustFail1_NodeEffectExt_StyleOverride_And_ArenaOverlayCheckpoint_Isolation()
    {
        // Clamping via NodeEffectPatch application onto FrameArena.
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f, in interaction);
        Style rootStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
        uint root = b.OpenBox(in rootStyle, 1u, 1u);

        NodeEffectPatch oversize = new(
            NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.ForegroundBlur,
            backdropBlurPx: 500f,
            backdropSaturation: 12f,
            foregroundBlurPx: 400f);
        b.ApplyNodeEffectPatch(root, in oversize);

        // Fluent StyleOverride.M6c builders & Merge.
        StyleOverride s = StyleOverride.Empty
            .WithBackdropBlur(24f)
            .WithBackdropSaturation(1.5f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBlur(16f)
            .WithShadows(
                new ShadowLayer(0f, 1f, 3f, 0f, ColorToken.FromRgba(0, 0, 0, 48)),
                new ShadowLayer(0f, 4f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 40)),
                new ShadowLayer(0f, 12f, 28f, -4f, ColorToken.FromRgba(0, 0, 0, 32)),
                new ShadowLayer(0f, 24f, 48f, -8f, ColorToken.FromRgba(37, 99, 235, 36)));

        Assert.True(s.HasEffects);
        Assert.Equal(24f, s.Effects.BackdropBlurPx);
        Assert.Equal(1.5f, s.Effects.BackdropSaturation);
        Assert.Equal(16f, s.Effects.ForegroundBlurPx);
        Assert.Equal(3, s.Effects.ExtraShadowCount);
        Assert.Equal(3f, s.Values.ShadowBlur);

        StyleOverride added = StyleOverride.Empty
            .AddShadow(new ShadowLayer(0f, 2f, 6f, 0f, ColorToken.FromRgba(0, 0, 0, 80)))
            .AddShadow(new ShadowLayer(0f, 8f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 40)));
        Assert.Equal(6f, added.Values.ShadowBlur);
        Assert.Equal(1, added.Effects.ExtraShadowCount);

        StyleOverride cleared = StyleOverride.Merge(s, StyleOverride.Empty.WithBackdropBlur(0f).WithBlur(0f));
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0);
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0);

        uint child = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) }, 1u, 2u);
        NodeEffectPatch patch = s.Effects;
        b.ApplyNodeEffectPatch(child, in patch);
        b.CloseBox();

        Assert.True(arena.TryGetNodeEffect(root, out NodeEffectExt clampedRoot));
        Assert.Equal(NodeEffectExt.MaxBlurRadiusPx, clampedRoot.BackdropBlurPx);
        Assert.Equal(NodeEffectExt.MaxBackdropSaturation, clampedRoot.BackdropSaturation);
        Assert.Equal(NodeEffectExt.MaxBlurRadiusPx, clampedRoot.ForegroundBlurPx);

        Assert.Equal(2u, arena.NodeEffectCount);
        Assert.Equal(3u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(child, out NodeEffectExt childFx));
        Assert.Equal(24f, childFx.BackdropBlurPx);
        Assert.Equal((byte)3, childFx.ExtraShadowCount);

        // ArenaOverlayCheckpoint saves/restores NodeEffectCount + ExtraShadowCount and zeroes overlay node indices.
        Assert.True(arena.BeginDiagnosticsOverlayPass(out FrameBuilder ovBuilder, out ArenaOverlayCheckpoint cp));
        uint overlayIdx = ovBuilder.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) }, 99u, 99u);
        NodeEffectPatch ovPatch = new(
            NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.RingShadow,
            foregroundBlurPx: 8f,
            ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
        ovBuilder.ApplyNodeEffectPatch(overlayIdx, in ovPatch);
        Assert.Equal(3u, arena.NodeEffectCount);
        Assert.Equal(4u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(overlayIdx, out _));

        arena.RestoreOverlayCheckpoint(in cp);
        Assert.Equal(2u, arena.NodeEffectCount);
        Assert.Equal(3u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(child, out _));
        Assert.False(arena.TryGetNodeEffect(overlayIdx, out _));
    }

    // -------------------------------------------------------------------------
    // Must-Fail #2: 0 B steady-state GC & zero-cost blur-free fast path
    // -------------------------------------------------------------------------

    private sealed class MemoizedChildCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style card = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(60f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                ShadowOffsetY = 8f,
                ShadowBlur = 20f,
                ShadowColor = ColorToken.FromRgba(0, 0, 0, 60),
            };
            uint node = b.Box(in card, selfId.Value, 10u);
            NodeEffectPatch patch = new(
                NodeEffectPatchMask.RingShadow,
                ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
            b.ApplyNodeEffectPatch(node, in patch);
        }
    }

    private sealed class ZeroGcVisualPolishRoot : RaviaComponent
    {
        private AccessibilityPreferences _prefs;
        public bool EnableBlur { get; set; }
        public int Tick { get; set; }
        public void MarkDirty() => StateHasChanged();

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences next) && next != _prefs)
            {
                _prefs = next;
                return true;
            }

            return false;
        }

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
            _ = b.OpenCol(in root, selfId.Value, 1u);

            if (EnableBlur)
            {
                Style orb = Style.Default with
                {
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(80f),
                    BorderRadius = Corners.All(40f),
                    Background = ColorToken.FromRgba(59, 130, 246, 90),
                };
                uint orbNode = b.Box(in orb, selfId.Value, 2u);
                NodeEffectPatch orbPatch = new(NodeEffectPatchMask.ForegroundBlur, foregroundBlurPx: 64f);
                b.ApplyNodeEffectPatch(orbNode, in orbPatch);

                Style glass = Style.Default with
                {
                    Width = Dimension.Px(180f),
                    Height = Dimension.Px(72f),
                    BorderRadius = Corners.All(16f),
                    Background = ColorToken.FromRgba(255, 255, 255, 110),
                    ShadowOffsetY = 2f,
                    ShadowBlur = 6f,
                    ShadowColor = ColorToken.FromRgba(0, 0, 0, 40),
                };
                uint glassNode = b.Box(in glass, selfId.Value, 3u);
                NodeEffectPatch glassPatch = new(
                    NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.ExtraShadows,
                    backdropBlurPx: 24f,
                    backdropSaturation: 1.5f,
                    extraShadowCount: 3,
                    extraShadow0: new ExtraShadow(0f, 4f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 32)),
                    extraShadow1: new ExtraShadow(0f, 12f, 24f, -2f, ColorToken.FromRgba(0, 0, 0, 24)),
                    extraShadow2: new ExtraShadow(0f, 20f, 40f, -4f, ColorToken.FromRgba(0, 0, 0, 16)));
                b.ApplyNodeEffectPatch(glassNode, in glassPatch);
            }

            if (!b.TryGetChild(selfId, 4u, 0u, out MemoizedChildCard? memo, out ComponentId memoId))
            {
                memo = new MemoizedChildCard();
                memoId = b.MountChild(selfId, 4u, 0u, memo);
            }

            b.RenderChild(memo, memoId, paramsChanged: false);

            Style label = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in label, $"Tick={Tick} Degrade={(_prefs.ShouldDegradeGlass ? 1 : 0)}");

            b.CloseCol();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MustFail2_ZeroGc_Over_120_SteadyState_Frames(bool enableBlur)
    {
        var root = new ZeroGcVisualPolishRoot { EnableBlur = enableBlur };
        using RaviaTestHost<ZeroGcVisualPolishRoot> host = RaviaTestHost.Create(root, new RaviaTestHostOptions
        {
            LogicalWidth = 320f,
            LogicalHeight = 240f,
            EnableGpuRendering = true,
        });

        // Warm up JIT, GPU pipelines, and scratch pool (when enableBlur == true).
        for (int i = 0; i < 6; i++)
        {
            root.Tick = i;
            root.MarkDirty();
            _ = host.Pump();
        }

        int fullRenders = 0;
        uint maxDrawCalls = 0u;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            root.Tick = 100 + i;
            root.MarkDirty();
            FrameStepResult res = host.Pump();
            if (res.Kind == FrameStepKind.FullRender)
            {
                fullRenders++;
            }

            if (res.Stats.DrawCalls > maxDrawCalls)
            {
                maxDrawCalls = res.Stats.DrawCalls;
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(120, fullRenders);
        if (!enableBlur)
        {
            // Blur-free single-pass fast path: <= 2 draw calls (1 rect batch + 1 text glyph batch).
            Assert.True(maxDrawCalls <= 2u, $"Expected single-pass blur-free draw calls <= 2, got {maxDrawCalls}");
        }
    }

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

    // -------------------------------------------------------------------------
    // Must-Fail #4: Foreground Path-B half-res blur-3xl, >16 pass cap & scratch pool release
    // -------------------------------------------------------------------------

    [Fact]
    public void MustFail4_ForegroundBlur_DecalHalo_PassCap_And_PoolRelease()
    {
        const uint W = 160;
        const uint H = 120;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[renderer.RequiredBufferLength];
        InteractionSnapshot interaction = default;
        ThemePalette dark = ThemePalettes.Dark;

        // Render translucent accent orb with blur-3xl over dark background.
        FrameBuilder b = arena.BeginFrame(W, H, 1f, in interaction);
        Style root = Style.Default with
        {
            Width = Dimension.Px(W),
            Height = Dimension.Px(H),
            Background = ColorToken.FromRgba(0, 0, 0, 255),
        };
        _ = b.OpenBox(in root, 1u, 1u);
        Style orb = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(36f, float.NaN, float.NaN, 56f),
            Width = Dimension.Px(48f),
            Height = Dimension.Px(48f),
            Background = ColorToken.FromRgba(255, 0, 255, 180),
        };
        uint orbNode = b.Box(in orb, 1u, 2u);
        NodeEffectPatch orbPatch = new(NodeEffectPatchMask.ForegroundBlur, foregroundBlurPx: 24f);
        b.ApplyNodeEffectPatch(orbNode, in orbPatch);
        b.CloseBox();

        _ = renderer.RenderFrame(ctx, arena, in dark, rgba);
        var center = SamplePixel(rgba, W, 80, 60);
        var outsideHalo = SamplePixel(rgba, W, 110, 60);
        var farCorner = SamplePixel(rgba, W, 2, 2);
        Assert.True(center.R > 30 && center.B > 30 && center.G < 10, $"Expected magenta blurred orb center, got {center}");
        Assert.True(outsideHalo.R > 2 && outsideHalo.B > 2, $"Expected foreground blur halo outside box bounds, got {outsideHalo}");
        Assert.True(farCorner.R < 15 && farCorner.B < 15, $"Expected dark far corner with decal fade, got {farCorner}");

        // > 16 blur passes in a single frame degrade safely without panicking.
        FrameBuilder bCap = arena.BeginFrame(W, H, 1f, in interaction);
        _ = bCap.OpenBox(in root, 1u, 1u);
        for (int i = 0; i < 20; i++)
        {
            Style small = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges((i / 5) * 24f, float.NaN, float.NaN, (i % 5) * 28f),
                Width = Dimension.Px(20f),
                Height = Dimension.Px(20f),
                Background = ColorToken.FromRgba(64, 160, 255, 140),
            };
            uint n = bCap.Box(in small, 1u, (uint)(10 + i));
            NodeEffectPatch p = new(NodeEffectPatchMask.ForegroundBlur, foregroundBlurPx: 8f);
            bCap.ApplyNodeEffectPatch(n, in p);
        }

        bCap.CloseBox();
        _ = renderer.RenderFrame(ctx, arena, in dark, rgba);

        // Aggressive image cache trim + resize release BlurScratchPool safely and subsequent frames render cleanly.
        renderer.TrimImageCache(ctx, aggressive: true);
        renderer.Resize(128, 96);
        byte[] resizedRgba = new byte[renderer.RequiredBufferLength];
        FrameBuilder bAfter = arena.BeginFrame(128f, 96f, 1f, in interaction);
        _ = bAfter.Box(Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(96f), Background = ColorToken.FromRgba(20, 40, 80, 255) }, 1u, 1u);
        _ = renderer.RenderFrame(ctx, arena, in dark, resizedRgba);
        var px = SamplePixel(resizedRgba, 128, 64, 48);
        Assert.Equal((20, 40, 80, 255), px);
    }

    // -------------------------------------------------------------------------
    // Must-Fail #5: Global KIND_SHADOW interior cutout, 4-layer shadows & memoized shadow+ring replay
    // -------------------------------------------------------------------------

    [Fact]
    public void MustFail5_ShadowInteriorCutout_4LayerStack_And_Memoized_ShadowPlusRing_Replay()
    {
        const uint W = 160;
        const uint H = 120;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[renderer.RequiredBufferLength];
        InteractionSnapshot interaction = default;
        ThemePalette light = ThemePalettes.Light;

        // Pure white canvas with a completely transparent rounded card casting 4 dark outer shadows.
        FrameBuilder b = arena.BeginFrame(W, H, 1f, in interaction);
        Style root = Style.Default with
        {
            Width = Dimension.Px(W),
            Height = Dimension.Px(H),
            Background = ColorToken.FromRgba(255, 255, 255, 255),
        };
        _ = b.OpenBox(in root, 1u, 1u);

        Style card = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(30f, float.NaN, float.NaN, 40f),
            Width = Dimension.Px(80f),
            Height = Dimension.Px(50f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.Transparent,
            ShadowOffsetY = 2f,
            ShadowBlur = 6f,
            ShadowColor = ColorToken.FromRgba(0, 0, 0, 140),
        };
        uint cardNode = b.Box(in card, 1u, 2u);
        NodeEffectPatch shadows = new(
            NodeEffectPatchMask.ExtraShadows,
            extraShadowCount: 3,
            extraShadow0: new ExtraShadow(0f, 6f, 10f, 0f, ColorToken.FromRgba(0, 0, 0, 110)),
            extraShadow1: new ExtraShadow(0f, 12f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 80)),
            extraShadow2: new ExtraShadow(0f, 0f, 0f, 3f, ColorToken.FromRgba(37, 99, 235, 255)));
        b.ApplyNodeEffectPatch(cardNode, in shadows);
        b.CloseBox();

        _ = renderer.RenderFrame(ctx, arena, in light, rgba);

        // Interior pixel MUST be pure white (255,255,255) — zero shadow bleed inside the card!
        var interior = SamplePixel(rgba, W, 80, 55);
        Assert.Equal((255, 255, 255, 255), interior);

        // Ring pixel 1px outside top edge (x=80, y=28) MUST show the blue ring (extraShadow2).
        var ringPx = SamplePixel(rgba, W, 80, 28);
        Assert.True(ringPx.B > ringPx.R + 80, $"Expected crisp blue outer ring at (80,28), got {ringPx}");

        // Drop shadow below bottom edge (x=80, y=88) MUST darken the white canvas.
        var shadowPx = SamplePixel(rgba, W, 80, 88);
        Assert.True(shadowPx.R < 230 && shadowPx.G < 230, $"Expected outer multi-shadow below card, got {shadowPx}");

        // Memoized ping-pong replay preserves both inline shadow and ExtraShadow ring across frames!
        var memoRoot = new ZeroGcVisualPolishRoot { EnableBlur = false };
        using RaviaTestHost<ZeroGcVisualPolishRoot> host = RaviaTestHost.Create(memoRoot, new RaviaTestHostOptions
        {
            LogicalWidth = 320f,
            LogicalHeight = 200f,
            EnableGpuRendering = false,
        });

        for (int f = 0; f < 3; f++)
        {
            memoRoot.Tick = f + 1;
            memoRoot.MarkDirty();
            _ = host.Pump();
            // MemoizedChildCard attaches 1 NodeEffectExt + 1 ExtraShadow (ring-2).
            Assert.True(host.Arena.NodeEffectCount >= 1u, $"Expected NodeEffectCount >= 1 on frame {f + 1}");
            Assert.True(host.Arena.ExtraShadowCount >= 1u, $"Expected ExtraShadowCount >= 1 on frame {f + 1}");
        }
    }

    // -------------------------------------------------------------------------
    // Must-Fail #6: Cross-route HeroKey flights, 0 relayout, try/finally restore & PrefersReducedMotion
    // -------------------------------------------------------------------------

    private sealed class HeroSourcePage : RaviaComponent
    {
        public static readonly HeroKey SharedKey = HeroKey.From("gallery-avatar");
        public const uint SiblingKey = 0x5349_4231u;

        private static readonly RenderFragmentDelegate s_heroChildThunk = static (_, ref b, _, _) =>
        {
            Style lbl = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromRgba(255, 255, 255, 255) };
            _ = b.Text(in lbl, "H"u8);
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                Padding = Edges.All(16f),
                GapColumn = 16f,
            };
            _ = b.OpenRow(in root, selfId.Value, 1u);

            // Use <Hero> wrapper component with VisualEffect, NodeExt, Effects, and ChildContent.
            if (!b.TryGetChild(selfId, 2u, 0u, out Hero? hero, out ComponentId heroId))
            {
                hero = new Hero();
                heroId = b.MountChild(selfId, 2u, 0u, hero);
            }

            hero.Key = SharedKey;
            hero.Style = StyleOverride.Empty
                .WithWidth(Dimension.Px(60f))
                .WithHeight(Dimension.Px(60f))
                .WithOpacity(0.95f)
                .WithAspectRatio(1f)
                .WithBlur(2f)
                .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
            hero.ChildContent = new RenderFragment(this, selfId, s_heroChildThunk);
            b.RenderChild(hero, heroId, paramsChanged: false);

            // Sibling must never collapse or shift during Hero flight!
            Style sibling = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(60f), Background = ColorToken.FromTheme(ThemeColorId.Surface) };
            _ = b.Box(in sibling, selfId.Value, SiblingKey);

            b.CloseRow();
        }
    }

    private sealed class HeroDestPage : RaviaComponent
    {
        public static readonly HeroKey SharedKey = HeroKey.From("gallery-avatar");
        public const uint SiblingKey = 0x5349_4232u;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                Padding = Edges.All(16f),
                GapColumn = 20f,
            };
            _ = b.OpenRow(in root, selfId.Value, 1u);

            Style sibling = Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(80f), Background = ColorToken.FromTheme(ThemeColorId.Surface) };
            _ = b.Box(in sibling, selfId.Value, SiblingKey);

            Style dstHero = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(120f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            uint dstNode = b.Box(in dstHero, selfId.Value, 3u);
            b.RegisterHeroTarget(selfId, SharedKey, dstNode);

            b.CloseRow();
        }
    }

    private sealed class HeroNavHostApp : RaviaComponent
    {
        public NavigationController Controller { get; }
        public bool IncludeSpinner { get; set; }

        public HeroNavHostApp()
        {
            var routes = new RouteRegistry()
                .Map("/", static _ => new HeroSourcePage())
                .Map("/detail", static _ => new HeroDestPage(), new RouteOptions(ParentPath: "/"));
            Controller = new NavigationController(routes, "/");
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            if (IncludeSpinner)
            {
                if (!b.TryGetChild(selfId, 2u, 0u, out Spinner? spinner, out ComponentId spinId))
                {
                    spinner = new Spinner { Size = 20f };
                    spinId = b.MountChild(selfId, 2u, 0u, spinner);
                }

                b.RenderChild(spinner, spinId, paramsChanged: false);
            }

            if (!b.TryGetChild(selfId, 3u, 0u, out NavHost? nav, out ComponentId navId))
            {
                nav = new NavHost();
                navId = b.MountChild(selfId, 3u, 0u, nav);
            }

            nav.Controller = Controller;
            nav.PlatformStyle = NavigationPlatformStyle.Cupertino;
            b.RenderChild(nav, navId, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class InspectingFrameRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public bool ThrowOnRender { get; set; }
        public int ObservedHeroOverlayNodes { get; private set; }
        public int ObservedZeroOpacitySourceNodes { get; private set; }
        public int RenderCount { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            ObservedHeroOverlayNodes = 0;
            ObservedZeroOpacitySourceNodes = 0;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            ReadOnlySpan<VisualEffect> ves = arena.ActiveVisualEffects;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (arena.TryGetNodeEffect((uint)i, out NodeEffectExt fx) &&
                    (fx.Flags & NodeEffectFlags.HeroOverlay) != 0)
                {
                    ObservedHeroOverlayNodes++;
                }

                uint vi = nodes[i].Style.VisualEffectIndex;
                if (vi > 0 && ves[(int)(vi - 1)].Opacity <= 0.001f && nodes[i].Style.Width.Value == 60f)
                {
                    ObservedZeroOpacitySourceNodes++;
                }
            }

            if (ThrowOnRender)
            {
                throw new InvalidOperationException("Simulated GPU submit failure");
            }

            return default;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    [Fact]
    public void MustFail6_HeroKey_PushPop_Memoized_TryFinallyRestore_And_ReducedMotion()
    {
        var app = new HeroNavHostApp { IncludeSpinner = true };
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new InspectingFrameRenderer(gpu);
        var scene = new ComponentScene<HeroNavHostApp>(app, ThemePalettes.Dark);
        var metrics = new ViewportMetrics(400f, 300f, 1f, 400u, 300u);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Initial Frame 1 at "/".
        _ = controller.StepIfDirty();
        Assert.Equal(0, renderer.ObservedHeroOverlayNodes);

        // Push to "/detail" — route transition runs over ~280ms; advance ~100ms into flight (midpoint).
        app.Controller.Push("/detail");
        _ = controller.StepIfDirty();
        Assert.True(controller.HasActiveAnimations);

        // Advance multiple frames (memoized child routes!) and observe HeroOverlay active during render
        // AND restored cleanly after render!
        for (int i = 0; i < 6; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(1, renderer.ObservedHeroOverlayNodes);
        Assert.Equal(1, renderer.ObservedZeroOpacitySourceNodes);

        // Post-render arena MUST have HeroOverlay flag restored (0 HeroOverlay nodes lingering in arena).
        for (int i = 0; i < arena.NodeCount; i++)
        {
            if (arena.TryGetNodeEffect((uint)i, out NodeEffectExt fx))
            {
                Assert.Equal(NodeEffectFlags.None, fx.Flags & NodeEffectFlags.HeroOverlay);
            }
        }

        // Verify sibling layout box on Dest route did NOT collapse (remains at x=16, w=140).
        bool foundDestSibling = false;
        for (int i = 0; i < arena.NodeCount; i++)
        {
            if (arena.ActiveNodes[i].StableKey == HeroDestPage.SiblingKey)
            {
                LayoutBox sb = arena.ActiveLayoutBoxes[i];
                Assert.Equal(16f, sb.X, 1);
                Assert.Equal(140f, sb.Width, 1);
                foundDestSibling = true;
                break;
            }
        }

        Assert.True(foundDestSibling);

        // Simulate render exception — try/finally MUST still restore Hero arena mutations!
        renderer.ThrowOnRender = true;
        _ = controller.TickAnimations(1f / 60f);
        Assert.Throws<InvalidOperationException>(() => controller.StepIfDirty());
        renderer.ThrowOnRender = false;
        for (int i = 0; i < arena.NodeCount; i++)
        {
            if (arena.TryGetNodeEffect((uint)i, out NodeEffectExt fx))
            {
                Assert.Equal(NodeEffectFlags.None, fx.Flags & NodeEffectFlags.HeroOverlay);
            }
        }

        // Settle Push, then verify Cupertino Swipe-Back Frame 1 Hero flight (with normal motion)!
        for (int i = 0; i < 30; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(app.Controller.CanNavigateBack);
        var recognizer = new TouchScrollGestureRecognizer(controller);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 8f, 150f, 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 100f, 150f, 1.60));
        _ = controller.StepIfDirty();
        Assert.Equal(1, renderer.ObservedHeroOverlayNodes);
        // Cancel swipe slowly (< 35%, negative velocity) so we remain on "/detail" and test programmatic Pop next.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 60f, 150f, 1.65));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 60f, 150f, 1.70));
        for (int i = 0; i < 30; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(app.Controller.CanNavigateBack);
        app.Controller.NavigateBack();
        _ = controller.StepIfDirty();
        for (int i = 0; i < 4; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(1, renderer.ObservedHeroOverlayNodes);

        // Enable PrefersReducedMotion: programmatic Push snaps immediately (0 transition animation),
        // while non-decorative <Spinner> stays animating and interactive swipe-back still tracks 1:1!
        for (int i = 0; i < 30; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        var reduced = new AccessibilityPreferences(prefersReducedMotion: true);
        _ = controller.UpdateAccessibilityPreferences(in reduced);

        app.Controller.Push("/detail");
        _ = controller.StepIfDirty();
        // Under PrefersReducedMotion, Push snapped immediately so no Hero flight is in progress.
        Assert.Equal(0, renderer.ObservedHeroOverlayNodes);
        // Non-decorative Spinner keeps HasActiveAnimations == true.
        Assert.True(controller.HasActiveAnimations);

        // Interactive Cupertino swipe-back from left edge (x=8 -> x=160) still tracks finger 1:1 under
        // PrefersReducedMotion (without Hero overlay) and commits cleanly on release past threshold.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 8f, 150f, 2.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 160f, 150f, 2.04));
        _ = controller.StepIfDirty();
        Assert.Equal(0, renderer.ObservedHeroOverlayNodes);
        Assert.True(app.Controller.CanNavigateBack);
        // Release past commit threshold -> snaps immediately under PrefersReducedMotion back to "/".
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 260f, 150f, 2.08));
        _ = controller.StepIfDirty();
        Assert.False(app.Controller.CanNavigateBack);

        app.Controller.Dispose();
    }

    // -------------------------------------------------------------------------
    // Must-Fail #7: Foldable DisplayFeatureRect -> ViewportInfo -> SplitView (F5)
    // -------------------------------------------------------------------------

    private sealed class FoldableSplitHost : RaviaComponent
    {
        public const uint MasterMarkerKey = 0x464F_4C44u;
        public const uint DetailMarkerKey = 0x464F_4C45u;

        private static readonly RenderFragmentDelegate s_masterThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s, componentId: 0, stableKey: MasterMarkerKey);
        };

        private static readonly RenderFragmentDelegate s_detailThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s, componentId: 0, stableKey: DetailMarkerKey);
        };

        public ViewportInfo ObservedViewport { get; private set; }
        public SplitView? Split { get; private set; }
        public bool AvoidDisplayFold { get; set; } = true;
        public float LeftHostPadding { get; set; }
        public void MarkDirty() => StateHasChanged();

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out ViewportInfo vp) && vp != ObservedViewport)
            {
                ObservedViewport = vp;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(0f, 0f, 0f, LeftHostPadding),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 2u, 0u, out SplitView? split, out ComponentId splitId))
            {
                split = new SplitView();
                splitId = b.MountChild(selfId, 2u, 0u, split);
            }

            Split = split;
            split.MasterWidth = 280f;
            split.ShowMasterOnMedium = false; // Force single-pane on 840pt Medium unless vertical fold promotes IsTwoPane!
            split.HasDetail = true;
            split.AvoidDisplayFold = AvoidDisplayFold;
            split.Master = new RenderFragment(this, selfId, s_masterThunk);
            split.Detail = new RenderFragment(this, selfId, s_detailThunk);
            b.RenderChild(split, splitId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private static bool TryFindLayoutBox(FrameArena arena, uint stableKey, out LayoutBox box)
    {
        for (int i = 0; i < arena.NodeCount; i++)
        {
            if (arena.ActiveNodes[i].StableKey == stableKey)
            {
                box = arena.ActiveLayoutBoxes[i];
                return true;
            }
        }

        box = default;
        return false;
    }

    [Fact]
    public void MustFail7_Foldable_DisplayFeatureRect_ViewportInfo_And_SplitView()
    {
        // Part A: Medium viewport (832x720, ShowMasterOnMedium=false) starts single-pane (CanHandleBack == true),
        // then vertical hinge promotes IsTwoPane (CanHandleBack == false) at constant viewport size!
        var mediumRoot = new FoldableSplitHost();
        using (RaviaTestHost<FoldableSplitHost> mediumHost = RaviaTestHost.Create(mediumRoot, new RaviaTestHostOptions
        {
            LogicalWidth = 832f,
            LogicalHeight = 720f,
        }))
        {
            Assert.False(mediumRoot.ObservedViewport.HasDisplayFeature);
            Assert.NotNull(mediumRoot.Split);
            Assert.True(mediumRoot.Split!.CanHandleBack);

            DisplayFeatureRect medHinge = new(404f, 0f, 24f, 720f, DisplayFeatureKind.Hinge);
            FrameStepResult step = mediumHost.SetDisplayFeatures([medHinge]);
            Assert.Equal(FrameStepKind.FullRender, step.Kind);
            Assert.True(mediumRoot.ObservedViewport.HasDisplayFeature);
            Assert.Equal(medHinge, mediumRoot.ObservedViewport.DisplayFeature);
            Assert.False(mediumRoot.Split.CanHandleBack);

            Assert.True(TryFindLayoutBox(mediumHost.Arena, FoldableSplitHost.MasterMarkerKey, out LayoutBox mMaster));
            Assert.True(TryFindLayoutBox(mediumHost.Arena, FoldableSplitHost.DetailMarkerKey, out LayoutBox mDetail));
            Assert.Equal(0f, mMaster.X, 1);
            Assert.Equal(404f, mMaster.Width, 1);
            Assert.Equal(428f, mDetail.X, 1);
            Assert.Equal(404f, mDetail.Width, 1);

            // Horizontal fold updates ViewportInfo without splitting SplitView.
            DisplayFeatureRect horizontal = new(0f, 350f, 832f, 20f, DisplayFeatureKind.Fold);
            _ = mediumHost.SetDisplayFeatures([horizontal]);
            Assert.True(mediumRoot.ObservedViewport.HasDisplayFeature);
            Assert.Equal(horizontal, mediumRoot.ObservedViewport.DisplayFeature);
            Assert.True(mediumRoot.Split.CanHandleBack);

            // AvoidDisplayFold = false restores non-foldable behavior.
            mediumRoot.AvoidDisplayFold = false;
            _ = mediumHost.SetDisplayFeatures([medHinge]);
            Assert.True(mediumRoot.Split.CanHandleBack);
        }

        // Part B: 840x720 with vertical hinge (408, 0, 24, 720) -> Master [0..408], hinge [408..432], Detail [432..840],
        // nested SplitView at X=40 -> Master [40..408] (w=368), and AvoidDisplayFold=false restores MasterWidth=280.
        var root = new FoldableSplitHost();
        using RaviaTestHost<FoldableSplitHost> host = RaviaTestHost.Create(root, new RaviaTestHostOptions
        {
            LogicalWidth = 840f,
            LogicalHeight = 720f,
        });

        DisplayFeatureRect hinge = new(408f, 0f, 24f, 720f, DisplayFeatureKind.Hinge);
        _ = host.SetDisplayFeatures([hinge]);
        Assert.True(TryFindLayoutBox(host.Arena, FoldableSplitHost.MasterMarkerKey, out LayoutBox master));
        Assert.True(TryFindLayoutBox(host.Arena, FoldableSplitHost.DetailMarkerKey, out LayoutBox detail));
        Assert.Equal(0f, master.X, 1);
        Assert.Equal(408f, master.Width, 1);
        Assert.Equal(432f, detail.X, 1);
        Assert.Equal(408f, detail.Width, 1);

        // Nested SplitView with non-zero X offset (LeftHostPadding = 40 -> Master width = 408 - 40 = 368).
        root.LeftHostPadding = 40f;
        root.MarkDirty();
        _ = host.Pump();
        _ = host.Pump(); // Settle cached host X offset.
        Assert.True(TryFindLayoutBox(host.Arena, FoldableSplitHost.MasterMarkerKey, out LayoutBox nestedMaster));
        Assert.True(TryFindLayoutBox(host.Arena, FoldableSplitHost.DetailMarkerKey, out LayoutBox nestedDetail));
        Assert.Equal(40f, nestedMaster.X, 1);
        Assert.Equal(368f, nestedMaster.Width, 1);
        Assert.Equal(432f, nestedDetail.X, 1);

        // AvoidDisplayFold = false restores MasterWidth (280 pt).
        root.LeftHostPadding = 0f;
        root.AvoidDisplayFold = false;
        root.MarkDirty();
        _ = host.Pump();
        Assert.True(TryFindLayoutBox(host.Arena, FoldableSplitHost.MasterMarkerKey, out LayoutBox restoredMaster));
        Assert.Equal(280f, restoredMaster.Width, 1);
    }

    // -------------------------------------------------------------------------
    // Must-Fail #8: ThemeFollowMode.System pre-Frame-1 sync, CachedThemeRedraw & KeyCode.T override
    // -------------------------------------------------------------------------

    private sealed class PlainNoA11yConsumerRoot : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.Box(in root, selfId.Value, 1u);
        }
    }

    private sealed class A11yConsumerRoot : RaviaComponent
    {
        public AccessibilityPreferences Observed { get; private set; }
        public int RenderCount { get; private set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences next) && next != Observed)
            {
                Observed = next;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.Box(in root, selfId.Value, 1u);
        }
    }

    [Fact]
    public async Task MustFail8_ThemeFollowModeSystem_PreFrame1Sync_CachedThemeRedraw_And_KeyTOverride()
    {
        // (a) No AccessibilityPreferences consumer: pre-Frame-1 dark sync + O(1) CachedThemeRedraw on OS flip!
        var plain = new PlainNoA11yConsumerRoot();
        using (RaviaTestHost<PlainNoA11yConsumerRoot> host = RaviaTestHost.Create(plain, new RaviaTestHostOptions
        {
            ThemeFollowMode = ThemeFollowMode.System,
            InitialPalette = ThemePalettes.Light,
            LightPalette = ThemePalettes.Light,
            DarkPalette = ThemePalettes.Dark,
            InitialAccessibilityPreferences = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark),
        }))
        {
            // Frame 1 MUST already use Dark palette (synced before Frame 1!).
            Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
            Assert.Equal(1, plain.RenderCount);

            // OS flips to Light: no AccessibilityPreferences consumer -> O(1) CachedThemeRedraw (0 re-renders!).
            var osLight = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light);
            FrameStepResult flip = host.SetAccessibilityPreferences(in osLight);
            Assert.Equal(FrameStepKind.CachedThemeRedraw, flip.Kind);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
            Assert.Equal(1, plain.RenderCount);

            // Manual KeyCode.T overrides to Dark and stays overridden across non-scheme preference updates.
            await host.SendKeyAsync(KeyCode.T);
            Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));

            var osLightReducedMotion = new AccessibilityPreferences(prefersReducedMotion: true, systemColorScheme: SystemColorScheme.Light);
            _ = host.SetAccessibilityPreferences(in osLightReducedMotion);
            Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));

            // Next OS appearance flip (Light -> Dark -> Light) takes back control!
            var osDarkAgain = new AccessibilityPreferences(prefersReducedMotion: true, systemColorScheme: SystemColorScheme.Dark);
            _ = host.SetAccessibilityPreferences(in osDarkAgain);
            Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
            var osLightAgain = new AccessibilityPreferences(prefersReducedMotion: true, systemColorScheme: SystemColorScheme.Light);
            _ = host.SetAccessibilityPreferences(in osLightAgain);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
        }

        // (b) With AccessibilityPreferences consumer: [CascadingParameter] receives live updates.
        var consumer = new A11yConsumerRoot();
        using (RaviaTestHost<A11yConsumerRoot> host = RaviaTestHost.Create(consumer, new RaviaTestHostOptions
        {
            ThemeFollowMode = ThemeFollowMode.System,
            LightPalette = ThemePalettes.Light,
            DarkPalette = ThemePalettes.Dark,
            InitialAccessibilityPreferences = new AccessibilityPreferences(
                prefersReducedTransparency: true,
                systemColorScheme: SystemColorScheme.Dark),
        }))
        {
            Assert.Equal(SystemColorScheme.Dark, consumer.Observed.SystemColorScheme);
            Assert.True(consumer.Observed.ShouldDegradeGlass);

            var nextPrefs = new AccessibilityPreferences(
                prefersReducedTransparency: false,
                systemColorScheme: SystemColorScheme.Light,
                osTextScale: 1.25f);
            _ = host.SetAccessibilityPreferences(in nextPrefs);
            Assert.Equal(SystemColorScheme.Light, consumer.Observed.SystemColorScheme);
            Assert.False(consumer.Observed.ShouldDegradeGlass);
            Assert.Equal(1.25f, consumer.Observed.OsTextScale, 3);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), host.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
        }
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
