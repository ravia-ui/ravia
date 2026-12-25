using System.Diagnostics.CodeAnalysis;

namespace Ravia;

public sealed partial class ComponentHost
{
    /// <summary>
    /// Stack-only scope token returned by <see cref="BeginCustomRenderRoot"/> and closed by
    /// <see cref="EndCustomRenderRoot"/> for custom renderers such as <c>Ravia.Web</c>.
    /// </summary>
    internal ref struct CustomRenderRootScope
    {
        public int Slot;
        public int PrevRenderingSlot;
        public bool PushedScope;
        public CascadingValueScope<ViewportInfo> RootViewportScope;
        public CascadingValueScope<ILocalization> RootLocScope;
        public CascadingValueScope<AccessibilityPreferences> RootA11yScope;
    }

    /// <summary>
    /// Stack-only scope token returned by <see cref="BeginCustomRenderChild"/> and closed by
    /// <see cref="EndCustomRenderChild"/> for custom renderers such as <c>Ravia.Web</c>.
    /// </summary>
    internal readonly struct CustomRenderChildScope
    {
        public readonly int Slot;
        public readonly int PrevRenderingSlot;
        public readonly bool PushedScope;

        public CustomRenderChildScope(int slot, int prevRenderingSlot, bool pushedScope)
        {
            Slot = slot;
            PrevRenderingSlot = prevRenderingSlot;
            PushedScope = pushedScope;
        }
    }

    /// <summary>Attempts to retrieve the currently mounted root component instance without reflection.</summary>
    internal bool TryGetRootComponent([NotNullWhen(true)] out RaviaComponent? root) =>
        TryGetComponent(_rootId, out root);

    /// <summary>
    /// Begins a custom-renderer root pass (e.g., <c>Ravia.Web</c>), running DI injection, cascading
    /// parameters, <c>OnInitialized</c>/<c>OnParametersSet</c>, clearing dirty state for 0% idle CPU,
    /// and stamping <c>VisitedFrame</c>/<c>RenderedBodyFrame</c> for <see cref="PruneUnvisitedChildren"/>.
    /// </summary>
    internal RaviaComponent BeginCustomRenderRoot(
        ComponentId rootId,
        scoped ref FrameBuilder scratchBuilder,
        out CustomRenderRootScope scope)
    {
        if (!TryResolveSlot(rootId, out int slot))
        {
            throw new InvalidOperationException("Root ComponentId is not mounted on this ComponentHost.");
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
        _entries[slot].CascadingMask = 0UL;

        int prevRenderingSlot = _currentRenderingSlot;
        _currentRenderingSlot = slot;
        bool pushedScope = PushScopedServicesIfOwned(slot);
        CascadingValueScope<ViewportInfo> rootViewportScope = scratchBuilder.Arena is not null
            ? PushCascadingValue(ComponentId.None, 0u, 0u, in scratchBuilder.Arena.ViewportInfo, name: null, isFixed: false)
            : default;
        CascadingValueScope<ILocalization> rootLocScope = _localization is not null
            ? PushCascadingValue(ComponentId.None, 0u, 1u, in _localization, name: null, isFixed: false)
            : default;
        CascadingValueScope<AccessibilityPreferences> rootA11yScope =
            PushCascadingValue(ComponentId.None, 0u, 2u, in _accessibilityPreferences, name: null, isFixed: false);

        scope = new CustomRenderRootScope
        {
            Slot = slot,
            PrevRenderingSlot = prevRenderingSlot,
            PushedScope = pushedScope,
            RootViewportScope = rootViewportScope,
            RootLocScope = rootLocScope,
            RootA11yScope = rootA11yScope,
        };

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                instance.InvokeInjectServices(ActiveServices);
            }

            bool cascadingChanged = instance.InvokeApplyCascadingParameters(ref scratchBuilder);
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
            return instance;
        }
        catch
        {
            EndCustomRenderRoot(ref scope);
            throw;
        }
    }

    /// <summary>Completes a custom-renderer root pass started by <see cref="BeginCustomRenderRoot"/>.</summary>
    internal void EndCustomRenderRoot(scoped ref CustomRenderRootScope scope)
    {
        if (scope.Slot > 0 && scope.Slot <= _allocatedSlots && _entries[scope.Slot].IsActive)
        {
            RecomputeDescendantMetadata(scope.Slot);
        }

        scope.RootA11yScope.Dispose();
        scope.RootLocScope.Dispose();
        scope.RootViewportScope.Dispose();
        if (scope.PushedScope)
        {
            PopActiveServices();
        }

        _currentRenderingSlot = scope.PrevRenderingSlot;
        if (scope.Slot > 0 && scope.Slot <= _allocatedSlots && _entries[scope.Slot].IsActive)
        {
            _entries[scope.Slot].IsRendering = false;
        }
    }

    /// <summary>
    /// Begins a custom-renderer child pass (e.g., <c>Ravia.Web</c>), running DI, cascading parameters,
    /// lifecycle hooks, dirty clearing, and frame stamping without running <c>Render</c> twice.
    /// </summary>
    internal void BeginCustomRenderChild(
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged,
        scoped ref FrameBuilder scratchBuilder,
        out CustomRenderChildScope scope)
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

        if (_errorBoundaryDepth > 0)
        {
            RecordErrorBoundaryChildTouch(childId);
        }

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
        _entries[slot].CascadingMask = 0UL;

        int prevRenderingSlot = _currentRenderingSlot;
        _currentRenderingSlot = slot;
        bool pushedScope = PushScopedServicesIfOwned(slot);
        scope = new CustomRenderChildScope(slot, prevRenderingSlot, pushedScope);

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                child.InvokeInjectServices(ActiveServices);
            }

            bool cascadingChanged = child.InvokeApplyCascadingParameters(ref scratchBuilder);
            if (!_entries[slot].IsInitialized)
            {
                _entries[slot].IsInitialized = true;
                child.InvokeOnInitialized();
                child.InvokeOnParametersSet();
            }
            else if (paramsChanged || cascadingChanged)
            {
                child.InvokeOnParametersSet();
            }

            if (_entries[slot].IsDirty)
            {
                _entries[slot].IsDirty = false;
                _dirtyCount--;
            }

            _entries[slot].HasDirtyDescendant = false;
        }
        catch
        {
            EndCustomRenderChild(in scope);
            throw;
        }
    }

    /// <summary>Completes a custom-renderer child pass started by <see cref="BeginCustomRenderChild"/>.</summary>
    internal void EndCustomRenderChild(in CustomRenderChildScope scope)
    {
        if (scope.Slot > 0 && scope.Slot <= _allocatedSlots && _entries[scope.Slot].IsActive)
        {
            RecomputeDescendantMetadata(scope.Slot);
        }

        if (scope.PushedScope)
        {
            PopActiveServices();
        }

        if (scope.Slot > 0 && scope.Slot <= _allocatedSlots && _entries[scope.Slot].IsActive)
        {
            BubbleChildStyleDependenciesToCaller(scope.PrevRenderingSlot, scope.Slot);
            _entries[scope.Slot].IsRendering = false;
        }

        _currentRenderingSlot = scope.PrevRenderingSlot;
    }
}
