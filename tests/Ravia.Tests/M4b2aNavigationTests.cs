using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Tests;

public sealed class M4b2aNavigationTests
{
    private sealed class TestRouteModule : IRouteModule
    {
        public void RegisterRoutes(RouteRegistry registry)
        {
            registry
                .Map("/", static _ => new ScrollableRoutePage("home"))
                .Map("/items/featured", static _ => new ScrollableRoutePage("featured"))
                .Map("/items/{id}", static p => new ScrollableRoutePage("item:" + p.GetString("id"), p.GetString("tab")));
        }
    }

    private sealed class ScrollableRoutePage(string label, string extra = "") : RaviaComponent
    {
        public const uint ScrollKey = 0x5254_5343u;
        public string Label { get; } = label;
        public string Extra { get; } = extra;
        public INavigator? CascadedNavigator { get; private set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out INavigator? next) && !ReferenceEquals(CascadedNavigator, next))
            {
                CascadedNavigator = next;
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
            };
            _ = b.OpenScrollView(in root, ScrollDirection.Vertical, true, selfId.Value, ScrollKey, InteractionFlags.Scrollable, 0);
            Style body = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(1400f), FlexShrink = 0f };
            _ = b.OpenBox(in body);
            Style txt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{Label}:{Extra}");
            b.CloseBox();
            b.CloseScrollView();
        }
    }

    private sealed class TabToggleShell : RaviaComponent
    {
        public bool ShowNavHost { get; set; } = true;
        public NavigationController? Nav { get; set; }
        public NavigationPlatformStyle PlatformStyle { get; set; } = NavigationPlatformStyle.Cupertino;
        public bool KeepMounted { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenBox(in root);
            if (ShowNavHost)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out NavHost? navHost, out ComponentId navId))
                {
                    navHost = new NavHost();
                    navId = b.MountChild(selfId, 1u, 0u, navHost);
                }

                bool changed = !ReferenceEquals(navHost.Controller, Nav) ||
                    navHost.PlatformStyle != PlatformStyle ||
                    navHost.KeepInactiveRoutesMounted != KeepMounted;
                navHost.Controller = Nav;
                navHost.PlatformStyle = PlatformStyle;
                navHost.KeepInactiveRoutesMounted = KeepMounted;
                b.RenderChild(navHost, navId, changed);
            }

            b.CloseBox();
        }
    }

    private sealed class SimpleBoxRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    [Fact]
    public void RouteRegistry_LiteralBeatsParam_And_ParsesQueryParams_ZeroReflection()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        Assert.Equal(3, registry.Count);

        Assert.True(registry.TryMatch("/items/featured", out var featuredFactory, out RouteParams featuredParams));
        var featured = Assert.IsType<ScrollableRoutePage>(featuredFactory(featuredParams));
        Assert.Equal("featured", featured.Label);

        Assert.True(registry.TryMatch("/items/42?tab=photos&id=ignored", out var itemFactory, out RouteParams itemParams));
        Assert.True(itemParams.TryGetInt("id", out int id));
        Assert.Equal(42, id);
        Assert.Equal("photos", itemParams.GetString("tab"));
        var item = Assert.IsType<ScrollableRoutePage>(itemFactory(itemParams));
        Assert.Equal("item:42", item.Label);
        Assert.Equal("photos", item.Extra);

        Assert.False(registry.TryMatch("/unknown/route", out _, out _));
    }

    [Fact]
    public async Task NavigationController_PushAsync_PopResult_And_PopToRoot_Cancel()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        using var nav = new NavigationController(registry, "/");
        Assert.Equal(1, nav.Depth);
        Assert.False(nav.CanPop);

        Task<NavResult<string>> t1 = nav.PushAsync<string>("/items/7", NavTransitionKind.None);
        Assert.Equal(2, nav.Depth);
        Assert.True(nav.CanPop);
        Assert.True(nav.Pop("saved"));

        NavResult<string> r1 = await t1;
        Assert.True(r1.IsCompleted);
        Assert.Equal("saved", r1.Value);

        Task<NavResult<int>> t2 = nav.PushAsync<int>("/items/8", NavTransitionKind.None);
        nav.Push("/items/9", NavTransitionKind.None);
        Assert.Equal(3, nav.Depth);
        nav.PopToRoot();
        Assert.Equal(1, nav.Depth);

        NavResult<int> r2 = await t2;
        Assert.False(r2.IsCompleted);
    }

    [Fact]
    public void NavHost_FactoryRemount_Survives_TabSwitch_And_KeepInactiveFalse()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        using var nav = new NavigationController(registry, "/");
        var shell = new TabToggleShell { Nav = nav, KeepMounted = false };
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var scene = new ComponentScene<TabToggleShell>(shell);
        var controller = new FrameLoopController(scene, arena, new SimpleBoxRenderer(ctx), ViewportMetrics.FromLogical(400f, 700f, 1f));

        _ = controller.StepIfDirty();
        nav.Push("/items/10", NavTransitionKind.None);
        _ = controller.StepIfDirty();

        // Tab switch unmounts NavHost completely, then remounts it — must NOT throw ComponentHost remount error.
        shell.ShowNavHost = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        shell.ShowNavHost = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Pop with KeepInactiveRoutesMounted = false remounts "/" freshly via factory.
        Assert.True(nav.Pop());
        _ = controller.StepIfDirty();
        Assert.Equal("/", nav.CurrentPath);
    }

    [Fact]
    public void NavHost_DisplayNone_Preserves_ScrollOffset_And_CupertinoSwipeBack_Works()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        using var nav = new NavigationController(registry, "/");
        var shell = new TabToggleShell { Nav = nav, PlatformStyle = NavigationPlatformStyle.Cupertino, KeepMounted = true };
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var scene = new ComponentScene<TabToggleShell>(shell);
        var controller = new FrameLoopController(scene, arena, new SimpleBoxRenderer(ctx), ViewportMetrics.FromLogical(400f, 700f, 1f));

        _ = controller.StepIfDirty();
        // Find mounted home page ComponentId and scroll it to 280 pt.
        ComponentId homeId = FindMountedScrollOwner(scene.Host);
        Assert.True(homeId.IsValid);
        scene.Host.ScrollStates.SetScrollOffset(homeId, ScrollableRoutePage.ScrollKey, 0f, 280f, scene.Host);
        _ = controller.StepIfDirty();

        // Push detail route and let push animation settle.
        nav.Push("/items/55");
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Scroll offset of occluded home route must still be 280 pt!
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(homeId, ScrollableRoutePage.ScrollKey, out _, out float savedY, out _, out _, out _, out _));
        Assert.Equal(280f, savedY, precision: 2);

        // Low-progress swipe (< 35%) with non-positive release velocity cancels smoothly without popping.
        var recognizer = new TouchScrollGestureRecognizer(controller);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 8f, 300f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 60f, 300f, 0.10));
        _ = controller.StepIfDirty();
        // Small slight backtrack before release ensures velocity is <= 0 regardless of host CPU timing.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 56f, 300f, 0.20));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 56f, 300f, 0.25));
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal("/items/55", nav.CurrentPath);

        // Swipe >= 35% (200 / 400 = 50%) pops back to "/" and settles with 0 active animations!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 8f, 300f, 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 220f, 300f, 1.05));
        _ = controller.StepIfDirty();
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 220f, 300f, 1.08));
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal("/", nav.CurrentPath);
        Assert.False(controller.HasActiveAnimations);
    }

    [Fact]
    public async Task NavigationController_Replace_PopWrongType_RouteParams_And_TransitionStyles()
    {
        var guid = Guid.NewGuid();
        var rp = new RouteParams(new[]
        {
            new RouteParam("id", "42"),
            new RouteParam("bad", "abc"),
            new RouteParam("uid", guid.ToString()),
        });
        Assert.Equal(3, rp.Count);
        Assert.Equal(3, rp.Span.Length);
        Assert.True(rp.TryGetInt("id", out int parsedId));
        Assert.Equal(42, parsedId);
        Assert.False(rp.TryGetInt("bad", out _));
        Assert.True(rp.TryGetGuid("uid", out Guid parsedGuid));
        Assert.Equal(guid, parsedGuid);
        Assert.False(rp.TryGetGuid("bad", out _));
        Assert.Equal("fallback", rp.GetString("missing", "fallback"));
        Assert.Equal(new RouteParam("a", "1"), new RouteParam("a", "1"));
        Assert.NotEqual(new RouteParam("a", "1"), new RouteParam("a", "2"));
        Assert.True(new RouteParam("a", "1").Equals((object)new RouteParam("a", "1")));
        Assert.Equal(new RouteParam("a", "1").GetHashCode(), new RouteParam("a", "1").GetHashCode());

        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        using var nav = new NavigationController(registry, "/");
        Assert.NotNull(nav.CurrentEntry);
        Assert.Single(nav.Entries);
        Assert.Same(registry, nav.Registry);
        Assert.False(nav.Pop()); // At root

        Task<NavResult<int>> pending = nav.PushAsync<int>("/items/10", NavTransitionKind.MaterialFadeUp);
        Assert.True(nav.CanPop);
        // Replace cancels the pending PushAsync task cleanly and swaps the top route.
        nav.Replace("/items/featured", NavTransitionKind.DesktopFadeSlide);
        NavResult<int> replacedRes = await pending;
        Assert.False(replacedRes.IsCompleted);
        Assert.Equal("/items/featured", nav.CurrentPath);
        Assert.Equal(2, nav.Depth);

        // Render with MaterialFadeUp and DesktopFadeSlide transitions.
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var shell = new TabToggleShell { Nav = nav, PlatformStyle = NavigationPlatformStyle.Material };
        var scene = new ComponentScene<TabToggleShell>(shell);
        var controller = new FrameLoopController(scene, arena, new SimpleBoxRenderer(ctx), ViewportMetrics.FromLogical(400f, 700f, 1f));
        _ = controller.StepIfDirty();

        nav.Push("/items/99", NavTransitionKind.MaterialFadeUp);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 100 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(nav.Pop());
        _ = controller.StepIfDirty();
        for (int f = 0; f < 100 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // DesktopFadeSlide transition path.
        nav.Push("/items/77", NavTransitionKind.DesktopFadeSlide);
        _ = controller.StepIfDirty();
        controller.TickAnimations(1f / 60f);
        _ = controller.StepIfDirty();
        Assert.True(nav.Pop());
        _ = controller.StepIfDirty();
        controller.TickAnimations(1f / 60f);
        _ = controller.StepIfDirty();

        // Unknown route throws InvalidOperationException cleanly.
        Assert.Throws<InvalidOperationException>(() => nav.Push("/does/not/exist"));
    }

    private static ComponentId FindMountedScrollOwner(ComponentHost host)
    {
        for (ushort i = 1; i <= 32; i++)
        {
            var probe = new ComponentId(i, 1);
            if (host.IsMounted(probe) && host.ScrollStates.TryGetMetrics(probe, ScrollableRoutePage.ScrollKey, out _, out _, out _, out _, out _, out _))
            {
                return probe;
            }
        }

        return ComponentId.None;
    }
}
