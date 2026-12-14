using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6aSpaLinksTests
{
    private sealed class SimpleRoutePage : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "route"u8, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId) =>
            b.Text(selfId.Value, 1u, "text-sm"u8, "route"u8);
    }

    private sealed class CustomCardWrapper : RaviaComponent, IRaviaWebRenderable
    {
        [Parameter]
        public RenderFragment ChildContent { get; set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            ChildContent.Invoke(ref b);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, "card-shell"u8);
            RenderFragment frag = ChildContent;
            b.InvokeFragment(in frag);
            b.CloseElement();
        }
    }

    private sealed class SpaNavChromeHost : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate s_emptyNative = static (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => { };
        private static readonly WebRenderFragmentDelegate s_cardBodyWeb = static (object ownerObj, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            var self = (SpaNavChromeHost)ownerObj;
            // Inside CustomCardWrapper's fragment, child hint from CustomCardWrapper MUST NOT bleed into this NavLink!
            if (!b.TryGetChild<NavLink>(ownerId, 90u, 0u, out NavLink? innerNav, out ComponentId innerNavId))
            {
                innerNav = new NavLink();
                innerNavId = b.MountChild(ownerId, 90u, 0u, innerNav);
            }

            innerNav.To = "/docs";
            innerNav.Text = "Docs";
            innerNav.OnClick = self.DocsClickCallback;
            b.RenderChild(innerNav, innerNavId, paramsChanged: false, forceRender: true);
        };

        private static readonly WebRenderFragmentDelegate<bool> s_activeContentWeb = static (object _, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey, in bool isActive) =>
        {
            b.Text(ownerId.Value, RaviaKeys.Combine(700u, scopeKey), "text-sm"u8, isActive ? "ACTIVE-SLOT"u8 : "INACTIVE-SLOT"u8);
        };

        private static readonly RenderFragmentDelegate<bool> s_activeContentNative = static (object _, scoped ref FrameBuilder _, ComponentId _, uint _, in bool _) => { };

        public RaviaCallback DocsClickCallback { get; set; }
        public RaviaCallback SettingsClickCallback { get; set; }
        public bool IncludeActiveContentLink { get; set; }
        public bool IncludeDangerousLink { get; set; }
        public string DynamicPaddingText { get; set; } = string.Empty;

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "chrome"u8, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col gap-3"u8);

            // 1. Exact Home NavLink with explicit Class + ActiveClass.
            MountAndRenderNavLink(ref b, selfId, 10u, "/", "Home", exact: true, classHint: "nav-btn"u8, activeClass: "is-home-active", replace: false, disabled: false, default);

            // 2. CustomCardWrapper with Class="outer-card-only" containing an unstyled <NavLink To="/docs"> (verifies single-hop non-bleed!).
            if (!b.TryGetChild<CustomCardWrapper>(selfId, 20u, 0u, out CustomCardWrapper? card, out ComponentId cardId))
            {
                card = new CustomCardWrapper();
                cardId = b.MountChild(selfId, 20u, 0u, card);
            }

            var frag = new RenderFragment(this, selfId, s_emptyNative, 0u);
            b.RegisterWebFragment(in frag, s_cardBodyWeb);
            card.ChildContent = frag;
            b.SetNextChildClassHint("outer-card-only"u8);
            b.RenderChild(card, cardId, paramsChanged: false, forceRender: true);

            // 3. Replace Link to /settings.
            MountAndRenderLink(ref b, selfId, 30u, "/settings", "Settings", classHint: "replace-cls"u8, replace: true, disabled: false, SettingsClickCallback);

            // 4. Unmatched same-origin link (/unknown-route) for Path B1 no-op test.
            MountAndRenderLink(ref b, selfId, 40u, "/unknown-route", "Unknown", classHint: ReadOnlySpan<byte>.Empty, replace: false, disabled: false, default);

            // 5. Disabled Link.
            MountAndRenderLink(ref b, selfId, 50u, "/locked", "Locked", classHint: ReadOnlySpan<byte>.Empty, replace: false, disabled: true, default);

            // 6. External Link (must NOT carry data-ravia-link="1").
            MountAndRenderLink(ref b, selfId, 60u, "https://ravia.dev/guide", "External", classHint: ReadOnlySpan<byte>.Empty, replace: false, disabled: false, default);

            // 7. Optional ActiveContent<bool> NavLink.
            if (IncludeActiveContentLink)
            {
                if (!b.TryGetChild<NavLink>(selfId, 70u, 0u, out NavLink? activeSlotLink, out ComponentId activeSlotId))
                {
                    activeSlotLink = new NavLink();
                    activeSlotId = b.MountChild(selfId, 70u, 0u, activeSlotLink);
                }

                var activeFrag = new RenderFragment<bool>(this, selfId, s_activeContentNative, 0u);
                b.RegisterWebFragment(in activeFrag, s_activeContentWeb);
                activeSlotLink.To = "/docs";
                activeSlotLink.ActiveContent = activeFrag;
                b.RenderChild(activeSlotLink, activeSlotId, paramsChanged: false, forceRender: true);
            }

            // 8. Optional javascript: dangerous link (must neutralize href & omit data-ravia-link).
            if (IncludeDangerousLink)
            {
                MountAndRenderLink(ref b, selfId, 80u, "javascript:alert(1)", "Evil", classHint: ReadOnlySpan<byte>.Empty, replace: false, disabled: false, default);
            }

            if (!string.IsNullOrEmpty(DynamicPaddingText))
            {
                b.Text(selfId.Value, 99u, "text-xs"u8, $"{DynamicPaddingText}");
            }

            b.CloseElement();
        }

        private static void MountAndRenderNavLink(
            scoped ref WebTreeBuilder b,
            ComponentId selfId,
            uint callSiteId,
            string to,
            string text,
            bool exact,
            ReadOnlySpan<byte> classHint,
            string? activeClass,
            bool replace,
            bool disabled,
            RaviaCallback onClick)
        {
            if (!b.TryGetChild<NavLink>(selfId, callSiteId, 0u, out NavLink? nav, out ComponentId id))
            {
                nav = new NavLink();
                id = b.MountChild(selfId, callSiteId, 0u, nav);
            }

            nav.To = to;
            nav.Text = text;
            nav.Exact = exact;
            nav.ActiveClass = activeClass;
            nav.Replace = replace;
            nav.Disabled = disabled;
            nav.OnClick = onClick;
            if (!classHint.IsEmpty) b.SetNextChildClassHint(classHint);
            b.RenderChild(nav, id, paramsChanged: false, forceRender: true);
        }

        private static void MountAndRenderLink(
            scoped ref WebTreeBuilder b,
            ComponentId selfId,
            uint callSiteId,
            string to,
            string text,
            ReadOnlySpan<byte> classHint,
            bool replace,
            bool disabled,
            RaviaCallback onClick)
        {
            if (!b.TryGetChild<Link>(selfId, callSiteId, 0u, out Link? link, out ComponentId id))
            {
                link = new Link();
                id = b.MountChild(selfId, callSiteId, 0u, link);
            }

            link.To = to;
            link.Text = text;
            link.Replace = replace;
            link.Disabled = disabled;
            link.OnClick = onClick;
            if (!classHint.IsEmpty) b.SetNextChildClassHint(classHint);
            b.RenderChild(link, id, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class BlockingLeaveGuard : ICanDeactivate
    {
        public bool IsDirty { get; set; } = true;
        public bool CanDeactivateNow => !IsDirty;
        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(!IsDirty);
    }

    private sealed class RecordingHistoryInterop : IBrowserNavigationInterop
    {
        private readonly InMemoryBrowserInteropBridge _inner = new();

        public List<string> HistoryPushes { get; } = new();
        public List<string> HistoryReplaces { get; } = new();

        public bool IsSupported => _inner.IsSupported;
        public void CancelPendingOperation(int operationId) => _inner.CancelPendingOperation(operationId);

        public void HistoryPushState(string url, string title, int index)
        {
            HistoryPushes.Add(url);
            _inner.HistoryPushState(url, title, index);
        }

        public void HistoryReplaceState(string url, string title, int index)
        {
            HistoryReplaces.Add(url);
            _inner.HistoryReplaceState(url, title, index);
        }

        public void HistoryGo(int delta) => _inner.HistoryGo(delta);
        public string HistoryGetCurrentUrl() => _inner.HistoryGetCurrentUrl();
        public string GetFullLocationHref() => _inner.GetFullLocationHref();
        public void SetBeforeUnloadAttached(bool attached) => _inner.SetBeforeUnloadAttached(attached);
        public void BroadcastPost(string channelName, string message) => _inner.BroadcastPost(channelName, message);
        public void BroadcastClose(string channelName) => _inner.BroadcastClose(channelName);
        public ValueTask<string> PushSubscribeAsync(string vapidPublicKey) => _inner.PushSubscribeAsync(vapidPublicKey);
        public ValueTask<bool> PushUnsubscribeAsync() => _inner.PushUnsubscribeAsync();
        public IDisposable RegisterPopStateObserver(Action<string, int> callback) => _inner.RegisterPopStateObserver(callback);
        public IDisposable RegisterBroadcastObserver(string channelName, Action<string> callback) => _inner.RegisterBroadcastObserver(channelName, callback);
        public IDisposable RegisterDeepLinkObserver(string? channelName, Action<string, string?> callback) => _inner.RegisterDeepLinkObserver(channelName, callback);
    }

    // Must-Fail Matrix Row #5 + Nice-to-Have ActiveContent<bool> + CompactUtf8Slab preservation
    [Fact]
    public void SpaLinks_RootCascadeAnchorActiveRemoveAttrAndNonBleed()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new SimpleRoutePage());
        routes.Map("/docs", static _ => new SimpleRoutePage());
        routes.Map("/settings", static _ => new SimpleRoutePage());

        using var nav = new NavigationController(routes, initialPath: "/");
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, navigationController: nav);

        var root = new SpaNavChromeHost { IncludeActiveContentLink = true, IncludeDangerousLink = true };
        host.MountRoot(root);

        string html1 = backend.RenderHtmlSnapshot();

        // 1. Root INavigator cascaded into top-chrome NavLink -> Home is active with ActiveClass & aria-current="page".
        Assert.Contains("<a href=\"/\" data-ravia-link=\"1\" aria-current=\"page\" class=\"ravia-link nav-btn is-home-active\"", html1, StringComparison.Ordinal);
        // 2. Ancestor CustomCardWrapper Class="outer-card-only" MUST NOT bleed into inner /docs NavLink!
        Assert.Contains("<a href=\"/docs\" data-ravia-link=\"1\" class=\"ravia-link\"", html1, StringComparison.Ordinal);
        Assert.DoesNotContain("outer-card-only", html1, StringComparison.Ordinal);
        // 3. Replace, Disabled, External, Dangerous link attributes.
        Assert.Contains("<a href=\"/settings\" data-ravia-link=\"1\" data-ravia-replace=\"1\" class=\"ravia-link replace-cls\"", html1, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/locked\" data-ravia-link=\"1\" aria-disabled=\"true\" tabindex=\"-1\" class=\"ravia-link ravia-link-disabled\"", html1, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://ravia.dev/guide\" class=\"ravia-link\"", html1, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"https://ravia.dev/guide\" data-ravia-link=\"1\"", html1, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:alert(1)", html1, StringComparison.OrdinalIgnoreCase);
        // 4. ActiveContent<bool> renders INACTIVE-SLOT while at "/" and does NOT add .ravia-link-active.
        Assert.Contains("INACTIVE-SLOT", html1, StringComparison.Ordinal);

        // Navigate to /docs -> aria-current="page" moves via WebDomPatchOp.RemoveAttr from "/" to "/docs"!
        nav.Push("/docs");
        Assert.True(host.NeedsFrame);
        host.RenderFrame();
        string html2 = backend.RenderHtmlSnapshot();

        Assert.DoesNotContain("<a href=\"/\" data-ravia-link=\"1\" aria-current=\"page\"", html2, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/\" data-ravia-link=\"1\" class=\"ravia-link nav-btn\"", html2, StringComparison.Ordinal);
        // /docs has NO ActiveClass and NO ActiveContent -> receives WCAG-AA .ravia-link-active fallback!
        Assert.Contains("<a href=\"/docs\" data-ravia-link=\"1\" aria-current=\"page\" class=\"ravia-link ravia-link-active\"", html2, StringComparison.Ordinal);
        // ActiveContent<bool> link renders ACTIVE-SLOT WITHOUT .ravia-link-active!
        Assert.Contains("ACTIVE-SLOT", html2, StringComparison.Ordinal);

        // Trigger InMemoryWebDomBackend.CompactUtf8Slab() (> 48 KiB UTF-8 churn) and verify anchor Href slices survive intact!
        string bigPayload = new('x', 8192);
        for (int i = 0; i < 10; i++)
        {
            root.DynamicPaddingText = $"{i}:{bigPayload}";
            root.Refresh();
            host.RenderFrame();
        }

        Assert.True(backend.CompactionCount > 0, "Expected InMemoryWebDomBackend.CompactUtf8Slab() to run.");
        string postCompactHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("href=\"/docs\"", postCompactHtml, StringComparison.Ordinal);
        Assert.Contains("href=\"/settings\"", postCompactHtml, StringComparison.Ordinal);
        Assert.Contains("href=\"https://ravia.dev/guide\"", postCompactHtml, StringComparison.Ordinal);
    }

    // Must-Fail Matrix Row #6: History sync, Path B1 no-op, ICanDeactivate guard, pure IBrowserHistory mode, popstate echo suppression
    [Fact]
    public void SpaLinkClick_HistorySyncPathB1NoOpPureHistoryAndPopStateEchoGuard()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new SimpleRoutePage());
        routes.Map("/docs", static _ => new SimpleRoutePage());
        routes.Map("/settings", static _ => new SimpleRoutePage());

        using var nav = new NavigationController(routes, initialPath: "/");
        var interop = new RecordingHistoryInterop();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.UseBrowserHistory(interop);
        Assert.True(bridgeServices.TryGetService<BrowserHistoryBridge>(out BrowserHistoryBridge? history));
        Assert.NotNull(history);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridgeServices, nav);

        var root = new SpaNavChromeHost();
        host.MountRoot(root);

        // 1. Click /docs -> pushes route & pushes browser history!
        Assert.True(backend.TryFindAnchorByHref("/docs", out uint docsComp, out uint docsKey, out ushort docsSlot, out bool docsSpa, out bool docsReplace, out bool docsDisabled));
        Assert.True(docsSpa);
        Assert.False(docsReplace);
        Assert.False(docsDisabled);

        host.DispatchLinkClick(docsComp, docsKey, docsSlot, "/docs", replace: false);
        Assert.Equal("/docs", nav.CurrentPath);
        Assert.Equal("/docs", history.CurrentUrl);
        Assert.Equal(1, history.CurrentIndex);
        Assert.Single(interop.HistoryPushes);

        // 2. Path B1: clicking unmatched same-origin /unknown-route is a clean no-op (history untouched!).
        Assert.True(backend.TryFindAnchorByHref("/unknown-route", out uint unkComp, out uint unkKey, out ushort unkSlot, out _, out _, out _));
        host.DispatchLinkClick(unkComp, unkKey, unkSlot, "/unknown-route", replace: false);
        Assert.Equal("/docs", nav.CurrentPath);
        Assert.Equal("/docs", history.CurrentUrl);
        Assert.Single(interop.HistoryPushes);

        // 3. Blocking ICanDeactivate leave guard prevents Replace navigation AND history mutation!
        var leaveGuard = new BlockingLeaveGuard { IsDirty = true };
        nav.RegisterLeaveGuard(leaveGuard);

        Assert.True(backend.TryFindAnchorByHref("/settings", out uint setComp, out uint setKey, out ushort setSlot, out _, out bool setReplace, out _));
        Assert.True(setReplace);
        host.DispatchLinkClick(setComp, setKey, setSlot, "/settings", replace: true);
        Assert.Equal("/docs", nav.CurrentPath);
        Assert.Equal("/docs", history.CurrentUrl);
        Assert.Empty(interop.HistoryReplaces);

        // 4. Clean guard -> Replace succeeds and calls history.ReplaceState("/settings") without bumping index!
        leaveGuard.IsDirty = false;
        host.DispatchLinkClick(setComp, setKey, setSlot, "/settings", replace: true);
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.Equal("/settings", history.CurrentUrl);
        Assert.Equal(1, history.CurrentIndex);
        Assert.Single(interop.HistoryReplaces);

        // 5. Browser popstate back to "/" -> pops NavigationController cleanly with ZERO echo PushState/ReplaceState!
        int pushesBeforePop = interop.HistoryPushes.Count;
        int replacesBeforePop = interop.HistoryReplaces.Count;
        Assert.True(history.HandlePopState("/", targetIndex: 0));
        Assert.Equal("/", nav.CurrentPath);
        Assert.Equal(pushesBeforePop, interop.HistoryPushes.Count);
        Assert.Equal(replacesBeforePop, interop.HistoryReplaces.Count);

        // 6. Pure IBrowserHistory-only mode (no NavigationController): respects Disabled, PreventDuplicatePush, BeforeUnloadGuard, OnClick, Push/Replace!
        var pureInterop = new RecordingHistoryInterop();
        using var pureBridge = new RaviaBridgeServices();
        pureBridge.UseBrowserHistory(pureInterop);
        Assert.True(pureBridge.TryGetService<BrowserHistoryBridge>(out BrowserHistoryBridge? pureHistory));
        Assert.True(pureBridge.TryGetService<BeforeUnloadGuardBridge>(out BeforeUnloadGuardBridge? pureGuard));
        Assert.NotNull(pureHistory);
        Assert.NotNull(pureGuard);

        using var pureBackend = new InMemoryWebDomBackend();
        using var pureHost = new RaviaWebHost(pureBackend, pureBridge, navigationController: null);

        int clickCount = 0;
        var pureRoot = new SpaNavChromeHost
        {
            DocsClickCallback = new RaviaCallback(this, static _ => { }),
            SettingsClickCallback = new RaviaCallback(new Action(() => clickCount++), static obj => ((Action)obj)()),
        };
        pureHost.MountRoot(pureRoot);

        // Disabled link rejected.
        Assert.True(pureBackend.TryFindAnchorByHref("/locked", out uint lockComp, out uint lockKey, out ushort lockSlot, out _, out _, out bool lockDisabled));
        Assert.True(lockDisabled);
        Assert.False(pureHost.DispatchLinkClick(lockComp, lockKey, lockSlot, "/locked", replace: false));
        Assert.Empty(pureInterop.HistoryPushes);

        // Guard blocks pure history navigation.
        var explicitDirty = new BlockingLeaveGuard { IsDirty = true };
        pureGuard.RegisterGuard(explicitDirty);
        Assert.True(pureBackend.TryFindAnchorByHref("/docs", out uint pDocsComp, out uint pDocsKey, out ushort pDocsSlot, out _, out _, out _));
        Assert.False(pureHost.DispatchLinkClick(pDocsComp, pDocsKey, pDocsSlot, "/docs", replace: false));
        Assert.Empty(pureInterop.HistoryPushes);

        // Clean guard -> pushes /docs, then duplicate push to /docs is suppressed!
        explicitDirty.IsDirty = false;
        Assert.True(pureHost.DispatchLinkClick(pDocsComp, pDocsKey, pDocsSlot, "/docs", replace: false));
        Assert.Equal("/docs", pureHistory.CurrentUrl);
        Assert.Single(pureInterop.HistoryPushes);
        Assert.False(pureHost.DispatchLinkClick(pDocsComp, pDocsKey, pDocsSlot, "/docs", replace: false));
        Assert.Single(pureInterop.HistoryPushes);

        // Replace link invokes OnClick and calls ReplaceState.
        Assert.True(pureBackend.TryFindAnchorByHref("/settings", out uint pSetComp, out uint pSetKey, out ushort pSetSlot, out _, out _, out _));
        Assert.True(pureHost.DispatchLinkClick(pSetComp, pSetKey, pSetSlot, "/settings", replace: true));
        Assert.Equal(1, clickCount);
        Assert.Equal("/settings", pureHistory.CurrentUrl);
        Assert.Single(pureInterop.HistoryReplaces);
    }

    private sealed class ExplicitNavigatorOverShellHost : RaviaComponent, IRaviaWebRenderable
    {
        public required ShellNavigationController Shell { get; init; }
        public required NavigationController ExplicitNav { get; init; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "shell-host"u8, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            ShellNavigationController shellRef = Shell;
            using var shellScope = b.PushCascadingValue(selfId, 1u, 0u, in shellRef, name: null, isFixed: true);

            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col"u8);

            // <Link> with explicit Navigator overriding the cascaded Shell (no <NavLink> present!).
            if (!b.TryGetChild<Link>(selfId, 10u, 0u, out Link? link, out ComponentId linkId))
            {
                link = new Link();
                linkId = b.MountChild(selfId, 10u, 0u, link);
            }

            link.To = "/s2";
            link.Text = "Go S2";
            link.Navigator = ExplicitNav;
            b.RenderChild(link, linkId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild<Link>(selfId, 20u, 0u, out Link? replaceLink, out ComponentId replaceLinkId))
            {
                replaceLink = new Link();
                replaceLinkId = b.MountChild(selfId, 20u, 0u, replaceLink);
            }

            replaceLink.To = "/s3";
            replaceLink.Text = "Replace S3";
            replaceLink.Replace = true;
            replaceLink.Navigator = ExplicitNav;
            b.RenderChild(replaceLink, replaceLinkId, paramsChanged: false, forceRender: true);

            b.CloseElement();
        }
    }

    private sealed class DeferredAsyncLeaveGuard : ICanDeactivate
    {
        public TaskCompletionSource<bool> Pending { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsDirty { get; set; } = true;
        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
            new(Pending.Task);
    }

    // Round 1 Regression (Fix #5 & Fix #6):
    // - Explicit Navigator takes precedence over cascaded ShellNavigationController in DispatchLinkClick.
    // - RenderLink subscribes to its navigator even with zero <NavLink>s mounted.
    // - popstate with #hash normalizes _lastSyncedHistoryUrl so no spurious PushState fires.
    // - Rejected async Replace leave guard does NOT leave _pendingAsyncHistoryReplace sticky.
    [Fact]
    public async Task SpaLinkClick_ExplicitNavigatorOverridesCascadedShell_AndHashPopStateAndAsyncGuardReset()
    {
        var shellRoutes = new RouteRegistry();
        shellRoutes.Map("/a", static _ => new SimpleRoutePage(), new RouteOptions(BranchId: "branchA"));
        shellRoutes.Map("/b", static _ => new SimpleRoutePage(), new RouteOptions(BranchId: "branchB"));
        using var shell = new ShellNavigationController(
            shellRoutes,
            [new ShellBranch("branchA", "/a"), new ShellBranch("branchB", "/b")]);

        var standaloneRoutes = new RouteRegistry();
        standaloneRoutes.Map("/s1", static _ => new SimpleRoutePage());
        standaloneRoutes.Map("/s2", static _ => new SimpleRoutePage());
        standaloneRoutes.Map("/s3", static _ => new SimpleRoutePage());
        using var explicitNav = new NavigationController(standaloneRoutes, initialPath: "/s1");

        var interop = new RecordingHistoryInterop();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.UseBrowserHistory(interop);
        Assert.True(bridgeServices.TryGetService<BrowserHistoryBridge>(out BrowserHistoryBridge? history));
        Assert.NotNull(history);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridgeServices, navigationController: explicitNav);

        var root = new ExplicitNavigatorOverShellHost { Shell = shell, ExplicitNav = explicitNav };
        host.MountRoot(root);
        Assert.False(host.NeedsFrame);

        // 1. Clicking <Link Navigator="@explicitNav" To="/s2"> inside cascaded Shell MUST push /s2 to history!
        Assert.True(backend.TryFindAnchorByHref("/s2", out uint s2Comp, out uint s2Key, out ushort s2Slot, out _, out _, out _));
        host.DispatchLinkClick(s2Comp, s2Key, s2Slot, "/s2", replace: false);
        Assert.Equal("/s2", explicitNav.CurrentPath);
        Assert.Equal("/a", shell.ActiveController.CurrentPath);
        Assert.Equal("/s2", history.CurrentUrl);
        Assert.Single(interop.HistoryPushes);
        Assert.Equal("/s2", interop.HistoryPushes[0]);
        host.RenderFrame();
        Assert.False(host.NeedsFrame);

        // 2. popstate with #hash ("/s1#section") pops explicitNav to "/s1" and stores clean "/s1" in _lastSyncedHistoryUrl
        // so an unrelated shell notification does NOT emit a spurious PushState("/s1")!
        int pushesBeforePop = interop.HistoryPushes.Count;
        Assert.True(history.HandlePopState("/s1#section", targetIndex: 0));
        Assert.Equal("/s1", explicitNav.CurrentPath);
        Assert.True(shell.TrySelectBranchSync(1));
        Assert.Equal(pushesBeforePop, interop.HistoryPushes.Count);
        host.RenderFrame();

        // 3. Deferred async Replace guard that REJECTS must NOT leave _pendingAsyncHistoryReplacePath sticky
        // even for a subsequent Push to the EXACT SAME path ("/s3") after RenderFrame()!
        var asyncGuard = new DeferredAsyncLeaveGuard { IsDirty = true };
        explicitNav.RegisterLeaveGuard(asyncGuard);

        Assert.True(backend.TryFindAnchorByHref("/s3", out uint s3Comp, out uint s3Key, out ushort s3Slot, out _, out bool s3Replace, out _));
        Assert.True(s3Replace);
        host.DispatchLinkClick(s3Comp, s3Key, s3Slot, "/s3", replace: true);
        Assert.True(explicitNav.IsLeaveGuardPending);
        Assert.Empty(interop.HistoryReplaces);

        // Reject async leave guard and allow continuation to settle.
        asyncGuard.Pending.SetResult(false);
        await Task.Yield();
        await Task.Delay(25);
        Assert.False(explicitNav.IsLeaveGuardPending);
        Assert.Equal("/s1", explicitNav.CurrentPath);

        // RenderFrame() clears stale _pendingAsyncHistoryReplacePath since no guard is pending.
        host.Components.MarkComponentDirty(host.Components.RootId);
        host.RenderFrame();

        // Programmatic Push("/s3") (exact same path!) must call PushState, NOT ReplaceState!
        asyncGuard.IsDirty = false;
        int replacesBeforePush = interop.HistoryReplaces.Count;
        int pushesBeforeNext = interop.HistoryPushes.Count;
        explicitNav.Push("/s3");
        Assert.Equal(replacesBeforePush, interop.HistoryReplaces.Count);
        Assert.Equal(pushesBeforeNext + 1, interop.HistoryPushes.Count);
        Assert.Equal("/s3", interop.HistoryPushes[^1]);

        // Round 2 Regression (Fix #3): ShellNavigationController.ActiveController is STILL observed even when a root INavigator is present!
        host.RenderFrame();
        Assert.False(host.NeedsFrame);
        shell.ActiveController.Push("/a");
        Assert.True(host.NeedsFrame);

        // 4. Verify Link-only host (no NavigationController ctor arg, no NavLink) still observes Link's explicit navigator!
        using var linkOnlyBackend = new InMemoryWebDomBackend();
        using var linkOnlyHost = new RaviaWebHost(linkOnlyBackend);
        var linkOnlyRoot = new ExplicitNavigatorOverShellHost { Shell = shell, ExplicitNav = explicitNav };
        linkOnlyHost.MountRoot(linkOnlyRoot);
        Assert.False(linkOnlyHost.NeedsFrame);
        explicitNav.Push("/s3");
        Assert.True(linkOnlyHost.NeedsFrame);
    }
}
