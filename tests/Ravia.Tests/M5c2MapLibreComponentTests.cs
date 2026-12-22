using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c2MapLibreComponentTests
{
    private sealed class MapLibreHarness : RaviaComponent
    {
        private static readonly RenderFragmentDelegate RenderMarkersDelegate =
            static (object owner, scoped ref FrameBuilder cb, ComponentId ownerId, uint _) =>
                ((MapLibreHarness)owner).RenderMarkers(ref cb, ownerId);

        private static readonly RenderFragmentDelegate<int> RenderPinBoxDelegate =
            static (object _, scoped ref FrameBuilder mb, ComponentId _, uint _, in int idx) =>
            {
                Style box = Style.Default with
                {
                    Width = Dimension.Px(32f),
                    Height = Dimension.Px(32f),
                    Background = ColorToken.FromHexRgba(0x2563_EBFFu),
                };
                _ = mb.OpenBox(in box, stableKey: (uint)(1000 + idx));
                mb.CloseBox();
            };

        private static readonly RaviaCallbackDelegate StyleLoadedThunk =
            static owner => ((MapLibreHarness)owner).StyleLoadedCount++;

        private static readonly RaviaCallbackDelegate MapIdleThunk =
            static owner => ((MapLibreHarness)owner).MapIdleCount++;

        private static readonly RaviaCallbackDelegate<MapLibreTapEvent> MapClickThunk =
            static (owner, ev) => ((MapLibreHarness)owner).Taps.Add(ev);

        private static readonly RaviaCallbackDelegate<string> ErrorThunk =
            static (owner, msg) => ((MapLibreHarness)owner).Errors.Add(msg);

        public MapLibreController Controller { get; init; } = null!;
        public MapProjectionKind? Projection { get; set; }
        public MapLocationFix? UserLocation { get; set; }
        public bool ShowHeadingPuck { get; set; } = true;
        public WheelZoomMode WheelZoomMode { get; set; } = WheelZoomMode.Always;
        public StyleOverride? MapStyle { get; set; }
        public (string Id, double Lat, double Lon)[] Markers { get; set; } = [];
        public int RenderCount;
        public int StyleLoadedCount;
        public int MapIdleCount;
        public List<MapLibreTapEvent> Taps { get; } = [];
        public List<string> Errors { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            MapLibreView view = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId vId);
            view.Controller = Controller;
            view.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            view.Projection = Projection;
            view.UserLocation = UserLocation;
            view.ShowHeadingPuck = ShowHeadingPuck;
            view.ShowScaleBar = true;
            view.WheelZoomMode = WheelZoomMode;
            view.Style = MapStyle ?? StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            view.TestId = "test-maplibre";
            view.AriaLabel = "Interactive MapLibre map";
            view.OnStyleLoaded = new RaviaCallback(this, StyleLoadedThunk);
            view.OnMapIdle = new RaviaCallback(this, MapIdleThunk);
            view.OnMapClick = new RaviaCallback<MapLibreTapEvent>(this, MapClickThunk);
            view.OnError = new RaviaCallback<string>(this, ErrorThunk);
            view.ChildContent = Markers.Length == 0
                ? default
                : new RenderFragment(this, selfId, RenderMarkersDelegate);
            b.RenderChild(view, vId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarkers(scoped ref FrameBuilder cb, ComponentId ownerId)
        {
            var template = new RenderFragment<int>(this, ownerId, RenderPinBoxDelegate);
            for (int i = 0; i < Markers.Length; i++)
            {
                var m = Markers[i];
                MapMarker marker = GetOrMount(ref cb, ownerId, 10u, (uint)(i + 1), static () => new MapMarker(), out ComponentId mId);
                marker.Latitude = m.Lat;
                marker.Longitude = m.Lon;
                marker.AnchorX = 0.5f;
                marker.AnchorY = 0.5f;
                marker.Width = 32f;
                marker.Height = 32f;
                marker.TestId = m.Id;
                marker.Index = i;
                marker.Template = template;
                cb.RenderChild(marker, mId, paramsChanged: false, forceRender: true);
            }
        }
    }

    private sealed class ScrollWrappedMapHarness : RaviaComponent
    {
        public MapLibreController Controller { get; init; } = null!;
        public WheelZoomMode Mode { get; set; }

        public void SetMode(WheelZoomMode mode)
        {
            Mode = mode;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                OverflowY = OverflowAxis.Scroll,
                Direction = FlexDirection.Column,
            };
            uint scrollIdx = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, componentId: selfId.Value, stableKey: 42);
            b.SetTestId(scrollIdx, selfId.Value, 42u, "outer-scroll");

            MapLibreView map = GetOrMount(ref b, selfId, 2u, 2u, static () => new MapLibreView(), out ComponentId mapId);
            map.Controller = Controller;
            map.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            map.WheelZoomMode = Mode;
            map.Style = StyleOverride.Empty
                .WithWidth(Dimension.Px(400f))
                .WithHeight(Dimension.Px(300f))
                .WithFlexShrink(0f);
            map.TestId = "inner-map";
            b.RenderChild(map, mapId, paramsChanged: false, forceRender: true);

            Style filler = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(800f),
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in filler);
            b.CloseBox();
            b.CloseScrollView();
        }
    }

    [Fact]
    public async Task MapLibreView_Gestures_ShiftDrag3D_Click_Query_FlyTo_AndFitBounds()
    {
        using var mock = new MockMapLibreEngine();
        mock.AddMockFeature(new MapRenderedFeature(
            "poi-label",
            "openmaptiles",
            "poi",
            """{"type":"Feature","properties":{"name":"Wawel"}}""",
            """{"name":"Wawel"}"""));
        mock.AddMockFeature(new MapRenderedFeature(
            "road-primary",
            "openmaptiles",
            "transportation",
            """{"type":"Feature","properties":{"class":"primary"}}""",
            """{"class":"primary"}"""));

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            pitch: 10.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator,
            engineFactory: _ => mock);

        var harness = new MapLibreHarness
        {
            Controller = ctrl,
            UserLocation = new MapLocationFix(new GeoPoint(50.0647, 19.9450), HeadingDegrees: 90.0, AccuracyMeters: 30.0),
        };

        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        Assert.True(ctrl.IsStyleLoaded);
        Assert.Equal(1, harness.StyleLoadedCount);
        Assert.True(mock.PresentedFrameCount >= 1);

        // Wheel zoom in
        double zoomBeforeWheel = ctrl.Zoom;
        await host.SendWheelAsync(400f, 300f, deltaX: 0f, deltaY: 120f);
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom > zoomBeforeWheel);

        // Bare drag pans center
        GeoPoint centerBeforePan = ctrl.Center;
        await host.DragAsync(new UiPoint(400f, 300f), new UiPoint(480f, 340f), steps: 5);
        await host.WaitForSettledAsync();
        Assert.NotEqual(centerBeforePan, ctrl.Center);

        // Shift+Drag adjusts 3D pitch & bearing
        double bearingBefore = ctrl.Bearing;
        double pitchBefore = ctrl.Pitch;
        await host.DragAsync(new UiPoint(400f, 300f), new UiPoint(460f, 240f), modifiers: KeyModifiers.Shift, steps: 5);
        await host.WaitForSettledAsync();
        Assert.NotEqual(bearingBefore, ctrl.Bearing);
        Assert.True(ctrl.Pitch > pitchBefore);
        Assert.InRange(ctrl.Pitch, 0.0, MapCameraState.MaxPitchDegrees);

        // Pinch zoom
        double zoomBeforePinch = ctrl.Zoom;
        await host.PinchAsync(new UiPoint(400f, 300f), scaleDelta: 1.5f, steps: 4);
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom > zoomBeforePinch);

        // Double tap zooms in by ~1
        double zoomBeforeDbl = ctrl.Zoom;
        await host.DoubleTapAsync(UiTarget.ByKey("test-maplibre"));
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom > zoomBeforeDbl);

        // Click fires OnMapClick with unprojected GeoPoint
        await host.TapAsync(UiTarget.ByKey("test-maplibre"));
        await host.WaitForSettledAsync();
        Assert.NotEmpty(harness.Taps);
        Assert.True(harness.Taps[0].Coordinate.IsFinite);

        // QueryRenderedFeatures filters by layerIds
        IReadOnlyList<MapRenderedFeature> allHits = await ctrl.QueryRenderedFeaturesAsync(400f, 300f);
        Assert.Equal(2, allHits.Count);
        IReadOnlyList<MapRenderedFeature> filteredHits = await ctrl.QueryRenderedFeaturesAsync(400f, 300f, ["poi-label"]);
        Assert.Single(filteredHits);
        Assert.Equal("poi-label", filteredHits[0].LayerId);

        IReadOnlyList<MapRenderedFeature> boxHits = await ctrl.QueryRenderedFeaturesInBoxAsync(380f, 280f, 420f, 320f, ["road-primary"]);
        Assert.Single(boxHits);

        // FlyTo / EaseTo / FitBounds / CancelAnimations
        ctrl.FlyTo(new GeoPoint(46.5475, 7.9826), zoom: 11.0, pitch: 45.0, bearing: 20.0, durationMs: 800);
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.Center.Latitude, 46.5, 46.6);
        Assert.Equal(45.0, ctrl.Pitch, precision: 2);

        ctrl.EaseTo(new GeoPoint(48.2082, 16.3738), zoom: 10.0, durationMs: 300);
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.Center.Latitude, 48.1, 48.3);

        ctrl.EaseTo(new GeoPoint(52.2297, 21.0122), zoom: 9.0, durationMs: 600);
        ctrl.CancelAnimations();
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.Center.Latitude, 48.1, 48.3);

        ctrl.FitBounds(new GeoBounds(50.0, 19.9, 50.1, 20.0), paddingPt: 32f, maxZoom: 15.0);
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.Center.Latitude, 50.0, 50.1);
    }

    [Fact]
    public async Task MapLibreView_GlobeOcclusion_SameFrameMarkerSync_AndOuterBorderAlignment()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450), // Kraków (front hemisphere)
            zoom: 2.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mock);

        var harness = new MapLibreHarness
        {
            Controller = ctrl,
            Projection = MapProjectionKind.Globe,
            // Outer border-2 (2px) + padding (8px) must NOT offset inner <GpuViewport> / <MapMarker> coordinates!
            MapStyle = StyleOverride.Empty
                .WithWidth(Dimension.Px(420f))
                .WithHeight(Dimension.Px(320f))
                .WithBorderWidth(2f)
                .WithPadding(Edges.All(8f)),
            Markers =
            [
                ("marker-krakow", 50.0647, 19.9450),     // Front center (must be visible at exact inner center!)
                ("marker-antipode", -50.0647, -160.0550), // Far-side antipode (must be occluded / culled!)
            ],
        };

        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Inner content box is 420 - 2*(2+8) = 400 wide, 320 - 2*(2+8) = 300 tall.
        Assert.Equal(400f, ctrl.ViewportWidth, precision: 1);
        Assert.Equal(300f, ctrl.ViewportHeight, precision: 1);

        // Front marker's Taffy LayoutBox is anchored at the inner borderless <GpuViewport> origin (10, 10)
        // and its post-layout GPU VisualEffect.Translate positions its center at inner (200, 150) => global (210, 160).
        UiElementRef? front = await host.FindByKeyAsync("marker-krakow");
        Assert.NotNull(front);
        Assert.InRange(front.Bounds.X, 9f, 11f);
        Assert.InRange(front.Bounds.Y, 9f, 11f);

        ref readonly ElementNode frontNode = ref host.Arena.ActiveNodes[(int)front.NodeIndex];
        Assert.True(frontNode.Style.VisualEffectIndex != 0, "Expected MapMarker to position via GPU VisualEffect.Translate.");
        VisualEffect frontFx = host.Arena.ActiveVisualEffects[(int)frontNode.Style.VisualEffectIndex - 1];
        Assert.InRange(front.Bounds.X + frontFx.TranslateX + (front.Bounds.Width * 0.5f), 208f, 212f);
        Assert.InRange(front.Bounds.Y + frontFx.TranslateY + (front.Bounds.Height * 0.5f), 158f, 162f);

        // Antipodal far-side marker is culled cleanly (TryProject == false).
        UiElementRef? farSide = await host.FindByKeyAsync("marker-antipode");
        Assert.Null(farSide);

        // Move camera and verify same-frame marker sync with 0-frame lag after settle.
        ctrl.JumpTo(new GeoPoint(-50.0647, -160.0550), zoom: 2.0, projection: MapProjectionKind.Globe);
        await host.WaitForSettledAsync();

        Assert.Null(await host.FindByKeyAsync("marker-krakow"));
        Assert.NotNull(await host.FindByKeyAsync("marker-antipode"));
    }

    [Fact]
    public async Task MapLibreView_IdleZeroExtraFrames_AndStationaryTileUpdateUsesCachedViewportRedraw()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        var harness = new MapLibreHarness { Controller = ctrl };

        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        Assert.True(ctrl.IsIdle);
        Assert.False(ctrl.Bridge.WantsAnimationTick);

        // Advance virtual host time while settled: 0 frames demanded, 0 GPU presents, 0 renders.
        int demandsAtIdle = mock.DemandedFrameCount;
        int presentsAtIdle = mock.PresentedFrameCount;
        int rendersAtIdle = harness.RenderCount;

        for (int i = 0; i < 20; i++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        Assert.Equal(demandsAtIdle, mock.DemandedFrameCount);
        Assert.Equal(presentsAtIdle, mock.PresentedFrameCount);
        Assert.Equal(rendersAtIdle, harness.RenderCount);

        // Simulate a stationary background tile completion (unchanged camera view):
        // GPU texture presents via CachedViewportRedraw with ZERO .ravia Render() calls!
        mock.SimulateStationaryTileUpdate();
        _ = host.AdvanceTime(1f / 60f);
        _ = host.AdvanceTime(1f / 60f);

        Assert.True(mock.PresentedFrameCount > presentsAtIdle);
        Assert.Equal(rendersAtIdle, harness.RenderCount);
    }

    [Fact]
    public async Task MapLibreController_StyleQueue_ReplaysFifoOnStyleLoaded_AndFaultsOnStyleLoadFailure()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        var harness = new MapLibreHarness { Controller = ctrl };
        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        Assert.False(ctrl.IsStyleLoaded);

        // Enqueue pre-style GeoJSON source, vector source, and layer.
        Task t1 = ctrl.SetGeoJsonSourceAsync("route", """{"type":"FeatureCollection","features":[]}""");
        Task t2 = ctrl.AddVectorSourceAsync(new MapVectorSourceSpec("openmaptiles", Url: "https://maps.spotgide.com/data/v3.json"));
        Task t3 = ctrl.AddLayerAsync(new MapLayerSpec("route-line", MapLayerKind.Line, "route", """{"line-color":"#2563EB"}"""));
        Assert.False(t1.IsCompleted);
        Assert.False(t2.IsCompleted);
        Assert.False(t3.IsCompleted);

        // Complete style load -> FIFO replay finishes all 3 queued tasks cleanly.
        mock.CompleteStyleLoad();
        await host.WaitForSettledAsync();
        await Task.WhenAll(t1, t2, t3);

        Assert.True(mock.GeoJsonSources.ContainsKey("route"));
        Assert.True(mock.VectorSources.ContainsKey("openmaptiles"));
        Assert.True(mock.Layers.ContainsKey("route-line"));

        // Direct removal after style loaded.
        await ctrl.RemoveLayerAsync("route-line");
        await ctrl.RemoveSourceAsync("route");
        Assert.False(mock.Layers.ContainsKey("route-line"));
        Assert.False(mock.GeoJsonSources.ContainsKey("route"));

        // Trigger a style reload that FAILS: pre-style queued tasks MUST fault cleanly (no hang).
        ctrl.SetStyleUrl("https://invalid.example/style.json");
        Assert.False(ctrl.IsStyleLoaded);
        Task failingOp = ctrl.SetGeoJsonSourceAsync("pending-fail", "{}");
        mock.SimulateStyleLoadFailure("HTTP 503 style unavailable");
        await host.WaitForSettledAsync();

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => failingOp);
        Assert.Contains("503", ex.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Errors, static e => e.Contains("503", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MapLibreView_WheelZoomMode_IsolatesOrBubblesOuterScrollView()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0, 19.9), zoom: 10.0, engineFactory: _ => mock);

        var harness = new ScrollWrappedMapHarness { Controller = ctrl, Mode = WheelZoomMode.Always };
        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Always: bare wheel zooms map, outer scroll stays at 0.
        double z0 = ctrl.Zoom;
        await host.SendWheelAsync(200f, 150f, deltaX: 0f, deltaY: -120f);
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom < z0);

        // CtrlOrMetaOnly: bare wheel bubbles to outer scroll without changing zoom; Ctrl+wheel zooms map.
        harness.SetMode(WheelZoomMode.CtrlOrMetaOnly);
        await host.WaitForSettledAsync();

        double z1 = ctrl.Zoom;
        await host.SendWheelAsync(200f, 80f, deltaX: 0f, deltaY: -40f, modifiers: KeyModifiers.None);
        await host.WaitForSettledAsync();
        Assert.Equal(z1, ctrl.Zoom, precision: 5);

        // Send Ctrl+Wheel over the still-visible inner map region (top area of viewport).
        await host.SendWheelAsync(200f, 60f, deltaX: 0f, deltaY: 120f, modifiers: KeyModifiers.Control);
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom > z1);

        // Disabled: even Ctrl+wheel does not zoom map.
        harness.SetMode(WheelZoomMode.Disabled);
        await host.WaitForSettledAsync();

        double z2 = ctrl.Zoom;
        await host.SendWheelAsync(200f, 60f, deltaX: 0f, deltaY: 120f, modifiers: KeyModifiers.Control);
        await host.WaitForSettledAsync();
        Assert.Equal(z2, ctrl.Zoom, precision: 5);
    }

    [Fact]
    public void MapLibreView_SteadyStateRenderTickPanZoomProjection_ZeroGc()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            pitch: 30.0,
            bearing: 15.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mock);

        var markers = new (string Id, double Lat, double Lon)[8];
        for (int i = 0; i < markers.Length; i++)
        {
            markers[i] = ($"pin-{i}", 50.02 + (i * 0.01), 19.90 + (i * 0.01));
        }

        var harness = new MapLibreHarness
        {
            Controller = ctrl,
            Projection = MapProjectionKind.Globe,
            UserLocation = new MapLocationFix(new GeoPoint(50.0647, 19.9450), HeadingDegrees: 42.0, AccuracyMeters: 25.0),
            ShowHeadingPuck = true,
            Markers = markers,
        };

        using var headless = new RaviaHeadlessRenderer(640, 480);
        using var gpuCtx = new RaviaGpuContext();
        using var viewports = new GpuViewportManager(headless);
        var host = new ComponentHost();
        host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        host.AttachViewportManager(viewports);
        using var arena = new FrameArena();
        ComponentId rootId = host.MountRoot(harness);

        InteractionSnapshot interaction = default;
        for (int w = 0; w < 6; w++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in interaction, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            gpuCtx.ComputeLayout(arena);
            _ = host.SyncLayoutSettleWaiters(arena);
            viewports.PrepareViewports(arena, host.ViewportSlots);
            _ = host.ViewportSlots.TickAll(1f / 60f);
        }

        // Warm up interactive pan/pitch/bearing + rotation paths once before measuring steady-state GC.
        for (int w = 0; w < 3; w++)
        {
            var warmDelta = new MapLibreCameraDelta(
                PanX: 0.5,
                PanY: -0.25,
                ZoomDelta: 0.01,
                BearingDelta: 0.25,
                PitchDelta: 0.05,
                AnchorX: 320f,
                AnchorY: 240f,
                HasAnchor: true);
            ctrl.ApplyCameraDelta(in warmDelta);
            _ = host.ViewportSlots.TickAll(1f / 60f);
            host.BeginRenderFrame();
            FrameBuilder wfb = arena.BeginFrame(640f, 480f, 1f, in interaction, host);
            host.RenderRoot(ref wfb, rootId);
            host.PruneUnvisitedChildren();
            gpuCtx.ComputeLayout(arena);
            viewports.PrepareViewports(arena, host.ViewportSlots);
        }

        // Steady-state 120-frame loop of pan + 3D pitch/bearing + Tick(dt) + Render + PrepareViewports == 0 B GC!
        int frameIdx = 0;
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                int f = frameIdx++;
                var delta = new MapLibreCameraDelta(
                    PanX: 0.5,
                    PanY: -0.25,
                    ZoomDelta: (f & 1) == 0 ? 0.01 : -0.01,
                    BearingDelta: 0.25,
                    PitchDelta: 0.05,
                    AnchorX: 320f,
                    AnchorY: 240f,
                    HasAnchor: true);
                ctrl.ApplyCameraDelta(in delta);
                _ = host.ViewportSlots.TickAll(1f / 60f);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in interaction, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                gpuCtx.ComputeLayout(arena);
                viewports.PrepareViewports(arena, host.ViewportSlots);
            },
            warmupIterations: 3,
            measuredIterations: 120,
            label: "M5c2MapLibreRenderTickPanZoomLoop");

        host.Clear();
    }

    [Fact]
    public void MapLibreJsonHelpers_BuildsValidLayerVectorLineAndGpxGeoJson()
    {
        string layerJson = MapLibreJsonHelpers.BuildLayerJson(new MapLayerSpec(
            "route",
            MapLayerKind.Line,
            "route-src",
            PaintJson: """{"line-color":"#2563EB"}""",
            LayoutJson: """{"line-cap":"round"}""",
            SourceLayer: "roads",
            FilterJson: """["==","class","primary"]"""));
        Assert.Contains("\"id\":\"route\"", layerJson, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"line\"", layerJson, StringComparison.Ordinal);
        Assert.Contains("\"source-layer\":\"roads\"", layerJson, StringComparison.Ordinal);

        string vecJson = MapLibreJsonHelpers.BuildVectorSourceJson(new MapVectorSourceSpec(
            "omt",
            Url: "https://maps.spotgide.com/data/v3.json",
            Tiles: ["https://maps.spotgide.com/data/v3/{z}/{x}/{y}.pbf"],
            MinZoom: 0,
            MaxZoom: 14));
        Assert.Contains("\"type\":\"vector\"", vecJson, StringComparison.Ordinal);
        Assert.Contains("\"maxzoom\":14", vecJson, StringComparison.Ordinal);

        const string gpxXml = """
            <gpx version="1.1">
              <wpt lat="50.054" lon="19.935"><name>Wawel</name></wpt>
              <trk><name>Walk</name><trkseg>
                <trkpt lat="50.061" lon="19.936"/>
                <trkpt lat="50.054" lon="19.935"/>
              </trkseg></trk>
            </gpx>
            """;
        GpxDocument gpx = GpxParser.Parse(gpxXml);
        string geoJson = MapLibreJsonHelpers.BuildGpxGeoJson(gpx);
        Assert.Contains("FeatureCollection", geoJson, StringComparison.Ordinal);
        Assert.Contains("LineString", geoJson, StringComparison.Ordinal);
        Assert.Contains("Wawel", geoJson, StringComparison.Ordinal);

        Assert.Equal("""{"type":"globe"}""", MapLibreJsonHelpers.GetProjectionJson(MapProjectionKind.Globe));
        Assert.Equal("""{"type":"mercator"}""", MapLibreJsonHelpers.GetProjectionJson(MapProjectionKind.Mercator));
    }

    [Fact]
    public async Task MapLibreView_RightClickDrag_NavControls_ResizeMarkerSync_AndGlobeWheelCentering()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0619, 19.9368),
            zoom: 12.0,
            pitch: 0.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator,
            engineFactory: _ => mock);

        var harness = new MapLibreHarness
        {
            Controller = ctrl,
            MapStyle = StyleOverride.Empty.WithWidth(Dimension.Px(400f)).WithHeight(Dimension.Px(300f)),
            Markers = [("center", 50.0619, 19.9368)],
        };

        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // 1. Navigation control buttons: 2D -> 3D pitch toggle, zoom in/out, and Compass Reset North.
        await host.TapAsync(UiTarget.ByKey("maplibre-nav-pitch"));
        await host.WaitForSettledAsync();
        Assert.True(ctrl.RenderedCamera.Pitch >= 40.0, $"Expected 3D pitch >= 40°, got {ctrl.RenderedCamera.Pitch}");

        double zoomBefore = ctrl.RenderedCamera.Zoom;
        await host.TapAsync(UiTarget.ByKey("maplibre-nav-zoom-in"));
        await host.WaitForSettledAsync();
        Assert.True(ctrl.RenderedCamera.Zoom > zoomBefore + 0.5);

        await host.TapAsync(UiTarget.ByKey("maplibre-nav-zoom-out"));
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.RenderedCamera.Zoom, zoomBefore - 0.1, zoomBefore + 0.1);

        // 2. Right-click drag (SecondaryPan) tilts pitch & rotates bearing with 0 B GC!
        var interaction = new InteractionController();
        Assert.True(interaction.HandleSecondaryPointerDown(host.Arena, host.ComponentHost, 200f, 150f));
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i <= 5; i++)
        {
            Assert.True(interaction.HandlePointerMove(host.Arena, host.ComponentHost, 200f + (i * 12f), 150f - (i * 6f)));
        }

        Assert.True(interaction.HandleSecondaryPointerUp(host.Arena, host.ComponentHost, 260f, 120f));
        long dragAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, dragAlloc);

        await host.WaitForSettledAsync();
        Assert.True(Math.Abs(ctrl.RenderedCamera.Bearing) > 10.0, $"Expected right-drag bearing change, got {ctrl.RenderedCamera.Bearing}");

        // Compass Reset North restores Bearing=0° and Pitch=0°.
        await host.TapAsync(UiTarget.ByKey("maplibre-nav-compass"));
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.RenderedCamera.Bearing, -0.1, 0.1);
        Assert.InRange(ctrl.RenderedCamera.Pitch, 0.0, 0.1);

        // 3. Resize automatically updates MapMarker projection without moving the map!
        harness.MapStyle = StyleOverride.Empty.WithWidth(Dimension.Px(700f)).WithHeight(Dimension.Px(500f));
        await host.SetViewportAsync(700f, 500f);
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Engine.CurrentProjector.TryProject(50.0619, 19.9368, out float rx, out float ry));
        Assert.InRange(rx, 345f, 355f);
        Assert.InRange(ry, 245f, 255f);

        // 4. Globe wheel zoom-out at low zoom keeps center fixed (no off-globe anchor drift).
        ctrl.SetProjection(MapProjectionKind.Globe);
        ctrl.JumpTo(new GeoPoint(50.0, 20.0), zoom: 2.0, pitch: 0.0, bearing: 0.0);
        await host.WaitForSettledAsync();
        GeoPoint globeCenterBefore = ctrl.RenderedCamera.Center;
        await host.SendWheelAsync(650f, 450f, deltaX: 0f, deltaY: -120f);
        await host.WaitForSettledAsync();
        Assert.InRange(ctrl.RenderedCamera.Center.Latitude, globeCenterBefore.Latitude - 0.1, globeCenterBefore.Latitude + 0.1);
        Assert.InRange(ctrl.RenderedCamera.Center.Longitude, globeCenterBefore.Longitude - 0.1, globeCenterBefore.Longitude + 0.1);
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
