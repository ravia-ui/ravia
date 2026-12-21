namespace Ravia;

public sealed partial class ComponentHost
{
    private const int InitialErrorBoundaryLogCapacity = 16;

    internal readonly struct ErrorBoundaryTryScope
    {
        public readonly int PreviousDepth;
        public readonly int ChildLogStart;
        public readonly int PostPruneCallbackCount;
        public readonly uint MinNodeIndex;
        public readonly ulong AnimationAccessSeq;
        public readonly ulong VirtualizeTouchSeq;
        public readonly ulong ContextCommandBindSeq;
        public readonly ulong KeyedEventBindSeq;
        public readonly bool HasCheckpoint;

        public ErrorBoundaryTryScope(
            int previousDepth,
            int childLogStart,
            int postPruneCallbackCount,
            uint minNodeIndex,
            ulong animationAccessSeq,
            ulong virtualizeTouchSeq,
            ulong contextCommandBindSeq,
            ulong keyedEventBindSeq)
        {
            PreviousDepth = previousDepth;
            ChildLogStart = childLogStart;
            PostPruneCallbackCount = postPruneCallbackCount;
            MinNodeIndex = minNodeIndex;
            AnimationAccessSeq = animationAccessSeq;
            VirtualizeTouchSeq = virtualizeTouchSeq;
            ContextCommandBindSeq = contextCommandBindSeq;
            KeyedEventBindSeq = keyedEventBindSeq;
            HasCheckpoint = true;
        }
    }

    private int _errorBoundaryDepth;
    private ComponentId[]? _errorBoundaryChildLog;
    private int _errorBoundaryChildLogCount;

    /// <summary>Captures all active <see cref="FrameArena"/> counters before executing an <see cref="ErrorBoundary"/> child render pass (0 B GC).</summary>
    internal static ArenaOverlayCheckpoint CaptureArenaCheckpoint(FrameArena arena) => new(
        arena.NodeCount,
        arena.Utf8ByteCount,
        arena.VisualEffectCount,
        arena.RippleCount,
        arena.NodeExtCount,
        arena.RichTextSpanCount,
        arena.SelectionHighlightCount,
        arena.ImageCropCount,
        arena.GradientCount,
        arena.CanvasCommandCount,
        arena.CanvasPointCount,
        arena.NodeEffectCount,
        arena.ExtraShadowCount,
        arena.RootNodeIndex,
        arena.HasOverlays,
        ElementNode.NoneIndex,
        ElementNode.NoneIndex,
        0,
        ElementNode.NoneIndex,
        ElementNode.NoneIndex,
        ElementNode.NoneIndex,
        ElementNode.NoneIndex,
        arena.FxDescriptorCount,
        arena.InnerShadowCount,
        arena.LightSceneCount,
        arena.LightSourceCount,
        arena.LightOccluderCount,
        arena.ActiveCanvasScopeSeq,
        arena.ActiveCanvasScopeRevision);

    /// <summary>Enters a nested <see cref="ErrorBoundary"/> try-scope, recording child mounts/visits and side-table sequence watermarks (0 B steady-state GC).</summary>
    internal ErrorBoundaryTryScope BeginErrorBoundaryTry(uint minNodeIndex)
    {
        int prevDepth = _errorBoundaryDepth++;
        return new ErrorBoundaryTryScope(
            prevDepth,
            _errorBoundaryChildLogCount,
            _postPruneCallbackCount,
            minNodeIndex,
            _animations.CurrentAccessSeq,
            _virtualizeStates.CurrentTouchSeq,
            _contextCommands.CurrentBindSeq,
            _keyedEvents.CurrentBindSeq);
    }

    /// <summary>Commits a succeeded <see cref="ErrorBoundary"/> try-scope (0 B GC).</summary>
    internal void CommitErrorBoundaryTry(in ErrorBoundaryTryScope scope)
    {
        if (!scope.HasCheckpoint)
        {
            return;
        }

        _errorBoundaryDepth = scope.PreviousDepth;
        if (_errorBoundaryDepth == 0)
        {
            // Retain logged children while nested inside an outer ErrorBoundary so lexical-parent fragment
            // children inside an inner boundary still unmount if a subsequent outer sibling throws.
            _errorBoundaryChildLogCount = 0;
        }
    }

    /// <summary>
    /// Rolls back partial <see cref="FrameArena"/> state, immediately unmounts all child subtrees mounted or
    /// visited during the failed try-scope, and scrubs all 16 <see cref="ComponentHost"/> side-tables (0 B steady-state GC).
    /// </summary>
    internal unsafe void RollbackErrorBoundaryTry(
        in ErrorBoundaryTryScope scope,
        FrameArena? arena,
        in ArenaOverlayCheckpoint arenaCp)
    {
        if (!scope.HasCheckpoint)
        {
            return;
        }

        _errorBoundaryDepth = scope.PreviousDepth;

        if (arena is not null && !arena.IsDisposed)
        {
            RepairAndRestoreArenaCheckpoint(arena, in arenaCp);
        }

        if (_errorBoundaryChildLog is not null)
        {
            for (int i = _errorBoundaryChildLogCount - 1; i >= scope.ChildLogStart; i--)
            {
                ComponentId touchedId = _errorBoundaryChildLog[i];
                _errorBoundaryChildLog[i] = ComponentId.None;
                if (touchedId.IsValid)
                {
                    UnlinkAndUnmountForRollback(touchedId);
                }
            }
        }

        _errorBoundaryChildLogCount = scope.ChildLogStart;

        if (_postPruneCallbackCount > scope.PostPruneCallbackCount)
        {
            Array.Clear(_postPruneCallbacks, scope.PostPruneCallbackCount, _postPruneCallbackCount - scope.PostPruneCallbackCount);
            _postPruneCallbackCount = scope.PostPruneCallbackCount;
        }

        uint minNode = scope.MinNodeIndex;
        _accessibilityMetadata.RollbackNodesFrom(minNode, _currentFrame);
        _scrollStates.RollbackNodesFrom(minNode, _currentFrame);
        _virtualizeStates.RollbackFromTouchSeq(scope.VirtualizeTouchSeq);
        _textInputStates.RollbackNodesFrom(minNode, _currentFrame);
        _selectionAreas.RollbackNodesFrom(minNode, _currentFrame);
        _imageSlots.RollbackNodesFrom(minNode, _currentFrame);
        _viewportSlots.RollbackNodesFrom(minNode, _currentFrame);
        _videoSlots.RollbackNodesFrom(minNode, _currentFrame);
        _nativeHostSlots.RollbackNodesFrom(minNode, _currentFrame);
        _flipLayouts.RollbackNodesFrom(minNode, _currentFrame);
        _heroFlights.RollbackNodesFrom(minNode, _currentFrame);
        _animations.RollbackFromAccessSeq(scope.AnimationAccessSeq, _currentFrame);
        _contextCommands.RollbackFromBindSeq(scope.ContextCommandBindSeq);
        _keyedEvents.RollbackFromBindSeq(scope.KeyedEventBindSeq);
        _layoutSettleWaiters.RollbackNodesFrom(minNode, _currentFrame);
        _gestureTargets.RollbackNodesFrom(minNode, _currentFrame, _dragSession);
        _shortcutScopes.RollbackNodesFrom(minNode, _currentFrame);
        DropRoutes(rollback: minNode);
    }

    private void RecordErrorBoundaryChildTouch(ComponentId childId)
    {
        if (_errorBoundaryDepth <= 0 || !childId.IsValid)
        {
            return;
        }

        ComponentId[]? log = _errorBoundaryChildLog;
        if (log is null)
        {
            log = new ComponentId[InitialErrorBoundaryLogCapacity];
            _errorBoundaryChildLog = log;
        }
        else if (_errorBoundaryChildLogCount >= log.Length)
        {
            Array.Resize(ref log, log.Length * 2);
            _errorBoundaryChildLog = log;
        }

        log[_errorBoundaryChildLogCount++] = childId;
    }

    private void ResetErrorBoundaryTracking()
    {
        _errorBoundaryDepth = 0;
        _errorBoundaryChildLogCount = 0;
    }

    private void UnlinkAndUnmountForRollback(ComponentId childId)
    {
        if (!TryResolveSlot(childId, out int childSlot))
        {
            return;
        }

        int parentSlot = _entries[childSlot].ParentSlot;
        ushort parentGen = parentSlot > 0 && parentSlot <= _allocatedSlots
            ? _entries[parentSlot].Generation
            : (ushort)0;

        if (parentSlot > 0 && parentSlot <= _allocatedSlots && _entries[parentSlot].IsActive)
        {
            int prev = 0;
            int cursor = _entries[parentSlot].FirstChildSlot;
            while (cursor != 0)
            {
                int next = _entries[cursor].NextSiblingSlot;
                if (cursor == childSlot)
                {
                    if (prev == 0)
                    {
                        _entries[parentSlot].FirstChildSlot = next;
                    }
                    else
                    {
                        _entries[prev].NextSiblingSlot = next;
                    }

                    if (_entries[parentSlot].LastChildSlot == childSlot)
                    {
                        _entries[parentSlot].LastChildSlot = prev;
                    }

                    _entries[childSlot].NextSiblingSlot = 0;
                    break;
                }

                prev = cursor;
                cursor = next;
            }
        }

        try
        {
            UnmountSubtree(childSlot);
        }
        catch (Exception unmountEx)
        {
            NotifyUnhandledComponentException(unmountEx, "ErrorBoundary.UnmountRollback");
        }

        if (parentSlot > 0 &&
            parentSlot <= _allocatedSlots &&
            _entries[parentSlot].IsActive &&
            _entries[parentSlot].Generation == parentGen)
        {
            RecomputeDirtyDescendantUpward(parentSlot);
            if (!_entries[parentSlot].IsRendering)
            {
                RecomputeDescendantMetadata(parentSlot);
            }
        }
    }

    internal static unsafe void RepairAndRestoreArenaCheckpoint(FrameArena arena, in ArenaOverlayCheckpoint arenaCp)
    {
        uint currentEffects = arena.NodeEffectCount;
        for (uint fxSlot = arenaCp.NodeEffectCount + 1; fxSlot <= currentEffects; fxSlot++)
        {
            arena.SetActiveEffectHasRing((ushort)fxSlot, hasRing: false);
        }

        ElementNode* nodes = arena.GetActiveNodesPointer();
        uint keepCount = arenaCp.NodeCount;
        for (uint i = 0; i < keepCount; i++)
        {
            ElementNode* node = nodes + i;
            if (node->NextSiblingIndex != ElementNode.NoneIndex && node->NextSiblingIndex >= keepCount)
            {
                node->NextSiblingIndex = ElementNode.NoneIndex;
            }

            if (node->FirstChildIndex != ElementNode.NoneIndex)
            {
                if (node->FirstChildIndex >= keepCount)
                {
                    node->FirstChildIndex = ElementNode.NoneIndex;
                    node->ChildCount = 0;
                }
                else
                {
                    uint count = 0;
                    uint cur = node->FirstChildIndex;
                    while (cur != ElementNode.NoneIndex && cur < keepCount && count < keepCount)
                    {
                        count++;
                        ElementNode* curPtr = nodes + cur;
                        uint next = curPtr->NextSiblingIndex;
                        if (next != ElementNode.NoneIndex && next >= keepCount)
                        {
                            curPtr->NextSiblingIndex = ElementNode.NoneIndex;
                            break;
                        }

                        cur = next;
                    }

                    node->ChildCount = count;
                }
            }
        }

        arena.RestoreOverlayCheckpoint(in arenaCp);
    }
}
