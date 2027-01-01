using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Opt-in live integration tests exercising the real pinned <c>maplibre-native-c</c> shared library
/// against <see cref="MapLibreStylePresets.SpotgideStyleUrl"/>. Skips cleanly when
/// <c>RAVIA_LIVE_MAP_TESTS=1</c> is unset or <see cref="MapLibreNativeLoader.IsAvailable"/> is <c>false</c>.
/// </summary>
public sealed class M5c2MapLibreLiveTests
{
    private static bool ShouldRunLive =>
        string.Equals(Environment.GetEnvironmentVariable("RAVIA_LIVE_MAP_TESTS"), "1", StringComparison.Ordinal) &&
        MapLibreNativeLoader.IsAvailable;

    [Fact]
    public async Task LiveSpotgide_MercatorAndGlobe_AppleIoSurface_RenderAndQueryFeatures()
    {
        if (!ShouldRunLive)
        {
            return;
        }

        Assert.True(MapLibreNativeLoader.IsAvailable);

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0619, 19.9368), // Kraków Rynek Główny
            zoom: 13.0,
            pitch: 25.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator);

        var styleLoadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? errorMsg = null;

        using var headless = new RaviaHeadlessRenderer(400, 300);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var host = new ComponentHost();
        host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        host.AttachViewportManager(viewports);

        var view = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = true,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(400f)).WithHeight(Dimension.Px(300f)),
            OnStyleLoaded = new RaviaCallback(styleLoadedTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnError = new RaviaCallback<string>(styleLoadedTcs, (_, msg) => errorMsg ??= msg),
        };

        ComponentId rootId = host.MountRoot(view);
        InteractionSnapshot interaction = default;
        ThemePalette light = ThemePalettes.Light;
        byte[] rgba = new byte[headless.RequiredBufferLength];

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        int frames = 0;
        while (!timeout.IsCancellationRequested && (!styleLoadedTcs.Task.IsCompleted || frames < 12))
        {
            _ = host.ViewportSlots.TickAll(1f / 60f);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in interaction, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            gpuCtx.ComputeLayout(arena);
            _ = host.SyncLayoutSettleWaiters(arena);
            viewports.PrepareViewports(arena, host.ViewportSlots);
            _ = headless.RenderFrame(gpuCtx, arena, in light, rgba);
            if (styleLoadedTcs.Task.IsCompleted)
            {
                frames++;
            }

            await Task.Delay(30, timeout.Token);
        }

        Assert.Null(errorMsg);
        Assert.True(styleLoadedTcs.Task.IsCompleted, "Spotgide style did not finish loading within timeout.");

        // Verify varied non-blank vector pixels rendered from Spotgide style.
        var colors = new HashSet<uint>();
        for (int i = 0; i + 3 < rgba.Length; i += 16)
        {
            uint px = (uint)rgba[i] | ((uint)rgba[i + 1] << 8) | ((uint)rgba[i + 2] << 16) | ((uint)rgba[i + 3] << 24);
            _ = colors.Add(px);
            if (colors.Count >= 64)
            {
                break;
            }
        }

        Assert.True(colors.Count >= 16, $"Expected varied vector map pixels from Spotgide style, got only {colors.Count} distinct colors.");

        // Toggle Globe projection and render several frames cleanly without reloading style.
        ctrl.SetProjection(MapProjectionKind.Globe);
        for (int i = 0; i < 8; i++)
        {
            _ = host.ViewportSlots.TickAll(1f / 60f);
            viewports.PrepareViewports(arena, host.ViewportSlots);
            _ = headless.RenderFrame(gpuCtx, arena, in light, rgba);
            await Task.Delay(25);
        }

        // Verify QueryRenderedFeaturesAsync completes cleanly without throwing.
        IReadOnlyList<MapRenderedFeature> hits = await ctrl.QueryRenderedFeaturesAsync(200f, 150f);
        Assert.NotNull(hits);

        host.Clear();
    }

    [Fact]
    public async Task LiveSpotgide_FrameLoopController_Retina2x_RendersAndPans()
    {
        if (!ShouldRunLive)
        {
            return;
        }

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0580, 19.9395),
            zoom: 13.4,
            pitch: 32.0,
            bearing: -12.0,
            projection: MapProjectionKind.Mercator);

        var styleLoadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mapIdleTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<string>();
        var root = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = true,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(1088f)).WithHeight(Dimension.Px(600f)),
            OnStyleLoaded = new RaviaCallback(styleLoadedTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnMapIdle = new RaviaCallback(mapIdleTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnError = new RaviaCallback<string>(errors, static (o, msg) => ((List<string>)o).Add(msg)),
        };

        using var headless = new RaviaHeadlessRenderer(2176, 1200);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var scene = new Ravia.Host.ComponentScene<MapLibreView>(root, ThemePalettes.Dark);
        scene.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        scene.AttachViewportManager(viewports);
        var renderer = new HeadlessSceneFrameRenderer(gpuCtx, headless);
        var metrics = Ravia.Host.ViewportMetrics.FromLogical(1088f, 600f, 2.0f);
        var loop = new Ravia.Host.FrameLoopController(scene, arena, renderer, metrics);
        scene.AttachWakeup(static () => { });

        // Initial frame (same as RaviaApp.Run line 266).
        _ = loop.StepIfDirty();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int frames = 0;
        int ticks = 0;
        while (!timeout.IsCancellationRequested && (!styleLoadedTcs.Task.IsCompleted || !mapIdleTcs.Task.IsCompleted || frames < 4))
        {
            if (loop.HasActiveAnimations)
            {
                ticks++;
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
                if (styleLoadedTcs.Task.IsCompleted)
                {
                    frames++;
                }
            }

            try
            {
                await Task.Delay(16, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        Assert.True(
            styleLoadedTcs.Task.IsCompleted && frames >= 1,
            $"Stuck in Retina 2x loop! styleLoaded={styleLoadedTcs.Task.IsCompleted}, frames={frames}, ticks={ticks}, hasAnim={loop.HasActiveAnimations}, isDirty={loop.IsDirty}, cam={ctrl.RenderedCamera}, errors=[{string.Join("; ", errors)}]");

        // Check CENTER region (avoiding scale bar & attribution!) is non-blank!
        var centerColors = new HashSet<uint>();
        byte[] rgba = renderer.LastRgba;
        int wPx = 2176;
        for (int y = 300; y < 900; y += 8)
        {
            for (int x = 400; x < 1700; x += 8)
            {
                int i = ((y * wPx) + x) * 4;
                uint px = (uint)rgba[i] | ((uint)rgba[i + 1] << 8) | ((uint)rgba[i + 2] << 16) | ((uint)rgba[i + 3] << 24);
                _ = centerColors.Add(px);
                if (centerColors.Count >= 64)
                {
                    break;
                }
            }
        }

        var nativeEngine = (NativeMapLibreEngine)ctrl.Engine;
        Assert.True(
            centerColors.Count >= 16,
            $"Retina 2x CENTER map is blank! centerColors={centerColors.Count}, sampleHex=0x{(centerColors.FirstOrDefault()):X8}, isMapReady={nativeEngine.IsMapReady}, isSessionAttached={nativeEngine.IsSessionAttached}, inFlight={nativeEngine.InFlightExternalFrames}, projHandle={nativeEngine.ProjectionHandle}, frames={frames}, ticks={ticks}, errors=[{string.Join("; ", errors)}]");

        // Now drag across the map and verify RenderedCamera actually moves!
        GeoPoint before = ctrl.RenderedCamera.Center;
        var downEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 500f, 300f, Ravia.Host.PointerButton.Primary);
        _ = loop.HandlePointerEvent(in downEv);
        for (int step = 1; step <= 8; step++)
        {
            var moveEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 500f + (step * 25f), 300f + (step * 10f), Ravia.Host.PointerButton.Primary);
            _ = loop.HandlePointerEvent(in moveEv);
            if (loop.HasActiveAnimations)
            {
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }

            await Task.Delay(16);
        }

        var upEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 700f, 380f, Ravia.Host.PointerButton.Primary);
        _ = loop.HandlePointerEvent(in upEv);
        for (int s = 0; s < 20; s++)
        {
            if (loop.HasActiveAnimations)
            {
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }

            await Task.Delay(16);
        }

        GeoPoint after = ctrl.RenderedCamera.Center;
        Assert.True(
            Math.Abs(after.Latitude - before.Latitude) > 0.0005 || Math.Abs(after.Longitude - before.Longitude) > 0.0005,
            $"Map did not pan on drag! before={before}, after={after}");

        // Right-click drag tilts pitch and rotates bearing.
        double pitchBefore = ctrl.RenderedCamera.Pitch;
        double bearingBefore = ctrl.RenderedCamera.Bearing;
        var secDown = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 500f, 300f, Ravia.Host.PointerButton.Secondary);
        _ = loop.HandlePointerEvent(in secDown);
        for (int step = 1; step <= 6; step++)
        {
            var secMove = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 500f + (step * 15f), 300f - (step * 10f), Ravia.Host.PointerButton.Secondary);
            _ = loop.HandlePointerEvent(in secMove);
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        var secUp = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 590f, 240f, Ravia.Host.PointerButton.Secondary);
        _ = loop.HandlePointerEvent(in secUp);
        for (int s = 0; s < 16; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        Assert.NotEqual(bearingBefore, ctrl.RenderedCamera.Bearing);
        Assert.NotEqual(pitchBefore, ctrl.RenderedCamera.Pitch);

        // ResetNorth flattens pitch and resets bearing to 0°.
        ctrl.ResetNorth(durationMs: 0);
        for (int s = 0; s < 16; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        Assert.InRange(ctrl.RenderedCamera.Bearing, -1.0, 1.0);
        Assert.InRange(ctrl.RenderedCamera.Pitch, 0.0, 1.0);

        // Resize window and verify projection updates automatically WITHOUT moving the map!
        ulong projBeforeResize = nativeEngine.ProjectionHandle;
        root.Style = StyleOverride.Empty.WithWidth(Dimension.Px(700f)).WithHeight(Dimension.Px(450f));
        _ = loop.HandleResize(Ravia.Host.ViewportMetrics.FromLogical(700f, 450f, 2.0f));
        for (int s = 0; s < 25; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(20);
        }

        Assert.NotEqual(projBeforeResize, nativeEngine.ProjectionHandle);
        GeoPoint c = ctrl.RenderedCamera.Center;
        Assert.True(ctrl.Engine.CurrentProjector.TryProject(c.Latitude, c.Longitude, out float cx, out float cy));
        Assert.InRange(cx, 340f, 360f);
        Assert.InRange(cy, 215f, 235f);

        // Switch to flat Globe and verify center maps to exact viewport center (350, 225).
        ctrl.SetProjection(MapProjectionKind.Globe);
        ctrl.JumpTo(new GeoPoint(50.0, 20.0), zoom: 2.0, pitch: 0.0, bearing: 0.0);
        for (int s = 0; s < 25; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(20);
        }

        Assert.True(ctrl.Engine.CurrentProjector.TryProject(50.0, 20.0, out float gx, out float gy));
        Assert.InRange(gx, 340f, 360f);
        Assert.InRange(gy, 215f, 235f);
    }

    [Fact]
    public async Task LiveSpotgide_M5c3aTier1_OnLoad_Bounds_Layers_And_FeatureState_RoundTrip()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("RAVIA_LIVE_MAP_TESTS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        Assert.True(MapLibreNativeLoader.IsAvailable, MapLibreNativeLoader.UnavailableReason);

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            pitch: 0.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator,
            options: MapLibreOptions.Default);

        int loadedCount = 0;
        ctrl.Loaded += () => loadedCount++;

        var root = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = false,
            ShowNavigationControl = false,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(512f)).WithHeight(Dimension.Px(512f)),
        };

        using var headless = new RaviaHeadlessRenderer(512, 512);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var scene = new Ravia.Host.ComponentScene<MapLibreView>(root, ThemePalettes.Dark);
        scene.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        scene.AttachViewportManager(viewports);
        var renderer = new HeadlessSceneFrameRenderer(gpuCtx, headless);
        var metrics = Ravia.Host.ViewportMetrics.FromLogical(512f, 512f, 1f);
        var loop = new Ravia.Host.FrameLoopController(scene, arena, renderer, metrics);
        scene.AttachWakeup(static () => { });
        _ = loop.StepIfDirty();

        for (int i = 0; i < 400 && (!ctrl.IsStyleLoaded || !ctrl.IsLoaded); i++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(25);
        }

        Assert.True(ctrl.IsStyleLoaded, $"Spotgide style did not load. LastError={ctrl.LastError}");
        Assert.Equal(1, loadedCount);

        // Bounds & CameraForBoundsAsync
        ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 4.0, MaxZoom = 18.0 });
        GeoBounds visible = await ctrl.GetBoundsAsync();
        Assert.True(visible.IsValid);
        Assert.True(visible.MaxLatitude > visible.MinLatitude);

        MapCameraState fitCam = await ctrl.CameraForBoundsAsync(new GeoBounds(50.04, 19.90, 50.08, 19.98), paddingPt: 20f);
        Assert.InRange(fitCam.Center.Latitude, 50.03, 50.09);
        Assert.InRange(fitCam.Zoom, 4.0, 18.0);

        // ListSourcesAsync / ListLayersAsync + runtime layer mutation + null filter reset + MoveLayerAsync
        IReadOnlyList<MapStyleSourceInfo> sources = await ctrl.ListSourcesAsync();
        IReadOnlyList<MapStyleLayerInfo> baseLayers = await ctrl.ListLayersAsync();
        Assert.NotEmpty(sources);
        Assert.NotEmpty(baseLayers);

        string routeJson = MapLibreJsonHelpers.BuildLineStringGeoJson([new GeoPoint(50.06, 19.93), new GeoPoint(50.05, 19.95)]);
        await ctrl.SetGeoJsonSourceAsync("m5c3a-route", routeJson);
        await ctrl.AddLayerAsync(new MapLayerSpec("m5c3a-layer-a", MapLayerKind.Line, "m5c3a-route", PaintJson: """{"line-color":"#2563EB","line-width":3.0}"""));
        await ctrl.AddLayerAsync(new MapLayerSpec("m5c3a-layer-b", MapLayerKind.Line, "m5c3a-route", PaintJson: """{"line-color":"#10B981","line-width":2.0}"""));

        await ctrl.SetPaintPropertyAsync("m5c3a-layer-a", "line-color", "\"#EF4444\"");
        string? colorVal = await ctrl.GetLayerPropertyAsync("m5c3a-layer-a", "line-color");
        Assert.False(string.IsNullOrWhiteSpace(colorVal));

        await ctrl.SetLayerVisibilityAsync("m5c3a-layer-a", false);
        await ctrl.SetLayerFilterAsync("m5c3a-layer-a", """["==", ["geometry-type"], "LineString"]""");
        await ctrl.SetLayerFilterAsync("m5c3a-layer-a", null);
        await ctrl.MoveLayerAsync("m5c3a-layer-b", "m5c3a-layer-a");

        IReadOnlyList<MapStyleLayerInfo> updatedLayers = await ctrl.ListLayersAsync();
        int idxA = -1;
        int idxB = -1;
        for (int i = 0; i < updatedLayers.Count; i++)
        {
            if (updatedLayers[i].Id == "m5c3a-layer-a") { idxA = i; Assert.False(updatedLayers[i].Visible); }
            if (updatedLayers[i].Id == "m5c3a-layer-b") { idxB = i; }
        }

        Assert.True(idxB >= 0 && idxA > idxB, $"Expected m5c3a-layer-b ({idxB}) below m5c3a-layer-a ({idxA}).");

        // Vector feature state round-trip
        var target = new MapFeatureTarget("m5c3a-route", MapFeatureId.FromInt64(7));
        await ctrl.SetFeatureStateAsync(target, """{"hover":true,"rank":3}""");
        string state = await ctrl.GetFeatureStateAsync(target);
        Assert.Contains("\"hover\":true", state, StringComparison.Ordinal);
        await ctrl.RemoveFeatureStateAsync(target, "hover");
        string afterKeyRemove = await ctrl.GetFeatureStateAsync(target);
        Assert.DoesNotContain("hover", afterKeyRemove, StringComparison.Ordinal);
        Assert.Contains("\"rank\":3", afterKeyRemove, StringComparison.Ordinal);
        await ctrl.RemoveFeatureStateAsync(target);
        string afterClear = await ctrl.GetFeatureStateAsync(target);
        Assert.Equal("{}", afterClear);
    }

    [Fact]
    public async Task LiveSpotgide_M5c3bTier2_Clustering_Queries_Sprites_ImageOverlay_Transforms_SourceData_And_Padding()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("RAVIA_LIVE_MAP_TESTS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        Assert.True(MapLibreNativeLoader.IsAvailable, MapLibreNativeLoader.UnavailableReason);

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0619, 19.9368),
            zoom: 12.0,
            pitch: 0.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator,
            options: new MapLibreOptions
            {
                HttpHeaderRules =
                [
                    new MapHttpHeaderRule(
                        "https://maps.spotgide.com/**",
                        [new MapHttpHeader("X-Ravia-Live-Test", "M5c3b")]),
                ],
                UrlQueryRules =
                [
                    new MapUrlQueryRule(
                        "https://maps.spotgide.com/styles/**",
                        [new MapUrlQueryParameter("ravia_test", "1")]),
                ],
            });

        int sourceDataCount = 0;
        ctrl.SourceData += _ => sourceDataCount++;

        var root = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = false,
            ShowNavigationControl = false,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(512f)).WithHeight(Dimension.Px(512f)),
        };

        using var headless = new RaviaHeadlessRenderer(512, 512);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var scene = new Ravia.Host.ComponentScene<MapLibreView>(root, ThemePalettes.Dark);
        scene.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        scene.AttachViewportManager(viewports);
        var renderer = new HeadlessSceneFrameRenderer(gpuCtx, headless);
        var metrics = Ravia.Host.ViewportMetrics.FromLogical(512f, 512f, 1f);
        var loop = new Ravia.Host.FrameLoopController(scene, arena, renderer, metrics);
        scene.AttachWakeup(static () => { });
        _ = loop.StepIfDirty();

        for (int i = 0; i < 400 && (!ctrl.IsStyleLoaded || !ctrl.IsLoaded); i++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(25);
        }

        Assert.True(ctrl.IsStyleLoaded, $"Spotgide style did not load. LastError={ctrl.LastError}");
        Assert.True(sourceDataCount > 0, "Expected at least one OnSourceData event during style load.");

        // 1. GeoJSON clustering + synchronous tiling + cluster queries
        string pointsJson = """
            {
              "type": "FeatureCollection",
              "features": [
                {"type":"Feature","id":1,"properties":{"name":"P1"},"geometry":{"type":"Point","coordinates":[19.935,50.061]}},
                {"type":"Feature","id":2,"properties":{"name":"P2"},"geometry":{"type":"Point","coordinates":[19.936,50.0615]}},
                {"type":"Feature","id":3,"properties":{"name":"P3"},"geometry":{"type":"Point","coordinates":[19.937,50.062]}}
              ]
            }
            """;
        await ctrl.AddGeoJsonSourceAsync(
            "m5c3b-clusters",
            pointsJson,
            new MapGeoJsonSourceOptions
            {
                Cluster = true,
                ClusterRadius = 80,
                ClusterMaxZoom = 15.0,
                ClusterMinPoints = 2,
            });
        await ctrl.SetGeoJsonSourceSynchronousTilingAsync("m5c3b-clusters", true);
        await ctrl.AddLayerAsync(new MapLayerSpec(
            "m5c3b-cluster-circles",
            MapLayerKind.Circle,
            "m5c3b-clusters",
            PaintJson: """{"circle-color":"#F59E0B","circle-radius":16}"""));

        // Pump a couple of frames so the clustered tiles render.
        for (int i = 0; i < 40; i++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(20);
        }

        IReadOnlyList<MapSourceFeature> srcFeatures = await ctrl.QuerySourceFeaturesAsync("m5c3b-clusters");
        Assert.NotEmpty(srcFeatures);

        MapSourceFeature? clusterFeat = null;
        for (int i = 0; i < srcFeatures.Count; i++)
        {
            if (srcFeatures[i].PropertiesJson.Contains("\"cluster_id\"", StringComparison.Ordinal))
            {
                clusterFeat = srcFeatures[i];
                break;
            }
        }

        if (clusterFeat.HasValue)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(clusterFeat.Value.PropertiesJson);
            uint clusterId = doc.RootElement.GetProperty("cluster_id").GetUInt32();
            uint expansionZoom = await ctrl.GetClusterExpansionZoomAsync("m5c3b-clusters", clusterId);
            IReadOnlyList<MapSourceFeature> children = await ctrl.GetClusterChildrenAsync("m5c3b-clusters", clusterId);
            IReadOnlyList<MapSourceFeature> leaves = await ctrl.GetClusterLeavesAsync("m5c3b-clusters", clusterId, limit: 10, offset: 0);
            Assert.True(expansionZoom > 0);
            Assert.NotEmpty(children);
            Assert.NotEmpty(leaves);
        }

        // Filtered rendered query (even with layerIds == null)
        _ = await ctrl.QueryRenderedFeaturesAsync(256f, 256f, layerIds: null, filterJson: """["has","cluster"]""");

        // 2. Custom sprite AddImage / HasImage / RemoveImage
        byte[] spritePixels = new byte[16 * 16 * 4];
        for (int i = 0; i < spritePixels.Length; i += 4)
        {
            spritePixels[i] = 37;
            spritePixels[i + 1] = 99;
            spritePixels[i + 2] = 235;
            spritePixels[i + 3] = 200;
        }

        await ctrl.AddImageAsync("m5c3b-sprite", new MapImageData(16, 16, spritePixels), new MapStyleImageOptions { PixelRatio = 2f });
        Assert.True(await ctrl.HasImageAsync("m5c3b-sprite"));
        await ctrl.RemoveImageAsync("m5c3b-sprite");
        Assert.False(await ctrl.HasImageAsync("m5c3b-sprite"));

        // 3. Geo-referenced image overlay AddImageSource / GetImageSourceCoordinates
        var quad = new MapImageQuad(
            new GeoPoint(50.07, 19.92),
            new GeoPoint(50.07, 19.95),
            new GeoPoint(50.05, 19.95),
            new GeoPoint(50.05, 19.92));
        await ctrl.AddImageSourceAsync("m5c3b-overlay", quad, new MapImageData(16, 16, spritePixels));
        MapImageQuad fetchedQuad = await ctrl.GetImageSourceCoordinatesAsync("m5c3b-overlay");
        Assert.InRange(fetchedQuad.TopLeft.Latitude, 50.069, 50.071);
        Assert.InRange(fetchedQuad.BottomRight.Longitude, 19.949, 19.951);

        // 4. CameraPadding + FitBounds margin preservation
        var pad = new MapEdgeInsets(Top: 10, Right: 12, Bottom: 96, Left: 14);
        ctrl.SetPadding(pad, durationMs: 0);
        ctrl.FitBounds(new GeoBounds(50.05, 19.92, 50.07, 19.95), paddingPt: 16f);
        Assert.Equal(pad, ctrl.Padding);

        // 5. Runtime Clear transforms
        await ctrl.ClearHttpHeaderTransformAsync();
        await ctrl.ClearUrlTransformAsync();
    }

    [Fact]
    public async Task LiveSpotgide_M5c3c_Tier3_Network_CachePack_SkyLight_And_StillImage()
    {
        if (!ShouldRunLive)
        {
            return;
        }

        string tempCache = Path.Combine(Path.GetTempPath(), $"ravia-m5c3c-live-{Guid.NewGuid():N}.sqlite");
        try
        {
            var opts = new MapLibreOptions { CachePath = tempCache };
            using var ctrl = new MapLibreController(
                center: new GeoPoint(50.0619, 19.9368),
                zoom: 13.0,
                pitch: 40.0,
                bearing: 15.0,
                options: opts);

            var styleLoadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var headless = new RaviaHeadlessRenderer(400, 300);
            using var gpuCtx = new RaviaGpuContext();
            using var arena = new FrameArena();
            using var viewports = new GpuViewportManager(headless);
            var host = new ComponentHost();
            host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
            host.AttachViewportManager(viewports);

            var view = new MapLibreView
            {
                Controller = ctrl,
                StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
                Style = StyleOverride.Empty.WithWidth(Dimension.Px(400f)).WithHeight(Dimension.Px(300f)),
                OnStyleLoaded = new RaviaCallback(styleLoadedTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            };

            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot interaction = default;
            ThemePalette light = ThemePalettes.Light;
            byte[] rgba = new byte[headless.RequiredBufferLength];

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            while (!timeout.IsCancellationRequested && !styleLoadedTcs.Task.IsCompleted)
            {
                _ = host.ViewportSlots.TickAll(1f / 60f);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in interaction, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                gpuCtx.ComputeLayout(arena);
                _ = host.SyncLayoutSettleWaiters(arena);
                viewports.PrepareViewports(arena, host.ViewportSlots);
                _ = headless.RenderFrame(gpuCtx, arena, in light, rgba);
                await Task.Delay(30, timeout.Token);
            }

            Assert.True(styleLoadedTcs.Task.IsCompleted, "Spotgide style did not finish loading within timeout.");

            // 1. Network status round-trip (always restore Online in finally!).
            try
            {
                Assert.Equal(MapNetworkStatus.Online, ctrl.GetNetworkStatus());
                ctrl.SetNetworkStatus(MapNetworkStatus.Offline);
                Assert.Equal(MapNetworkStatus.Offline, ctrl.GetNetworkStatus());
            }
            finally
            {
                ctrl.SetNetworkStatus(MapNetworkStatus.Online);
            }

            Assert.Equal(MapNetworkStatus.Online, MapLibreController.GetGlobalNetworkStatus());

            // 2. Cache database Pack + ambient cache limit.
            await ctrl.SetMaximumAmbientCacheSizeAsync(24UL * 1024UL * 1024UL);
            await ctrl.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);

            // 3. Sky & Light root properties round-trip + reset.
            await ctrl.SetSkyAsync(new MapSkySpec(SkyColor: "#88c6fc", HorizonColor: "#ffffff", SkyHorizonBlend: 0.5));
            MapSkySpec? sky = await ctrl.GetSkyAsync();
            Assert.NotNull(sky);

            await ctrl.SetLightAsync(new MapLightSpec(Anchor: "viewport", Color: "#ffffff", Intensity: 0.7));
            MapLightSpec? lightSpec = await ctrl.GetLightAsync();
            Assert.NotNull(lightSpec);

            await ctrl.SetSkyAsync(null);
            await ctrl.SetLightAsync(null);

            // 4. Static snapshot export via MLN_MAP_MODE_STATIC + streaming PNG encoding with varied pixels.
            using MapStillImage snapshot = await ctrl.RequestStillImageAsync(
                new MapStillImageRequest(Width: 320, Height: 240, ScaleFactor: 1f),
                timeout.Token);
            Assert.Equal(320u, snapshot.Width);
            Assert.Equal(240u, snapshot.Height);

            byte[] png = snapshot.EncodePng();
            Assert.True(png.Length > 4096, $"Expected non-blank PNG > 4 KB, got {png.Length} bytes.");
            ReadOnlySpan<byte> pix = snapshot.Pixels;
            var colors = new HashSet<uint>();
            for (int i = 0; i + 3 < pix.Length; i += 16)
            {
                uint c = (uint)pix[i] | ((uint)pix[i + 1] << 8) | ((uint)pix[i + 2] << 16) | ((uint)pix[i + 3] << 24);
                _ = colors.Add(c);
                if (colors.Count >= 32)
                {
                    break;
                }
            }

            Assert.True(colors.Count >= 16, $"Expected varied pixels in live static snapshot, got {colors.Count} distinct colors.");

            host.Clear();
        }
        finally
        {
            if (MapLibreNativeLoader.IsAvailable)
            {
                MapLibreController.SetGlobalNetworkStatus(MapNetworkStatus.Online);
            }

            try
            {
                if (File.Exists(tempCache))
                {
                    File.Delete(tempCache);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }

    private sealed class HeadlessSceneFrameRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless) : Ravia.Host.IFrameRenderer
    {
        public byte[] LastRgba { get; } = new byte[headless.RequiredBufferLength];
        private ThemePalette _palette = ThemePalettes.Dark;

        public void Resize(uint physicalWidth, uint physicalHeight) => headless.Resize(physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            headless.RenderFrame(ctx, arena, in _palette, LastRgba);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            cachedFrameGeneration = 0;
            return headless.RenderFrame(ctx, arena, in _palette, LastRgba);
        }

        public RaviaRenderStats RedrawCached()
        {
            _ = headless.TrySetThemeAndRedraw(in _palette, out RaviaRenderStats stats, LastRgba);
            return stats;
        }

        public bool TryRedrawCached(out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, out stats, LastRgba);
    }
}
