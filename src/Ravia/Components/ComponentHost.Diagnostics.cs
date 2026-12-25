namespace Ravia;

public sealed partial class ComponentHost
{
    private struct DiagnosticsBaseKeySlot
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint BaseKey;
    }

    private struct DiagnosticsOverrideSlot
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public StyleOverride Patch;
    }

    private DiagnosticsBaseKeySlot[] _diagnosticsBaseKeys = Array.Empty<DiagnosticsBaseKeySlot>();
    private int _diagnosticsBaseKeyCount;
    private DiagnosticsOverrideSlot[] _diagnosticsOverrides = Array.Empty<DiagnosticsOverrideSlot>();
    private int _diagnosticsOverrideCount;
    private bool _isDiagnosticsAttached;
    private Action<Exception, string>? _diagnosticsErrorSink;
    private Action<Exception, string>? _crashErrorSink;

    /// <inheritdoc />
    public bool IsDiagnosticsAttached => _isDiagnosticsAttached;

    /// <inheritdoc />
    public bool HasDiagnosticsOverrides => _diagnosticsOverrideCount > 0;

    /// <summary>
    /// Resolves the declared <see cref="RaviaComponent.StyleTarget"/> of an active mounted component
    /// for cold diagnostics inspection (zero reflection, zero steady-state overhead).
    /// </summary>
    public bool TryGetComponentStyleTarget(ComponentId id, out StyleTargetId target, out string? targetName)
    {
        if (TryGetComponent(id, out RaviaComponent? comp) && comp.StyleTarget.IsValid)
        {
            target = comp.StyleTarget;
            targetName = ResolveComponentStyleTargetDisplayName(comp, target);
            return true;
        }

        target = StyleTargetId.None;
        targetName = null;
        return false;
    }

    /// <inheritdoc />
    public void RecordStyledRootNode(ComponentId ownerId, uint nodeIndex)
    {
        if (nodeIndex != ElementNode.NoneIndex &&
            TryResolveSlot(ownerId, out int slot) &&
            _entries[slot].CachedStyledRootNodeIndex == ElementNode.NoneIndex)
        {
            _entries[slot].CachedStyledRootNodeIndex = nodeIndex;
        }
    }

    /// <inheritdoc />
    public void RecordStyledRootConditions(ComponentId ownerId, StyleConditionFlags conditions)
    {
        if (TryResolveSlot(ownerId, out int slot) &&
            !_entries[slot].HasCachedStyledRootConditions)
        {
            _entries[slot].CachedStyledRootConditions = conditions;
            _entries[slot].HasCachedStyledRootConditions = true;
        }
    }

    /// <summary>
    /// Returns the <see cref="StyleConditionFlags"/> used when <paramref name="id"/> resolved its root
    /// style on its most recent render, or <c>false</c> if none were recorded (0 B GC).
    /// </summary>
    public bool TryGetComponentStyledRootConditions(ComponentId id, out StyleConditionFlags conditions)
    {
        if (TryResolveSlot(id, out int slot) && _entries[slot].HasCachedStyledRootConditions)
        {
            conditions = _entries[slot].CachedStyledRootConditions;
            return true;
        }

        conditions = StyleConditionFlags.None;
        return false;
    }

    /// <summary>
    /// Returns the active-arena root <see cref="ElementNode"/> index emitted by <paramref name="id"/>
    /// on its most recent render, or <c>false</c> when the component emitted zero nodes (0 B GC).
    /// </summary>
    public bool TryGetComponentRootNodeIndex(ComponentId id, out uint rootNodeIndex)
    {
        if (TryResolveSlot(id, out int slot))
        {
            ref ComponentEntry entry = ref _entries[slot];
            if (entry.CachedNodeCount > 0)
            {
                rootNodeIndex = entry.CachedNodeStart;
                return true;
            }
        }

        rootNodeIndex = ElementNode.NoneIndex;
        return false;
    }

    /// <summary>
    /// Returns the active-arena <see cref="ElementNode"/> index that received <paramref name="id"/>'s
    /// resolved root style on its most recent render, falling back to its first emitted node when no
    /// explicit styled root was recorded (0 B GC).
    /// </summary>
    public bool TryGetComponentStyledRootNodeIndex(ComponentId id, out uint styledRootNodeIndex)
    {
        if (TryResolveSlot(id, out int slot))
        {
            ref ComponentEntry entry = ref _entries[slot];
            if (entry.CachedStyledRootNodeIndex != ElementNode.NoneIndex)
            {
                styledRootNodeIndex = entry.CachedStyledRootNodeIndex;
                return true;
            }

            if (entry.CachedNodeCount > 0)
            {
                styledRootNodeIndex = entry.CachedNodeStart;
                return true;
            }
        }

        styledRootNodeIndex = ElementNode.NoneIndex;
        return false;
    }

    /// <summary>
    /// Finds the innermost active styled component whose resolved root node (or first emitted node
    /// when no explicit styled root was recorded and the node is not owned by another component) is
    /// <paramref name="nodeIndex"/> (cold diagnostics lookup).
    /// </summary>
    public bool TryFindComponentByStyledRootNode(
        uint nodeIndex,
        out ComponentId componentId,
        out StyleTargetId target,
        out string? targetName,
        uint nodeComponentId = 0u,
        uint activeArenaGeneration = 0u)
    {
        componentId = ComponentId.None;
        target = StyleTargetId.None;
        targetName = null;
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return false;
        }

        int explicitMatchSlot = 0;
        int explicitMatchDepth = -1;
        int fallbackMatchSlot = 0;
        int fallbackMatchDepth = -1;

        for (int slot = 1; slot <= _allocatedSlots; slot++)
        {
            ref readonly ComponentEntry entry = ref _entries[slot];
            if (!entry.IsActive ||
                entry.Instance is not { } instance ||
                !instance.StyleTarget.IsValid)
            {
                continue;
            }

            // Use CachedArenaGeneration when available so nested controls inside memoized components
            // (whose VisitedFrame is not bumped on parent memo hit, only CachedArenaGeneration) still match.
            bool isCurrent = activeArenaGeneration != 0u
                ? entry.CachedArenaGeneration == activeArenaGeneration
                : (_currentFrame == 0u || entry.VisitedFrame == _currentFrame);
            if (!isCurrent)
            {
                continue;
            }

            if (entry.CachedStyledRootNodeIndex == nodeIndex)
            {
                int depth = GetSlotDepth(slot);
                if (depth >= explicitMatchDepth)
                {
                    explicitMatchDepth = depth;
                    explicitMatchSlot = slot;
                }
            }
            else if (entry.CachedStyledRootNodeIndex == ElementNode.NoneIndex &&
                     entry.CachedNodeCount > 0 &&
                     entry.CachedNodeStart == nodeIndex &&
                     (nodeComponentId == 0u || nodeComponentId == entry.Id.Value) &&
                     !HasChildStartingAt(slot, nodeIndex, activeArenaGeneration))
            {
                int depth = GetSlotDepth(slot);
                if (depth >= fallbackMatchDepth)
                {
                    fallbackMatchDepth = depth;
                    fallbackMatchSlot = slot;
                }
            }
        }

        int winnerSlot = explicitMatchSlot != 0 ? explicitMatchSlot : fallbackMatchSlot;
        if (winnerSlot == 0)
        {
            return false;
        }

        ref readonly ComponentEntry winner = ref _entries[winnerSlot];
        componentId = winner.Id;
        target = winner.Instance!.StyleTarget;
        targetName = ResolveComponentStyleTargetDisplayName(winner.Instance, target);
        return true;
    }

    private bool HasChildStartingAt(int parentSlot, uint nodeIndex, uint activeArenaGeneration)
    {
        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref readonly ComponentEntry c = ref _entries[child];
            if (c.IsActive && c.CachedNodeCount > 0 && c.CachedNodeStart == nodeIndex)
            {
                bool isCurrent = activeArenaGeneration != 0u
                    ? c.CachedArenaGeneration == activeArenaGeneration
                    : (_currentFrame == 0u || c.VisitedFrame == _currentFrame);
                if (isCurrent)
                {
                    return true;
                }
            }

            child = c.NextSiblingSlot;
        }

        return false;
    }

    private static string? ResolveComponentStyleTargetDisplayName(RaviaComponent comp, StyleTargetId target)
    {
        Type type = comp.GetType();
        string rawName = type.Name;
        int tick = rawName.IndexOf('`');
        string localName = tick > 0 ? rawName.Substring(0, tick) : rawName;

        string? ns = type.Namespace;
        if (!string.IsNullOrEmpty(ns))
        {
            string nsQualified = ns + "/" + localName;
            if (StyleTargetId.ForQualified(nsQualified) == target)
            {
                return nsQualified;
            }
        }

        string controlsQualified = "Ravia.Controls/" + localName;
        if (StyleTargetId.ForQualified(controlsQualified) == target)
        {
            return controlsQualified;
        }

        return null;
    }

    /// <summary>
    /// Attaches or detaches an optional runtime exception sink invoked on synchronous <see cref="DispatchEvent"/>
    /// or unhandled <see cref="RaviaComponent.RunAsync"/> exceptions when <c>Ravia.Diagnostics</c> is active.
    /// </summary>
    public void SetDiagnosticsErrorSink(Action<Exception, string>? sink) => _diagnosticsErrorSink = sink;

    /// <summary>
    /// Attaches or detaches a separate opt-in crash reporting exception sink invoked alongside
    /// <see cref="SetDiagnosticsErrorSink"/> without clobbering <c>Ravia.Diagnostics</c> telemetry (0 B on normal frames).
    /// </summary>
    public void SetCrashErrorSink(Action<Exception, string>? sink) => _crashErrorSink = sink;

    internal void NotifyUnhandledComponentException(Exception exception, string source)
    {
        Action<Exception, string>? diagSink = _diagnosticsErrorSink;
        if (diagSink is not null)
        {
            try
            {
                diagSink(exception, source);
            }
            catch
            {
                // Isolate diagnostics sink faults so crash reporting still executes.
            }
        }

        Action<Exception, string>? crashSink = _crashErrorSink;
        if (crashSink is not null)
        {
            try
            {
                crashSink(exception, source);
            }
            catch
            {
                // Isolate faulty crash reporters from component error handling.
            }
        }
    }

    /// <summary>
    /// Updates whether a <c>Ravia.Diagnostics</c> inspector client or overlay is currently attached.
    /// Transitioning from <c>false</c> to <c>true</c> marks all active component slots dirty once so
    /// loop-scoped <c>SourceMap</c> base keys populate on the next frame; transitioning to <c>false</c>
    /// clears transient loop-key entries while keeping steady-state detached renders at 0 B GC.
    /// </summary>
    public void SetDiagnosticsAttached(bool attached)
    {
        if (_isDiagnosticsAttached == attached)
        {
            return;
        }

        _isDiagnosticsAttached = attached;
        EnableMemoProfiling(attached);
        if (attached)
        {
            for (int slot = 1; slot <= _allocatedSlots; slot++)
            {
                if (_entries[slot].IsActive)
                {
                    bool wasDirty = _entries[slot].IsDirty;
                    MarkSlotDirty(slot);
                    if (!wasDirty)
                    {
                        _entries[slot].IsSyntheticAttachDirty = true;
                    }
                }
            }
        }
        else
        {
            Array.Clear(_diagnosticsBaseKeys, 0, _diagnosticsBaseKeyCount);
            _diagnosticsBaseKeyCount = 0;
        }
    }

    /// <inheritdoc />
    public void RecordDiagnosticsBaseKey(ComponentId ownerId, uint stableKey, uint baseKey)
    {
        if (!_isDiagnosticsAttached || !ownerId.IsValid || stableKey == 0 || baseKey == 0)
        {
            return;
        }

        int freeIdx = -1;
        for (int i = 0; i < _diagnosticsBaseKeyCount; i++)
        {
            ref DiagnosticsBaseKeySlot slot = ref _diagnosticsBaseKeys[i];
            if (!slot.Active)
            {
                if (freeIdx < 0)
                {
                    freeIdx = i;
                }

                continue;
            }

            if (slot.OwnerId == ownerId && slot.StableKey == stableKey)
            {
                slot.BaseKey = baseKey;
                return;
            }
        }

        int targetIdx = freeIdx;
        if (targetIdx < 0)
        {
            if (_diagnosticsBaseKeyCount == _diagnosticsBaseKeys.Length)
            {
                int nextCap = _diagnosticsBaseKeys.Length == 0 ? 32 : _diagnosticsBaseKeys.Length * 2;
                Array.Resize(ref _diagnosticsBaseKeys, nextCap);
            }

            targetIdx = _diagnosticsBaseKeyCount++;
        }

        _diagnosticsBaseKeys[targetIdx] = new DiagnosticsBaseKeySlot
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            BaseKey = baseKey,
        };
    }

    /// <summary>
    /// Sets or updates a transient live <see cref="StyleOverride"/> for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)
    /// and marks <paramref name="ownerId"/> dirty so memoized subtrees re-render immediately.
    /// </summary>
    public void SetDiagnosticsStyleOverride(ComponentId ownerId, uint stableKey, in StyleOverride patch)
    {
        if (!ownerId.IsValid || stableKey == 0)
        {
            return;
        }

        if (!patch.HasAny)
        {
            ClearDiagnosticsStyleOverride(ownerId, stableKey);
            return;
        }

        int freeIdx = -1;
        for (int i = 0; i < _diagnosticsOverrideCount; i++)
        {
            ref DiagnosticsOverrideSlot slot = ref _diagnosticsOverrides[i];
            if (!slot.Active)
            {
                if (freeIdx < 0)
                {
                    freeIdx = i;
                }

                continue;
            }

            if (slot.OwnerId == ownerId && slot.StableKey == stableKey)
            {
                slot.Patch = patch;
                MarkComponentDirty(ownerId);
                return;
            }
        }

        int targetIdx = freeIdx;
        if (targetIdx < 0)
        {
            if (_diagnosticsOverrideCount == _diagnosticsOverrides.Length)
            {
                int nextCap = _diagnosticsOverrides.Length == 0 ? 16 : _diagnosticsOverrides.Length * 2;
                Array.Resize(ref _diagnosticsOverrides, nextCap);
            }

            targetIdx = _diagnosticsOverrideCount++;
        }

        _diagnosticsOverrides[targetIdx] = new DiagnosticsOverrideSlot
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            Patch = patch,
        };
        MarkComponentDirty(ownerId);
    }

    /// <summary>Clears any transient <see cref="StyleOverride"/> for (<paramref name="ownerId"/>, <paramref name="stableKey"/>) and marks <paramref name="ownerId"/> dirty.</summary>
    public bool ClearDiagnosticsStyleOverride(ComponentId ownerId, uint stableKey)
    {
        bool removed = false;
        for (int i = 0; i < _diagnosticsOverrideCount; i++)
        {
            ref DiagnosticsOverrideSlot slot = ref _diagnosticsOverrides[i];
            if (slot.Active && slot.OwnerId == ownerId && slot.StableKey == stableKey)
            {
                slot = default;
                removed = true;
            }
        }

        TrimDiagnosticsOverrideTail();
        if (removed)
        {
            MarkComponentDirty(ownerId);
        }

        return removed;
    }

    /// <summary>
    /// Clears all transient live <see cref="StyleOverride"/> entries and marks every previously overridden
    /// <see cref="ComponentId"/> dirty so clean memoized slices invalidate cleanly.
    /// </summary>
    public int ClearAllDiagnosticsStyleOverrides()
    {
        int cleared = 0;
        for (int i = 0; i < _diagnosticsOverrideCount; i++)
        {
            ref DiagnosticsOverrideSlot slot = ref _diagnosticsOverrides[i];
            if (slot.Active)
            {
                ComponentId owner = slot.OwnerId;
                slot = default;
                cleared++;
                if (owner.IsValid)
                {
                    MarkComponentDirty(owner);
                }
            }
        }

        _diagnosticsOverrideCount = 0;
        return cleared;
    }

    /// <inheritdoc />
    public bool TryGetDiagnosticsStyleOverride(uint componentId, uint stableKey, out StyleOverride patch)
    {
        if (_diagnosticsOverrideCount > 0 && componentId != 0 && stableKey != 0)
        {
            var id = new ComponentId(componentId);
            for (int i = 0; i < _diagnosticsOverrideCount; i++)
            {
                ref DiagnosticsOverrideSlot slot = ref _diagnosticsOverrides[i];
                if (slot.Active && slot.OwnerId == id && slot.StableKey == stableKey)
                {
                    patch = slot.Patch;
                    return true;
                }
            }
        }

        patch = default;
        return false;
    }

    /// <summary>
    /// Resolves the compile-time <see cref="RaviaSourceLocation"/> for (<paramref name="componentId"/>, <paramref name="stableKey"/>),
    /// including loop-mapped keys and parent <c>.ravia</c> call-site fallback for C#-authored <c>Ravia.Controls</c>.
    /// </summary>
    public bool TryResolveNodeSource(
        uint componentId,
        uint stableKey,
        out string? componentTypeName,
        out RaviaSourceLocation? elementSource,
        out RaviaSourceLocation? callSiteSource)
    {
        componentTypeName = null;
        elementSource = null;
        callSiteSource = null;

        var id = new ComponentId(componentId);
        if (!TryResolveSlot(id, out int slot) || _entries[slot].Instance is not { } instance)
        {
            return false;
        }

        componentTypeName = instance.GetType().FullName ?? instance.GetType().Name;
        uint lookupKey = ResolveDiagnosticsBaseKey(id, stableKey);
        if (lookupKey != 0 && instance.TryResolveSourceLocation(lookupKey, out RaviaSourceLocation ownLoc))
        {
            elementSource = ownLoc;
        }

        // Walk ancestor component call-sites so C#-authored controls (<Select>, <Switch>, <Slider>, etc.)
        // report the exact .ravia tag and line where they were instantiated.
        int curSlot = slot;
        while (curSlot > 0 && curSlot <= _allocatedSlots && _entries[curSlot].IsActive)
        {
            int parentSlot = _entries[curSlot].ParentSlot;
            uint callSiteId = _entries[curSlot].CallSiteId;
            if (parentSlot <= 0 || parentSlot > _allocatedSlots || !_entries[parentSlot].IsActive)
            {
                break;
            }

            if (callSiteId != 0 &&
                _entries[parentSlot].Instance is { } parentInstance &&
                parentInstance.TryResolveSourceLocation(DiagnosticsOverlayIds.ChildCallSiteKeyMask | callSiteId, out RaviaSourceLocation csLoc))
            {
                callSiteSource = csLoc;
                break;
            }

            curSlot = parentSlot;
        }

        return elementSource.HasValue || callSiteSource.HasValue;
    }

    /// <summary>
    /// Zero-GC source location lookup for in-engine GPU overlay badges (avoids <see cref="Type.FullName"/> string formatting).
    /// Prefers leaf <c>.ravia</c> element metadata and falls back to the nearest parent <c>.ravia</c> component call-site.
    /// </summary>
    public bool TryResolveNodeSourceLocation(
        uint componentId,
        uint stableKey,
        out RaviaSourceLocation location)
    {
        location = default;
        var id = new ComponentId(componentId);
        if (!TryResolveSlot(id, out int slot) || _entries[slot].Instance is not { } instance)
        {
            return false;
        }

        uint lookupKey = ResolveDiagnosticsBaseKey(id, stableKey);
        if (lookupKey != 0 && instance.TryResolveSourceLocation(lookupKey, out location))
        {
            return true;
        }

        int curSlot = slot;
        while (curSlot > 0 && curSlot <= _allocatedSlots && _entries[curSlot].IsActive)
        {
            int parentSlot = _entries[curSlot].ParentSlot;
            uint callSiteId = _entries[curSlot].CallSiteId;
            if (parentSlot <= 0 || parentSlot > _allocatedSlots || !_entries[parentSlot].IsActive)
            {
                break;
            }

            if (callSiteId != 0 &&
                _entries[parentSlot].Instance is { } parentInstance &&
                parentInstance.TryResolveSourceLocation(DiagnosticsOverlayIds.ChildCallSiteKeyMask | callSiteId, out location))
            {
                return true;
            }

            curSlot = parentSlot;
        }

        return false;
    }

    /// <summary>Invokes generated reflection-free <see cref="RaviaComponent.InspectState"/> on a mounted component.</summary>
    public bool TryInspectComponentState(ComponentId id, IDiagnosticsStateSink sink, out string? componentTypeName)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!TryResolveSlot(id, out int slot) || _entries[slot].Instance is not { } instance)
        {
            componentTypeName = null;
            return false;
        }

        componentTypeName = instance.GetType().FullName ?? instance.GetType().Name;
        instance.InspectState(sink);
        return true;
    }

    /// <summary>
    /// Copies the active-arena root node indices of all mounted child subtrees that were reused via
    /// ping-pong memoization on <see cref="CurrentFrame"/> (<c>VisitedFrame == CurrentFrame &amp;&amp; RenderedBodyFrame != CurrentFrame</c>, 0 B GC).
    /// </summary>
    public int CopyMemoizedSubtreeRootNodes(Span<uint> destination)
    {
        if (destination.IsEmpty || _currentFrame == 0)
        {
            return 0;
        }

        int count = 0;
        for (int slot = 1; slot <= _allocatedSlots && count < destination.Length; slot++)
        {
            ref ComponentEntry entry = ref _entries[slot];
            if (entry.IsActive &&
                entry.VisitedFrame == _currentFrame &&
                entry.RenderedBodyFrame != _currentFrame &&
                entry.CachedNodeCount > 0)
            {
                destination[count++] = entry.CachedNodeStart;
            }
        }

        return count;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="id"/> was visited on <see cref="CurrentFrame"/> and served
    /// from ping-pong subtree memoization (<c>RenderedBodyFrame != CurrentFrame</c>).
    /// </summary>
    public bool IsComponentSubtreeMemoized(ComponentId id) =>
        _currentFrame != 0 &&
        TryResolveSlot(id, out int slot) &&
        _entries[slot].VisitedFrame == _currentFrame &&
        _entries[slot].RenderedBodyFrame != _currentFrame;

    private uint ResolveDiagnosticsBaseKey(ComponentId ownerId, uint stableKey)
    {
        if (stableKey == 0)
        {
            return 0;
        }

        for (int i = 0; i < _diagnosticsBaseKeyCount; i++)
        {
            ref DiagnosticsBaseKeySlot slot = ref _diagnosticsBaseKeys[i];
            if (slot.Active && slot.OwnerId == ownerId && slot.StableKey == stableKey)
            {
                return slot.BaseKey;
            }
        }

        return stableKey;
    }

    private void ReleaseDiagnosticsForComponent(ComponentId departingId)
    {
        if (_diagnosticsBaseKeyCount > 0)
        {
            for (int i = 0; i < _diagnosticsBaseKeyCount; i++)
            {
                if (_diagnosticsBaseKeys[i].Active && _diagnosticsBaseKeys[i].OwnerId == departingId)
                {
                    _diagnosticsBaseKeys[i] = default;
                }
            }

            while (_diagnosticsBaseKeyCount > 0 && !_diagnosticsBaseKeys[_diagnosticsBaseKeyCount - 1].Active)
            {
                _diagnosticsBaseKeyCount--;
            }
        }

        if (_diagnosticsOverrideCount > 0)
        {
            for (int i = 0; i < _diagnosticsOverrideCount; i++)
            {
                if (_diagnosticsOverrides[i].Active && _diagnosticsOverrides[i].OwnerId == departingId)
                {
                    _diagnosticsOverrides[i] = default;
                }
            }

            TrimDiagnosticsOverrideTail();
        }
    }

    private void ClearDiagnosticsTables()
    {
        if (_diagnosticsBaseKeyCount > 0)
        {
            Array.Clear(_diagnosticsBaseKeys, 0, _diagnosticsBaseKeyCount);
            _diagnosticsBaseKeyCount = 0;
        }

        if (_diagnosticsOverrideCount > 0)
        {
            Array.Clear(_diagnosticsOverrides, 0, _diagnosticsOverrideCount);
            _diagnosticsOverrideCount = 0;
        }
    }

    private void TrimDiagnosticsOverrideTail()
    {
        while (_diagnosticsOverrideCount > 0 && !_diagnosticsOverrides[_diagnosticsOverrideCount - 1].Active)
        {
            _diagnosticsOverrideCount--;
        }
    }
}
