using System.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Regression tests for Ravia 0.1.0-alpha.3 gaps G20 (non-interactive <see cref="MapView"/>,
/// <see cref="MapView.ShowAttribution"/>, and synchronous offscreen disk-ancestor tile fallback)
/// and G21 (<see cref="Slider.ValueCommitted"/>).
/// </summary>
public sealed class Alpha3GapsG20G21Tests
{
    [Fact]
    public async Task G20_MapView_NonInteractive_IgnoresGesturesWheelClickAndHidesAttribution_ZeroGc()
    {
        var controller = new MapController(new GeoPoint(46.575, 7.975), zoom: 11.0);
        var scene = new NonInteractiveMapScene(controller, interactive: false, showAttribution: false);
        using var host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 320f, DpiScale = 1f });

        await host.WaitForSettledAsync();

        MapView mapView = scene.MountedMapView!;
        Assert.False(mapView.AcceptsWheel(1));
        Assert.False(mapView.AcceptsWheel(1, KeyModifiers.Control));
        Assert.False(mapView.AcceptsWheel(1, KeyModifiers.Meta));

        // Verify canvas node has no grab cursor and no interactive flags.
        UiElementRef? mapRef = await host.FindByKeyAsync("static-album-map");
        Assert.NotNull(mapRef);
        FrameArena arena = host.Arena;
        ref readonly ElementNode canvasNode = ref arena.ActiveNodes[(int)mapRef.NodeIndex];
        Assert.Equal(InteractionFlags.None, canvasNode.InteractionFlags);
        Assert.Equal(CursorStyle.Auto, arena.GetNodeCursorStyle(mapRef.NodeIndex));

        // Verify attribution pill is hidden when ShowAttribution == false.
        Assert.False(ContainsText(arena, "OpenStreetMap"));

        // Dispatch pan, pinch, wheel, double-tap, and click — camera and OnMapClick must stay unchanged.
        double latBefore = controller.Center.Latitude;
        double lonBefore = controller.Center.Longitude;
        double zoomBefore = controller.Zoom;

        var center = new UiPoint(mapRef.Bounds.X + (mapRef.Bounds.Width * 0.5f), mapRef.Bounds.Y + (mapRef.Bounds.Height * 0.5f));
        await host.TapAsync(UiTarget.ByKey("static-album-map"));
        await host.PinchAsync(center, scaleDelta: 1.8f);
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.Wheel, pointerX: center.X, pointerY: center.Y, scrollDeltaY: 120f));
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.DoubleTap, pointerX: center.X, pointerY: center.Y));
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.PanStart, pointerX: center.X, pointerY: center.Y));
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.PanUpdate, pointerX: center.X + 40f, pointerY: center.Y + 40f, deltaX: 40f, deltaY: 40f));
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.PanEnd, pointerX: center.X + 40f, pointerY: center.Y + 40f));
        mapView.DispatchEvent(1, new UiEvent(UiEventKind.Click, pointerX: center.X, pointerY: center.Y));

        Assert.Equal(latBefore, controller.Center.Latitude);
        Assert.Equal(lonBefore, controller.Center.Longitude);
        Assert.Equal(zoomBefore, controller.Zoom);
        Assert.Equal(0, scene.ClickCount);

        // Steady-state 0 B GC assertion across 60 frames.
        for (int i = 0; i < 10; i++)
        {
            scene.MarkDirty();
            _ = host.StepFrame();
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            scene.MarkDirty();
            _ = host.StepFrame();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, deltaBytes);

        // Toggle ShowAttribution = true and verify attribution renders.
        scene.ShowAttribution = true;
        scene.MarkDirty();
        await host.WaitForSettledAsync();
        Assert.True(ContainsText(host.Arena, "OpenStreetMap"));
    }

    [Fact]
    public void G20_MapTilePipeline_SynchronousOffscreen_PaintsDiskCachedAncestorTilesOnFrame1()
    {
        var controller = new MapController(new GeoPoint(46.575, 7.975), zoom: 12.0);
        var ancestorOnlySource = new AncestorOnlySyncTileSource(maxAvailableZoom: 10);

        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 320, height: 240, dpiScale: 1f, theme: ThemePalettes.Light));

        var rgba = new byte[320 * 240 * 4];
        offscreen.RenderComponentToRgba8(
            new MapView
            {
                Controller = controller,
                TileSource = ancestorOnlySource,
                Interactive = false,
                ShowScaleBar = false,
                ShowAttribution = false,
                BackgroundColor = ColorToken.FromHexRgba(0xFF00FFFFu),
            },
            rgba);

        Assert.True(ancestorOnlySource.RequestedZoom12Count > 0, "Expected MapView to request exact z=12 tiles first.");
        Assert.True(ancestorOnlySource.ServedAncestorCount > 0, "Expected synchronous ancestor fallback to serve z<=10 tiles.");

        // Count pixels that differ from the bright magenta fallback background (255, 0, 255).
        int nonBgPixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 255 || rgba[i + 1] != 0 || rgba[i + 2] != 255)
            {
                nonBgPixels++;
            }
        }

        Assert.True(
            nonBgPixels > (320 * 240) / 2,
            $"Expected synchronous ancestor fallback tiles to paint over magenta background (nonBgPixels={nonBgPixels}).");
    }

    [Fact]
    public async Task G21_Slider_ValueCommitted_FiresOnPointerUpAndKeyDown_SilentOnMoveAndCancel_ZeroGc()
    {
        var scene = new SliderCommitScene(initialValue: 20.0);
        using var host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 360f, LogicalHeight = 120f, DpiScale = 1f });

        await host.WaitForSettledAsync();

        Slider slider = scene.MountedSlider!;
        UiElementRef? sliderRef = await host.FindByKeyAsync("commit-slider");
        Assert.NotNull(sliderRef);
        float left = sliderRef.Bounds.X;
        float width = sliderRef.Bounds.Width;
        float midY = sliderRef.Bounds.Y + (sliderRef.Bounds.Height * 0.5f);

        // 1. Full drag: PointerDown -> PointerMove -> PointerMove -> PointerUp.
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerDown, pointerX: left + (width * 0.35f), pointerY: midY));
        Assert.True(scene.ChangeCount > 0);
        Assert.Equal(0, scene.CommitCount);

        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerMove, pointerX: left + (width * 0.55f), pointerY: midY));
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerMove, pointerX: left + (width * 0.75f), pointerY: midY));
        Assert.Equal(0, scene.CommitCount);

        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerUp, pointerX: left + (width * 0.75f), pointerY: midY));
        Assert.Equal(1, scene.CommitCount);
        Assert.Equal(scene.Value, scene.LastCommittedValue, precision: 6);
        Assert.True(scene.LastCommittedValue > 60.0);

        // 2. Single click on track (PointerDown -> PointerUp without PointerMove) commits once on PointerUp.
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerDown, pointerX: left + (width * 0.15f), pointerY: midY));
        Assert.Equal(1, scene.CommitCount);
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerUp, pointerX: left + (width * 0.15f), pointerY: midY));
        Assert.Equal(2, scene.CommitCount);
        Assert.True(scene.LastCommittedValue < 30.0);

        // 3. PointerCancel drops drag without firing ValueCommitted.
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerDown, pointerX: left + (width * 0.90f), pointerY: midY));
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerMove, pointerX: left + (width * 0.85f), pointerY: midY));
        slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerCancel, pointerX: left + (width * 0.85f), pointerY: midY));
        Assert.Equal(2, scene.CommitCount);

        // 4. KeyDown steps commit immediately; redundant End at Max does not double-commit.
        _ = host.StepFrame();
        slider.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right));
        _ = host.StepFrame();
        Assert.Equal(3, scene.CommitCount);
        slider.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.End));
        _ = host.StepFrame();
        Assert.Equal(4, scene.CommitCount);
        Assert.Equal(100.0, scene.LastCommittedValue, precision: 6);
        slider.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.End));
        Assert.Equal(4, scene.CommitCount);

        // 5. Steady-state 0 B GC across drag + commit + render loop.
        for (int i = 0; i < 5; i++)
        {
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerDown, pointerX: left + (width * 0.25f), pointerY: midY));
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerMove, pointerX: left + (width * 0.60f), pointerY: midY));
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerUp, pointerX: left + (width * 0.60f), pointerY: midY));
            _ = host.StepFrame();
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 40; i++)
        {
            float frac = (i & 1) == 0 ? 0.30f : 0.70f;
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerDown, pointerX: left + (width * frac), pointerY: midY));
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerMove, pointerX: left + (width * (frac + 0.05f)), pointerY: midY));
            slider.DispatchEvent(1, new UiEvent(UiEventKind.PointerUp, pointerX: left + (width * (frac + 0.05f)), pointerY: midY));
            _ = host.StepFrame();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, deltaBytes);
    }

    private static bool ContainsText(FrameArena arena, string needle)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode node = ref nodes[i];
            if (node.Kind == ElementKind.Text && node.TextUtf8Length > 0)
            {
                string text = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in node));
                if (text.Contains(needle, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private sealed class NonInteractiveMapScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<GeoPoint> s_onClick = static (o, _) =>
        {
            ((NonInteractiveMapScene)o).ClickCount++;
        };

        private readonly MapController _controller;
        private readonly ProceduralMapTileSource _tiles = new(darkTheme: false);
        private readonly RaviaCallback<GeoPoint> _onClick;

        public bool Interactive { get; set; }
        public bool ShowAttribution { get; set; }
        public int ClickCount { get; private set; }
        public MapView? MountedMapView { get; private set; }

        public NonInteractiveMapScene(MapController controller, bool interactive, bool showAttribution)
        {
            _controller = controller;
            Interactive = interactive;
            ShowAttribution = showAttribution;
            _onClick = new RaviaCallback<GeoPoint>(this, s_onClick);
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out MapView? map, out ComponentId mapId))
            {
                map = new MapView();
                mapId = b.MountChild(selfId, 1u, 1u, map);
            }

            MountedMapView = map;
            map.Controller = _controller;
            map.TileSource = _tiles;
            map.Interactive = Interactive;
            map.ShowScaleBar = false;
            map.ShowAttribution = ShowAttribution;
            map.Attribution = "© OpenStreetMap contributors";
            map.TestId = "static-album-map";
            map.OnMapClick = _onClick;
            map.Style = StyleOverride.None.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            b.RenderChild(map, mapId, paramsChanged: true);
        }
    }

    private sealed class AncestorOnlySyncTileSource : IMapTileSource
    {
        private readonly ProceduralMapTileSource _inner = new(darkTheme: false);
        private readonly int _maxAvailableZoom;

        public int RequestedZoom12Count { get; private set; }
        public int ServedAncestorCount { get; private set; }

        public AncestorOnlySyncTileSource(int maxAvailableZoom)
        {
            _maxAvailableZoom = maxAvailableZoom;
        }

        public string CacheNamespace => "ancestor-sync-test";
        public int MinZoom => 0;
        public int MaxZoom => 18;
        public int TileSize => 256;
        public bool SupportsRetina => false;
        public string Attribution => "Test";

        public ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct) =>
            new(TryFetchTileSync(key));

        public UnmanagedByteBuffer? TryFetchTileSync(MapTileKey key)
        {
            if (key.Z > _maxAvailableZoom)
            {
                if (key.Z == 12)
                {
                    RequestedZoom12Count++;
                }

                return null;
            }

            ServedAncestorCount++;
            return _inner.TryFetchTileSync(key);
        }
    }

    private sealed class SliderCommitScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onChanged = static (o, v) =>
        {
            var self = (SliderCommitScene)o;
            self.Value = v;
            self.ChangeCount++;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onCommitted = static (o, v) =>
        {
            var self = (SliderCommitScene)o;
            self.LastCommittedValue = v;
            self.CommitCount++;
        };

        private readonly RaviaCallback<double> _onChanged;
        private readonly RaviaCallback<double> _onCommitted;

        public double Value { get; private set; }
        public int ChangeCount { get; private set; }
        public int CommitCount { get; private set; }
        public double LastCommittedValue { get; private set; }
        public Slider? MountedSlider { get; private set; }

        public SliderCommitScene(double initialValue)
        {
            Value = initialValue;
            _onChanged = new RaviaCallback<double>(this, s_onChanged);
            _onCommitted = new RaviaCallback<double>(this, s_onCommitted);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out Slider? slider, out ComponentId sliderId))
            {
                slider = new Slider();
                sliderId = b.MountChild(selfId, 1u, 1u, slider);
            }

            MountedSlider = slider;
            slider.Value = Value;
            slider.Min = 0.0;
            slider.Max = 100.0;
            slider.Step = 1.0;
            slider.TestId = "commit-slider";
            slider.ValueChanged = _onChanged;
            slider.ValueCommitted = _onCommitted;
            slider.Style = StyleOverride.None.WithWidth(Dimension.Px(300f));
            b.RenderChild(slider, sliderId, paramsChanged: true);
        }
    }
}
