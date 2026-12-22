using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Tests;

public sealed class M4b3NavigationGuardsAndShellTests
{
    private sealed class SimpleLayoutRenderer(RaviaGpuContext ctx) : IFrameRenderer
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

    private sealed class GuardedRoutePage(string label) : RaviaComponent, ICanDeactivate
    {
        public string Label { get; } = label;
        public bool IsDirty { get; set; }
        public Func<NavigationLeaveReason, CancellationToken, ValueTask<bool>>? OnLeaveAsync { get; set; }
        public List<NavigationLeaveReason> ObservedReasons { get; } = new();
        public int RenderCount { get; private set; }

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            ObservedReasons.Add(reason);
            if (!IsDirty)
            {
                return ValueTask.FromResult(true);
            }

            if (OnLeaveAsync is not null)
            {
                return OnLeaveAsync(reason, cancellationToken);
            }

            return ValueTask.FromResult(false);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in root);
            Style txt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{Label}");
            b.CloseBox();
        }
    }

    private sealed class DescendantGuardChild : RaviaComponent, ICanDeactivate
    {
        private INavigator? _nav;
        public bool IsDirty { get; set; }
        public bool AllowLeave { get; set; }
        public int GuardCalls { get; private set; }

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            GuardCalls++;
            return ValueTask.FromResult(!IsDirty || AllowLeave);
        }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out INavigator? nav) && !ReferenceEquals(_nav, nav))
            {
                _nav?.UnregisterLeaveGuard(this);
                _nav = nav;
                _nav?.RegisterLeaveGuard(this);
                return true;
            }

            return false;
        }

        public override void OnUnmount()
        {
            _nav?.UnregisterLeaveGuard(this);
            _nav = null;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) };
            _ = b.Box(in s);
        }
    }

    private sealed class ParentWithDescendantGuard : RaviaComponent
    {
        public DescendantGuardChild? Child { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out DescendantGuardChild? child, out ComponentId cid))
            {
                child = new DescendantGuardChild();
                cid = b.MountChild(selfId, 1u, 0u, child);
            }

            Child = child;
            b.RenderChild(child, cid, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class SplitViewBranchPage : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_master = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        };

        private static readonly RenderFragmentDelegate s_detail = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        };

        private static readonly RaviaCallbackDelegate<bool> s_onHasDetailChanged = static (owner, v) =>
        {
            var self = (SplitViewBranchPage)owner;
            self.HasDetail = v;
            self.StateHasChanged();
        };

        public bool HasDetail { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out SplitView? split, out ComponentId sid))
            {
                split = new SplitView();
                sid = b.MountChild(selfId, 1u, 0u, split);
            }

            bool changed = split.HasDetail != HasDetail;
            split.HasDetail = HasDetail;
            split.HasDetailChanged = new RaviaCallback<bool>(this, s_onHasDetailChanged);
            split.Master = new RenderFragment(this, selfId, s_master);
            split.Detail = new RenderFragment(this, selfId, s_detail);
            b.RenderChild(split, sid, changed);
        }
    }

    private sealed class NavHostRoot(NavigationController nav) : RaviaComponent
    {
        public NavigationPlatformStyle PlatformStyle { get; set; } = NavigationPlatformStyle.Cupertino;
        public bool KeepInactiveRoutesMounted { get; set; } = true;
        public bool IsActive { get; set; } = true;
        public NavHost? HostInstance { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out NavHost? host, out ComponentId hid))
            {
                host = new NavHost();
                hid = b.MountChild(selfId, 1u, 0u, host);
            }

            bool changed = !ReferenceEquals(host.Controller, nav) ||
                host.PlatformStyle != PlatformStyle ||
                host.KeepInactiveRoutesMounted != KeepInactiveRoutesMounted ||
                host.IsActive != IsActive;
            host.Controller = nav;
            host.PlatformStyle = PlatformStyle;
            host.KeepInactiveRoutesMounted = KeepInactiveRoutesMounted;
            host.IsActive = IsActive;
            HostInstance = host;
            b.RenderChild(host, hid, changed);
        }
    }

    private sealed class ShellScaffoldRoot(ShellNavigationController shell) : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("home", "Home", RaviaIcon.Home),
            new("spots", "Spots", RaviaIcon.MapPin),
            new("settings", "Settings", RaviaIcon.Settings),
        ];

        private static readonly RenderFragmentDelegate s_bodyThunk = static (owner, ref b, ownerId, _) =>
            ((ShellScaffoldRoot)owner).RenderBody(ref b, ownerId);

        public Func<int, ValueTask<bool>>? OnBeforeSelect { get; set; }
        public bool UseShellControllerOnScaffold { get; set; } = true;
        public int ManualSelectedIndex { get; set; }
        public int SelectedChangedCount { get; private set; }

        private static readonly RaviaCallbackDelegate<int> s_onSelectedChanged = static (owner, idx) =>
        {
            var self = (ShellScaffoldRoot)owner;
            self.ManualSelectedIndex = idx;
            self.SelectedChangedCount++;
            self.StateHasChanged();
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId sid))
            {
                scaffold = new AdaptiveScaffold();
                sid = b.MountChild(selfId, 1u, 0u, scaffold);
            }

            scaffold.Destinations = s_destinations;
            scaffold.ShellController = UseShellControllerOnScaffold ? shell : null;
            scaffold.SelectedIndex = ManualSelectedIndex;
            scaffold.SelectedIndexChanged = new RaviaCallback<int>(this, s_onSelectedChanged);
            scaffold.OnBeforeSelect = OnBeforeSelect;
            scaffold.Body = new RenderFragment(this, selfId, s_bodyThunk);
            b.RenderChild(scaffold, sid, paramsChanged: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out ShellNavHost? navHost, out ComponentId nid))
            {
                navHost = new ShellNavHost();
                nid = b.MountChild(selfId, 2u, 0u, navHost);
            }

            navHost.Controller = shell;
            navHost.PlatformStyle = NavigationPlatformStyle.Cupertino;
            navHost.PopOnEscape = true;
            b.RenderChild(navHost, nid, paramsChanged: false, forceRender: true);
        }
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 1000)
    {
        int elapsed = 0;
        while (!predicate() && elapsed < timeoutMs)
        {
            await Task.Delay(5);
            elapsed += 5;
        }
    }

    [Fact]
    public async Task ICanDeactivate_DirtyRoute_BlocksSwipeBack_InterceptsBack_And_GuardsMultiEntryRange()
    {
        GuardedRoutePage? rootPage = null;
        GuardedRoutePage? dirtyEditPage = null;
        GuardedRoutePage? cleanDetailPage = null;
        ParentWithDescendantGuard? descendantHost = null;

        var routes = new RouteRegistry()
            .Map("/", _ => rootPage = new GuardedRoutePage("root"))
            .Map("/edit", _ => dirtyEditPage = new GuardedRoutePage("edit") { IsDirty = true })
            .Map("/detail", _ => cleanDetailPage = new GuardedRoutePage("detail") { IsDirty = false })
            .Map("/nested-guard", _ => descendantHost = new ParentWithDescendantGuard());

        using var nav = new NavigationController(routes, "/");
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new NavHostRoot(nav) { PlatformStyle = NavigationPlatformStyle.Cupertino };
        var scene = new ComponentScene<NavHostRoot>(root);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(420f, 700f, 1f));

        // Mount root, push dirty edit route, render so NavHost attaches mounted route.
        _ = controller.StepIfDirty();
        nav.Push("/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();

        Assert.NotNull(rootPage);
        Assert.NotNull(dirtyEditPage);
        Assert.NotNull(root.HostInstance);
        Assert.False(nav.CanDeactivateNow);

        // 1. Dirty route immediately blocks iOS swipe-back without allocating or triggering prompt.
        Assert.False(root.HostInstance.CanBeginEdgePan(10f, 200f));

        // 2. Intercepts Back with re-entrancy protection (IsLeaveGuardPending).
        var pendingConfirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        dirtyEditPage.OnLeaveAsync = (_, _) => new ValueTask<bool>(pendingConfirm.Task);

        Assert.True(scene.Host.TryHandleBack());
        Assert.True(nav.IsLeaveGuardPending);
        Assert.Equal(2, nav.Depth);

        // Rapid duplicate Back press is absorbed while first confirm is pending.
        Assert.True(scene.Host.TryHandleBack());
        Assert.Single(dirtyEditPage.ObservedReasons);
        Assert.Equal(NavigationLeaveReason.Back, dirtyEditPage.ObservedReasons[0]);

        // Rejecting keeps route on stack.
        pendingConfirm.SetResult(false);
        await WaitUntilAsync(() => !nav.IsLeaveGuardPending);
        Assert.False(nav.IsLeaveGuardPending);
        Assert.Equal(2, nav.Depth);
        Assert.Equal("/edit", nav.CurrentPath);

        // 3. Push clean detail on top -> stack is [Root, DirtyEdit, CleanDetail].
        // Top is clean, so CanDeactivateNow is true, but CanDeactivateRangeNow(1) & (0) are false!
        nav.Push("/detail", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.NotNull(cleanDetailPage);
        Assert.True(nav.CanDeactivateNow);
        Assert.False(nav.CanDeactivateRangeNow(lowestIndex: 1));
        Assert.False(nav.CanDeactivateRangeNow(lowestIndex: 0));
        Assert.True(root.HostInstance.CanBeginEdgePan(10f, 200f));

        // 3a. Mid-swipe dirty guard: if top route becomes dirty while an edge-pan is active,
        // OnEdgePanUpdate / OnEdgePanEnd MUST cancel instead of bypassing ICanDeactivate!
        root.HostInstance.OnEdgePanUpdate(120f, 0f);
        cleanDetailPage.IsDirty = true;
        root.HostInstance.OnEdgePanEnd(250f, 600f, cancelled: false);
        Assert.Equal(3, nav.Depth);
        Assert.Equal("/detail", nav.CurrentPath);
        cleanDetailPage.IsDirty = false;

        // 3b. CanDeactivateRangeAsync(lowestIndex: 0, External) (used before ResetTo / deep-link)
        // MUST inspect dirty lower routes including root/edit rather than skipping them when top is clean!
        dirtyEditPage.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        Assert.False(await nav.CanDeactivateRangeAsync(lowestIndex: 0, NavigationLeaveReason.External));
        Assert.Contains(NavigationLeaveReason.External, dirtyEditPage.ObservedReasons);
        rootPage.IsDirty = true;
        rootPage.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        dirtyEditPage.OnLeaveAsync = static (_, _) => ValueTask.FromResult(true);
        Assert.False(await nav.CanDeactivateRangeAsync(lowestIndex: 0, NavigationLeaveReason.External));
        Assert.Contains(NavigationLeaveReason.External, rootPage.ObservedReasons);
        rootPage.IsDirty = false;

        // TryPopToRootAsync must inspect dirty lower route (DirtyEdit), NOT skip it!
        dirtyEditPage.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        Assert.False(await nav.TryPopToRootAsync());
        Assert.Equal(3, nav.Depth);
        Assert.Contains(NavigationLeaveReason.PopToRoot, dirtyEditPage.ObservedReasons);

        // Allowing PopToRoot pops all the way back to root.
        dirtyEditPage.OnLeaveAsync = static (_, _) => ValueTask.FromResult(true);
        Assert.True(await nav.TryPopToRootAsync());
        Assert.Equal(1, nav.Depth);
        Assert.Equal("/", nav.CurrentPath);

        // 4. Staleness guard: programmatic Pop() during an in-flight TryPopAsync prevents double-popping.
        nav.Push("/edit", NavTransitionKind.None);
        nav.Push("/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.Equal(3, nav.Depth);
        var staleTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        dirtyEditPage!.OnLeaveAsync = (_, _) => new ValueTask<bool>(staleTcs.Task);
        ValueTask<bool> stalePopTask = nav.TryPopAsync();
        Assert.True(nav.IsLeaveGuardPending);
        // External programmatic pop mutates stack version while prompt is pending.
        Assert.True(nav.Pop());
        Assert.Equal(2, nav.Depth);
        staleTcs.SetResult(true);
        Assert.False(await stalePopTask);
        Assert.Equal(2, nav.Depth);

        // 5. TryPopAsync<TResult>, TryReplaceAsync, and descendant RegisterLeaveGuard / UnregisterLeaveGuard.
        nav.PopToRoot();
        Task<NavResult<string>> modalPush = nav.PushAsync<string>("/nested-guard", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.NotNull(descendantHost?.Child);

        descendantHost.Child.IsDirty = true;
        descendantHost.Child.AllowLeave = false;
        Assert.False(nav.CanDeactivateNow);
        Assert.False(await nav.TryPopAsync("result-blocked"));
        Assert.False(await nav.TryReplaceAsync("/detail"));
        Assert.Equal(2, nav.Depth);

        descendantHost.Child.AllowLeave = true;
        Assert.True(await nav.TryPopAsync("saved-ok"));
        NavResult<string> popResult = await modalPush;
        Assert.True(popResult.IsCompleted);
        Assert.Equal("saved-ok", popResult.Value);
        Assert.Equal(1, nav.Depth);

        // 6. KeepInactiveRoutesMounted == false detaches unrendered lower routes from guard table.
        root.KeepInactiveRoutesMounted = false;
        nav.Push("/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.False(nav.CanDeactivateRangeNow(lowestIndex: 1));
        nav.Push("/detail", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        // Lower dirty route was detached when KeepInactiveRoutesMounted == false, so range is now clean.
        Assert.True(nav.CanDeactivateRangeNow(lowestIndex: 1));
    }

    [Fact]
    public async Task ShellNavigation_TabSwitch_BlockedByDirtyGuard_And_PreservesBranchStack()
    {
        GuardedRoutePage? homeEdit = null;
        SplitViewBranchPage? spotsSplit = null;

        var routes = new RouteRegistry()
            .Map("/", static _ => new GuardedRoutePage("home-root"), new RouteOptions(BranchId: "home"))
            .Map("/edit", _ => homeEdit = new GuardedRoutePage("home-edit") { IsDirty = true }, new RouteOptions(ParentPath: "/", BranchId: "home"))
            .Map("/spots", _ => spotsSplit = new SplitViewBranchPage { HasDetail = true }, new RouteOptions(BranchId: "spots"))
            .Map("/settings", static _ => new GuardedRoutePage("settings-root"), new RouteOptions(BranchId: "settings"));

        using var shell = new ShellNavigationController(
            routes,
            [
                new ShellBranch("home", "/"),
                new ShellBranch("spots", "/spots"),
                new ShellBranch("settings", "/settings"),
            ]);

        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ShellScaffoldRoot(shell);
        var scene = new ComponentScene<ShellScaffoldRoot>(root);
        // Use narrow phone viewport (390x844) so SplitView on Spots branch is in compact single-pane mode
        // and registers an IBackHandler!
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(390f, 844f, 1f));

        // Initial render mounts all 3 branches (Spots & Settings hidden under DisplayNone + PushSuppressInteraction).
        _ = controller.StepIfDirty();
        Assert.NotNull(spotsSplit);
        Assert.True(spotsSplit.HasDetail);

        // Drill into dirty /edit on Home branch.
        shell.ActiveController.Push("/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.NotNull(homeEdit);
        Assert.Equal(2, shell.GetBranchController(0).Depth);

        // 1. Switching branch is blocked when dirty guard rejects SwitchBranch.
        bool allowSwitch = false;
        homeEdit.OnLeaveAsync = (_, _) => ValueTask.FromResult(allowSwitch);
        Assert.False(shell.CanSelectBranchNow(1));
        Assert.False(shell.TrySelectBranchSync(1));
        Assert.False(await shell.TrySelectBranchAsync(1));
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Contains(NavigationLeaveReason.SwitchBranch, homeEdit.ObservedReasons);

        // 2. Hidden SplitView on inactive Spots branch MUST NOT hijack Back while Home is active!
        // Make homeEdit clean so Back pops Home cleanly without touching Spots' SplitView.HasDetail.
        homeEdit.IsDirty = false;
        Assert.True(scene.Host.TryHandleBack());
        _ = controller.StepIfDirty();
        Assert.Equal("/", shell.GetBranchController(0).CurrentPath);
        Assert.True(spotsSplit.HasDetail);

        // 3. Re-push /edit, confirm SwitchBranch, switch to Spots -> Home stack is preserved under DisplayNone!
        shell.GetBranchController(0).Push("/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        homeEdit!.IsDirty = true;
        homeEdit.OnLeaveAsync = static (_, _) => ValueTask.FromResult(true);
        Assert.True(await shell.TrySelectBranchAsync(1));
        Assert.Equal(1, shell.SelectedBranchIndex);
        _ = controller.StepIfDirty();

        // While Spots is active, Back goes to Spots' SplitView (closes detail) — NOT inactive Home NavHost!
        Assert.True(scene.Host.TryHandleBack());
        _ = controller.StepIfDirty();
        Assert.False(spotsSplit.HasDetail);
        Assert.Equal(2, shell.GetBranchController(0).Depth);
        Assert.Equal("/edit", shell.GetBranchController(0).CurrentPath);

        // Another Back when Spots is at root with HasDetail == false returns false (inactive Home NavHost does NOT hijack).
        Assert.False(scene.Host.TryHandleBack());
        Assert.Equal(2, shell.GetBranchController(0).Depth);

        // Switching back to Home restores preserved /edit route!
        Assert.True(shell.TrySelectBranchSync(0));
        _ = controller.StepIfDirty();
        Assert.Equal("/edit", shell.ActiveController.CurrentPath);

        // 4. AdaptiveScaffold OnBeforeSelect standalone guard (when ShellController is null).
        root.UseShellControllerOnScaffold = false;
        int guardCalls = 0;
        bool allowStandalone = false;
        root.OnBeforeSelect = _ =>
        {
            guardCalls++;
            return ValueTask.FromResult(allowStandalone);
        };
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Click second bottom-nav destination (approx x = 195, y = 812 on 390x844 phone viewport).
        Click(controller, 195f, 812f);
        await WaitUntilAsync(() => guardCalls == 1);
        Assert.Equal(1, guardCalls);
        Assert.Equal(0, root.ManualSelectedIndex);
        Assert.Equal(0, root.SelectedChangedCount);

        allowStandalone = true;
        Click(controller, 195f, 812f);
        await WaitUntilAsync(() => root.SelectedChangedCount == 1);
        Assert.Equal(1, root.ManualSelectedIndex);
        Assert.Equal(1, root.SelectedChangedCount);
    }

    [Fact]
    public async Task DeepLink_ParentFallback_SubstitutesParams_AnimatesPop_And_ValidatesAtMap()
    {
        // 1. Validation at Map time: missing placeholder, direct self-cycle, and indirect parent cycles throw ArgumentException.
        var badRegistry = new RouteRegistry();
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/locations/{locId}/employees/{empId}", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/locations/{missing}")));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/locations/{locId}", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/locations/{locId}")));

        // Indirect 2-cycle (/a -> /b -> /a), 3-cycle (/x -> /y -> /z -> /x), and parameterized 2-cycle must fail atomically at Map time.
        badRegistry.Map("/a", static _ => new GuardedRoutePage("a"), new RouteOptions(ParentPath: "/b"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/b", static _ => new GuardedRoutePage("b"), new RouteOptions(ParentPath: "/a")));
        Assert.False(badRegistry.CanMatch("/b")); // rejected route was not added

        badRegistry.Map("/x", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/y"));
        badRegistry.Map("/z", static _ => new GuardedRoutePage("z"), new RouteOptions(ParentPath: "/x"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/y", static _ => new GuardedRoutePage("y"), new RouteOptions(ParentPath: "/z")));
        Assert.False(badRegistry.CanMatch("/y"));

        badRegistry.Map("/orgs/{a}/left", static _ => new GuardedRoutePage("l"), new RouteOptions(ParentPath: "/orgs/{a}/right"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/orgs/{b}/right", static _ => new GuardedRoutePage("r"), new RouteOptions(ParentPath: "/orgs/{b}/left")));

        // Mixed literal + parameterized cycle (`/b/foo` -> `/a/foo` paired with `/a/{id}` -> `/b/{id}`) must fail in BOTH registration orders.
        var mixedOrder1 = new RouteRegistry();
        mixedOrder1.Map("/b/foo", static _ => new GuardedRoutePage("bf"), new RouteOptions(ParentPath: "/a/foo"));
        Assert.Throws<ArgumentException>(() =>
            mixedOrder1.Map("/a/{id}", static _ => new GuardedRoutePage("ai"), new RouteOptions(ParentPath: "/b/{id}")));
        Assert.False(mixedOrder1.CanMatch("/a/foo"));

        var mixedOrder2 = new RouteRegistry();
        mixedOrder2.Map("/a/{id}", static _ => new GuardedRoutePage("ai"), new RouteOptions(ParentPath: "/b/{id}"));
        Assert.Throws<ArgumentException>(() =>
            mixedOrder2.Map("/b/foo", static _ => new GuardedRoutePage("bf"), new RouteOptions(ParentPath: "/a/foo")));
        Assert.False(mixedOrder2.CanMatch("/b/foo"));

        // Acyclic literal shadowing a parameterized route must NOT false-positive.
        var acyclicShadow = new RouteRegistry()
            .Map("/", static _ => new GuardedRoutePage("root"))
            .Map("/items/all", static _ => new GuardedRoutePage("all"), new RouteOptions(ParentPath: "/"))
            .Map("/items/featured", static _ => new GuardedRoutePage("feat"), new RouteOptions(ParentPath: "/items/all"))
            .Map("/items/{id}", static _ => new GuardedRoutePage("item"), new RouteOptions(ParentPath: "/items/featured"));
        Assert.Equal(4, acyclicShadow.Count);

        // Acyclic registration on the same registry still succeeds (including literal overriding catch-all).
        badRegistry.Map("/b", static _ => new GuardedRoutePage("b-root"));
        Assert.True(badRegistry.CanMatch("/b"));

        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, Array.Empty<ShellBranch>()));
        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, [new ShellBranch("", "/")]));
        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, [new ShellBranch("dup", "/"), new ShellBranch("dup", "/")]));

        // 2. Register multi-level drill-in routes with ParentPath + BranchId, plus an unregistered ParentPath route.
        var routes = new RouteRegistry()
            .Map("/", static _ => new GuardedRoutePage("home"), new RouteOptions(BranchId: "home"))
            .Map("/locations", static _ => new GuardedRoutePage("locations"), new RouteOptions(BranchId: "locations"))
            .Map("/locations/{locId}", static p => new GuardedRoutePage("loc:" + p.GetString("locId")),
                new RouteOptions(ParentPath: "/locations", BranchId: "locations"))
            .Map("/locations/{locId}/employees/{empId}", static p => new GuardedRoutePage("emp:" + p.GetString("empId")),
                new RouteOptions(ParentPath: "/locations/{locId}", BranchId: "locations"))
            .Map("/orphan/{id}", static _ => new GuardedRoutePage("orphan"),
                new RouteOptions(ParentPath: "/does-not-exist/{id}", BranchId: "home"));

        // URL-encoding of special characters in ResolveParentPath.
        Assert.True(routes.TryMatch("/locations/new%20york%2Fny/employees/emp-9", out _, out RouteParams specialParams, out RouteOptions specialOpts));
        Assert.Equal("/locations/new%20york%2Fny", RouteRegistry.ResolveParentPath(specialOpts.ParentPath, specialParams));

        using var shell = new ShellNavigationController(
            routes,
            [
                new ShellBranch("home", "/"),
                new ShellBranch("locations", "/locations"),
            ]);

        Assert.Equal(0, shell.SelectedBranchIndex);

        // 3. Deep-link into /locations/loc-7/employees/emp-9 selects branch "locations" with Depth == 1.
        Assert.True(await shell.NavigateDeepLinkAsync("/locations/loc-7/employees/emp-9", NavTransitionKind.None));
        Assert.Equal(1, shell.SelectedBranchIndex);
        NavigationController locNav = shell.ActiveController;
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations/loc-7/employees/emp-9", locNav.CurrentPath);
        Assert.False(locNav.CanPop);
        Assert.True(locNav.CanNavigateBack);

        // 4. First NavigateBack animates Pop (upgrading None -> Auto!) to /locations/loc-7.
        Assert.True(locNav.NavigateBack());
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations/loc-7", locNav.CurrentPath);
        Assert.Equal(NavTransitionDirection.Pop, locNav.TransitionDirection);
        Assert.Equal(NavTransitionKind.Auto, locNav.ActiveTransitionKind);
        Assert.True(locNav.CanNavigateBack);

        // 5. Second NavigateBack falls back to /locations (root -> CanNavigateBack == false).
        Assert.True(locNav.NavigateBack());
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations", locNav.CurrentPath);
        Assert.False(locNav.CanNavigateBack);
        Assert.False(locNav.NavigateBack());

        // 6. Deep-linking into child when target branch is already on parent pushes smoothly onto stack!
        Assert.True(await shell.NavigateDeepLinkAsync("/locations/loc-42", NavTransitionKind.Auto));
        Assert.Equal(2, locNav.Depth);
        Assert.Equal("/locations/loc-42", locNav.CurrentPath);
        Assert.True(locNav.CanPop);

        // 7. Unregistered ParentPath yields HasValidParentFallback == false (CanNavigateBack == false, no crash).
        Assert.True(await shell.NavigateDeepLinkAsync("/orphan/99", NavTransitionKind.None));
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.False(shell.ActiveController.CanNavigateBack);
        Assert.False(shell.ActiveController.NavigateBack());
        Assert.False(await shell.NavigateDeepLinkAsync("/completely/unknown"));
    }

    [Fact]
    public async Task ShellNavigation_DeepLink_GuardsDirtyActiveAndLowerTargetRoutes_And_RejectsStaleBranchSwitch()
    {
        GuardedRoutePage? homeRoot = null;
        GuardedRoutePage? locRoot = null;
        GuardedRoutePage? locDirtyEdit = null;
        GuardedRoutePage? locCleanDetail = null;

        var routes = new RouteRegistry()
            .Map("/", _ => homeRoot = new GuardedRoutePage("home"), new RouteOptions(BranchId: "home"))
            .Map("/locations", _ => locRoot = new GuardedRoutePage("locations"), new RouteOptions(BranchId: "locations"))
            .Map("/locations/{locId}/edit", _ => locDirtyEdit = new GuardedRoutePage("loc-edit") { IsDirty = true },
                new RouteOptions(ParentPath: "/locations", BranchId: "locations"))
            .Map("/locations/{locId}/employees/{empId}", static p => new GuardedRoutePage("emp:" + p.GetString("empId")),
                new RouteOptions(ParentPath: "/locations/{locId}", BranchId: "locations"))
            .Map("/locations/{locId}", _ => locCleanDetail = new GuardedRoutePage("loc-detail"),
                new RouteOptions(ParentPath: "/locations", BranchId: "locations"));

        using var shell = new ShellNavigationController(
            routes,
            [
                new ShellBranch("home", "/"),
                new ShellBranch("locations", "/locations"),
            ]);

        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ShellScaffoldRoot(shell);
        var scene = new ComponentScene<ShellScaffoldRoot>(root);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(800f, 600f, 1f));

        // Mount both branches and build [locations, locDirtyEdit, locCleanDetail] on branch 1.
        _ = controller.StepIfDirty();
        NavigationController locNav = shell.GetBranchController(1);
        locNav.Push("/locations/loc-1/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        locNav.Push("/locations/loc-1", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.NotNull(homeRoot);
        Assert.NotNull(locRoot);
        Assert.NotNull(locDirtyEdit);
        Assert.NotNull(locCleanDetail);

        // 1. Deep-link from dirty Home branch -> blocked when Home rejects External leave guard.
        homeRoot.IsDirty = true;
        homeRoot.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        Assert.False(await shell.NavigateDeepLinkAsync("/locations/loc-9/employees/emp-3", NavTransitionKind.None));
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Contains(NavigationLeaveReason.External, homeRoot.ObservedReasons);

        // 2. Home allows leaving, but target branch has dirty lower route [locations, locDirtyEdit, locCleanDetail] ->
        // NavigateDeepLinkAsync MUST inspect target branch range (lowestIndex: 0) before ResetTo!
        homeRoot.OnLeaveAsync = static (_, _) => ValueTask.FromResult(true);
        locDirtyEdit.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        Assert.False(await shell.NavigateDeepLinkAsync("/locations/loc-9/employees/emp-3", NavTransitionKind.None));
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal(3, locNav.Depth);
        Assert.Contains(NavigationLeaveReason.External, locDirtyEdit.ObservedReasons);

        // 3. Guarded deep-link confirmation resets target stack [locations, locDirtyEdit, locCleanDetail] to deep-link root.
        var targetPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        locDirtyEdit.OnLeaveAsync = (_, _) => new ValueTask<bool>(targetPrompt.Task);
        ValueTask<bool> confirmedDeepLink = shell.NavigateDeepLinkAsync("/locations/loc-9/employees/emp-3", NavTransitionKind.None);
        Assert.True(shell.IsTransitionPending);
        // Duplicate deep-link while transition is pending is cleanly rejected.
        Assert.False(await shell.NavigateDeepLinkAsync("/locations/loc-9/employees/emp-4", NavTransitionKind.None));
        targetPrompt.SetResult(true);
        Assert.True(await confirmedDeepLink);
        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations/loc-9/employees/emp-3", locNav.CurrentPath);
        Assert.True(locNav.CanNavigateBack);

        // 4. Mid-await target mutation: while ActiveController (locations) is prompting, target branch (home)
        // navigates onto a dirty route so pushOnParent flips false -> target guard MUST still be evaluated!
        Assert.True(shell.TrySelectBranchSync(0));
        _ = controller.StepIfDirty();
        locNav.ResetTo("/locations", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.Equal("/locations", locNav.CurrentPath);

        // Home is dirty; target branch (locations) currently sits on "/locations" (parent of "/locations/loc-5"),
        // so initial pushOnParent would be true. While Home awaits confirmation, push dirty edit onto locations!
        var homePrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        homeRoot.IsDirty = true;
        homeRoot.OnLeaveAsync = (_, _) => new ValueTask<bool>(homePrompt.Task);
        ValueTask<bool> mutatingDeepLink = shell.NavigateDeepLinkAsync("/locations/loc-5", NavTransitionKind.None);
        locNav.Push("/locations/loc-1/edit", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        locDirtyEdit!.IsDirty = true;
        locDirtyEdit.OnLeaveAsync = static (_, _) => ValueTask.FromResult(false);
        homePrompt.SetResult(true);
        Assert.False(await mutatingDeepLink);
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal("/locations/loc-1/edit", locNav.CurrentPath);

        // 5. Mid-await active-branch stack mutation during target guard: if a new route is pushed onto
        // the active branch while the target branch's ResetTo guard is awaiting confirmation, commit MUST abort!
        homeRoot.IsDirty = false;
        var targetPrompt2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        locDirtyEdit.OnLeaveAsync = (_, _) => new ValueTask<bool>(targetPrompt2.Task);
        ValueTask<bool> activeMutatedDeepLink = shell.NavigateDeepLinkAsync("/locations/loc-9/employees/emp-3", NavTransitionKind.None);
        Assert.True(shell.IsTransitionPending);
        // Push a new route onto active Home branch while target guard is pending.
        shell.GetBranchController(0).Push("/", NavTransitionKind.None);
        targetPrompt2.SetResult(true);
        Assert.False(await activeMutatedDeepLink);
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal(2, shell.GetBranchController(0).Depth);
        Assert.Equal("/locations/loc-1/edit", locNav.CurrentPath);
    }
}
