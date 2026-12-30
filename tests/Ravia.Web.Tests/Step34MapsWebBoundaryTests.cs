using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Maps;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// DX2 Step 3.4 boundary, wire-contract, no-registration consumer, adapter lifecycle,
/// stationary redraw, stale-event isolation, and Web/native parity tests for Maps and Web.
/// </summary>
[Collection("WebZeroGc")]
public sealed class Step34MapsWebBoundaryTests
{
    private sealed class CountingWebMapLibreInterop : IWebMapLibreInterop
    {
        public InMemoryWebMapLibreInterop Inner { get; } = new();

        public int CreateMapCalls { get; private set; }
        public int DestroyMapCalls { get; private set; }
        public int MoveCameraCalls { get; private set; }
        public int SetInteractionFlagsCalls { get; private set; }
        public int InvokeStyleCommandCalls { get; private set; }
        public int SyncOverlayAnchorsCalls { get; private set; }
        public int LastAnchorCount { get; private set; }
        public double[] LastPackedAnchors { get; private set; } = [];

        public bool IsSupported => Inner.IsSupported;

        public void SetAfterEventCallback(Action? onAfterEvent) => Inner.SetAfterEventCallback(onAfterEvent);

        public void RegisterCallbacks(Action<int, int, string?> onLifecycleEvent, Action<int, int, int> onRealtimeEvent) =>
            Inner.RegisterCallbacks(onLifecycleEvent, onRealtimeEvent);

        public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson)
        {
            CreateMapCalls++;
            Inner.CreateMap(mapId, componentId, surfaceKey, optionsJson);
        }

        public void DestroyMap(int mapId)
        {
            DestroyMapCalls++;
            Inner.DestroyMap(mapId);
        }

        public bool ReadCameraSnapshot(int mapId, Span<double> destination) => Inner.ReadCameraSnapshot(mapId, destination);

        public bool ReadPointerSnapshot(int mapId, Span<double> destination) => Inner.ReadPointerSnapshot(mapId, destination);

        public bool ReadViewportMetrics(int mapId, Span<double> destination) => Inner.ReadViewportMetrics(mapId, destination);

        public void SetInteractionFlags(int mapId, int flagsMask)
        {
            SetInteractionFlagsCalls++;
            Inner.SetInteractionFlags(mapId, flagsMask);
        }

        public void SetStyleUrl(int mapId, string styleUrl) => Inner.SetStyleUrl(mapId, styleUrl);

        public void SetStyleJson(int mapId, string styleJson) => Inner.SetStyleJson(mapId, styleJson);

        public void SetProjection(int mapId, MapProjectionKind projection) => Inner.SetProjection(mapId, projection);

        public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding)
        {
            MoveCameraCalls++;
            Inner.MoveCamera(mapId, mode, in camera, durationMs, padding);
        }

        public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs) => Inner.SetPadding(mapId, in padding, durationMs);

        public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs) =>
            Inner.FitBounds(mapId, bounds, in padding, maxZoom, bearing, pitch, durationMs);

        public void CancelAnimations(int mapId) => Inner.CancelAnimations(mapId);

        public void SetBounds(int mapId, string boundsJson) => Inner.SetBounds(mapId, boundsJson);

        public string GetBoundsJson(int mapId) => Inner.GetBoundsJson(mapId);

        public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch) =>
            Inner.CameraForBoundsJson(mapId, bounds, in padding, maxZoom, bearing, pitch);

        public string InvokeStyleCommand(int mapId, string commandName, string payloadJson)
        {
            InvokeStyleCommandCalls++;
            return Inner.InvokeStyleCommand(mapId, commandName, payloadJson);
        }

        public ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default) =>
            Inner.QueryClusterAsync(mapId, opKind, sourceId, clusterId, limit, offset, ct);

        public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf) =>
            Inner.AddSpriteImage(mapId, imageId, width, height, rgbaPixels, pixelRatio, sdf);

        public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson) =>
            Inner.SetTransformRules(mapId, headerRulesJson, queryRulesJson);

        public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) =>
            Inner.SetDynamicTransformCallback(mapId, onTransformRequest);

        public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount)
        {
            SyncOverlayAnchorsCalls++;
            LastAnchorCount = anchorCount;
            if (anchorCount == 0)
            {
                LastPackedAnchors = [];
            }
            else if (LastPackedAnchors.Length != packedAnchors.Length)
            {
                LastPackedAnchors = packedAnchors.ToArray();
            }
            else
            {
                packedAnchors.CopyTo(LastPackedAnchors);
            }

            Inner.SyncOverlayAnchors(mapId, packedAnchors, anchorCount);
        }

        public void Dispose() => Inner.Dispose();
    }

    private sealed class PlainNoMapWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b) { }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            _ = e;
            if (slotId == 1)
            {
                ClickCount++;
                StateHasChanged();
            }
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            _ = b.OpenElement(WebNodeKind.Col, id.Value, 1u, "flex flex-col gap-2"u8);
            b.Text(id.Value, 2u, "text-base"u8, $"Count:{ClickCount}");
            _ = b.OpenElement(WebNodeKind.Button, id.Value, 3u, "px-3 py-1"u8, eventSlotId: 1, flags: InteractionFlags.Clickable);
            b.TextSpan(id.Value, 4u, "Increment"u8);
            b.CloseElement();
            b.CloseElement();
        }
    }

    private sealed class UnregisteredMapConsumerComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapController MapsController { get; } = new(new GeoPoint(52.2297, 21.0122), zoom: 11.0);
        public MapLibreController MapLibreController { get; } = new(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: static _ => new MockMapLibreEngine());

        public bool IncludeMapLibre { get; set; } = true;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            _ = b.OpenElement(WebNodeKind.Col, id.Value, 1u, "flex flex-col gap-2"u8);

            if (!b.TryGetChild(id, 10u, 10u, out MapView? mapView, out ComponentId mapViewId))
            {
                mapView = new MapView();
                mapViewId = b.MountChild(id, 10u, 10u, mapView);
            }

            mapView.Controller = MapsController;
            mapView.Interactive = true;
            b.RenderChild(mapView, mapViewId, paramsChanged: true);

            if (IncludeMapLibre)
            {
                if (!b.TryGetChild(id, 20u, 20u, out MapLibreView? mlView, out ComponentId mlViewId))
                {
                    mlView = new MapLibreView();
                    mlViewId = b.MountChild(id, 20u, 20u, mlView);
                }

                mlView.Controller = MapLibreController;
                b.RenderChild(mlView, mlViewId, paramsChanged: true);
            }

            b.CloseElement();
        }
    }

    private sealed class DirectLegacySyncMapComponent : RaviaComponent, IRaviaWebRenderable
    {
        public byte[] PayloadUtf8 { get; set; } = Encoding.UTF8.GetBytes("""{"lat":52.2297,"lon":21.0122,"zoom":11,"markers":[{"lat":52.2297,"lon":21.0122,"label":"Warsaw"}]}""");
        public ulong SyncHash { get; set; } = 0x1122_3344_5566_7788UL;

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            b.MapView(
                id.Value,
                stableKey: 1u,
                "w-full h-[220px]"u8,
                PayloadUtf8,
                SyncHash,
                ariaLabel: "Legacy SyncMap",
                testId: "legacy-sync-map");
        }
    }

    private sealed class DynamicMarkersMapsComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapController Controller { get; } = new(new GeoPoint(52.2297, 21.0122), zoom: 11.0);
        public bool Mounted { get; set; } = true;
        public int MarkerCount { get; set; } = 1;
        public double Marker0Lat { get; set; } = 52.2297;
        public double Marker0Lon { get; set; } = 21.0122;
        public double Marker1Lat { get; set; } = 50.0647;
        public double Marker1Lon { get; set; } = 19.9450;
        public int ClickCount { get; private set; }
        public GeoPoint LastClick { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out MapView? view, out ComponentId viewId))
            {
                view = new MapView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.OnMapClick = new RaviaCallback<GeoPoint>(this, static (owner, pt) =>
            {
                var self = (DynamicMarkersMapsComponent)owner;
                self.ClickCount++;
                self.LastClick = pt;
            });

            var frag = new RenderFragment(this, id, static (_, ref _, _, _) => { }, 10u);
            b.RegisterWebFragment(in frag, RenderMarkersWeb);
            view.ChildContent = frag;
            b.RenderChild(view, viewId, paramsChanged: false);
        }

        private static void RenderMarkersWeb(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            var self = (DynamicMarkersMapsComponent)owner;
            if (self.MarkerCount >= 1)
            {
                EmitMarker(self, ref b, ownerId, 100u, self.Marker0Lat, self.Marker0Lon);
            }

            if (self.MarkerCount >= 2)
            {
                EmitMarker(self, ref b, ownerId, 200u, self.Marker1Lat, self.Marker1Lon);
            }
        }

        private static void EmitMarker(
            DynamicMarkersMapsComponent self,
            scoped ref WebTreeBuilder b,
            ComponentId ownerId,
            uint key,
            double lat,
            double lon)
        {
            if (!b.TryGetChild(ownerId, key, key, out MapMarker? marker, out ComponentId markerId))
            {
                marker = new MapMarker();
                markerId = b.MountChild(ownerId, key, key, marker);
            }

            marker.Latitude = lat;
            marker.Longitude = lon;
            var body = new RenderFragment(self, ownerId, static (_, ref _, _, _) => { }, key);
            b.RegisterWebFragment(in body, key == 100u ? RenderM0Label : RenderM1Label);
            marker.ChildContent = body;
            b.RenderChild(marker, markerId, paramsChanged: false);
        }

        private static void RenderM0Label(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            b.Text(ownerId.Value, RaviaKeys.Combine(101u, scopeKey), ""u8, "M0"u8);
        }

        private static void RenderM1Label(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            b.Text(ownerId.Value, RaviaKeys.Combine(201u, scopeKey), ""u8, "M1"u8);
        }
    }

    private sealed class DynamicMarkersMapLibreComponent : RaviaComponent, IRaviaWebRenderable
    {
        public MapLibreController Controller { get; set; }
        public bool Mounted { get; set; } = true;
        public int MarkerCount { get; set; } = 1;
        public double Marker0Lat { get; set; } = 52.2297;
        public double Marker0Lon { get; set; } = 21.0122;
        public double Marker1Lat { get; set; } = 50.0647;
        public double Marker1Lon { get; set; } = 19.9450;
        public int ClickCount { get; private set; }
        public GeoPoint LastClick { get; private set; }

        public DynamicMarkersMapLibreComponent(MapLibreController controller) => Controller = controller;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out MapLibreView? view, out ComponentId viewId))
            {
                view = new MapLibreView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            view.Controller = Controller;
            view.StyleUrl = "https://demotiles.maplibre.org/style.json";
            view.OnMapClick = new RaviaCallback<MapLibreTapEvent>(this, static (owner, ev) =>
            {
                var self = (DynamicMarkersMapLibreComponent)owner;
                self.ClickCount++;
                self.LastClick = ev.Coordinate;
            });

            var frag = new RenderFragment(this, id, static (_, ref _, _, _) => { }, 10u);
            b.RegisterWebFragment(in frag, RenderMarkersWeb);
            view.ChildContent = frag;
            b.RenderChild(view, viewId, paramsChanged: false);
        }

        private static void RenderMarkersWeb(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            var self = (DynamicMarkersMapLibreComponent)owner;
            if (self.MarkerCount >= 1)
            {
                EmitMarker(self, ref b, ownerId, 100u, self.Marker0Lat, self.Marker0Lon);
            }

            if (self.MarkerCount >= 2)
            {
                EmitMarker(self, ref b, ownerId, 200u, self.Marker1Lat, self.Marker1Lon);
            }
        }

        private static void EmitMarker(
            DynamicMarkersMapLibreComponent self,
            scoped ref WebTreeBuilder b,
            ComponentId ownerId,
            uint key,
            double lat,
            double lon)
        {
            if (!b.TryGetChild(ownerId, key, key, out MapMarker? marker, out ComponentId markerId))
            {
                marker = new MapMarker();
                markerId = b.MountChild(ownerId, key, key, marker);
            }

            marker.Latitude = lat;
            marker.Longitude = lon;
            var body = new RenderFragment(self, ownerId, static (_, ref _, _, _) => { }, key);
            b.RegisterWebFragment(in body, key == 100u ? RenderM0Label : RenderM1Label);
            marker.ChildContent = body;
            b.RenderChild(marker, markerId, paramsChanged: false);
        }

        private static void RenderM0Label(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            b.Text(ownerId.Value, RaviaKeys.Combine(101u, scopeKey), ""u8, "PinA"u8);
        }

        private static void RenderM1Label(object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            b.Text(ownerId.Value, RaviaKeys.Combine(201u, scopeKey), ""u8, "PinB"u8);
        }
    }

    [Fact]
    public void WireContract_PinsMapViewNodeKind_SyncMapOpcode_StyleTargetId_AndBoundaryIsolation()
    {
        // 1. Exact Step 3.4 wire & style identity constants.
        Assert.Equal((byte)14, (byte)WebNodeKind.MapView);
        Assert.Equal((byte)8, (byte)WebDomPatchOp.SyncMap);
        Assert.True(PrimitiveStyleTargets.MapView.IsValid);
        Assert.Equal(StyleTargetId.ForPrimitive("MapView"), PrimitiveStyleTargets.MapView);
        Assert.Equal(StyleTargetId.ForQualified("ravia/MapView"), PrimitiveStyleTargets.MapView);

        // 2. Public legacy SyncMap wire DTOs remain intact and value-equatable.
        var markerSpec = new WebMapMarkerSpec(52.2297, 21.0122, "Warsaw");
        var syncPayload = new WebMapSyncPayload(
            CenterLatitude: 52.2297,
            CenterLongitude: 21.0122,
            Zoom: 11.5,
            Bearing: 15.0,
            Pitch: 30.0,
            StyleUrl: "https://tiles.openfreemap.org/styles/liberty",
            Markers: [markerSpec]);
        Assert.Equal(52.2297, syncPayload.CenterLatitude);
        Assert.Equal(21.0122, syncPayload.CenterLongitude);
        Assert.Single(syncPayload.Markers);
        Assert.Equal("Warsaw", syncPayload.Markers[0].Label);

        // 3. Ravia.Web assembly & csproj MUST NOT reference Ravia.MapLibre.Web, Ravia.MapLibre, Ravia.Maps, Ravia.Gpu, or Microsoft.JSInterop.
        AssemblyName[] webRefs = typeof(RaviaWebHost).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(webRefs, r => r.Name is "Ravia.MapLibre.Web" or "Ravia.MapLibre" or "Ravia.Maps" or "Ravia.Gpu" or "Microsoft.JSInterop");

        string repoRoot = LocateRepoRoot();
        XDocument webCsproj = XDocument.Load(Path.Combine(repoRoot, "src/Ravia.Web/Ravia.Web.csproj"));
        string[] projectRefs = webCsproj.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();
        Assert.DoesNotContain(projectRefs, p => p.Contains("Ravia.MapLibre", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(projectRefs, p => p.Contains("Ravia.Maps", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(projectRefs, p => p.Contains("Ravia.Gpu", StringComparison.OrdinalIgnoreCase));

        // 4. JS wire constants pinned in ravia-web.js and zero coupling to ravia-web-maplibre.js.
        string raviaWebJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Web/wwwroot/ravia-web.js"));
        string raviaWebParityJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Web/wwwroot/ravia-web-parity.js"));
        Assert.Contains("const KIND_MAP_VIEW = 14;", raviaWebJs, StringComparison.Ordinal);
        Assert.Contains("const OP_SYNC_MAP = 8;", raviaWebJs, StringComparison.Ordinal);
        Assert.Contains("m.dataset.raviaMap = '1';", raviaWebJs, StringComparison.Ordinal);
        Assert.Contains("export function createMapRegistry()", raviaWebParityJs, StringComparison.Ordinal);
        Assert.DoesNotContain("ravia-web-maplibre", raviaWebJs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ravia-web-maplibre", raviaWebParityJs, StringComparison.OrdinalIgnoreCase);

        // 5. Portable Ravia.Maps and Ravia.MapLibre MUST contain zero JS interop or Ravia.Web references.
        foreach (Assembly portableAsm in new[] { typeof(MapView).Assembly, typeof(MapLibreView).Assembly })
        {
            AssemblyName[] refs = portableAsm.GetReferencedAssemblies();
            Assert.DoesNotContain(refs, r => r.Name is "Ravia.Web" or "Ravia.MapLibre.Web" or "Microsoft.JSInterop");

            foreach (Type type in portableAsm.GetTypes())
            {
                foreach (MethodInfo method in type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    foreach (CustomAttributeData attr in method.CustomAttributes)
                    {
                        Assert.DoesNotContain("JSImportAttribute", attr.AttributeType.FullName ?? string.Empty, StringComparison.Ordinal);
                        Assert.DoesNotContain("JSExportAttribute", attr.AttributeType.FullName ?? string.Empty, StringComparison.Ordinal);
                    }
                }
            }
        }
    }

    [Fact]
    public void WebTreeDiffer_LegacySyncMap_ComparesHashAndPayloadBytes_AndStationaryRedrawAllocatesZero()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var root = new DirectLegacySyncMapComponent();
        ComponentId rootId = host.MountRoot(root, "#app");

        // Initial create emits exactly one SyncMap patch with data-ravia-map="1" and legacy data-map-sync payload.
        Assert.Equal(1, backend.SyncMapCount);
        string initialHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-map=\"1\"", initialHtml, StringComparison.Ordinal);
        Assert.Contains("data-map-sync=", initialHtml, StringComparison.Ordinal);
        Assert.Contains("Warsaw", initialHtml, StringComparison.Ordinal);

        // Warm up stationary redraws.
        for (int i = 0; i < 3; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            Assert.Equal(0, host.RenderFrame());
        }

        Assert.Equal(1, backend.SyncMapCount);

        // Steady-state stationary redraws emit 0 SyncMap patches and allocate 0 B GC.
        int totalPatches = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            totalPatches += host.RenderFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.Equal(0, totalPatches);
        Assert.Equal(1, backend.SyncMapCount);

        // Same hash but changed payload bytes (hash-collision guard, identical to Canvas): emits exactly 1 SyncMap.
        root.PayloadUtf8 = Encoding.UTF8.GetBytes("""{"lat":50.0647,"lon":19.9450,"zoom":12,"markers":[{"lat":50.0647,"lon":19.9450,"label":"Krakow"}]}""");
        host.Components.MarkComponentDirty(rootId);
        Assert.Equal(1, host.RenderFrame());
        Assert.Equal(2, backend.SyncMapCount);
        Assert.Contains("Krakow", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Same payload bytes but changed hash: emits exactly 1 SyncMap.
        root.SyncHash = 0x9988_7766_5544_3322UL;
        host.Components.MarkComponentDirty(rootId);
        Assert.Equal(1, host.RenderFrame());
        Assert.Equal(3, backend.SyncMapCount);

        // Empty payload (used by Ravia.MapLibre.Web): preserves data-ravia-map="1" and omits data-map-sync=.
        root.PayloadUtf8 = [];
        root.SyncHash = 0UL;
        host.Components.MarkComponentDirty(rootId);
        Assert.Equal(1, host.RenderFrame());
        Assert.Equal(4, backend.SyncMapCount);
        string emptyPayloadHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-map=\"1\"", emptyPayloadHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-map-sync=", emptyPayloadHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void NoMapRegistration_WebApp_WithAndWithoutMapViews_RendersUpdatesAndDisposesCleanly()
    {
        // 1. Plain Ravia.Web app with NO UseWebMaps / UseWebMapLibre registration.
        using (var plainBackend = new InMemoryWebDomBackend())
        using (var plainHost = new RaviaWebHost(plainBackend, new RaviaBridgeServices()))
        {
            var plainRoot = new PlainNoMapWebComponent();
            _ = plainHost.MountRoot(plainRoot, "#app");
            Assert.Equal(0, plainBackend.SyncMapCount);
            string html = plainBackend.RenderHtmlSnapshot();
            Assert.Contains("Count:0", html, StringComparison.Ordinal);
            Assert.DoesNotContain("data-ravia-map", html, StringComparison.Ordinal);
            Assert.DoesNotContain("ravia-web-maplibre", html, StringComparison.Ordinal);

            Assert.True(plainBackend.TryFindNodeByText(WebNodeKind.Button, "Increment", out uint cid, out uint key, out ushort slot));
            Assert.True(plainHost.DispatchWebEvent(new WebInputEvent(cid, key, slot, UiEventKind.Click)));
            _ = plainHost.RenderFrame();
            Assert.Equal(1, plainRoot.ClickCount);
            Assert.Equal(0, plainBackend.SyncMapCount);
            Assert.Contains("Count:1", plainBackend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        }

        // 2. Ravia.Web app mounting <MapView> and <MapLibreView> with NO map adapter registered:
        // must render via Tier-3 scratch fallback, update, unmount, and dispose cleanly with 0 SyncMap patches.
        using var mapBackend = new InMemoryWebDomBackend();
        using var mapHost = new RaviaWebHost(mapBackend, new RaviaBridgeServices());
        var root = new UnregisteredMapConsumerComponent();
        try
        {
            _ = mapHost.MountRoot(root, "#app");
            Assert.Equal(0, mapBackend.SyncMapCount);
            string html = mapBackend.RenderHtmlSnapshot();
            Assert.DoesNotContain("data-ravia-map=\"1\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("data-map-sync=", html, StringComparison.Ordinal);

            // Mutate controller and toggle child view without any registered web map adapter.
            root.MapsController.SetView(new GeoPoint(48.8566, 2.3522), 13.0);
            root.IncludeMapLibre = false;
            root.TriggerRender();
            _ = mapHost.RenderFrame();
            Assert.Equal(0, mapBackend.SyncMapCount);
        }
        finally
        {
            root.MapLibreController.Dispose();
        }
    }

    [Fact]
    public void WebMapsAdapter_MarkerAddUpdateRemoveToZero_CameraAndStationaryRedraw_ZeroInteropAndZeroGc()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
        using var interop = new CountingWebMapLibreInterop();
        host.UseWebMaps(interop: interop);

        var root = new DynamicMarkersMapsComponent();
        ComponentId rootId = host.MountRoot(root, "#app");

        Assert.Equal(1, interop.CreateMapCalls);
        Assert.Equal(1, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(1, interop.LastAnchorCount);
        Assert.Equal(0, interop.MoveCameraCalls);
        Assert.Equal(1, backend.SyncMapCount);
        Assert.DoesNotContain("data-map-sync=", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Warm up stationary redraw.
        for (int i = 0; i < 3; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        int syncCallsBeforeStationary = interop.SyncOverlayAnchorsCalls;
        int moveCallsBeforeStationary = interop.MoveCameraCalls;
        int interactionCallsBeforeStationary = interop.SetInteractionFlagsCalls;
        int styleCallsBeforeStationary = interop.InvokeStyleCommandCalls;
        int syncMapBeforeStationary = backend.SyncMapCount;

        // Stationary redraw emits 0 SyncMap patches, 0 JS interop calls, and allocates 0 B GC.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 12; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(syncMapBeforeStationary, backend.SyncMapCount);
        Assert.Equal(syncCallsBeforeStationary, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(moveCallsBeforeStationary, interop.MoveCameraCalls);
        Assert.Equal(interactionCallsBeforeStationary, interop.SetInteractionFlagsCalls);
        Assert.Equal(styleCallsBeforeStationary, interop.InvokeStyleCommandCalls);

        // Marker add (1 -> 2): emits exactly 1 SyncOverlayAnchors update with 2 anchors.
        root.MarkerCount = 2;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBeforeStationary + 1, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(2, interop.LastAnchorCount);

        // Marker coordinate update: emits exactly 1 SyncOverlayAnchors update with new coordinates.
        root.Marker1Lat = 51.1079;
        root.Marker1Lon = 17.0385;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBeforeStationary + 2, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(2, interop.LastAnchorCount);
        Assert.Equal(17.0385, interop.LastPackedAnchors[7 + 2], precision: 4);
        Assert.Equal(51.1079, interop.LastPackedAnchors[7 + 3], precision: 4);

        // Marker removal (2 -> 1 -> 0): clears overlays all the way to 0 anchors.
        root.MarkerCount = 1;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBeforeStationary + 3, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(1, interop.LastAnchorCount);

        root.MarkerCount = 0;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBeforeStationary + 4, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(0, interop.LastAnchorCount);

        // Stationary redraw at 0 markers performs 0 additional SyncOverlayAnchors calls.
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBeforeStationary + 4, interop.SyncOverlayAnchorsCalls);

        // Camera update triggers exactly 1 MoveCamera call; subsequent stationary frame triggers 0.
        root.Controller.SetView(new GeoPoint(54.3520, 18.6466), 13.0);
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(1, interop.MoveCameraCalls);

        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(1, interop.MoveCameraCalls);
    }

    [Fact]
    public void WebMapLibreAdapter_MarkerAddUpdateRemoveToZero_AndStationaryRedraw_ZeroInteropAndZeroGc()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
        using var interop = new CountingWebMapLibreInterop();
        host.UseWebMapLibre(interop: interop);

        Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(interop: interop);
        using var controller = new MapLibreController(
            center: new GeoPoint(52.2297, 21.0122),
            zoom: 11.0,
            options: MapLibreOptions.Default,
            engineFactory: factory);

        var root = new DynamicMarkersMapLibreComponent(controller);
        ComponentId rootId = host.MountRoot(root, "#app");

        Assert.Equal(1, interop.CreateMapCalls);
        Assert.Equal(1, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(1, interop.LastAnchorCount);
        Assert.Equal(1, backend.SyncMapCount);

        // Warm up stationary redraws.
        for (int i = 0; i < 3; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        int syncCallsBefore = interop.SyncOverlayAnchorsCalls;
        int moveCallsBefore = interop.MoveCameraCalls;
        int flagsCallsBefore = interop.SetInteractionFlagsCalls;
        int syncMapBefore = backend.SyncMapCount;

        // Stationary redraw emits 0 SyncMap patches, 0 interop calls, and 0 B GC.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 12; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(syncMapBefore, backend.SyncMapCount);
        Assert.Equal(syncCallsBefore, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(moveCallsBefore, interop.MoveCameraCalls);
        Assert.Equal(flagsCallsBefore, interop.SetInteractionFlagsCalls);

        // Add -> Update -> Remove to 0 -> Stationary at 0.
        root.MarkerCount = 2;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBefore + 1, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(2, interop.LastAnchorCount);

        root.Marker0Lat = 53.1325;
        root.Marker0Lon = 23.1688;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBefore + 2, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(23.1688, interop.LastPackedAnchors[2], precision: 4);
        Assert.Equal(53.1325, interop.LastPackedAnchors[3], precision: 4);

        root.MarkerCount = 0;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBefore + 3, interop.SyncOverlayAnchorsCalls);
        Assert.Equal(0, interop.LastAnchorCount);

        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        Assert.Equal(syncCallsBefore + 3, interop.SyncOverlayAnchorsCalls);
    }

    [Fact]
    public void WebMapAdapters_DisposalUnmountSupersededSessionAndPostDisposeStaleEvents_AreSafelyIgnored()
    {
        // 1. UseWebMapLibre: superseded session (controller swap) + unmount + direct host.Dispose() stale events.
        using (var interop = new InMemoryWebMapLibreInterop())
        {
            Func<MapLibreOptions, IMapLibreEngine> factory = WebMapLibre.CreateEngineFactory(interop: interop);
            using var ctrl1 = new MapLibreController(center: new GeoPoint(52.2297, 21.0122), zoom: 11.0, engineFactory: factory);

            using var backend = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(backend, new RaviaBridgeServices());
            host.UseWebMapLibre(interop: interop);

            var root = new DynamicMarkersMapLibreComponent(ctrl1);
            _ = host.MountRoot(root, "#app");

            var eng1 = Assert.IsType<BrowserMapLibreEngine>(ctrl1.Engine);
            int mapId1 = eng1.MapId;
            Assert.Equal(1, interop.ActiveMapCount);

            // Swap controller -> mapId1 torn down and superseded by mapId2.
            using var ctrl2 = new MapLibreController(center: new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: factory);
            var eng2 = Assert.IsType<BrowserMapLibreEngine>(ctrl2.Engine);
            int mapId2 = eng2.MapId;
            root.Controller = ctrl2;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(1, interop.ActiveMapCount);
            Assert.False(interop.TryGetMap(mapId1, out _));
            Assert.True(interop.TryGetMap(mapId2, out _));
            Assert.Equal(1, interop.DestroyCount);

            // Stale events for superseded mapId1 must NOT mutate ctrl2 or fire root.OnMapClick.
            interop.SimulateCameraMove(mapId1, new MapCameraState(new GeoPoint(10.0, 20.0), 5.0));
            interop.SimulateResize(mapId1, 123, 456, 3.0);
            interop.SimulatePointerEvent(mapId1, WebMapLibreRealtimeEvents.Click, 10.0, 20.0, 5f, 5f);
            interop.SimulateLifecycleEvent(mapId1, WebMapLibreLifecycleEvents.Error, "stale error");

            Assert.Equal(0, root.ClickCount);
            Assert.Equal(12.0, ctrl2.RenderedCamera.Zoom, precision: 2);

            // Live events for mapId2 still deliver normally.
            interop.SimulatePointerEvent(mapId2, WebMapLibreRealtimeEvents.Click, 50.0647, 19.9450, 80f, 90f);
            Assert.Equal(1, root.ClickCount);

            // Direct host.Dispose() without prior unmount: first stale event for mapId2 tears down the orphaned map,
            // and all post-dispose stale events are ignored (zero controller mutation, zero click callback).
            int destroysBeforeDispose = interop.DestroyCount;
            host.Dispose();
            double zoomBeforeStale = ctrl2.RenderedCamera.Zoom;
            interop.SimulateCameraMove(mapId2, new MapCameraState(new GeoPoint(1.0, 2.0), 3.0));
            interop.SimulatePointerEvent(mapId2, WebMapLibreRealtimeEvents.Click, 1.0, 2.0, 10f, 10f);
            interop.SimulateLifecycleEvent(mapId2, WebMapLibreLifecycleEvents.StyleLoadFailed, "post-dispose");

            Assert.Equal(1, root.ClickCount);
            Assert.Equal(zoomBeforeStale, ctrl2.RenderedCamera.Zoom, precision: 2);
            Assert.Equal(destroysBeforeDispose + 1, interop.DestroyCount);

            // Direct BrowserMapLibreEngine.Dispose() ignores subsequent interop events and throws ObjectDisposedException on mutations.
            eng2.Dispose();
            interop.SimulateLifecycleEvent(mapId2, WebMapLibreLifecycleEvents.Error, "after-engine-dispose");
            interop.SimulateCameraMove(mapId2, new MapCameraState(new GeoPoint(2.0, 3.0), 4.0));
            eng2.DrainEventsOnUiThread();
            Assert.Equal(MapLibreFrameAcquireOutcome.None, eng2.AcquireAndStashFrameOnUiThread());
            Assert.False(eng2.HasPendingWork);
            _ = Assert.Throws<ObjectDisposedException>(() => eng2.SetStyleUrl("https://example.invalid/style.json"));
        }

        // 2. UseWebMaps: unmount stale events + direct host.Dispose() stale events.
        using (var mapsInterop = new InMemoryWebMapLibreInterop())
        {
            using var backend1 = new InMemoryWebDomBackend();
            using var host1 = new RaviaWebHost(backend1, new RaviaBridgeServices());
            host1.UseWebMaps(interop: mapsInterop);

            var root1 = new DynamicMarkersMapsComponent();
            _ = host1.MountRoot(root1, "#app");
            int simpleMapId1 = FindSingleSimpleMapId(mapsInterop);
            Assert.True(simpleMapId1 > 0);
            Assert.Equal(1, mapsInterop.ActiveMapCount);

            // Explicit unmount sweeps and destroys map; stale events are ignored.
            root1.Mounted = false;
            root1.TriggerRender();
            _ = host1.RenderFrame();
            Assert.Equal(0, mapsInterop.ActiveMapCount);

            double zoomAfterUnmount = root1.Controller.Zoom;
            mapsInterop.SimulateCameraMove(simpleMapId1, new MapCameraState(new GeoPoint(40.0, -74.0), 6.0));
            mapsInterop.SimulatePointerEvent(simpleMapId1, WebMapLibreRealtimeEvents.Click, 40.0, -74.0, 15f, 15f);
            mapsInterop.SimulateStyleLoaded(simpleMapId1);
            Assert.Equal(0, root1.ClickCount);
            Assert.Equal(zoomAfterUnmount, root1.Controller.Zoom, precision: 2);

            // Direct host.Dispose() while still mounted: stale events tear down orphaned map and never mutate controller or fire click.
            using var mapsInterop2 = new InMemoryWebMapLibreInterop();
            using var backend2 = new InMemoryWebDomBackend();
            var host2 = new RaviaWebHost(backend2, new RaviaBridgeServices());
            host2.UseWebMaps(interop: mapsInterop2);
            var root2 = new DynamicMarkersMapsComponent();
            _ = host2.MountRoot(root2, "#app");
            int simpleMapId2 = FindSingleSimpleMapId(mapsInterop2);
            Assert.True(simpleMapId2 > simpleMapId1);

            int destroysBeforeDispose2 = mapsInterop2.DestroyCount;
            host2.Dispose();
            double zoomBeforeDisposeStale = root2.Controller.Zoom;
            mapsInterop2.SimulateCameraMove(simpleMapId2, new MapCameraState(new GeoPoint(35.0, 139.0), 4.5));
            mapsInterop2.SimulatePointerEvent(simpleMapId2, WebMapLibreRealtimeEvents.Click, 35.0, 139.0, 20f, 20f);
            Assert.Equal(0, root2.ClickCount);
            Assert.Equal(zoomBeforeDisposeStale, root2.Controller.Zoom, precision: 2);
            Assert.Equal(destroysBeforeDispose2 + 1, mapsInterop2.DestroyCount);
        }
    }

    [Fact]
    public async Task WebNativeParity_Projection_BoundsClamping_CameraDelta_AndFitBounds_MatchPortableAndMock()
    {
        using var interop = new InMemoryWebMapLibreInterop();
        using var webEngine = new BrowserMapLibreEngine(interop);
        using var mockEngine = new MockMapLibreEngine();

        const float width = 800f;
        const float height = 600f;
        webEngine.SetViewportSize(width, height, 2f);
        interop.SimulateResize(webEngine.MapId, width, height, 2.0);
        mockEngine.SetViewportSize(width, height, 2f);

        var initialCamera = new MapCameraState(new GeoPoint(52.2297, 21.0122), 11.0, 0.0, 0.0, MapProjectionKind.Mercator);
        webEngine.JumpTo(in initialCamera);
        mockEngine.JumpTo(in initialCamera);
        AdvanceMockToRendered(mockEngine);

        // 1. Projection & unprojection & meters-per-pixel parity across multiple points (Web vs portable MockMapLibreEngine).
        GeoPoint[] samplePoints =
        [
            new(52.2297, 21.0122),
            new(52.4064, 16.9252),
            new(50.0647, 19.9450),
            new(0.0, 0.0),
            new(-33.8688, 151.2093),
        ];

        foreach (GeoPoint pt in samplePoints)
        {
            Assert.True(webEngine.CurrentProjector.TryProject(pt.Latitude, pt.Longitude, out float wx, out float wy));
            Assert.True(mockEngine.CurrentProjector.TryProject(pt.Latitude, pt.Longitude, out float mx, out float my));

            Assert.Equal(mx, wx, precision: 3);
            Assert.Equal(my, wy, precision: 3);

            GeoPoint webBack = webEngine.CurrentProjector.Unproject(wx, wy);
            GeoPoint mockBack = mockEngine.CurrentProjector.Unproject(mx, my);
            Assert.Equal(mockBack.Latitude, webBack.Latitude, precision: 4);
            Assert.Equal(mockBack.Longitude, webBack.Longitude, precision: 4);

            double webMpp = webEngine.CurrentProjector.MetersPerPixelAt(pt.Latitude);
            double mockMpp = mockEngine.CurrentProjector.MetersPerPixelAt(pt.Latitude);
            Assert.Equal(mockMpp, webMpp, precision: 4);
        }

        // Non-finite coordinates rejected consistently on both engines.
        Assert.False(webEngine.CurrentProjector.TryProject(double.NaN, 21.0, out _, out _));
        Assert.False(mockEngine.CurrentProjector.TryProject(double.NaN, 21.0, out _, out _));
        Assert.False(webEngine.CurrentProjector.TryProject(52.0, double.PositiveInfinity, out _, out _));
        Assert.False(mockEngine.CurrentProjector.TryProject(52.0, double.PositiveInfinity, out _, out _));

        // 2. Bounds clamping parity.
        var boundsOpts = new MapCameraBoundsOptions
        {
            MinZoom = 4.0,
            MaxZoom = 16.0,
            MinPitch = 0.0,
            MaxPitch = 45.0,
            MaxBounds = new GeoBounds(49.0, 14.0, 55.0, 24.0),
        };
        webEngine.SetBounds(in boundsOpts);
        mockEngine.SetBounds(in boundsOpts);

        var outOfRangeCam = new MapCameraState(new GeoPoint(60.0, 30.0), 20.0, 58.0, -45.0);
        webEngine.JumpTo(in outOfRangeCam);
        mockEngine.JumpTo(in outOfRangeCam);
        AdvanceMockToRendered(mockEngine);

        Assert.Equal(mockEngine.RenderedCamera.Center.Latitude, webEngine.RenderedCamera.Center.Latitude, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Center.Longitude, webEngine.RenderedCamera.Center.Longitude, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Zoom, webEngine.RenderedCamera.Zoom, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Pitch, webEngine.RenderedCamera.Pitch, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Bearing, webEngine.RenderedCamera.Bearing, precision: 4);

        // 3. ApplyCameraDelta parity (zoom/bearing/pitch delta + North-up pan delta inside MaxBounds).
        var centerCam = new MapCameraState(new GeoPoint(52.0, 19.0), 10.0, 0.0, 0.0, MapProjectionKind.Mercator);
        webEngine.JumpTo(in centerCam);
        mockEngine.JumpTo(in centerCam);
        AdvanceMockToRendered(mockEngine);

        var panDelta = new MapLibreCameraDelta(PanX: 32.0, PanY: -18.0, ZoomDelta: 0.0, BearingDelta: 0.0, PitchDelta: 0.0, DurationMs: 0);
        webEngine.ApplyCameraDelta(in panDelta);
        mockEngine.ApplyCameraDelta(in panDelta);
        AdvanceMockToRendered(mockEngine);

        var orientDelta = new MapLibreCameraDelta(PanX: 0.0, PanY: 0.0, ZoomDelta: -1.5, BearingDelta: 25.0, PitchDelta: 15.0, DurationMs: 0);
        webEngine.ApplyCameraDelta(in orientDelta);
        mockEngine.ApplyCameraDelta(in orientDelta);
        AdvanceMockToRendered(mockEngine);

        Assert.Equal(mockEngine.RenderedCamera.Center.Latitude, webEngine.RenderedCamera.Center.Latitude, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Center.Longitude, webEngine.RenderedCamera.Center.Longitude, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Zoom, webEngine.RenderedCamera.Zoom, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Pitch, webEngine.RenderedCamera.Pitch, precision: 4);
        Assert.Equal(mockEngine.RenderedCamera.Bearing, webEngine.RenderedCamera.Bearing, precision: 4);

        // 4. CameraForBoundsAsync parity.
        var targetBounds = new GeoBounds(50.0, 18.0, 52.5, 21.5);
        MapCameraState webFit = await webEngine.CameraForBoundsAsync(targetBounds, new MapEdgeInsets(20, 20, 20, 20), maxZoom: 14.0, bearing: 0.0, pitch: 0.0);
        MapCameraState mockFit = await mockEngine.CameraForBoundsAsync(targetBounds, new MapEdgeInsets(20, 20, 20, 20), maxZoom: 14.0, bearing: 0.0, pitch: 0.0);
        Assert.Equal(mockFit.Center.Latitude, webFit.Center.Latitude, precision: 3);
        Assert.Equal(mockFit.Center.Longitude, webFit.Center.Longitude, precision: 3);
        Assert.Equal(mockFit.Zoom, webFit.Zoom, precision: 2);
    }

    private static void AdvanceMockToRendered(MockMapLibreEngine mock)
    {
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
    }

    private static int FindSingleSimpleMapId(InMemoryWebMapLibreInterop interop)
    {
        for (int id = 100_000; id < 101_000; id++)
        {
            if (interop.TryGetMap(id, out InMemoryWebMapLibreInterop.MapRecord? rec) && rec is not null)
            {
                return rec.MapId;
            }
        }

        return -1;
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
