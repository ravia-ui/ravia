using System.Diagnostics;

namespace Ravia;

public sealed partial class InteractionController
{
    private const float EdgePanSlopPt = 8f;
    private const float EdgePanDirectionalRatio = 1.5f;
    private const float EdgePanVelocityAlpha = 0.45f;

    private IEdgePanHandler? _pendingEdgePan;
    private IEdgePanHandler? _activeEdgePan;
    private float _edgePanStartX;
    private float _edgePanStartY;
    private float _edgePanLastX;
    private long _edgePanLastTimestamp;
    private float _edgePanVelocityX;

    /// <summary>True when a leading-edge pointer press may promote into a directional edge pan.</summary>
    public bool HasPendingEdgePan => _pendingEdgePan is not null;

    /// <summary>True while a directional leading-edge pan gesture (e.g., iOS swipe-back) is actively captured.</summary>
    public bool HasActiveEdgePan => _activeEdgePan is not null;

    /// <summary>
    /// Returns <c>true</c> if a Back navigation action would currently be consumed by IME preedit,
    /// an open <see cref="StyleFlags.OverlayPortal"/> with an event handler, or a mounted <see cref="IBackHandler"/>.
    /// </summary>
    public bool CanHandleBack(FrameArena arena, ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (_snapshot.FocusedComponentId != 0 &&
            _snapshot.FocusedStableKey != 0 &&
            host.TextInputStates.TryGetSlot(_snapshot.FocusedComponentId, _snapshot.FocusedStableKey) is { } slot &&
            slot.Buffer.HasMarkedText)
        {
            return true;
        }

        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal, out HitTestMatch overlay, requireEventSlot: true) &&
            overlay.ComponentId != 0 &&
            overlay.EventSlotId != 0)
        {
            return true;
        }

        return host.CanHandleBack(isEscape: false);
    }

    /// <summary>
    /// Dispatches a platform Back action in strict visual z-order: active IME preedit → topmost
    /// <see cref="StyleFlags.OverlayPortal"/> (<see cref="UiEventKind.Close"/>) → LIFO mounted
    /// <see cref="IBackHandler"/> stack. Returns <c>false</c> when unhandled so the OS can take default action.
    /// </summary>
    public bool HandleBack(
        FrameArena arena,
        ComponentHost host,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (TryCancelImeOnEscape(host))
        {
            return true;
        }

        if (TryDismissOverlayOnCloseKey(arena, host, KeyCode.NavigateBack, modifiers))
        {
            return true;
        }

        return host.TryHandleBack(isEscape: false);
    }

    private void TryArmEdgePan(FrameArena arena, ComponentHost host, float x, float y)
    {
        _ = CancelEdgePan(host);
        if (arena.HasOverlays &&
            (HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out _) ||
             HitTester.IsPointInOccludingOverlay(arena, x, y)))
        {
            return;
        }

        IEdgePanHandler? handler = host.TryFindEdgePanHandler(x, y);
        if (handler is null)
        {
            return;
        }

        _pendingEdgePan = handler;
        _edgePanStartX = x;
        _edgePanStartY = y;
        _edgePanLastX = x;
        _edgePanLastTimestamp = Stopwatch.GetTimestamp();
        _edgePanVelocityX = 0f;
    }

    private bool TryProcessEdgePanMove(ComponentHost host, float x, float y, KeyModifiers modifiers)
    {
        if (_activeEdgePan is null && _pendingEdgePan is null)
        {
            return false;
        }

        IEdgePanHandler candidate = _activeEdgePan ?? _pendingEdgePan!;
        if (!host.IsEdgePanHandlerRegistered(candidate))
        {
            _pendingEdgePan = null;
            _activeEdgePan = null;
            return false;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _edgePanLastTimestamp) / (double)Stopwatch.Frequency;
        float stepDx = x - _edgePanLastX;
        if (dt > 0.004 && dt < 0.25 && double.IsFinite(dt))
        {
            float instVx = (float)(stepDx / dt);
            bool reversed = (_edgePanVelocityX > 0f && instVx < 0f) || (_edgePanVelocityX < 0f && instVx > 0f);
            _edgePanVelocityX = _activeEdgePan is not null && !reversed
                ? (_edgePanVelocityX * (1f - EdgePanVelocityAlpha)) + (instVx * EdgePanVelocityAlpha)
                : instVx;
        }
        else if ((stepDx < 0f && _edgePanVelocityX > 0f) || (stepDx > 0f && _edgePanVelocityX < 0f))
        {
            _edgePanVelocityX = 0f;
        }

        _edgePanLastX = x;
        _edgePanLastTimestamp = now;

        float totalDx = x - _edgePanStartX;
        float totalDy = y - _edgePanStartY;

        if (_activeEdgePan is not null)
        {
            _activeEdgePan.OnEdgePanUpdate(MathF.Max(0f, totalDx), _edgePanVelocityX);
            return true;
        }

        if (totalDx > EdgePanSlopPt && totalDx > MathF.Abs(totalDy) * EdgePanDirectionalRatio)
        {
            IEdgePanHandler promoted = _pendingEdgePan!;
            _pendingEdgePan = null;
            _activeEdgePan = promoted;
            _ = CancelPointerPressAndCapture(host, modifiers);
            promoted.OnEdgePanUpdate(totalDx, _edgePanVelocityX);
            return true;
        }

        if (MathF.Abs(totalDy) > EdgePanSlopPt || totalDx < -EdgePanSlopPt)
        {
            _pendingEdgePan = null;
        }

        return false;
    }

    private bool TryCompleteEdgePanUp(ComponentHost host, float x)
    {
        _pendingEdgePan = null;
        if (_activeEdgePan is null)
        {
            return false;
        }

        IEdgePanHandler active = _activeEdgePan;
        _activeEdgePan = null;
        float totalDx = MathF.Max(0f, x - _edgePanStartX);
        long elapsed = Stopwatch.GetTimestamp() - _edgePanLastTimestamp;
        double idleSec = elapsed / (double)Stopwatch.Frequency;
        float vx = idleSec > 0.08 ? 0f : _edgePanVelocityX;
        _edgePanVelocityX = 0f;

        if (host.IsEdgePanHandlerRegistered(active))
        {
            active.OnEdgePanEnd(totalDx, vx, cancelled: false);
        }

        return true;
    }

    private bool CancelEdgePan(ComponentHost host)
    {
        bool had = _pendingEdgePan is not null || _activeEdgePan is not null;
        _pendingEdgePan = null;
        if (_activeEdgePan is not null)
        {
            IEdgePanHandler active = _activeEdgePan;
            _activeEdgePan = null;
            float totalDx = MathF.Max(0f, _edgePanLastX - _edgePanStartX);
            float vx = _edgePanVelocityX;
            _edgePanVelocityX = 0f;
            if (host.IsEdgePanHandlerRegistered(active))
            {
                active.OnEdgePanEnd(totalDx, vx, cancelled: true);
            }
        }

        return had;
    }
    private bool TryDismissOverlayOnOutsideClick(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        if (!arena.HasOverlays)
        {
            return false;
        }

        if (!HitTester.TryFindTopmostOverlay(
            arena,
            StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick,
            out HitTestMatch overlay))
        {
            return false;
        }

        if (HitTester.IsPointInsideOverlayOrAnchor(arena, overlay.NodeIndex, x, y))
        {
            return false;
        }

        if (overlay.ComponentId != 0 && overlay.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(overlay.ComponentId),
                overlay.EventSlotId,
                new UiEvent(
                    UiEventKind.Close,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: overlay.NodeIndex,
                    stableKey: overlay.StableKey));
            return true;
        }

        return false;
    }

    private bool TryDismissOverlayOnEscape(
        FrameArena arena,
        ComponentHost host,
        KeyModifiers modifiers) =>
        TryDismissOverlayOnCloseKey(arena, host, KeyCode.Escape, modifiers);

    private static bool TryDismissOverlayOnCloseKey(
        FrameArena arena,
        ComponentHost host,
        KeyCode closeKey,
        KeyModifiers modifiers)
    {
        if (!arena.HasOverlays)
        {
            return false;
        }

        if (!HitTester.TryFindTopmostOverlay(
            arena,
            StyleFlags.OverlayPortal,
            out HitTestMatch overlay,
            requireEventSlot: true))
        {
            return false;
        }

        if (overlay.ComponentId == 0 || overlay.EventSlotId == 0)
        {
            return false;
        }

        return host.DispatchEvent(
            new ComponentId(overlay.ComponentId),
            overlay.EventSlotId,
            new UiEvent(
                UiEventKind.Close,
                keyCode: (ushort)closeKey,
                modifiers: (byte)modifiers,
                nodeIndex: overlay.NodeIndex,
                stableKey: overlay.StableKey));
    }

    private bool HandleTabFocus(FrameArena arena, ComponentHost host, KeyModifiers modifiers)
    {
        bool reverse = (modifiers & KeyModifiers.Shift) != 0;

        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch trappedOverlay))
        {
            if (trappedOverlay.ComponentId != 0 &&
                host.TryGetComponent(new ComponentId(trappedOverlay.ComponentId), out RaviaComponent? owner) &&
                owner is IOverlayTabHandler tabHandler &&
                tabHandler.TryHandleOverlayTab(trappedOverlay.StableKey, modifiers))
            {
                return true;
            }

            HitTestMatch trappedNext = FocusNavigator.StepFocusInSubtree(
                arena.ActiveNodes,
                trappedOverlay.NodeIndex,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                reverse);

            if (!trappedNext.Found)
            {
                // Zero-focusable-child no-op trap: consume Tab so focus never escapes to background.
                return true;
            }

            return ApplyFocusTarget(
                host,
                trappedNext.ComponentId,
                trappedNext.StableKey,
                trappedNext.EventSlotId,
                trappedNext.NodeIndex,
                modifiers,
                isKeyboardFocus: true);
        }

        HitTestMatch next = FocusNavigator.StepFocus(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            reverse);

        if (!next.Found)
        {
            return false;
        }

        return ApplyFocusTarget(host, next.ComponentId, next.StableKey, next.EventSlotId, next.NodeIndex, modifiers, isKeyboardFocus: true);
    }

    private bool ReconcileOverlayFocusTraps(FrameArena arena, ComponentHost host)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint root = arena.RootNodeIndex;
        bool changed = false;

        // Pop any trapped overlays that closed and restore saved focus cleanly.
        while (_focusTrapDepth > 0)
        {
            ref readonly FocusTrapEntry top = ref _focusTrapStack[_focusTrapDepth - 1];
            bool stillOpen = arena.HasOverlays &&
                HitTester.TryFindNodeByKey(nodes, root, top.OverlayComponentId, top.OverlayStableKey, out HitTestMatch m) &&
                (nodes[(int)m.NodeIndex].Style.Flags & (StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap)) ==
                    (StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap) &&
                HitTester.IsOverlayVisible(arena, m.NodeIndex);
            if (stillOpen)
            {
                break;
            }

            FocusTrapEntry popped = top;
            _focusTrapDepth--;

            if (popped.SavedFocusComponentId != 0 &&
                popped.SavedFocusStableKey != 0 &&
                HitTester.TryFindNodeByKey(nodes, root, popped.SavedFocusComponentId, popped.SavedFocusStableKey, out HitTestMatch restored))
            {
                changed |= ApplyFocusTarget(
                    host,
                    restored.ComponentId,
                    restored.StableKey,
                    restored.EventSlotId,
                    restored.NodeIndex,
                    KeyModifiers.None,
                    isKeyboardFocus: popped.SavedFocusWasKeyboard);
            }
        }

        // Check whether a new focus-trapped overlay opened on top.
        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch activeTrap) &&
            activeTrap.ComponentId != 0 &&
            activeTrap.StableKey != 0)
        {
            bool alreadyTracked = false;
            for (int i = 0; i < _focusTrapDepth; i++)
            {
                if (_focusTrapStack[i].OverlayComponentId == activeTrap.ComponentId &&
                    _focusTrapStack[i].OverlayStableKey == activeTrap.StableKey)
                {
                    alreadyTracked = true;
                    break;
                }
            }

            if (!alreadyTracked && _focusTrapDepth < MaxFocusTrapDepth)
            {
                bool savedKeyboard = _snapshot.IsKeyboardFocus;
                _focusTrapStack[_focusTrapDepth++] = new FocusTrapEntry
                {
                    OverlayComponentId = activeTrap.ComponentId,
                    OverlayStableKey = activeTrap.StableKey,
                    SavedFocusComponentId = _snapshot.FocusedComponentId,
                    SavedFocusStableKey = _snapshot.FocusedStableKey,
                    SavedFocusEventSlotId = _focusedEventSlotId,
                    SavedFocusWasKeyboard = savedKeyboard,
                };

                HitTestMatch firstInTrap = FocusNavigator.FindFirstFocusableInSubtree(nodes, activeTrap.NodeIndex);
                if (firstInTrap.Found)
                {
                    changed |= ApplyFocusTarget(
                        host,
                        firstInTrap.ComponentId,
                        firstInTrap.StableKey,
                        firstInTrap.EventSlotId,
                        firstInTrap.NodeIndex,
                        KeyModifiers.None,
                        isKeyboardFocus: savedKeyboard);
                }
                else
                {
                    // Blur background focus while a 0-focusable-child modal trap is active so background
                    // controls cannot receive typing or Enter/Space activation; SavedFocus restores on close.
                    changed |= ApplyFocusTarget(
                        host,
                        0u,
                        0u,
                        ElementNode.NoEventSlot,
                        ElementNode.NoneIndex,
                        KeyModifiers.None);
                }
            }
        }

        return changed;
    }
}
