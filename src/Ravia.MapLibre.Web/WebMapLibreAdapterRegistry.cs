using Ravia.Maps;
using Ravia.Web;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Zero-reflection <see cref="RaviaWebHost"/> adapter registry for <see cref="MapLibreView"/>
/// connecting <see cref="BrowserMapLibreEngine"/>, <c>ResizeObserver</c> viewport metrics,
/// <see cref="MapLibreController"/> lifecycle ticks, 120 Hz JS DOM overlay projection, and
/// deterministic C# post-prune unmount cleanup.
/// </summary>
public sealed class WebMapLibreAdapterRegistry : IDisposable
{
    private const uint WrapperStableKey = 0x574D_4C57u; // 'WMLW'
    private const uint MapContainerKey = 0x574D_4C43u;  // 'WMLC'
    private const uint OverlayLayerKey = 0x574D_4C4Fu;  // 'WMLO'
    private static readonly ReadOnlyMemory<byte> s_defaultWrapperClass = "relative w-full h-[360px] rounded-xl overflow-hidden bg-surface"u8.ToArray();

    private sealed class MountedMapSession
    {
        public readonly ComponentId ComponentId;
        public readonly MapLibreView View;
        public readonly MapLibreController? SourceController;
        public readonly MapLibreController Controller;
        public readonly BrowserMapLibreEngine Engine;
        public readonly bool OwnsController;

        public string? LastStyleUrl;
        public string? LastStyleJson;
        public MapProjectionKind? LastProjection;
        public int LastInteractionMask = -1;
        public int LastAnchorCount;
        public ulong LastAnchorHash;
        public bool HasSyncedAnchors;
        public bool HasMountedDom;

        public MountedMapSession(
            ComponentId componentId,
            MapLibreView view,
            MapLibreController? sourceController,
            MapLibreController controller,
            BrowserMapLibreEngine engine,
            bool ownsController)
        {
            ComponentId = componentId;
            View = view;
            SourceController = sourceController;
            Controller = controller;
            Engine = engine;
            OwnsController = ownsController;
        }
    }

    private readonly RaviaWebHost _host;
    private readonly IWebMapLibreInterop _interop;
    private readonly WebMapLibreOptions _options;
    private readonly WebMapOverlayCoordinator _overlays;
    private readonly List<MountedMapSession> _sessions = new(4);
    private readonly double[] _pointerScratch = new double[6];
    private readonly RaviaCallback _sweepCallback;
    private ComponentId _armedRootId;
    private bool _sweepArmed;
    private bool _disposed;

    internal WebMapLibreAdapterRegistry(
        RaviaWebHost host,
        IWebMapLibreInterop interop,
        WebMapLibreOptions options,
        WebMapOverlayCoordinator overlays)
    {
        _host = host;
        _interop = interop;
        _options = options;
        _overlays = overlays;
        _sweepCallback = new RaviaCallback(this, static owner => ((WebMapLibreAdapterRegistry)owner).SweepUnmountedSessions());
        _interop.RegisterCallbacks(OnJsLifecycleEvent, OnJsRealtimeEvent);
    }

    internal void RenderMapLibreView(MapLibreView mapView, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (_disposed)
        {
            return;
        }

        MountedMapSession session = GetOrCreateSession(mapView, selfId);
        ArmPostPruneSweep(b.ComponentHost);

        MapLibreController ctrl = session.Controller;
        BrowserMapLibreEngine engine = session.Engine;

        // Sync declarative style/projection/padding changes into controller.
        if (!string.IsNullOrWhiteSpace(mapView.StyleJson))
        {
            if (!string.Equals(session.LastStyleJson, mapView.StyleJson, StringComparison.Ordinal))
            {
                session.LastStyleJson = mapView.StyleJson;
                session.LastStyleUrl = null;
                ctrl.SetStyleJson(mapView.StyleJson);
            }
        }
        else if (!string.IsNullOrWhiteSpace(mapView.StyleUrl) &&
                 !string.Equals(session.LastStyleUrl, mapView.StyleUrl, StringComparison.Ordinal))
        {
            session.LastStyleUrl = mapView.StyleUrl;
            session.LastStyleJson = null;
            ctrl.SetStyleUrl(mapView.StyleUrl);
        }

        if (mapView.Projection is MapProjectionKind proj && session.LastProjection != proj)
        {
            session.LastProjection = proj;
            ctrl.SetProjection(proj);
        }

        if (mapView.CameraPadding is MapEdgeInsets pad && pad.DiffersFrom(ctrl.RenderedPadding))
        {
            ctrl.SetPadding(pad, durationMs: 0);
        }

        // Emit outer wrapper + empty-payload <div data-ravia-map="1"> (no collision with ravia-web-parity.js mapRegistry).
        ReadOnlySpan<byte> wrapperClass = b.CurrentChildClassHint.IsEmpty
            ? s_defaultWrapperClass.Span
            : b.CurrentChildClassHint;

        _ = b.OpenElement(
            WebNodeKind.Box,
            selfId.Value,
            WrapperStableKey,
            wrapperClass,
            ariaLabel: mapView.AriaLabel,
            testId: mapView.TestId);

        b.MapView(
            selfId.Value,
            MapContainerKey,
            "w-full h-full"u8,
            ReadOnlySpan<byte>.Empty,
            syncHash: 0UL,
            mapView.AriaLabel,
            mapView.TestId);

        // Render interactive .ravia <MapMarker> and <MapPopup> children in a pointer-events-none overlay layer.
        _overlays.BeginCollect(mapView.PopupHost);
        try
        {
            if (mapView.ChildContent.HasValue)
            {
                _ = b.OpenElement(
                    WebNodeKind.Box,
                    selfId.Value,
                    OverlayLayerKey,
                    "absolute inset-0 pointer-events-none overflow-hidden"u8);
                RenderFragment content = mapView.ChildContent;
                b.InvokeFragment(in content);
                b.CloseElement();
            }
        }
        finally
        {
            int anchorCount = _overlays.EndCollectAndPack(out Span<double> packed);
            if (!session.HasMountedDom)
            {
                session.HasMountedDom = true;
                if (engine.TryReadJsViewportMetrics(out float rw, out float rh, out float rdpr))
                {
                    ctrl.SyncViewportMetrics(rw, rh, rdpr);
                }
                else
                {
                    LayoutBox vp = b.ViewportBox;
                    ctrl.SyncViewportMetrics(MathF.Max(1f, vp.Width), MathF.Max(1f, vp.Height), 1f);
                }

                engine.MountDomContainer(selfId.Value, MapContainerKey);
            }

            int interactionMask = ComputeInteractionMask(mapView);
            if (session.LastInteractionMask != interactionMask)
            {
                session.LastInteractionMask = interactionMask;
                _interop.SetInteractionFlags(engine.MapId, interactionMask);
            }

            ulong anchorHash = WebMapOverlayCoordinator.ComputePackedHash(packed, anchorCount);
            if ((anchorCount > 0 || session.LastAnchorCount > 0) &&
                (!session.HasSyncedAnchors || session.LastAnchorCount != anchorCount || session.LastAnchorHash != anchorHash))
            {
                session.HasSyncedAnchors = true;
                session.LastAnchorCount = anchorCount;
                session.LastAnchorHash = anchorHash;
                _interop.SyncOverlayAnchors(engine.MapId, packed, anchorCount);
            }
        }

        b.CloseElement();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _sessions.Count; i++)
        {
            TeardownSession(_sessions[i]);
        }

        _sessions.Clear();
    }

    private bool TryFindByComponentIndex(uint componentId, out int index)
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            if (_sessions[i].ComponentId.Value == componentId)
            {
                index = i;
                return true;
            }
        }

        index = -1;
        return false;
    }

    private bool TryFindByMapId(int mapId, out MountedMapSession? session)
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            MountedMapSession s = _sessions[i];
            if (s.Engine.MapId == mapId)
            {
                if (!_host.Components.IsMounted(s.ComponentId))
                {
                    _sessions.RemoveAt(i);
                    TeardownSession(s);
                    session = null;
                    return false;
                }

                session = s;
                return true;
            }
        }

        session = null;
        return false;
    }

    private MountedMapSession GetOrCreateSession(MapLibreView view, ComponentId selfId)
    {
        if (TryFindByComponentIndex(selfId.Value, out int existingIdx))
        {
            MountedMapSession existing = _sessions[existingIdx];
            if (ReferenceEquals(existing.SourceController, view.Controller) ||
                ReferenceEquals(existing.Controller, view.Controller))
            {
                return existing;
            }

            TeardownSession(existing);
            _sessions.RemoveAt(existingIdx);
        }

        MapLibreController ctrl;
        BrowserMapLibreEngine engine;
        bool ownsCtrl = false;
        if (view.Controller is { } externalCtrl && externalCtrl.Engine is BrowserMapLibreEngine externalBrowserEngine)
        {
            ctrl = externalCtrl;
            engine = externalBrowserEngine;
        }
        else
        {
            ownsCtrl = true;
            ctrl = new MapLibreController(
                center: view.Controller?.Center,
                zoom: view.Controller?.Zoom ?? 2.0,
                pitch: view.Controller?.Pitch ?? 0.0,
                bearing: view.Controller?.Bearing ?? 0.0,
                projection: view.Projection ?? view.Controller?.Projection ?? MapProjectionKind.Mercator,
                options: view.Controller?.Options,
                engineFactory: opts => new BrowserMapLibreEngine(_interop, _options, opts));
            engine = (BrowserMapLibreEngine)ctrl.Engine;
        }

        ctrl.AttachViewSink(view);
        engine.AttachActivitySink(OnEngineActivity);
        var created = new MountedMapSession(selfId, view, view.Controller, ctrl, engine, ownsCtrl);
        _sessions.Add(created);
        return created;
    }

    private void OnEngineActivity(BrowserMapLibreEngine engine)
    {
        if (_disposed || !TryFindByMapId(engine.MapId, out MountedMapSession? session) || session is null)
        {
            return;
        }

        session.Controller.Bridge.Tick(0f);
        _host.Components.MarkComponentDirty(session.ComponentId);
    }

    private void OnJsLifecycleEvent(int mapId, int kind, string? message)
    {
        if (_disposed || !TryFindByMapId(mapId, out MountedMapSession? session) || session is null)
        {
            return;
        }

        session.Engine.HandleJsLifecycleEvent(kind, message);
    }

    private void OnJsRealtimeEvent(int mapId, int kind, int arg)
    {
        if (_disposed || !TryFindByMapId(mapId, out MountedMapSession? session) || session is null)
        {
            return;
        }

        switch (kind)
        {
            case WebMapLibreRealtimeEvents.CameraUpdate:
                session.Engine.HandleJsCameraUpdate();
                break;

            case WebMapLibreRealtimeEvents.Resize:
                if (session.Engine.TryReadJsViewportMetrics(out float w, out float h, out float dpr))
                {
                    session.Controller.SyncViewportMetrics(w, h, dpr);
                    session.Controller.FlushPendingResize();
                    _host.Components.MarkComponentDirty(session.ComponentId);
                }

                break;

            default:
                DispatchPointerEvent(session, kind, (KeyModifiers)arg);
                break;
        }
    }

    private void DispatchPointerEvent(MountedMapSession session, int kind, KeyModifiers modifiers)
    {
        if (!_interop.ReadPointerSnapshot(session.Engine.MapId, _pointerScratch))
        {
            return;
        }

        var coord = new GeoPoint(_pointerScratch[0], _pointerScratch[1]);
        float sx = (float)_pointerScratch[2];
        float sy = (float)_pointerScratch[3];
        var ptrEv = new MapLibrePointerEvent(coord, sx, sy, modifiers);
        MapLibreView view = session.View;

        switch (kind)
        {
            case WebMapLibreRealtimeEvents.Click:
                // Dismiss CloseOnMapClick popups BEFORE OnMapClick (matching MapLibreView.Events.cs:280).
                view.PopupHost.NotifyMapClicked();
                if (view.OnMapClick.HasValue)
                {
                    view.OnMapClick.Invoke(new MapLibreTapEvent(coord, sx, sy));
                }

                break;

            case WebMapLibreRealtimeEvents.DoubleClick:
                if (view.OnDoubleClick.HasValue) view.OnDoubleClick.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.ContextMenu:
                if (view.OnContextMenu.HasValue) view.OnContextMenu.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.MouseMove:
                if (view.OnMouseMove.HasValue) view.OnMouseMove.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.MouseEnter:
                if (view.OnMouseEnter.HasValue) view.OnMouseEnter.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.MouseLeave:
                if (view.OnMouseLeave.HasValue) view.OnMouseLeave.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.DragStart:
                if (view.OnDragStart.HasValue) view.OnDragStart.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.Drag:
                if (view.OnDrag.HasValue) view.OnDrag.Invoke(ptrEv);
                break;

            case WebMapLibreRealtimeEvents.DragEnd:
                if (view.OnDragEnd.HasValue) view.OnDragEnd.Invoke(ptrEv);
                break;
        }
    }

    private void ArmPostPruneSweep(ComponentHost components)
    {
        if (_sweepArmed && components.RootId != _armedRootId)
        {
            _sweepArmed = false;
            SweepUnmountedSessions();
        }

        if (!_sweepArmed && _sessions.Count > 0)
        {
            _sweepArmed = true;
            _armedRootId = components.RootId;
            components.EnqueuePostPruneCallback(_sweepCallback);
        }
    }

    private void SweepUnmountedSessions()
    {
        _sweepArmed = false;
        if (_disposed || _sessions.Count == 0)
        {
            return;
        }

        for (int i = _sessions.Count - 1; i >= 0; i--)
        {
            MountedMapSession session = _sessions[i];
            if (!_host.Components.IsMounted(session.ComponentId))
            {
                _sessions.RemoveAt(i);
                TeardownSession(session);
            }
        }

        if (_sessions.Count > 0)
        {
            ArmPostPruneSweep(_host.Components);
        }
    }

    private static void TeardownSession(MountedMapSession session)
    {
        session.View.PopupHost.Clear();
        session.Engine.AttachActivitySink(null);
        session.Controller.DetachViewSink(session.View);
        session.Engine.UnmountDomContainer();
        if (session.OwnsController)
        {
            session.Controller.Dispose();
        }
    }

    private static int ComputeInteractionMask(MapLibreView v)
    {
        int mask = 0;
        if (v.Interactive) mask |= 1;
        if (v.DragPanEnabled) mask |= 2;
        if (v.ScrollZoomEnabled && v.WheelZoomMode != WheelZoomMode.Disabled) mask |= 4;
        if (v.DragRotateEnabled) mask |= 8;
        if (v.DoubleClickZoomEnabled) mask |= 16;
        if (v.TouchZoomRotateEnabled) mask |= 32;
        if (v.KeyboardEnabled) mask |= 64;
        return mask;
    }
}
