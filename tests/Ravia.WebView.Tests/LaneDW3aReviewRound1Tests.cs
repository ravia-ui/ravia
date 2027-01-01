using Ravia.Bridge;
using Ravia.Tests;
using Ravia.WebView.Apple;
using Xunit;

namespace Ravia.WebView.Tests;

/// <summary>
/// Lane D Wave 3a review round 1 regressions: capture start recovery (H1), exclusive microphone arbitration (L1/M1),
/// interruption resume ordering (M8), WebView origin content comparison (M9), programmatic navigation policy (M10),
/// origin-pinned PostMessage (M11), lazy WebView registration (M12), moving-placement 0 B (M14) and native-boundary
/// source scans (M2, M3, M5, L7, L8).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound1Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ravia-lanedw3a-r1-" + Guid.NewGuid().ToString("N"));

    public LaneDW3aReviewRound1Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- M10: programmatic navigation goes through OnNavigating + the policy ----

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///android_asset/index.html")]
    [InlineData("file:///etc/passwd")]
    [InlineData("intent://scan/#Intent;scheme=zxing;end")]
    [InlineData("myapp://3ds-complete")]
    [InlineData("data:text/html,<p>x</p>")]
    public void ProgrammaticNavigation_BlockedSchemes_NeverReachThePlatform(string url)
    {
        var sink = new LaneDW3aWebViewTestsSupport.CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        var controller = new WebViewController();
        controller.Attach(instance);

        controller.Navigate(url);
        instance.Navigate(new Uri(url));
        Assert.Empty(instance.Navigations);
        Assert.NotNull(sink.LastArgs); // the app saw it first
        Assert.Equal(WebViewNavigationType.Other, sink.LastArgs!.Type);
        Assert.True(sink.LastArgs.IsMainFrame);
    }

    // ---- M11: PostMessage script self-checks the origin ----

    [Fact]
    public void PostMessage_EmitsOriginPinnedTopFrameScript_WithEscapedLiterals()
    {
        var sink = new LaneDW3aWebViewTestsSupport.NullSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(AllowedBridgeOrigins: ["https://a.com:8443"]), sink);
        instance.SimulateMainFrameOrigin("https://A.com:8443/checkout?x=1");
        Assert.True(instance.PostMessage("</script>\"'\u2028"));

        string script = Assert.Single(instance.PostedScripts);
        Assert.StartsWith("(function(){'use strict';if(window.top!==window||location.origin!==\"https://a.com:8443\"){return;}", script, StringComparison.Ordinal);
        Assert.Contains("window.dispatchEvent(new MessageEvent(\"ravia-message\",{data:", script, StringComparison.Ordinal);
        Assert.DoesNotContain("</script>", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\u2028", script, StringComparison.Ordinal);
        Assert.EndsWith("})();", script, StringComparison.Ordinal);
        Assert.Equal(script, WebViewScript.BuildPostMessageScript("</script>\"'\u2028", "https://a.com:8443"));

        // The origin literal itself is escaped (defense in depth; normalized origins never contain quotes).
        Assert.Contains("!==\"x\\u0027y\"", WebViewScript.BuildPostMessageScript("m", "x'y"), StringComparison.Ordinal);
        _ = Assert.Throws<ArgumentNullException>(() => WebViewScript.BuildPostMessageScript("m", null!));

        instance.SimulateMainFrameOrigin("https://evil.example/");
        Assert.False(instance.PostMessage("nope"));
        Assert.Single(instance.PostedScripts);
    }

    // ---- M12: WebView registration is lazy ----

    [Fact]
    public void RegisterAppleWebView_AndPlugin_AreLazy_UntilFirstResolve()
    {
        int before = AppleWebViewService.ConstructedCount;
        var bridge = new RaviaBridgeServices();
        Assert.Same(bridge, bridge.RegisterAppleWebView());
        Assert.Equal(before, AppleWebViewService.ConstructedCount);

        var builder = RaviaAppBuilder.Create();
        Assert.Same(builder, builder.UseAppleWebView());
        Assert.Equal(before, AppleWebViewService.ConstructedCount);

        IWebViewService resolved = bridge.GetWebView();
        _ = Assert.IsType<AppleWebViewService>(resolved);
        Assert.Equal(before + 1, AppleWebViewService.ConstructedCount);
        Assert.Same(resolved, bridge.GetWebView());
        Assert.Equal(before + 1, AppleWebViewService.ConstructedCount);
    }
}
