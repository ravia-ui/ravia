using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.WebView;
using Xunit;
using static Ravia.Tests.LaneDW4aWebViewAssetsAndRpcTestsSupport;
using WebViewComponent = Ravia.WebView.WebView;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 4A/4B Slice D4a (<c>M11c</c>) — Must-Fail #1–#8 plus edge cases for local <c>ravia-asset://</c>
/// bundle hosting, 1-shot zero-LOH occlusion snapshots, typed <c>JsonTypeInfo&lt;T&gt;</c> RPC, ephemeral/cookie
/// policies, macOS overlay input hardening, and Apple Swift ABI parity.
/// </summary>
public sealed class LaneDW4aWebViewAssetsAndRpcTests
{
    // ---- Must-Fail #4 ---------------------------------------------------------------------------------------------

    [Fact]
    public void OcclusionSnapshot_StagesZeroLoh_Renders120FramesZeroGc_AndReleasesOnEvictionEvents()
    {
        var decoder = new RecordingRawImageDecoder();
        using var imageCache = new ImageCacheManager(decoder);
        using var fx = new SnapshotWebViewFixture(imageCache);

        var bundle = new InMemoryWebViewAssetBundle("weblab").AddText("index.html", "<p>ok</p>");
        IWebViewAssetBundle[] bundles = [bundle];
        string[] origins = ["ravia-asset://weblab"];

        fx.Web.Source = "ravia-asset://weblab/index.html";
        fx.Web.AssetBundles = bundles;
        fx.Web.AllowedBridgeOrigins = origins;
        fx.Web.Ephemeral = false;
        fx.Web.CookiePolicy = WebViewCookiePolicy.BlockThirdParty;
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.OneShot;

        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        instance.SyntheticSnapshotSize = (2400u, 1200u); // > 1024 px longest edge -> capped to 1024x512

        // Trigger occlusion false -> true
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.Equal(1, instance.SnapshotCaptureCount);
        Assert.Equal(WebViewSnapshotHelper.MaxSnapshotEdgePx, instance.LastSnapshotMaxEdgePx);
        Assert.Equal(1, decoder.StagedCount);
        Assert.Equal(1024u, decoder.LastStagedWidth);
        Assert.Equal(512u, decoder.LastStagedHeight);
        Assert.Equal(1, imageCache.RawImageCount);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);

        // Warm up occluded render with ImageSource.FromHandle past Tier-1 JIT threshold, then assert 0 B GC across 120 dirty frames
        for (int i = 0; i < 32; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        // Verify an Image node backed by the staged handle is emitted inside NativeHost
        bool sawSnapshotImage = false;
        ReadOnlySpan<ElementNode> nodes = fx.Arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Image)
            {
                sawSnapshotImage = true;
                break;
            }
        }

        Assert.True(sawSnapshotImage);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);

        // 1) Evict on un-occlude
        instance.TypedSurface.OnOcclusionChanged(false);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
        Assert.Equal(1, decoder.ReleasedCount);

        // 2) Stale late async snapshot dropped after epoch bump
        TaskCompletionSource<WebViewSnapshotResult?> delayed = new();
        instance.SnapshotProvider = (_, _) => new ValueTask<WebViewSnapshotResult?>(delayed.Task);
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        instance.TypedSurface.OnOcclusionChanged(false); // bumps epoch before snapshot arrives
        WebViewSnapshotResult lateSnapshot = InMemoryWebViewInstance.CreateSyntheticSnapshot(64, 64);
        delayed.SetResult(lateSnapshot);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
        Assert.True(lateSnapshot.IsEmpty); // disposed cleanly even when dropped!

        // Restore synchronous snapshot provider for remaining eviction triggers
        instance.SnapshotProvider = null;

        // 3) Evict on resize while occluded
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);
        NativeHostPlacement prev = instance.TypedSurface.LastPlacement;
        var resized = new NativeHostPlacement(
            prev.HostId,
            prev.IsVisible,
            prev.X,
            prev.Y,
            640f,
            480f,
            prev.ClipX,
            prev.ClipY,
            640f,
            480f,
            prev.DpiScale,
            prev.CornerRadii);
        instance.TypedSurface.OnPlacementUpdated(in resized);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
        instance.TypedSurface.OnOcclusionChanged(false);

        // 4) Evict on AppLifecycleState.Background
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);
        fx.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Background);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
        instance.TypedSurface.OnOcclusionChanged(false);

        // 5) Evict on OS MemoryPressure
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);
        fx.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Warning);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
        instance.TypedSurface.OnOcclusionChanged(false);

        // 6) Evict on unmount
        instance.TypedSurface.OnOcclusionChanged(true);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);
        fx.Host.ShowWeb = false;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);

        // 7) Direct raw handle staged on ImageCacheManager is released by ImageCacheManager.Dispose()
        byte[] px = new byte[16];
        Assert.True(imageCache.TryStageRawRgba8(px, 2, 2, out ImageHandle orphan));
        Assert.True(orphan.IsValid);
        Assert.Equal(1, imageCache.RawImageCount);
        int releasedBeforeDispose = decoder.ReleasedCount;
        imageCache.Dispose();
        Assert.Equal(releasedBeforeDispose + 1, decoder.ReleasedCount);
        Assert.Equal(0, imageCache.RawImageCount);
    }

    // ---- Must-Fail #5 ---------------------------------------------------------------------------------------------

    [Fact]
    public void OcclusionSnapshot_DisabledMode_NeverCapturesOrRecreatesInstance()
    {
        var decoder = new RecordingRawImageDecoder();
        using var imageCache = new ImageCacheManager(decoder);
        using var fx = new SnapshotWebViewFixture(imageCache);

        fx.Web.Source = "https://example.com/";
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.Disabled;
        _ = fx.Loop.StepIfDirty();

        InMemoryWebViewInstance first = Assert.Single(fx.Service.Instances);
        first.TypedSurface.OnOcclusionChanged(true);
        Assert.Equal(0, first.SnapshotCaptureCount);
        Assert.Equal(0, decoder.StagedCount);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);

        // Toggling OcclusionSnapshot to OneShot and back to Disabled never recreates _instance
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.OneShot;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Same(first, fx.Web.Instance);
        Assert.Single(fx.Service.Instances);

        first.TypedSurface.OnOcclusionChanged(false);
        first.TypedSurface.OnOcclusionChanged(true);
        Assert.Equal(1, first.SnapshotCaptureCount);
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);

        // Switching back to Disabled releases active handle without recreating _instance
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.Disabled;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Same(first, fx.Web.Instance);
        Assert.Single(fx.Service.Instances);
        Assert.False(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.Equal(0, imageCache.RawImageCount);
    }

    // ---- Must-Fail #6 ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task EphemeralCookiePolicyAndClearSiteData_PropagateAndIsolateKinds()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://example.com/";
        fx.Web.Ephemeral = false;
        fx.Web.CookiePolicy = WebViewCookiePolicy.Default;
        _ = fx.Loop.StepIfDirty();

        InMemoryWebViewInstance first = Assert.Single(fx.Service.Instances);
        Assert.False(first.Options.Ephemeral);
        Assert.Equal(WebViewCookiePolicy.Default, first.Options.CookiePolicy);

        // Changing Ephemeral recreates cleanly
        fx.Web.Ephemeral = true;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(first.IsDisposed);
        Assert.Equal(2, fx.Service.Instances.Count);
        InMemoryWebViewInstance second = fx.Service.Instances[1];
        Assert.True(second.Options.Ephemeral);

        // Changing CookiePolicy through BlockThirdParty and BlockAll recreates with updated options
        fx.Web.CookiePolicy = WebViewCookiePolicy.BlockThirdParty;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(second.IsDisposed);
        InMemoryWebViewInstance third = fx.Service.Instances[2];
        Assert.Equal(WebViewCookiePolicy.BlockThirdParty, third.Options.CookiePolicy);

        fx.Web.CookiePolicy = WebViewCookiePolicy.BlockAll;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(third.IsDisposed);
        InMemoryWebViewInstance fourth = fx.Service.Instances[3];
        Assert.Equal(WebViewCookiePolicy.BlockAll, fourth.Options.CookiePolicy);

        // ClearSiteDataAsync clears only requested kinds (and None is a no-op)
        await fx.Controller.ClearSiteDataAsync(WebViewSiteDataKinds.None);
        Assert.Empty(fourth.ClearedSiteData);

        await fx.Controller.ClearSiteDataAsync(WebViewSiteDataKinds.Cache);
        await fx.Controller.ClearSiteDataAsync(WebViewSiteDataKinds.Cookies | WebViewSiteDataKinds.Storage);
        Assert.Equal(
            [WebViewSiteDataKinds.Cache, WebViewSiteDataKinds.Cookies | WebViewSiteDataKinds.Storage],
            fourth.ClearedSiteData);
    }

    [Fact]
    public void WebView_HtmlBaseUrlChangeTriggersReload_AndMimeTypesCoverCommonFormats()
    {
        using var fx = new WebViewFixture();
        fx.Web.Html = "<p>hello</p>";
        fx.Web.HtmlBaseUrl = "https://one.example/";
        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        Assert.Single(instance.LoadedHtml);

        // Same Html + changed HtmlBaseUrl triggers reload
        fx.Web.HtmlBaseUrl = "https://two.example/";
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, instance.LoadedHtml.Count);

        // MIME type coverage & SplitContentType
        Assert.Equal("text/css; charset=utf-8", WebViewMimeTypes.GetContentType("styles.css?v=1"));
        Assert.Equal("application/json; charset=utf-8", WebViewMimeTypes.GetContentType("data.json"));
        Assert.Equal("image/svg+xml; charset=utf-8", WebViewMimeTypes.GetContentType("icon.svg"));
        Assert.Equal("image/png", WebViewMimeTypes.GetContentType("pic.PNG"));
        Assert.Equal("font/woff2", WebViewMimeTypes.GetContentType("inter.woff2"));
        Assert.Equal("application/octet-stream", WebViewMimeTypes.GetContentType("noext"));
        Assert.Equal(("text/html", "utf-8"), WebViewMimeTypes.SplitContentType("text/html; charset=utf-8"));
        Assert.Equal(("application/wasm", null), WebViewMimeTypes.SplitContentType("application/wasm"));

        // AssetOrigin URL rewrites
        Assert.True(WebViewAssetOrigin.TryRewriteLogicalUrlToAndroid("ravia-asset://weblab/a/b.mjs?k=1#h", out string androidUrl));
        Assert.Equal("https://weblab.appassets.ravia.local/a/b.mjs?k=1#h", androidUrl);
        Assert.True(WebViewAssetOrigin.TryRewriteAndroidUrlToLogical(androidUrl, out string logicalUrl));
        Assert.Equal("ravia-asset://weblab/a/b.mjs?k=1#h", logicalUrl);
        Assert.False(WebViewAssetOrigin.TryValidatePackageId("-bad", out _));
        Assert.False(WebViewAssetOrigin.TryValidatePackageId("bad.pkg", out _));
    }

    [Fact]
    public void OcclusionSnapshot_DefersNativeHideUntilSnapshotFramePresented_AndClearsOnFailure()
    {
        var decoder = new RecordingRawImageDecoder();
        using var imageCache = new ImageCacheManager(decoder);
        using var fx = new SnapshotWebViewFixture(imageCache);

        fx.Web.Source = "https://example.com/";
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.Disabled;
        _ = fx.Loop.StepIfDirty();

        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        INativeOverlayOcclusionListener listener = instance.TypedSurface;

        // 1) Disabled mode never defers native hide
        listener.OnOcclusionChanged(true);
        Assert.False(listener.IsOcclusionSnapshotPending);
        listener.OnOcclusionChanged(false);

        // 2) OneShot async capture keeps IsOcclusionSnapshotPending == true through capture AND until snapshot frame renders
        fx.Web.OcclusionSnapshot = WebViewOcclusionSnapshotMode.OneShot;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();

        var pending = new TaskCompletionSource<WebViewSnapshotResult?>();
        instance.SnapshotProvider = (_, _) => new ValueTask<WebViewSnapshotResult?>(pending.Task);

        listener.OnOcclusionChanged(true);
        Assert.True(listener.IsOcclusionSnapshotPending);

        // Rendering while capture is still in flight keeps IsOcclusionSnapshotPending == true
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.True(listener.IsOcclusionSnapshotPending);

        // Completing capture stages the handle; IsOcclusionSnapshotPending stays true until the frame renders b.Image
        pending.SetResult(InMemoryWebViewInstance.CreateSyntheticSnapshot(64, 64));
        Assert.True(fx.Web.ActiveSnapshotHandle.IsValid);
        Assert.True(listener.IsOcclusionSnapshotPending);

        bool pendingAtPresent = true;
        int presentedBefore = fx.Backend.PresentedCount;
        fx.Backend.OnPresentedCallback = () => pendingAtPresent = listener.IsOcclusionSnapshotPending;
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(presentedBefore + 1, fx.Backend.PresentedCount);
        Assert.False(pendingAtPresent);
        Assert.False(listener.IsOcclusionSnapshotPending);
        fx.Backend.OnPresentedCallback = null;

        // 0 B GC on steady-state IsOcclusionSnapshotPending + OnFramePresented checks
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = listener.IsOcclusionSnapshotPending;
            fx.Backend.OnFramePresented();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        listener.OnOcclusionChanged(false);

        // 3) Async null snapshot failure clears pending so the native view is never stuck visible
        var failing = new TaskCompletionSource<WebViewSnapshotResult?>();
        instance.SnapshotProvider = (_, _) => new ValueTask<WebViewSnapshotResult?>(failing.Task);
        listener.OnOcclusionChanged(true);
        Assert.True(listener.IsOcclusionSnapshotPending);
        failing.SetResult(null);
        Assert.False(listener.IsOcclusionSnapshotPending);
        listener.OnOcclusionChanged(false);

        // 4) Synchronous capture exception clears pending immediately
        instance.SnapshotProvider = (_, _) => throw new InvalidOperationException("snapshot failed");
        listener.OnOcclusionChanged(true);
        Assert.False(listener.IsOcclusionSnapshotPending);
        listener.OnOcclusionChanged(false);

        // 5) Un-occluding before capture completes clears pending immediately
        var cancelled = new TaskCompletionSource<WebViewSnapshotResult?>();
        instance.SnapshotProvider = (_, _) => new ValueTask<WebViewSnapshotResult?>(cancelled.Task);
        listener.OnOcclusionChanged(true);
        Assert.True(listener.IsOcclusionSnapshotPending);
        listener.OnOcclusionChanged(false);
        Assert.False(listener.IsOcclusionSnapshotPending);
    }

    private sealed class SnapshotWebViewFixture : IDisposable
    {
        private readonly RaviaGpuContext _ctx = new();
        private readonly RaviaHeadlessRenderer _headless = new(400, 300);
        private readonly NativeHostManager _hosts;

        public SnapshotWebViewFixture(ImageCacheManager imageCache)
        {
            Arena = new FrameArena();
            Service = new InMemoryWebViewService();
            Controller = new WebViewController();
            Web = new WebViewComponent { Controller = Controller };
            Backend = new RecordingOverlayBackend();
            _hosts = new NativeHostManager(Backend);
            Host = new WebViewHostComponent { Web = Web };
            Scene = new ComponentScene<WebViewHostComponent>(Host);
            Scene.AttachPlatformServices(textMetrics: null, clipboard: null, images: imageCache);
            var bridge = new RaviaBridgeServices();
            bridge.RegisterOrUpdateDefault<IWebViewService>(Service, ownsLifetime: false);
            Scene.AttachBridge(bridge);
            Scene.AttachNativeHostManager(_hosts);
            Renderer = new SwapchainTrackingRenderer(_ctx, _headless);
            Loop = new FrameLoopController(Scene, Arena, Renderer, ViewportMetrics.FromLogical(400, 300, 1f))
            {
                NativeOverlaySink = Backend,
            };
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
}
