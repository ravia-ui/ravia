using Ravia.Gpu;
using Ravia.Host;
using Ravia.Maps;
using Ravia.Samples.M14.D;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

public sealed class LaneDW7bServiceFallbackTests
{
    private sealed class RecordingRetinaTileSource : IMapTileSource
    {
        private readonly Lock _lock = new();
        private readonly List<MapTileKey> _requestedKeys = new();
        private readonly bool _failPrimarySync;
        private readonly int? _failZoomExact;

        public RecordingRetinaTileSource(bool failPrimarySync = false, int? failZoomExact = null)
        {
            _failPrimarySync = failPrimarySync;
            _failZoomExact = failZoomExact;
        }

        public string CacheNamespace => "mf8-retina-test";
        public int MinZoom => 0;
        public int MaxZoom => 18;
        public int TileSize => 256;
        public bool SupportsRetina => true;
        public string Attribution => "MF8 Retina Test";

        public MapTileKey[] SnapshotRequestedKeys()
        {
            lock (_lock)
            {
                return _requestedKeys.ToArray();
            }
        }

        public ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock)
            {
                _requestedKeys.Add(key);
            }

            if (_failPrimarySync)
            {
                return new ValueTask<UnmanagedByteBuffer?>((UnmanagedByteBuffer?)null);
            }

            return new ValueTask<UnmanagedByteBuffer?>(ProceduralMapTileSource.GenerateTilePng(key, darkTheme: true));
        }

        public UnmanagedByteBuffer? TryFetchTileSync(MapTileKey key)
        {
            lock (_lock)
            {
                _requestedKeys.Add(key);
            }

            if (_failPrimarySync || (_failZoomExact.HasValue && key.Z == _failZoomExact.Value))
            {
                return null;
            }

            return ProceduralMapTileSource.GenerateTilePng(key, darkTheme: true);
        }
    }

    private sealed class MapViewHarnessComponent : RaviaComponent
    {
        private const uint ChildSiteId = 1u;

        public required IMapTileSource Source { get; init; }
        public required MapController MapController { get; init; }
        public float WidthPt { get; init; } = 960f;
        public float HeightPt { get; init; } = 620f;

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(WidthPt), Height = Dimension.Px(HeightPt) };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild<MapView>(selfId, ChildSiteId, 0u, out MapView? map, out ComponentId mapId))
            {
                map = new MapView();
                mapId = b.MountChild(selfId, ChildSiteId, 0u, map);
            }

            map.TileSource = Source;
            map.Controller = MapController;
            map.Interactive = true;
            map.Style = new StyleOverride(
                Style.Default with { Width = Dimension.Px(WidthPt), Height = Dimension.Px(HeightPt) },
                StyleOverrideMask.Width | StyleOverrideMask.Height);
            b.RenderChild(map, mapId, true);
            b.CloseCol();
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF8_MapView_Strict1x_Async8EnqueueCap_ZeroGc_And_LaneDShowcasePage()
    {
        // 1. Live RaviaSoftwareRenderer + 2D <MapView> with SupportsRetina == true at 2x DPI:
        //    strict 1x tile requests (primary AND TryDrawAncestorFallback) + <= 8 async enqueues/frame + 0 B steady-state GC.
        var asyncRetinaSource = new RecordingRetinaTileSource(failPrimarySync: false);
        var mapController = new MapController(new GeoPoint(47.3769, 8.5417), zoom: 12.0);
        var harness = new MapViewHarnessComponent
        {
            Source = asyncRetinaSource,
            MapController = mapController,
            WidthPt = 1280f,
            HeightPt = 800f,
        };

        using (var context = new RaviaGpuContext())
        using (var arena = new FrameArena())
        using (var images = new ImageCacheManager(context, remoteFetcherFactory: null))
        {
            Assert.False(images.IsSynchronousMode);
            var swOpts = new RaviaSoftwareRendererOptions
            {
                Width = 2560u,
                Height = 1600u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in swOpts);
            using var presenter = new NullTestCpuPresenter(2560u, 1600u);
            using var renderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly, initialDpiScale: 2f);
            var scene = new ComponentScene<MapViewHarnessComponent>(harness);
            scene.AttachPlatformServices(context, clipboard: null, images);

            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(1280f, 800f, 2f));
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);

            // Frame 1 computes layout and performs the first settled tile pass (capped to <= 8 enqueues/frame).
            _ = controller.StepIfDirty();
            await Task.Delay(120);
            MapTileKey[] firstBatch = asyncRetinaSource.SnapshotRequestedKeys();
            Assert.InRange(firstBatch.Length, 1, MapTilePipeline.MaxCpuEnqueuesPerFrame);
            Assert.All(firstBatch, k => Assert.Equal((byte)1, k.ScaleFactor));

            // A second frame enqueues at most +8 additional tiles (total <= 16) and still 0 @2x requests.
            harness.TriggerDirty();
            _ = controller.StepIfDirty();
            await Task.Delay(120);
            MapTileKey[] secondBatch = asyncRetinaSource.SnapshotRequestedKeys();
            Assert.InRange(secondBatch.Length - firstBatch.Length, 0, MapTilePipeline.MaxCpuEnqueuesPerFrame);
            Assert.All(secondBatch, k => Assert.Equal((byte)1, k.ScaleFactor));

            // Zoom in by +1 to trigger TryDrawAncestorFallback on cache misses; verify STILL 0 @2x requests!
            mapController.ZoomIn(1.0);
            _ = controller.StepIfDirty();
            await Task.Delay(120);
            MapTileKey[] afterZoom = asyncRetinaSource.SnapshotRequestedKeys();
            Assert.All(afterZoom, k => Assert.Equal((byte)1, k.ScaleFactor));
        }

        // Sync mode check for TryDrawAncestorFallback + steady-state 0 B GC under live RaviaSoftwareRenderer.
        var syncRetinaSource = new RecordingRetinaTileSource(failPrimarySync: false);
        var syncController = new MapController(new GeoPoint(37.7749, -122.4194), zoom: 10.0);
        var syncHarness = new MapViewHarnessComponent
        {
            Source = syncRetinaSource,
            MapController = syncController,
            WidthPt = 480f,
            HeightPt = 320f,
        };
        using (var context = new RaviaGpuContext())
        using (var arena = new FrameArena())
        using (var images = new ImageCacheManager(context, remoteFetcherFactory: null) { SynchronousMode = true })
        {
            var swOpts = new RaviaSoftwareRendererOptions
            {
                Width = 960u,
                Height = 640u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in swOpts);
            using var presenter = new NullTestCpuPresenter(960u, 640u);
            using var renderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly, initialDpiScale: 2f);
            var scene = new ComponentScene<MapViewHarnessComponent>(syncHarness);
            scene.AttachPlatformServices(context, clipboard: null, images);

            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 2f));
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            _ = controller.StepIfDirty();
            syncHarness.TriggerDirty();
            _ = controller.StepIfDirty();
            syncHarness.TriggerDirty();
            _ = controller.StepIfDirty();

            Assert.All(syncRetinaSource.SnapshotRequestedKeys(), k => Assert.Equal((byte)1, k.ScaleFactor));
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

            bool allFullRender = true;
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4; i++)
            {
                syncHarness.TriggerDirty();
                FrameStepResult step = controller.StepIfDirty();
                allFullRender &= step.Kind == FrameStepKind.FullRender;
            }

            long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
            Assert.True(allFullRender);
            Assert.Equal(0L, gcDelta);
        }

        // Sync-mode ancestor-fallback check at 2x DPI + RenderCapabilities.None:
        // primary zoom z=10 tiles return null so MapTilePipeline.TryDrawAncestorFallback MUST fetch z=9 ancestor tiles,
        // and EVERY requested tile (primary z=10 AND ancestor z=9) MUST have ScaleFactor == 1 (0 @2x requests).
        var ancestorFallbackSource = new RecordingRetinaTileSource(failZoomExact: 10);
        var ancestorController = new MapController(new GeoPoint(37.7749, -122.4194), zoom: 10.0);
        var ancestorHarness = new MapViewHarnessComponent
        {
            Source = ancestorFallbackSource,
            MapController = ancestorController,
            WidthPt = 480f,
            HeightPt = 320f,
        };
        using (var context = new RaviaGpuContext())
        using (var arena = new FrameArena())
        using (var images = new ImageCacheManager(context, remoteFetcherFactory: null) { SynchronousMode = true })
        {
            var swOpts = new RaviaSoftwareRendererOptions
            {
                Width = 960u,
                Height = 640u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in swOpts);
            using var presenter = new NullTestCpuPresenter(960u, 640u);
            using var renderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly, initialDpiScale: 2f);
            var scene = new ComponentScene<MapViewHarnessComponent>(ancestorHarness);
            scene.AttachPlatformServices(context, clipboard: null, images);

            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 2f));
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            _ = controller.StepIfDirty();
            ancestorHarness.TriggerDirty();
            _ = controller.StepIfDirty();

            MapTileKey[] requested = ancestorFallbackSource.SnapshotRequestedKeys();
            Assert.Contains(requested, k => k.Z == 10);
            Assert.Contains(requested, k => k.Z == 9);
            Assert.All(requested, k => Assert.Equal((byte)1, k.ScaleFactor));
        }

        // 2. Upgraded LaneDShowcasePage end-to-end interactive test inside 960x620 viewport.
        using var page = new LaneDShowcasePage();
        using (RaviaTestHost host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            }))
        {
            await host.WaitForSettledAsync();
            Assert.NotNull(await host.FindByKeyAsync("lane-d-status"));
            Assert.NotNull(await host.FindByKeyAsync("lane-d-cli-summary"));
            Assert.NotNull(await host.FindByKeyAsync("lane-d-failure-preview"));
            host.AssertNoVisualIssues();
            host.AssertIdleZeroRenders();

            // Cycle scenario S7 Fail -> updates failure dialog preview with live trace.
            await host.TapAsync(UiTarget.ByKey("lane-d-scenario-7"));
            await host.WaitForSettledAsync();
            string? failText = (await host.FindByKeyAsync("lane-d-failure-preview"))?.Text;
            Assert.NotNull(failText);
            Assert.Contains("Dialog [", failText, StringComparison.Ordinal);

            // Scroll down into Section 3/4, verify 2D MapView, cycle CLI flag, and toggle Video DRM + custom fallback.
            Assert.NotNull(await host.ScrollUntilVisibleAsync(
                UiTarget.ByKey("lane-d-scroll"),
                UiTarget.ByKey("lane-d-2d-map")));
            await host.TapAsync(UiTarget.ByKey("lane-d-cli-toggle"));
            await host.TapAsync(UiTarget.ByKey("lane-d-video-drm-toggle"));
            await host.TapAsync(UiTarget.ByKey("lane-d-video-fallback-toggle"));
            await host.WaitForSettledAsync();
            Assert.NotNull(await host.ScrollUntilVisibleAsync(
                UiTarget.ByKey("lane-d-scroll"),
                UiTarget.ByKey("lane-d-video-custom-fallback")));
            host.AssertIdleZeroRenders();
        }
    }

    private sealed class NullTestCpuPresenter(uint width, uint height) : ICpuBitmapPresenter
    {
        public uint PresentedWidth { get; private set; } = width;
        public uint PresentedHeight { get; private set; } = height;
        public float DpiScale { get; private set; } = 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Rgba8Premul;

        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            PresentedWidth = pixels.Width;
            PresentedHeight = pixels.Height;
            DpiScale = dpiScale;
            return RaviaStatus.Ok;
        }

        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            PresentedWidth = physicalWidth;
            PresentedHeight = physicalHeight;
            DpiScale = dpiScale;
        }

        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }
}
