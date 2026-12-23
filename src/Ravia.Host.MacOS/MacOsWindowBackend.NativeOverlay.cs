using Ravia.Bridge;

namespace Ravia.Host.MacOS;

/// <summary>
/// Interactive <c>&lt;NativeHost&gt;</c> overlays (D10/D11/D25): OS views (e.g. <c>WKWebView</c>) mounted in rectangular
/// clip <c>NSView</c>s above <c>_metalLayer</c>, positioned by <see cref="NativeOverlayFrameMath"/>, hidden while a Ravia
/// <c>OverlayPortal</c> occludes them, and fed by <see cref="OverlayInputRouter"/>.
/// </summary>
internal sealed unsafe partial class MacOsWindowBackend
{
    private const double OverlayZPosition = 2.0;

    private struct OverlayEntry
    {
        public uint HostId;
        public nint ClipView;
        public nint ChildView;
        public INativeOverlayOcclusionListener? Listener;
        public NativeHostPlacement Placement;
        public ushort BlockerMask;
        public bool HasPlacement;
        public bool Occluded;
        public bool DeferHideForSnapshot;
        public bool AppliedHidden;
    }

    private struct UnderlayVisibility
    {
        public uint HostId;
        public bool Visible;
        public bool AppliedHidden;
    }

    private OverlayEntry[] _overlays = new OverlayEntry[2];
    private int _overlayCount;
    private bool _surfaceHidden;
    private bool _lastTransparent;

    public void SetSurfaceHidden(bool hidden)
    {
        _surfaceHidden = hidden;
        SyncSurfaceComposition();
        if (hidden)
        {
            if (IsFirstResponderInOverlay()) FocusRaviaViewForOverlay();
            OverlayInputRouter.ResetAllState(ref _overlayRouter, ref _overlayButtons);
            _overlaySnapshot.Clear();
        }

        for (int i = 0; i < _overlayCount; i++)
        {
            _overlays[i].DeferHideForSnapshot = false;
            if (_overlays[i].HasPlacement) ApplyOverlayFrame(ref _overlays[i]);
        }
    }

    private UnderlayVisibility[] _underlayVis = new UnderlayVisibility[4];
    private int _underlayVisCount;
    private int _visibleTrueUnderlays;
    private bool _underlayModeRequested;
    private bool _underlayModeApplied;
    private bool _overlaySinkAttached;
    private FrameLoopController? _overlayController;
    private OverlayRouterState _overlayRouter;
    private OverlayInputSnapshot _overlaySnapshot;
    private OverlayTarget _overlayCursorOwner;
    private byte _overlayButtons;

    private nint _clsNSView;
    private nint _clsNSEventOverlay;
    private nint _selOverlayAlloc;
    private nint _selInitWithFrame;
    private nint _selSetWantsLayer;
    private nint _selAddSubview;
    private nint _selRemoveFromSuperview;
    private nint _selSetZPosition;
    private nint _selFirstResponder;
    private nint _selMakeFirstResponder;
    private nint _selIsDescendantOf;
    private nint _selRespondsToSelectorOverlay;
    private nint _selSendAction;
    private nint _selPressedMouseButtons;
    private nint _selCopy;
    private nint _selPaste;
    private nint _selCut;
    private nint _selSelectAll;
    private nint _selUndo;
    private nint _selRedo;

    /// <summary>Number of attached interactive overlays (fast-path guard for event routing).</summary>
    internal int NativeOverlayCount => _overlayCount;

    /// <summary>
    /// Wires or detaches the overlay seam: registers this backend as <paramref name="controller"/>'s
    /// <see cref="FrameLoopController.NativeOverlaySink"/> (or clears the previous sink when <c>null</c>)
    /// and keeps the controller for the Ravia text blur path.
    /// </summary>
    public void AttachNativeOverlayController(FrameLoopController? controller)
    {
        if (controller is null)
        {
            if (_overlayController is not null && ReferenceEquals(_overlayController.NativeOverlaySink, _nativeHostBackend))
            {
                _overlayController.NativeOverlaySink = null;
            }

            _overlayController = null;
            _overlaySinkAttached = false;
            return;
        }

        _overlayController = controller;
        _overlaySinkAttached = _nativeHostBackend is not null;
        controller.NativeOverlaySink = _nativeHostBackend;
    }

    private void InitializeNativeOverlaySelectors()
    {
        _clsNSView = ObjCRuntime.GetClass("NSView");
        _clsNSEventOverlay = ObjCRuntime.GetClass("NSEvent");
        _selOverlayAlloc = ObjCRuntime.RegisterSelector("alloc");
        _selInitWithFrame = ObjCRuntime.RegisterSelector("initWithFrame:");
        _selSetWantsLayer = ObjCRuntime.RegisterSelector("setWantsLayer:");
        _selAddSubview = ObjCRuntime.RegisterSelector("addSubview:");
        _selRemoveFromSuperview = ObjCRuntime.RegisterSelector("removeFromSuperview");
        _selSetZPosition = ObjCRuntime.RegisterSelector("setZPosition:");
        _selFirstResponder = ObjCRuntime.RegisterSelector("firstResponder");
        _selMakeFirstResponder = ObjCRuntime.RegisterSelector("makeFirstResponder:");
        _selIsDescendantOf = ObjCRuntime.RegisterSelector("isDescendantOf:");
        _selRespondsToSelectorOverlay = ObjCRuntime.RegisterSelector("respondsToSelector:");
        _selSendAction = ObjCRuntime.RegisterSelector("sendAction:to:from:");
        _selPressedMouseButtons = ObjCRuntime.RegisterSelector("pressedMouseButtons");
        _selCopy = ObjCRuntime.RegisterSelector("copy:");
        _selPaste = ObjCRuntime.RegisterSelector("paste:");
        _selCut = ObjCRuntime.RegisterSelector("cut:");
        _selSelectAll = ObjCRuntime.RegisterSelector("selectAll:");
        _selUndo = ObjCRuntime.RegisterSelector("undo:");
        _selRedo = ObjCRuntime.RegisterSelector("redo:");
    }

    private static bool IsInteractiveOverlay(INativeHostSurface surface, out nint viewHandle)
    {
        if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } layered)
        {
            viewHandle = layered.NativeViewHandle;
            return true;
        }

        viewHandle = 0;
        return false;
    }

    private void AttachOverlay(uint hostId, nint childView, INativeOverlayOcclusionListener? listener)
    {
        DetachOverlay(hostId);
        nint clip = ObjCRuntime.MsgSend_IntPtr_CGRect(
            ObjCRuntime.MsgSend_IntPtr(_clsNSView, _selOverlayAlloc),
            _selInitWithFrame,
            new ObjCRuntime.CGRect(0, 0, 1, 1));
        ObjCRuntime.MsgSend_Void_Bool(clip, _selSetWantsLayer, true);
        nint clipLayer = ObjCRuntime.MsgSend_IntPtr(clip, _selLayer);
        if (clipLayer != 0)
        {
            ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetMasksToBounds, true);
            ObjCRuntime.MsgSend_Void_Double(clipLayer, _selSetZPosition, OverlayZPosition);
        }

        ObjCRuntime.MsgSend_Void_Bool(clip, _selSetHidden, true);
        nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childView, _selRetain);
        ObjCRuntime.MsgSend_Void_IntPtr(clip, _selAddSubview, retainedChild);
        ObjCRuntime.MsgSend_Void_IntPtr(_view, _selAddSubview, clip);

        if (_overlayCount == _overlays.Length)
        {
            Array.Resize(ref _overlays, _overlays.Length * 2);
        }

        _overlays[_overlayCount++] = new OverlayEntry
        {
            HostId = hostId,
            ClipView = clip,
            ChildView = retainedChild,
            Listener = listener,
            AppliedHidden = true,
        };
        SyncOverlaySnapshotRects();
    }

    private bool TryUpdateOverlay(uint hostId, in NativeHostPlacement placement)
    {
        int index = FindOverlayIndex(hostId);
        if (index < 0)
        {
            return false;
        }

        ref OverlayEntry entry = ref _overlays[index];
        entry.Placement = placement;
        entry.HasPlacement = true;
        ApplyOverlayFrame(ref entry);
        SyncOverlaySnapshotRects();
        return true;
    }

    private void ApplyOverlayFrame(ref OverlayEntry entry)
    {
        NativeOverlayFrameMath.Compute(
            in entry.Placement,
            _metrics.LogicalHeight,
            containerFlipped: false,
            _metrics.DpiScale,
            out OverlayFrames frames);
        bool hidden = _surfaceHidden || frames.Hidden || (entry.Occluded && !entry.DeferHideForSnapshot);

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            if (!frames.Hidden)
            {
                ObjCRuntime.MsgSend_Void_CGRect(
                    entry.ClipView,
                    _selSetFrame,
                    new ObjCRuntime.CGRect(frames.ClipX, frames.ClipY, frames.ClipWidth, frames.ClipHeight));
                ObjCRuntime.MsgSend_Void_CGRect(
                    entry.ChildView,
                    _selSetFrame,
                    new ObjCRuntime.CGRect(frames.ChildX, frames.ChildY, frames.ChildWidth, frames.ChildHeight));
            }

            if (hidden != entry.AppliedHidden)
            {
                ObjCRuntime.MsgSend_Void_Bool(entry.ClipView, _selSetHidden, hidden);
                entry.AppliedHidden = hidden;
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private bool DetachOverlay(uint hostId)
    {
        int index = FindOverlayIndex(hostId);
        if (index < 0)
        {
            return false;
        }

        OverlayEntry entry = _overlays[index];
        int last = --_overlayCount;
        if (index != last)
        {
            _overlays[index] = _overlays[last];
        }

        _overlays[last] = default;
        if (entry.Occluded)
        {
            entry.Listener?.OnOcclusionChanged(false);
        }

        // D9: Check descendant responder ownership BEFORE ReleaseOverlayEntry removes/releases ClipView.
        bool detachedOwnedFocus = false;
        if (entry.ClipView != 0 && _selFirstResponder != 0)
        {
            nint responder = ObjCRuntime.MsgSend_IntPtr(_window, _selFirstResponder);
            if (responder != 0 &&
                responder != _view &&
                ObjCRuntime.MsgSend_Bool_IntPtr(responder, _selRespondsToSelectorOverlay, _selIsDescendantOf) &&
                ObjCRuntime.MsgSend_Bool_IntPtr(responder, _selIsDescendantOf, entry.ClipView))
            {
                detachedOwnedFocus = true;
            }
        }

        ReleaseOverlayEntry(in entry);
        if (_overlayCount == 0)
        {
            OverlayInputRouter.ResetAllState(ref _overlayRouter, ref _overlayButtons);
            _overlaySnapshot.Clear();
            if (_overlayCursorOwner == OverlayTarget.Web)
            {
                _overlayCursorOwner = OverlayTarget.Ravia;
                ApplyCurrentCursor();
            }

            FocusRaviaViewForOverlay();
        }
        else
        {
            OverlayInputRouter.ResetTransientCapture(ref _overlayRouter, ref _overlayButtons);
            SyncOverlaySnapshotRects();
            if (detachedOwnedFocus)
            {
                FocusRaviaViewForOverlay();
            }
        }

        return true;
    }

    private void ReleaseOverlayEntry(in OverlayEntry entry)
    {
        if (entry.ChildView != 0)
        {
            ObjCRuntime.MsgSend_Void(entry.ChildView, _selRemoveFromSuperview);
            ObjCRuntime.MsgSend_Void(entry.ChildView, _selRelease);
        }

        if (entry.ClipView != 0)
        {
            ObjCRuntime.MsgSend_Void(entry.ClipView, _selRemoveFromSuperview);
            ObjCRuntime.MsgSend_Void(entry.ClipView, _selRelease);
        }
    }

    private void ReleaseNativeOverlayResources()
    {
        for (int i = 0; i < _overlayCount; i++)
        {
            if (_overlays[i].Occluded)
            {
                _overlays[i].Listener?.OnOcclusionChanged(false);
            }

            ReleaseOverlayEntry(in _overlays[i]);
            _overlays[i] = default;
        }

        _overlayCount = 0;
        _underlayVisCount = 0;
        _visibleTrueUnderlays = 0;
        OverlayInputRouter.ResetAllState(ref _overlayRouter, ref _overlayButtons);
        _overlaySnapshot.Clear();
        if (_overlayController is not null)
        {
            _overlayController.NativeOverlaySink = null;
            _overlayController = null;
        }
    }

    private void ResetOverlayInputStateOnResignKey()
    {
        OverlayInputRouter.ResetAllState(ref _overlayRouter, ref _overlayButtons);
        if (_overlayCursorOwner == OverlayTarget.Web)
        {
            _overlayCursorOwner = OverlayTarget.Ravia;
        }
    }

    /// <summary>
    /// Incrementally synchronizes visible overlay clip rects into <see cref="_overlaySnapshot"/> on attach/update/detach
    /// (preserving any active blocker rects) so cold-loaded overlays are immediately interactive before the next
    /// occlusion pass runs.
    /// </summary>
    private void SyncOverlaySnapshotRects()
    {
        if (_surfaceHidden) { _overlaySnapshot.Clear(); return; }
        _overlaySnapshot.OverlayCount = 0;
        _overlaySnapshot.OccludedMask = 0;
        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            if (!entry.HasPlacement || !entry.Placement.IsVisible)
            {
                continue;
            }

            ref readonly NativeHostPlacement p = ref entry.Placement;
            float l = MathF.Max(p.ClipX, p.X);
            float t = MathF.Max(p.ClipY, p.Y);
            float r = MathF.Min(p.ClipX + p.ClipWidth, p.X + p.Width);
            float b = MathF.Min(p.ClipY + p.ClipHeight, p.Y + p.Height);
            _ = _overlaySnapshot.TryAddOverlay(new OverlayRect(l, t, r - l, b - t), entry.BlockerMask, entry.Occluded);
        }
    }

    private int FindOverlayIndex(uint hostId)
    {
        for (int i = 0; i < _overlayCount; i++)
        {
            if (_overlays[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }

    private void NoteUnderlayVisibility(uint hostId, bool visible)
    {
        for (int i = 0; i < _underlayVisCount; i++)
        {
            ref UnderlayVisibility u = ref _underlayVis[i];
            if (u.HostId == hostId)
            {
                if (u.Visible != visible)
                {
                    _visibleTrueUnderlays += visible ? 1 : -1;
                    u.Visible = visible;
                }

                u.AppliedHidden = _surfaceHidden || !visible;
                return;
            }
        }

        if (_underlayVisCount == _underlayVis.Length)
        {
            Array.Resize(ref _underlayVis, _underlayVis.Length * 2);
        }

        _underlayVis[_underlayVisCount++] = new UnderlayVisibility { HostId = hostId, Visible = visible, AppliedHidden = _surfaceHidden || !visible };
        if (visible)
        {
            _visibleTrueUnderlays++;
        }
    }

    private void ForgetUnderlay(uint hostId)
    {
        for (int i = 0; i < _underlayVisCount; i++)
        {
            if (_underlayVis[i].HostId == hostId)
            {
                if (_underlayVis[i].Visible)
                {
                    _visibleTrueUnderlays--;
                }

                _underlayVis[i] = _underlayVis[--_underlayVisCount];
                _underlayVis[_underlayVisCount] = default;
                return;
            }
        }
    }

    private void RequestUnderlayMode(bool active)
    {
        _underlayModeRequested = active;
        if (!active && !_windowMaterialBackdropVisible)
        {
            ApplyUnderlayMode(false);
        }
        else if (active && !_overlaySinkAttached)
        {
            ApplyUnderlayMode(true);
        }
    }

    private void ApplyUnderlayMode(bool active)
    {
        active = MetalLayerPolicy.ResolveAlpha(_surfaceHidden, _lastTransparent, active);
        if (_underlayModeApplied == active)
        {
            return;
        }

        _underlayModeApplied = active;
        SetUnderlayModeActiveInternal(active);
    }

    private void SyncSurfaceComposition()
    {
        bool transparentSwapchainActive = !_surfaceHidden && _lastTransparent;
        bool wantWindowBackdrop =
            (_overlayController is not null ? _overlayController.IsWindowMaterialBackdropActiveForFrame : IsWindowMaterialActive) &&
            transparentSwapchainActive;
        bool anyVisibleTrueUnderlay = _underlayModeRequested && _visibleTrueUnderlays > 0 && transparentSwapchainActive;
        ApplyUnderlayMode(anyVisibleTrueUnderlay || wantWindowBackdrop);
        ApplyTrueUnderlayHiding(transparentSwapchainActive);
        bool anyVisibleMaterialUnderlay = transparentSwapchainActive && HasVisibleMaterialUnderlays();
        SyncWindowBackdropAndWindowOpacity(wantWindowBackdrop, anyVisibleMaterialUnderlay);
    }

    private void OnNativeHostsSyncedInternal(FrameArena arena, bool transparentSwapchainActive)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _lastTransparent = transparentSwapchainActive;
        SyncSurfaceComposition();
        if (_overlayCount == 0)
        {
            if (_overlaySnapshot.OverlayCount != 0 || _overlayRouter.Capture != OverlayCapture.None || _overlayButtons != 0)
            {
                OverlayInputRouter.ResetAllState(ref _overlayRouter, ref _overlayButtons);
                _overlaySnapshot.Clear();
                RefocusRaviaIfNeeded();
            }

            return;
        }

        Span<OverlayOcclusionEntry> entries = stackalloc OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        Span<OverlayRect> blockers = stackalloc OverlayRect[NativeOverlayOcclusion.MaxBlockers];
        int count = NativeOverlayOcclusion.Compute(arena, entries, blockers, out int blockerCount, out int relevantMask);
        ReadOnlySpan<OverlayOcclusionEntry> found = entries[..count];

        _overlaySnapshot.Clear();
        for (int j = 0; j < blockerCount; j++)
        {
            _ = _overlaySnapshot.TryAddBlocker(in blockers[j]);
        }

        _overlaySnapshot.RelevantBlockerMask = relevantMask;
        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            int at = NativeOverlayOcclusion.IndexOfHost(found, entry.HostId);
            bool occluded = at >= 0 && found[at].Occluded;
            if (occluded != entry.Occluded)
            {
                entry.Occluded = occluded;
                if (occluded)
                {
                    try
                    {
                        entry.Listener?.OnOcclusionChanged(true);
                    }
                    finally
                    {
                        entry.DeferHideForSnapshot = !_surfaceHidden && entry.Listener?.IsOcclusionSnapshotPending == true;
                        if (entry.HasPlacement)
                        {
                            ApplyOverlayFrame(ref entry);
                        }
                    }
                }
                else
                {
                    entry.DeferHideForSnapshot = false;
                    if (entry.HasPlacement)
                    {
                        ApplyOverlayFrame(ref entry);
                    }

                    entry.Listener?.OnOcclusionChanged(false);
                }
            }

            ushort blockerMask = at >= 0 ? found[at].BlockerMask : (ushort)0;
            entry.BlockerMask = blockerMask;
            if (entry.HasPlacement && entry.Placement.IsVisible)
            {
                ref readonly NativeHostPlacement p = ref entry.Placement;
                float l = MathF.Max(p.ClipX, p.X);
                float t = MathF.Max(p.ClipY, p.Y);
                float r = MathF.Min(p.ClipX + p.ClipWidth, p.X + p.Width);
                float b = MathF.Min(p.ClipY + p.ClipHeight, p.Y + p.Height);
                _ = _overlaySnapshot.TryAddOverlay(
                    new OverlayRect(l, t, r - l, b - t),
                    blockerMask,
                    occluded);
            }
        }

        RefocusRaviaIfNeeded();
    }

    private void OnOverlayFramePresentedInternal()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _overlayCount == 0)
        {
            return;
        }

        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            if (entry.DeferHideForSnapshot && entry.Listener?.IsOcclusionSnapshotPending != true)
            {
                entry.DeferHideForSnapshot = false;
                if (entry.HasPlacement)
                {
                    ApplyOverlayFrame(ref entry);
                }
            }
        }
    }

    private void RefocusRaviaIfNeeded()
    {
        if ((OverlayInputRouter.OnSnapshotChanged(ref _overlayRouter, in _overlaySnapshot) & OverlayFocusAction.FocusRaviaView) != 0)
        {
            FocusRaviaViewForOverlay();
        }
    }

    private void ApplyTrueUnderlayHiding(bool transparentSwapchainActive)
    {
        for (int i = 0; i < _underlayVisCount; i++)
        {
            ref UnderlayVisibility u = ref _underlayVis[i];
            bool hidden = !u.Visible || !transparentSwapchainActive;
            if (hidden == u.AppliedHidden)
            {
                continue;
            }

            int index = FindAttachedUnderlayIndex(u.HostId);
            if (index >= 0)
            {
                ref AttachedUnderlayEntry entry = ref _attachedUnderlays[index];
                if (entry.IsViewBacked && entry.ClipView != 0)
                {
                    ObjCRuntime.MsgSend_Void_Bool(entry.ClipView, _selSetHidden, hidden);
                }
                else if (entry.ClipLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void_Bool(entry.ClipLayer, _selSetHidden, hidden);
                }
            }

            u.AppliedHidden = hidden;
        }
    }

    private bool HasVisibleMaterialUnderlays()
    {
        for (int i = 0; i < _underlayVisCount; i++)
        {
            if (!_underlayVis[i].Visible)
            {
                continue;
            }

            int index = FindAttachedUnderlayIndex(_underlayVis[i].HostId);
            if (index >= 0 && _attachedUnderlays[index].IsMaterialUnderlay)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsDescendantOfRaviaView(nint candidateView) =>
        candidateView != 0 &&
        _view != 0 &&
        _selRespondsToSelectorOverlay != 0 &&
        _selIsDescendantOf != 0 &&
        ObjCRuntime.MsgSend_Bool_IntPtr(candidateView, _selRespondsToSelectorOverlay, _selIsDescendantOf) &&
        ObjCRuntime.MsgSend_Bool_IntPtr(candidateView, _selIsDescendantOf, _view);

    private bool IsFirstResponderInOverlay()
    {
        if (_overlayCount == 0 || _selFirstResponder == 0)
        {
            return false;
        }

        nint responder = ObjCRuntime.MsgSend_IntPtr(_window, _selFirstResponder);
        if (responder == 0 || responder == _view ||
            !ObjCRuntime.MsgSend_Bool_IntPtr(responder, _selRespondsToSelectorOverlay, _selIsDescendantOf))
        {
            return false;
        }

        for (int i = 0; i < _overlayCount; i++)
        {
            if (!_overlays[i].AppliedHidden && ObjCRuntime.MsgSend_Bool_IntPtr(responder, _selIsDescendantOf, _overlays[i].ClipView))
            {
                return true;
            }
        }

        return false;
    }

    private void FocusRaviaViewForOverlay()
    {
        if (ObjCRuntime.MsgSend_IntPtr(_window, _selFirstResponder) != _view)
        {
            _ = ObjCRuntime.MsgSend_IntPtr_IntPtr(_window, _selMakeFirstResponder, _view);
        }
    }

    private void FocusOverlayAt(float x, float y)
    {
        int hit = OverlayInputRouter.HitWeb(in _overlaySnapshot, x, y);
        if (hit < 0)
        {
            return;
        }

        // Snapshot overlays are appended in _overlays order (visible entries only); find the matching view.
        int visibleIndex = 0;
        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            if (!entry.HasPlacement || !entry.Placement.IsVisible)
            {
                continue;
            }

            if (visibleIndex++ == hit)
            {
                // D9: Preserve child NSTextField Field Editor or any descendant already owning firstResponder.
                nint currentResponder = _selFirstResponder != 0
                    ? ObjCRuntime.MsgSend_IntPtr(_window, _selFirstResponder)
                    : 0;
                if (currentResponder != 0 &&
                    ObjCRuntime.MsgSend_Bool_IntPtr(currentResponder, _selRespondsToSelectorOverlay, _selIsDescendantOf) &&
                    ObjCRuntime.MsgSend_Bool_IntPtr(currentResponder, _selIsDescendantOf, entry.ClipView))
                {
                    return;
                }

                _ = ObjCRuntime.MsgSend_IntPtr_IntPtr(_window, _selMakeFirstResponder, entry.ChildView);
                return;
            }
        }
    }

    private void ApplyOverlayFocusActions(OverlayFocusAction actions, float x, float y)
    {
        if ((actions & OverlayFocusAction.BlurRaviaText) != 0 && _overlayController is not null)
        {
            DiscardImeMarkedText();
            _overlayController.GetFocusedTarget(out uint componentId, out uint stableKey);
            _ = _overlayController.HandleNativeOverlayBlur(componentId, stableKey);
        }

        if ((actions & OverlayFocusAction.FocusWeb) != 0)
        {
            FocusOverlayAt(x, y);
        }

        if ((actions & OverlayFocusAction.FocusRaviaView) != 0)
        {
            FocusRaviaViewForOverlay();
        }
    }

    /// <summary>Routes a pointer event through <see cref="OverlayInputRouter"/>; returns <c>true</c> when the web owns it.</summary>
    private bool RouteOverlayPointer(ulong evType, float x, float y, KeyModifiers mods)
    {
        if (_overlayCount == 0)
        {
            OverlayInputRouter.ResetTransientCapture(ref _overlayRouter, ref _overlayButtons);
            return false;
        }

        OverlayInputKind kind;
        switch (evType)
        {
            case NsEventTypeLeftMouseDown:
                {
                    ulong pressed = _clsNSEventOverlay != 0 && _selPressedMouseButtons != 0
                        ? ObjCRuntime.MsgSend_Ulong(_clsNSEventOverlay, _selPressedMouseButtons)
                        : 0UL;
                    OverlayInputRouter.ReconcileBeforeMouseDown(ref _overlayRouter, ref _overlayButtons, 1, pressed);
                    kind = OverlayInputKind.Down;
                    break;
                }

            case NsEventTypeRightMouseDown:
                {
                    ulong pressed = _clsNSEventOverlay != 0 && _selPressedMouseButtons != 0
                        ? ObjCRuntime.MsgSend_Ulong(_clsNSEventOverlay, _selPressedMouseButtons)
                        : 0UL;
                    OverlayInputRouter.ReconcileBeforeMouseDown(ref _overlayRouter, ref _overlayButtons, 2, pressed);
                    kind = OverlayInputKind.Down;
                    break;
                }

            case NsEventTypeLeftMouseUp:
                _overlayButtons &= unchecked((byte)~1);
                kind = OverlayInputKind.Up;
                break;
            case NsEventTypeRightMouseUp:
                _overlayButtons &= unchecked((byte)~2);
                kind = OverlayInputKind.Up;
                break;
            case NsEventTypeLeftMouseDragged:
            case NsEventTypeRightMouseDragged:
                kind = OverlayInputKind.Drag;
                break;
            case NsEventTypeScrollWheel:
                kind = OverlayInputKind.Scroll;
                break;
            default:
                OverlayInputRouter.ResetTransientCapture(ref _overlayRouter, ref _overlayButtons);
                kind = OverlayInputKind.Move;
                break;
        }

        bool textFocused = _imeTarget is not null && _imeTarget.GetImeFocusState().IsFocused;
        OverlayRoute route = OverlayInputRouter.Decide(
            ref _overlayRouter,
            in _overlaySnapshot,
            new OverlayInputEvent(kind, x, y, _overlayButtons, raviaTextFocused: textFocused));
        if (route.EmitRaviaLeave)
        {
            _onPointer?.Invoke(new PointerInputEvent(PointerEventKind.Leave, modifiers: mods));
        }

        OverlayTarget previousCursor = _overlayCursorOwner;
        _overlayCursorOwner = route.CursorOwner;
        if (previousCursor == OverlayTarget.Web && route.CursorOwner == OverlayTarget.Ravia)
        {
            ApplyCurrentCursor();
        }

        ApplyOverlayFocusActions(route.FocusAction, x, y);
        return route.Target == OverlayTarget.Web;
    }

    /// <summary>Routes a key event; returns <c>true</c> when it was fully delivered to the overlay (skip Ravia handling).</summary>
    private bool RouteOverlayKey(nint ev, ushort keyCode, ulong rawMods, bool isFlagsChanged)
    {
        bool hasMeta = (rawMods & NsEventModifierFlagCommand) != 0;
        bool isEdit = hasMeta && keyCode is 0 or 6 or 7 or 8 or 9;
        OverlayRoute route = OverlayInputRouter.Decide(
            ref _overlayRouter,
            in _overlaySnapshot,
            new OverlayInputEvent(
                isFlagsChanged ? OverlayInputKind.FlagsChanged : OverlayInputKind.Key,
                firstResponderInOverlay: IsFirstResponderInOverlay(),
                isCmdEditShortcut: isEdit,
                isQuit: hasMeta && keyCode == 12));
        switch (route.KeyRoute)
        {
            case OverlayKeyRoute.WebSendEvent:
                ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
                return true;
            case OverlayKeyRoute.WebEditAction:
                nint action = keyCode switch
                {
                    8 => _selCopy,
                    9 => _selPaste,
                    7 => _selCut,
                    0 => _selSelectAll,
                    _ => (rawMods & NsEventModifierFlagShift) != 0 ? _selRedo : _selUndo,
                };
                _ = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(_nsApp, _selSendAction, action, 0, 0);
                return true;
            case OverlayKeyRoute.Quit:
                NotifyQuitRequestedFromAppKit();
                return true;
            default:
                return false;
        }
    }
}
