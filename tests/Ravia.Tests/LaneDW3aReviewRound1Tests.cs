using Ravia.WebView;
using Xunit;

namespace Ravia.Tests;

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

    // ---- M9: AllowedBridgeOrigins compared by content ----

    [Fact]
    public void WebView_NewOriginListEachRender_SameContent_DoesNotRecreate_AndIsZeroGc()
    {
        using var fx = new WebViewFixture();
        string[] a = ["https://pay.example.com", "https://bank.example"];
        string[] b = ["https://pay.example.com", "https://bank.example"];
        fx.Web.Source = "https://pay.example.com/";
        fx.Web.AllowedBridgeOrigins = a;
        for (int i = 0; i < 8; i++)
        {
            fx.Web.AllowedBridgeOrigins = (i & 1) == 0 ? b : a;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Web.AllowedBridgeOrigins = (i & 1) == 0 ? b : a;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);

        // Same effective set spelled differently (order, case, explicit default port): still no recreate.
        fx.Web.AllowedBridgeOrigins = ["HTTPS://BANK.EXAMPLE:443", "https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Single(fx.Service.Instances);

        // A different set recreates exactly once.
        fx.Web.AllowedBridgeOrigins = ["https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, fx.Service.Instances.Count);
        fx.Web.AllowedBridgeOrigins = ["https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, fx.Service.Instances.Count);

        // null ↔ empty is the same (no bridge either way).
        fx.Web.AllowedBridgeOrigins = null;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        int count = fx.Service.Instances.Count;
        fx.Web.AllowedBridgeOrigins = [];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(count, fx.Service.Instances.Count);
    }

    [Fact]
    public void ProgrammaticNavigation_AppCancelAndCustomSchemeOptIn_AreHonored_ViaSourceAndController()
    {
        using var fx = new WebViewFixture();
        var sink = new LaneDW3aWebViewTestsSupport.CapturingSink { CancelScheme = "https" };
        fx.Web.OnNavigating = new RaviaCallback<WebViewNavigatingArgs>(sink, static (s, e) => ((LaneDW3aWebViewTestsSupport.CapturingSink)s).OnNavigating(e));
        fx.Web.Source = "javascript:alert(document.cookie)";
        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        Assert.Empty(instance.Navigations);

        fx.Controller.Navigate("https://cancelled.example/");
        Assert.Empty(instance.Navigations); // the app cancelled it

        sink.CancelScheme = null;
        fx.Controller.Navigate("myapp://callback");
        Assert.Empty(instance.Navigations); // custom scheme without opt-in

        sink.AllowCustom = true;
        fx.Controller.Navigate("myapp://callback");
        Assert.Equal(["myapp://callback/"], instance.Navigations);

        fx.Controller.Navigate("https://allowed.example/");
        Assert.Equal("https://allowed.example/", instance.Navigations[^1]);

        fx.Controller.Navigate(new Uri("relative/path", UriKind.Relative));
        Assert.Equal(2, instance.Navigations.Count);
    }

    // ---- M14: moving placement stays 0 B and keeps updating the native frame ----

    [Fact]
    public void ZeroGc_WebViewMovingPlacement_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        fx.Host.SpacerHeight = 0f;
        for (int i = 0; i < 8; i++)
        {
            fx.Host.SpacerHeight = i * 3f;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        int updatesBefore = fx.Backend.UpdateCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Host.SpacerHeight = 10f + (i % 40);
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);
        Assert.True(fx.Backend.UpdateCount - updatesBefore >= 100, $"updates: {fx.Backend.UpdateCount - updatesBefore}");
    }
}
