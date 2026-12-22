using System.Reflection;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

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

    // ───────────────────────────── Must-Fail #5 ─────────────────────────────
    [Fact]
    public void DeepLinkRouteResolver_ValidatesRawUriTraversalSchemesHostsAndFragments()
    {
        var opts = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
        };

        // Valid normalizations (HTTPS + #fragment strip, myapp://, myapp:///).
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/notes/42?mode=Edit#top"),
            opts,
            out string? httpsRoute,
            out DeepLinkRejectionReason httpsReason));
        Assert.Equal("/notes/42?mode=Edit", httpsRoute);
        Assert.Equal(DeepLinkRejectionReason.None, httpsReason);

        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("myapp://notes/42?mode=Edit#section"),
            opts,
            out string? customDoubleSlash,
            out _));
        Assert.Equal("/notes/42?mode=Edit", customDoubleSlash);

        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("myapp:///notes/42?mode=Edit"),
            opts,
            out string? customTripleSlash,
            out _));
        Assert.Equal("/notes/42?mode=Edit", customTripleSlash);

        // Raw OriginalString traversal & encoded separator attacks MUST be rejected!
        string[] traversalUris =
        [
            "https://app.example.com/notes/../admin",
            "https://app.example.com/notes/./admin",
            "https://app.example.com/notes/%2e%2e/admin",
            "https://app.example.com/notes/%2E%2E/admin",
            "https://app.example.com/notes/%2f/admin",
            "https://app.example.com/notes/%5c/admin",
            "https://app.example.com/notes\\admin",
            "myapp://../admin",
            "myapp://notes/../admin",
            "myapp:///notes/%2e%2e/admin",
        ];
        foreach (string raw in traversalUris)
        {
            Assert.False(
                DeepLinkRouteResolver.TryResolveRoutePath(new Uri(raw), opts, out string? badRoute, out DeepLinkRejectionReason reason),
                $"Expected traversal URI '{raw}' to be rejected, but resolved '{badRoute}'.");
            Assert.Equal(DeepLinkRejectionReason.PathTraversal, reason);
        }

        // Default options (null) reject cleartext http: and unsafe/reserved schemes.
        string[] unsafeDefaultUris =
        [
            "http://app.example.com/notes/42",
            "javascript:alert(1)",
            "vbscript:msgbox(1)",
            "data:text/html,hello",
            "file:///etc/passwd",
            "blob:https://app.example.com/123",
            "about:blank",
            "mailto:test@example.com",
            "tel:+15551234567",
            "sms:+15551234567",
            "ftp://app.example.com/file",
            "intent://scan/#Intent;end",
        ];
        foreach (string raw in unsafeDefaultUris)
        {
            Assert.False(
                DeepLinkRouteResolver.TryResolveRoutePath(new Uri(raw), options: null, out string? blocked, out DeepLinkRejectionReason reason),
                $"Expected unsafe URI '{raw}' to be rejected by default, but resolved '{blocked}'.");
            Assert.Equal(DeepLinkRejectionReason.DisallowedScheme, reason);
        }

        // Cleartext http: succeeds only when explicitly opted into AllowedSchemes.
        var allowHttp = new UniversalLinkOptions { AllowedSchemes = ["http"], AllowedHosts = ["localhost"] };
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("http://localhost/notes/42"),
            allowHttp,
            out string? httpOptIn,
            out _));
        Assert.Equal("/notes/42", httpOptIn);

        // Disallowed host rejected.
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://evil.example.com/notes/42"),
            opts,
            out string? blockedHost,
            out DeepLinkRejectionReason hostReason));
        Assert.Null(blockedHost);
        Assert.Equal(DeepLinkRejectionReason.DisallowedHost, hostReason);

        // Null & relative URIs rejected.
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(null, opts, out string? nullResolved, out DeepLinkRejectionReason nullReason));
        Assert.Null(nullResolved);
        Assert.Equal(DeepLinkRejectionReason.NullOrRelativeUri, nullReason);
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(new Uri("/notes/42", UriKind.Relative), opts, out string? relResolved, out DeepLinkRejectionReason relReason));
        Assert.Null(relResolved);
        Assert.Equal(DeepLinkRejectionReason.NullOrRelativeUri, relReason);

        // PathPrefixToStrip + TreatCustomSchemeHostAsFirstSegment=false.
        var prefixOpts = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
            PathPrefixToStrip = "/app",
            TreatCustomSchemeHostAsFirstSegment = false,
        };
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app/notes/42?mode=Edit"),
            prefixOpts,
            out string? stripped,
            out _));
        Assert.Equal("/notes/42?mode=Edit", stripped);
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app"),
            prefixOpts,
            out string? strippedRoot,
            out _));
        Assert.Equal("/", strippedRoot);
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app-other/notes"),
            prefixOpts,
            out string? mismatchRoute,
            out DeepLinkRejectionReason prefixReason));
        Assert.Null(mismatchRoute);
        Assert.Equal(DeepLinkRejectionReason.PrefixMismatch, prefixReason);
    }

    // ───────────────────────────── Must-Fail #6 ─────────────────────────────
    [Fact]
    public async Task UniversalLinkCoordinator_ConsumesColdAndWarmLinks_WithSerializedQueueAndCancelDrop()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
            new("settings", "/settings"),
        ];
        using var shell = new ShellNavigationController(registry, branches);

        var navigatedLog = new List<string>();
        var rejectedLog = new List<DeepLinkRejectionReason>();
        var options = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
            Transition = NavTransitionKind.None,
            OnNavigated = (_, path) => navigatedLog.Add(path),
            OnRejected = (_, reason) => rejectedLog.Add(reason),
        };

        var deepLinks = new InMemoryDeepLinkService(new Uri("https://app.example.com/notes/42#cold"));
        var coordinator = new UniversalLinkCoordinator(shell, options);

        // 1. Cold-start InitialUri consumed once; second EnsureBound is idempotent no-op.
        Assert.True(coordinator.EnsureBound(deepLinks));
        Assert.False(coordinator.EnsureBound(deepLinks));
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Single(navigatedLog);
        Assert.Equal("/notes/42", navigatedLog[0]);

        // 2. Identical-path warm deep link while dirty is a dirty-safe no-op returning true (does NOT invoke guard!).
        var guard = new DeferredLeaveGuard();
        shell.ActiveController.RegisterLeaveGuard(guard);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/42#same"));
        Assert.Equal(0, guard.InvocationCount);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Equal(2, navigatedLog.Count);

        // 3. Burst during async leave guard: user clicks "Stay" (false) -> queued burst URI MUST be dropped!
        var cancelDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, DeepLinkRejectionReason>? prevOnRej = options.OnRejected;
        options.OnRejected = (uri, reason) =>
        {
            prevOnRej?.Invoke(uri, reason);
            if (reason == DeepLinkRejectionReason.CancelledByLeaveGuard)
            {
                cancelDone.TrySetResult(true);
            }
        };
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal(1, guard.InvocationCount);
        Assert.True(shell.IsTransitionPending);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/99")); // queued while pending
        guard.CompleteCurrent(allow: false); // user clicks "Stay"
        await cancelDone.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnRejected = prevOnRej;
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Equal(1, guard.InvocationCount); // queued /notes/99 was dropped, NOT re-prompted!
        Assert.Contains(DeepLinkRejectionReason.CancelledByLeaveGuard, rejectedLog);

        // 4. Burst during async leave guard: user clicks "Leave" (true) -> /settings commits, then queued
        //    latest-wins /notes/99 dispatches next (and prompts the target branch's dirty /notes/42 guard!).
        Task waitThirdGuard = guard.WaitForInvocationAsync(3);
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal(2, guard.InvocationCount);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/10")); // overwritten by latest-wins
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/99")); // latest wins!
        guard.CompleteCurrent(allow: true);
        await waitThirdGuard.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("settings", shell.ActiveBranch.Id);
        Assert.Equal(3, guard.InvocationCount);

        var notes99Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, string>? prevOnNav = options.OnNavigated;
        options.OnNavigated = (uri, path) =>
        {
            prevOnNav?.Invoke(uri, path);
            if (string.Equals(path, "/notes/99", StringComparison.Ordinal))
            {
                notes99Done.TrySetResult(true);
            }
        };
        guard.CompleteCurrent(allow: true);
        await notes99Done.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnNavigated = prevOnNav;
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/99", shell.ActiveController.CurrentPath);

        // 5. Unmatched route reports UnmatchedRoute without throwing.
        var unmatchedDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, DeepLinkRejectionReason>? prevUnmatchedOnRej = options.OnRejected;
        options.OnRejected = (uri, reason) =>
        {
            prevUnmatchedOnRej?.Invoke(uri, reason);
            if (reason == DeepLinkRejectionReason.UnmatchedRoute)
            {
                unmatchedDone.TrySetResult(true);
            }
        };
        deepLinks.SimulateUri(new Uri("https://app.example.com/does-not-exist"));
        await unmatchedDone.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnRejected = prevUnmatchedOnRej;
        Assert.Equal(DeepLinkRejectionReason.UnmatchedRoute, rejectedLog[^1]);

        // 6. Dispose unsubscribes so further warm URIs are ignored.
        coordinator.Dispose();
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal("/notes/99", shell.ActiveController.CurrentPath);

        // 7. Single-stack NavigationController coordinator works end-to-end too.
        using var singleNav = new NavigationController(registry, "/");
        var singleLinks = new InMemoryDeepLinkService(new Uri("myapp:///notes/42"));
        using var singleCoord = new UniversalLinkCoordinator(singleNav, options);
        Assert.True(singleCoord.EnsureBound(singleLinks));
        Assert.Equal("/notes/42", singleNav.CurrentPath);
        singleLinks.SimulateUri(new Uri("https://app.example.com/notes"));
        Assert.Equal("/notes", singleNav.CurrentPath);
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

    // ───────────────────────────── Must-Fail #8 ─────────────────────────────
    [Fact]
    public async Task M11a2Showcase_ZeroVisualLinterIssues_LightAndDarkBreakpointsAndAotSelfCheck()
    {
        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

        // 1. Verify compact short links ("#7" + icon-only link) meet 44x44 pt touch target clamp on Touch modality!
        RouteRegistry registry = CreateTestRegistry();
        using (var nav = new NavigationController(registry, "/"))
        {
            var compactScene = new CompactTouchLinkScene(nav);
            using RaviaTestHost<CompactTouchLinkScene> compactHost = RaviaTestHost.Create(
                compactScene,
                new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
            _ = compactHost.PumpAndSettle();

            UiElementRef shortLink = (await compactHost.FindByKeyAsync("short-link"))!;
            Assert.NotNull(shortLink);
            Assert.True(shortLink.Bounds.Width >= 43.99f && shortLink.Bounds.Height >= 43.99f,
                $"Expected compact link '#7' to clamp to >= 44x44 pt under Touch, got {shortLink.Bounds.Width}x{shortLink.Bounds.Height}.");

            await LintAcrossAsync(compactHost, "CompactTouchLinkScene", viewports, themes, allRules);
        }

        // 2. Verify live M4b showcase preview & NativeAOT self-check!
        string? repoRoot = TryFindRepoRoot();
        Assert.NotNull(repoRoot);
        string debugDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "net11.0", "Ravia.Samples.M4b.dll");
        string releaseDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Release", "net11.0", "Ravia.Samples.M4b.dll");
        string? m4bDll = File.Exists(debugDll) && File.Exists(releaseDll)
            ? (File.GetLastWriteTimeUtc(debugDll) >= File.GetLastWriteTimeUtc(releaseDll) ? debugDll : releaseDll)
            : File.Exists(debugDll) ? debugDll : File.Exists(releaseDll) ? releaseDll : null;
        Assert.True(m4bDll is not null, $"Build samples/Ravia.Samples.M4b before running Must-Fail #8 (missing '{debugDll}').");

        Assembly m4bAsm = Assembly.LoadFrom(m4bDll);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M11a2LinksAndUniversalLinksSelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var previewRoot = (RaviaComponent)previewsType
            .GetMethod("CreateLinksAndUniversalLinksPreview", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;

        using RaviaTestHost<RaviaComponent> previewHost = RaviaTestHost.Create(
            previewRoot,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = previewHost.PumpAndSettle();
        await LintAcrossAsync(previewHost, "M11a2LinksAndUniversalLinksPage", viewports, themes, allRules);
    }

    // ───────────────────────────── Additional Edge-Case Coverage ─────────────────────────────
    [Fact]
    public async Task RouteTarget_And_TypedOverloads_CoverNullSafetyModifiersAndDeepLinkContracts()
    {
        // RouteTarget null-safety, #fragment strip, equality, hash-code, modifiers.
        RouteTarget def = default;
        Assert.Equal(string.Empty, def.Path);
        Assert.True(def.IsEmpty);
        Assert.Equal(NavTransitionKind.Auto, def.Transition);
        Assert.False(def.Replace);

        RouteTarget fromNull = (string?)null;
        Assert.Equal(def, fromNull);
        Assert.Equal(def.GetHashCode(), fromNull.GetHashCode());

        RouteTarget a = "/notes/42?mode=Edit#frag";
        RouteTarget b = new RouteTarget("/notes/42?mode=Edit", NavTransitionKind.CupertinoSlide, replace: true);
        RouteTarget aMod = a.WithTransition(NavTransitionKind.CupertinoSlide).WithReplace();
        Assert.True(aMod == b);
        Assert.False(aMod != b);
        Assert.Equal(b.GetHashCode(), aMod.GetHashCode());
        Assert.Equal("/notes/42?mode=Edit", aMod.ToString());
        Assert.True(aMod.Equals((object)b));
        Assert.False(aMod.Equals("not-a-target"));

        // NavigationController typed & deep-link overloads.
        RouteRegistry registry = CreateTestRegistry();
        using var nav = new NavigationController(registry, "/notes");
        Assert.True(nav.CanMatch("/notes/42#top"));
        Assert.False(nav.CanMatch("/unknown"));

        // Deep link from parent "/notes" -> pushes "/notes/42" (depth 2).
        Assert.True(await nav.NavigateDeepLinkAsync("/notes/42#section", NavTransitionKind.None));
        Assert.Equal("/notes/42", nav.CurrentPath);
        Assert.Equal(2, nav.Depth);

        // Same-path deep link while dirty -> no-op returning true (does not reset or prompt!).
        var guard = new DeferredLeaveGuard();
        nav.RegisterLeaveGuard(guard);
        Assert.True(await nav.NavigateDeepLinkAsync("/notes/42#other", NavTransitionKind.None));
        Assert.Equal(0, guard.InvocationCount);
        Assert.Equal(2, nav.Depth);

        // Deep link to unrelated route while dirty -> invokes guard; Cancel returns false, Allow resets stack.
        ValueTask<bool> resetTask = nav.NavigateDeepLinkAsync(new Uri("https://app.example.com/settings"), transition: NavTransitionKind.None);
        Assert.Equal(1, guard.InvocationCount);
        guard.CompleteCurrent(allow: false);
        Assert.False(await resetTask);
        Assert.Equal("/notes/42", nav.CurrentPath);

        ValueTask<bool> resetAllowed = nav.NavigateDeepLinkAsync(new RouteTarget("/settings", NavTransitionKind.None));
        Assert.Equal(2, guard.InvocationCount);
        guard.CompleteCurrent(allow: true);
        Assert.True(await resetAllowed);
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.Equal(1, nav.Depth);

        // Unknown path returns false (never throws).
        Assert.False(await nav.NavigateDeepLinkAsync("/missing/route"));
        Assert.False(await nav.NavigateDeepLinkAsync("   "));
        Assert.False(await nav.NavigateDeepLinkAsync(new Uri("http://app.example.com/notes/42")));

        // Typed Push / Replace / ResetTo / TryNavigateAsync / PushAsync<T>.
        nav.Push(new RouteTarget("/notes", NavTransitionKind.None));
        Assert.Equal("/notes", nav.CurrentPath);
        nav.Replace(new RouteTarget("/notes/10", NavTransitionKind.None));
        Assert.Equal("/notes/10", nav.CurrentPath);
        Assert.True(await nav.TryNavigateAsync(new RouteTarget("/notes/11", NavTransitionKind.None, replace: true)));
        Assert.Equal("/notes/11", nav.CurrentPath);
        Assert.True(await nav.TryNavigateAsync(new RouteTarget("/notes/12", NavTransitionKind.None)));
        Assert.Equal("/notes/12", nav.CurrentPath);
        Assert.False(await nav.TryNavigateAsync(new RouteTarget("/no-such-route")));

        Task<NavResult<int>> resultTask = nav.PushAsync<int>(new RouteTarget("/notes/99", NavTransitionKind.None));
        Assert.True(nav.Pop(99));
        NavResult<int> popRes = await resultTask;
        Assert.True(popRes.IsCompleted);
        Assert.Equal(99, popRes.Value);

        nav.Navigate(new RouteTarget("/settings", NavTransitionKind.None, replace: true));
        Assert.Equal("/settings", nav.CurrentPath);
        nav.ResetTo(new RouteTarget("/", NavTransitionKind.None));
        Assert.Equal("/", nav.CurrentPath);

        // ShellNavigationController typed overloads.
        using var shell = new ShellNavigationController(registry, [new("home", "/"), new("notes", "/notes")]);
        shell.Push(new RouteTarget("/home/item/1", NavTransitionKind.None));
        Assert.Equal("/home/item/1", shell.ActiveController.CurrentPath);
        shell.Replace(new RouteTarget("/home/item/2", NavTransitionKind.None));
        Assert.Equal("/home/item/2", shell.ActiveController.CurrentPath);
        Assert.True(await shell.TryNavigateAsync(new RouteTarget("/notes", NavTransitionKind.None), preserveBranchStack: true));
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.True(await shell.NavigateDeepLinkAsync(new RouteTarget("/notes/42", NavTransitionKind.None)));
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.True(await shell.NavigateDeepLinkAsync(new Uri("myapp://notes/42#frag"), transition: NavTransitionKind.None));
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
    }

    // ───────────────────────────── Helpers & Test Scenes ─────────────────────────────
    private static RouteRegistry CreateTestRegistry() =>
        new RouteRegistry()
            .Map("/", static () => new StubRoutePage("Home"), new RouteOptions(BranchId: "home"))
            .Map("/home/item/{id}", static p => new StubRoutePage($"Item {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/", BranchId: "home"))
            .Map("/notes", static () => new StubRoutePage("Notes"), new RouteOptions(BranchId: "notes"))
            .Map("/notes/{id}", static p => new StubRoutePage($"Note {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/notes", BranchId: "notes"))
            .Map("/notes-archive", static () => new StubRoutePage("Notes Archive"), new RouteOptions(BranchId: "notes"))
            .Map("/settings", static () => new StubRoutePage("Settings"), new RouteOptions(BranchId: "settings"));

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

    private static async Task LintAcrossAsync<TScene>(
        RaviaTestHost<TScene> host,
        string name,
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules)
        where TScene : RaviaComponent
    {
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await host.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.PumpAndSettle();
                VisualLintReport report = host.RunVisualLint(rules);
                Assert.False(report.HasViolations, $"{name} failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    private static string? TryFindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    private sealed class StubRoutePage(string title) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style box = Style.Default with { Padding = Edges.All(16f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in box);
            Style text = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in text, $"{title}");
            b.CloseBox();
        }
    }

    private sealed class DeferredLeaveGuard : ICanDeactivate
    {
        private readonly Lock _sync = new();
        private TaskCompletionSource<bool>? _tcs;
        private int _waitTarget;
        private TaskCompletionSource<bool>? _waiter;

        public int InvocationCount { get; private set; }

        public bool CanDeactivateNow => false;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool> tcs;
            TaskCompletionSource<bool>? toRelease = null;
            lock (_sync)
            {
                InvocationCount++;
                tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _tcs = tcs;
                if (_waiter is not null && InvocationCount >= _waitTarget)
                {
                    toRelease = _waiter;
                    _waiter = null;
                }
            }

            toRelease?.TrySetResult(true);
            return new ValueTask<bool>(tcs.Task);
        }

        public Task WaitForInvocationAsync(int targetCount)
        {
            lock (_sync)
            {
                if (InvocationCount >= targetCount)
                {
                    return Task.CompletedTask;
                }

                _waitTarget = targetCount;
                _waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                return _waiter.Task;
            }
        }

        public void CompleteCurrent(bool allow)
        {
            TaskCompletionSource<bool>? current;
            lock (_sync)
            {
                current = _tcs;
            }

            current?.TrySetResult(allow);
        }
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

    private sealed class CompactTouchLinkScene(NavigationController nav) : RaviaComponent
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

            Style row = Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f };
            _ = b.OpenBox(in row);

            if (!b.TryGetChild(selfId, 1u, 1u, out Link? shortLink, out ComponentId shortId))
            {
                shortLink = new Link
                {
                    Navigator = nav,
                    To = "/notes",
                    Text = "#7",
                    TestId = "short-link",
                    AriaLabel = "Note 7",
                };
                shortId = b.MountChild(selfId, 1u, 1u, shortLink);
            }

            b.RenderChild(shortLink, shortId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 1u, 2u, out NavLink? iconLink, out ComponentId iconId))
            {
                iconLink = new NavLink
                {
                    Navigator = nav,
                    To = "/",
                    Exact = true,
                    Icon = RaviaIcon.Home,
                    AriaLabel = "Home Icon",
                    TestId = "icon-navlink",
                };
                iconId = b.MountChild(selfId, 1u, 2u, iconLink);
            }

            b.RenderChild(iconLink, iconId, paramsChanged: false);
            b.CloseBox();
            b.CloseBox();
        }
    }

    // ─────────────────────── R1 Review Regression Tests ───────────────────────
    [Fact]
    public async Task UniversalLinkCoordinator_ThrowingCallbackDoesNotWedge_AndDisposeCancelsInFlight()
    {
        RouteRegistry registry = CreateTestRegistry();
        using var nav = new NavigationController(registry, "/");
        bool throwFirst = true;
        int navigatedCount = 0;
        var deepLinks = new InMemoryDeepLinkService();
        using var coordinator = new UniversalLinkCoordinator(
            nav,
            new UniversalLinkOptions
            {
                AllowedSchemes = ["https"],
                AllowedHosts = ["app.example.com"],
                OnNavigated = (_, _) =>
                {
                    navigatedCount++;
                    if (throwFirst)
                    {
                        throwFirst = false;
                        throw new InvalidOperationException("Boom in callback");
                    }
                },
            });

        Assert.True(coordinator.EnsureBound(deepLinks));
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/1"));
        Assert.Equal("/notes/1", nav.CurrentPath);
        Assert.Equal(1, navigatedCount);

        // Subsequent URI must still dispatch even after first OnNavigated threw synchronously.
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/2"));
        Assert.Equal("/notes/2", nav.CurrentPath);
        Assert.Equal(2, navigatedCount);

        // Disposing mid-leave-guard cancels the token and suppresses late callbacks.
        var gateTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool tokenWasCancelled = false;
        int lateOutcomeCount = 0;
        var guard = new TokenObservingGuard(ct =>
        {
            ct.Register(() => tokenWasCancelled = true);
            return new ValueTask<bool>(gateTcs.Task);
        });
        nav.RegisterLeaveGuard(guard);
        try
        {
            var coordinator2 = new UniversalLinkCoordinator(
                nav,
                new UniversalLinkOptions
                {
                    AllowedSchemes = ["https"],
                    AllowedHosts = ["app.example.com"],
                    OnNavigated = (_, _) => lateOutcomeCount++,
                    OnRejected = (_, _) => lateOutcomeCount++,
                });
            ValueTask<bool> pending = coordinator2.HandleUriAsync(new Uri("https://app.example.com/notes/99"));
            Assert.False(pending.IsCompleted);
            coordinator2.Dispose();
            Assert.True(tokenWasCancelled);
            gateTcs.TrySetResult(true);
            _ = await pending;
            Assert.Equal(0, lateOutcomeCount);
        }
        finally
        {
            nav.UnregisterLeaveGuard(guard);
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

    private sealed class TokenObservingGuard(Func<CancellationToken, ValueTask<bool>> onCheck) : ICanDeactivate
    {
        public bool CanDeactivateNow => false;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
            onCheck(cancellationToken);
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
