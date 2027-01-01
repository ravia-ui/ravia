using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6c1aVisualPolishTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c1aVisualPolishTests
{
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
}
