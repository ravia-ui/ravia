using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneDW3aWebViewTestsSupport;

namespace Ravia.WebView.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #3 (&lt;WebView&gt; ↔ &lt;NativeHost&gt; overlay + D10b) and #4 (interception + bridge security).</summary>
public sealed class LaneDW3aWebViewTests
{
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
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class LaneDW3aJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
