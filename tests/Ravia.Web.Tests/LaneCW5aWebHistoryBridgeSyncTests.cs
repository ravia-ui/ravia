using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Wave 5B Slice C5a (<c>M12c.1</c>) Web-layer integration tests wiring
/// <see cref="NavigationHistorySynchronizer"/> over <see cref="IBrowserNavigationInterop"/>
/// (<see cref="InMemoryBrowserInteropBridge"/>) + <see cref="BeforeUnloadGuardBridge"/> + <see cref="RaviaWebHost"/>
/// without registering legacy <see cref="IBrowserHistory"/> (Locked Decision <c>D10</c>, Must-Fail Matrix Row #8).
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneCW5aWebHistoryBridgeSyncTests
{
    private sealed class WebRoutePage(string label) : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, $"{label}", b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId) =>
            b.Text(selfId.Value, 1u, "text-sm"u8, $"{label}");
    }

    private sealed class AsyncDirtyGuard(bool isDirty) : ICanDeactivate
    {
        public bool IsDirty { get; set; } = isDirty;
        public TaskCompletionSource<bool>? PendingPrompt { get; set; }
        public int PromptCount { get; private set; }

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            _ = reason;
            PromptCount++;
            if (PendingPrompt is { } tcs)
            {
                return WaitAsync(tcs, cancellationToken);
            }

            return ValueTask.FromResult(true);
        }

        private static async ValueTask<bool> WaitAsync(TaskCompletionSource<bool> tcs, CancellationToken ct)
        {
            using CancellationTokenRegistration reg = ct.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetCanceled(), tcs);
            return await tcs.Task.ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Direct <see cref="INavigationHistoryTransport"/> adapter over <see cref="IBrowserNavigationInterop"/>
    /// + <see cref="BeforeUnloadGuardBridge"/> matching the Coordinator merge wiring contract (<c>D10</c>).
    /// </summary>
    private sealed class InteropNavigationHistoryTransport : INavigationHistoryTransport, IDisposable
    {
        private sealed class FlagGuard : ICanDeactivate
        {
            public bool IsDirty { get; set; }
            public bool CanDeactivateNow => !IsDirty;
            public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(!IsDirty);
        }

        private readonly IBrowserNavigationInterop _interop;
        private readonly BeforeUnloadGuardBridge _beforeUnload;
        private readonly FlagGuard _flagGuard = new();
        private readonly IDisposable _popStateSubscription;
        private readonly List<string> _history = [];
        private int _currentIndex;
        private bool _disposed;

        public InteropNavigationHistoryTransport(
            IBrowserNavigationInterop interop,
            BeforeUnloadGuardBridge beforeUnload)
        {
            _interop = interop;
            _beforeUnload = beforeUnload;
            _beforeUnload.RegisterGuard(_flagGuard);
            string initial = interop.HistoryGetCurrentUrl();
            _history.Add(string.IsNullOrEmpty(initial) ? "/" : initial);
            _currentIndex = 0;
            _popStateSubscription = interop.RegisterPopStateObserver(OnInteropPopState);
        }

        public List<int> GoDeltas { get; } = [];
        public string CurrentUrl => _history[_currentIndex];
        public int CurrentIndex => _currentIndex;

        public event Action<string, int>? PopState;

        public void PushState(string url, string? title = null)
        {
            if (_currentIndex + 1 < _history.Count)
            {
                _history.RemoveRange(_currentIndex + 1, _history.Count - _currentIndex - 1);
            }

            _history.Add(url);
            _currentIndex = _history.Count - 1;
            _interop.HistoryPushState(url, title ?? string.Empty, _currentIndex);
        }

        public void ReplaceState(string url, string? title = null)
        {
            _history[_currentIndex] = url;
            _interop.HistoryReplaceState(url, title ?? string.Empty, _currentIndex);
        }

        public void Go(int delta)
        {
            GoDeltas.Add(delta);
            _currentIndex = Math.Clamp(_currentIndex + delta, 0, _history.Count - 1);
            _interop.HistoryGo(delta);
        }

        public void SetBeforeUnloadAttached(bool attached)
        {
            _flagGuard.IsDirty = attached;
            _ = _beforeUnload.Sync();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _flagGuard.IsDirty = false;
            _beforeUnload.UnregisterGuard(_flagGuard);
            _ = _beforeUnload.Sync();
            _popStateSubscription.Dispose();
        }

        private void OnInteropPopState(string url, int index)
        {
            _currentIndex = Math.Clamp(index, 0, Math.Max(0, _history.Count - 1));
            PopState?.Invoke(url, index);
        }
    }

    private sealed class ShellSpaScene(ShellNavigationController shell) : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out ShellNavHost? host, out ComponentId hostId))
            {
                host = new ShellNavHost { Controller = shell };
                hostId = b.MountChild(selfId, 1u, 0u, host);
            }

            b.RenderChild(host, hostId, paramsChanged: false, forceRender: true);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col gap-2"u8);

            RenderNavLink(ref b, selfId, 10u, "/", "Home", exact: true, preserveBranchStack: true, shell);
            RenderNavLink(ref b, selfId, 20u, "/orders", "Orders", exact: false, preserveBranchStack: true, shell);
            RenderLink(ref b, selfId, 30u, "/orders/42", "Order 42", replace: false, shell);
            RenderLink(ref b, selfId, 40u, "/unknown-path", "Unknown", replace: false, shell);

            if (!b.TryGetChild(selfId, 50u, 0u, out ShellNavHost? navHost, out ComponentId navHostId))
            {
                navHost = new ShellNavHost { Controller = shell };
                navHostId = b.MountChild(selfId, 50u, 0u, navHost);
            }

            b.RenderChild(navHost, navHostId, paramsChanged: false, forceRender: true);
            b.CloseElement();
        }

        private static void RenderNavLink(
            scoped ref WebTreeBuilder b,
            ComponentId selfId,
            uint callSite,
            string to,
            string text,
            bool exact,
            bool preserveBranchStack,
            ShellNavigationController shell)
        {
            if (!b.TryGetChild(selfId, callSite, 0u, out NavLink? link, out ComponentId id))
            {
                link = new NavLink
                {
                    To = to,
                    Text = text,
                    Exact = exact,
                    PreserveBranchStack = preserveBranchStack,
                    Shell = shell,
                };
                id = b.MountChild(selfId, callSite, 0u, link);
            }

            b.RenderChild(link, id, paramsChanged: false, forceRender: true);
        }

        private static void RenderLink(
            scoped ref WebTreeBuilder b,
            ComponentId selfId,
            uint callSite,
            string to,
            string text,
            bool replace,
            ShellNavigationController shell)
        {
            if (!b.TryGetChild(selfId, callSite, 0u, out Link? link, out ComponentId id))
            {
                link = new Link
                {
                    To = to,
                    Text = text,
                    Replace = replace,
                    Shell = shell,
                };
                id = b.MountChild(selfId, callSite, 0u, link);
            }

            b.RenderChild(link, id, paramsChanged: false, forceRender: true);
        }
    }

    // ───────────────────────────── Must-Fail Matrix Row #8 ─────────────────────────────
    [Fact]
    public async Task WebHistoryBridge_EndToEnd_RaviaWebHost_SpaLinks_And_PopState()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new WebRoutePage("Home"), new RouteOptions(BranchId: "home"));
        routes.Map("/orders", static _ => new WebRoutePage("Orders"), new RouteOptions(BranchId: "orders"));
        routes.Map("/orders/{id:int}", static _ => new WebRoutePage("Order Detail"), new RouteOptions(ParentPath: "/orders", BranchId: "orders"));

        ShellBranch[] branches =
        [
            new("home", "/"),
            new("orders", "/orders"),
        ];
        using var shell = new ShellNavigationController(routes, branches);

        var interop = new InMemoryBrowserInteropBridge();
        var beforeUnload = new BeforeUnloadGuardBridge(interop);
        using var transport = new InteropNavigationHistoryTransport(interop, beforeUnload);
        using var sync = new NavigationHistorySynchronizer(shell, transport);

        // Intentionally do NOT register legacy IBrowserHistory on RaviaWebHost (Locked Decision D10).
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterService(beforeUnload, ownsLifetime: false);
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridgeServices);

        var scene = new ShellSpaScene(shell);
        host.MountRoot(scene);

        // 1. Click <Link To="/orders/42"> via RaviaWebHost -> cross-branch deep link pushes browser history ONCE!
        Assert.True(backend.TryFindAnchorByHref("/orders/42", out uint orderComp, out uint orderKey, out ushort orderSlot, out bool spa, out _, out _));
        Assert.True(spa);
        host.DispatchLinkClick(orderComp, orderKey, orderSlot, "/orders/42", replace: false);
        host.RenderFrame();

        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);
        Assert.Equal("/orders/42", interop.HistoryGetCurrentUrl());
        Assert.Equal(1, transport.CurrentIndex);

        // 2. Clicking unmatched /unknown-path is a clean no-op (route & browser history untouched!).
        Assert.True(backend.TryFindAnchorByHref("/unknown-path", out uint unkComp, out uint unkKey, out ushort unkSlot, out _, out _, out _));
        host.DispatchLinkClick(unkComp, unkKey, unkSlot, "/unknown-path", replace: false);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);
        Assert.Equal("/orders/42", interop.HistoryGetCurrentUrl());

        // 3. Register dirty async guard on /orders/42 -> BeforeUnloadGuardBridge attaches immediately!
        var vetoPrompt = new TaskCompletionSource<bool>();
        var dirtyGuard = new AsyncDirtyGuard(isDirty: true) { PendingPrompt = vetoPrompt };
        shell.ActiveController.RegisterLeaveGuard(dirtyGuard);
        Assert.True(sync.SyncBeforeUnload());
        Assert.True(beforeUnload.IsGuardAttached);

        // Browser Back via interop.SimulatePopState("/", 0) -> guarded by async ICanDeactivate!
        interop.SimulatePopState("/", targetIndex: 0);
        Assert.True(sync.IsPopStateGuardPending);
        Assert.Equal(1, dirtyGuard.PromptCount);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);

        // Veto -> rolls browser back via Go(+1) without mutating route state!
        vetoPrompt.SetResult(false);
        Assert.False(sync.IsPopStateGuardPending);
        Assert.Contains(+1, transport.GoDeltas);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);

        // Browser delivers the popstate echo for HistoryGo(+1) -> suppressed cleanly with zero re-entry!
        interop.SimulatePopState("/orders/42", targetIndex: 1);
        Assert.Equal(1, dirtyGuard.PromptCount);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);

        // 4. Clean guard -> BeforeUnloadGuardBridge detaches (bfcache-safe), and browser Back switches back to home branch!
        dirtyGuard.IsDirty = false;
        Assert.False(sync.SyncBeforeUnload());
        Assert.False(beforeUnload.IsGuardAttached);

        interop.SimulatePopState("/", targetIndex: 0);
        host.RenderFrame();
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal("/", shell.ActiveController.CurrentPath);

        // 5. Clicking <NavLink To="/orders" PreserveBranchStack="true"> switches back to orders branch preserving /orders/42!
        Assert.True(backend.TryFindAnchorByHref("/orders", out uint ordNavComp, out uint ordNavKey, out ushort ordNavSlot, out _, out _, out _));
        host.DispatchLinkClick(ordNavComp, ordNavKey, ordNavSlot, "/orders", replace: false);
        host.RenderFrame();

        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.Equal("/orders/42", shell.ActiveController.CurrentPath);
        Assert.Equal("/orders/42", interop.HistoryGetCurrentUrl());
    }

    [Fact]
    public async Task BrowserNavigationHistoryTransport_And_WebControlsNavShowcase_RenderCleanlyOnHtmlAndWebGpu()
    {
        var interop = new InMemoryBrowserInteropBridge();
        interop.HistoryReplaceState("/", string.Empty, 0);
        using var transport = new BrowserNavigationHistoryTransport(interop);

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new WebRoutePage("Home"));
        routes.Map("/docs", static _ => new WebRoutePage("Docs"));
        routes.Map("/settings", static _ => new WebRoutePage("Settings"));
        var nav = new NavigationController(routes, initialPath: "/");

        using (var sync = new NavigationHistorySynchronizer(nav, transport))
        {
            Assert.Equal("/", transport.CurrentUrl);
            Assert.Equal(0, transport.CurrentIndex);
            nav.Push("/docs");
            Assert.Equal("/docs", interop.HistoryGetCurrentUrl());
            Assert.Equal(1, transport.CurrentIndex);

            nav.Replace("/settings");
            Assert.Equal("/settings", interop.HistoryGetCurrentUrl());
            Assert.Equal(1, transport.CurrentIndex);

            interop.SimulatePopState("/", 0);
            Assert.Equal("/", nav.CurrentPath);
            Assert.Equal(0, transport.CurrentIndex);

            transport.Go(0);
            Assert.Equal(0, transport.CurrentIndex);
            transport.PushState("/docs", "Docs");
            transport.ReplaceState("/settings", "Settings");
            transport.Go(-1);
            Assert.Equal(0, transport.CurrentIndex);
            transport.SetBeforeUnloadAttached(true);
            Assert.True(transport.IsBeforeUnloadAttached);
            Assert.True(interop.IsBeforeUnloadAttached);
            transport.SetBeforeUnloadAttached(true); // no-op
            transport.SetBeforeUnloadAttached(false);
            Assert.False(transport.IsBeforeUnloadAttached);
            Assert.False(interop.IsBeforeUnloadAttached);
        }

        // Verify Dispose detaches active beforeunload cleanly
        transport.SetBeforeUnloadAttached(true);
        transport.Dispose();
        Assert.False(interop.IsBeforeUnloadAttached);
        transport.Dispose(); // idempotent

        // Verify merged C5a Controls + B6b WebFrameArenaTranslator ARIA projection on HTML host
        using var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend, navigationController: nav);
        htmlHost.MountRoot<WebControlsNavShowcase>("c5a-root");
        Assert.True(domBackend.LastBatchPatchCount > 10);

        // Verify merged C5a Controls + A5b InteractionController on WebGPU host
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend, navigationController: nav);
        Assert.True(await gpuHost.InitializeAsync("c5a-gpu", 800f, 600f, 1f));
        gpuHost.MountRoot<WebControlsNavShowcase>();
        Assert.True(gpuHost.Emitter.InstanceCount > 0);
    }
}
