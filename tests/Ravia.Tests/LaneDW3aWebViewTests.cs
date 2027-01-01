using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.WebView;
using Xunit;
using static Ravia.Tests.LaneDW3aWebViewTestsSupport;
using WebViewComponent = Ravia.WebView.WebView;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #3 (&lt;WebView&gt; ↔ &lt;NativeHost&gt; overlay + D10b) and #4 (interception + bridge security).</summary>
public sealed class LaneDW3aWebViewTests
{
    // ---- Must-Fail #3 ---------------------------------------------------------------------------------------------

    [Fact]
    public void WebView_EmitsSingleInteractiveOverlayNativeHost_WithNodeKeyAndAriaLabel()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://checkout.example.com/pay";
        fx.Web.AccessibilityLabel = "Card verification";

        _ = fx.Loop.StepIfDirty();

        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        int hostNodes = 0;
        ReadOnlySpan<ElementNode> nodes = fx.Arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.NativeHost)
            {
                hostNodes++;
                ulong key = NativeHostNodeKey.Compose(nodes[i].ComponentId, nodes[i].StableKey);
                Assert.Equal(key, instance.TypedSurface.NodeKey);
                Assert.Equal(1u, NativeHostNodeKey.StableKeyOf(key));
                Assert.Equal(nodes[i].ComponentId, NativeHostNodeKey.ComponentIdOf(key));
            }
        }

        Assert.Equal(1, hostNodes);
        AccessibilityTree tree = fx.Scene.BuildAccessibilityTree(fx.Arena, 1u);
        bool labelled = false;
        foreach (AccessibilityNode node in tree.Nodes)
        {
            labelled |= node.Label == "Card verification";
        }

        Assert.True(labelled);
        Assert.IsAssignableFrom<INativeHostLayerSurface>(instance.Surface);
        Assert.Equal(NativeHostLayer.InteractiveOverlay, ((INativeHostLayerSurface)instance.Surface).Layer);
        Assert.Equal(1, fx.Backend.OverlayAttachCount);
        Assert.True(fx.Backend.UpdateCount >= 1);
        Assert.Equal(["https://checkout.example.com/pay"], instance.Navigations);

        // Same Source → no new navigation; a change → exactly one.
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Single(instance.Navigations);
        fx.Web.Source = "https://checkout.example.com/next";
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, instance.Navigations.Count);
        Assert.Equal(1, fx.Backend.OverlayAttachCount);
    }

    [Fact]
    public void WebView_ControllerForwards_SinkEventsRerender_AndBackHandlerOnlyWhileCanGoBack()
    {
        using var fx = new WebViewFixture();
        fx.Web.Html = "<p>hi</p>";
        int stateCallbacks = 0;
        int navigated = 0;
        int messages = 0;
        fx.Web.OnStateChanged = new RaviaCallback<WebViewController>(fx, (_, _) => stateCallbacks++);
        fx.Web.OnNavigated = new RaviaCallback<WebViewNavigationResult>(fx, (_, r) => navigated += r.Succeeded ? 1 : 0);
        fx.Web.OnMessage = new RaviaCallback<WebViewMessage>(fx, (_, _) => messages++);
        fx.Web.AllowedBridgeOrigins = ["https://ravia.local"];
        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        Assert.Equal(["<p>hi</p>"], instance.LoadedHtml);

        Assert.True(fx.Controller.IsAttached);
        fx.Controller.GoBack();
        fx.Controller.GoForward();
        fx.Controller.Reload();
        fx.Controller.Stop();
        fx.Controller.Navigate("https://ravia.local/x");
        fx.Controller.Navigate("not a url");
        Assert.Equal((1, 1, 1, 1), (instance.GoBackCount, instance.GoForwardCount, instance.ReloadCount, instance.StopCount));
        Assert.Equal(["https://ravia.local/x"], instance.Navigations);

        Assert.False(fx.Web.CanHandleBack);
        Assert.False(fx.Loop.CanHandleBack);
        instance.SimulateLoaded("https://ravia.local/", "Lab");
        instance.SimulateHistory(canGoBack: true);
        Assert.True(fx.Loop.IsDirty);
        _ = fx.Loop.StepIfDirty();
        Assert.True(stateCallbacks >= 2);
        Assert.Equal(1, navigated);
        Assert.Equal("Lab", fx.Controller.Title);
        Assert.Equal(1d, fx.Controller.Progress);
        Assert.True(fx.Loop.CanHandleBack);
        Assert.True(fx.Loop.HandleBack());
        Assert.Equal(2, instance.GoBackCount);

        instance.SimulateHistory(canGoBack: false);
        _ = fx.Loop.StepIfDirty();
        Assert.False(fx.Web.CanHandleBack);
        Assert.False(fx.Loop.CanHandleBack);

        Assert.True(instance.SimulateMessage("https://ravia.local", "challenge-shown"));
        Assert.Equal(1, messages);
        Assert.True(fx.Controller.PostMessage("ping"));
        Assert.Single(instance.PostedScripts);
    }

    [Fact]
    public void WebView_HiddenDetachesWithoutDisposing_OptionChangeRecreates_UnmountDisposes()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance first = Assert.Single(fx.Service.Instances);

        fx.Web.Hidden = true;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(1, fx.Backend.DetachCount);
        Assert.False(first.IsDisposed);
        Assert.Same(first, fx.Web.Instance);

        fx.Web.Hidden = false;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, fx.Backend.OverlayAttachCount);
        Assert.Single(fx.Service.Instances);

        fx.Web.JavaScriptEnabled = false;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(first.IsDisposed);
        Assert.Equal(2, fx.Service.Instances.Count);
        InMemoryWebViewInstance second = fx.Service.Instances[1];
        Assert.Equal(["https://a.example/"], second.Navigations);

        fx.Host.ShowWeb = false;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(second.IsDisposed);
        Assert.False(fx.Controller.IsAttached);
    }

    [Fact]
    public void WebView_NativeCallbacksWakeHostThroughUiContext_Coalesced()
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        var ui = new RecordingSyncContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            using var fx = new WebViewFixture();
            fx.Web.Html = "<p/>";
            fx.Web.AllowedBridgeOrigins = ["https://a.com"];
            _ = fx.Loop.StepIfDirty();
            InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
            Assert.Equal(0, ui.Posts);

            Assert.True(instance.SimulateMessage("https://a.com", "hi"));
            instance.SimulateLoaded("https://a.com/", "A");
            _ = instance.SimulateNavigation("myapp://done");
            Assert.Equal(1, ui.Posts);
            Assert.True(fx.Web.IsHostWakePending);
            Assert.True(fx.Loop.IsDirty);

            ui.Drain();
            Assert.False(fx.Web.IsHostWakePending);
            instance.SimulateHistory(canGoBack: true);
            Assert.Equal(2, ui.Posts);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class RecordingSyncContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public int Posts { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            Posts++;
            _queue.Enqueue((d, state));
        }

        public void Drain()
        {
            while (_queue.TryDequeue(out (SendOrPostCallback Callback, object? State) item))
            {
                item.Callback(item.State);
            }
        }
    }

    [Fact]
    public async Task WebView_WithoutService_RendersPlaceholderAndStaysUnsupported()
    {
        using var fx = new WebViewFixture(registerService: false);
        _ = fx.Loop.StepIfDirty();
        Assert.Null(fx.Web.Instance);
        Assert.Equal(0, fx.Backend.AttachCount);
        Assert.False(UnsupportedWebViewService.Instance.IsSupported);
        Assert.Equal(WebViewCapabilities.None, UnsupportedWebViewService.Instance.Capabilities);
        using IWebViewInstance inert = UnsupportedWebViewService.Instance.Create(default, new NullSink());
        WebViewScriptResult r = await inert.EvaluateJavaScriptAsync("1");
        Assert.False(r.Succeeded);
        Assert.False(fx.Controller.PostMessage("x"));
        Assert.False((await fx.Controller.EvaluateJavaScriptAsync("1")).Succeeded);
    }

    [Fact]
    public void D10b_OverlayOnly_NeverRequestsTransparentSwapchain_AndStaysVisible()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        for (int i = 0; i < 10; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
            InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
            Assert.True(instance.TypedSurface.LastPlacement.IsVisible);
        }

        Assert.Equal(0, fx.Renderer.TransparentTrueRequests);
        Assert.False(fx.Renderer.TransparentSwapchainEnabled);
        Assert.False(fx.Backend.LastTransparentActive);
    }

    [Fact]
    public void D10b_TrueUnderlay_EnablesTransparencyBeforeFirstRender()
    {
        using var fx = new WebViewFixture(underlay: new TestUnderlaySurface(0x77));
        fx.Web.Source = "https://a.example/";
        _ = fx.Loop.StepIfDirty();
        Assert.True(fx.Renderer.TransparentEnabledBeforeFirstRender);
        _ = fx.Loop.StepIfDirty();
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(fx.Renderer.TransparentSwapchainEnabled);
        Assert.True(fx.Backend.LastTransparentActive);
        Assert.Equal(1, fx.Backend.VisibleTrueUnderlayCount);
    }

    [Fact]
    public void D10b_TransparencyUnsupported_KeepsOverlayVisible_AndSinkHidesTrueUnderlay()
    {
        using var fx = new WebViewFixture(underlay: new TestUnderlaySurface(0x77), supportTransparent: false);
        fx.Web.Source = "https://a.example/";
        for (int i = 0; i < 3; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        Assert.False(fx.Renderer.TransparentSwapchainEnabled);
        Assert.True(Assert.Single(fx.Service.Instances).TypedSurface.LastPlacement.IsVisible);
        Assert.True(fx.Backend.TrueUnderlaysHidden);
    }

    [Fact]
    public void D10b_NoSink_LegacyPath_TransparentOnAnyVisibleHost()
    {
        using var fx = new WebViewFixture(attachSink: false);
        fx.Web.Source = "https://a.example/";
        _ = fx.Loop.StepIfDirty();
        Assert.True(fx.Renderer.TransparentSwapchainEnabled);
        Assert.True(fx.Renderer.TransparentEnabledBeforeFirstRender);
        Assert.Equal(0, fx.Backend.SyncCount);
    }
}

/// <summary>Headless scene hosting one <see cref="WebViewComponent"/> (and optionally a true underlay) for the seam tests.</summary>
internal sealed class WebViewFixture : IDisposable
{
    private readonly RaviaGpuContext _ctx = new();
    private readonly RaviaHeadlessRenderer _headless = new(400, 300);
    private readonly NativeHostManager _hosts;

    public WebViewFixture(bool registerService = true, INativeHostSurface? underlay = null, bool supportTransparent = true, bool attachSink = true)
    {
        Arena = new FrameArena();
        Service = new InMemoryWebViewService();
        Controller = new WebViewController();
        Web = new WebViewComponent { Controller = Controller };
        Backend = new RecordingOverlayBackend();
        _hosts = new NativeHostManager(Backend);
        Host = new WebViewHostComponent { Web = Web, Underlay = underlay };
        Scene = new ComponentScene<WebViewHostComponent>(Host);
        var bridge = new RaviaBridgeServices();
        if (registerService)
        {
            bridge.RegisterOrUpdateDefault<IWebViewService>(Service, ownsLifetime: false);
        }

        Scene.AttachBridge(bridge);
        Scene.AttachNativeHostManager(_hosts);
        Renderer = new SwapchainTrackingRenderer(_ctx, _headless) { SupportTransparentSwapchain = supportTransparent };
        Loop = new FrameLoopController(Scene, Arena, Renderer, ViewportMetrics.FromLogical(400, 300, 1f));
        if (attachSink)
        {
            Loop.NativeOverlaySink = Backend;
        }
    }

    public FrameArena Arena { get; }
    public InMemoryWebViewService Service { get; }
    public WebViewController Controller { get; }
    public WebViewComponent Web { get; }
    public RecordingOverlayBackend Backend { get; }
    public WebViewHostComponent Host { get; }
    public ComponentScene<WebViewHostComponent> Scene { get; }
    public SwapchainTrackingRenderer Renderer { get; }
    public FrameLoopController Loop { get; }

    public void Dispose()
    {
        Scene.AttachNativeHostManager(null);
        _hosts.Dispose();
        _headless.Dispose();
        _ctx.Dispose();
        Arena.Dispose();
    }
}

internal sealed class WebViewHostComponent : RaviaComponent
{
    public WebViewComponent? Web { get; set; }
    public INativeHostSurface? Underlay { get; set; }
    public bool ShowWeb { get; set; } = true;

    /// <summary>Height of a spacer box above the web view (negative = no spacer); varying it moves the placement.</summary>
    public float SpacerHeight { get; set; } = -1f;

    public void Touch() => StateHasChanged();

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenCol(in root);
        if (SpacerHeight >= 0f)
        {
            Style spacer = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(SpacerHeight) };
            _ = b.Box(in spacer);
        }

        if (ShowWeb && Web is not null)
        {
            if (!b.TryGetChild(selfId, 1u, 1u, out WebViewComponent? existing, out ComponentId webId) || !ReferenceEquals(existing, Web))
            {
                webId = b.MountChild(selfId, 1u, 1u, Web);
            }

            b.RenderChild(Web, webId, paramsChanged: true);
        }

        if (Underlay is not null)
        {
            Style u = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            _ = b.OpenNativeHost(in u, Underlay, selfId.Value, 2u, ariaLabel: "drm");
            b.CloseNativeHost();
        }

        b.CloseCol();
    }
}
