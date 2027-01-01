using System.Text.Json;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5c3bMapLibreTier2ComponentTests
{
    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count;
        public void OnObservableChanged() => Count++;
    }

    private sealed class Tier2Harness : RaviaComponent
    {
        public required MapLibreController Controller { get; set; }
        public MapEdgeInsets? CameraPadding { get; set; }
        public bool MountMap { get; set; } = true;
        public bool IncludeMarker { get; set; }

        public int MoveStartCount;
        public int MoveCount;
        public int MoveEndCount;
        public int StyleImageMissingCount;
        public string? LastMissingImageId;
        public int SourceDataCount;
        public string? LastSourceDataId;

        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMove;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveEnd;
        private readonly RaviaCallback<string> _onStyleImageMissing;
        private readonly RaviaCallback<MapSourceDataEvent> _onSourceData;

        private static readonly RenderFragmentDelegate RenderMarkerDelegate =
            static (object owner, scoped ref FrameBuilder cb, ComponentId ownerId, uint _) =>
                ((Tier2Harness)owner).RenderMarker(ref cb, ownerId);

        private static readonly RenderFragmentDelegate<int> RenderPinDelegate =
            static (object _, scoped ref FrameBuilder mb, ComponentId _, uint _, in int _) =>
            {
                Style pin = Style.Default with
                {
                    Width = Dimension.Px(24f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                _ = mb.OpenBox(in pin);
                mb.CloseBox();
            };

        public Tier2Harness()
        {
            _onMoveStart = new RaviaCallback<MapLibreCameraEvent>(this, static (c, _) => ((Tier2Harness)c).MoveStartCount++);
            _onMove = new RaviaCallback<MapLibreCameraEvent>(this, static (c, _) => ((Tier2Harness)c).MoveCount++);
            _onMoveEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (c, _) => ((Tier2Harness)c).MoveEndCount++);
            _onStyleImageMissing = new RaviaCallback<string>(this, static (c, id) =>
            {
                var h = (Tier2Harness)c;
                h.StyleImageMissingCount++;
                h.LastMissingImageId = id;
            });
            _onSourceData = new RaviaCallback<MapSourceDataEvent>(this, static (c, ev) =>
            {
                var h = (Tier2Harness)c;
                h.SourceDataCount++;
                h.LastSourceDataId = ev.SourceId;
            });
        }

        public void TriggerRefresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!MountMap)
            {
                Style empty = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
                _ = b.OpenBox(in empty);
                b.CloseBox();
                return;
            }

            MapLibreView map = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId mapId);
            map.Controller = Controller;
            map.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            map.CameraPadding = CameraPadding;
            map.OnMoveStart = _onMoveStart;
            map.OnMove = _onMove;
            map.OnMoveEnd = _onMoveEnd;
            map.OnStyleImageMissing = _onStyleImageMissing;
            map.OnSourceData = _onSourceData;
            map.TestId = "tier2-map";
            map.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            map.ChildContent = IncludeMarker
                ? new RenderFragment(this, selfId, RenderMarkerDelegate)
                : default;
            b.RenderChild(map, mapId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarker(scoped ref FrameBuilder cb, ComponentId ownerId)
        {
            MapMarker m = GetOrMount(ref cb, ownerId, 2u, 2u, static () => new MapMarker(), out ComponentId mId);
            m.Latitude = 50.0647;
            m.Longitude = 19.9450;
            m.Width = 24f;
            m.Height = 24f;
            m.AnchorX = 0.5f;
            m.AnchorY = 0.5f;
            m.Index = 0;
            m.Template = new RenderFragment<int>(this, ownerId, RenderPinDelegate);
            cb.RenderChild(m, mId, paramsChanged: false, forceRender: true);
        }
    }

    // Must-Fail #1: Steady-state render, pan/wheel, and CameraPadding frames with OnStyleImageMissing,
    // OnSourceData, and CameraPadding bound allocate 0 B on the managed GC heap and settle to 0 idle demands.
    [Fact]
    public async Task M5c3b_SteadyState_Render_Padding_Events_ZeroGc()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        int ctrlMoveCount = 0;
        ctrl.MoveStarted += _ => ctrlMoveCount++;
        ctrl.Moved += _ => ctrlMoveCount++;
        ctrl.MoveEnded += _ => ctrlMoveCount++;
        ctrl.StyleImageMissing += _ => { };
        ctrl.SourceData += _ => { };

        var root = new Tier2Harness
        {
            Controller = ctrl,
            CameraPadding = new MapEdgeInsets(Top: 16, Right: 24, Bottom: 120, Left: 32),
            IncludeMarker = true,
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Warm up pan + wheel + CameraPadding update paths before measuring steady-state GC.
        var padAlt = new MapEdgeInsets(Top: 20, Right: 24, Bottom: 100, Left: 32);
        var padBase = new MapEdgeInsets(Top: 16, Right: 24, Bottom: 120, Left: 32);
        root.CameraPadding = padAlt;
        root.TriggerRefresh();
        _ = host.Pump();
        root.CameraPadding = padBase;
        root.TriggerRefresh();
        _ = host.Pump();
        await host.DragAsync(new UiPoint(320f, 240f), new UiPoint(350f, 230f), steps: 3);
        await host.SendWheelAsync(320f, 240f, deltaX: 0f, deltaY: 120f);
        await host.WaitForSettledAsync();

        // Verify true 0.0% idle CPU.
        int demandsBeforeIdle = mock.DemandedFrameCount;
        for (int i = 0; i < 10; i++)
        {
            _ = host.Pump();
        }

        Assert.Equal(demandsBeforeIdle, mock.DemandedFrameCount);

        // Measure steady-state GC allocation across full Render (host.Pump), CameraPadding update,
        // pan drag, wheel scroll, and viewport tick with OnStyleImageMissing/OnSourceData bound.
        var interaction = new InteractionController();
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 300f, 220f);
        int ctrlMoveBefore = ctrlMoveCount;

        long before = GC.GetAllocatedBytesForCurrentThread();
        root.CameraPadding = padAlt;
        root.TriggerRefresh();
        _ = host.Pump();
        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 300f, 220f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 320f, 230f);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 320f, 230f);
        _ = interaction.HandleScroll(host.Arena, host.ComponentHost, 320f, 230f, 0f, 120f);
        for (int i = 0; i < 6; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
        Assert.True(ctrlMoveCount > ctrlMoveBefore);
    }

    // Must-Fail #2: GeoJSON clustering options, geoJson: null, cluster queries (children/leaves/expansionZoom),
    // clusterProperties aggregation, fixed-options guard (pre-style & post-style), and Add->Remove->Add.
    [Fact]
    public async Task M5c3b_GeoJsonClustering_Options_FifoUpsert_ClusterQueries_And_Guard()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.06, 19.94),
            zoom: 11.0,
            engineFactory: _ => mock);

        string clusteredPoints = """
            {
              "type": "FeatureCollection",
              "features": [
                {"type":"Feature","id":1,"properties":{"name":"P1","weight":10},"geometry":{"type":"Point","coordinates":[19.9350,50.0600]}},
                {"type":"Feature","id":2,"properties":{"name":"P2","weight":20},"geometry":{"type":"Point","coordinates":[19.9360,50.0605]}},
                {"type":"Feature","id":3,"properties":{"name":"P3","weight":30},"geometry":{"type":"Point","coordinates":[19.9370,50.0610]}},
                {"type":"Feature","id":4,"properties":{"name":"P4","weight":40},"geometry":{"type":"Point","coordinates":[19.9380,50.0615]}},
                {"type":"Feature","id":5,"properties":{"name":"Far","weight":5},"geometry":{"type":"Point","coordinates":[21.0122,52.2297]}}
              ]
            }
            """;

        var clusterOpts = new MapGeoJsonSourceOptions
        {
            Cluster = true,
            ClusterRadius = 64,
            ClusterMaxZoom = 14.0,
            ClusterMinPoints = 2,
            ClusterPropertiesJson = """{"total_weight":["+",["get","weight"]]}""",
            MinZoom = 0.0,
            MaxZoom = 18.0,
            Tolerance = 0.375,
            Buffer = 128,
            LineMetrics = false,
        };

        // Pre-style AddGeoJsonSourceAsync with geoJson: null + subsequent SetGeoJsonSourceAsync data.
        Task addEmptyTask = ctrl.AddGeoJsonSourceAsync("pois", geoJson: null, options: clusterOpts, attribution: "Test");
        Task dataTask = ctrl.SetGeoJsonSourceAsync("pois", clusteredPoints);
        Task syncTask = ctrl.SetGeoJsonSourceSynchronousTilingAsync("pois", true);

        // Pre-style conflicting options must throw InvalidOperationException immediately.
        var conflictingOpts = clusterOpts with { ClusterRadius = 32 };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.SetGeoJsonSourceAsync("pois", clusteredPoints, conflictingOpts));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.SetGeoJsonSourceUrlAsync("pois", "https://example.test/pois.geojson", conflictingOpts));

        // Pre-style duplicate AddGeoJsonSourceAsync also throws.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.AddGeoJsonSourceAsync("pois", clusteredPoints, clusterOpts));

        // Mount and complete style load so FIFO pre-style queue flushes.
        var root = new Tier2Harness { Controller = ctrl };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();
        mock.CompleteStyleLoad();
        await host.WaitForSettledAsync();

        await Task.WhenAll(addEmptyTask, dataTask, syncTask);

        // Query source features — should produce at least one cluster containing the 4 Kraków points + 1 unclustered far point.
        IReadOnlyList<MapSourceFeature> features = await ctrl.QuerySourceFeaturesAsync("pois");
        Assert.True(features.Count >= 2);

        MapSourceFeature cluster = features.First(static f => f.PropertiesJson.Contains("\"cluster\":true", StringComparison.Ordinal));
        using (var doc = JsonDocument.Parse(cluster.PropertiesJson))
        {
            Assert.True(doc.RootElement.GetProperty("cluster").GetBoolean());
            uint clusterId = doc.RootElement.GetProperty("cluster_id").GetUInt32();
            int pointCount = doc.RootElement.GetProperty("point_count").GetInt32();
            Assert.Equal(4, pointCount);
            Assert.Equal(100.0, doc.RootElement.GetProperty("total_weight").GetDouble(), 3);

            // Children, Leaves with limit/offset pagination, and ExpansionZoom
            IReadOnlyList<MapSourceFeature> children = await ctrl.GetClusterChildrenAsync("pois", clusterId);
            Assert.True(children.Count > 0);

            IReadOnlyList<MapSourceFeature> page1 = await ctrl.GetClusterLeavesAsync("pois", clusterId, limit: 2, offset: 0);
            IReadOnlyList<MapSourceFeature> page2 = await ctrl.GetClusterLeavesAsync("pois", clusterId, limit: 2, offset: 2);
            IReadOnlyList<MapSourceFeature> page3 = await ctrl.GetClusterLeavesAsync("pois", clusterId, limit: 2, offset: 10);
            Assert.Equal(2, page1.Count);
            Assert.Equal(2, page2.Count);
            Assert.Empty(page3);

            uint expansionZoom = await ctrl.GetClusterExpansionZoomAsync("pois", clusterId);
            Assert.True(expansionZoom > 11 && expansionZoom <= 15);
        }

        // Updating data with matching options preserves clustering options; conflicting options throw post-style.
        await ctrl.SetGeoJsonSourceAsync("pois", clusteredPoints, clusterOpts);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.SetGeoJsonSourceAsync("pois", clusteredPoints, conflictingOpts));

        // Add -> Remove -> Add with new options succeeds!
        await ctrl.RemoveSourceAsync("pois");
        await ctrl.AddGeoJsonSourceAsync("pois", clusteredPoints, conflictingOpts);
        await ctrl.SetGeoJsonSourceUrlAsync("pois-url", "https://example.test/data.geojson", new MapGeoJsonSourceOptions { Cluster = true });
        await ctrl.SetGeoJsonSourceUrlAsync("pois-url", "https://example.test/data2.geojson");
    }

    // Must-Fail #4: Custom sprites straight->premultiplied RGBA8 math, HasImage/RemoveImage,
    // OnStyleImageMissing (view+controller without NotifyChanged), BuildImageSourceJson [lon,lat],
    // and geo-referenced image overlays CRUD + ListSourcesAsync Image kind.
    [Fact]
    public async Task M5c3b_CustomSprites_Premultiply_OwnedBufferCleanup_MissingImage_And_Overlays()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(engineFactory: _ => mock);
        var root = new Tier2Harness { Controller = ctrl };

        int controllerMissingCount = 0;
        string? controllerMissingId = null;
        ctrl.StyleImageMissing += id =>
        {
            controllerMissingCount++;
            controllerMissingId = id;
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Track NotifyChanged() after style loaded
        var observer = new CountingObserver();
        ctrl.Subscribe(observer);

        // Straight RGBA8 premultiplication verification: (200, 100, 50, 128) -> (100, 50, 25, 128)
        byte[] straight = [200, 100, 50, 128, 255, 0, 128, 0];
        var straightImg = new MapImageData(2, 1, straight, IsPremultiplied: false);
        using (var owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in straightImg, nameof(straightImg)))
        {
            Assert.Equal((nuint)8, owned.ByteLength);
            unsafe
            {
                Assert.Equal((byte)100, owned.Pointer[0]);
                Assert.Equal((byte)50, owned.Pointer[1]);
                Assert.Equal((byte)25, owned.Pointer[2]);
                Assert.Equal((byte)128, owned.Pointer[3]);
                Assert.Equal((byte)0, owned.Pointer[4]);
                Assert.Equal((byte)0, owned.Pointer[5]);
                Assert.Equal((byte)0, owned.Pointer[6]);
                Assert.Equal((byte)0, owned.Pointer[7]);
            }
        }

        // Already premultiplied pass-through
        byte[] premul = [100, 50, 25, 128];
        var premulImg = new MapImageData(1, 1, premul, IsPremultiplied: true);
        using (var ownedPremul = OwnedRgbaBuffer.CreatePremultipliedCopy(in premulImg, nameof(premulImg)))
        {
            unsafe
            {
                Assert.Equal((byte)100, ownedPremul.Pointer[0]);
                Assert.Equal((byte)128, ownedPremul.Pointer[3]);
            }
        }

        // AddImageAsync / HasImageAsync / RemoveImageAsync
        Assert.False(await ctrl.HasImageAsync("badge"));
        await ctrl.AddImageAsync(
            "badge",
            new MapImageData(2, 1, straight),
            new MapStyleImageOptions
            {
                PixelRatio = 2.0f,
                Sdf = false,
                StretchX = [new MapImageStretch(0f, 2f)],
                StretchY = [new MapImageStretch(0f, 1f)],
                Content = new MapImageContent(0f, 0f, 2f, 1f),
                TextFitWidth = MapStyleImageTextFit.StretchOrShrink,
                TextFitHeight = MapStyleImageTextFit.StretchOnly,
            });
        Assert.True(await ctrl.HasImageAsync("badge"));
        await ctrl.RemoveImageAsync("badge");
        Assert.False(await ctrl.HasImageAsync("badge"));
        await host.WaitForSettledAsync();

        // OnStyleImageMissing fires on both view and controller without NotifyChanged()
        int demandsBefore = mock.DemandedFrameCount;
        mock.SimulateStyleImageMissing("missing-pin");
        _ = host.ComponentHost.TickGpuViewports(1f / 60f);

        Assert.Equal(1, root.StyleImageMissingCount);
        Assert.Equal("missing-pin", root.LastMissingImageId);
        Assert.Equal(1, controllerMissingCount);
        Assert.Equal("missing-pin", controllerMissingId);
        Assert.Equal(0, observer.Count);
        Assert.Equal(demandsBefore, mock.DemandedFrameCount);

        // BuildImageSourceJson must emit [lon, lat] order (GeoJSON/MapLibre spec)
        var quad = new MapImageQuad(
            TopLeft: new GeoPoint(50.10, 19.90),
            TopRight: new GeoPoint(50.10, 20.00),
            BottomRight: new GeoPoint(50.00, 20.00),
            BottomLeft: new GeoPoint(50.00, 19.90));
        string imgJson = MapLibreJsonHelpers.BuildImageSourceJson(quad, "https://example.test/radar.png");
        using (var doc = JsonDocument.Parse(imgJson))
        {
            Assert.Equal("image", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("https://example.test/radar.png", doc.RootElement.GetProperty("url").GetString());
            JsonElement coords = doc.RootElement.GetProperty("coordinates");
            Assert.Equal(4, coords.GetArrayLength());
            Assert.Equal(19.90, coords[0][0].GetDouble(), 4);
            Assert.Equal(50.10, coords[0][1].GetDouble(), 4);
        }

        // Image source overlays CRUD + ListSourcesAsync Image kind
        await ctrl.AddImageSourceAsync("radar", quad, new MapImageData(2, 1, straight));
        MapImageQuad? fetched = await ctrl.GetImageSourceCoordinatesAsync("radar");
        Assert.Equal(quad, fetched);

        var shiftedQuad = new MapImageQuad(
            new GeoPoint(50.20, 19.80),
            new GeoPoint(50.20, 20.10),
            new GeoPoint(49.90, 20.10),
            new GeoPoint(49.90, 19.80));
        await ctrl.SetImageSourceCoordinatesAsync("radar", shiftedQuad);
        Assert.Equal(shiftedQuad, await ctrl.GetImageSourceCoordinatesAsync("radar"));

        await ctrl.UpdateImageSourceImageAsync("radar", new MapImageData(1, 1, premul, IsPremultiplied: true));
        await ctrl.SetImageSourceUrlAsync("radar", "https://example.test/radar2.png");
        await ctrl.AddImageSourceFromUrlAsync("radar-url", quad, "https://example.test/radar3.png");

        IReadOnlyList<MapStyleSourceInfo> sources = await ctrl.ListSourcesAsync();
        Assert.Contains(sources, static s => s.Id == "radar" && s.Kind == MapStyleSourceKind.Image);
        Assert.Contains(sources, static s => s.Id == "radar-url" && s.Kind == MapStyleSourceKind.Image);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctrl.GetImageSourceCoordinatesAsync("does-not-exist"));
    }

    // Must-Fail #6: CameraPadding no-op/immediate/animated, <MapLibreView CameraPadding /> swap/unmount/null/invalid,
    // FitBounds margin vs padding split, 0-frame <MapMarker> shift, and balanced Move* lifecycle.
    [Fact]
    public async Task M5c3b_CameraPadding_MarginSplit_PreMapReady_MarkerShift_And_Lifecycle()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        var root = new Tier2Harness
        {
            Controller = ctrl,
            IncludeMarker = true,
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Capture marker screen position with zero padding.
        GeoPoint centerPt = new(50.0647, 19.9450);
        Assert.True(ctrl.Engine.CurrentProjector.TryProject(centerPt.Latitude, centerPt.Longitude, out float baseX, out float baseY));

        // No-op SetPadding skips demand.
        int demandsBeforeNoop = mock.DemandedFrameCount;
        ctrl.SetPadding(MapEdgeInsets.Zero);
        Assert.Equal(demandsBeforeNoop, mock.DemandedFrameCount);

        // Apply asymmetric padding (Top:10, Right:20, Bottom:160, Left:40) -> optical center shifts right & up!
        var asymmetric = new MapEdgeInsets(Top: 10, Right: 20, Bottom: 160, Left: 40);
        int moveStartBefore = root.MoveStartCount;
        int moveEndBefore = root.MoveEndCount;
        ctrl.SetPadding(asymmetric, durationMs: 0);
        Assert.Equal(asymmetric, ctrl.Padding);

        await host.WaitForSettledAsync();

        Assert.Equal(asymmetric, ctrl.RenderedPadding);
        Assert.True(ctrl.Engine.CurrentProjector.TryProject(centerPt.Latitude, centerPt.Longitude, out float shiftedX, out float shiftedY));
        // (Left - Right) / 2 = +10; (Top - Bottom) / 2 = -75
        Assert.InRange(shiftedX - baseX, 9.0f, 11.0f);
        Assert.InRange(shiftedY - baseY, -76.0f, -74.0f);

        // Balanced MoveStart/MoveEnd on padding-only change.
        Assert.True(root.MoveStartCount > moveStartBefore);
        Assert.Equal(root.MoveStartCount, root.MoveEndCount);
        Assert.True(root.MoveEndCount > moveEndBefore);

        // FitBounds(float paddingPt) preserves active CameraPadding (margin-only)!
        var bounds = new GeoBounds(50.00, 19.90, 50.12, 20.00);
        ctrl.FitBounds(bounds, paddingPt: 24f, maxZoom: 15.0);
        Assert.Equal(asymmetric, ctrl.Padding);
        MapCameraState previewMargin = await ctrl.CameraForBoundsAsync(bounds, paddingPt: 24f);
        Assert.True(previewMargin.Zoom > 0);
        Assert.Equal(asymmetric, ctrl.Padding);

        // FitBounds(MapEdgeInsets padding) updates Controller.Padding!
        var newPad = new MapEdgeInsets(Top: 20, Right: 30, Bottom: 80, Left: 10);
        ctrl.FitBounds(bounds, padding: newPad, margin: new MapEdgeInsets(8, 8, 8, 8));
        Assert.Equal(newPad, ctrl.Padding);
        MapCameraState previewPad = await ctrl.CameraForBoundsAsync(bounds, padding: newPad, margin: new MapEdgeInsets(4, 4, 4, 4));
        Assert.True(previewPad.Zoom > 0);

        // JumpTo/EaseTo/FlyTo with padding: null preserves padding; explicit padding updates it.
        ctrl.JumpTo(centerPt, zoom: 13.0);
        Assert.Equal(newPad, ctrl.Padding);
        var easePad = new MapEdgeInsets(Top: 5, Right: 15, Bottom: 25, Left: 35);
        ctrl.EaseTo(centerPt, zoom: 13.5, durationMs: 100, padding: easePad);
        Assert.Equal(easePad, ctrl.Padding);
        var flyPad = new MapEdgeInsets(Top: 0, Right: 0, Bottom: 60, Left: 0);
        ctrl.FlyTo(centerPt, zoom: 14.0, durationMs: 100, padding: flyPad);
        Assert.Equal(flyPad, ctrl.Padding);

        // <MapLibreView CameraPadding /> semantics:
        // 1. Setting CameraPadding = A applies A.
        var padA = new MapEdgeInsets(Top: 12, Right: 12, Bottom: 90, Left: 12);
        root.CameraPadding = padA;
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(padA, ctrl.Padding);

        // 2. Setting CameraPadding = null leaves Controller.Padding untouched and allows imperative SetPadding.
        root.CameraPadding = null;
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(padA, ctrl.Padding);
        var imperativePad = new MapEdgeInsets(Top: 0, Right: 0, Bottom: 40, Left: 0);
        ctrl.SetPadding(imperativePad);
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(imperativePad, ctrl.Padding);

        // 3. Transitioning A -> null -> A re-applies A!
        root.CameraPadding = padA;
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(padA, ctrl.Padding);

        // 4. Invalid CameraPadding (negative / NaN) is ignored safely during Render without throwing.
        root.CameraPadding = new MapEdgeInsets(-5, 0, double.NaN, 0);
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(padA, ctrl.Padding);

        // 5. Controller swap resets _appliedCameraPadding so new controller receives CameraPadding.
        using var mock2 = new MockMapLibreEngine();
        using var ctrl2 = new MapLibreController(engineFactory: _ => mock2);
        root.CameraPadding = padA;
        root.Controller = ctrl2;
        root.TriggerRefresh();
        _ = host.Pump();
        Assert.Equal(padA, ctrl2.Padding);

        // 6. Unmount resets _appliedCameraPadding cleanly.
        root.MountMap = false;
        root.TriggerRefresh();
        _ = host.Pump();
    }

    // Must-Fail #7: OnSourceData & OnStyleImageMissing preserve 0.0% idle CPU and don't trigger NotifyChanged();
    // pre-style Tier 2 commands honor CancellationToken, fault on style load error, and dispose OwnedRgbaBuffer cleanly.
    [Fact]
    public async Task M5c3b_OnSourceData_IdleCpu_NoSpuriousNotify_And_PreStyleQueueCancellation()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(engineFactory: _ => mock);
        var root = new Tier2Harness { Controller = ctrl };

        int ctrlSourceDataCount = 0;
        string? ctrlSourceId = null;
        ctrl.SourceData += ev =>
        {
            ctrlSourceDataCount++;
            ctrlSourceId = ev.SourceId;
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        var observer = new CountingObserver();
        ctrl.Subscribe(observer);
        int demandsBefore = mock.DemandedFrameCount;

        mock.SimulateSourceData("openmaptiles");
        _ = host.ComponentHost.TickGpuViewports(1f / 60f);

        Assert.Equal(1, root.SourceDataCount);
        Assert.Equal("openmaptiles", root.LastSourceDataId);
        Assert.Equal(1, ctrlSourceDataCount);
        Assert.Equal("openmaptiles", ctrlSourceId);
        Assert.Equal(0, observer.Count);
        Assert.Equal(demandsBefore, mock.DemandedFrameCount);

        // Pre-style queue: cancel one sprite upload (OwnedRgbaBuffer freed on cancel), let others fault on style error.
        using var cts = new CancellationTokenSource();
        byte[] rgba = [255, 0, 0, 255];
        Task canceledSprite = ctrl.AddImageAsync("cancel-me", new MapImageData(1, 1, rgba), ct: cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledSprite);

        Task queuedImageOverlay = ctrl.AddImageSourceAsync(
            "fault-overlay",
            new MapImageQuad(new GeoPoint(1, 0), new GeoPoint(1, 1), new GeoPoint(0, 1), new GeoPoint(0, 0)),
            new MapImageData(1, 1, rgba));
        Task queuedSprite = ctrl.AddImageAsync("fault-sprite", new MapImageData(1, 1, rgba));
        Task queuedRemoveSprite = ctrl.RemoveImageAsync("fault-sprite");

        // Trigger style error -> all queued Tier 2 ops fault cleanly and dispose native OwnedRgbaBuffer payloads.
        mock.SimulateStyleLoadFailure("Style load failed 500");
        _ = host.ComponentHost.TickGpuViewports(1f / 60f);

        await Assert.ThrowsAsync<InvalidOperationException>(() => queuedImageOverlay);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queuedSprite);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queuedRemoveSprite);

        // Pre-style queue also faults cleanly on Dispose() and frees OwnedRgbaBuffer.
        using var mockDispose = new MockMapLibreEngine(autoLoadStyle: false);
        var ctrlDispose = new MapLibreController(engineFactory: _ => mockDispose);
        Task pendingOnDispose = ctrlDispose.AddImageAsync("dispose-sprite", new MapImageData(1, 1, rgba));
        ctrlDispose.Dispose();
        InvalidOperationException disposeEx = await Assert.ThrowsAsync<InvalidOperationException>(() => pendingOnDispose);
        Assert.Contains("disposed", disposeEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task M5c3b_Tier2_PreStyleFlush_Validation_And_FilterEdgeCases()
    {
        // 1. Pre-style queueing & successful flush of ALL Tier 2 style commands in MapLibreController.Tier2.cs.
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(engineFactory: _ => mock);

        var quad = new MapImageQuad(new GeoPoint(50.1, 19.9), new GeoPoint(50.1, 20.0), new GeoPoint(50.0, 20.0), new GeoPoint(50.0, 19.9));
        var quad2 = new MapImageQuad(new GeoPoint(50.2, 19.8), new GeoPoint(50.2, 20.1), new GeoPoint(49.9, 20.1), new GeoPoint(49.9, 19.8));
        var img = new MapImageData(2, 2, new byte[16]);
        var geoOpts = new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 40, ClusterMaxZoom = 14 };

        Task t1 = ctrl.SetGeoJsonSourceAsync("pre-geo", """{"type":"FeatureCollection","features":[]}""", geoOpts);
        Task t2 = ctrl.SetGeoJsonSourceUrlAsync("pre-url", "https://example.test/a.geojson", geoOpts);
        Task t3 = ctrl.SetGeoJsonSourceSynchronousTilingAsync("pre-geo", true);
        Task t4 = ctrl.AddImageAsync("pre-sprite", img, new MapStyleImageOptions { PixelRatio = 2f });
        Task t5 = ctrl.AddImageSourceAsync("pre-img", quad, img);
        Task t6 = ctrl.UpdateImageSourceImageAsync("pre-img", img);
        Task t7 = ctrl.SetImageSourceUrlAsync("pre-img", "https://example.test/img.png");
        Task t8 = ctrl.SetImageSourceCoordinatesAsync("pre-img", quad2);
        Task t9 = ctrl.AddImageSourceFromUrlAsync("pre-img-url", quad, "https://example.test/img2.png");
        Task t10 = ctrl.RemoveImageAsync("pre-sprite");

        var root = new Tier2Harness { Controller = ctrl };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();
        mock.CompleteStyleLoad();
        await host.WaitForSettledAsync();

        await Task.WhenAll(t1, t2, t3, t4, t5, t6, t7, t8, t9, t10);
        Assert.False(await ctrl.HasImageAsync("pre-sprite"));
        Assert.Equal(quad2, await ctrl.GetImageSourceCoordinatesAsync("pre-img"));

        // 2. MapLibreTier2Types validation & equality edge cases.
        var o1 = new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 50, ClusterPropertiesJson = """{"s":["+",["get","x"]]}""" };
        var o2 = new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 50, ClusterPropertiesJson = """{"s":["+",["get","x"]]}""" };
        Assert.Equal(o1, o2);
        Assert.Equal(o1.GetHashCode(), o2.GetHashCode());
        Assert.NotEqual(o1, o2 with { ClusterRadius = 60 });

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { MinZoom = -1 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { MaxZoom = 31 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { Tolerance = -0.1 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { ClusterMaxZoom = -2 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { ClusterMinPoints = 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { ClusterPropertiesJson = "[1,2]" }));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.AddGeoJsonSourceAsync("x", options: new MapGeoJsonSourceOptions { ClusterPropertiesJson = "{bad" }));
        Assert.True(default(MapGeoJsonSourceOptions).IsEmpty);
        Assert.False(o1.IsEmpty);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync("bad0", new MapImageData(0, 2, new byte[8])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync("badS", new MapImageData(2, 2, new byte[16], Stride: 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync(
            "badStretch1", img, new MapStyleImageOptions { StretchX = [new MapImageStretch(5f, 2f)] }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync(
            "badStretch2", img, new MapStyleImageOptions { StretchX = [new MapImageStretch(0f, 5f), new MapImageStretch(3f, 8f)] }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync(
            "badContent", img, new MapStyleImageOptions { Content = new MapImageContent(5f, 0f, 2f, 4f) }));

        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetHttpHeaderRulesAsync(
            [new MapHttpHeaderRule("", [new MapHttpHeader("X-A", "1")])]));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetHttpHeaderRulesAsync(
            [new MapHttpHeaderRule("https://a/**", [new MapHttpHeader("Bad Header", "1")])]));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetUrlQueryRulesAsync(
            [new MapUrlQueryRule("", [new MapUrlQueryParameter("k", "v")])]));

        // 3. MapLibreFilterEvaluator edge cases: boolean/null roots, empty all/any, string compare, missing props/geom/id.
        string emptyFeat = """{"type":"Feature","properties":{"s1":"abc","s2":"xyz","n":null}}""";
        Assert.True(MapLibreFilterEvaluator.Matches("null", emptyFeat));
        Assert.True(MapLibreFilterEvaluator.Matches("true", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("false", emptyFeat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["all"]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["any"]""", emptyFeat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["<",["get","s1"],["get","s2"]]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["<",["get","s1"],10]""", emptyFeat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==",["get","n"],null]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["==",["geometry-type"],"Point"]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["==",["id"],1]""", emptyFeat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==",["get","s1"],["literal","abc"]]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["!"]""", emptyFeat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["unknown-op"]""", emptyFeat));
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
}
