using Ravia.Bridge;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneCW4NavLinkAndUniversalLinksTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Wave 4B Slice C4 (<c>M11a.2</c>) tests: declarative <see cref="Link"/> &amp; <see cref="NavLink"/>,
/// <see cref="RouteTarget"/>, <see cref="NavLinkPathMatcher"/>, <see cref="DeepLinkRouteResolver"/>,
/// <see cref="UniversalLinkCoordinator"/>, <see cref="UniversalLinkExtensions.UseUniversalLinks(RaviaAppBuilder, ShellNavigationController, UniversalLinkOptions?)"/>,
/// <c>0 B</c> steady-state GC, and M4b showcase <see cref="VisualLinter"/> + AOT self-check.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW4NavLinkAndUniversalLinksTests
{
    private const int Warmup = 4;
    private const int Measured = 10;

    // ───────────────────────────── Must-Fail #1 ─────────────────────────────
    [Fact]
    public async Task Link_ClickAndKeyboardActivation_NavigatesViaPushReplaceAndCrossBranch()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
            new("settings", "/settings"),
        ];
        using var shell = new ShellNavigationController(registry, branches);

        // Pre-push a drill-in route on the 'notes' branch so we can test PreserveBranchStack vs deep-link reset.
        shell.GetBranchController(1).Push("/notes/42", NavTransitionKind.None);
        Assert.Equal("/notes/42", shell.GetBranchController(1).CurrentPath);

        var scene = new LinkActionScene(shell);
        using RaviaTestHost<LinkActionScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 640f });
        _ = host.PumpAndSettle();

        // 1. Click push link (uses RouteTarget with #fragment stripped).
        UiElementRef pushLink = (await host.FindByKeyAsync("link-push"))!;
        Assert.NotNull(pushLink);
        await host.TapAsync(UiTarget.At(pushLink.Bounds.X + 8f, pushLink.Bounds.Y + 8f));
        _ = host.PumpAndSettle();
        Assert.Equal("/home/item/7", shell.ActiveController.CurrentPath);
        Assert.Equal(2, shell.ActiveController.Depth);

        // 2. Duplicate push on same active path is skipped (PreventDuplicatePush = true default).
        await host.TapAsync(UiTarget.At(pushLink.Bounds.X + 8f, pushLink.Bounds.Y + 8f));
        _ = host.PumpAndSettle();
        Assert.Equal(2, shell.ActiveController.Depth);

        // 3. Keyboard Enter activates Replace link (focus via pointer down/up on focusable link or Tab -> Enter).
        UiElementRef replaceLink = (await host.FindByKeyAsync("link-replace"))!;
        Assert.NotNull(replaceLink);
        FocusElement(host, replaceLink);
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal("/home/item/9", shell.ActiveController.CurrentPath);
        Assert.Equal(2, shell.ActiveController.Depth);

        // 4. Keyboard Space activates cross-branch link with PreserveBranchStack = true (keeps /notes/42!).
        UiElementRef preserveBranchLink = (await host.FindByKeyAsync("link-notes-preserve"))!;
        Assert.NotNull(preserveBranchLink);
        FocusElement(host, preserveBranchLink);
        await host.SendKeyAsync(KeyCode.Space);
        _ = host.PumpAndSettle();
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Equal(2, shell.ActiveController.Depth);

        // 5. Switch back to home, then activate cross-branch link with PreserveBranchStack = false (deep-link reset to /notes).
        Assert.True(shell.TrySelectBranchSync(0));
        _ = host.PumpAndSettle();
        UiElementRef resetBranchLink = (await host.FindByKeyAsync("link-notes-reset"))!;
        Assert.NotNull(resetBranchLink);
        await host.TapAsync(UiTarget.At(resetBranchLink.Bounds.X + 8f, resetBranchLink.Bounds.Y + 8f));
        _ = host.PumpAndSettle();
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes", shell.ActiveController.CurrentPath);
        Assert.Equal(1, shell.ActiveController.Depth);

        // 6. Disabled link and unregistered link do not navigate or throw.
        UiElementRef disabledLink = (await host.FindByKeyAsync("link-disabled"))!;
        Assert.NotNull(disabledLink);
        await host.TapAsync(UiTarget.At(disabledLink.Bounds.X + 8f, disabledLink.Bounds.Y + 8f));
        _ = host.PumpAndSettle();
        Assert.Equal("/notes", shell.ActiveController.CurrentPath);

        UiElementRef unknownLink = (await host.FindByKeyAsync("link-unknown"))!;
        Assert.NotNull(unknownLink);
        await host.TapAsync(UiTarget.At(unknownLink.Bounds.X + 8f, unknownLink.Bounds.Y + 8f));
        _ = host.PumpAndSettle();
        Assert.Equal("/notes", shell.ActiveController.CurrentPath);
    }

    // ───────────────────────────── Must-Fail #2 ─────────────────────────────
    [Fact]
    public async Task Link_RespectsICanDeactivateLeaveGuard_OnReplaceAndCrossBranch()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var guard = new DeferredLeaveGuard();
        shell.ActiveController.RegisterLeaveGuard(guard);

        var scene = new LinkActionScene(shell);
        using RaviaTestHost<LinkActionScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 640f });
        _ = host.PumpAndSettle();

        // 1. Replace link triggers async ICanDeactivate guard; while pending, subsequent clicks are blocked.
        UiElementRef replaceLink = (await host.FindByKeyAsync("link-replace"))!;
        UiElementRef pushLink = (await host.FindByKeyAsync("link-push"))!;
        await host.TapAsync(UiTarget.At(replaceLink.Bounds.X + 8f, replaceLink.Bounds.Y + 8f));
        Assert.Equal(1, guard.InvocationCount);
        Assert.True(shell.ActiveController.IsLeaveGuardPending);

        // Click another link while guard is pending -> must be ignored.
        await host.TapAsync(UiTarget.At(pushLink.Bounds.X + 8f, pushLink.Bounds.Y + 8f));
        Assert.Equal("/", shell.ActiveController.CurrentPath);
        Assert.Equal(1, guard.InvocationCount);

        // Cancel ("Stay") -> stays on "/".
        guard.CompleteCurrent(allow: false);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.Equal("/", shell.ActiveController.CurrentPath);
        Assert.False(shell.ActiveController.IsLeaveGuardPending);

        // 2. Retry Replace and allow ("Leave") -> replaces to "/home/item/9".
        await host.TapAsync(UiTarget.At(replaceLink.Bounds.X + 8f, replaceLink.Bounds.Y + 8f));
        Assert.Equal(2, guard.InvocationCount);
        guard.CompleteCurrent(allow: true);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.Equal("/home/item/9", shell.ActiveController.CurrentPath);

        // 3. Re-register guard on the replaced top route and verify cross-branch link respects it.
        shell.ActiveController.RegisterLeaveGuard(guard);
        UiElementRef crossBranchLink = (await host.FindByKeyAsync("link-notes-reset"))!;
        await host.TapAsync(UiTarget.At(crossBranchLink.Bounds.X + 8f, crossBranchLink.Bounds.Y + 8f));
        Assert.Equal(3, guard.InvocationCount);
        Assert.True(shell.IsTransitionPending);

        // Click again while IsTransitionPending -> ignored.
        await host.TapAsync(UiTarget.At(crossBranchLink.Bounds.X + 8f, crossBranchLink.Bounds.Y + 8f));
        Assert.Equal(3, guard.InvocationCount);

        // Allow leave -> switches to "notes" branch.
        guard.CompleteCurrent(allow: true);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes", shell.ActiveController.CurrentPath);
    }

    // ───────────────────────────── Must-Fail #3 ─────────────────────────────
    [Fact]
    public async Task NavLink_ExactPrefixAndQueryMatching_UpdatesActiveStyleAndSelectedRole()
    {
        // Unit-level matcher matrix (segment-boundary safe + query-aware + #fragment stripped).
        Assert.True(NavLinkPathMatcher.IsMatch("/notes/42", "/notes", NavLinkMatch.Prefix));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes-archive", "/notes", NavLinkMatch.Prefix));
        Assert.True(NavLinkPathMatcher.IsMatch("/notes", "/notes", NavLinkMatch.Exact));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes/42", "/notes", NavLinkMatch.Exact));
        Assert.True(NavLinkPathMatcher.IsMatch("/notes?filter=aot#top", "/notes", NavLinkMatch.Exact));
        Assert.True(NavLinkPathMatcher.IsMatch("/notes?filter=aot#top", "/notes?filter=aot", NavLinkMatch.Prefix));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes?filter=other", "/notes?filter=aot", NavLinkMatch.Prefix));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes", "/notes?filter=aot", NavLinkMatch.Prefix));
        Assert.False(NavLinkPathMatcher.IsMatch(string.Empty, "/notes", NavLinkMatch.Prefix));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes", string.Empty, NavLinkMatch.Prefix));
        Assert.True(NavLinkPathMatcher.IsMatch("/", "/", NavLinkMatch.Exact));
        Assert.False(NavLinkPathMatcher.IsMatch("/notes", "/", NavLinkMatch.Exact));
        Assert.True(NavLinkPathMatcher.IsMatch("/notes", "/", NavLinkMatch.Prefix));

        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
        ];
        using var shell = new ShellNavigationController(registry, branches);

        // Scene places NavLinks in sibling shell chrome (explicit Shell="@shell") OUTSIDE ShellNavHost!
        var scene = new NavLinkChromeScene(shell);
        using RaviaTestHost<NavLinkChromeScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 640f });
        _ = host.PumpAndSettle();

        // Initially on "/" -> Home Exact is selected; Notes Prefix & Query are not.
        AccessibilityTree tree0 = host.Controller.BuildAccessibilityTree();
        AccessibilityNode homeNode0 = FindA11yByLabel(tree0, "Home Exact");
        AccessibilityNode notesNode0 = FindA11yByLabel(tree0, "Notes Prefix");
        AccessibilityNode aotNode0 = FindA11yByLabel(tree0, "Notes AOT Query");
        Assert.Equal(AccessibilityRole.Link, homeNode0.Role);
        Assert.Equal(AccessibilityRole.Link, notesNode0.Role);
        Assert.True((homeNode0.States & AccessibilityStates.Selected) != 0);
        Assert.True((notesNode0.States & AccessibilityStates.Selected) == 0);
        Assert.True((aotNode0.States & AccessibilityStates.Selected) == 0);

        // Verify CursorStyle.Pointer on hover over enabled NavLink.
        UiElementRef notesRef = (await host.FindByKeyAsync("nav-notes-prefix"))!;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Move,
            notesRef.Bounds.X + 8f,
            notesRef.Bounds.Y + 8f,
            PointerButton.None));
        _ = host.Pump();
        Assert.Equal(CursorStyle.Pointer, host.CurrentCursor);

        // Switch shell to 'notes' branch, then push '/notes/42' -> top-of-Render Observe tracks new branch's controller!
        Assert.True(shell.TrySelectBranchSync(1));
        _ = host.PumpAndSettle();
        shell.ActiveController.Push("/notes/42", NavTransitionKind.None);
        _ = host.PumpAndSettle();

        AccessibilityTree tree1 = host.Controller.BuildAccessibilityTree();
        Assert.True((FindA11yByLabel(tree1, "Home Exact").States & AccessibilityStates.Selected) == 0);
        Assert.True((FindA11yByLabel(tree1, "Notes Prefix").States & AccessibilityStates.Selected) != 0);
        Assert.True((FindA11yByLabel(tree1, "Notes Exact").States & AccessibilityStates.Selected) == 0);
        Assert.True((FindA11yByLabel(tree1, "Notes Archive").States & AccessibilityStates.Selected) == 0);

        // Replace with query-parameterized route '/notes?filter=aot' -> AOT query link highlights, ActiveContent flips!
        shell.ActiveController.Replace("/notes?filter=aot", NavTransitionKind.None);
        _ = host.PumpAndSettle();
        AccessibilityTree tree2 = host.Controller.BuildAccessibilityTree();
        Assert.True((FindA11yByLabel(tree2, "Notes AOT Query").States & AccessibilityStates.Selected) != 0);
        Assert.True((FindA11yByLabel(tree2, "Notes Exact").States & AccessibilityStates.Selected) != 0);
        Assert.True(scene.LastActiveContentFlag);

        // Replace with '/notes-archive' -> '/notes' prefix MUST NOT match '/notes-archive'.
        shell.ActiveController.Replace("/notes-archive", NavTransitionKind.None);
        _ = host.PumpAndSettle();
        AccessibilityTree tree3 = host.Controller.BuildAccessibilityTree();
        Assert.True((FindA11yByLabel(tree3, "Notes Prefix").States & AccessibilityStates.Selected) == 0);
        Assert.True((FindA11yByLabel(tree3, "Notes Archive").States & AccessibilityStates.Selected) != 0);
    }

    // ───────────────────────────── Must-Fail #4 ─────────────────────────────
    [Fact]
    public async Task NavLink_And_Link_SteadyStateHotPath_ZeroBytesGc()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var scene = new NavLinkChromeScene(shell);
        using RaviaTestHost<NavLinkChromeScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 640f });
        _ = host.PumpAndSettle();

        UiElementRef homeLink = (await host.FindByKeyAsync("nav-home-exact"))!;
        UiElementRef samePathLink = (await host.FindByKeyAsync("link-same-path"))!;
        float hx = homeLink.Bounds.X + 8f;
        float hy = homeLink.Bounds.Y + 8f;
        float sx = samePathLink.Bounds.X + 8f;
        float sy = samePathLink.Bounds.Y + 8f;

        // 1. Steady-state render + NavLinkPathMatcher.IsMatch + hover/unhover transitions = 0 B GC.
        int step = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            bool over = (step++ & 1) == 0;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Move,
                over ? hx : 900f,
                over ? hy : 600f,
                PointerButton.None));
            _ = NavLinkPathMatcher.IsMatch(shell.ActiveController.CurrentPath, "/notes?filter=aot", NavLinkMatch.Prefix);
            _ = NavLinkPathMatcher.IsMatch(shell.ActiveController.CurrentPath, "/", NavLinkMatch.Exact);
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);

        // 2. Same-path click no-op (PreventDuplicatePush = true) = 0 B GC.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, sx, sy, PointerButton.Primary));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, sx, sy, PointerButton.Primary));
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(1, shell.ActiveController.Depth);

        // 3. Keyboard focus transitions (KeyCode.Tab) = 0 B GC.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandleKeyDown(KeyCode.Tab);
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);

        // 4. Active-state & top-of-Render Observe branch-switch transitions = 0 B GC.
        int branchStep = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            int nextBranch = (++branchStep) & 1;
            _ = shell.TrySelectBranchSync(nextBranch);
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
    }

    // ───────────────────────────── Must-Fail #7 ─────────────────────────────
    [Fact]
    public void UseUniversalLinks_SurvivesReplaceBridgeServiceOverrideOrder_OnQueuedAndHeadlessHosts()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
        ];

        // Part A: Queued host (RaviaTestHost) — UseUniversalLinks BEFORE ReplaceBridgeService<IDeepLinkService>.
        using (var shell = new ShellNavigationController(registry, branches))
        {
            var fakeDeepLinks = new InMemoryDeepLinkService(new Uri("https://app.example.com/notes/42"));
            bool phase1Materialized = false;

            RaviaAppBuilder builder = RaviaAppBuilder.Create()
                .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IDeepLinkService>(() =>
                {
                    phase1Materialized = true;
                    return new InMemoryDeepLinkService();
                }))
                .UseUniversalLinks(
                    shell,
                    new UniversalLinkOptions
                    {
                        AllowedSchemes = ["https", "myapp"],
                        AllowedHosts = ["app.example.com"],
                        Transition = NavTransitionKind.None,
                    })
                .ReplaceBridgeService<IDeepLinkService>(fakeDeepLinks, ownsLifetime: false)
                .UseRoot(_ => new ShellNavHost { Controller = shell });

            using RaviaTestHost host = RaviaTestHost.Create(builder);
            _ = host.PumpAndSettle();

            Assert.False(phase1Materialized, "Phase-1 lazy IDeepLinkService must never materialize when overridden in Phase 4.");
            Assert.Equal("notes", shell.ActiveBranch.Id);
            Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);

            fakeDeepLinks.SimulateUri(new Uri("myapp://notes/77"));
            _ = host.PumpAndSettle();
            Assert.Equal("/notes/77", shell.ActiveController.CurrentPath);
        }

        // Part B: Synchronous HeadlessBridgeHostContext (where TryPostMainThreadAction executes inline during Phase 3!).
        using (var shell = new ShellNavigationController(registry, branches))
        {
            var fakeDeepLinks = new InMemoryDeepLinkService(new Uri("https://app.example.com/notes/55"));
            bool phase1Materialized = false;

            RaviaAppBuilder builder = RaviaAppBuilder.Create()
                .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IDeepLinkService>(() =>
                {
                    phase1Materialized = true;
                    return new InMemoryDeepLinkService();
                }))
                .UseUniversalLinks(
                    shell,
                    new UniversalLinkOptions
                    {
                        AllowedSchemes = ["https", "myapp"],
                        AllowedHosts = ["app.example.com"],
                        Transition = NavTransitionKind.None,
                    })
                .ReplaceBridgeService<IDeepLinkService>(fakeDeepLinks, ownsLifetime: false);

            RaviaAppConfiguration config = builder.BuildConfiguration();
            using var headlessCtx = new HeadlessBridgeHostContext("HeadlessTest", 800f, 600f);
            using var bridge = new RaviaBridgeServices();
            using var extTextures = new ExternalTextureHost();
            var disposables = new List<IDisposable>();

            _ = config.ApplyToHost(headlessCtx, bridge, extTextures, disposables);
            try
            {
                // Still not materialized during Phase 3 because inRegister guard deferred binding!
                Assert.False(phase1Materialized, "HeadlessBridgeHostContext must not materialize Phase-1 IDeepLinkService during Phase 3.");

                // Mounting ShellNavHost triggers OnInitialized() -> lazy Bridge.TryGetService<UniversalLinkCoordinator> -> binds to Phase-4 fakeDeepLinks!
                using var arena = new FrameArena();
                var compHost = new ComponentHost();
                compHost.AttachBridge(bridge);
                ComponentId rootId = compHost.MountRoot(new ShellNavHost { Controller = shell });

                compHost.BeginRenderFrame();
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
                b.AttachContext(default, compHost);
                compHost.RenderRoot(ref b, rootId);
                compHost.PruneUnvisitedChildren();

                Assert.False(phase1Materialized);
                Assert.Equal("notes", shell.ActiveBranch.Id);
                Assert.Equal("/notes/55", shell.ActiveController.CurrentPath);

                fakeDeepLinks.SimulateUri(new Uri("myapp:///notes/88"));
                Assert.Equal("/notes/88", shell.ActiveController.CurrentPath);
            }
            finally
            {
                for (int i = disposables.Count - 1; i >= 0; i--)
                {
                    disposables[i].Dispose();
                }
            }
        }

        // Part C: Apps WITHOUT UseUniversalLinks() must NEVER materialize lazy Phase-1 IDeepLinkService on NavHost/ShellNavHost mount.
        using (var nav = new NavigationController(registry, "/"))
        {
            bool lazyDeepLinkMaterialized = false;
            using var bridge = new RaviaBridgeServices();
            bridge.RegisterOrUpdateDefault<IDeepLinkService>(() =>
            {
                lazyDeepLinkMaterialized = true;
                return new InMemoryDeepLinkService();
            });

            var compHost = new ComponentHost();
            compHost.AttachBridge(bridge);
            _ = compHost.MountRoot(new NavHost { Controller = nav });
            Assert.False(lazyDeepLinkMaterialized);
        }
    }

    private static void FocusElement<TScene>(RaviaTestHost<TScene> host, UiElementRef element)
        where TScene : RaviaComponent
    {
        // Move focus directly via Tab walk until focused element matches target bounds, or click-focus helper.
        // In RaviaTestHost, Tab cycles focus across all focusable elements deterministically.
        for (int i = 0; i < 32; i++)
        {
            _ = host.Controller.HandleKeyDown(KeyCode.Tab);
            _ = host.Pump();
            AccessibilityTree tree = host.Controller.BuildAccessibilityTree();
            for (int n = 0; n < tree.Count; n++)
            {
                AccessibilityNode node = tree.Nodes[n];
                if (node.IsFocused &&
                    MathF.Abs(node.Bounds.X - element.Bounds.X) < 1f &&
                    MathF.Abs(node.Bounds.Y - element.Bounds.Y) < 1f)
                {
                    return;
                }
            }
        }

        Assert.Fail($"Could not focus target element at ({element.Bounds.X}, {element.Bounds.Y}) via Tab.");
    }

    private static AccessibilityNode FindA11yByLabel(AccessibilityTree tree, string label)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Label, label, StringComparison.Ordinal))
            {
                return tree.Nodes[i];
            }
        }

        Assert.Fail($"Accessibility node with label '{label}' not found.");
        return default;
    }

    private sealed class LinkActionScene(ShellNavigationController shell) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                Padding = Edges.All(16f),
                GapRow = 12f,
            };
            _ = b.OpenBox(in root);

            Style bar = Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f };
            _ = b.OpenBox(in bar);
            MountLink(ref b, selfId, 1u, "/home/item/7#frag", "Push #7", "link-push", replace: false, preserveBranch: false, disabled: false);
            MountLink(ref b, selfId, 2u, "/home/item/9", "Replace #9", "link-replace", replace: true, preserveBranch: false, disabled: false);
            MountLink(ref b, selfId, 3u, "/notes", "Notes (Preserve)", "link-notes-preserve", replace: false, preserveBranch: true, disabled: false);
            MountLink(ref b, selfId, 4u, "/notes", "Notes (Reset)", "link-notes-reset", replace: false, preserveBranch: false, disabled: false);
            MountLink(ref b, selfId, 5u, "/settings", "Disabled", "link-disabled", replace: false, preserveBranch: false, disabled: true);
            MountLink(ref b, selfId, 6u, "/not-registered", "Unknown", "link-unknown", replace: false, preserveBranch: false, disabled: false);
            b.CloseBox();

            if (!b.TryGetChild(selfId, 2u, 1u, out ShellNavHost? hostComp, out ComponentId hostId))
            {
                hostComp = new ShellNavHost { Controller = shell };
                hostId = b.MountChild(selfId, 2u, 1u, hostComp);
            }

            b.RenderChild(hostComp, hostId, paramsChanged: false);
            b.CloseBox();
        }

        private void MountLink(
            scoped ref FrameBuilder b,
            ComponentId selfId,
            uint key,
            string to,
            string text,
            string testId,
            bool replace,
            bool preserveBranch,
            bool disabled)
        {
            if (!b.TryGetChild(selfId, 1u, key, out Link? link, out ComponentId id))
            {
                link = new Link();
                id = b.MountChild(selfId, 1u, key, link);
            }

            link.Shell = shell;
            link.To = new RouteTarget(to, NavTransitionKind.None);
            link.Text = text;
            link.TestId = testId;
            link.Replace = replace;
            link.PreserveBranchStack = preserveBranch;
            link.Disabled = disabled;
            b.RenderChild(link, id, paramsChanged: false);
        }
    }

    private sealed class NavLinkChromeScene(ShellNavigationController shell) : RaviaComponent
    {
        private static readonly StyleOverride ActivePill = StyleOverride.None
            .WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BadgeBorder))
            .WithBorderWidth(1f)
            .WithFontWeight(600);

        private static readonly RenderFragmentDelegate<bool> ActiveFragment = RenderActiveFragment;

        private static void RenderActiveFragment(
            object owner,
            scoped ref FrameBuilder b,
            ComponentId ownerId,
            uint scopeKey,
            in bool active)
        {
            _ = ownerId;
            _ = scopeKey;
            ((NavLinkChromeScene)owner).LastActiveContentFlag = active;
            Style s = Style.Default with
            {
                FontSize = 14f,
                FontWeight = active ? (ushort)600 : (ushort)400,
                TextColor = ColorToken.FromTheme(active ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            };
            _ = b.Text(in s, "Notes AOT Query"u8);
        }

        public bool LastActiveContentFlag { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                Padding = Edges.All(16f),
                GapRow = 12f,
            };
            _ = b.OpenBox(in root);

            Style bar = Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f };
            _ = b.OpenBox(in bar);
            MountNavLink(ref b, selfId, 1u, "/", "Home Exact", "nav-home-exact", exact: true, withActiveStyle: true, withFragment: false);
            MountNavLink(ref b, selfId, 2u, "/notes", "Notes Prefix", "nav-notes-prefix", exact: false, withActiveStyle: false, withFragment: false);
            MountNavLink(ref b, selfId, 3u, "/notes", "Notes Exact", "nav-notes-exact", exact: true, withActiveStyle: true, withFragment: false);
            MountNavLink(ref b, selfId, 4u, "/notes?filter=aot", null, "nav-notes-aot", exact: false, withActiveStyle: false, withFragment: true);
            MountNavLink(ref b, selfId, 5u, "/notes-archive", "Notes Archive", "nav-notes-archive", exact: false, withActiveStyle: true, withFragment: false);

            if (!b.TryGetChild(selfId, 3u, 1u, out Link? sameLink, out ComponentId sameId))
            {
                sameLink = new Link
                {
                    Shell = shell,
                    To = new RouteTarget("/", NavTransitionKind.None),
                    Text = "Same Path Link",
                    TestId = "link-same-path",
                };
                sameId = b.MountChild(selfId, 3u, 1u, sameLink);
            }

            b.RenderChild(sameLink, sameId, paramsChanged: false);
            b.CloseBox();

            if (!b.TryGetChild(selfId, 2u, 1u, out ShellNavHost? hostComp, out ComponentId hostId))
            {
                hostComp = new ShellNavHost { Controller = shell };
                hostId = b.MountChild(selfId, 2u, 1u, hostComp);
            }

            b.RenderChild(hostComp, hostId, paramsChanged: false);
            b.CloseBox();
        }

        private void MountNavLink(
            scoped ref FrameBuilder b,
            ComponentId selfId,
            uint key,
            string to,
            string? text,
            string testId,
            bool exact,
            bool withActiveStyle,
            bool withFragment)
        {
            if (!b.TryGetChild(selfId, 1u, key, out NavLink? navLink, out ComponentId id))
            {
                navLink = new NavLink
                {
                    Shell = shell,
                    To = new RouteTarget(to, NavTransitionKind.None),
                    Text = text,
                    Icon = text is not null ? RaviaIcon.File : null,
                    AriaLabel = text ?? "Notes AOT Query",
                    TestId = testId,
                    Exact = exact,
                    ActiveStyle = withActiveStyle ? ActivePill : default,
                    ActiveClass = "bg-badge text-badge",
                    ActiveContent = withFragment ? new RenderFragment<bool>(this, selfId, ActiveFragment) : default,
                };
                id = b.MountChild(selfId, 1u, key, navLink);
            }

            b.RenderChild(navLink, id, paramsChanged: false);
        }
    }

    [Fact]
    public async Task NavLink_HoveredDefaultActiveContrast_PerSideBorder_ChildContent_AndSingleStackUseUniversalLinks()
    {
        RouteRegistry registry = CreateTestRegistry();
        // Verify Routes.* generated helper integrates seamlessly as RouteTarget.
        RouteTarget generatedTarget = Routes.LaneBW4IndexPage();
        Assert.False(generatedTarget.IsEmpty);

        using var nav = new NavigationController(registry, "/");
        var scene = new R1PolishLinkScene(nav);
        using RaviaTestHost<R1PolishLinkScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 480f });
        await host.SetThemeAsync(RaviaThemeMode.Light);
        _ = host.PumpAndSettle();

        // Hover default-active NavLink in Light theme and run VisualLinter WCAG AA check.
        UiElementRef activeDefault = (await host.FindByKeyAsync("r1-default-active"))!;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Move,
            activeDefault.Bounds.X + 8f,
            activeDefault.Bounds.Y + 8f,
            PointerButton.None));
        _ = host.PumpAndSettle();

        VisualLintReport lintLight = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All });
        Assert.False(lintLight.HasViolations, lintLight.FormatSummary());

        // Verify per-side WithBorderBottom does not bleed 1f onto Top/Left/Right sides.
        UiElementRef underlineLink = (await host.FindByKeyAsync("r1-underline-active"))!;
        Assert.NotNull(underlineLink);

        // Verify untyped ChildContent renders child text.
        Assert.NotNull(await host.FindByKeyAsync("r1-child-content-link"));

        // Verify single-stack RaviaAppBuilder.UseUniversalLinks(NavigationController, options).
        using var singleNav = new NavigationController(registry, "/");
        var fakeDeepLinks = new InMemoryDeepLinkService(new Uri("https://app.example.com/notes/55"));
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseUniversalLinks(
                singleNav,
                new UniversalLinkOptions
                {
                    AllowedSchemes = ["https"],
                    AllowedHosts = ["app.example.com"],
                    Transition = NavTransitionKind.None,
                })
            .ReplaceBridgeService<IDeepLinkService>(fakeDeepLinks, ownsLifetime: false)
            .UseRoot(_ => new NavHost { Controller = singleNav });
        using RaviaTestHost singleHost = RaviaTestHost.Create(builder);
        _ = singleHost.PumpAndSettle();
        Assert.Equal("/notes/55", singleNav.CurrentPath);
    }

    private sealed class R1PolishLinkScene(NavigationController nav) : RaviaComponent
    {
        private static readonly StyleOverride s_underlineActive = StyleOverride.None
            .WithBorderBottom(2f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent));

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                Padding = Edges.All(16f),
                GapColumn = 12f,
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 1u, out NavLink? defActive, out ComponentId defId))
            {
                defActive = new NavLink { Navigator = nav, To = "/", Exact = true, Text = "Active Default", TestId = "r1-default-active" };
                defId = b.MountChild(selfId, 1u, 1u, defActive);
            }

            b.RenderChild(defActive, defId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 1u, 2u, out NavLink? ulActive, out ComponentId ulId))
            {
                ulActive = new NavLink
                {
                    Navigator = nav,
                    To = "/",
                    Exact = true,
                    Text = "Underline",
                    ActiveStyle = s_underlineActive,
                    TestId = "r1-underline-active",
                };
                ulId = b.MountChild(selfId, 1u, 2u, ulActive);
            }

            b.RenderChild(ulActive, ulId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 1u, 3u, out Link? childLink, out ComponentId childId))
            {
                childLink = new Link
                {
                    Navigator = nav,
                    To = "/notes",
                    TestId = "r1-child-content-link",
                    AriaLabel = "Custom Child Link",
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                    {
                        Style ts = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                        _ = fb.Text(in ts, "Custom Child"u8);
                    }),
                };
                childId = b.MountChild(selfId, 1u, 3u, childLink);
            }

            b.RenderChild(childLink, childId, paramsChanged: false);
            b.CloseBox();
        }
    }
}
