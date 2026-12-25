namespace Ravia;

public sealed partial class ComponentHost
{
    /// <summary>
    /// Renders the mounted root component into <paramref name="builder"/>, invoking initial
    /// lifecycle hooks and recording its arena slice for memoization.
    /// </summary>
    public void RenderRoot(scoped ref FrameBuilder builder, ComponentId rootId)
    {
        if (!TryResolveSlot(rootId, out int slot))
        {
            throw new InvalidOperationException("Root ComponentId is not mounted on this ComponentHost.");
        }

        builder._state.EnsureActive();

        _frameMemoHitCount = 0;
        _frameMemoMissCount = 0;
        _entries[slot].IsSyntheticAttachDirty = false;

        if (builder.Arena is not null)
        {
            builder.SetRootDirection(ResolveEffectiveRootRtl(builder.Arena));
        }

        RaviaComponent instance = _entries[slot].Instance!;
        _entries[slot].IsRendering = true;
        _entries[slot].VisitedFrame = _currentFrame;
        _entries[slot].RenderedBodyFrame = _currentFrame;
        _entries[slot].ReadsViewportSize = false;
        _entries[slot].ReadsBreakpoint = false;
        _entries[slot].ReadsLocalization = false;
        _entries[slot].ReadsDirection = false;
        _entries[slot].ReadsStyle = false;
        _entries[slot].ReadsStyleScope = false;
        _entries[slot].StyleDependencyIncomplete = false;
        _entries[slot].DynamicDescendantReadsStyle = false;
        _entries[slot].DynamicDescendantReadsStyleScope = false;
        _entries[slot].DynamicDescendantStyleDependencyIncomplete = false;
        _entries[slot].ForeignFragmentEscapeSlot = 0;
        _entries[slot].IsStyleDirty = false;
        _entries[slot].CachedStyledRootNodeIndex = ElementNode.NoneIndex;
        _entries[slot].CachedStyledRootConditions = StyleConditionFlags.None;
        _entries[slot].HasCachedStyledRootConditions = false;
        _entries[slot].CascadingMask = 0UL;

        int prevRenderingSlot = _currentRenderingSlot;
        _currentRenderingSlot = slot;
        bool pushedScope = PushScopedServicesIfOwned(slot);
        CascadingValueScope<ViewportInfo> rootViewportScope = builder.Arena is not null
            ? PushCascadingValue(ComponentId.None, 0u, 0u, in builder.Arena.ViewportInfo, name: null, isFixed: false)
            : default;
        ILocalization? rootLoc = _localization;
        CascadingValueScope<ILocalization> rootLocScope = rootLoc is not null
            ? PushCascadingValue(ComponentId.None, 0u, 1u, in rootLoc, name: null, isFixed: false)
            : default;
        AccessibilityPreferences rootA11y = _accessibilityPreferences;
        CascadingValueScope<AccessibilityPreferences> rootA11yScope =
            PushCascadingValue(ComponentId.None, 0u, 2u, in rootA11y, name: null, isFixed: false);

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                instance.InvokeInjectServices(ActiveServices);
            }

            bool cascadingChanged = instance.InvokeApplyCascadingParameters(ref builder);
            if (!_entries[slot].IsInitialized)
            {
                _entries[slot].IsInitialized = true;
                instance.InvokeOnInitialized();
                instance.InvokeOnParametersSet();
            }
            else if (cascadingChanged)
            {
                instance.InvokeOnParametersSet();
            }

            if (_entries[slot].IsDirty)
            {
                _entries[slot].IsDirty = false;
                _dirtyCount--;
            }

            _entries[slot].HasDirtyDescendant = false;

            int depthBefore = builder.Depth;
            uint nodeStart = builder.NodeCount;
            uint utf8Start = builder.Utf8ByteCount;
            StyleScopeChain entryScopeChain = builder._state.CaptureStyleScopeChainRaw();

            if (builder.Arena is not null)
            {
                builder.Arena.SetAccessibilityPreferences(in _accessibilityPreferences);
                builder.Arena.OsTextScale = _osTextScale;
            }

            builder.RenderOwned(instance, rootId);
            _heroFlights.PruneUnvisitedForComponent(rootId, _currentFrame);
            if (builder.Arena is not null)
            {
                _selectionAreas.FinalizeFrameAndEmitHighlights(builder.Arena, _currentFrame);
            }

            _hasPendingSelectionRedraw = false;

            RecomputeDescendantMetadata(slot);
            if (builder.Depth == depthBefore && !builder.Truncated && builder.Arena is not null)
            {
                _entries[slot].CachedArenaGeneration = builder.Arena.ActiveGeneration;
                _entries[slot].CachedSafeAreaEpoch = builder.Arena.SafeAreaEpoch;
                _entries[slot].CachedViewportEpoch = builder.Arena.ViewportEpoch;
                _entries[slot].CachedBreakpointEpoch = builder.Arena.BreakpointEpoch;
                _entries[slot].CachedCultureEpoch = _cultureEpoch;
                _entries[slot].CachedThemeEpoch = _themeEpoch;
                _entries[slot].CachedCapabilitiesEpoch = builder.Arena.CapabilitiesEpoch;
                _entries[slot].CachedSystemMaterialProviderEpoch = _systemMaterialProviderEpoch;
                _entries[slot].CachedSystemMaterialAvailabilityEpoch = _systemMaterialProvider?.AvailabilityEpoch ?? 0u;
                _entries[slot].CachedNativeHostBackendEpoch = _nativeHostSlots.BackendEpoch;
                _entries[slot].CachedSystemMaterialSupported = _systemMaterialProvider is { IsSupported: true };
                _entries[slot].CachedDegradeGlass = _accessibilityPreferences.ShouldDegradeGlass;
                _entries[slot].CachedLowPowerMode = _accessibilityPreferences.LowPowerMode;
                ulong effectiveCascadingMask = _entries[slot].CascadingMask | _entries[slot].DescendantCascadingMask;
                _entries[slot].CachedCascadingFingerprint = _cascadingContext.ComputeFingerprint(effectiveCascadingMask);
                _entries[slot].CachedNodeStart = nodeStart;
                _entries[slot].CachedNodeCount = builder.NodeCount - nodeStart;
                _entries[slot].CachedUtf8Start = utf8Start;
                _entries[slot].CachedUtf8Length = builder.Utf8ByteCount - utf8Start;
                _entries[slot].CachedInteractionSuppressed = builder.IsInteractionSuppressed;
                _entries[slot].CachedEffectiveRtl = builder.IsRtlRaw;
                _entries[slot].CachedScopedDirection = builder.ScopedDirection;
                _entries[slot].CachedStyleRebuildEpoch = _styleRebuildEpoch;
                _entries[slot].CachedStyleScopeChain = entryScopeChain;
            }
            else
            {
                _entries[slot].CachedArenaGeneration = 0;
                _entries[slot].CachedSafeAreaEpoch = 0;
                _entries[slot].CachedViewportEpoch = 0;
                _entries[slot].CachedBreakpointEpoch = 0;
                _entries[slot].CachedCultureEpoch = 0;
                _entries[slot].CachedCapabilitiesEpoch = 0;
                _entries[slot].CachedSystemMaterialProviderEpoch = 0;
                _entries[slot].CachedSystemMaterialAvailabilityEpoch = 0;
                _entries[slot].CachedNativeHostBackendEpoch = 0;
                _entries[slot].CachedSystemMaterialSupported = false;
                _entries[slot].CachedDegradeGlass = false;
                _entries[slot].CachedLowPowerMode = false;
                _entries[slot].CachedCascadingFingerprint = 0;
                _entries[slot].CachedEffectiveRtl = false;
                _entries[slot].CachedScopedDirection = TextDirection.Inherit;
                _entries[slot].CachedStyleRebuildEpoch = 0;
                _entries[slot].CachedStyleScopeChain = StyleScopeChain.Empty;
                _entries[slot].CachedStyledRootNodeIndex = ElementNode.NoneIndex;
                _entries[slot].CachedStyledRootConditions = StyleConditionFlags.None;
                _entries[slot].HasCachedStyledRootConditions = false;
            }
        }
        finally
        {
            rootA11yScope.Dispose();
            rootLocScope.Dispose();
            rootViewportScope.Dispose();
            if (pushedScope)
            {
                PopActiveServices();
            }

            _currentRenderingSlot = prevRenderingSlot;
            if (slot <= _allocatedSlots && _entries[slot].IsActive)
            {
                _entries[slot].IsRendering = false;
            }
        }
    }

    /// <inheritdoc />
    public void RenderChild(
        scoped ref FrameBuilder builder,
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged,
        bool forceRender = false)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (!TryResolveSlot(childId, out int slot))
        {
            throw new InvalidOperationException("Child ComponentId is not mounted on this ComponentHost.");
        }

        if (!ReferenceEquals(_entries[slot].Instance, child))
        {
            throw new InvalidOperationException("Child instance does not match the component mounted at childId.");
        }

        builder._state.EnsureActive();

        if (_errorBoundaryDepth > 0)
        {
            RecordErrorBoundaryChildTouch(childId);
        }

        // Memoized fast path: reuse contiguous previous half-arena slice with 0 Render / lifecycle calls.
        ref ComponentEntry entry = ref _entries[slot];
        if (entry.IsInitialized &&
            !entry.IsDirty &&
            !entry.HasDirtyDescendant &&
            entry.ForeignFragmentEscapeSlot == 0 &&
            entry.DescendantForeignFragmentEscapeSlot == 0 &&
            !paramsChanged &&
            !forceRender &&
            entry.CachedArenaGeneration != 0 &&
            builder.Arena is { } memoArena &&
            entry.CachedArenaGeneration == memoArena.PreviousGeneration &&
            entry.CachedSafeAreaEpoch == memoArena.SafeAreaEpoch &&
            entry.CachedInteractionSuppressed == builder.IsInteractionSuppressed &&
            entry.CachedScopedDirection == builder.ScopedDirection &&
            (!(entry.ReadsDirection || entry.DescendantReadsDirection) || entry.CachedEffectiveRtl == builder.IsRtlRaw) &&
            IsMemoizationResponsiveAndCascadingValid(in entry, memoArena) &&
            IsMemoizationStyleValid(in entry, ref builder))
        {
            uint prevGen = entry.CachedArenaGeneration;
            uint prevNodeStart = entry.CachedNodeStart;
            uint prevNodeCount = entry.CachedNodeCount;
            uint prevUtf8Start = entry.CachedUtf8Start;
            uint prevUtf8Length = entry.CachedUtf8Length;

            if (builder.TryCopySubtreeFromPreviousHalf(
                prevGen,
                prevNodeStart,
                prevNodeCount,
                prevUtf8Start,
                prevUtf8Length,
                out uint dstNodeStart,
                out uint dstUtf8Start))
            {
                // Mark visited for parent pruning WITHOUT updating RenderedBodyFrame so descendants remain safe.
                entry.VisitedFrame = _currentFrame;
                uint activeGen = memoArena.ActiveGeneration;
                long nodeDelta = (long)dstNodeStart - prevNodeStart;
                long utf8Delta = (long)dstUtf8Start - prevUtf8Start;
                entry.CachedArenaGeneration = activeGen;
                entry.CachedNodeStart = dstNodeStart;
                if (entry.CachedStyledRootNodeIndex != ElementNode.NoneIndex)
                {
                    entry.CachedStyledRootNodeIndex = (uint)((long)entry.CachedStyledRootNodeIndex + nodeDelta);
                }

                entry.CachedUtf8Start = dstUtf8Start;
                HeroRouteContext heroRoute = builder.ActiveHeroRoute;
                RebaseControlSlotsForComponent(entry.Id, nodeDelta, in heroRoute);
                RebaseDescendantCaches(slot, prevGen, activeGen, nodeDelta, utf8Delta, in heroRoute);
                BubbleChildStyleDependenciesToCaller(_currentRenderingSlot, slot);
                _memoizedSubtreeHitCount++;
                _styleSubtreeCacheHits++;
                _frameMemoHitCount++;
                return;
            }
        }

        bool suppressSynthetic = entry.IsSyntheticAttachDirty && entry.IsDirty && !paramsChanged && !forceRender;
        if (!suppressSynthetic)
        {
            _styleSubtreeRebuilds++;
            if (entry.IsInitialized && !forceRender && !paramsChanged)
            {
                if ((entry.IsDirty && entry.IsStyleDirty) ||
                    (!entry.IsDirty &&
                     !entry.HasDirtyDescendant &&
                     entry.CachedArenaGeneration != 0 &&
                     IsEntryStyleSensitive(in entry) &&
                     entry.CachedStyleRebuildEpoch != _styleRebuildEpoch))
                {
                    _styleVersionInvalidationMisses++;
                }
                else if (!entry.IsDirty &&
                         !entry.HasDirtyDescendant &&
                         entry.CachedArenaGeneration != 0 &&
                         IsEntryScopeSensitive(in entry) &&
                         !builder._state.MatchesActiveStyleScopeChain(in entry.CachedStyleScopeChain))
                {
                    _styleScopeInvalidationMisses++;
                }
            }
        }

        MemoizationMissReason missReason = _isMemoProfilingEnabled && !suppressSynthetic
            ? ClassifyMemoizationMiss(in entry, ref builder, paramsChanged, forceRender)
            : MemoizationMissReason.None;
        entry.IsSyntheticAttachDirty = false;

        // Full render path.
        _entries[slot].IsRendering = true;
        _entries[slot].VisitedFrame = _currentFrame;
        _entries[slot].RenderedBodyFrame = _currentFrame;
        _entries[slot].ReadsViewportSize = false;
        _entries[slot].ReadsBreakpoint = false;
        _entries[slot].ReadsLocalization = false;
        _entries[slot].ReadsDirection = false;
        _entries[slot].ReadsStyle = false;
        _entries[slot].ReadsStyleScope = false;
        _entries[slot].StyleDependencyIncomplete = false;
        _entries[slot].DynamicDescendantReadsStyle = false;
        _entries[slot].DynamicDescendantReadsStyleScope = false;
        _entries[slot].DynamicDescendantStyleDependencyIncomplete = false;
        _entries[slot].ForeignFragmentEscapeSlot = 0;
        _entries[slot].IsStyleDirty = false;
        _entries[slot].CachedStyledRootNodeIndex = ElementNode.NoneIndex;
        _entries[slot].CachedStyledRootConditions = StyleConditionFlags.None;
        _entries[slot].HasCachedStyledRootConditions = false;
        _entries[slot].CascadingMask = 0UL;

        int prevRenderingSlot = _currentRenderingSlot;
        _currentRenderingSlot = slot;
        bool pushedScope = PushScopedServicesIfOwned(slot);

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                child.InvokeInjectServices(ActiveServices);
            }

            bool cascadingChanged = child.InvokeApplyCascadingParameters(ref builder);
            bool effectiveParamsChanged = paramsChanged || cascadingChanged;
            if (!_entries[slot].IsInitialized)
            {
                _entries[slot].IsInitialized = true;
                child.InvokeOnInitialized();
                child.InvokeOnParametersSet();
            }
            else if (effectiveParamsChanged)
            {
                child.InvokeOnParametersSet();
            }

            if (_entries[slot].IsDirty)
            {
                _entries[slot].IsDirty = false;
                _dirtyCount--;
            }

            _entries[slot].HasDirtyDescendant = false;

            int depthBefore = builder.Depth;
            uint nodeStart = builder.NodeCount;
            uint utf8Start = builder.Utf8ByteCount;
            StyleScopeChain entryScopeChain = builder._state.CaptureStyleScopeChainRaw();

            builder.RenderOwned(child, childId);
            uint renderedNodeCount = builder.NodeCount - nodeStart;
            _entries[slot].CachedThemeEpoch = _themeEpoch;
            if (_isMemoProfilingEnabled && !suppressSynthetic)
            {
                int parentSlot = _entries[slot].ParentSlot;
                ComponentId parentId = parentSlot > 0 && parentSlot <= _allocatedSlots && _entries[parentSlot].IsActive
                    ? _entries[parentSlot].Id
                    : ComponentId.None;
                RecordMemoMissZeroGc(childId, parentId, child.GetType(), missReason, renderedNodeCount);
            }

            _heroFlights.PruneUnvisitedForComponent(childId, _currentFrame);

            RecomputeDescendantMetadata(slot);
            if (builder.Depth == depthBefore && !builder.Truncated && builder.Arena is not null)
            {
                _entries[slot].CachedArenaGeneration = builder.Arena.ActiveGeneration;
                _entries[slot].CachedSafeAreaEpoch = builder.Arena.SafeAreaEpoch;
                _entries[slot].CachedViewportEpoch = builder.Arena.ViewportEpoch;
                _entries[slot].CachedBreakpointEpoch = builder.Arena.BreakpointEpoch;
                _entries[slot].CachedCultureEpoch = _cultureEpoch;
                _entries[slot].CachedThemeEpoch = _themeEpoch;
                _entries[slot].CachedCapabilitiesEpoch = builder.Arena.CapabilitiesEpoch;
                _entries[slot].CachedSystemMaterialProviderEpoch = _systemMaterialProviderEpoch;
                _entries[slot].CachedSystemMaterialAvailabilityEpoch = _systemMaterialProvider?.AvailabilityEpoch ?? 0u;
                _entries[slot].CachedNativeHostBackendEpoch = _nativeHostSlots.BackendEpoch;
                _entries[slot].CachedSystemMaterialSupported = _systemMaterialProvider is { IsSupported: true };
                _entries[slot].CachedDegradeGlass = _accessibilityPreferences.ShouldDegradeGlass;
                _entries[slot].CachedLowPowerMode = _accessibilityPreferences.LowPowerMode;
                ulong effectiveCascadingMask = _entries[slot].CascadingMask | _entries[slot].DescendantCascadingMask;
                _entries[slot].CachedCascadingFingerprint = _cascadingContext.ComputeFingerprint(effectiveCascadingMask);
                _entries[slot].CachedNodeStart = nodeStart;
                _entries[slot].CachedNodeCount = builder.NodeCount - nodeStart;
                _entries[slot].CachedUtf8Start = utf8Start;
                _entries[slot].CachedUtf8Length = builder.Utf8ByteCount - utf8Start;
                _entries[slot].CachedInteractionSuppressed = builder.IsInteractionSuppressed;
                _entries[slot].CachedEffectiveRtl = builder.IsRtlRaw;
                _entries[slot].CachedScopedDirection = builder.ScopedDirection;
                _entries[slot].CachedStyleRebuildEpoch = _styleRebuildEpoch;
                _entries[slot].CachedStyleScopeChain = entryScopeChain;
            }
            else
            {
                _entries[slot].CachedArenaGeneration = 0;
                _entries[slot].CachedSafeAreaEpoch = 0;
                _entries[slot].CachedViewportEpoch = 0;
                _entries[slot].CachedBreakpointEpoch = 0;
                _entries[slot].CachedCultureEpoch = 0;
                _entries[slot].CachedCapabilitiesEpoch = 0;
                _entries[slot].CachedSystemMaterialProviderEpoch = 0;
                _entries[slot].CachedSystemMaterialAvailabilityEpoch = 0;
                _entries[slot].CachedNativeHostBackendEpoch = 0;
                _entries[slot].CachedSystemMaterialSupported = false;
                _entries[slot].CachedDegradeGlass = false;
                _entries[slot].CachedLowPowerMode = false;
                _entries[slot].CachedCascadingFingerprint = 0;
                _entries[slot].CachedEffectiveRtl = false;
                _entries[slot].CachedScopedDirection = TextDirection.Inherit;
                _entries[slot].CachedStyleRebuildEpoch = 0;
                _entries[slot].CachedStyleScopeChain = StyleScopeChain.Empty;
                _entries[slot].CachedStyledRootNodeIndex = ElementNode.NoneIndex;
                _entries[slot].CachedStyledRootConditions = StyleConditionFlags.None;
                _entries[slot].HasCachedStyledRootConditions = false;
            }
        }
        finally
        {
            if (pushedScope)
            {
                PopActiveServices();
            }

            if (slot <= _allocatedSlots && _entries[slot].IsActive)
            {
                BubbleChildStyleDependenciesToCaller(prevRenderingSlot, slot);
                _entries[slot].IsRendering = false;
            }

            _currentRenderingSlot = prevRenderingSlot;
        }
    }

    private bool IsMemoizationStyleValid(in ComponentEntry entry, scoped ref FrameBuilder builder)
    {
        bool styleSensitive = IsEntryStyleSensitive(in entry);
        if (styleSensitive && entry.CachedStyleRebuildEpoch != _styleRebuildEpoch)
        {
            return false;
        }

        if (IsEntryScopeSensitive(in entry) &&
            !builder._state.MatchesActiveStyleScopeChain(in entry.CachedStyleScopeChain))
        {
            return false;
        }

        return true;
    }

    private void BubbleChildStyleDependenciesToCaller(int callerSlot, int childSlot)
    {
        if (callerSlot <= 0 || callerSlot > _allocatedSlots || !_entries[callerSlot].IsActive)
        {
            return;
        }

        ref readonly ComponentEntry child = ref _entries[childSlot];
        if (child.ParentSlot == callerSlot)
        {
            return;
        }

        ref ComponentEntry caller = ref _entries[callerSlot];
        int directEscape = FindCommonAncestorSlot(callerSlot, child.ParentSlot);
        int childEscape = CombineForeignEscapeSlot(child.ForeignFragmentEscapeSlot, child.DescendantForeignFragmentEscapeSlot);
        int combinedEscape = CombineForeignEscapeSlot(directEscape, childEscape);
        if (combinedEscape != callerSlot)
        {
            caller.ForeignFragmentEscapeSlot = CombineForeignEscapeSlot(caller.ForeignFragmentEscapeSlot, combinedEscape);
        }
        if (child.ReadsStyle || child.DescendantReadsStyle || child.DynamicDescendantReadsStyle)
        {
            caller.DynamicDescendantReadsStyle = true;
        }

        if (child.ReadsStyleScope || child.DescendantReadsStyleScope || child.DynamicDescendantReadsStyleScope)
        {
            caller.DynamicDescendantReadsStyleScope = true;
        }

        if (child.StyleDependencyIncomplete ||
            child.DescendantStyleDependencyIncomplete ||
            child.DynamicDescendantStyleDependencyIncomplete)
        {
            caller.DynamicDescendantStyleDependencyIncomplete = true;
        }
    }

    private bool IsMemoizationResponsiveAndCascadingValid(in ComponentEntry entry, FrameArena arena)
    {
        uint currentProviderAvailability = _systemMaterialProvider?.AvailabilityEpoch ?? 0u;
        bool currentProviderSupported = _systemMaterialProvider is { IsSupported: true };
        if (entry.CachedCapabilitiesEpoch != arena.CapabilitiesEpoch ||
            entry.CachedSystemMaterialProviderEpoch != _systemMaterialProviderEpoch ||
            entry.CachedSystemMaterialAvailabilityEpoch != currentProviderAvailability ||
            entry.CachedNativeHostBackendEpoch != _nativeHostSlots.BackendEpoch ||
            entry.CachedSystemMaterialSupported != currentProviderSupported ||
            entry.CachedDegradeGlass != _accessibilityPreferences.ShouldDegradeGlass ||
            entry.CachedLowPowerMode != _accessibilityPreferences.LowPowerMode)
        {
            return false;
        }

        if ((entry.ReadsViewportSize || entry.DescendantReadsViewportSize) &&
            entry.CachedViewportEpoch != arena.ViewportEpoch)
        {
            return false;
        }

        if ((entry.ReadsBreakpoint || entry.DescendantReadsBreakpoint) &&
            entry.CachedBreakpointEpoch != arena.BreakpointEpoch)
        {
            return false;
        }

        if ((entry.ReadsLocalization || entry.DescendantReadsLocalization) &&
            entry.CachedCultureEpoch != _cultureEpoch)
        {
            return false;
        }

        ulong mask = entry.CascadingMask | entry.DescendantCascadingMask;
        if (mask != 0UL &&
            entry.CachedCascadingFingerprint != _cascadingContext.ComputeFingerprint(mask))
        {
            return false;
        }

        return true;
    }

    private void RecomputeDescendantMetadata(int parentSlot)
    {
        bool hasDirty = false;
        bool readsViewport = false;
        bool readsBreakpoint = false;
        bool readsLocalization = false;
        bool readsDirection = false;
        bool readsStyle = false;
        bool readsStyleScope = false;
        bool styleDependencyIncomplete = false;
        int descendantForeignEscapeSlot = 0;
        ulong cascadingMask = 0UL;

        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref readonly ComponentEntry c = ref _entries[child];
            if (c.IsActive)
            {
                if (c.IsDirty || c.HasDirtyDescendant)
                {
                    hasDirty = true;
                }

                if (c.VisitedFrame == _currentFrame)
                {
                    if (c.ReadsViewportSize || c.DescendantReadsViewportSize)
                    {
                        readsViewport = true;
                    }

                    if (c.ReadsBreakpoint || c.DescendantReadsBreakpoint)
                    {
                        readsBreakpoint = true;
                    }

                    if (c.ReadsLocalization || c.DescendantReadsLocalization)
                    {
                        readsLocalization = true;
                    }

                    if (c.ReadsDirection || c.DescendantReadsDirection)
                    {
                        readsDirection = true;
                    }

                    if (c.ReadsStyle || c.DescendantReadsStyle || c.DynamicDescendantReadsStyle)
                    {
                        readsStyle = true;
                    }

                    if (c.ReadsStyleScope || c.DescendantReadsStyleScope || c.DynamicDescendantReadsStyleScope)
                    {
                        readsStyleScope = true;
                    }

                    if (c.StyleDependencyIncomplete || c.DescendantStyleDependencyIncomplete || c.DynamicDescendantStyleDependencyIncomplete)
                    {
                        styleDependencyIncomplete = true;
                    }

                    int childForeignEscape = CombineForeignEscapeSlot(c.ForeignFragmentEscapeSlot, c.DescendantForeignFragmentEscapeSlot);
                    if (childForeignEscape != 0 && childForeignEscape != parentSlot)
                    {
                        descendantForeignEscapeSlot = CombineForeignEscapeSlot(descendantForeignEscapeSlot, childForeignEscape);
                    }

                    cascadingMask |= c.CascadingMask | c.DescendantCascadingMask;
                }
            }

            child = c.NextSiblingSlot;
        }

        _entries[parentSlot].HasDirtyDescendant = hasDirty;
        _entries[parentSlot].DescendantReadsViewportSize = readsViewport;
        _entries[parentSlot].DescendantReadsBreakpoint = readsBreakpoint;
        _entries[parentSlot].DescendantReadsLocalization = readsLocalization;
        _entries[parentSlot].DescendantReadsDirection = readsDirection;
        _entries[parentSlot].DescendantReadsStyle = readsStyle;
        _entries[parentSlot].DescendantReadsStyleScope = readsStyleScope;
        _entries[parentSlot].DescendantStyleDependencyIncomplete = styleDependencyIncomplete;
        _entries[parentSlot].DescendantForeignFragmentEscapeSlot = descendantForeignEscapeSlot;
        _entries[parentSlot].DescendantCascadingMask = cascadingMask;
    }

    private int GetSlotDepth(int slot)
    {
        int depth = 0;
        int cur = slot;
        int guard = _allocatedSlots + 1;
        while (cur > 0 && cur <= _allocatedSlots && _entries[cur].IsActive && guard-- > 0)
        {
            cur = _entries[cur].ParentSlot;
            depth++;
        }

        return depth;
    }

    private int FindCommonAncestorSlot(int a, int b)
    {
        if (a <= 0 || b <= 0 || a > _allocatedSlots || b > _allocatedSlots || !_entries[a].IsActive || !_entries[b].IsActive)
        {
            return -1;
        }

        int depthA = GetSlotDepth(a);
        int depthB = GetSlotDepth(b);
        int curA = a;
        int curB = b;
        while (depthA > depthB && curA > 0)
        {
            curA = _entries[curA].ParentSlot;
            depthA--;
        }

        while (depthB > depthA && curB > 0)
        {
            curB = _entries[curB].ParentSlot;
            depthB--;
        }

        int guard = _allocatedSlots + 1;
        while (curA != curB && curA > 0 && curB > 0 && guard-- > 0)
        {
            curA = _entries[curA].ParentSlot;
            curB = _entries[curB].ParentSlot;
        }

        return curA > 0 && curA == curB ? curA : -1;
    }

    private int CombineForeignEscapeSlot(int existing, int candidate)
    {
        if (candidate == 0)
        {
            return existing;
        }

        if (existing == 0)
        {
            return candidate;
        }

        if (existing < 0 || candidate < 0)
        {
            return -1;
        }

        return existing == candidate ? existing : FindCommonAncestorSlot(existing, candidate);
    }

    private void MarkComponentDirtyOnUiThread(ComponentId id)
    {
        if (!TryResolveSlot(id, out int slot))
        {
            return;
        }

        MarkSlotDirty(slot);
    }

    private void MarkSlotDirty(int slot)
    {
        _entries[slot].CachedArenaGeneration = 0;
        _entries[slot].IsSyntheticAttachDirty = false;
        _entries[slot].IsStyleDirty = false;
        if (!_entries[slot].IsDirty)
        {
            _entries[slot].IsDirty = true;
            _dirtyCount++;
        }

        PropagateDirtyDescendant(_entries[slot].ParentSlot);
    }

    private void MarkSlotDirtyForStyle(int slot)
    {
        bool wasNonStyleDirty = _entries[slot].IsDirty && !_entries[slot].IsStyleDirty;
        MarkSlotDirty(slot);
        if (!wasNonStyleDirty)
        {
            _entries[slot].IsStyleDirty = true;
        }
    }

    private void PropagateDirtyDescendant(int parentSlot)
    {
        int cursor = parentSlot;
        while (cursor != 0)
        {
            ref ComponentEntry parent = ref _entries[cursor];
            if (!parent.IsActive || parent.IsRendering || parent.HasDirtyDescendant)
            {
                break;
            }

            parent.HasDirtyDescendant = true;
            cursor = parent.ParentSlot;
        }
    }

    private bool HasAnyDirtyChild(int parentSlot)
    {
        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref readonly ComponentEntry c = ref _entries[child];
            if (c.IsActive && (c.IsDirty || c.HasDirtyDescendant))
            {
                return true;
            }

            child = c.NextSiblingSlot;
        }

        return false;
    }

    private void RecomputeDirtyDescendantUpward(int startSlot)
    {
        int cursor = startSlot;
        while (cursor != 0 && _entries[cursor].IsActive && _entries[cursor].HasDirtyDescendant)
        {
            if (HasAnyDirtyChild(cursor))
            {
                break;
            }

            _entries[cursor].HasDirtyDescendant = false;
            cursor = _entries[cursor].ParentSlot;
        }
    }

    private void RebaseDescendantCaches(
        int parentSlot,
        uint prevGen,
        uint activeGen,
        long nodeDelta,
        long utf8Delta,
        in HeroRouteContext heroRoute)
    {
        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref ComponentEntry entry = ref _entries[child];
            if (entry.IsActive && entry.CachedArenaGeneration == prevGen)
            {
                entry.CachedArenaGeneration = activeGen;
                entry.CachedNodeStart = (uint)((long)entry.CachedNodeStart + nodeDelta);
                if (entry.CachedStyledRootNodeIndex != ElementNode.NoneIndex)
                {
                    entry.CachedStyledRootNodeIndex = (uint)((long)entry.CachedStyledRootNodeIndex + nodeDelta);
                }

                entry.CachedUtf8Start = (uint)((long)entry.CachedUtf8Start + utf8Delta);
                RebaseControlSlotsForComponent(entry.Id, nodeDelta, in heroRoute);
                RebaseDescendantCaches(child, prevGen, activeGen, nodeDelta, utf8Delta, in heroRoute);
            }

            child = entry.NextSiblingSlot;
        }
    }
}
