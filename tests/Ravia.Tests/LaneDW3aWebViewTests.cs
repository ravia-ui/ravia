using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.WebView;
using Xunit;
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

    // ---- Must-Fail #4 ---------------------------------------------------------------------------------------------

    [Fact]
    public void Navigation_CancelCapturesReturnUrl_ArgsReused_AndSchemePolicy()
    {
        var sink = new CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        sink.CancelScheme = "myapp";

        Assert.False(instance.SimulateNavigation("myapp://3ds-complete?status=ok&txn=42"));
        Assert.Equal("myapp", sink.LastUrl!.Scheme);
        Assert.Equal("?status=ok&txn=42", sink.LastUrl.Query);
        WebViewNavigatingArgs firstArgs = sink.LastArgs!;

        Assert.True(instance.SimulateNavigation("https://bank.example/acs"));
        Assert.Same(firstArgs, sink.LastArgs);
        Assert.False(sink.LastArgs!.Cancel);

        Assert.False(instance.SimulateNavigation("file:///etc/hosts"));
        Assert.False(instance.SimulateNavigation("javascript:alert(1)"));
        Assert.True(instance.SimulateNavigation("javascript:void(0)", isMainFrame: false));
        Assert.False(instance.SimulateNavigation("intent://scan/#Intent;scheme=zxing;end"));
        Assert.False(instance.SimulateNavigation("data:text/html,hi"));
        Assert.True(instance.SimulateNavigation("about:blank"));
        Assert.False(instance.SimulateNavigation("about:config"));
        Assert.False(instance.SimulateNavigation("not a url"));
        Assert.False(instance.SimulateNavigation("tel:+123"));
        sink.AllowCustom = true;
        Assert.True(instance.SimulateNavigation("tel:+123"));
        Assert.Equal(WebViewNavigationType.LinkActivated, sink.LastArgs.Type);
        Assert.True(instance.SimulateNavigation("https://x.example/", WebViewNavigationType.NewWindow));
        Assert.Equal(WebViewNavigationType.NewWindow, sink.LastArgs.Type);
        Assert.Equal(WebViewNavigationDecision.AskApp, WebViewNavigationPolicy.Evaluate(new Uri("myapp://x"), true));
        Assert.Equal(WebViewNavigationDecision.Allow, WebViewNavigationPolicy.Evaluate(new Uri("blob:https://a.example/1"), false));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("/rel", UriKind.Relative), true));
    }

    [Theory]
    [InlineData("https://a.com", true, true)]
    [InlineData("https://a.com:443", true, true)]
    [InlineData("https://a.com:0", true, true)]
    [InlineData("HTTPS://A.COM/", true, true)]
    [InlineData("https://a.com:8443", true, false)]
    [InlineData("http://a.com", true, false)]
    [InlineData("https://sub.a.com", true, false)]
    [InlineData("https://a.com", false, false)]
    [InlineData("null", true, false)]
    [InlineData(null, true, false)]
    public void Bridge_DeliversOnlyExactAllowlistedMainFrameOrigins(string? origin, bool mainFrame, bool delivered)
    {
        var sink = new CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(AllowedBridgeOrigins: ["https://a.com", "https://*.a.com", "file:///x"]), sink);
        Assert.Equal(delivered, instance.SimulateMessage(origin!, "{\"step\":1}", mainFrame));
        Assert.Equal(delivered ? 1 : 0, sink.Messages);
        if (delivered)
        {
            Assert.Equal("https://a.com", sink.LastMessage.Origin);
        }
    }

    [Fact]
    public async Task Bridge_EmptyAllowlistOrJsOff_NoBridge_AndPostMessageGatedByCurrentOrigin()
    {
        var sink = new CapturingSink();
        var none = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        Assert.True(none.BridgePolicy.IsEmpty);
        Assert.False(none.SimulateMessage("https://a.com", "x"));
        Assert.Equal(string.Empty, WebViewScript.BuildAppleBootstrapScript(none.BridgePolicy.Origins));

        var jsOff = new InMemoryWebViewInstance(new WebViewOptions(JavaScriptEnabled: false, AllowedBridgeOrigins: ["https://a.com"]), sink);
        Assert.True(jsOff.BridgePolicy.IsEmpty);
        Assert.False((await jsOff.EvaluateJavaScriptAsync("1")).Succeeded);

        var gated = new InMemoryWebViewInstance(new WebViewOptions(AllowedBridgeOrigins: ["https://a.com"]), sink);
        Assert.False(gated.PostMessage("x"));
        gated.SimulateMainFrameOrigin("https://evil.example/page");
        Assert.False(gated.PostMessage("x"));
        gated.SimulateMainFrameOrigin("https://a.com/checkout?x=1");
        Assert.True(gated.PostMessage("x</script>"));
        Assert.Contains("ravia-message", Assert.Single(gated.PostedScripts), StringComparison.Ordinal);
        Assert.DoesNotContain("</script>", gated.PostedScripts[0], StringComparison.Ordinal);
        Assert.Equal("https://a.com", gated.CurrentOrigin);
        gated.Dispose();
        Assert.False(gated.PostMessage("x"));
    }

    [Fact]
    public void OriginRules_AreExact_NoWildcards_Normalized()
    {
        string[] rules = WebViewOriginRules.Build(["https://B.com", "https://a.com:443", "https://a.com", "*", "https://*.a.com", "https://a.com/path", "https://u:p@a.com", "ftp://a.com", "http://[::1]:8080", ""]);
        Assert.Equal(["http://[::1]:8080", "https://a.com", "https://b.com"], rules);
        Assert.All(rules, r => Assert.DoesNotContain('*', r));
        Assert.Empty(WebViewOriginRules.Build(null));
        Assert.Null(WebViewBridgePolicy.OriginOf(new Uri("about:blank")));
        Assert.Equal("https://a.com:8443", WebViewBridgePolicy.OriginOf(new Uri("https://a.com:8443/x?y")));
        Assert.True(new WebViewBridgePolicy(["https://a.com"]).SameAs(["https://A.com/"]));

        string script = WebViewScript.BuildAppleBootstrapScript(rules);
        Assert.Contains("\"https://a.com\"", script, StringComparison.Ordinal);
        Assert.Contains("window.top!==window", script, StringComparison.Ordinal);
        Assert.Contains("writable:false", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("quote \" and ' and \\ backslash")]
    [InlineData("line1\nline2\r\n\ttab")]
    [InlineData("</script><script>alert(1)</script>")]
    [InlineData("sep\u2028para\u2029end")]
    [InlineData("ctl\u0001\u007f&amp;")]
    public void EncodeJsStringLiteral_RoundTrips_AndNeverEmitsRawTerminators(string value)
    {
        string literal = WebViewScript.EncodeJsStringLiteral(value);
        Assert.DoesNotContain("</", literal, StringComparison.Ordinal);
        Assert.DoesNotContain('\u2028', literal);
        Assert.DoesNotContain('\u2029', literal);
        Assert.DoesNotContain('\n', literal);
        Assert.Equal(value, System.Text.Json.JsonSerializer.Deserialize(literal, LaneDW3aJsonContext.Default.String));
        Assert.Equal("\"\"", WebViewScript.EncodeJsStringLiteral(null));
    }

    [Fact]
    public async Task Scripts_CompletePendingRequests_AndDisposeFailsThem()
    {
        var sink = new CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        instance.EnqueueScriptResult(new WebViewScriptResult(true, "42"));
        Assert.Equal("42", (await instance.EvaluateJavaScriptAsync("6*7")).Json);
        instance.EnqueueScriptResult(new WebViewScriptResult(false, null, "boom"));
        Assert.Equal("boom", (await instance.EvaluateJavaScriptAsync("x")).Error);
        instance.EnqueueScriptResult(new WebViewScriptResult(true, null));
        Assert.Equal("null", (await instance.EvaluateJavaScriptAsync("undefined")).Json);

        ValueTask<WebViewScriptResult> pending = instance.EvaluateJavaScriptAsync("never");
        Assert.Equal(1, instance.PendingScripts);
        using var cts = new CancellationTokenSource();
        ValueTask<WebViewScriptResult> cancelled = instance.EvaluateJavaScriptAsync("slow", cts.Token);
        cts.Cancel();
        Assert.Equal("cancelled", (await cancelled).Error);
        instance.Dispose();
        Assert.Equal("disposed", (await pending).Error);
        Assert.Equal("disposed", (await instance.EvaluateJavaScriptAsync("x")).Error);
        instance.Navigate(new Uri("https://a.example/"));
        Assert.Empty(instance.Navigations);
        instance.SimulateFailed("offline");
        Assert.Equal(0, sink.Navigated);
    }

    [Fact]
    public void StateMachine_DeduplicatesChanges_AndReportsFailures()
    {
        var sink = new CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        instance.SimulateProgress(0.5);
        Assert.True(instance.IsLoading);
        int changes = sink.StateChanges;
        instance.SimulateProgress(0.5);
        Assert.Equal(changes, sink.StateChanges);
        instance.SimulateProgress(double.NaN);
        Assert.Equal(0d, instance.Progress);
        instance.SimulateFailed("offline", -1009);
        Assert.False(sink.LastResult.Succeeded);
        Assert.Equal(-1009, sink.LastResult.ErrorCode);
        instance.SimulateMainFrameOrigin("garbage");
        Assert.Null(instance.Url);
        instance.LoadHtml("<b/>", new Uri("https://a.example/"));
        instance.GoBack();
        instance.Stop();
        Assert.False(instance.IsLoading);
        var service = new InMemoryWebViewService();
        Assert.True(service.IsSupported);
        Assert.Null(service.LastInstance);
        Assert.Equal(WebViewCapabilities.Bridge | WebViewCapabilities.BridgeFrameIsolation, service.Capabilities);
    }

    [Fact]
    public void PluginExtensions_RegisterServices()
    {
        var builder = RaviaAppBuilder.Create();
        Assert.Same(builder, builder.UseWebView(new InMemoryWebViewService()));
        var bridge = new RaviaBridgeServices();
        Assert.Same(UnsupportedWebViewService.Instance, bridge.GetWebView());
        var service = new InMemoryWebViewService();
        bridge.RegisterOrUpdateDefault<IWebViewService>(service, ownsLifetime: false);
        Assert.Same(service, bridge.GetWebView());
    }

    internal sealed class NullSink : IWebViewEventSink
    {
        public void OnNavigating(WebViewNavigatingArgs args)
        {
        }

        public void OnNavigated(in WebViewNavigationResult result)
        {
        }

        public void OnStateChanged()
        {
        }

        public void OnMessage(in WebViewMessage message)
        {
        }
    }

    internal sealed class CapturingSink : IWebViewEventSink
    {
        public string? CancelScheme { get; set; }
        public bool AllowCustom { get; set; }
        public Uri? LastUrl { get; private set; }
        public WebViewNavigatingArgs? LastArgs { get; private set; }
        public int Messages { get; private set; }
        public WebViewMessage LastMessage { get; private set; }
        public int StateChanges { get; private set; }
        public int Navigated { get; private set; }
        public WebViewNavigationResult LastResult { get; private set; }

        public void OnNavigating(WebViewNavigatingArgs args)
        {
            LastArgs = args;
            LastUrl = args.Url;
            if (CancelScheme is not null && args.Url.Scheme == CancelScheme)
            {
                args.Cancel = true;
            }

            if (AllowCustom)
            {
                args.AllowCustomScheme();
            }
        }

        public void OnNavigated(in WebViewNavigationResult result)
        {
            Navigated++;
            LastResult = result;
        }

        public void OnStateChanged() => StateChanges++;

        public void OnMessage(in WebViewMessage message)
        {
            Messages++;
            LastMessage = message;
        }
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

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class LaneDW3aJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
