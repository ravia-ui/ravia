using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c3cMapLibreTier3ComponentTests
{
    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count;
        public void OnObservableChanged() => Count++;
    }

    private sealed class Tier3Harness : RaviaComponent
    {
        public required MapLibreController Controller { get; set; }
        public bool Interactive { get; set; } = true;
        public bool DragPanEnabled { get; set; } = true;
        public bool DragRotateEnabled { get; set; } = true;
        public bool ScrollZoomEnabled { get; set; } = true;
        public bool InertiaEnabled { get; set; } = true;
        public MapInertiaOptions? InertiaOptions { get; set; }
        public bool KeyboardEnabled { get; set; } = true;
        public float KeyboardPanStepPt { get; set; } = 100f;

        public bool BindMapClick { get; set; }
        public bool OpenPopupOnMapClick { get; set; }
        public bool MountPopup { get; set; } = true;
        public bool PopupOpen { get; set; } = true;
        public bool UnmountPopupOnClose { get; set; }
        public double PopupLat { get; set; } = 50.0647;
        public double PopupLon { get; set; } = 19.9450;
        public MapPopupAnchor PopupAnchor { get; set; } = MapPopupAnchor.Auto;
        public bool PopupShowTip { get; set; } = true;
        public bool PopupShowCloseButton { get; set; } = true;
        public bool PopupCloseOnMapClick { get; set; } = true;
        public bool PopupCloseOnEscape { get; set; } = true;
        public string? PopupTestId { get; set; } = "tier3-popup";
        public bool BindOfflineCallbacks { get; set; } = true;

        public int MapClickCount;
        public int PopupCloseCount;
        public int MoveStartCount;
        public int MoveCount;
        public int MoveEndCount;
        public int MapIdleCount;
        public int OfflineStatusEventCount;
        public int OfflineErrorEventCount;
        public MapOfflineRegionStatusEvent LastOfflineStatusEvent;
        public MapOfflineRegionErrorEvent LastOfflineErrorEvent;
        public readonly List<string> LifecycleLog = [];

        private readonly RaviaCallback<MapLibreTapEvent> _onMapClick;
        private readonly RaviaCallback _onPopupClose;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveStart;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMove;
        private readonly RaviaCallback<MapLibreCameraEvent> _onMoveEnd;
        private readonly RaviaCallback _onMapIdle;
        private readonly RaviaCallback<MapOfflineRegionStatusEvent> _onOfflineStatus;
        private readonly RaviaCallback<MapOfflineRegionErrorEvent> _onOfflineError;

        private static readonly RenderFragmentDelegate RenderPopupOverlayDelegate =
            static (object owner, scoped ref FrameBuilder cb, ComponentId ownerId, uint _) =>
                ((Tier3Harness)owner).RenderPopupOverlay(ref cb, ownerId);

        private static readonly RenderFragmentDelegate RenderPopupContentDelegate =
            static (object _, scoped ref FrameBuilder pb, ComponentId _, uint _) =>
            {
                Style box = Style.Default with
                {
                    Width = Dimension.Px(140f),
                    Height = Dimension.Px(48f),
                };
                _ = pb.OpenBox(in box);
                Style textStyle = Style.Default;
                _ = pb.Text(in textStyle, "Krakow Popup"u8);
                pb.CloseBox();
            };

        public Tier3Harness()
        {
            _onMapClick = new RaviaCallback<MapLibreTapEvent>(this, static (c, ev) =>
            {
                var h = (Tier3Harness)c;
                h.MapClickCount++;
                h.LifecycleLog.Add("MapClick");
                if (h.OpenPopupOnMapClick)
                {
                    h.PopupLat = ev.Coordinate.Latitude;
                    h.PopupLon = ev.Coordinate.Longitude;
                    h.PopupOpen = true;
                    h.StateHasChanged();
                }
            });
            _onPopupClose = new RaviaCallback(this, static c =>
            {
                var h = (Tier3Harness)c;
                h.PopupCloseCount++;
                h.LifecycleLog.Add("PopupClose");
                h.PopupOpen = false;
                if (h.UnmountPopupOnClose)
                {
                    h.MountPopup = false;
                }

                h.StateHasChanged();
            });
            _onMoveStart = new RaviaCallback<MapLibreCameraEvent>(this, static (c, ev) =>
            {
                var h = (Tier3Harness)c;
                h.MoveStartCount++;
                h.LifecycleLog.Add($"MoveStart:{ev.Origin}");
            });
            _onMove = new RaviaCallback<MapLibreCameraEvent>(this, static (c, _) =>
            {
                ((Tier3Harness)c).MoveCount++;
            });
            _onMoveEnd = new RaviaCallback<MapLibreCameraEvent>(this, static (c, ev) =>
            {
                var h = (Tier3Harness)c;
                h.MoveEndCount++;
                h.LifecycleLog.Add($"MoveEnd:{ev.Origin}");
            });
            _onMapIdle = new RaviaCallback(this, static c =>
            {
                var h = (Tier3Harness)c;
                h.MapIdleCount++;
                h.LifecycleLog.Add("MapIdle");
            });
            _onOfflineStatus = new RaviaCallback<MapOfflineRegionStatusEvent>(this, static (c, ev) =>
            {
                var h = (Tier3Harness)c;
                h.OfflineStatusEventCount++;
                h.LastOfflineStatusEvent = ev;
            });
            _onOfflineError = new RaviaCallback<MapOfflineRegionErrorEvent>(this, static (c, ev) =>
            {
                var h = (Tier3Harness)c;
                h.OfflineErrorEventCount++;
                h.LastOfflineErrorEvent = ev;
            });
        }

        public void TriggerRefresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            MapLibreView map = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId mapId);
            map.Controller = Controller;
            map.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            map.Interactive = Interactive;
            map.DragPanEnabled = DragPanEnabled;
            map.DragRotateEnabled = DragRotateEnabled;
            map.ScrollZoomEnabled = ScrollZoomEnabled;
            map.InertiaEnabled = InertiaEnabled;
            map.InertiaOptions = InertiaOptions;
            map.KeyboardEnabled = KeyboardEnabled;
            map.KeyboardPanStepPt = KeyboardPanStepPt;
            map.OnMapClick = BindMapClick ? _onMapClick : default;
            map.OnMoveStart = _onMoveStart;
            map.OnMove = _onMove;
            map.OnMoveEnd = _onMoveEnd;
            map.OnMapIdle = _onMapIdle;
            map.OnOfflineRegionStatusChanged = BindOfflineCallbacks ? _onOfflineStatus : default;
            map.OnOfflineRegionError = BindOfflineCallbacks ? _onOfflineError : default;
            map.TestId = "tier3-map";
            map.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            map.ChildContent = MountPopup
                ? new RenderFragment(this, selfId, RenderPopupOverlayDelegate)
                : default;
            b.RenderChild(map, mapId, paramsChanged: true, forceRender: true);
        }

        private void RenderPopupOverlay(scoped ref FrameBuilder cb, ComponentId ownerId)
        {
            MapPopup popup = GetOrMount(ref cb, ownerId, 2u, 2u, static () => new MapPopup(), out ComponentId popupId);
            popup.Latitude = PopupLat;
            popup.Longitude = PopupLon;
            popup.IsOpen = PopupOpen;
            popup.Anchor = PopupAnchor;
            popup.ShowTip = PopupShowTip;
            popup.ShowCloseButton = PopupShowCloseButton;
            popup.CloseOnMapClick = PopupCloseOnMapClick;
            popup.CloseOnEscape = PopupCloseOnEscape;
            popup.OnClose = _onPopupClose;
            popup.TestId = PopupTestId;
            popup.AriaLabel = "Selected landmark";
            popup.ChildContent = new RenderFragment(this, ownerId, RenderPopupContentDelegate);
            cb.RenderChild(popup, popupId, paramsChanged: true, forceRender: true);
        }
    }

    private sealed class ZeroGcHarness : RaviaComponent
    {
        public required MapLibreController Controller { get; set; }
        public int MoveCount;
        public int OfflineStatusCount;

        private readonly RaviaCallback<MapLibreCameraEvent> _onMove;
        private readonly RaviaCallback<MapOfflineRegionStatusEvent> _onOfflineStatus;
        private readonly RaviaCallback<MapOfflineRegionErrorEvent> _onOfflineError;

        private static readonly RenderFragmentDelegate RenderPopupOverlayDelegate =
            static (object owner, scoped ref FrameBuilder cb, ComponentId ownerId, uint _) =>
                ((ZeroGcHarness)owner).RenderPopup(ref cb, ownerId);

        private static readonly RenderFragmentDelegate RenderPopupBodyDelegate =
            static (object _, scoped ref FrameBuilder pb, ComponentId _, uint _) =>
            {
                Style box = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
                _ = pb.OpenBox(in box);
                Style textStyle = Style.Default;
                _ = pb.Text(in textStyle, "Zero GC"u8);
                pb.CloseBox();
            };

        public ZeroGcHarness()
        {
            _onMove = new RaviaCallback<MapLibreCameraEvent>(this, static (c, _) => ((ZeroGcHarness)c).MoveCount++);
            _onOfflineStatus = new RaviaCallback<MapOfflineRegionStatusEvent>(this, static (c, _) => ((ZeroGcHarness)c).OfflineStatusCount++);
            _onOfflineError = new RaviaCallback<MapOfflineRegionErrorEvent>(this, static (_, _) => { });
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            MapLibreView map = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId mapId);
            map.Controller = Controller;
            map.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            map.InertiaEnabled = true;
            map.KeyboardEnabled = true;
            map.OnMove = _onMove;
            map.OnOfflineRegionStatusChanged = _onOfflineStatus;
            map.OnOfflineRegionError = _onOfflineError;
            map.TestId = "zerogc-map";
            map.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Percent(100f));
            map.ChildContent = new RenderFragment(this, selfId, RenderPopupOverlayDelegate);
            b.RenderChild(map, mapId, paramsChanged: true, forceRender: true);
        }

        private void RenderPopup(scoped ref FrameBuilder cb, ComponentId ownerId)
        {
            MapPopup popup = GetOrMount(ref cb, ownerId, 2u, 2u, static () => new MapPopup(), out ComponentId popupId);
            popup.Latitude = 50.0647;
            popup.Longitude = 19.9450;
            popup.IsOpen = true;
            popup.CloseOnMapClick = false;
            popup.TestId = "zerogc-popup";
            popup.ChildContent = new RenderFragment(this, ownerId, RenderPopupBodyDelegate);
            cb.RenderChild(popup, popupId, paramsChanged: true, forceRender: true);
        }
    }

    private static void PumpUntilIdle(RaviaTestHost host, MockMapLibreEngine mock, int maxFrames = 40)
    {
        for (int i = 0; i < maxFrames; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
            if (!mock.IsTimedDeltaAnimating && !mock.HasPendingWork)
            {
                break;
            }
        }
    }

    private static async Task<UiRect> GetRequiredBoundsAsync(RaviaTestHost host, string testId)
    {
        UiElementRef? el = await host.FindByKeyAsync(testId);
        Assert.NotNull(el);
        return el.ClippedBounds;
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

    // Must-Fail #1: Steady-state 0 B GC with open <MapPopup>, InertiaEnabled, KeyboardEnabled,
    // offline callbacks bound, pan + fling settle, keyboard arrow pan, and 0 idle demands.
    [Fact]
    public async Task M5c3c_SteadyState_Popup_Inertia_Keyboard_ZeroGc_And_ZeroIdleDemands()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        var root = new ZeroGcHarness { Controller = ctrl };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Warm up pan + fling, keyboard focus + arrow pan, and popup projection before measuring GC.
        var interaction = new InteractionController();
        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 320f, 240f);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 320f, 240f);
        _ = host.Pump();

        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 215f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 265f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 330f, 240f);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 330f, 240f);
        PumpUntilIdle(host, mock);

        _ = interaction.HandleKeyDown(host.Arena, host.ComponentHost, KeyCode.Right, KeyModifiers.None);
        PumpUntilIdle(host, mock);

        // Verify true 0.0% idle CPU once settled.
        int demandsBeforeIdle = mock.DemandedFrameCount;
        for (int i = 0; i < 10; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
        }

        Assert.Equal(demandsBeforeIdle, mock.DemandedFrameCount);

        int movesBefore = root.MoveCount;

        // Measure steady-state GC across pan drag + fling settle + keyboard arrow pan + <MapPopup> GPU reposition.
        long before = GC.GetAllocatedBytesForCurrentThread();

        _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 220f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 235f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 290f, 240f);
        _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 240f);
        _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 360f, 240f);
        for (int i = 0; i < 14; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
        }

        _ = interaction.HandleKeyDown(host.Arena, host.ComponentHost, KeyCode.Left, KeyModifiers.None);
        for (int i = 0; i < 14; i++)
        {
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);
            _ = host.Pump();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
        Assert.True(root.MoveCount > movesBefore);
    }

    // Must-Fail #4: Kinetic pan fling inertia, unbroken MoveStart/Move/MoveEnd (Origin=UserGesture) -> MapIdle,
    // cancelled drag, slow drag, stop-and-hold (>100 ms), PointerDown cancel without OnMapClick,
    // mid-glide DragPanEnabled=false cancel, and InertiaEnabled=false.
    [Fact]
    public async Task M5c3c_KineticPanInertia_Lifecycle_HoldGuard_And_Cancellation()
    {
        long fakeTicks = Stopwatch.Frequency * 10L;
        MapLibreView.TimestampProviderForTesting = () => fakeTicks;
        try
        {
            using var mock = new MockMapLibreEngine();
            using var ctrl = new MapLibreController(
                center: new GeoPoint(50.0647, 19.9450),
                zoom: 12.0,
                engineFactory: _ => mock);

            var root = new Tier3Harness
            {
                Controller = ctrl,
                BindMapClick = false, // Verify PointerDown cancel works even without OnMapClick!
                MountPopup = false,
                InertiaEnabled = true,
            };

            await using RaviaTestHost host = RaviaTestHost.Create(
                root,
                new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
            await host.WaitForSettledAsync();

            var interaction = new InteractionController();

            // 1. Fast primary drag with >= 2 post-slop PointerMove updates so Velocity is non-zero.
            root.LifecycleLog.Clear();
            root.MoveStartCount = 0;
            root.MoveEndCount = 0;
            root.MapIdleCount = 0;

            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 212f, 240f); // crosses slop
            fakeTicks += Stopwatch.Frequency / 100; // +10 ms
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 260f, 240f); // post-slop #1
            fakeTicks += Stopwatch.Frequency / 100; // +10 ms
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 340f, 240f); // post-slop #2 (high vel)
            double lonAtLift = ctrl.RenderedCamera.Center.Longitude;
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 340f, 240f);
            _ = host.ComponentHost.TickGpuViewports(1f / 60f);

            // Must still be gliding with unbroken UserGesture lifecycle (no premature MoveEnd at lift).
            Assert.True(mock.IsTimedDeltaAnimating, "Fast fling should trigger timed-delta inertia glide.");
            Assert.Equal(1, root.MoveStartCount);
            Assert.Equal(0, root.MoveEndCount);

            PumpUntilIdle(host, mock);

            Assert.False(mock.IsTimedDeltaAnimating);
            Assert.True(ctrl.RenderedCamera.Center.Longitude < lonAtLift - 0.001, "Inertia glide must move camera further after pointer lift.");
            Assert.Equal(1, root.MoveStartCount);
            Assert.Equal(1, root.MoveEndCount);
            Assert.Contains("MoveStart:UserGesture", root.LifecycleLog);
            Assert.Contains("MoveEnd:UserGesture", root.LifecycleLog);
            Assert.True(root.MapIdleCount >= 1);

            // 2. Stop-and-hold (> 100 ms pause before lift) suppresses inertia.
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 215f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 280f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 350f, 240f);
            fakeTicks += Stopwatch.Frequency / 4; // +250 ms hold!
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 350f, 240f);
            Assert.False(mock.IsTimedDeltaAnimating, "Stop-and-hold > 100 ms must NOT trigger inertia.");
            PumpUntilIdle(host, mock);

            // 3. Slow drag (< MinSpeed) suppresses inertia.
            root.InertiaOptions = new MapInertiaOptions(MinSpeed: 50000f);
            root.TriggerRefresh();
            _ = host.Pump();
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 212f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 220f, 240f);
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 220f, 240f);
            Assert.False(mock.IsTimedDeltaAnimating, "Slow drag below MinSpeed must NOT trigger inertia.");
            root.InertiaOptions = null;
            root.TriggerRefresh();
            _ = host.Pump();

            // 4. Cancelled drag (PanEnd with isRepeat / cancelled) suppresses inertia.
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 212f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 280f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 240f);
            _ = interaction.HandlePointerCancel(host.ComponentHost);
            Assert.False(mock.IsTimedDeltaAnimating, "Cancelled drag must NOT trigger inertia.");
            PumpUntilIdle(host, mock);

            // 5. Subsequent PointerDown cancels active glide immediately even when OnMapClick is NOT bound.
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 215f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 280f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 240f);
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 360f, 240f);
            Assert.True(mock.IsTimedDeltaAnimating);
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 320f, 240f);
            Assert.False(mock.IsTimedDeltaAnimating, "PointerDown must cancel active inertia glide immediately.");
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 320f, 240f);
            PumpUntilIdle(host, mock);

            // 6. Mid-glide DragPanEnabled=false cancels active glide on re-render.
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 215f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 280f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 240f);
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 360f, 240f);
            Assert.True(mock.IsTimedDeltaAnimating);
            root.DragPanEnabled = false;
            root.TriggerRefresh();
            _ = host.Pump();
            Assert.False(mock.IsTimedDeltaAnimating, "Disabling DragPanEnabled mid-glide must cancel inertia.");
            root.DragPanEnabled = true;

            // 7. InertiaEnabled=false suppresses glide.
            root.InertiaEnabled = false;
            root.TriggerRefresh();
            _ = host.Pump();
            _ = interaction.HandlePointerDown(host.Arena, host.ComponentHost, 200f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 215f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 280f, 240f);
            _ = interaction.HandlePointerMove(host.Arena, host.ComponentHost, 360f, 240f);
            _ = interaction.HandlePointerUp(host.Arena, host.ComponentHost, 360f, 240f);
            Assert.False(mock.IsTimedDeltaAnimating, "InertiaEnabled=false must suppress glide.");
        }
        finally
        {
            MapLibreView.TimestampProviderForTesting = null;
        }
    }

    // Must-Fail #5: Keyboard navigation arrow signs (Right=East, Left=West, Down=South, Up=North),
    // Equal/Minus (+Shift zoom), Shift+Arrows (bearing/pitch), Escape, Ctrl/Alt/Meta ignored,
    // interaction toggles respected, and Enter/Space never firing a bogus OnMapClick.
    [Fact]
    public async Task M5c3c_KeyboardNavigation_Signs_Modifiers_Toggles_And_NoBogusClick()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0, 20.0),
            zoom: 10.0,
            pitch: 20.0,
            bearing: 0.0,
            engineFactory: _ => mock);

        var root = new Tier3Harness
        {
            Controller = ctrl,
            BindMapClick = true,
            MountPopup = false,
            KeyboardEnabled = true,
            KeyboardPanStepPt = 100f,
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // Click map once to give it keyboard focus.
        await host.TapAsync(UiTarget.At(320f, 240f));
        int clicksAfterFocus = root.MapClickCount;
        Assert.Equal(1, clicksAfterFocus);

        // Press Enter and Space while focused -> MUST NOT fire OnMapClick!
        await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None);
        await host.SendKeyAsync(KeyCode.Space, KeyModifiers.None);
        Assert.Equal(clicksAfterFocus, root.MapClickCount);

        // Right arrow -> pans East (Longitude increases, PanX < 0).
        double lon0 = ctrl.RenderedCamera.Center.Longitude;
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.True(ctrl.RenderedCamera.Center.Longitude > lon0 + 0.001, "Right arrow must pan East (higher longitude).");

        // Left arrow -> pans West (Longitude decreases).
        double lon1 = ctrl.RenderedCamera.Center.Longitude;
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.True(ctrl.RenderedCamera.Center.Longitude < lon1 - 0.001, "Left arrow must pan West (lower longitude).");

        // Down arrow -> pans South (Latitude decreases, PanY < 0).
        double lat0 = ctrl.RenderedCamera.Center.Latitude;
        await host.SendKeyAsync(KeyCode.Down, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.True(ctrl.RenderedCamera.Center.Latitude < lat0 - 0.001, "Down arrow must pan South (lower latitude).");

        // Up arrow -> pans North (Latitude increases).
        double lat1 = ctrl.RenderedCamera.Center.Latitude;
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.True(ctrl.RenderedCamera.Center.Latitude > lat1 + 0.001, "Up arrow must pan North (higher latitude).");

        // Equal / Shift+Equal / Minus / Shift+Minus zoom.
        double z0 = ctrl.RenderedCamera.Zoom;
        await host.SendKeyAsync(KeyCode.Equal, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Zoom, z0 + 0.9, z0 + 1.1);

        await host.SendKeyAsync(KeyCode.Equal, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Zoom, z0 + 2.9, z0 + 3.1);

        await host.SendKeyAsync(KeyCode.Minus, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Zoom, z0 + 0.9, z0 + 1.1);

        await host.SendKeyAsync(KeyCode.Minus, KeyModifiers.None);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Zoom, z0 - 0.1, z0 + 0.1);

        // Shift+Right/Left bearing, Shift+Up/Down pitch.
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Bearing, 14.5, 15.5);

        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Bearing, -0.5, 0.5);

        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Pitch, 29.5, 30.5);

        await host.SendKeyAsync(KeyCode.Down, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.InRange(ctrl.RenderedCamera.Pitch, 19.5, 20.5);

        // Ctrl/Alt/Meta combos are ignored.
        MapCameraState camBeforeMods = ctrl.RenderedCamera;
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Control);
        await host.SendKeyAsync(KeyCode.Equal, KeyModifiers.Meta);
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Alt);
        PumpUntilIdle(host, mock);
        Assert.Equal(camBeforeMods, ctrl.RenderedCamera);

        // Escape cancels active camera animation.
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.None);
        Assert.True(mock.IsTimedDeltaAnimating);
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None);
        Assert.False(mock.IsTimedDeltaAnimating);

        // Interaction toggles respected (DragPanEnabled=false, ScrollZoomEnabled=false, DragRotateEnabled=false, KeyboardEnabled=false).
        root.DragPanEnabled = false;
        root.ScrollZoomEnabled = false;
        root.DragRotateEnabled = false;
        root.TriggerRefresh();
        _ = host.Pump();
        MapCameraState camLocked = ctrl.RenderedCamera;
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.None);
        await host.SendKeyAsync(KeyCode.Equal, KeyModifiers.None);
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Shift);
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Shift);
        PumpUntilIdle(host, mock);
        Assert.Equal(camLocked, ctrl.RenderedCamera);
    }

    // Must-Fail #8: <MapPopup> GPU VisualEffect positioning (0 relayouts on pan), auto-flip Bottom<->Top,
    // explicit anchors, horizontal clamping, interior click swallow, CloseOnMapClick without OnMapClick,
    // CloseOnMapClick ordering before OnMapClick, re-entrant unmount in OnClose, Escape from map & close button,
    // and Globe far-hemisphere occlusion culling.
    [Fact]
    public async Task M5c3c_MapPopup_Flip_Clamp_ClickSwallow_CloseOrdering_Escape_And_GlobeOcclusion()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        var root = new Tier3Harness
        {
            Controller = ctrl,
            BindMapClick = false, // Verify CloseOnMapClick works when OnMapClick is NOT bound!
            MountPopup = true,
            PopupOpen = true,
            PopupLat = 50.0647,
            PopupLon = 19.9450,
            PopupAnchor = MapPopupAnchor.Auto,
        };

        await using RaviaTestHost host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        // 1. Centered popup renders above center point (Bottom anchor: bottom edge above y=240).
        UiElementRef? popupBeforePan = await host.FindByKeyAsync("tier3-popup");
        Assert.NotNull(popupBeforePan);
        UiRect centerBox = popupBeforePan.ClippedBounds;
        Assert.True(centerBox.Width > 50f && centerBox.Height > 20f);
        Assert.True(centerBox.Y + centerBox.Height <= 240f, $"Auto anchor at center should sit above anchor y=240, got bottom={centerBox.Y + centerBox.Height}");

        // 1b. Panning map while popup is open repositions via GPU VisualEffect with 0 relayouts (raw layout Bounds unchanged).
        UiRect rawLayoutBeforePan = popupBeforePan.Bounds;
        await host.DragAsync(new UiPoint(80f, 400f), new UiPoint(140f, 400f), steps: 3);
        PumpUntilIdle(host, mock);
        UiElementRef? popupAfterPan = await host.FindByKeyAsync("tier3-popup");
        Assert.NotNull(popupAfterPan);
        Assert.Equal(rawLayoutBeforePan, popupAfterPan.Bounds);
        Assert.True(popupAfterPan.ClippedBounds.X > centerBox.X + 10f, "Panning right must shift GPU-projected popup right without relayout.");
        // Restore camera back to Kraków center for subsequent interior-click/edge checks.
        ctrl.JumpTo(new GeoPoint(50.0647, 19.9450), zoom: 12.0);
        PumpUntilIdle(host, mock);
        centerBox = await GetRequiredBoundsAsync(host, "tier3-popup");

        // 2. Interior click on popup card swallows click and does NOT close popup.
        await host.TapAsync(UiTarget.At(centerBox.X + (centerBox.Width * 0.3f), centerBox.Y + (centerBox.Height * 0.5f)));
        Assert.True(root.PopupOpen);
        Assert.Equal(0, root.PopupCloseCount);

        // 3. Auto-flip: move popup anchor near top edge -> flips below anchor (Top anchor).
        GeoPoint topEdgeGeo = mock.Unproject(320f, 18f);
        root.PopupLat = topEdgeGeo.Latitude;
        root.PopupLon = topEdgeGeo.Longitude;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        UiRect flippedBox = await GetRequiredBoundsAsync(host, "tier3-popup");
        Assert.True(flippedBox.Y >= 18f, $"Near top edge, Auto anchor should flip below y=18, got Y={flippedBox.Y}");

        // 4. Horizontal clamping near left and right edges within EdgeMargin (12 pt).
        GeoPoint leftEdgeGeo = mock.Unproject(4f, 240f);
        root.PopupLat = leftEdgeGeo.Latitude;
        root.PopupLon = leftEdgeGeo.Longitude;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        UiRect leftClamped = await GetRequiredBoundsAsync(host, "tier3-popup");
        Assert.True(leftClamped.X >= 11.5f, $"Expected left edge clamp >= 12, got {leftClamped.X}");

        GeoPoint rightEdgeGeo = mock.Unproject(636f, 240f);
        root.PopupLat = rightEdgeGeo.Latitude;
        root.PopupLon = rightEdgeGeo.Longitude;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        UiRect rightClamped = await GetRequiredBoundsAsync(host, "tier3-popup");
        Assert.True(rightClamped.X + rightClamped.Width <= 628.5f, $"Expected right edge clamp <= 628, got {rightClamped.X + rightClamped.Width}");

        // Exercise explicit Left / Right / Top / Bottom anchors too.
        root.PopupLat = 50.0647;
        root.PopupLon = 19.9450;
        foreach (MapPopupAnchor anchor in new[] { MapPopupAnchor.Left, MapPopupAnchor.Right, MapPopupAnchor.Top, MapPopupAnchor.Bottom })
        {
            root.PopupAnchor = anchor;
            root.TriggerRefresh();
            _ = host.Pump();
            Assert.NotNull(await host.FindByKeyAsync("tier3-popup"));
        }

        root.PopupAnchor = MapPopupAnchor.Auto;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        // 5. Clicking outside on the map closes popup even when OnMapClick is NOT bound!
        await host.TapAsync(UiTarget.At(40f, 440f));
        Assert.False(root.PopupOpen);
        Assert.Equal(1, root.PopupCloseCount);

        // 6. CloseOnMapClick runs BEFORE OnMapClick so OnMapClick can re-open popup at new spot!
        root.BindMapClick = true;
        root.OpenPopupOnMapClick = true;
        root.PopupOpen = true;
        root.LifecycleLog.Clear();
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.At(40f, 440f));
        Assert.True(root.PopupOpen, "OnMapClick runs AFTER CloseOnMapClick and should keep the newly opened popup open.");
        int idxClose = root.LifecycleLog.IndexOf("PopupClose");
        int idxClick = root.LifecycleLog.IndexOf("MapClick");
        Assert.True(idxClose >= 0 && idxClick > idxClose, $"Expected PopupClose before MapClick, log=[{string.Join(", ", root.LifecycleLog)}]");
        root.OpenPopupOnMapClick = false;

        // 7. Close button click closes popup.
        root.PopupLat = 50.0647;
        root.PopupLon = 19.9450;
        root.PopupOpen = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("tier3-popup-close"));
        Assert.False(root.PopupOpen);

        // 8. Escape from <MapLibreView> focus closes popup, AND Escape while close button has focus closes popup.
        root.PopupOpen = true;
        root.PopupCloseOnMapClick = false;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        await host.TapAsync(UiTarget.At(40f, 440f)); // focuses map without closing
        Assert.True(root.PopupOpen);
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None);
        Assert.False(root.PopupOpen);

        // Focus popup close button via Tab and close via Escape.
        root.PopupOpen = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None);
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None);
        Assert.False(root.PopupOpen);

        // 9. Re-entrant unmount inside OnClose does not throw or corrupt popup host.
        root.PopupOpen = true;
        root.PopupCloseOnMapClick = true;
        root.UnmountPopupOnClose = true;
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        await host.TapAsync(UiTarget.At(40f, 440f));
        Assert.False(root.MountPopup);
        Assert.Null(await host.FindByKeyAsync("tier3-popup"));

        // 10. Globe far-hemisphere occlusion culls <MapPopup>.
        root.MountPopup = true;
        root.UnmountPopupOnClose = false;
        root.PopupOpen = true;
        root.PopupLat = -50.0647;
        root.PopupLon = -160.0550; // antipode of Kraków
        ctrl.SetProjection(MapProjectionKind.Globe);
        ctrl.JumpTo(new GeoPoint(50.0647, 19.9450), zoom: 2.0);
        root.TriggerRefresh();
        await host.WaitForSettledAsync();
        Assert.Null(await host.FindByKeyAsync("tier3-popup"));
    }

    // Mock offline region lifecycle, cache DB ops, isolated network status, events with 0 idle demands,
    // 3D raster-DEM/terrain/sky/light pre-style buffering & style switch, and validation edge cases.
    [Fact]
    public async Task M5c3c_MockEngine_OfflineRegions_Cache_Network_And_TerrainSkyLight()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        // Isolated network status per mock engine.
        Assert.Equal(MapNetworkStatus.Online, ctrl.GetNetworkStatus());
        ctrl.SetNetworkStatus(MapNetworkStatus.Offline);
        Assert.Equal(MapNetworkStatus.Offline, ctrl.GetNetworkStatus());
        ctrl.SetNetworkStatus(MapNetworkStatus.Online);
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetNetworkStatus((MapNetworkStatus)99));

        // Validation checks for MapOfflineRegionDefinition.
        var bounds = new GeoBounds(50.0, 19.8, 50.1, 20.0);
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromBounds("", bounds));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, minZoom: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, minZoom: 5, maxZoom: 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, pixelRatio: 0f));
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromGeometry("https://s", "[]"));
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromGeometry("https://s", ""));

        MapOfflineRegionDefinition pyramidDef = MapOfflineRegionDefinition.FromBounds(
            MapLibreStylePresets.SpotgideStyleUrl, bounds, minZoom: 10, maxZoom: 14, pixelRatio: 2f, includeIdeographs: true);
        MapOfflineRegionDefinition geomDef = MapOfflineRegionDefinition.FromGeometry(
            MapLibreStylePresets.SpotgideStyleUrl,
            """{"type":"Polygon","coordinates":[[[19.8,50.0],[20.0,50.0],[20.0,50.1],[19.8,50.1],[19.8,50.0]]]}""",
            minZoom: 10,
            maxZoom: 12);
        Assert.True(pyramidDef == MapOfflineRegionDefinition.FromBounds(MapLibreStylePresets.SpotgideStyleUrl, bounds, 10, 14, 2f, true));
        Assert.True(pyramidDef != geomDef);
        Assert.NotEqual(0, pyramidDef.GetHashCode());

        // Offline region CRUD + observe + progress/error events with 0 GPU frame demands.
        byte[] meta1 = Encoding.UTF8.GetBytes("""{"name":"Krakow"}""");
        MapOfflineRegionInfo r1 = await ctrl.CreateOfflineRegionAsync(pyramidDef, meta1);
        MapOfflineRegionInfo r2 = await ctrl.CreateOfflineRegionAsync(geomDef);
        Assert.Equal(pyramidDef, r1.Definition);
        Assert.Equal(meta1, r1.Metadata);
        Assert.Equal(geomDef, r2.Definition);

        Assert.NotNull(await ctrl.GetOfflineRegionAsync(r1.Id));
        Assert.Null(await ctrl.GetOfflineRegionAsync(99999));
        Assert.Equal(2, (await ctrl.ListOfflineRegionsAsync()).Count);

        byte[] meta2 = Encoding.UTF8.GetBytes("""{"name":"Krakow v2"}""");
        MapOfflineRegionInfo updated = await ctrl.UpdateOfflineRegionMetadataAsync(r1.Id, meta2);
        Assert.Equal(meta2, updated.Metadata);

        var expiryFixture = new MapOfflineRegionExpiry(
            StaleAfter: DateTimeOffset.FromUnixTimeSeconds(1800000000),
            UsableOfflineUntil: DateTimeOffset.FromUnixTimeSeconds(1900000000),
            StaleResourceCount: 2,
            UnusableResourceCount: 0);
        mock.SetMockOfflineRegionExpiry(r1.Id, expiryFixture);
        Assert.Equal(expiryFixture, await ctrl.GetOfflineRegionExpiryAsync(r1.Id));

        MapOfflineRegionStatusEvent? seenStatus = null;
        MapOfflineRegionErrorEvent? seenError = null;
        ctrl.OfflineRegionStatusChanged += ev => seenStatus = ev;
        ctrl.OfflineRegionError += ev => seenError = ev;

        var notifyObserver = new CountingObserver();
        ctrl.Subscribe(notifyObserver);

        await ctrl.StartOfflineRegionDownloadAsync(r1.Id, observeEvents: true);
        MapOfflineRegionStatus activeStatus = await ctrl.GetOfflineRegionStatusAsync(r1.Id);
        Assert.Equal(MapOfflineRegionDownloadState.Active, activeStatus.DownloadState);

        int demandsBeforeOfflineEv = mock.DemandedFrameCount;
        int notifiesBeforeOfflineEv = notifyObserver.Count;
        var simStatus = new MapOfflineRegionStatus(MapOfflineRegionDownloadState.Active, 10, 4096, 8, 12, 3072, 14, true, false);
        mock.SimulateOfflineProgress(r1.Id, simStatus);
        mock.SimulateOfflineError(r1.Id, MapResourceErrorReason.RateLimit, "HTTP 429");
        mock.DrainEventsOnUiThread();

        Assert.Equal(demandsBeforeOfflineEv, mock.DemandedFrameCount); // 0.0% idle CPU!
        Assert.Equal(notifiesBeforeOfflineEv, notifyObserver.Count); // 0 NotifyChanged()!
        Assert.Equal(r1.Id, seenStatus?.RegionId);
        Assert.Equal(simStatus, seenStatus?.Status);
        Assert.Equal(r1.Id, seenError?.RegionId);
        Assert.Equal(MapResourceErrorReason.RateLimit, seenError?.Reason);
        Assert.Equal("HTTP 429", seenError?.Message);
        ctrl.Unsubscribe(notifyObserver);

        // Pre-cancelled CancellationToken throws OperationCanceledException cleanly.
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ctrl.ListOfflineRegionsAsync(preCancelled.Token));
        }

        await ctrl.PauseOfflineRegionDownloadAsync(r1.Id);
        Assert.Equal(MapOfflineRegionDownloadState.Inactive, (await ctrl.GetOfflineRegionStatusAsync(r1.Id)).DownloadState);
        await ctrl.InvalidateOfflineRegionAsync(r1.Id);
        await ctrl.SetOfflineRegionObservedAsync(r1.Id, observed: false);

        // Merge side database regions (new + duplicate dedupe).
        mock.RegisterMergeDatabaseRegions("/tmp/side.db", [updated, new MapOfflineRegionInfo(99, geomDef, Encoding.UTF8.GetBytes("side"))]);
        IReadOnlyList<MapOfflineRegionInfo> merged = await ctrl.MergeOfflineRegionsAsync("/tmp/side.db");
        Assert.Equal(2, merged.Count);
        Assert.Equal(3, (await ctrl.ListOfflineRegionsAsync()).Count);

        await ctrl.DeleteOfflineRegionAsync(r2.Id);
        Assert.Null(await ctrl.GetOfflineRegionAsync(r2.Id));

        // Cache DB ops + ambient limit.
        await ctrl.SetMaximumAmbientCacheSizeAsync(32UL * 1024UL * 1024UL);
        Assert.Equal(32UL * 1024UL * 1024UL, mock.MaxAmbientCacheBytes);
        await ctrl.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);
        Assert.Equal(MapCacheDatabaseOperation.Pack, mock.LastCacheDatabaseOperation);
        await ctrl.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Reset);
        Assert.Empty(await ctrl.ListOfflineRegionsAsync());

        // Pre-style buffering for DEM/Terrain/Sky/Light -> flushes FIFO on style load, NOT replayed on reload.
        var demSpec = new MapRasterDemSourceSpec("dem-src", Tiles: ["https://dem.example/{z}/{x}/{y}.png"], Encoding: MapRasterDemEncoding.Terrarium, TileSize: 256);
        var terrainSpec = new MapTerrainSpec("dem-src", Exaggeration: 1.5);
        var skySpec = new MapSkySpec(SkyColor: "#88c6fc", HorizonColor: "#ffffff", FogColor: "#dbe8f4", SkyHorizonBlend: 0.5, HorizonFogBlend: 0.4, FogGroundBlend: 0.2, AtmosphereBlend: 0.8);
        var lightSpec = new MapLightSpec(Anchor: "viewport", Color: "#ffffff", Intensity: 0.75, PositionRadial: 1.15, PositionAzimuthal: 210.0, PositionPolar: 30.0);

        Task tDem = ctrl.AddRasterDemSourceAsync(demSpec);
        Task tTerrain = ctrl.SetTerrainAsync(terrainSpec);
        Task tSky = ctrl.SetSkyAsync(skySpec);
        Task tLight = ctrl.SetLightAsync(lightSpec);
        Assert.False(tDem.IsCompleted);

        ctrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        mock.CompleteStyleLoad();
        mock.DrainEventsOnUiThread();
        await Task.WhenAll(tDem, tTerrain, tSky, tLight);

        Assert.True(mock.RasterDemSources.ContainsKey("dem-src"));
        Assert.Equal(terrainSpec, await ctrl.GetTerrainAsync());
        MapSkySpec? readSky = await ctrl.GetSkyAsync();
        Assert.NotNull(readSky);
        Assert.Equal("#88c6fc", readSky.Value.SkyColor);
        Assert.Equal(0.8, readSky.Value.AtmosphereBlend);
        MapLightSpec? readLight = await ctrl.GetLightAsync();
        Assert.NotNull(readLight);
        Assert.Equal("viewport", readLight.Value.Anchor);
        Assert.Equal(0.75, readLight.Value.Intensity);
        Assert.Equal(210.0, readLight.Value.PositionAzimuthal);

        // Reset with null clears properties.
        await ctrl.SetTerrainAsync(null);
        await ctrl.SetSkyAsync(null);
        await ctrl.SetLightAsync(null);
        Assert.Null(await ctrl.GetTerrainAsync());
        Assert.Null(await ctrl.GetSkyAsync());
        Assert.Null(await ctrl.GetLightAsync());
    }

    // Must-Fail #7 (Component/Encoder half): RequestStillImageAsync on MockMapLibreEngine,
    // streaming PNG IHDR/IDAT/IEND validation, premultiplied->straight unpremultiplication,
    // WritePng(Stream), ObjectDisposedException after Dispose(), and UnavailableMapLibreEngine guards.
    [Fact]
    public async Task M5c3c_StillImage_StreamingPng_Unpremultiply_Dispose_And_UnavailableEngine()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        // Missing style throws InvalidOperationException.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: 1f)));

        ctrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        ctrl.SyncViewportMetrics(200f, 150f, 2f);

        // Invalid negative or NaN ScaleFactor MUST throw ArgumentOutOfRangeException (never silently fallback to viewport DPI).
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: -1f)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: float.NaN)));

        // Omitted fields inherit viewport/camera/padding/style.
        using MapStillImage inherited = await ctrl.RequestStillImageAsync();
        Assert.Equal(400u, inherited.Width);
        Assert.Equal(300u, inherited.Height);
        Assert.Equal(2f, inherited.ScaleFactor);
        Assert.Equal(400 * 300 * 4, inherited.Pixels.Length);

        byte[] png = inherited.EncodePng();
        Assert.True(png.Length > 64);
        // Verify PNG magic header.
        ReadOnlySpan<byte> magic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(png.AsSpan(0, 8).SequenceEqual(magic));
        // Verify IHDR chunk type & dimensions.
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(400u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(300u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
        Assert.Equal((byte)8, png[24]); // 8-bit depth
        Assert.Equal((byte)6, png[25]); // RGBA color type
        // Verify IEND trailer at end.
        Assert.Equal("IEND", Encoding.ASCII.GetString(png, png.Length - 8, 4));

        // Stream overload writes identical bytes and chunks large noisy payloads across multiple SOH IDAT chunks (0 B LOH).
        using var ms = new MemoryStream();
        inherited.WritePng(ms);
        Assert.Equal(png, ms.ToArray());

        byte[] noisyPixels = new byte[128 * 128 * 4];
        uint rng = 0x1234_5678u;
        for (int i = 0; i < noisyPixels.Length; i++)
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            noisyPixels[i] = (byte)rng;
        }

        using (var noisyImg = new MapStillImage(OwnedRgbaBuffer.CreateFromTightSpan(128, 128, noisyPixels), scaleFactor: 1f, isPremultiplied: false))
        {
            using var noisyStream = new MemoryStream();
            noisyImg.WritePng(noisyStream);
            byte[] noisyPng = noisyStream.ToArray();
            Assert.True(CountIdatChunks(noisyPng) >= 2, "ChunkedIdatStream should emit multiple <=32 KiB IDAT chunks for >32 KiB compressed streams.");
            byte[] inflated = DecodeFirstIdatInflate(noisyPng);
            Assert.Equal((1 + (128 * 4)) * 128, inflated.Length);
        }

        // Premultiplied -> straight unpremultiplication accuracy check (semi-transparent + alpha=0 + alpha=255).
        byte[] premul =
        [
            0x00, 0x00, 0x00, 0x00, // alpha == 0 -> (0, 0, 0, 0)
            0x40, 0x80, 0x20, 0x80, // alpha == 128 (~0.502) -> straight ~(128, 255, 64, 128)
            0x12, 0x34, 0x56, 0xFF, // alpha == 255 -> unchanged (0x12, 0x34, 0x56, 0xFF)
            0xFF, 0x80, 0x00, 0x40, // clamped when premul > alpha -> (255, 255, 0, 64)
        ];
        OwnedRgbaBuffer buf = OwnedRgbaBuffer.CreateFromTightSpan(2, 2, premul);
        var tiny = new MapStillImage(buf, scaleFactor: 1f, isPremultiplied: true);
        byte[] tinyPng = tiny.EncodePng();
        Assert.True(tinyPng.AsSpan(0, 8).SequenceEqual(magic));
        // Verify unpremultiplied scanline helper directly via decompressing IDAT.
        byte[] decoded = DecodeFirstIdatInflate(tinyPng);
        // Row 0: filter=0, pixel 0=(0,0,0,0), pixel 1=(128,255,64,128)
        Assert.Equal((byte)0, decoded[0]);
        Assert.Equal((byte)0, decoded[1]);
        Assert.Equal((byte)0, decoded[4]);
        Assert.InRange(decoded[5], (byte)126, (byte)129);
        Assert.Equal((byte)255, decoded[6]);
        Assert.InRange(decoded[7], (byte)63, (byte)65);
        Assert.Equal((byte)128, decoded[8]);
        // Row 1: filter=0, pixel 2=(0x12,0x34,0x56,0xFF), pixel 3=(255,255,0,64)
        Assert.Equal((byte)0x12, decoded[10]);
        Assert.Equal((byte)0x34, decoded[11]);
        Assert.Equal((byte)0x56, decoded[12]);
        Assert.Equal((byte)0xFF, decoded[13]);
        Assert.Equal((byte)255, decoded[14]);
        Assert.Equal((byte)255, decoded[15]);
        Assert.Equal((byte)0, decoded[16]);
        Assert.Equal((byte)64, decoded[17]);

        // Dispose throws ObjectDisposedException on subsequent reads/encodes.
        tiny.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = tiny.Pixels.Length);
        Assert.Throws<ObjectDisposedException>(() => tiny.EncodePng());
        Assert.Throws<ObjectDisposedException>(() => tiny.WritePng(Stream.Null));

        // UnavailableMapLibreEngine guards on all Tier 3 operations.
        using var unavail = new UnavailableMapLibreEngine("no native lib");
        unavail.AttachOfflineEventHandlers(null, null);
        Assert.Throws<InvalidOperationException>(() => unavail.GetNetworkStatus());
        Assert.Throws<InvalidOperationException>(() => unavail.SetNetworkStatus(MapNetworkStatus.Offline));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetMaximumAmbientCacheSizeAsync(1024));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.CreateOfflineRegionAsync(MapOfflineRegionDefinition.FromBounds("https://s", new GeoBounds(0, 0, 1, 1))));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionAsync(1));
        Assert.Empty(await unavail.ListOfflineRegionsAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.MergeOfflineRegionsAsync("/tmp/x.db"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.UpdateOfflineRegionMetadataAsync(1, default));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionStatusAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionExpiryAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetOfflineRegionObservedAsync(1, true));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetOfflineRegionDownloadStateAsync(1, MapOfflineRegionDownloadState.Active));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.InvalidateOfflineRegionAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.DeleteOfflineRegionAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.AddRasterDemSourceAsync(new MapRasterDemSourceSpec("d", Url: "https://d")));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetTerrainAsync(null));
        Assert.Null(await unavail.GetTerrainAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetSkyAsync(null));
        Assert.Null(await unavail.GetSkyAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetLightAsync(null));
        Assert.Null(await unavail.GetLightAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.RequestStillImageAsync(new MapStillImageRequest(64, 64, 1f, StyleUrl: "https://s")));
    }

    private static byte[] DecodeFirstIdatInflate(byte[] png)
    {
        int offset = 8;
        using var zlibBytes = new MemoryStream();
        while (offset + 12 <= png.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "IDAT")
            {
                zlibBytes.Write(png, offset + 8, (int)len);
            }

            offset += 12 + (int)len;
        }

        zlibBytes.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(zlibBytes, System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        return raw.ToArray();
    }

    private static int CountIdatChunks(byte[] png)
    {
        int offset = 8;
        int count = 0;
        while (offset + 12 <= png.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            if (Encoding.ASCII.GetString(png, offset + 4, 4) == "IDAT")
            {
                count++;
            }

            offset += 12 + (int)len;
        }

        return count;
    }
}
