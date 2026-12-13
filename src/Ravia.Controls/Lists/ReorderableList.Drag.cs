namespace Ravia.Controls;

/// <summary>
/// Drag-session state, content-space target resolution, edge auto-scroll, post-drop settle and keyboard reordering
/// for <see cref="ReorderableList{TItem}"/> (0 B steady-state GC).
/// </summary>
public sealed partial class ReorderableList<TItem>
{
    private const int MaxAnchorCorrectionFrames = 3;

    // Pointer drag.
    private bool _dragging;
    private int _from = -1;
    private int _target = -1;
    private uint _dragKeyHash;
    private float _dragHeight;
    private float _grabOffsetY;
    private float _pointerY;
    private bool _pointerOutside;
    private float _vpTop;
    private float _vpLeft;
    private float _vpWidth;
    private float _fromTop;
    private float _targetTop;
    private float _targetHeight;
    private float _autoScrollV;
    private uint _wrapHint;
    private uint _vpHint;

    // Post-drop settle.
    private bool _settlePending;
    private bool _settling;
    private bool _settleCancelled;
    private int _settleFrom;
    private int _settleTo;
    private uint _settleKeyHash;
    private float _settleProxyTop;
    private float _settleScrollY;
    private float _settleExpectedViewportY = float.NaN;
    private int _anchorFramesLeft;

    // Keyboard grab.
    private bool _kbGrabbed;
    private int _kbOrigin;
    private int _kbIndex;

    // Window bookkeeping (index → wrapper key) for keyboard lookup.
    private uint[] _windowWrapKeys = new uint[32];
    private string?[] _movedMessages = [];
    private int _windowStart;
    private int _windowCount;

    /// <summary>Current resolved drop index while dragging (diagnostics/tests), or <c>-1</c>.</summary>
    internal int TargetIndex => _dragging ? _target : -1;

    /// <summary>True while drop/cancel settle springs are running.</summary>
    internal bool IsSettling => _settling || _settlePending;

    /// <summary>Current vertical scroll offset of the list viewport (tests/diagnostics).</summary>
    internal float ScrollOffsetForTest =>
        TryGetScrollMetrics(ScrollKey, out _, out float y, out _, out _, out _, out _) ? y : 0f;

    /// <summary>First mounted item index of the last render (tests/diagnostics).</summary>
    internal int FirstWindowIndexForTest => _windowStart;

    private void BeginPointerDrag(int index, float pointerY)
    {
        uint kh = KeyHash(index);
        _wrapHint = 0;
        if (!TryGetActiveLayoutBox(WrapKey(kh), ref _wrapHint, out LayoutBox row) ||
            !TryGetActiveLayoutBox(ScrollKey, ref _vpHint, out LayoutBox vp) ||
            !TryGetScrollMetrics(ScrollKey, out _, out float scrollY, out _, out _, out _, out _))
        {
            return;
        }

        if (_kbGrabbed)
        {
            _kbGrabbed = false;
        }

        _settlePending = false;
        _settling = false;
        _dragging = true;
        _pointerOutside = false;
        _from = index;
        _target = index;
        _dragKeyHash = kh;
        _dragHeight = MathF.Max(1f, row.Height);
        _pointerY = float.IsFinite(pointerY) ? pointerY : row.Y + (row.Height * 0.5f);
        _grabOffsetY = Math.Clamp(_pointerY - row.Y, 0f, _dragHeight);
        _vpTop = vp.Y;
        _vpLeft = vp.X;
        _vpWidth = vp.Width;
        _fromTop = row.Y - vp.Y + scrollY;
        _targetTop = _fromTop;
        _targetHeight = _dragHeight;
        OnReorderStart.Invoke(index);
        StateHasChanged();
    }

    private void FinishPointerDrag(bool cancelled)
    {
        if (!_dragging)
        {
            return;
        }

        _ = TryGetScrollMetrics(ScrollKey, out _, out float scrollY, out _, out _, out _, out _);
        int from = _from;
        int to = Math.Clamp(_target, 0, Math.Max(0, Count - 1));
        _dragging = false;
        if (_autoScrollV != 0f)
        {
            _autoScrollV = 0f;
            SetScrollAutoVelocity(ScrollKey, 0f, 0f);
        }

        _settlePending = true;
        _settleCancelled = cancelled || from == to;
        _settleFrom = from;
        _settleTo = cancelled ? from : to;
        _settleKeyHash = _dragKeyHash;
        _settleProxyTop = _pointerY - _grabOffsetY - _vpTop + scrollY;
        _settleScrollY = scrollY;

        float slotTop = _settleCancelled
            ? _fromTop
            : from < to ? _targetTop + _targetHeight - _dragHeight : _targetTop;
        _settleExpectedViewportY = slotTop - scrollY;
        _anchorFramesLeft = _settleCancelled ? 0 : MaxAnchorCorrectionFrames;

        if (cancelled)
        {
            OnReorderCancel.Invoke(from);
        }
        else if (from != to)
        {
            OnReorder.Invoke(new ReorderEvent(from, to));
        }

        StateHasChanged();
    }

    /// <summary>
    /// Resolves the drop index for the pointer's content-space Y. Mounted rows use measured extents; rows above or
    /// below the mounted window use the virtualizer's spacer averages.
    /// </summary>
    private void ResolveTarget(in VirtualizeWindow window, float scrollY)
    {
        int count = Count;
        if (count == 0)
        {
            _target = -1;
            return;
        }

        float contentY = _pointerY - _vpTop + scrollY;
        int start = window.StartIndex;
        int end = Math.Min(window.EndIndex, count);
        float top = window.TopSpacerPx;
        if (contentY < top && start > 0)
        {
            float avg = top / start;
            int idx = avg > 0.5f ? (int)MathF.Floor(MathF.Max(0f, contentY) / avg) : 0;
            SetTarget(Math.Clamp(idx, 0, start - 1), idx * avg, avg);
            return;
        }

        float y = top;
        for (int i = start; i < end; i++)
        {
            float h = MeasuredHeight(i);
            if (contentY < y + h || i == count - 1)
            {
                SetTarget(i, y, h);
                return;
            }

            y += h;
        }

        int remaining = count - end;
        if (remaining > 0)
        {
            float avg = window.BottomSpacerPx > 0.5f ? window.BottomSpacerPx / remaining : SafeEstimate;
            int offset = (int)MathF.Floor(MathF.Max(0f, contentY - y) / avg);
            int idx = Math.Clamp(end + offset, end, count - 1);
            SetTarget(idx, y + ((idx - end) * avg), avg);
            return;
        }

        SetTarget(count - 1, y, SafeEstimate);
    }

    private void SetTarget(int index, float top, float height)
    {
        _target = index;
        _targetTop = index == _from ? _fromTop : top;
        _targetHeight = index == _from ? _dragHeight : height;
    }

    private float SafeEstimate => float.IsFinite(EstimatedItemHeight) && EstimatedItemHeight >= 8f ? EstimatedItemHeight : 56f;

    private float MeasuredHeight(int index)
    {
        if (_dragging && index == _from)
        {
            return _dragHeight;
        }

        return TryGetSettledLayoutBox(out LayoutBox box, WrapKey(KeyHash(index))) && box.Height > 0.5f
            ? box.Height
            : SafeEstimate;
    }

    private float ComputeAutoScrollVelocity(float viewportHeight)
    {
        float edge = float.IsFinite(AutoScrollEdgePt) && AutoScrollEdgePt > 0f ? AutoScrollEdgePt : 48f;
        float max = float.IsFinite(AutoScrollMaxSpeed) && AutoScrollMaxSpeed > 0f ? AutoScrollMaxSpeed : 900f;
        if (viewportHeight <= edge * 2f)
        {
            edge = viewportHeight * 0.25f;
        }

        if (_pointerOutside)
        {
            return 0f;
        }

        float y = _pointerY - _vpTop;
        if (y > viewportHeight - edge)
        {
            return max * MathF.Min(1f, (y - (viewportHeight - edge)) / edge);
        }

        if (y < edge)
        {
            return -max * MathF.Min(1f, (edge - y) / edge);
        }

        return 0f;
    }

    /// <summary>GPU displacement of a non-dragged row while dragging (rows between source and target slide by the source height).</summary>
    private float DisplacementTarget(int index)
    {
        if (!_dragging || index == _from || _target < 0)
        {
            return 0f;
        }

        if (_from < _target && index > _from && index <= _target)
        {
            return -_dragHeight;
        }

        if (_target < _from && index >= _target && index < _from)
        {
            return _dragHeight;
        }

        return 0f;
    }

    /// <summary>Runs once on the first render after a drop/cancel: snaps or kicks the settle springs.</summary>
    private void BeginSettle(scoped ref FrameBuilder b, ComponentId selfId, int windowStart, int windowEnd)
    {
        _settlePending = false;
        int count = Count;
        bool applied = !_settleCancelled &&
            (KeySelector is null || ((uint)_settleTo < (uint)count && KeyHash(_settleTo) == _settleKeyHash));
        float slotTop;
        if (applied)
        {
            // The app moved the item: rows between the old and new index already sit at their new layout positions.
            int lo = Math.Min(_settleFrom, _settleTo);
            int hi = Math.Min(Math.Max(_settleFrom, _settleTo), count - 1);
            for (int i = lo; i <= hi; i++)
            {
                uint kh = KeyHash(i);
                if (kh != _settleKeyHash)
                {
                    b.SetSpringValue(selfId, DisplaceKey(kh), 0f, in DisplaceSpring);
                }
            }

            slotTop = _settleExpectedViewportY + _settleScrollY;
        }
        else
        {
            _anchorFramesLeft = 0;
            slotTop = _fromTop;
        }

        float offset = _settleProxyTop - slotTop;
        int droppedIndex = applied ? _settleTo : _settleFrom;
        if (droppedIndex >= windowStart && droppedIndex < windowEnd)
        {
            b.KickSpring(selfId, DisplaceKey(_settleKeyHash), offset, 0f, 0f, in DisplaceSpring);
        }
        else
        {
            // Virtualized out: nothing would sample the spring, so a kick would keep an animation slot alive (no idle).
            b.SetSpringValue(selfId, DisplaceKey(_settleKeyHash), 0f, in DisplaceSpring);
        }

        _settling = true;
    }

    /// <summary>Keeps the dropped row where it was released when stale off-window measurements shift content.</summary>
    private void ApplyAnchorCorrection()
    {
        if (_anchorFramesLeft <= 0 || !float.IsFinite(_settleExpectedViewportY))
        {
            return;
        }

        _anchorFramesLeft--;
        if (!TryGetSettledLayoutBox(out LayoutBox box, WrapKey(_settleKeyHash)) ||
            !TryGetSettledLayoutBox(out LayoutBox vp, ScrollKey) ||
            !TryGetScrollMetrics(ScrollKey, out float sx, out float sy, out _, out _, out _, out _))
        {
            return;
        }

        float delta = (box.Y - vp.Y) - _settleExpectedViewportY;
        if (MathF.Abs(delta) > 0.5f)
        {
            SetScrollOffset(ScrollKey, sx, sy + delta);
        }
    }

    private int IndexForWrapKey(uint stableKey)
    {
        for (int i = 0; i < _windowCount; i++)
        {
            if (_windowWrapKeys[i] == stableKey)
            {
                return _windowStart + i;
            }
        }

        return -1;
    }

    private void HandleRowKey(uint stableKey, KeyCode key, KeyModifiers mods)
    {
        int index = IndexForWrapKey(stableKey);
        if (index < 0 || _dragging)
        {
            return;
        }

        bool alt = (mods & KeyModifiers.Alt) != 0;
        if (!_kbGrabbed)
        {
            if ((key == KeyCode.Space || key == KeyCode.Enter) && RowCanDrag(index))
            {
                _kbGrabbed = true;
                _kbOrigin = index;
                _kbIndex = index;
                Announce(AnnounceKind.Grabbed, index);
                StateHasChanged();
            }
            else if (alt && (key == KeyCode.Up || key == KeyCode.Down))
            {
                _ = KeyboardStep(index, key == KeyCode.Up ? -1 : 1);
            }

            return;
        }

        switch (key)
        {
            case KeyCode.Up:
            case KeyCode.Down:
                if (KeyboardStep(_kbIndex, key == KeyCode.Up ? -1 : 1) is int next and >= 0)
                {
                    _kbIndex = next;
                }

                break;
            case KeyCode.Space:
            case KeyCode.Enter:
                _kbGrabbed = false;
                Announce(AnnounceKind.Dropped, _kbIndex);
                StateHasChanged();
                break;
            case KeyCode.Escape:
                KeyboardRestore();
                break;
        }
    }

    private int KeyboardStep(int index, int delta)
    {
        int count = Count;
        int next = index + delta;
        if (!RowCanDrag(index) || next < 0 || next >= count)
        {
            return -1;
        }

        OnReorder.Invoke(new ReorderEvent(index, next));
        _ensureVisibleIndex = next;
        _ensureVisibleKey++;
        Announce(AnnounceKind.Moved, next);
        StateHasChanged();
        return next;
    }

    private void KeyboardRestore()
    {
        int origin = _kbOrigin;
        int current = _kbIndex;
        _kbGrabbed = false;
        if (current != origin && (uint)current < (uint)Count)
        {
            OnReorder.Invoke(new ReorderEvent(current, Math.Clamp(origin, 0, Count - 1)));
            _ensureVisibleIndex = origin;
            _ensureVisibleKey++;
        }

        OnReorderCancel.Invoke(origin);
        Announce(AnnounceKind.Cancelled, origin);
        StateHasChanged();
    }

    private enum AnnounceKind : byte
    {
        Grabbed,
        Moved,
        Dropped,
        Cancelled,
    }

    private void Announce(AnnounceKind kind, int index)
    {
        if (!AnnounceReorder || Bridge.AccessibilityAnnouncer is not { IsSupported: true } announcer)
        {
            return;
        }

        // Event-time only (never per frame). The bridge API takes a string, so the per-step "Moved" message is
        // cached per position (reset when the count changes): repeated keyboard steps allocate 0 B in steady state.
        int position = index + 1;
        int count = Count;
        string message = kind switch
        {
            AnnounceKind.Grabbed => $"Grabbed item {position} of {count}. Use arrow keys to move, Space to drop, Escape to cancel.",
            AnnounceKind.Moved => MovedMessage(index, count),
            AnnounceKind.Dropped => $"Dropped at position {position} of {count}.",
            _ => $"Reorder cancelled. Item returned to position {position}.",
        };
        announcer.Announce(message);
    }

    private string MovedMessage(int index, int count)
    {
        if (_movedMessages.Length != count)
        {
            _movedMessages = count > 0 ? new string?[count] : [];
        }

        if ((uint)index >= (uint)_movedMessages.Length)
        {
            return $"Moved to position {index + 1} of {count}.";
        }

        return _movedMessages[index] ??= $"Moved to position {index + 1} of {count}.";
    }

    private void RecordWindow(int start, int count)
    {
        if (_windowWrapKeys.Length < count)
        {
            _windowWrapKeys = new uint[Math.Max(count, _windowWrapKeys.Length * 2)];
        }

        _windowStart = start;
        _windowCount = count;
    }
}
