using System.Diagnostics;

namespace Ravia;

public sealed partial class InteractionController
{
    private const float HorizontalPanSlopPt = 8f;
    private const float HorizontalPanSlopSq = HorizontalPanSlopPt * HorizontalPanSlopPt;
    private const float HorizontalPanDirectionalRatio = 1.25f;
    private const float HorizontalPanVelocityAlpha = 0.45f;

    private IHorizontalPanHandler? _pendingHorizontalPan;
    private IHorizontalPanHandler? _activeHorizontalPan;
    private float _horizontalPanStartX;
    private float _horizontalPanStartY;
    private float _horizontalPanLastX;
    private long _horizontalPanLastTimestamp;
    private float _horizontalPanVelocityX;

    /// <summary>True when a pointer press inside a bidirectional horizontal-pan viewport may promote into a horizontal swipe.</summary>
    public bool HasPendingHorizontalPan => _pendingHorizontalPan is not null;

    /// <summary>True while a directional bidirectional horizontal pan gesture (e.g., <c>&lt;PagerView&gt;</c>) is actively captured.</summary>
    public bool HasActiveHorizontalPan => _activeHorizontalPan is not null;

    private void TryArmHorizontalPan(FrameArena arena, ComponentHost host, float x, float y)
    {
        _ = CancelHorizontalPan(host);

        if (arena.HasOverlays &&
            (HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out _) ||
             HitTester.IsPointInOccludingOverlay(arena, x, y)))
        {
            return;
        }

        if (HasRawPointerMoveCapture(host) || host.ScrollStates.IsDraggingThumb)
        {
            return;
        }

        if (HasPointerCapture &&
            !host.TextInputStates.UseNativeTextInputOverlay &&
            host.TextInputStates.Contains(_capturedComponentId, _capturedStableKey))
        {
            return;
        }

        IHorizontalPanHandler? handler = host.TryFindHorizontalPanHandler(arena, x, y);
        if (handler is null)
        {
            return;
        }

        _pendingHorizontalPan = handler;
        _horizontalPanStartX = x;
        _horizontalPanStartY = y;
        _horizontalPanLastX = x;
        _horizontalPanLastTimestamp = Stopwatch.GetTimestamp();
        _horizontalPanVelocityX = 0f;
    }

    private bool TryProcessPanMove(ComponentHost host, float x, float y, KeyModifiers modifiers)
    {
        if (TryProcessEdgePanMove(host, x, y, modifiers))
        {
            _pendingHorizontalPan = null;
            return true;
        }

        return TryProcessHorizontalPanMove(host, x, y, modifiers);
    }

    private bool TryCompletePanUp(ComponentHost host, float x)
    {
        if (TryCompleteEdgePanUp(host, x))
        {
            _pendingHorizontalPan = null;
            return true;
        }

        return TryCompleteHorizontalPanUp(host, x);
    }

    private bool TryProcessHorizontalPanMove(ComponentHost host, float x, float y, KeyModifiers modifiers)
    {
        if (_activeHorizontalPan is null && _pendingHorizontalPan is null)
        {
            return false;
        }

        IHorizontalPanHandler candidate = _activeHorizontalPan ?? _pendingHorizontalPan!;
        if (!host.IsHorizontalPanHandlerRegistered(candidate))
        {
            _pendingHorizontalPan = null;
            _activeHorizontalPan = null;
            return false;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _horizontalPanLastTimestamp) / (double)Stopwatch.Frequency;
        float stepDx = x - _horizontalPanLastX;
        if (dt > 0.004 && dt < 0.25 && double.IsFinite(dt))
        {
            float instVx = (float)(stepDx / dt);
            bool reversed = (_horizontalPanVelocityX > 0f && instVx < 0f) || (_horizontalPanVelocityX < 0f && instVx > 0f);
            _horizontalPanVelocityX = _activeHorizontalPan is not null && !reversed
                ? (_horizontalPanVelocityX * (1f - HorizontalPanVelocityAlpha)) + (instVx * HorizontalPanVelocityAlpha)
                : instVx;
        }
        else if ((stepDx < 0f && _horizontalPanVelocityX > 0f) || (stepDx > 0f && _horizontalPanVelocityX < 0f))
        {
            _horizontalPanVelocityX = 0f;
        }

        _horizontalPanLastX = x;
        _horizontalPanLastTimestamp = now;

        float totalDx = x - _horizontalPanStartX;
        float totalDy = y - _horizontalPanStartY;

        if (_activeHorizontalPan is not null)
        {
            _activeHorizontalPan.OnHorizontalPanUpdate(totalDx, _horizontalPanVelocityX);
            return true;
        }

        float distSq = (totalDx * totalDx) + (totalDy * totalDy);
        if (distSq >= HorizontalPanSlopSq)
        {
            if (MathF.Abs(totalDx) > MathF.Abs(totalDy) * HorizontalPanDirectionalRatio)
            {
                IHorizontalPanHandler promoted = _pendingHorizontalPan!;
                _pendingHorizontalPan = null;
                _pendingEdgePan = null;
                _activeHorizontalPan = promoted;
                _ = CancelPointerPressAndCapture(host, modifiers);
                promoted.OnHorizontalPanUpdate(totalDx, _horizontalPanVelocityX);
                return true;
            }

            _pendingHorizontalPan = null;
        }

        return false;
    }

    private bool TryCompleteHorizontalPanUp(ComponentHost host, float x)
    {
        _pendingHorizontalPan = null;
        if (_activeHorizontalPan is null)
        {
            return false;
        }

        IHorizontalPanHandler active = _activeHorizontalPan;
        _activeHorizontalPan = null;
        float totalDx = x - _horizontalPanStartX;
        long elapsed = Stopwatch.GetTimestamp() - _horizontalPanLastTimestamp;
        double idleSec = elapsed / (double)Stopwatch.Frequency;
        float vx = idleSec > 0.08 ? 0f : _horizontalPanVelocityX;
        _horizontalPanVelocityX = 0f;

        if (host.IsHorizontalPanHandlerRegistered(active))
        {
            active.OnHorizontalPanEnd(totalDx, vx, cancelled: false);
        }

        return true;
    }

    private bool CancelHorizontalPan(ComponentHost host)
    {
        bool had = _pendingHorizontalPan is not null || _activeHorizontalPan is not null;
        _pendingHorizontalPan = null;
        if (_activeHorizontalPan is not null)
        {
            IHorizontalPanHandler active = _activeHorizontalPan;
            _activeHorizontalPan = null;
            float totalDx = _horizontalPanLastX - _horizontalPanStartX;
            float vx = _horizontalPanVelocityX;
            _horizontalPanVelocityX = 0f;
            if (host.IsHorizontalPanHandlerRegistered(active))
            {
                active.OnHorizontalPanEnd(totalDx, vx, cancelled: true);
            }
        }

        return had;
    }

    private bool ShouldBypassPageScrollForFocusedKeyInput(FrameArena arena)
    {
        if (_snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            return false;
        }

        if (!HitTester.TryFindNodeByKey(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            out HitTestMatch focusedNode))
        {
            return false;
        }

        if ((focusedNode.Flags & InteractionFlags.KeyInput) == 0 ||
            focusedNode.EventSlotId == ElementNode.NoEventSlot ||
            focusedNode.NodeIndex >= (uint)arena.ActiveNodes.Length)
        {
            return false;
        }

        return (arena.ActiveNodes[(int)focusedNode.NodeIndex].Style.Flags & StyleFlags.RoleScrollArea) == 0;
    }
}
