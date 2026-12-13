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
