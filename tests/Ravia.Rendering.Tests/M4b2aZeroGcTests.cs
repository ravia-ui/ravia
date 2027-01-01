using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b2aZeroGcTests
{
    private sealed class ZeroGcPage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column, Padding = new Edges(12f, 12f, 12f, 12f) };
            _ = b.OpenBox(in root);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Zero-GC Route Page"u8);
            b.CloseBox();
        }
    }

    private sealed class ZeroGcM4b2aScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("a", "Explore", RaviaIcon.Home),
            new("b", "Spots", RaviaIcon.MapPin, BadgeCount: 2),
        ];

        private static readonly RaviaMenuItem[] s_menuItems =
        [
            new("one", "First", RaviaIcon.Edit),
            new("two", "Second", RaviaIcon.Share),
        ];

        private static readonly float[] s_detents = [0.22f, 0.50f, 0.88f];

        private static readonly RenderFragmentDelegate s_hostBody = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b2aScene)owner).RenderScaffold(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_scaffoldBody = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b2aScene)owner).RenderSplitAndNav(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_master = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b2aScene)owner).RenderMasterScroll(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_detail = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b2aScene)owner).RenderDetailNav(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_menuTrigger = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(36f), Height = Dimension.Px(36f) };
            _ = b.Box(in s);
        };

        private static readonly RenderFragmentDelegate s_sheetBody = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
            _ = b.Text(in t, "Sheet content"u8);
        };

        private static readonly RaviaCallbackDelegate<int> s_noopInt = static (_, _) => { };
        private static readonly RaviaCallbackDelegate<bool> s_noopBool = static (_, _) => { };
        private static readonly RaviaCallbackDelegate<string> s_noopString = static (_, _) => { };

        public OverlayController Overlays { get; }
        public NavigationController Nav { get; }
        public int DetentIndex { get; set; }
        public bool MenuOpen { get; set; }

        public ZeroGcM4b2aScene(OverlayController overlays, NavigationController nav)
        {
            Overlays = overlays;
            Nav = nav;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hostId))
            {
                host = new OverlayHost();
                hostId = b.MountChild(selfId, 1u, 0u, host);
            }

            host.Controller = Overlays;
            host.ChildContent = new RenderFragment(this, selfId, s_hostBody);
            b.RenderChild(host, hostId, paramsChanged: false, forceRender: true);
        }

        private void RenderScaffold(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out AdaptiveScaffold? scaffold, out ComponentId scaffoldId))
            {
                scaffold = new AdaptiveScaffold();
                scaffoldId = b.MountChild(selfId, 2u, 0u, scaffold);
            }

            scaffold.Destinations = s_destinations;
            scaffold.SelectedIndex = 0;
            scaffold.SelectedIndexChanged = new RaviaCallback<int>(this, s_noopInt);
            scaffold.Body = new RenderFragment(this, selfId, s_scaffoldBody);
            b.RenderChild(scaffold, scaffoldId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out BottomSheet? sheet, out ComponentId sheetId))
            {
                sheet = new BottomSheet();
                sheetId = b.MountChild(selfId, 3u, 0u, sheet);
            }

            sheet.IsVisible = true;
            sheet.Detents = s_detents;
            sheet.DetentIndex = DetentIndex;
            sheet.DetentIndexChanged = new RaviaCallback<int>(this, s_noopInt);
            sheet.ChildContent = new RenderFragment(this, selfId, s_sheetBody);
            b.RenderChild(sheet, sheetId, paramsChanged: false, forceRender: true);
        }

        private void RenderSplitAndNav(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 4u, 0u, out SplitView? split, out ComponentId splitId))
            {
                split = new SplitView();
                splitId = b.MountChild(selfId, 4u, 0u, split);
            }

            split.HasDetail = true;
            split.HasDetailChanged = new RaviaCallback<bool>(this, s_noopBool);
            split.Master = new RenderFragment(this, selfId, s_master);
            split.Detail = new RenderFragment(this, selfId, s_detail);
            b.RenderChild(split, splitId, paramsChanged: false, forceRender: true);
        }

        private void RenderMasterScroll(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenScrollView(in s, ScrollDirection.Vertical, true, selfId.Value, 900u, InteractionFlags.Scrollable, 1, 0, true, false, 64f, true, 120f);
            Style body = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(900f), FlexShrink = 0f };
            _ = b.Box(in body);
            b.CloseScrollView();
        }

        private void RenderDetailNav(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 5u, 0u, out NavHost? navHost, out ComponentId navId))
            {
                navHost = new NavHost();
                navId = b.MountChild(selfId, 5u, 0u, navHost);
            }

            navHost.Controller = Nav;
            navHost.PlatformStyle = NavigationPlatformStyle.Cupertino;
            b.RenderChild(navHost, navId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 6u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 6u, 0u, menu);
            }

            menu.IsOpen = MenuOpen;
            menu.IsOpenChanged = new RaviaCallback<bool>(this, s_noopBool);
            menu.Items = s_menuItems;
            menu.OnSelect = new RaviaCallback<string>(this, s_noopString);
            menu.Trigger = new RenderFragment(this, selfId, s_menuTrigger);
            b.RenderChild(menu, menuId, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class NativeLayoutRenderer(RaviaGpuContext ctx) : IFrameRenderer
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
    public void SteadyState_Render_And_ActiveVisualEffectMotion_AllocateZeroBytes_And_ZeroRelayouts()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var routes = new RouteRegistry()
            .Map("/", static _ => new ZeroGcPage())
            .Map("/next", static _ => new ZeroGcPage());
        using var nav = new NavigationController(routes, "/");
        using var overlays = new OverlayController();

        var root = new ZeroGcM4b2aScene(overlays, nav);
        var scene = new ComponentScene<ZeroGcM4b2aScene>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutRenderer(ctx), ViewportMetrics.FromLogical(1024f, 768f, 1f));

        // Open a manual snackbar, an open modal dialog, and an open <Menu>, then warm up initial mounts & JIT.
        root.MenuOpen = true;
        _ = overlays.ShowSnackbar(new SnackbarOptions("Zero-GC toast", Duration: TimeSpan.Zero));
        _ = overlays.ShowDialogAsync<int>(
            new DialogOptions("Zero-GC Dialog", ShowCloseButton: true),
            static () => new ZeroGcPage());
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();
        for (int w = 0; w < 60 && controller.HasActiveAnimations; w++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Start a Cupertino route push transition AND a persistent <BottomSheet> detent snap simultaneously!
        // Step 1 frame so the new route child is mounted and the scrim is already in the tree from frame 1.
        nav.Push("/next");
        root.DetentIndex = 1;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Capture layout solve count and heap allocation baseline during active VisualEffect motion
        // across NavHost transition + scrim, BottomSheet detent spring, open Dialog, open Menu, Snackbar, and ScrollView!
        ulong solvesBefore = ctx.LayoutSolveCount;
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 15; i++)
        {
            scene.Host.MarkComponentDirty(scene.RootId);
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        ulong solvesAfter = ctx.LayoutSolveCount;

        Assert.Equal(0L, deltaBytes);
        Assert.Equal(solvesBefore, solvesAfter);
    }
}
