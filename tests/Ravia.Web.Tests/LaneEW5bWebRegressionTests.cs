using System.Text;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Maps;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneEW5bWebRegressionTests
{
    private sealed class StubProjector : IMapProjector
    {
        public bool TryProject(double latitude, double longitude, out float localX, out float localY)
        {
            localX = (float)longitude;
            localY = (float)latitude;
            return true;
        }

        public GeoPoint Unproject(float localX, float localY) => new(localY, localX);

        public double MetersPerPixelAt(double latitude) => 1.0;
    }

    private sealed class BackdropAndPanelComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style container = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in container, selfId.Value, 1u);

            Style plainBefore = Style.Default with { Width = Dimension.Px(10f) };
            _ = b.OpenBox(in plainBefore, selfId.Value, 2u);
            b.CloseBox();

            Style backdrop = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, 0f, 0f, 0f),
            };
            _ = b.Box(in backdrop, selfId.Value, 3u, InteractionFlags.Clickable, eventSlotId: 1);

            Style panel = Style.Default with { Width = Dimension.Px(320f) };
            uint panelIdx = b.OpenBox(in panel, selfId.Value, 4u);
            b.SetTestId(panelIdx, selfId.Value, 4u, "modal-panel");
            b.CloseBox();

            Style leafStyle = Style.Default with { FontSize = 14f };
            uint leafIdx = b.Text(in leafStyle, "Leaf Above Backdrop"u8, selfId.Value, 5u);
            b.SetTestId(leafIdx, selfId.Value, 5u, "leaf-after-backdrop");

            b.CloseBox();
        }
    }

    private sealed class HiddenAbsoluteBackdropComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style container = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in container, selfId.Value, 1u);

            Style hiddenBackdrop = Style.Default with
            {
                Position = PositionMode.Absolute,
                Flags = StyleFlags.DisplayNone,
            };
            _ = b.Box(in hiddenBackdrop, selfId.Value, 2u);

            Style flowAfterHidden = Style.Default with { Width = Dimension.Px(120f) };
            uint flowIdx = b.OpenBox(in flowAfterHidden, selfId.Value, 3u);
            b.SetTestId(flowIdx, selfId.Value, 3u, "flow-after-hidden");
            b.CloseBox();

            b.CloseBox();
        }
    }

    private sealed class CountingMapLibreInterop : IWebMapLibreInterop
    {
        public bool IsSupported => true;
        public int SyncOverlayCalls { get; private set; }
        public int LastAnchorCount { get; private set; }
        public double LastLon { get; private set; }
        public double LastLat { get; private set; }

        public void RegisterCallbacks(Action<int, int, string?> onLifecycleEvent, Action<int, int, int> onRealtimeEvent) { }
        public void SetAfterEventCallback(Action? onAfterEvent) { }
        public void CreateMap(int mapId, uint componentId, uint surfaceKey, string optionsJson) { }
        public void DestroyMap(int mapId) { }
        public bool ReadCameraSnapshot(int mapId, Span<double> destination) => false;
        public bool ReadPointerSnapshot(int mapId, Span<double> destination) => false;
        public bool ReadViewportMetrics(int mapId, Span<double> destination) => false;
        public void SetInteractionFlags(int mapId, int flagsMask) { }
        public void SetStyleUrl(int mapId, string styleUrl) { }
        public void SetStyleJson(int mapId, string styleJson) { }
        public void SetProjection(int mapId, MapProjectionKind projection) { }
        public void MoveCamera(int mapId, int mode, in MapCameraState camera, int durationMs, MapEdgeInsets? padding) { }
        public void SetPadding(int mapId, in MapEdgeInsets padding, int durationMs) { }
        public void FitBounds(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch, int durationMs) { }
        public void CancelAnimations(int mapId) { }
        public void SetBounds(int mapId, string boundsJson) { }
        public string GetBoundsJson(int mapId) => "{}";
        public string CameraForBoundsJson(int mapId, GeoBounds bounds, in MapEdgeInsets padding, double? maxZoom, double bearing, double pitch) => "{}";
        public string InvokeStyleCommand(int mapId, string commandName, string payloadJson) => string.Empty;
        public ValueTask<string> QueryClusterAsync(int mapId, int opKind, string sourceId, uint clusterId, uint limit, uint offset, CancellationToken ct = default) => ValueTask.FromResult("[]");
        public void AddSpriteImage(int mapId, string imageId, uint width, uint height, Span<byte> rgbaPixels, float pixelRatio, bool sdf) { }
        public void SetTransformRules(int mapId, string headerRulesJson, string queryRulesJson) { }
        public void SetDynamicTransformCallback(int mapId, Func<string, int, string?>? onTransformRequest) { }

        public void SyncOverlayAnchors(int mapId, Span<double> packedAnchors, int anchorCount)
        {
            SyncOverlayCalls++;
            LastAnchorCount = anchorCount;
            if (anchorCount > 0 && packedAnchors.Length >= 4)
            {
                LastLon = packedAnchors[2];
                LastLat = packedAnchors[3];
            }
        }

        public void Dispose() { }
    }

    private sealed class MapWithMovingMarkerComponent : RaviaComponent, IRaviaWebRenderable
    {
        public double MarkerLat { get; set; } = 52.2297;
        public double MarkerLon { get; set; } = 21.0122;

        private readonly MapController _controller = new(new GeoPoint(52.2297, 21.0122), zoom: 11.0);

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 1u, 1u, out MapView? mv, out ComponentId mvId))
            {
                mv = new MapView();
                mvId = b.MountChild(selfId, 1u, 1u, mv);
            }

            mv.Controller = _controller;
            var frag = new RenderFragment(this, selfId, static (_, ref _, _, _) => { }, 1u);
            b.RegisterWebFragment(in frag, RenderMarkerWeb);
            mv.ChildContent = frag;
            b.RenderChild(mv, mvId, paramsChanged: false, forceRender: true);
        }

        private static void RenderMarkerWeb(object owner, scoped ref WebTreeBuilder b, ComponentId selfId, uint scopeKey)
        {
            var self = (MapWithMovingMarkerComponent)owner;
            if (!b.TryGetChild(selfId, 2u, scopeKey, out MapMarker? marker, out ComponentId markerId))
            {
                marker = new MapMarker();
                markerId = b.MountChild(selfId, 2u, scopeKey, marker);
            }

            marker.Latitude = self.MarkerLat;
            marker.Longitude = self.MarkerLon;
            var body = new RenderFragment(self, selfId, static (_, ref _, _, _) => { }, scopeKey);
            b.RegisterWebFragment(in body, static (_, ref wb, oid, sk) => wb.Text(oid.Value, RaviaKeys.Combine(99u, sk), ""u8, "Pin"u8));
            marker.ChildContent = body;
            b.RenderChild(marker, markerId, paramsChanged: true, forceRender: true);
        }
    }

    [Fact]
    public void MapViewportSnapshot_FastEqualityAndComparer_AllocateZeroBytes()
    {
        var projA = new StubProjector();
        var projB = new StubProjector();
        var s1 = MapViewportSnapshot.ForProjector(projA, 52.23, 21.01, 11.5, 640f, 360f, 2f, 4u);
        var s2 = MapViewportSnapshot.ForProjector(projA, 52.23, 21.01, 11.5, 640f, 360f, 2f, 4u);
        var s3 = MapViewportSnapshot.ForProjector(projB, 52.23, 21.01, 11.5, 640f, 360f, 2f, 4u);

        Assert.True(s1.Equals(s2));
        Assert.False(s1.Equals(s3));
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        Assert.False(RaviaParameterComparer.For(s1).HasChanged(s2, out _));
        Assert.True(RaviaParameterComparer.For(s1).HasChanged(s3, out _));

        MapViewportSnapshot? ns1 = s1;
        MapViewportSnapshot? nsNull = null;
        Assert.False(RaviaParameterComparer.For(ns1).HasChanged(s2, out _));
        Assert.True(RaviaParameterComparer.For(ns1).HasChanged(nsNull, out _));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = s1.Equals(s2);
            _ = RaviaParameterComparer.For(s1).HasChanged(s2, out _);
            _ = RaviaParameterComparer.For(ns1).HasChanged(s2, out _);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void ArenaInterpolatedStringHandler_FixedDecimalF0ToF4_FormatsExactlyWithZeroGc()
    {
        using var arena = new FrameArena();
        var interaction = default(InteractionSnapshot);
        SafeAreaInsets safe = SafeAreaInsets.Zero;

        // Warm-up
        FrameBuilder wb = arena.BeginFrame(400f, 300f, 1f, in interaction, null, in safe);
        _ = wb.OpenBox(Style.Default);
        _ = wb.Text(Style.Default, $"{12.3456:F0}|{0.0:F1}|{-3.14159:F2}|{1.25f:F3}|{0.0005:F4}");
        wb.CloseBox();

        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;
        string rendered = Encoding.UTF8.GetString(utf8);
        Assert.Contains("12|0.0|-3.14|1.250|0.0005", rendered, StringComparison.Ordinal);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in interaction, null, in safe);
            _ = fb.OpenBox(Style.Default);
            _ = fb.Text(Style.Default, $"{1.5:F1}s / {42.0:F1}s ({-0.25f:F2})");
            fb.CloseBox();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void WebFrameArenaStyleEmitter_EmitsPositionRelativeForFlowSiblingsAfterAbsoluteBackdrop()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        _ = host.MountRoot(new BackdropAndPanelComponent(), "#app");

        string html = backend.RenderHtmlSnapshot();
        int beforeIdx = html.IndexOf("width:10px;", StringComparison.Ordinal);
        int panelIdx = html.IndexOf("data-testid=\"modal-panel\"", StringComparison.Ordinal);
        Assert.True(beforeIdx >= 0, $"Expected pre-backdrop sibling in HTML:\n{html}");
        Assert.True(panelIdx >= 0, $"Expected modal-panel in HTML:\n{html}");

        // The sibling AFTER the absolute backdrop must carry position:relative; so CSS paints/hit-tests it above the backdrop.
        int panelTagStart = html.LastIndexOf('<', panelIdx);
        int panelTagEnd = html.IndexOf('>', panelIdx);
        string panelTag = html.Substring(panelTagStart, panelTagEnd - panelTagStart + 1);
        Assert.Contains("position:relative;", panelTag, StringComparison.Ordinal);

        // Leaf siblings (e.g. Text) AFTER the absolute backdrop must also carry position:relative;.
        int leafIdx = html.IndexOf("data-testid=\"leaf-after-backdrop\"", StringComparison.Ordinal);
        Assert.True(leafIdx >= 0, $"Expected leaf-after-backdrop in HTML:\n{html}");
        int leafTagStart = html.LastIndexOf('<', leafIdx);
        int leafTagEnd = html.IndexOf('>', leafIdx);
        string leafTag = html.Substring(leafTagStart, leafTagEnd - leafTagStart + 1);
        Assert.Contains("position:relative;", leafTag, StringComparison.Ordinal);

        // The sibling BEFORE the absolute backdrop must NOT carry spurious position:relative;.
        int beforeTagStart = html.LastIndexOf('<', beforeIdx);
        int beforeTagEnd = html.IndexOf('>', beforeIdx);
        string beforeTag = html.Substring(beforeTagStart, beforeTagEnd - beforeTagStart + 1);
        Assert.DoesNotContain("position:relative;", beforeTag, StringComparison.Ordinal);
    }

    [Fact]
    public void WebFrameArenaStyleEmitter_DoesNotElevateSiblingsAfterDisplayNoneAbsolute()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        _ = host.MountRoot(new HiddenAbsoluteBackdropComponent(), "#app");

        string html = backend.RenderHtmlSnapshot();
        int flowIdx = html.IndexOf("data-testid=\"flow-after-hidden\"", StringComparison.Ordinal);
        Assert.True(flowIdx >= 0, $"Expected flow-after-hidden in HTML:\n{html}");
        int flowTagStart = html.LastIndexOf('<', flowIdx);
        int flowTagEnd = html.IndexOf('>', flowIdx);
        string flowTag = html.Substring(flowTagStart, flowTagEnd - flowTagStart + 1);
        Assert.DoesNotContain("position:relative;", flowTag, StringComparison.Ordinal);
    }

    [Fact]
    public void WebMapsAdapter_HashGatesSyncOverlayAnchors_AndResyncsOnCoordinateChange()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        using var interop = new CountingMapLibreInterop();
        host.UseWebMaps(interop: interop);

        var root = new MapWithMovingMarkerComponent();
        ComponentId rootId = host.MountRoot(root, "#app");
        Assert.Equal(1, interop.SyncOverlayCalls);
        Assert.Equal(1, interop.LastAnchorCount);

        // Unchanged steady-state frames must skip redundant SyncOverlayAnchors interop and allocate 0 B.
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(1, interop.SyncOverlayCalls);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, interop.SyncOverlayCalls);

        // Moving the marker must immediately invalidate the packed hash and invoke SyncOverlayAnchors.
        root.MarkerLat = 50.0647;
        root.MarkerLon = 19.9450;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();

        Assert.Equal(2, interop.SyncOverlayCalls);
        Assert.Equal(50.0647, interop.LastLat, precision: 4);
        Assert.Equal(19.9450, interop.LastLon, precision: 4);
    }
}
