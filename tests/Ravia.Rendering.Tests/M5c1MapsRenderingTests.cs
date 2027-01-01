using System.Net;
using Ravia.Gpu;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M5c1MapsRenderingTests
{
    [Fact]
    public async Task MapView_AncestorSubRectFallback_AndFailedTileRetry()
    {
        var source = new ControlledAsyncTileSource();
        var controller = new MapController(new GeoPoint(46.575, 7.975), zoom: 8.0, minZoom: 0.0, maxZoom: 18.0);
        var mapView = new MapView
        {
            Controller = controller,
            TileSource = source,
            TestId = "ancestor-map",
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(320f)).WithHeight(Dimension.Px(240f)),
        };

        using var host = RaviaTestHost.Create(mapView, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, DpiScale = 1f });

        // 1. Zoom 8: serve tiles cleanly and wait until ready in ImageCacheManager.
        await host.WaitForSettledAsync();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));
        Assert.True(host.Arena.CanvasCommandCount > 0, "Expected ready z=8 tiles to emit CanvasOp.ImageRect commands.");

        // 2. Zoom to z=10 while holding z=10 fetches in flight -> MUST emit ancestor sub-rect (0.25 x 0.25) from z=8!
        source.HoldNewFetches = true;
        controller.SetView(controller.Center, zoom: 10.0);
        _ = host.StepFrame();

        ReadOnlySpan<CanvasCommand> cmds = host.Arena.ActiveCanvasCommands;
        bool foundQuarterSubRect = false;
        for (int i = 0; i < cmds.Length; i++)
        {
            if (cmds[i].Op == CanvasOp.ImageRect &&
                MathF.Abs(cmds[i].P6 - 0.25f) < 1e-4f &&
                MathF.Abs(cmds[i].P7 - 0.25f) < 1e-4f)
            {
                // Verify exact quarter-grid UV origin (srcX, srcY in {0, 0.25, 0.5, 0.75}).
                float qx = cmds[i].P4 * 4f;
                float qy = cmds[i].P5 * 4f;
                Assert.True(qx >= -1e-4f && qx <= 3.0001f && MathF.Abs(qx - MathF.Round(qx)) < 1e-4f, $"Unexpected ancestor srcX={cmds[i].P4}");
                Assert.True(qy >= -1e-4f && qy <= 3.0001f && MathF.Abs(qy - MathF.Round(qy)) < 1e-4f, $"Unexpected ancestor srcY={cmds[i].P5}");
                foundQuarterSubRect = true;
                break;
            }
        }

        Assert.True(foundQuarterSubRect, "Expected 2-level ancestor fallback (0.25 x 0.25 UV sub-rect) while z=10 tiles are Loading.");

        // 3. Complete held fetches with failure -> verify Failed tombstones retry via RetryFailedTiles().
        source.FailNextRequests = true;
        source.ReleaseHeldFetches();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));

        source.FailNextRequests = false;
        int requestsBeforeRetry = source.FetchCount;
        controller.RetryFailedTiles();
        await host.WaitForSettledAsync();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));

        Assert.True(source.FetchCount > requestsBeforeRetry, "Expected RetryFailedTiles() to clear failed tombstones and re-request tiles.");
        ReadOnlySpan<CanvasCommand> recoveredCmds = host.Arena.ActiveCanvasCommands;
        bool foundFullTile = false;
        for (int i = 0; i < recoveredCmds.Length; i++)
        {
            if (recoveredCmds[i].Op == CanvasOp.ImageRect &&
                MathF.Abs(recoveredCmds[i].P6 - 1f) < 1e-4f &&
                MathF.Abs(recoveredCmds[i].P7 - 1f) < 1e-4f)
            {
                foundFullTile = true;
                break;
            }
        }

        Assert.True(foundFullTile, "Expected z=10 full tiles (srcW=1, srcH=1) after failed-tile recovery.");

        // 4. Automatic cooldown retry (with 0s cooldown override).
        mapView.Pipeline.FailedRetryCooldownSeconds = 0.0;
        source.FailNextRequests = true;
        controller.SetView(new GeoPoint(47.2, 8.5), zoom: 11.0);
        await host.WaitForSettledAsync();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));

        source.FailNextRequests = false;
        int beforeCooldown = source.FetchCount;
        controller.PanByPixels(1f, 0f);
        await host.WaitForSettledAsync();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));
        Assert.True(source.FetchCount > beforeCooldown, "Expected automatic cooldown retry to re-request failed tiles.");
    }

    [Fact]
    public async Task MapView_SteadyStateRenderPanZoomAndMarkers_AllocatesZeroBytesGc()
    {
        var root = new ZeroGcMapScene();
        using var host = RaviaTestHost.Create(root, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 420f, DpiScale = 1f });
        await host.WaitForSettledAsync();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));

        // Warm up steady-state pan and fractional zoom frames with cached tiles, GPX track, scale bar, and MapMarker.
        for (int i = 0; i < 6; i++)
        {
            root.Controller.PanByPixels(i % 2 == 0 ? 4f : -4f, 0f);
            root.Controller.ZoomAt(i % 2 == 0 ? 0.05 : -0.05, 320f, 210f, 640f, 420f);
            await host.WaitForSettledAsync();
        }

        ZeroGcAssert.AssertZeroAllocations(
            action: () =>
            {
                root.Controller.PanByPixels(2f, -1f);
                root.Controller.ZoomAt(0.05, 320f, 210f, 640f, 420f);
                _ = host.StepFrame();
                root.Controller.PanByPixels(-2f, 1f);
                root.Controller.ZoomAt(-0.05, 320f, 210f, 640f, 420f);
                _ = host.StepFrame();
            },
            warmupIterations: 4,
            measuredIterations: 16,
            label: "MapView steady-state pan+zoom+tiles+GPX+MapMarker");
    }

    [Fact]
    public async Task MapView_GesturesWheelZoomMode_AndScrollBubbleIsolation()
    {
        var scene = new WheelIsolationScene();
        using var host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 500f, DpiScale = 1f });
        await host.WaitForSettledAsync();

        UiElementRef? mapRef = await host.FindByKeyAsync("iso-map");
        Assert.NotNull(mapRef);
        float focalX = mapRef.Bounds.X + (mapRef.Bounds.Width * 0.7f);
        float focalY = mapRef.Bounds.Y + (mapRef.Bounds.Height * 0.35f);
        float localX = focalX - mapRef.Bounds.X;
        float localY = focalY - mapRef.Bounds.Y;

        // 1. WheelZoomMode.Always zooms around focal point AND keeps outer ScrollView stationary.
        GeoPoint focalBefore = scene.Map.CreateSnapshot(mapRef.Bounds.Width, mapRef.Bounds.Height, 1f).Unproject(localX, localY);
        double zoomBefore = scene.Map.Zoom;
        await host.SendWheelAsync(focalX, focalY, deltaX: 0f, deltaY: 120f);
        Assert.True(scene.Map.Zoom > zoomBefore + 0.1, $"Expected positive wheel delta to zoom in (before={zoomBefore:F2}, after={scene.Map.Zoom:F2}).");
        GeoPoint focalAfter = scene.Map.CreateSnapshot(mapRef.Bounds.Width, mapRef.Bounds.Height, 1f).Unproject(localX, localY);
        Assert.InRange(Math.Abs(focalAfter.Latitude - focalBefore.Latitude), 0.0, 0.005);
        Assert.InRange(Math.Abs(focalAfter.Longitude - focalBefore.Longitude), 0.0, 0.005);
        Assert.Equal(0f, scene.OuterScrollY, precision: 2);

        // 2. WheelZoomMode.CtrlOrMetaOnly: bare wheel bubbles to outer ScrollView; Ctrl+wheel zooms map.
        scene.WheelMode = WheelZoomMode.CtrlOrMetaOnly;
        scene.NotifyChange();
        await host.WaitForSettledAsync();

        double zoomBeforeBare = scene.Map.Zoom;
        await host.SendWheelAsync(focalX, focalY, deltaX: 0f, deltaY: -120f);
        Assert.Equal(zoomBeforeBare, scene.Map.Zoom, precision: 6);
        Assert.True(scene.OuterScrollY > 0f, "Expected unmodified wheel under CtrlOrMetaOnly to bubble to outer ScrollView.");

        double zoomBeforeCtrl = scene.Map.Zoom;
        await host.SendWheelAsync(focalX, focalY, deltaX: 0f, deltaY: 120f, KeyModifiers.Control);
        Assert.True(scene.Map.Zoom > zoomBeforeCtrl + 0.1, "Expected Ctrl+wheel under CtrlOrMetaOnly to zoom map.");

        // 3. WheelZoomMode.Disabled: even Ctrl+wheel does not zoom map.
        scene.WheelMode = WheelZoomMode.Disabled;
        scene.NotifyChange();
        await host.WaitForSettledAsync();
        double zoomBeforeDisabled = scene.Map.Zoom;
        await host.SendWheelAsync(focalX, focalY, deltaX: 0f, deltaY: 120f, KeyModifiers.Control);
        Assert.Equal(zoomBeforeDisabled, scene.Map.Zoom, precision: 6);

        // 4. Pinch zoom + DoubleTap zoom + 2D Pan.
        UiElementRef? mapRef2 = await host.FindByKeyAsync("iso-map");
        Assert.NotNull(mapRef2);
        double zoomBeforePinch = scene.Map.Zoom;
        await host.PinchAsync(new UiPoint(mapRef2.Bounds.CenterX, mapRef2.Bounds.CenterY), scaleDelta: 1.5f);
        Assert.True(scene.Map.Zoom > zoomBeforePinch + 0.3, $"Expected pinch scale 1.5x to increase zoom (before={zoomBeforePinch:F2}, after={scene.Map.Zoom:F2}).");

        double zoomBeforeDbl = scene.Map.Zoom;
        await host.DoubleTapAsync(UiTarget.ByKey("iso-map"));
        Assert.True(scene.Map.Zoom > zoomBeforeDbl + 0.5, "Expected DoubleTap to zoom in by ~1 level.");

        GeoPoint centerBeforePan = scene.Map.Center;
        await host.DragAsync(
            new UiPoint(mapRef2.Bounds.CenterX, mapRef2.Bounds.CenterY),
            new UiPoint(mapRef2.Bounds.CenterX + 80f, mapRef2.Bounds.CenterY + 40f),
            steps: 6);
        Assert.True(scene.Map.Center.Longitude < centerBeforePan.Longitude, "Expected rightward drag to move map center west.");
        Assert.True(scene.Map.Center.Latitude > centerBeforePan.Latitude, "Expected downward drag to move map center north.");
    }

    [Fact]
    public async Task MapMarker_ProjectionCullingRightEdgeWidth_AndClickVsGestureEagerPan()
    {
        var scene = new MarkerInteractionScene();
        using var host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 360f, DpiScale = 1f });
        await host.WaitForSettledAsync();

        // 1. Off-screen marker must be culled (0 nodes emitted).
        Assert.Null(await host.FindByKeyAsync("marker-offscreen"));

        // 2. Right-edge auto-width badge must NOT be squished by Taffy (keeps natural width >= 70 px).
        UiElementRef? edgeRef = await host.FindByKeyAsync("marker-right-edge");
        Assert.NotNull(edgeRef);
        Assert.True(edgeRef.Bounds.Width >= 70f, $"Expected right-edge marker badge not to shrink-wrap (width={edgeRef.Bounds.Width:F1}).");

        // 3. Tapping a <Button> inside <MapMarker> inside GestureEager <MapView> fires button OnClick cleanly.
        await host.TapAsync(UiTarget.ByKey("marker-center-btn"));
        Assert.Equal(1, scene.CenterMarkerClicks);

        // 4. Dragging > 8 pt starting on the map pans the map cleanly without triggering spurious clicks.
        GeoPoint beforeDrag = scene.Map.Center;
        UiElementRef? mapRef = await host.FindByKeyAsync("marker-map");
        Assert.NotNull(mapRef);
        await host.DragAsync(
            new UiPoint(mapRef.Bounds.CenterX - 60f, mapRef.Bounds.CenterY),
            new UiPoint(mapRef.Bounds.CenterX + 40f, mapRef.Bounds.CenterY),
            steps: 6);
        Assert.NotEqual(beforeDrag, scene.Map.Center);
        Assert.Equal(1, scene.CenterMarkerClicks);
    }

    [Fact]
    public async Task OffscreenRenderer_ExportsMapTilesPolylinesAndMarkersOnFrame1()
    {
        // 1. Procedural offline source -> synchronous Frame-1 PNG export with GPX track + MapMarker + MapThumbnailPin.
        var controller = new MapController(new GeoPoint(46.575, 7.975), zoom: 10.6);
        ProceduralMapTileSource proc = MapTileSources.CreateProcedural(darkTheme: false);
        MapPolyline[] tracks =
        [
            new(
                [new GeoPoint(46.5935, 7.9091), new GeoPoint(46.5475, 7.9826), new GeoPoint(46.6242, 8.0414)],
                ColorToken.FromHexRgba(0x2563EBFFu),
                strokeWidth: 4f,
                casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu),
                casingWidth: 6.5f),
        ];

        var scene = new OffscreenExportScene(controller, proc, tracks);
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 800, height: 600, dpiScale: 2f, theme: ThemePalettes.Light));

        byte[] rgba = new byte[offscreen.RequiredRgba8ByteLength];
        RaviaRenderStats stats = offscreen.RenderComponentToRgba8(scene, rgba);
        Assert.True(stats.InstanceCount > 4, $"Expected tiles + polylines + marker instances, got {stats.InstanceCount}.");

        // Verify non-uniform pixel content (distinct tile/route/marker colors — no blank placeholder!).
        var uniqueColors = new HashSet<uint>();
        for (int i = 0; i < rgba.Length; i += 64)
        {
            uint px = (uint)(rgba[i] | (rgba[i + 1] << 8) | (rgba[i + 2] << 16) | (rgba[i + 3] << 24));
            uniqueColors.Add(px);
            if (uniqueColors.Count >= 12)
            {
                break;
            }
        }

        Assert.True(uniqueColors.Count >= 6, $"Expected rich rendered map pixels, found only {uniqueColors.Count} distinct colors.");

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new OffscreenExportScene(controller, proc, tracks));
        Assert.True(png.ByteLength > 2000);
        Assert.True(HttpMapTileSource.HasValidRasterImageMagic(png.AsSpan()));

        // 2. Remote HttpMapTileSource pre-warmed via PrefetchViewportAsync -> synchronous Frame-1 offscreen export from MemoryMapTileCache!
        using var cache = new MemoryMapTileCache();
        using var handler = new ProceduralHttpHandler(proc);
        using HttpMapTileSource httpTiles = MapTileSources.CreateSpotgide(cache: cache, handler: handler);
        int prefetched = await controller.PrefetchViewportAsync(httpTiles, logicalWidth: 400f, logicalHeight: 300f, dpiScale: 2f);
        Assert.True(prefetched >= 4, $"Expected at least 4 prefetched tiles, got {prefetched}.");

        var remoteExportScene = new OffscreenExportScene(controller, httpTiles, tracks);
        using RaviaEncodedImage remotePng = offscreen.RenderComponentToPng(remoteExportScene);
        Assert.True(remotePng.ByteLength > 2000);
        Assert.True(HttpMapTileSource.HasValidRasterImageMagic(remotePng.AsSpan()));
    }

    [Fact]
    public async Task MapView_SourceSwapDuringInFlightFetch_DropsStaleCompletionWithoutLeakingHandles()
    {
        var sourceA = new ControlledAsyncTileSource { HoldNewFetches = true };
        var sourceB = new ControlledAsyncTileSource();
        var controller = new MapController(new GeoPoint(46.575, 7.975), zoom: 8.0, minZoom: 0.0, maxZoom: 18.0);
        var mapView = new MapView
        {
            Controller = controller,
            TileSource = sourceA,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(320f)).WithHeight(Dimension.Px(240f)),
        };

        using var host = RaviaTestHost.Create(mapView, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, DpiScale = 1f });

        // 1. Trigger in-flight fetches on Source A (held) and wait until at least one worker enters FetchTileAsync.
        _ = host.StepFrame();
        _ = host.StepFrame();
        DateTime startDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (sourceA.FetchCount == 0 && DateTime.UtcNow < startDeadline)
        {
            await Task.Delay(5);
        }

        Assert.True(sourceA.FetchCount > 0, "Expected Source A fetches to start.");

        // 2. Swap to Source B while Source A is still in flight -> owner token rotates!
        object oldOwner = mapView.Pipeline.OwnerToken;
        mapView.TileSource = sourceB;
        controller.PanByPixels(1f, 0f);
        _ = host.StepFrame();
        Assert.NotSame(oldOwner, mapView.Pipeline.OwnerToken);

        // Wait for Source B tiles to decode and stage cleanly.
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));
        Assert.True(host.Arena.CanvasCommandCount > 0, "Expected Source B tiles to render.");

        // 3. Release Source A with FAILURE -> stale completion MUST NOT mark Source B tiles Failed!
        sourceA.FailNextRequests = true;
        sourceA.ReleaseHeldFetches();
        await Task.Delay(50);
        _ = host.StepFrame();
        await WaitForAsyncDecodesAsync(host, TimeSpan.FromSeconds(3));

        ReadOnlySpan<CanvasCommand> cmds = host.Arena.ActiveCanvasCommands;
        bool stillHasFullTile = false;
        for (int i = 0; i < cmds.Length; i++)
        {
            if (cmds[i].Op == CanvasOp.ImageRect &&
                MathF.Abs(cmds[i].P6 - 1f) < 1e-4f &&
                MathF.Abs(cmds[i].P7 - 1f) < 1e-4f)
            {
                stillHasFullTile = true;
                break;
            }
        }

        Assert.True(stillHasFullTile, "Stale Source A failure clobbered live Source B tiles!");
    }

    [Fact]
    public async Task ImageCacheManagerCustom_AndMapThumbnailPin_HandleSyncFailuresAndCallbacks()
    {
        // 1. ImageCacheManager.Custom synchronous failure, retryIfFailed, invalid args, and completion purge.
        var trackingDecoder = new TrackingDecoderBackend();
        using var manager = new ImageCacheManager(trackingDecoder);
        var ownerA = new object();

        // Invalid arguments return Idle cleanly.
        Assert.Equal(ImageLoadStatus.Idle, manager.TryResolveCachedCustom("", ownerA, 256, new ComponentId(1), 1).Status);
        Assert.Equal(ImageLoadStatus.Idle, manager.RequestCustom("", ownerA, 256, new ComponentId(1), 1, new FailingSyncLoader(throwOnSync: false)).Status);
        Assert.Equal(0, manager.InvalidateCustomOwner(null!));

        // Synchronous mode: failing loader -> Failed, then retryIfFailed with valid loader -> Ready!
        manager.SynchronousMode = true;
        ImageLookupResult failRes = manager.RequestCustom("1/0/0@1x", ownerA, 256, new ComponentId(1), 1, new FailingSyncLoader(throwOnSync: true));
        Assert.Equal(ImageLoadStatus.Failed, failRes.Status);

        ImageLookupResult cachedFail = manager.RequestCustom("1/0/0@1x", ownerA, 256, new ComponentId(1), 2, new FailingSyncLoader(throwOnSync: false), retryIfFailed: false);
        Assert.Equal(ImageLoadStatus.Failed, cachedFail.Status);

        ImageLookupResult retryOk = manager.RequestCustom("1/0/0@1x", ownerA, 256, new ComponentId(1), 3, new ValidSyncLoader(), retryIfFailed: true);
        Assert.Equal(ImageLoadStatus.Ready, retryOk.Status);
        Assert.True(retryOk.Handle.IsValid);

        int invalidated = manager.InvalidateCustomOwner(ownerA);
        Assert.Equal(1, invalidated);
        Assert.Equal(trackingDecoder.StagedHandles, trackingDecoder.ReleasedHandles);

        // 2. MapThumbnailPin click dispatches both OnClick and OnSelect(PinKey) + MapMarker Template mode.
        var pinScene = new ThumbnailPinInteractionScene();
        using var host = RaviaTestHost.Create(pinScene, new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 360f, DpiScale = 1f });
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("thumb-pin-0"));
        Assert.Equal(1, pinScene.ClickCount);
        Assert.Equal("alpine-0", pinScene.LastSelectedKey);

        // Verify MapView pinch gesture zooms smoothly around focal point.
        UiElementRef? mapRef = await host.FindByKeyAsync("pin-map");
        Assert.NotNull(mapRef);
        double zoomBefore = pinScene.Map.Zoom;
        await host.PinchAsync(new UiPoint(mapRef.Bounds.X + 200f, mapRef.Bounds.Y + 150f), scaleDelta: 1.5f);
        Assert.True(pinScene.Map.Zoom > zoomBefore + 0.4, $"Expected pinch scale 1.5 to zoom in (before={zoomBefore:F2}, after={pinScene.Map.Zoom:F2}).");
    }

    private static async Task WaitForAsyncDecodesAsync(RaviaTestHost host, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            _ = host.StepFrame();
            if (host.ComponentHost.Images is { PendingDecodeCount: 0, HasPendingCompletions: false })
            {
                _ = host.StepFrame();
                return;
            }

            await Task.Delay(15);
        }

        _ = host.StepFrame();
    }

    private static TChild GetOrMount<TChild>(
        ref FrameBuilder b,
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        Func<TChild> factory,
        out ComponentId childId)
        where TChild : RaviaComponent
    {
        if (!b.TryGetChild(parentId, callSiteId, stableKey, out TChild? child, out childId))
        {
            child = factory();
            childId = b.MountChild(parentId, callSiteId, stableKey, child);
        }

        return child;
    }

    private sealed class ControlledAsyncTileSource : IMapTileSource
    {
        private readonly ProceduralMapTileSource _inner = new(darkTheme: false);
        private readonly Lock _gate = new();
        private readonly List<TaskCompletionSource<bool>> _held = new();
        private int _fetchCount;

        public bool HoldNewFetches { get; set; }
        public bool FailNextRequests { get; set; }
        public int FetchCount => Volatile.Read(ref _fetchCount);

        public string CacheNamespace => "controlled-test";
        public int MinZoom => 0;
        public int MaxZoom => 18;
        public int TileSize => 256;
        public bool SupportsRetina => false;
        public string Attribution => "Test";

        public void ReleaseHeldFetches()
        {
            HoldNewFetches = false;
            List<TaskCompletionSource<bool>> toRelease;
            lock (_gate)
            {
                toRelease = new List<TaskCompletionSource<bool>>(_held);
                _held.Clear();
            }

            for (int i = 0; i < toRelease.Count; i++)
            {
                _ = toRelease[i].TrySetResult(true);
            }
        }

        public async ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct)
        {
            Interlocked.Increment(ref _fetchCount);
            if (HoldNewFetches)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_gate)
                {
                    if (HoldNewFetches)
                    {
                        _held.Add(tcs);
                    }
                    else
                    {
                        _ = tcs.TrySetResult(true);
                    }
                }

                await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            if (FailNextRequests)
            {
                return null;
            }

            return _inner.TryFetchTileSync(key);
        }
    }

    private sealed class ProceduralHttpHandler(ProceduralMapTileSource proc) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using UnmanagedByteBuffer? png = proc.TryFetchTileSync(new MapTileKey(10, 534, 361, 1));
            byte[] bytes = png is not null ? png.WrittenSpan.ToArray() : Array.Empty<byte>();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(bytes),
            });
        }
    }

    private sealed class ZeroGcMapScene : RaviaComponent
    {
        public readonly MapController Controller = new(new GeoPoint(46.575, 7.975), zoom: 10.5);
        private readonly ProceduralMapTileSource _tiles = MapTileSources.CreateProcedural();
        private readonly MapPolyline[] _tracks =
        [
            new(
                [new GeoPoint(46.5935, 7.9091), new GeoPoint(46.5475, 7.9826), new GeoPoint(46.6242, 8.0414)],
                ColorToken.FromHexRgba(0x2563EBFFu),
                strokeWidth: 4f,
                casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu),
                casingWidth: 6f),
        ];

        private static readonly StyleOverride MapStyle =
            StyleOverride.Empty.WithWidth(Dimension.Px(640f)).WithHeight(Dimension.Px(420f));

        private static readonly RenderFragmentDelegate RenderMarkersDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                ((ZeroGcMapScene)owner).RenderMarkers(ref fb, ownerId);

        private static readonly RenderFragmentDelegate RenderPinBadgeDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                RenderPinBadge(ref fb);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var mapChildren = new RenderFragment(this, selfId, RenderMarkersDelegate);
            if (!b.TryGetChild(selfId, 1u, 1u, out MapView? mv, out ComponentId mvId))
            {
                mv = new MapView
                {
                    Controller = Controller,
                    TileSource = _tiles,
                    Polylines = _tracks,
                    ShowScaleBar = true,
                    Style = MapStyle,
                    ChildContent = mapChildren,
                };
                mvId = b.MountChild(selfId, 1u, 1u, mv);
            }

            b.RenderChild(mv, mvId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarkers(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            var pinContent = new RenderFragment(this, ownerId, RenderPinBadgeDelegate);
            if (!b.TryGetChild(ownerId, 2u, 2u, out MapMarker? mm, out ComponentId mmId))
            {
                mm = new MapMarker
                {
                    Latitude = 46.575,
                    Longitude = 7.975,
                    AnchorX = 0.5f,
                    AnchorY = 0.5f,
                    Width = 44f,
                    Height = 44f,
                    ChildContent = pinContent,
                };
                mmId = b.MountChild(ownerId, 2u, 2u, mm);
            }

            b.RenderChild(mm, mmId, paramsChanged: false, forceRender: true);
        }

        private static void RenderPinBadge(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with
            {
                Width = Dimension.Px(44f),
                Height = Dimension.Px(44f),
                BorderRadius = Corners.All(22f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }

    private sealed class WheelIsolationScene : RaviaComponent
    {
        private const uint OuterScrollKey = 0x5749_5343u;
        private const ushort OuterScrollSlot = 1;

        public readonly MapController Map = new(new GeoPoint(46.575, 7.975), zoom: 10.0);
        private readonly ProceduralMapTileSource _tiles = MapTileSources.CreateProcedural();
        public WheelZoomMode WheelMode { get; set; } = WheelZoomMode.Always;
        public float OuterScrollY { get; private set; }

        public void NotifyChange() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style scrollStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Overflow = OverflowMode.Scroll,
            };
            _ = b.OpenScrollView(
                in scrollStyle,
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                OuterScrollKey,
                InteractionFlags.Scrollable,
                OuterScrollSlot);

            MapView mv = GetOrMount(ref b, selfId, 10u, 10u, static () => new MapView(), out ComponentId mvId);
            bool changed = mv.WheelZoomMode != WheelMode || !ReferenceEquals(mv.Controller, Map);
            mv.Controller = Map;
            mv.TileSource = _tiles;
            mv.WheelZoomMode = WheelMode;
            mv.TestId = "iso-map";
            mv.Style = StyleOverride.Empty.WithWidth(Dimension.Px(500f)).WithHeight(Dimension.Px(340f));
            b.RenderChild(mv, mvId, changed);

            Style spacer = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(900f),
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in spacer);
            b.CloseBox();

            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == OuterScrollSlot && e.Kind == UiEventKind.Scroll)
            {
                if (TryGetScrollMetrics(OuterScrollKey, out _, out float scrollY, out _, out _, out _, out _))
                {
                    OuterScrollY = scrollY;
                }
            }
        }
    }

    private sealed class MarkerInteractionScene : RaviaComponent
    {
        private const uint CenterBtnKey = 0x4D49_4342u;
        private const ushort CenterBtnSlot = 1;

        public readonly MapController Map = new(new GeoPoint(46.575, 7.975), zoom: 10.0);
        private readonly ProceduralMapTileSource _tiles = MapTileSources.CreateProcedural();
        public int CenterMarkerClicks { get; private set; }

        private static readonly RenderFragmentDelegate RenderMarkersDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                ((MarkerInteractionScene)owner).RenderMarkers(ref fb, ownerId);

        private static readonly RenderFragmentDelegate RenderCenterButtonDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                ((MarkerInteractionScene)owner).RenderCenterButton(ref fb);

        private static readonly RenderFragmentDelegate RenderRightEdgeBadgeDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                RenderRightEdgeBadge(ref fb);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var children = new RenderFragment(this, selfId, RenderMarkersDelegate);
            MapView mv = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapView(), out ComponentId mvId);
            mv.Controller = Map;
            mv.TileSource = _tiles;
            mv.TestId = "marker-map";
            mv.Style = StyleOverride.Empty.WithWidth(Dimension.Px(500f)).WithHeight(Dimension.Px(360f));
            mv.ChildContent = children;
            b.RenderChild(mv, mvId, paramsChanged: true, forceRender: true);
        }

        private void RenderMarkers(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            var centerBtn = new RenderFragment(this, ownerId, RenderCenterButtonDelegate);
            var edgeBadge = new RenderFragment(this, ownerId, RenderRightEdgeBadgeDelegate);

            MapMarker center = GetOrMount(ref b, ownerId, 2u, 2u, static () => new MapMarker(), out ComponentId cId);
            center.Latitude = 46.575;
            center.Longitude = 7.975;
            center.AnchorX = 0.5f;
            center.AnchorY = 0.5f;
            center.Width = 48f;
            center.Height = 48f;
            center.ChildContent = centerBtn;
            b.RenderChild(center, cId, paramsChanged: false, forceRender: true);

            GeoPoint rightEdgeGeo = Map.CreateSnapshot(500f, 360f, 1f).Unproject(492f, 180f);
            MapMarker edge = GetOrMount(ref b, ownerId, 3u, 3u, static () => new MapMarker(), out ComponentId eId);
            edge.Latitude = rightEdgeGeo.Latitude;
            edge.Longitude = rightEdgeGeo.Longitude;
            edge.AnchorX = 0.5f;
            edge.AnchorY = 0.5f;
            edge.TestId = "marker-right-edge";
            edge.ChildContent = edgeBadge;
            b.RenderChild(edge, eId, paramsChanged: false, forceRender: true);

            MapMarker offscreen = GetOrMount(ref b, ownerId, 4u, 4u, static () => new MapMarker(), out ComponentId oId);
            offscreen.Latitude = -33.8688;
            offscreen.Longitude = 151.2093;
            offscreen.TestId = "marker-offscreen";
            offscreen.ChildContent = edgeBadge;
            b.RenderChild(offscreen, oId, paramsChanged: false, forceRender: true);
        }

        private void RenderCenterButton(scoped ref FrameBuilder b)
        {
            Style btn = FrameBuilder.ButtonDefaultStyle with
            {
                Width = Dimension.Px(48f),
                Height = Dimension.Px(48f),
                BorderRadius = Corners.All(24f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, Id.Value, CenterBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, CenterBtnSlot);
            b.SetTestId(idx, Id.Value, CenterBtnKey, "marker-center-btn");
            Style txt = Style.Default with { FontSize = 12f, FontWeight = 700, TextColor = ColorToken.FromHexRgba(0x0F1117FFu) };
            _ = b.Text(in txt, "PIN"u8);
            b.CloseBox();
        }

        private static void RenderRightEdgeBadge(scoped ref FrameBuilder b)
        {
            Style box = Style.Default with
            {
                Padding = new Edges(6f, 12f, 6f, 12f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in box);
            Style txt = Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in txt, "Right Edge Badge"u8);
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == CenterBtnSlot && e.Kind == UiEventKind.Click)
            {
                CenterMarkerClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class OffscreenExportScene(
        MapController controller,
        IMapTileSource tiles,
        MapPolyline[] tracks) : RaviaComponent
    {
        private static readonly byte[] SamplePinPngBytes = CreateSamplePinPng();

        private static readonly RenderFragmentDelegate RenderMarkerDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                ((OffscreenExportScene)owner).RenderMarker(ref fb, ownerId);

        private static readonly RenderFragmentDelegate RenderThumbPinDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                RenderThumbPin(ref fb, ownerId);

        private static readonly RenderFragmentDelegate RenderImageThumbPinDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                RenderImageThumbPin(ref fb, ownerId);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var markerFrag = new RenderFragment(this, selfId, RenderMarkerDelegate);
            MapView mv = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapView(), out ComponentId mvId);
            mv.Controller = controller;
            mv.TileSource = tiles;
            mv.Polylines = tracks;
            mv.ShowScaleBar = true;
            mv.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            mv.ChildContent = markerFrag;
            b.RenderChild(mv, mvId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarker(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            var pinFrag = new RenderFragment(this, ownerId, RenderThumbPinDelegate);
            MapMarker mm = GetOrMount(ref b, ownerId, 2u, 2u, static () => new MapMarker(), out ComponentId mmId);
            mm.Latitude = 46.5475;
            mm.Longitude = 7.9826;
            mm.AnchorX = 0.5f;
            mm.AnchorY = 0.5f;
            mm.Width = 44f;
            mm.Height = 44f;
            mm.ChildContent = pinFrag;
            b.RenderChild(mm, mmId, paramsChanged: false, forceRender: true);

            var imgPinFrag = new RenderFragment(this, ownerId, RenderImageThumbPinDelegate);
            MapMarker imgMarker = GetOrMount(ref b, ownerId, 4u, 4u, static () => new MapMarker(), out ComponentId imgMarkerId);
            imgMarker.Latitude = 46.5935;
            imgMarker.Longitude = 7.9091;
            imgMarker.AnchorX = 0.5f;
            imgMarker.AnchorY = 0.5f;
            imgMarker.Width = 44f;
            imgMarker.Height = 44f;
            imgMarker.ChildContent = imgPinFrag;
            b.RenderChild(imgMarker, imgMarkerId, paramsChanged: false, forceRender: true);
        }

        private static void RenderThumbPin(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            MapThumbnailPin pin = GetOrMount(ref b, ownerId, 3u, 3u, static () => new MapThumbnailPin(), out ComponentId pinId);
            pin.Label = "JJ";
            pin.Selected = true;
            b.RenderChild(pin, pinId, paramsChanged: false);
        }

        private static void RenderImageThumbPin(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            MapThumbnailPin pin = GetOrMount(ref b, ownerId, 5u, 5u, static () => new MapThumbnailPin(), out ComponentId pinId);
            pin.Source = ImageSource.FromBytes("lauterbrunnen-pin-png", SamplePinPngBytes);
            pin.AriaLabel = "Lauterbrunnen Photo";
            pin.Selected = false;
            b.RenderChild(pin, pinId, paramsChanged: false);
        }

        private static byte[] CreateSamplePinPng()
        {
            using UnmanagedByteBuffer buf = ProceduralMapTileSource.GenerateTilePng(new MapTileKey(5, 16, 11, 1));
            return buf.WrittenSpan.ToArray();
        }
    }

    private sealed class TrackingDecoderBackend : IImageDecoderBackend
    {
        private uint _nextHandle = 1;
        public int StagedHandles { get; private set; }
        public int ReleasedHandles { get; private set; }

        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            if (encodedBytes.Length >= 8)
            {
                decodedPtr = 0x1234;
                metadata = new DecodedImageMetadata(256, 256, 256, 256);
                return true;
            }

            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            StagedHandles++;
            handle = new ImageHandle(_nextHandle++, 1);
            return true;
        }

        public void ReleaseImage(ImageHandle handle)
        {
            if (handle.IsValid)
            {
                ReleasedHandles++;
            }
        }

        public int DrainEvictedImages(Span<ImageHandle> destination) => 0;
    }

    private sealed class FailingSyncLoader(bool throwOnSync) : ICustomImageLoader
    {
        public ValueTask<UnmanagedByteBuffer?> FetchAsync(string cacheKey, CancellationToken ct) =>
            new((UnmanagedByteBuffer?)null);

        public UnmanagedByteBuffer? TryFetchSync(string cacheKey) =>
            throwOnSync ? throw new IOException("Simulated sync failure") : null;
    }

    private sealed class ValidSyncLoader : ICustomImageLoader
    {
        public ValueTask<UnmanagedByteBuffer?> FetchAsync(string cacheKey, CancellationToken ct) =>
            new(TryFetchSync(cacheKey));

        public UnmanagedByteBuffer? TryFetchSync(string cacheKey)
        {
            var buf = new UnmanagedByteBuffer(16);
            _ = buf.TryAppend("0123456789ABCDEF"u8, 64);
            return buf;
        }
    }

    private sealed class ThumbnailPinInteractionScene : RaviaComponent
    {
        public readonly MapController Map = new(new GeoPoint(46.575, 7.975), zoom: 10.0);
        private readonly ProceduralMapTileSource _tiles = MapTileSources.CreateProcedural();
        public int ClickCount { get; private set; }
        public string? LastSelectedKey { get; private set; }

        private static readonly RenderFragmentDelegate RenderMarkersDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                ((ThumbnailPinInteractionScene)owner).RenderMarkers(ref fb, ownerId);

        private static readonly RenderFragmentDelegate<int> RenderPinTemplateDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in int index) =>
                ((ThumbnailPinInteractionScene)owner).RenderPin(ref fb, ownerId, index);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var children = new RenderFragment(this, selfId, RenderMarkersDelegate);
            MapView mv = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapView(), out ComponentId mvId);
            mv.Controller = Map;
            mv.TileSource = _tiles;
            mv.TestId = "pin-map";
            mv.ShowScaleBar = false;
            mv.Attribution = "";
            mv.Style = StyleOverride.Empty.WithWidth(Dimension.Px(480f)).WithHeight(Dimension.Px(360f));
            mv.ChildContent = children;
            b.RenderChild(mv, mvId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarkers(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            var template = new RenderFragment<int>(this, ownerId, RenderPinTemplateDelegate);
            MapMarker mm = GetOrMount(ref b, ownerId, 2u, 2u, static () => new MapMarker(), out ComponentId mmId);
            mm.Latitude = 46.575;
            mm.Longitude = 7.975;
            mm.AnchorX = 0.5f;
            mm.AnchorY = 0.5f;
            mm.Width = 44f;
            mm.Height = 44f;
            mm.Index = 0;
            mm.Template = template;
            b.RenderChild(mm, mmId, paramsChanged: false, forceRender: true);
        }

        private void RenderPin(scoped ref FrameBuilder b, ComponentId ownerId, int index)
        {
            MapThumbnailPin pin = GetOrMount(ref b, ownerId, 3u, (uint)(100 + index), static () => new MapThumbnailPin(), out ComponentId pinId);
            pin.Label = "A0";
            pin.PinKey = "alpine-0";
            pin.TestId = "thumb-pin-0";
            pin.OnClick = new RaviaCallback(this, static owner => ((ThumbnailPinInteractionScene)owner).ClickCount++);
            pin.OnSelect = new RaviaCallback<string>(this, static (owner, key) => ((ThumbnailPinInteractionScene)owner).LastSelectedKey = key);
            b.RenderChild(pin, pinId, paramsChanged: true);
        }
    }
}
