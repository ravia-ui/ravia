namespace Ravia;

/// <summary>
/// Zero-GC value-type work plan describing what pipeline stages a host loop must execute for pending
/// style invalidations (used by <c>FrameLoopController</c>, <c>F2</c>, tests, and the M16 showcase).
/// </summary>
public readonly record struct StyleInvalidationWorkPlan(
    StyleImpact Impact,
    bool RequiresPaletteSwapOnly,
    bool RequiresSubtreeRebuild,
    bool RequiresTextRemeasure,
    bool RequiresLayoutSolve,
    bool RequiresPaint)
{
    /// <summary>Empty work plan requiring zero pipeline work.</summary>
    public static readonly StyleInvalidationWorkPlan None;

    /// <summary>Computes the canonical <see cref="StyleInvalidationWorkPlan"/> for <paramref name="impact"/> (0 B GC).</summary>
    public static StyleInvalidationWorkPlan FromImpact(StyleImpact impact)
    {
        if (impact == StyleImpact.None)
        {
            return None;
        }

        bool rebuild = (impact & ~StyleImpact.PaletteOnly) != StyleImpact.None;
        bool paletteOnly = !rebuild && (impact & StyleImpact.PaletteOnly) != StyleImpact.None;
        bool remeasure = (impact & StyleImpact.Metrics) != StyleImpact.None;
        bool layout = (impact & (StyleImpact.Metrics | StyleImpact.Layout)) != StyleImpact.None;
        return new StyleInvalidationWorkPlan(
            Impact: impact,
            RequiresPaletteSwapOnly: paletteOnly,
            RequiresSubtreeRebuild: rebuild,
            RequiresTextRemeasure: remeasure,
            RequiresLayoutSolve: layout,
            RequiresPaint: true);
    }
}

/// <summary>
/// Zero-GC observable style invalidation, memoization, and truthful host pipeline counters exposed by
/// <see cref="ComponentHost.StyleInvalidationStats"/>.
/// </summary>
public readonly record struct StyleInvalidationStats(
    long NoOpInvalidations,
    long PaletteOnlyInvalidations,
    long PaintInvalidations,
    long MetricsInvalidations,
    long LayoutInvalidations,
    long FullInvalidations,
    long InvalidatedSubtrees,
    long PreservedCleanSubtrees,
    long ConservativeFallbackInvalidations,
    long SubtreeCacheHits,
    long SubtreeRebuilds,
    long StyleVersionInvalidationMisses,
    long StyleScopeInvalidationMisses,
    long PaintPasses,
    long LayoutSolves,
    long TextRemeasures);

public sealed partial class ComponentHost : IStyleInvalidationTarget
{
    private IStyleProvider? _activeStyleProvider;
    private uint _styleVersion;
    private uint _styleRebuildEpoch = 1u;
    private StyleImpact _lastStyleImpact;
    private StyleImpact _pendingStyleImpact;
    private bool _styleDependencyIncompleteGlobal;

    private long _styleNoOpInvalidations;
    private long _stylePaletteOnlyInvalidations;
    private long _stylePaintInvalidations;
    private long _styleMetricsInvalidations;
    private long _styleLayoutInvalidations;
    private long _styleFullInvalidations;
    private long _styleInvalidatedSubtrees;
    private long _stylePreservedCleanSubtrees;
    private long _styleConservativeFallbackInvalidations;
    private long _styleSubtreeCacheHits;
    private long _styleSubtreeRebuilds;
    private long _styleVersionInvalidationMisses;
    private long _styleScopeInvalidationMisses;
    private long _stylePaintPasses;
    private long _styleLayoutSolves;
    private long _styleTextRemeasures;

    /// <inheritdoc />
    public IStyleProvider? ActiveStyleProvider => _activeStyleProvider;

    /// <inheritdoc />
    public uint StyleVersion => _styleVersion;

    /// <summary>Monotonic non-zero style rebuild epoch incremented strictly on non-<see cref="StyleImpact.PaletteOnly"/> invalidations (0 B GC).</summary>
    public uint StyleRebuildEpoch => _styleRebuildEpoch;

    /// <summary>Most recent non-empty <see cref="StyleImpact"/> received via <see cref="InvalidateStyles"/>.</summary>
    public StyleImpact LastStyleImpact => _lastStyleImpact;

    /// <summary>Coalesced unconsumed <see cref="StyleImpact"/> awaiting host execution (non-destructive read; 0 B GC).</summary>
    public StyleImpact PendingStyleImpact => _pendingStyleImpact;

    /// <summary>Non-destructive <see cref="StyleInvalidationWorkPlan"/> for <see cref="PendingStyleImpact"/> (0 B GC).</summary>
    public StyleInvalidationWorkPlan PendingStyleWorkPlan => StyleInvalidationWorkPlan.FromImpact(_pendingStyleImpact);

    /// <summary>True when only an O(1) cached palette redraw is pending (0 geometry/layout/remeasure work; 0 B GC).</summary>
    public bool NeedsPaletteRedraw => _pendingStyleImpact == StyleImpact.PaletteOnly;

    /// <summary>True when any pending style invalidation requires presenting a paint or cached palette pass (0 B GC).</summary>
    public bool NeedsPaint => _pendingStyleImpact != StyleImpact.None;

    /// <summary>True when pending style invalidation includes typography metric changes requiring text remeasurement (0 B GC).</summary>
    public bool NeedsTextRemeasure => (_pendingStyleImpact & StyleImpact.Metrics) != StyleImpact.None;

    /// <summary>True when pending style invalidation requires a Flexbox layout solve (0 B GC).</summary>
    public bool NeedsLayoutSolve => (_pendingStyleImpact & (StyleImpact.Metrics | StyleImpact.Layout)) != StyleImpact.None;

    /// <summary>Snapshot of cumulative zero-GC style invalidation, memoization, and pipeline counters (0 B GC).</summary>
    public StyleInvalidationStats StyleInvalidationStats => new(
        NoOpInvalidations: _styleNoOpInvalidations,
        PaletteOnlyInvalidations: _stylePaletteOnlyInvalidations,
        PaintInvalidations: _stylePaintInvalidations,
        MetricsInvalidations: _styleMetricsInvalidations,
        LayoutInvalidations: _styleLayoutInvalidations,
        FullInvalidations: _styleFullInvalidations,
        InvalidatedSubtrees: _styleInvalidatedSubtrees,
        PreservedCleanSubtrees: _stylePreservedCleanSubtrees,
        ConservativeFallbackInvalidations: _styleConservativeFallbackInvalidations,
        SubtreeCacheHits: _styleSubtreeCacheHits,
        SubtreeRebuilds: _styleSubtreeRebuilds,
        StyleVersionInvalidationMisses: _styleVersionInvalidationMisses,
        StyleScopeInvalidationMisses: _styleScopeInvalidationMisses,
        PaintPasses: _stylePaintPasses,
        LayoutSolves: _styleLayoutSolves,
        TextRemeasures: _styleTextRemeasures);

    /// <summary>
    /// Marks dependency tracking as incomplete so the next non-palette style invalidation falls back
    /// conservatively to dirtying all active mounted subtrees (0 B GC).
    /// </summary>
    public void MarkStyleDependencyIncomplete() => _styleDependencyIncompleteGlobal = true;

    /// <summary>
    /// Atomically reads and clears <see cref="PendingStyleImpact"/>, returning the <see cref="StyleInvalidationWorkPlan"/>
    /// for the host loop to execute (0 B GC).
    /// </summary>
    public StyleInvalidationWorkPlan ConsumeStyleInvalidationWork()
    {
        StyleInvalidationWorkPlan plan = StyleInvalidationWorkPlan.FromImpact(_pendingStyleImpact);
        _pendingStyleImpact = StyleImpact.None;
        return plan;
    }

    /// <summary>
    /// Acknowledges completion of an O(1) cached palette redraw when <see cref="NeedsPaletteRedraw"/> is <c>true</c>,
    /// clearing <see cref="StyleImpact.PaletteOnly"/> from <see cref="PendingStyleImpact"/> and recording one
    /// paint pass with zero layout/remeasure work (0 B GC; no-op when non-palette rebuild work is pending).
    /// </summary>
    public void CompletePaletteOnlyRedraw()
    {
        if (_pendingStyleImpact != StyleImpact.PaletteOnly)
        {
            return;
        }

        _pendingStyleImpact = StyleImpact.None;
        _stylePaintPasses++;
    }

    /// <summary>Records one completed paint / frame-presentation pass driven by the host pipeline (0 B GC).</summary>
    public void RecordPaintPass() => _stylePaintPasses++;

    /// <summary>
    /// Records one completed Flexbox layout solve (and optional text remeasure pass) driven by the host pipeline (0 B GC).
    /// </summary>
    public void RecordLayoutSolve(bool textRemeasured = false)
    {
        _styleLayoutSolves++;
        if (textRemeasured)
        {
            _styleTextRemeasures++;
        }
    }

    /// <summary>Records one completed typography text-metric remeasure pass (0 B GC).</summary>
    public void RecordTextRemeasure() => _styleTextRemeasures++;

    /// <summary>Resets cumulative style invalidation and pipeline counters (does not alter mounted state or active provider; 0 B GC).</summary>
    public void ResetStyleInvalidationStats()
    {
        _styleNoOpInvalidations = 0L;
        _stylePaletteOnlyInvalidations = 0L;
        _stylePaintInvalidations = 0L;
        _styleMetricsInvalidations = 0L;
        _styleLayoutInvalidations = 0L;
        _styleFullInvalidations = 0L;
        _styleInvalidatedSubtrees = 0L;
        _stylePreservedCleanSubtrees = 0L;
        _styleConservativeFallbackInvalidations = 0L;
        _styleSubtreeCacheHits = 0L;
        _styleSubtreeRebuilds = 0L;
        _styleVersionInvalidationMisses = 0L;
        _styleScopeInvalidationMisses = 0L;
        _stylePaintPasses = 0L;
        _styleLayoutSolves = 0L;
        _styleTextRemeasures = 0L;
    }

    /// <inheritdoc />
    public void NotifyStyleRead(bool dependencyIncomplete = false)
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsStyle = true;
            if (dependencyIncomplete)
            {
                _entries[slot].StyleDependencyIncomplete = true;
            }
        }
    }

    /// <inheritdoc />
    public void NotifyStyleScopeRead(bool dependencyIncomplete = false)
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsStyleScope = true;
            if (dependencyIncomplete)
            {
                _entries[slot].StyleDependencyIncomplete = true;
            }
        }
    }

    /// <summary>
    /// Updates <see cref="ActiveStyleProvider"/> without emitting a spurious <see cref="StyleImpact.None"/>
    /// invalidation (used by host appearance coordination right before delivering a real
    /// <see cref="InvalidateStyles"/> call or during initial window attachment; 0 B GC).
    /// </summary>
    internal void BindStyleProviderWithoutInvalidating(IStyleProvider? provider)
    {
        if (ReferenceEquals(_activeStyleProvider, provider))
        {
            return;
        }

        bool presenceChanged = (_activeStyleProvider is null) != (provider is null);
        _activeStyleProvider = provider;
        if (presenceChanged && HasAnyInitializedEntry())
        {
            _styleDependencyIncompleteGlobal = true;
        }
    }

    /// <summary>
    /// Attaches or clears the active <see cref="IStyleProvider"/> for this host with an explicit
    /// <paramref name="impact"/> classification. Transitions across <c>null &lt;-&gt; non-null</c> with
    /// non-palette impact trigger conservative fallback invalidation so previously unstyled fast-path subtrees update cleanly (0 B GC).
    /// </summary>
    public void AttachStyleProvider(IStyleProvider? provider, StyleImpact impact = StyleImpact.Full)
    {
        if (ReferenceEquals(_activeStyleProvider, provider))
        {
            return;
        }

        bool presenceChanged = (_activeStyleProvider is null) != (provider is null);
        bool hadRenderedEntries = presenceChanged && HasAnyInitializedEntry();
        _activeStyleProvider = provider;
        bool hasRebuildBits = (impact & ~StyleImpact.PaletteOnly) != StyleImpact.None;
        if (hadRenderedEntries && !hasRebuildBits)
        {
            // Defer conservative catch-up until the next non-palette invalidation so None/PaletteOnly keep 0-dirty / 100% memo hits
            // while null-fast-path Button subtrees are never stranded on a subsequent styled switch.
            _styleDependencyIncompleteGlobal = true;
        }

        uint nextVersion = NextStyleVersion();
        bool forceConservativeAll = hadRenderedEntries && hasRebuildBits;
        InvalidateStylesCore(nextVersion, impact, forceConservativeAll);
    }

    /// <summary>
    /// Switches the active <see cref="IStyleProvider"/> using <see cref="StyleImpactClassifier.ClassifyProviderSwitch"/>
    /// to compute the minimal <see cref="StyleImpact"/> (<see cref="StyleImpact.None"/> = 0-work no-op;
    /// <see cref="StyleImpact.PaletteOnly"/> = O(1) cached geometry reuse; 0 B GC).
    /// </summary>
    public StyleImpact SwitchStyleProvider(IStyleProvider? provider)
    {
        if (ReferenceEquals(_activeStyleProvider, provider))
        {
            _styleNoOpInvalidations++;
            return StyleImpact.None;
        }

        StyleImpact impact = StyleImpactClassifier.ClassifyProviderSwitch(_activeStyleProvider, provider);
        bool presenceChanged = (_activeStyleProvider is null) != (provider is null);
        bool hadRenderedEntries = presenceChanged && HasAnyInitializedEntry();
        _activeStyleProvider = provider;

        bool hasRebuildBits = (impact & ~StyleImpact.PaletteOnly) != StyleImpact.None;
        if (hadRenderedEntries && !hasRebuildBits)
        {
            _styleDependencyIncompleteGlobal = true;
        }

        if (impact == StyleImpact.None)
        {
            _styleNoOpInvalidations++;
            return StyleImpact.None;
        }

        uint nextVersion = NextStyleVersion();
        bool forceConservativeAll = hadRenderedEntries && hasRebuildBits;
        InvalidateStylesCore(nextVersion, impact, forceConservativeAll);
        return impact;
    }

    private bool HasAnyInitializedEntry()
    {
        for (int slot = 1; slot <= _allocatedSlots; slot++)
        {
            if (_entries[slot].IsActive && _entries[slot].IsInitialized)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public void InvalidateStyles(uint version, StyleImpact impact) =>
        InvalidateStylesCore(version, impact, forceConservativeAll: false);

    private void InvalidateStylesCore(uint version, StyleImpact impact, bool forceConservativeAll)
    {
        if (impact == StyleImpact.None)
        {
            _styleNoOpInvalidations++;
            return;
        }

        _styleVersion = version != 0u ? version : NextStyleVersion();
        _lastStyleImpact = impact;

        StyleImpact rebuildBits = impact & ~StyleImpact.PaletteOnly;
        if (rebuildBits == StyleImpact.None)
        {
            // Pure PaletteOnly: O(1) cached geometry reuse — 0 dirty marks, 0 rebuild epoch bump, 0 _themeEpoch mutation.
            _stylePaletteOnlyInvalidations++;
            _pendingStyleImpact |= StyleImpact.PaletteOnly;
            return;
        }

        if ((impact & StyleImpact.Paint) != StyleImpact.None)
        {
            _stylePaintInvalidations++;
        }

        if ((impact & StyleImpact.Metrics) != StyleImpact.None)
        {
            _styleMetricsInvalidations++;
        }

        if ((impact & StyleImpact.Layout) != StyleImpact.None)
        {
            _styleLayoutInvalidations++;
        }

        if (impact == StyleImpact.Full)
        {
            _styleFullInvalidations++;
        }

        AdvanceStyleRebuildEpoch();

        bool conservativeAll = forceConservativeAll || _styleDependencyIncompleteGlobal;
        _styleDependencyIncompleteGlobal = false;

        int dirtiedCount = 0;
        for (int slot = 1; slot <= _allocatedSlots; slot++)
        {
            if (!_entries[slot].IsActive)
            {
                continue;
            }

            ref readonly ComponentEntry entry = ref _entries[slot];
            bool directStyleConsumer = entry.ReadsStyle || entry.DynamicDescendantReadsStyle;
            bool incompleteSlot =
                entry.StyleDependencyIncomplete ||
                entry.DynamicDescendantStyleDependencyIncomplete ||
                !entry.IsInitialized;

            if (directStyleConsumer || incompleteSlot || conservativeAll)
            {
                if (!directStyleConsumer && (incompleteSlot || conservativeAll))
                {
                    _styleConservativeFallbackInvalidations++;
                }

                MarkSlotDirtyForStyle(slot);
                dirtiedCount++;
                _styleInvalidatedSubtrees++;
            }
            else if (!entry.DescendantReadsStyle && !entry.DescendantStyleDependencyIncomplete)
            {
                _stylePreservedCleanSubtrees++;
            }
        }

        if (dirtiedCount > 0)
        {
            _pendingStyleImpact |= impact;
        }
        else if (_activeCount > 0 && (impact & StyleImpact.PaletteOnly) != StyleImpact.None)
        {
            _pendingStyleImpact |= StyleImpact.PaletteOnly;
        }
    }

    private uint NextStyleVersion()
    {
        unchecked
        {
            uint next = _styleVersion + 1u;
            return next == 0u ? 1u : next;
        }
    }

    private void AdvanceStyleRebuildEpoch()
    {
        unchecked
        {
            _styleRebuildEpoch++;
            if (_styleRebuildEpoch == 0u)
            {
                _styleRebuildEpoch = 1u;
            }
        }
    }

    private void ResetPendingStyleStateOnClear()
    {
        _pendingStyleImpact = StyleImpact.None;
        _styleDependencyIncompleteGlobal = false;
    }

    private static bool IsEntryStyleSensitive(in ComponentEntry entry) =>
        entry.ReadsStyle ||
        entry.DescendantReadsStyle ||
        entry.DynamicDescendantReadsStyle ||
        entry.StyleDependencyIncomplete ||
        entry.DescendantStyleDependencyIncomplete ||
        entry.DynamicDescendantStyleDependencyIncomplete;

    private static bool IsEntryScopeSensitive(in ComponentEntry entry) =>
        IsEntryStyleSensitive(in entry) ||
        entry.ReadsStyleScope ||
        entry.DescendantReadsStyleScope ||
        entry.DynamicDescendantReadsStyleScope;
}
