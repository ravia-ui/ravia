using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c3aMapLibreTier1ComponentTests
{
    private sealed class Tier1Harness : RaviaComponent
    {
        public required MapLibreController Controller { get; init; }
        public bool Interactive { get; set; } = true;
        public bool DragPanEnabled { get; set; } = true;
        public bool ScrollZoomEnabled { get; set; } = true;
        public bool DragRotateEnabled { get; set; } = true;
        public bool DoubleClickZoomEnabled { get; set; } = true;
        public bool TouchZoomRotateEnabled { get; set; } = true;
        public bool ShowNavigationControl { get; set; } = true;
        public bool BindMouseMove { get; set; } = true;
        public bool BindContextMenu { get; set; } = true;
        public bool IncludeMarker { get; set; }
        public bool MountMap { get; set; } = true;
        public bool CallStateHasChangedOnResize { get; set; }

        public int LoadCount;
        public int ResizeCount;
        public MapLibreResizeEvent LastResize;
        public int MoveStartCount;
        public int MoveCount;
        public int MoveEndCount;
        public MapLibreCameraEvent LastMoveEnd;
        public int ZoomStartCount;
        public int ZoomCount;
        public int ZoomEndCount;
        public MapLibreCameraEvent LastZoomEnd;
        public int RotateStartCount;
        public int RotateCount;
        public int RotateEndCount;
        public int PitchStartCount;
        public int PitchCount;
        public int PitchEndCount;
        public int DragStartCount;
        public int DragCount;
        public int DragEndCount;
        public int MouseMoveCount;
        public int MouseEnterCount;
        public int MouseLeaveCount;
        public MapLibrePointerEvent LastMouseLeave;
        public int DoubleClickCount;
        public int ContextMenuCount;
        public MapLibrePointerEvent LastContextMenu;
        public int MapClickCount;

        private readonly RaviaCallback _onLoad;
        private readonly RaviaCallback<MapLibreResizeEvent> _onResize;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMove;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveEnd;
        private readonly RaviaCallback<MapLibreCameraEvent> _onZoomStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onZoom;
        private readonly RaviaCallback<MapLibreCameraEvent> _onZoomEnd;
        private readonly RaviaCallback<MapLibreCameraEvent> _onRotateStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onRotate;
        private readonly RaviaCallback<MapLibreCameraEvent> _onRotateEnd;
        private readonly RaviaCallback<MapLibreCameraEvent> _onPitchStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onPitch;
        private readonly RaviaCallback<MapLibreCameraEvent> _onPitchEnd;
        private readonly RaviaCallback<MapLibrePointerEvent> _onDragStart;
        private readonly RaviaCallback<MapLibrePointerEvent> _onDrag;
        private readonly RaviaCallback<MapLibrePointerEvent> _onDragEnd;
        private readonly RaviaCallback<MapLibrePointerEvent> _onMouseMove;
        private readonly RaviaCallback<MapLibrePointerEvent> _onMouseEnter;
        private readonly RaviaCallback<MapLibrePointerEvent> _onMouseLeave;
        private readonly RaviaCallback<MapLibrePointerEvent> _onDoubleClick;
        private readonly RaviaCallback<MapLibrePointerEvent> _onContextMenu;
        private readonly RaviaCallback<MapLibreTapEvent> _onMapClick;

        public Tier1Harness()
        {
            _onLoad = new RaviaCallback(this, static o => ((Tier1Harness)o).LoadCount++);
            _onResize = new RaviaCallback<MapLibreResizeEvent>(this, static (o, ev) =>
            {
                var self = (Tier1Harness)o;
                self.ResizeCount++;
                self.LastResize = ev;
                if (self.CallStateHasChangedOnResize)
                {
                    self.StateHasChanged();
                }
            });
            _onMoveStart = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).MoveStartCount++);
            _onMove = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).MoveCount++);
            _onMoveEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (o, ev) =>
            {
                var self = (Tier1Harness)o;
                self.MoveEndCount++;
                self.LastMoveEnd = ev;
            });
            _onZoomStart = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).ZoomStartCount++);
            _onZoom = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).ZoomCount++);
            _onZoomEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (o, ev) =>
            {
                var self = (Tier1Harness)o;
                self.ZoomEndCount++;
                self.LastZoomEnd = ev;
            });
            _onRotateStart = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).RotateStartCount++);
            _onRotate = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).RotateCount++);
            _onRotateEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).RotateEndCount++);
            _onPitchStart = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).PitchStartCount++);
            _onPitch = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).PitchCount++);
            _onPitchEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (o, _) => ((Tier1Harness)o).PitchEndCount++);
            _onDragStart = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).DragStartCount++);
            _onDrag = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).DragCount++);
            _onDragEnd = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).DragEndCount++);
            _onMouseMove = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).MouseMoveCount++);
            _onMouseEnter = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).MouseEnterCount++);
            _onMouseLeave = new RaviaCallback<MapLibrePointerEvent>(this, static (o, ev) =>
            {
                var self = (Tier1Harness)o;
                self.MouseLeaveCount++;
                self.LastMouseLeave = ev;
            });
            _onDoubleClick = new RaviaCallback<MapLibrePointerEvent>(this, static (o, _) => ((Tier1Harness)o).DoubleClickCount++);
            _onContextMenu = new RaviaCallback<MapLibrePointerEvent>(this, static (o, ev) =>
            {
                var self = (Tier1Harness)o;
                self.ContextMenuCount++;
                self.LastContextMenu = ev;
            });
            _onMapClick = new RaviaCallback<MapLibreTapEvent>(this, static (o, _) => ((Tier1Harness)o).MapClickCount++);
        }

        public void TriggerRefresh() => StateHasChanged();

        private static readonly RenderFragmentDelegate RenderMarkerDelegate =
            static (object owner, scoped ref FrameBuilder cb, ComponentId ownerId, uint _) =>
                ((Tier1Harness)owner).RenderMarker(ref cb, ownerId);

        private static readonly RenderFragmentDelegate<int> RenderPinButtonDelegate =
            static (object _, scoped ref FrameBuilder mb, ComponentId _, uint _, in int _) =>
            {
                Style btn = Style.Default with
                {
                    Width = Dimension.Px(44f),
                    Height = Dimension.Px(44f),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                _ = mb.OpenButton(in btn, 0u, 77u, InteractionFlags.Clickable | InteractionFlags.Hoverable, 1);
                mb.CloseButton();
            };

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

            MapLibreView v = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId vId);
            v.Controller = Controller;
            v.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            v.Interactive = Interactive;
            v.DragPanEnabled = DragPanEnabled;
            v.ScrollZoomEnabled = ScrollZoomEnabled;
            v.DragRotateEnabled = DragRotateEnabled;
            v.DoubleClickZoomEnabled = DoubleClickZoomEnabled;
            v.TouchZoomRotateEnabled = TouchZoomRotateEnabled;
            v.ShowNavigationControl = ShowNavigationControl;
            v.ShowScaleBar = true;
            v.TestId = "tier1-map";
            v.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            v.OnLoad = _onLoad;
            v.OnResize = _onResize;
            v.OnMoveStart = _onMoveStart;
            v.OnMove = _onMove;
            v.OnMoveEnd = _onMoveEnd;
            v.OnZoomStart = _onZoomStart;
            v.OnZoom = _onZoom;
            v.OnZoomEnd = _onZoomEnd;
            v.OnRotateStart = _onRotateStart;
            v.OnRotate = _onRotate;
            v.OnRotateEnd = _onRotateEnd;
            v.OnPitchStart = _onPitchStart;
            v.OnPitch = _onPitch;
            v.OnPitchEnd = _onPitchEnd;
            v.OnDragStart = _onDragStart;
            v.OnDrag = _onDrag;
            v.OnDragEnd = _onDragEnd;
            v.OnMouseMove = BindMouseMove ? _onMouseMove : default;
            v.OnMouseEnter = _onMouseEnter;
            v.OnMouseLeave = _onMouseLeave;
            v.OnDoubleClick = _onDoubleClick;
            v.OnContextMenu = BindContextMenu ? _onContextMenu : default;
            v.OnMapClick = _onMapClick;
            v.ChildContent = IncludeMarker
                ? new RenderFragment(this, selfId, RenderMarkerDelegate)
                : default;
            b.RenderChild(v, vId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarker(scoped ref FrameBuilder cb, ComponentId ownerId)
        {
            MapMarker m = GetOrMount(ref cb, ownerId, 2u, 2u, static () => new MapMarker(), out ComponentId mId);
            m.Latitude = 50.0647;
            m.Longitude = 19.9450;
            m.Width = 44f;
            m.Height = 44f;
            m.AnchorX = 0.5f;
            m.AnchorY = 0.5f;
            m.Index = 0;
            m.Template = new RenderFragment<int>(this, ownerId, RenderPinButtonDelegate);
            cb.RenderChild(m, mId, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class ScrollParentHarness : RaviaComponent
    {
        public required MapLibreController Controller { get; init; }
        public bool Interactive { get; set; } = true;
        public bool ScrollZoomEnabled { get; set; } = true;
        public float LastScrollDeltaY { get; private set; }

        public void TriggerRefresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style svStyle = Style.Default with
            {
                Width = Dimension.Px(600f),
                Height = Dimension.Px(400f),
                OverflowY = OverflowAxis.Scroll,
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in svStyle, ScrollDirection.Vertical, showScrollbar: true, componentId: selfId.Value, stableKey: 10u, eventSlotId: 1);

            Style col = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(1200f),
            };
            _ = b.OpenBox(in col);
            MapLibreView v = GetOrMount(ref b, selfId, 11u, 11u, static () => new MapLibreView(), out ComponentId vId);
            v.Controller = Controller;
            v.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            v.Interactive = Interactive;
            v.ScrollZoomEnabled = ScrollZoomEnabled;
            v.ShowNavigationControl = false;
            v.ShowScaleBar = false;
            v.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(350f));
            b.RenderChild(v, vId, paramsChanged: false, forceRender: true);
            b.CloseBox();
            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Scroll)
            {
                LastScrollDeltaY += MathF.Abs(e.ScrollDeltaY);
            }
        }
    }

    // Must-Fail #1: 0 B steady-state GC with BOTH <MapLibreView> callbacks AND MapLibreController events subscribed.
    [Fact]
    public async Task M5c3a_SteadyState_Render_Pan_Hover_Events_ZeroGc()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        int ctrlMoveCount = 0;
        int ctrlZoomCount = 0;
        ctrl.MoveStarted += _ => ctrlMoveCount++;
        ctrl.Moved += _ => ctrlMoveCount++;
        ctrl.MoveEnded += _ => ctrlMoveCount++;
        ctrl.ZoomStarted += _ => ctrlZoomCount++;
        ctrl.Zoomed += _ => ctrlZoomCount++;
        ctrl.ZoomEnded += _ => ctrlZoomCount++;

        var root = new Tier1Harness { Controller = ctrl };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Warm up steady-state paths (pointer enter/move, pan, wheel) before measuring.
        await host.MovePointerAsync(300f, 200f);
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(340f, 210f), steps: 3);
        await host.SendWheelAsync(300f, 200f, deltaX: 0f, deltaY: 120f);
        await host.WaitForSettledAsync();

        int demandsBeforeIdle = mock.DemandedFrameCount;
        for (int i = 0; i < 5; i++)
        {
            _ = host.Pump();
        }

        Assert.Equal(demandsBeforeIdle, mock.DemandedFrameCount);

        // Measure direct zero-GC hot path (pointer move + primary drag pan + wheel + frame pump)
        // with BOTH <MapLibreView> RaviaCallback<T> and MapLibreController C# events subscribed.
        var interaction = new InteractionController();
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 300f, 200f);
        int mouseMoveBefore = root.MouseMoveCount;
        int dragBefore = root.DragCount;
        int ctrlMoveBefore = ctrlMoveCount;
        int ctrlZoomBefore = ctrlZoomCount;

        long before = GC.GetAllocatedBytesForCurrentThread();
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 310f, 205f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 320f, 215f);
        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 320f, 215f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 340f, 220f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 225f);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 360f, 225f);
        _ = interaction.HandleScroll(host.Arena, host.ComponentHost, 360f, 225f, 0f, 120f);
        for (int i = 0; i < 6; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
        Assert.True(root.MouseMoveCount - mouseMoveBefore >= 2);
        Assert.True(root.DragCount - dragBefore >= 1);
        Assert.True(ctrlMoveCount - ctrlMoveBefore >= 3);
        Assert.True(ctrlZoomCount - ctrlZoomBefore >= 3);
    }

    // Must-Fail #2: Post-acquire balanced camera lifecycle across drag, wheel, double-tap, FlyTo, CancelAnimations, mount/resize.
    [Fact]
    public async Task M5c3a_CameraLifecycle_PostAcquire_Drag_Wheel_FlyTo_Balanced()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var ctrlEvents = new List<(string Kind, MapCameraChangeOrigin Origin)>();
        ctrl.MoveStarted += e => ctrlEvents.Add(("moveStart", e.Origin));
        ctrl.Moved += e => ctrlEvents.Add(("move", e.Origin));
        ctrl.MoveEnded += e => ctrlEvents.Add(("moveEnd", e.Origin));
        ctrl.ZoomStarted += e => ctrlEvents.Add(("zoomStart", e.Origin));
        ctrl.Zoomed += e => ctrlEvents.Add(("zoom", e.Origin));
        ctrl.ZoomEnded += e => ctrlEvents.Add(("zoomEnd", e.Origin));
        ctrl.RotateStarted += e => ctrlEvents.Add(("rotateStart", e.Origin));
        ctrl.RotateEnded += e => ctrlEvents.Add(("rotateEnd", e.Origin));
        ctrl.PitchStarted += e => ctrlEvents.Add(("pitchStart", e.Origin));
        ctrl.PitchEnded += e => ctrlEvents.Add(("pitchEnd", e.Origin));

        var root = new Tier1Harness { Controller = ctrl };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Initial mount emits OnLoad once and ZERO spurious OnMove* events.
        Assert.True(ctrl.IsLoaded);
        Assert.Equal(1, root.LoadCount);
        Assert.Empty(ctrlEvents);

        // Window resize without camera change emits ZERO spurious OnMove* events.
        await host.SetViewportAsync(700f, 450f);
        await host.WaitForSettledAsync();
        Assert.Empty(ctrlEvents);

        // 1. Primary pan drag: 1 MoveStart -> >=1 Move -> 1 MoveEnd (UserGesture) + balanced OnDrag*.
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(380f, 220f), steps: 5);
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.MoveStartCount);
        Assert.True(root.MoveCount >= 1);
        Assert.Equal(1, root.MoveEndCount);
        Assert.Equal(MapCameraChangeOrigin.UserGesture, root.LastMoveEnd.Origin);
        Assert.Equal(1, root.DragStartCount);
        Assert.True(root.DragCount >= 1);
        Assert.Equal(1, root.DragEndCount);

        // 2. Wheel zoom: UserGesture ZoomStart -> Zoom -> ZoomEnd + MoveStart -> MoveEnd.
        ctrlEvents.Clear();
        await host.SendWheelAsync(300f, 200f, deltaX: 0f, deltaY: 120f);
        await host.WaitForSettledAsync();
        Assert.Contains(("zoomStart", MapCameraChangeOrigin.UserGesture), ctrlEvents);
        Assert.Contains(("zoom", MapCameraChangeOrigin.UserGesture), ctrlEvents);
        Assert.Contains(("zoomEnd", MapCameraChangeOrigin.UserGesture), ctrlEvents);
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveStart"));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveEnd"));

        // 3. Double-tap zoom: UserGesture + OnDoubleClick.
        ctrlEvents.Clear();
        await host.DoubleTapAsync(UiTarget.ByKey("tier1-map"));
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.DoubleClickCount);
        Assert.Contains(("zoomEnd", MapCameraChangeOrigin.UserGesture), ctrlEvents);

        // 4. Programmatic FlyTo: 1 MoveStart -> Moved -> 1 MoveEnd -> MapIdle (with fresh post-acquire camera).
        ctrlEvents.Clear();
        double idleLatObserved = double.NaN;
        ctrl.MapIdle += () =>
        {
            idleLatObserved = ctrl.RenderedCamera.Center.Latitude;
            ctrlEvents.Add(("mapIdle", MapCameraChangeOrigin.Programmatic));
        };
        ctrl.FlyTo(new GeoPoint(48.8566, 2.3522), zoom: 14.0, pitch: 40.0, bearing: 25.0, durationMs: 500);
        await host.WaitForSettledAsync();
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveStart" && e.Origin == MapCameraChangeOrigin.Programmatic));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveEnd" && e.Origin == MapCameraChangeOrigin.Programmatic));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "zoomEnd"));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "rotateEnd"));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "pitchEnd"));
        int moveEndIdx = ctrlEvents.FindIndex(e => e.Kind == "moveEnd");
        int idleIdx = ctrlEvents.FindLastIndex(e => e.Kind == "mapIdle");
        Assert.True(idleIdx > moveEndIdx, $"Expected MapIdle after MoveEnded, order was: {string.Join(", ", ctrlEvents.Select(e => e.Kind))}");
        Assert.InRange(idleLatObserved, 48.85, 48.86);
        Assert.InRange(root.LastMoveEnd.Camera.Center.Latitude, 48.85, 48.86);

        // 5. CancelAnimations closes an open programmatic transition cleanly and leaves zero trailing Move* cycles after settle.
        double latBeforeCancel = ctrl.RenderedCamera.Center.Latitude;
        ctrlEvents.Clear();
        ctrl.EaseTo(new GeoPoint(52.2297, 21.0122), zoom: 11.0, durationMs: 600);
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveStart"));
        ctrl.CancelAnimations();
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveEnd"));
        await host.WaitForSettledAsync();
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveStart"));
        Assert.Equal(1, ctrlEvents.Count(e => e.Kind == "moveEnd"));
        Assert.Equal(latBeforeCancel, ctrl.RenderedCamera.Center.Latitude, precision: 4);
    }

    // Must-Fail #3: Right-click OnContextMenu vs. Right-drag 3D rotate & focus-loss cancel.
    [Fact]
    public async Task M5c3a_RightClick_ContextMenu_Vs_RightDrag_And_FocusLossCancel()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var root = new Tier1Harness { Controller = ctrl, BindContextMenu = true, DragRotateEnabled = true };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        double bearing0 = ctrl.Bearing;
        double pitch0 = ctrl.Pitch;

        // 1. Short right-click (< 4 pt): fires OnContextMenu with valid coordinate, 0° bearing/pitch change.
        await host.ContextMenuAsync(UiTarget.ByKey("tier1-map"));
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.ContextMenuCount);
        Assert.True(root.LastContextMenu.Coordinate.IsFinite);
        Assert.Equal(bearing0, ctrl.Bearing, precision: 3);
        Assert.Equal(pitch0, ctrl.Pitch, precision: 3);

        // 2. Focus-loss during held secondary button: CancelSecondaryPan(isRepeat: true) must NOT fire OnContextMenu!
        await host.SecondaryPointerDownAsync(300f, 200f);
        await host.SimulateWindowResignKeyAsync();
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.ContextMenuCount);

        // 3. Secondary drag (>= 4 pt): rotates bearing & tilts pitch, does NOT fire OnContextMenu or OnDrag*.
        await host.SecondaryDragAsync(new UiPoint(300f, 200f), new UiPoint(360f, 150f), steps: 6);
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.ContextMenuCount);
        Assert.Equal(0, root.DragStartCount);
        Assert.Equal(0, root.DragCount);
        Assert.Equal(0, root.DragEndCount);
        Assert.NotEqual(bearing0, ctrl.Bearing);
        Assert.True(ctrl.Pitch > pitch0);
        Assert.True(root.RotateStartCount >= 1 && root.RotateStartCount == root.RotateEndCount);
        Assert.True(root.PitchStartCount >= 1 && root.PitchStartCount == root.PitchEndCount);

        // 4. With DragRotateEnabled = false, right-click fires OnContextMenu immediately via AcceptsContextMenu.
        root.DragRotateEnabled = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        await host.ContextMenuAsync(UiTarget.ByKey("tier1-map"));
        await host.WaitForSettledAsync();
        Assert.Equal(2, root.ContextMenuCount);
    }

    // Must-Fail #4: Child overlay hover steal, pan-start hover continuity, (0, 0) window-leave fallback, and post-prune OnResize.
    [Fact]
    public async Task M5c3a_Hover_ChildOverlaySteal_PanStart_WindowLeave_And_PostPruneResize()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        int ctrlResizeCount = 0;
        ctrl.Resized += _ => ctrlResizeCount++;

        var root = new Tier1Harness
        {
            Controller = ctrl,
            IncludeMarker = true,
            ShowNavigationControl = true,
            CallStateHasChangedOnResize = true,
        };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Initial layout settle must NOT fire OnResize.
        Assert.Equal(0, root.ResizeCount);
        Assert.Equal(0, ctrlResizeCount);

        // Enter map viewport.
        await host.MovePointerAsync(150f, 150f);
        Assert.Equal(1, root.MouseEnterCount);
        Assert.Equal(0, root.MouseLeaveCount);

        // Hover onto child <MapMarker> button centered at (300, 200): must NOT fire spurious OnMouseLeave!
        await host.MovePointerAsync(300f, 200f);
        Assert.Equal(0, root.MouseLeaveCount);
        Assert.Equal(1, root.MouseEnterCount);

        // Hover onto top-right MapLibreNavigationControl button (~575, 25): must NOT fire spurious OnMouseLeave!
        await host.MovePointerAsync(575f, 25f);
        Assert.Equal(0, root.MouseLeaveCount);

        // Return to map center and start a pan drag: ActivatePan -> CancelPointerPressAndCapture(isGestureTakeover: true)
        // must NOT fire spurious OnMouseLeave!
        await host.MovePointerAsync(200f, 200f);
        await host.DragAsync(new UiPoint(200f, 200f), new UiPoint(260f, 210f), steps: 4);
        await host.WaitForSettledAsync();
        Assert.Equal(0, root.MouseLeaveCount);

        // Real window-exit leave (0, 0): MUST fire OnMouseLeave with cached valid local coordinate!
        await host.LeavePointerAsync();
        Assert.Equal(1, root.MouseLeaveCount);
        Assert.True(root.LastMouseLeave.Coordinate.IsFinite);
        Assert.True(root.LastMouseLeave.ScreenX > 0f);

        // Subsequent viewport resize fires OnResize post-prune (and StateHasChanged() inside handler succeeds cleanly).
        await host.SetViewportAsync(760f, 520f);
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.ResizeCount);
        Assert.Equal(1, ctrlResizeCount);
        Assert.Equal(760f, root.LastResize.Width);
        Assert.Equal(520f, root.LastResize.Height);
    }

    // Must-Fail #5: Interaction toggles block gestures (incl. Shift+Drag), preserve pointer inspection & nav buttons, and bubble wheel scroll.
    [Fact]
    public async Task M5c3a_InteractionToggles_DisableGestures_ShiftDrag_And_BubbleScroll()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var root = new Tier1Harness
        {
            Controller = ctrl,
            Interactive = false,
            ShowNavigationControl = true,
        };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        MapCameraState lockedCam = ctrl.RenderedCamera;

        // Gestures are blocked when Interactive = false.
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(380f, 240f), steps: 4);
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(360f, 160f), KeyModifiers.Shift, steps: 4);
        await host.SendWheelAsync(300f, 200f, deltaX: 0f, deltaY: 200f);
        await host.PinchAsync(new UiPoint(300f, 200f), scaleDelta: 1.5f, steps: 4);
        await host.DoubleTapAsync(UiTarget.ByKey("tier1-map"));
        await host.WaitForSettledAsync();

        Assert.False(ctrl.RenderedCamera.DiffersFrom(in lockedCam));
        Assert.Equal(0, root.DragStartCount);
        // Pointer inspection callbacks (OnDoubleClick, OnMapClick, OnContextMenu) still work!
        Assert.Equal(1, root.DoubleClickCount);
        await host.TapAsync(UiTarget.ByKey("tier1-map"));
        await host.ContextMenuAsync(UiTarget.ByKey("tier1-map"));
        Assert.True(root.MapClickCount >= 1);
        Assert.Equal(1, root.ContextMenuCount);

        // Built-in ShowNavigationControl remains independently interactive when Interactive = false.
        await host.TapAsync(UiTarget.ByKey("maplibre-nav-zoom-in"));
        await host.WaitForSettledAsync();
        Assert.True(ctrl.Zoom > lockedCam.Zoom);

        // Re-enable Interactive, disable DragRotateEnabled only: Shift+Drag must NOT tilt/rotate.
        root.Interactive = true;
        root.DragRotateEnabled = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        double bearingBefore = ctrl.Bearing;
        double pitchBefore = ctrl.Pitch;
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(360f, 150f), KeyModifiers.Shift, steps: 4);
        await host.WaitForSettledAsync();
        Assert.Equal(bearingBefore, ctrl.Bearing, precision: 3);
        Assert.Equal(pitchBefore, ctrl.Pitch, precision: 3);

        // Wheel scroll-bubbling to parent <ScrollView> when ScrollZoomEnabled = false.
        using var scrollMock = new MockMapLibreEngine();
        using var scrollCtrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => scrollMock);
        var scrollRoot = new ScrollParentHarness { Controller = scrollCtrl, Interactive = true, ScrollZoomEnabled = false };
        await using RaviaTestHost scrollHost = RaviaTestHost.Create(
            scrollRoot,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await scrollHost.WaitForSettledAsync();

        double zoomBeforeWheel = scrollCtrl.Zoom;
        await scrollHost.SendWheelAsync(300f, 200f, deltaX: 0f, deltaY: -120f);
        await scrollHost.WaitForSettledAsync();
        Assert.Equal(zoomBeforeWheel, scrollCtrl.Zoom, precision: 4);
        Assert.True(scrollRoot.LastScrollDeltaY > 0f, $"Expected parent <ScrollView> to scroll, got LastScrollDeltaY={scrollRoot.LastScrollDeltaY}.");
    }

    // Must-Fail #6: Bounds partial-update merge, cross-call validation, antimeridian clamping, ClearMaxBounds, GetBoundsAsync & CameraForBoundsAsync.
    [Fact]
    public async Task M5c3a_Bounds_PartialMerge_Validation_Antimeridian_And_Queries()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        // Validation errors
        Assert.Throws<ArgumentException>(() => ctrl.SetBounds(new MapCameraBoundsOptions
        {
            MaxBounds = new GeoBounds(49.0, 14.0, 55.0, 24.5),
            ClearMaxBounds = true,
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 14.0, MaxZoom = 8.0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetBounds(new MapCameraBoundsOptions { MinPitch = 40.0, MaxPitch = 20.0 }));

        // Partial merge across calls + cross-call inversion check
        ctrl.SetBounds(new MapCameraBoundsOptions { MaxZoom = 10.0, MaxPitch = 45.0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 12.0 }));
        ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 5.0 });
        Assert.Equal(5.0, ctrl.ActiveBounds.MinZoom);
        Assert.Equal(10.0, ctrl.ActiveBounds.MaxZoom);
        Assert.Equal(45.0, ctrl.ActiveBounds.MaxPitch);

        // Zoom/pitch clamping applied immediately
        ctrl.JumpTo(new GeoPoint(50.0, 20.0), zoom: 18.0, pitch: 55.0);
        Assert.Equal(10.0, ctrl.Camera.Zoom);
        Assert.Equal(45.0, ctrl.Camera.Pitch);

        // Antimeridian-crossing MaxBounds (Fiji: 175°E .. -175°W) must clamp safely without throwing!
        ctrl.SetBounds(new MapCameraBoundsOptions { MaxBounds = new GeoBounds(-20.0, 175.0, -15.0, -175.0) });
        ctrl.JumpTo(new GeoPoint(-17.5, 178.0), zoom: 7.0);
        Assert.Equal(178.0, ctrl.Camera.Center.Longitude, precision: 3);
        ctrl.JumpTo(new GeoPoint(-17.5, 160.0), zoom: 7.0);
        Assert.Equal(175.0, ctrl.Camera.Center.Longitude, precision: 3);

        // ClearMaxBounds lifts geographic restriction
        ctrl.SetBounds(new MapCameraBoundsOptions { ClearMaxBounds = true, MaxZoom = 18.0 });
        Assert.Null(ctrl.ActiveBounds.MaxBounds);
        ctrl.JumpTo(new GeoPoint(50.0647, 19.9450), zoom: 12.0);
        Assert.Equal(50.0647, ctrl.Camera.Center.Latitude, precision: 4);

        // GetBoundsAsync & CameraForBoundsAsync round-trip + invalid padding check
        var root = new Tier1Harness { Controller = ctrl };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        GeoBounds visible = await ctrl.GetBoundsAsync();
        Assert.True(visible.IsValid);
        Assert.True(visible.MaxLatitude > visible.MinLatitude);

        MapCameraState preview = await ctrl.CameraForBoundsAsync(new GeoBounds(50.04, 19.90, 50.08, 19.98), paddingPt: 24f, maxZoom: 15.0, bearing: 10.0, pitch: 20.0);
        Assert.InRange(preview.Center.Latitude, 50.04, 50.08);
        Assert.InRange(preview.Zoom, 5.0, 15.0);
        Assert.Equal(10.0, preview.Bearing, precision: 3);
        Assert.Equal(20.0, preview.Pitch, precision: 3);

        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.CameraForBoundsAsync(visible, paddingPt: 250f));
    }

    // Must-Fail #7: Runtime layer mutation, feature state (all 4 ID kinds + -0.0), pre-style FIFO queue, CancellationToken & style reload/failure.
    [Fact]
    public async Task M5c3a_RuntimeLayerMutation_FeatureState_PreStyleQueue_And_Cancellation()
    {
        // MapFeatureId structural equality & canonical keys
        Assert.Equal("7", MapFeatureId.FromInt64(7).ToCanonicalKey());
        Assert.Equal("7", MapFeatureId.FromUInt64(7UL).ToCanonicalKey());
        Assert.Equal("7", MapFeatureId.FromDouble(7.0).ToCanonicalKey());
        Assert.Equal("0", MapFeatureId.FromDouble(-0.0).ToCanonicalKey());
        Assert.Equal(MapFeatureId.FromDouble(0.0), MapFeatureId.FromDouble(-0.0));
        Assert.NotEqual(MapFeatureId.FromInt64(7), MapFeatureId.FromString("7"));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapFeatureId.FromDouble(double.NaN));

        // Pre-style FIFO queuing + CancellationToken + flush on CompleteStyleLoad
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);
        ctrl.SetStyleUrl("https://example.com/style.json");

        using var cts = new CancellationTokenSource();
        Task addSrc = ctrl.SetGeoJsonSourceAsync("s1", """{"type":"FeatureCollection","features":[]}""");
        Task addA = ctrl.AddLayerAsync(new MapLayerSpec("layer-a", MapLayerKind.Line, "s1", PaintJson: """{"line-color":"#111111"}"""));
        Task addB = ctrl.AddLayerAsync(new MapLayerSpec("layer-b", MapLayerKind.Line, "s1"));
        Task cancelledOp = ctrl.SetPaintPropertyAsync("layer-a", "line-width", "8", cts.Token);
        cts.Cancel();
        Task setColor = ctrl.SetPaintPropertyAsync("layer-a", "line-color", "\"#EF4444\"");
        Task setVis = ctrl.SetLayerVisibilityAsync("layer-a", false);
        Task setFilter = ctrl.SetLayerFilterAsync("layer-a", """["==","$type","LineString"]""");
        Task moveB = ctrl.MoveLayerAsync("layer-b", "layer-a");
        Task setFs = ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromInt64(42)), """{"hover":true,"score":9}""");
        Task rmFsKey = ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromDouble(42.0)), "score");

        OperationCanceledException oce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledOp);
        Assert.Equal(cts.Token, oce.CancellationToken);

        mock.CompleteStyleLoad();
        mock.DrainEventsOnUiThread();

        await Task.WhenAll(addSrc, addA, addB, setColor, setVis, setFilter, moveB, setFs, rmFsKey);

        Assert.Equal("\"#EF4444\"", await ctrl.GetLayerPropertyAsync("layer-a", "line-color"));
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "line-width"));

        // Reset paint & filter via null
        await ctrl.SetPaintPropertyAsync("layer-a", "line-color", null);
        await ctrl.SetLayerFilterAsync("layer-a", null);
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "line-color"));
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "filter"));

        // Z-order and source listing
        IReadOnlyList<MapStyleLayerInfo> layers = await ctrl.ListLayersAsync();
        Assert.Equal(["layer-b", "layer-a"], layers.Select(l => l.Id).ToArray());
        Assert.False(layers[1].Visible);

        IReadOnlyList<MapStyleSourceInfo> sources = await ctrl.ListSourcesAsync();
        Assert.Single(sources);
        Assert.Equal(MapStyleSourceKind.GeoJson, sources[0].Kind);

        // Feature state canonical match (42 == 42.0 == "42") & key removal + whole source reset
        string fs = await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromString("42")));
        Assert.Contains("\"hover\":true", fs, StringComparison.Ordinal);
        Assert.DoesNotContain("score", fs, StringComparison.Ordinal);

        await ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromUInt64(99UL)), """{"active":1}""");
        await ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1"));
        Assert.Equal("{}", await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromUInt64(99UL))));

        // Validation errors on FeatureState
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1"), "{}"));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1"), stateKey: "hover"));

        // Superseded style load faults stale queued ops cleanly
        ctrl.SetStyleUrl("https://example.com/style-2.json");
        Task staleOp = ctrl.SetLayerVisibilityAsync("layer-a", true);
        ctrl.SetStyleUrl("https://example.com/style-3.json");
        await Assert.ThrowsAsync<InvalidOperationException>(() => staleOp);
    }

    [Fact]
    public async Task M5c3a_UnavailableEngine_Tier1_Methods_FailCleanly()
    {
        var unavailable = new UnavailableMapLibreEngine("test-unavailable");
        using var ctrl = new MapLibreController(engineFactory: _ => unavailable);

        ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 3.0 });
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.GetBoundsAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.CameraForBoundsAsync(new GeoBounds(50.0, 19.0, 51.0, 20.0)));
        Assert.Empty(await ctrl.ListLayersAsync());
        Assert.Empty(await ctrl.ListSourcesAsync());
        Assert.Equal("{}", await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s", MapFeatureId.FromInt64(1))));
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.GetLayerPropertyAsync("l", "line-color"));

        // Pre-cancelled CancellationToken must return canceled tasks instead of DllNotFoundException or empty success.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        CancellationToken canceled = cts.Token;

        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.GetBoundsAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.CameraForBoundsAsync(new GeoBounds(50.0, 19.0, 51.0, 20.0), ct: canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.SetLayerPropertyAsync("l", "line-color", "\"#fff\"", canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.ListLayersAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.ListSourcesAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.GetFeatureStateAsync(new MapFeatureTarget("s", MapFeatureId.FromInt64(1)), canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.QueryRenderedFeaturesAsync(10f, 10f, ct: canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.QueryRenderedFeaturesInBoxAsync(0f, 0f, 20f, 20f, ct: canceled))).CancellationToken);
    }

    [Fact]
    public async Task M5c3a_MidGestureToggle_Pinch_And_MidDragShiftTilt_DoNotWedgeLifecycle()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var moveEndOrigins = new List<MapCameraChangeOrigin>();
        ctrl.MoveEnded += e => moveEndOrigins.Add(e.Origin);

        var root = new Tier1Harness { Controller = ctrl, DragRotateEnabled = true, DragPanEnabled = true, TouchZoomRotateEnabled = true };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // 1. Disable DragRotateEnabled mid-secondary-drag -> must release controller user gesture cleanly.
        await host.SecondaryPointerDownAsync(300f, 200f);
        await host.MovePointerAsync(340f, 180f);
        await host.WaitForSettledAsync();
        root.DragRotateEnabled = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        await host.SimulateWindowResignKeyAsync();
        await host.WaitForSettledAsync();

        moveEndOrigins.Clear();
        ctrl.FlyTo(new GeoPoint(50.08, 19.96), zoom: 13.0, durationMs: 250);
        await host.WaitForSettledAsync();
        Assert.Contains(MapCameraChangeOrigin.Programmatic, moveEndOrigins);

        // 2. Pinch updates and ends cleanly without wedging controller lifecycle.
        root.DragRotateEnabled = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        await host.PinchAsync(new UiPoint(300f, 200f), scaleDelta: 1.5f);
        await host.WaitForSettledAsync();

        // 3. DragPanEnabled=false + DragRotateEnabled=true: start drag without Shift, then hold Shift mid-drag -> UserGesture origin & clean close.
        root.DragPanEnabled = false;
        root.DragRotateEnabled = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        moveEndOrigins.Clear();
        double bearingBefore = ctrl.Bearing;
        var interaction = new InteractionController();
        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 300f, 200f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 315f, 200f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 345f, 185f, KeyModifiers.Shift);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 380f, 170f, KeyModifiers.Shift);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 380f, 170f, KeyModifiers.Shift);
        await host.WaitForSettledAsync();
        Assert.NotEqual(bearingBefore, ctrl.Bearing);
        Assert.Contains(MapCameraChangeOrigin.UserGesture, moveEndOrigins);

        // 4. Unmounting <MapLibreView> mid-drag releases controller user gesture cleanly.
        root.DragPanEnabled = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 300f, 200f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 330f, 210f);
        root.MountMap = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        root.MountMap = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        // Subsequent programmatic FlyTo must still emit Programmatic MoveEnded (not wedged).
        moveEndOrigins.Clear();
        ctrl.FlyTo(new GeoPoint(50.0647, 19.9450), zoom: 12.0, durationMs: 250);
        await host.WaitForSettledAsync();
        Assert.Contains(MapCameraChangeOrigin.Programmatic, moveEndOrigins);
    }

    [Fact]
    public async Task M5c3a_Hover_NavButtonExit_And_DragReleaseOutsideViewport_EmitMouseLeave()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var root = new Tier1Harness { Controller = ctrl, ShowNavigationControl = true };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Enter map -> hover built-in nav button (top-right inside map, ~575, 25) -> leave window directly from nav button.
        await host.MovePointerAsync(300f, 200f);
        Assert.Equal(1, root.MouseEnterCount);
        Assert.Equal(0, root.MouseLeaveCount);

        await host.MovePointerAsync(574f, 24f);
        Assert.Equal(0, root.MouseLeaveCount);

        await host.LeavePointerAsync();
        Assert.Equal(1, root.MouseLeaveCount);

        // Re-entering map fires OnMouseEnter again.
        await host.MovePointerAsync(300f, 200f);
        Assert.Equal(2, root.MouseEnterCount);

        // Drag starting inside map and releasing outside viewport bounds (x = 700 > 600) must fire OnMouseLeave.
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(700f, 200f), steps: 3);
        await host.WaitForSettledAsync();
        Assert.Equal(2, root.MouseLeaveCount);
    }

    [Fact]
    public void M5c3a_MockEngine_StyleFailAndReload_DoesNotWedgeHasPendingWork()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        mock.SetStyleUrl("https://example.com/a.json");
        mock.CompleteStyleLoad();
        Assert.True(mock.HasPendingWork);

        mock.SimulateStyleLoadFailure("network down");
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
        mock.DrainEventsOnUiThread();
        Assert.False(mock.HasPendingWork);

        mock.CompleteStyleLoad();
        mock.SetStyleJson("""{"version":8,"sources":{},"layers":[]}""");
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
        mock.DrainEventsOnUiThread();
        Assert.False(mock.HasPendingWork);
    }

    [Fact]
    public async Task M5c3a_IsolatedToggles_FeatureIdSemantics_LayoutProp_And_AntimeridianBounds()
    {
        // MapFeatureId full value semantics (Equals(object), GetHashCode, operators, ToString, None)
        MapFeatureId none = default;
        MapFeatureId i1 = MapFeatureId.FromInt64(7);
        MapFeatureId i2 = MapFeatureId.FromInt64(7);
        MapFeatureId u1 = MapFeatureId.FromUInt64(7UL);
        MapFeatureId d1 = MapFeatureId.FromDouble(7.0);
        MapFeatureId dNeg0 = MapFeatureId.FromDouble(-0.0);
        MapFeatureId s1 = MapFeatureId.FromString("abc");
        MapFeatureId s2 = MapFeatureId.FromString("abc");
        Assert.False(none.IsValid);
        Assert.Equal(string.Empty, none.ToCanonicalKey());
        Assert.Equal(string.Empty, none.ToString());
        Assert.True(i1 == i2);
        Assert.True(i1 != u1);
        Assert.True(i1.Equals((object)i2));
        Assert.False(i1.Equals((object)"not-id"));
        Assert.Equal(i1.GetHashCode(), i2.GetHashCode());
        Assert.Equal(MapFeatureId.FromDouble(0.0).GetHashCode(), dNeg0.GetHashCode());
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        Assert.Equal("7", i1.ToString());
        Assert.Equal("7", u1.ToString());
        Assert.Equal("7", d1.ToString());
        Assert.Equal("abc", s1.ToString());
        Assert.Throws<ArgumentException>(() => MapFeatureId.FromString(""));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapFeatureId.FromDouble(double.PositiveInfinity));

        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);

        var root = new Tier1Harness
        {
            Controller = ctrl,
            Interactive = true,
            DragPanEnabled = false,
            DoubleClickZoomEnabled = false,
            TouchZoomRotateEnabled = false,
            DragRotateEnabled = false,
        };
        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        GeoPoint center0 = ctrl.Center;
        double zoom0 = ctrl.Zoom;
        await host.DragAsync(new UiPoint(300f, 200f), new UiPoint(380f, 240f), steps: 3);
        await host.WaitForSettledAsync();
        Assert.Equal(center0.Latitude, ctrl.Center.Latitude, precision: 5);

        await host.DoubleTapAsync(UiTarget.ByKey("tier1-map"));
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.DoubleClickCount);
        Assert.Equal(zoom0, ctrl.Zoom, precision: 5);

        await host.PinchAsync(new UiPoint(300f, 200f), scaleDelta: 1.8f);
        await host.WaitForSettledAsync();
        Assert.Equal(zoom0, ctrl.Zoom, precision: 5);

        // Interactive=false keeps OnMouseMove active
        root.Interactive = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        int movesBefore = root.MouseMoveCount;
        await host.MovePointerAsync(310f, 210f);
        Assert.True(root.MouseMoveCount > movesBefore);

        // Layout property mutation, MoveLayer to top (beforeLayerId=null), and RemoveSource clearing feature state
        await ctrl.SetGeoJsonSourceAsync("s-a", """{"type":"FeatureCollection","features":[]}""");
        await ctrl.AddVectorSourceAsync(new MapVectorSourceSpec("v-a", "https://example.com/tiles.json"));
        await ctrl.AddLayerAsync(new MapLayerSpec("l-1", MapLayerKind.Line, "s-a", LayoutJson: """{"line-cap":"butt"}"""));
        await ctrl.AddLayerAsync(new MapLayerSpec("l-2", MapLayerKind.Line, "s-a"));
        await ctrl.SetLayoutPropertyAsync("l-1", "line-cap", "\"round\"");
        Assert.Equal("\"round\"", await ctrl.GetLayerPropertyAsync("l-1", "line-cap"));
        await ctrl.MoveLayerAsync("l-1", beforeLayerId: null);
        IReadOnlyList<MapStyleLayerInfo> reordered = await ctrl.ListLayersAsync();
        Assert.Equal(["l-2", "l-1"], reordered.Select(l => l.Id).ToArray());

        await ctrl.SetFeatureStateAsync(new MapFeatureTarget("s-a", MapFeatureId.FromInt64(1)), """{"sel":true}""");
        await ctrl.RemoveSourceAsync("s-a");
        Assert.Equal("{}", await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s-a", MapFeatureId.FromInt64(1))));
        Assert.Single(await ctrl.ListSourcesAsync()); // v-a remains

        // Antimeridian MaxBounds clamping + ClearMaxBounds
        ctrl.SetBounds(new MapCameraBoundsOptions { MaxBounds = new GeoBounds(-20.0, 170.0, 20.0, -170.0) });
        ctrl.JumpTo(new GeoPoint(0.0, 150.0), zoom: 6.0);
        Assert.Equal(170.0, ctrl.Camera.Center.Longitude, precision: 3);
        ctrl.JumpTo(new GeoPoint(0.0, -150.0), zoom: 6.0);
        Assert.Equal(-170.0, ctrl.Camera.Center.Longitude, precision: 3);
        ctrl.SetBounds(new MapCameraBoundsOptions { ClearMaxBounds = true });
        ctrl.JumpTo(new GeoPoint(0.0, 150.0), zoom: 6.0);
        Assert.Equal(150.0, ctrl.Camera.Center.Longitude, precision: 3);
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
