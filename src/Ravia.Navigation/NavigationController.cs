namespace Ravia.Navigation;

/// <summary>
/// Cascaded zero-reflection navigation contract consumed by routes via <c>[CascadingParameter] INavigator</c>.
/// </summary>
public interface INavigator
{
    /// <summary>True when more than one route is on the stack and <see cref="Pop()"/> can navigate back.</summary>
    bool CanPop { get; }

    /// <summary>
    /// True when <see cref="NavigateBack"/> can leave the current route (either <see cref="CanPop"/> is <c>true</c>
    /// or the single deep-linked root route has a valid <see cref="RouteOptions.ParentPath"/> fallback).
    /// </summary>
    bool CanNavigateBack { get; }

    /// <summary>
    /// Synchronous, 0 B GC dirty-state query across the active top route and any registered
    /// <see cref="ICanDeactivate"/> leave guards. Returns <c>false</c> while unsaved state blocks immediate leave.
    /// </summary>
    bool CanDeactivateNow { get; }

    /// <summary>True while an asynchronous <see cref="ICanDeactivate.CanDeactivateAsync"/> confirmation is in flight.</summary>
    bool IsLeaveGuardPending { get; }

    /// <summary>Current stack depth (<c>&gt;= 0</c>).</summary>
    int Depth { get; }

    /// <summary>Normalized path of the active top route, or empty string when stack is empty.</summary>
    string CurrentPath { get; }

    /// <summary>Decoded parameters of the active top route.</summary>
    RouteParams CurrentParams { get; }

    /// <summary>Pushes a new route matched from <paramref name="path"/> onto the navigation stack.</summary>
    void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto);

    /// <summary>Pushes a route matched from <paramref name="path"/> and awaits its typed result when popped.</summary>
    Task<NavResult<TResult>> PushAsync<TResult>(string path, NavTransitionKind transition = NavTransitionKind.Auto);

    /// <summary>Replaces the active top route immediately (unguarded) with a route matched from <paramref name="path"/>.</summary>
    void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto);

    /// <summary>Pops the top route immediately (unguarded) if <see cref="CanPop"/> is <c>true</c>, returning <c>true</c> when popped.</summary>
    bool Pop();

    /// <summary>Pops the top route immediately (unguarded) and delivers <paramref name="result"/> to any awaiting <see cref="PushAsync{TResult}"/> caller.</summary>
    bool Pop<TResult>(TResult result);

    /// <summary>
    /// Navigates back immediately (unguarded): pops the top route when <see cref="CanPop"/> is <c>true</c>,
    /// or synthesizes the active route's <see cref="RouteOptions.ParentPath"/> fallback with a Pop transition when at stack depth <c>1</c>.
    /// </summary>
    bool NavigateBack();

    /// <summary>Pops all routes above the root entry immediately (unguarded), cancelling any pending awaited route tasks.</summary>
    void PopToRoot();

    /// <summary>Registers a descendant <see cref="ICanDeactivate"/> leave guard scoped to the rendering or active route stack entry.</summary>
    void RegisterLeaveGuard(ICanDeactivate guard);

    /// <summary>Unregisters a previously registered <see cref="ICanDeactivate"/> leave guard.</summary>
    void UnregisterLeaveGuard(ICanDeactivate guard);

    /// <summary>Evaluates active leave guards and pops the top route if allowed, returning <c>true</c> when popped.</summary>
    ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates active leave guards and pops the top route with <paramref name="result"/> if allowed.</summary>
    ValueTask<bool> TryPopAsync<TResult>(TResult result, CancellationToken cancellationToken = default);

    /// <summary>Evaluates active leave guards and navigates back (popping or falling back to <see cref="RouteOptions.ParentPath"/>) if allowed.</summary>
    ValueTask<bool> TryNavigateBackAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates active leave guards and replaces the top route with <paramref name="path"/> if allowed.</summary>
    ValueTask<bool> TryReplaceAsync(string path, NavTransitionKind transition = NavTransitionKind.Auto, CancellationToken cancellationToken = default);

    /// <summary>Evaluates leave guards across every route above root (top-to-bottom) and pops to root if all allow leaving.</summary>
    ValueTask<bool> TryPopToRootAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates active top-route leave guards for <paramref name="reason"/> without mutating the stack.</summary>
    ValueTask<bool> CanDeactivateActiveAsync(NavigationLeaveReason reason = NavigationLeaveReason.External, CancellationToken cancellationToken = default);

    /// <summary>Returns <c>true</c> when <paramref name="path"/> matches a registered route (ignoring any <c>#fragment</c>).</summary>
    bool CanMatch(string path) => !string.IsNullOrWhiteSpace(RouteTarget.StripFragment(path));

    /// <summary>Navigates immediately (unguarded) to <paramref name="target"/> via <see cref="Replace"/> or <see cref="Push"/>.</summary>
    void Navigate(RouteTarget target)
    {
        if (target.Replace)
        {
            Replace(target.Path, target.Transition);
        }
        else
        {
            Push(target.Path, target.Transition);
        }
    }

    /// <summary>
    /// Navigates to <paramref name="target"/>, respecting <see cref="ICanDeactivate"/> leave guards when
    /// <see cref="RouteTarget.Replace"/> is <c>true</c> and returning <c>false</c> when blocked or unmatched.
    /// </summary>
    ValueTask<bool> TryNavigateAsync(RouteTarget target, CancellationToken cancellationToken = default)
    {
        if (target.IsEmpty || IsLeaveGuardPending || !CanMatch(target.Path))
        {
            return ValueTask.FromResult(false);
        }

        if (target.Replace)
        {
            return TryReplaceAsync(target.Path, target.Transition, cancellationToken);
        }

        Push(target.Path, target.Transition);
        return ValueTask.FromResult(true);
    }
}

/// <summary>
/// Observable, NativeAOT-safe navigation stack controller coordinating route pushes, pops,
/// parent-fallback back navigation, <see cref="ICanDeactivate"/> leave guards, awaitable typed results,
/// and outgoing transition retention for <see cref="NavHost"/>.
/// </summary>
public sealed partial class NavigationController : RaviaObservable, INavigator, IDisposable
{
    private struct MountedRouteSlot
    {
        public uint EntryStableKey;
        public RaviaComponent Component;
    }

    private readonly RouteRegistry _registry;
    private readonly List<NavStackEntry> _stack = new(8);
    private readonly LeaveGuardTable _leaveGuards = new();
    private readonly List<ICanDeactivate> _guardScratch = new(4);
    private MountedRouteSlot[] _mountedRoutes = new MountedRouteSlot[8];
    private int _mountedRouteCount;
    private uint _nextEntryKey = 1u;
    private uint _stackVersion;
    private uint _lastMutationVersion;
    private int _lastPopCount;
    private NavigationMutationKind _lastMutationKind;
    private uint _transitionGeneration;
    private uint _renderingEntryKey;
    private NavTransitionDirection _transitionDirection;
    private NavTransitionKind _activeTransitionKind;
    private NavStackEntry? _outgoingEntry;
    private bool _leaveGuardInProgress;
    private bool _disposed;

    /// <summary>Creates a <see cref="NavigationController"/> backed by <paramref name="registry"/>.</summary>
    /// <param name="registry">Explicit reflection-free route registry.</param>
    /// <param name="initialPath">Optional initial route pushed synchronously onto the stack (e.g., <c>"/"</c>).</param>
    public NavigationController(RouteRegistry registry, string? initialPath = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        if (!string.IsNullOrWhiteSpace(initialPath))
        {
            PushInternal(initialPath, NavTransitionKind.None, completer: null, animate: false);
        }
    }

    /// <summary>Underlying route registry.</summary>
    public RouteRegistry Registry => _registry;

    /// <inheritdoc />
    public bool CanPop => _stack.Count > 1;

    /// <summary>True when at depth <c>1</c> and the root entry carries a valid registered <see cref="RouteOptions.ParentPath"/>.</summary>
    public bool HasParentFallback =>
        _stack.Count == 1 &&
        _stack[0].HasValidParentFallback &&
        !string.IsNullOrEmpty(_stack[0].ResolvedParentPath);

    /// <inheritdoc />
    public bool CanNavigateBack => CanPop || HasParentFallback;

    /// <inheritdoc />
    public bool CanDeactivateNow =>
        _stack.Count == 0 || CanDeactivateEntryNow(_stack[^1].StableKey);

    /// <summary>
    /// Synchronous, 0 B GC dirty-state query returning <c>true</c> when any mounted route entry
    /// on this stack currently has a dirty <see cref="ICanDeactivate"/> leave guard.
    /// </summary>
    public bool HasAnyDirtyGuard => !CanDeactivateRangeNow(0);

    /// <inheritdoc />
    public bool IsLeaveGuardPending => _leaveGuardInProgress;

    /// <inheritdoc />
    public int Depth => _stack.Count;

    /// <inheritdoc />
    public string CurrentPath => _stack.Count > 0 ? _stack[^1].Path : string.Empty;

    /// <inheritdoc />
    public RouteParams CurrentParams => _stack.Count > 0 ? _stack[^1].Params : RouteParams.Empty;

    /// <summary>Current active top stack entry, or <c>null</c> when empty.</summary>
    public NavStackEntry? CurrentEntry => _stack.Count > 0 ? _stack[^1] : null;

    /// <summary>Read-only view of mounted stack entries from root (<c>0</c>) to active top (<c>Count - 1</c>).</summary>
    public IReadOnlyList<NavStackEntry> Entries => _stack;

    internal uint TransitionGeneration => _transitionGeneration;

    internal uint StackVersion => _stackVersion;

    internal NavigationMutationKind LastMutationKind => _lastMutationKind;

    internal int LastPopCount => _lastPopCount;

    internal uint LastMutationVersion => _lastMutationVersion;

    internal NavTransitionDirection TransitionDirection => _transitionDirection;

    internal NavTransitionKind ActiveTransitionKind => _activeTransitionKind;

    internal NavStackEntry? OutgoingEntry => _outgoingEntry;

    /// <inheritdoc />
    public void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        PushInternal(path, transition, completer: null, animate: _stack.Count > 0 && transition != NavTransitionKind.None);
    }

    /// <inheritdoc />
    public Task<NavResult<TResult>> PushAsync<TResult>(string path, NavTransitionKind transition = NavTransitionKind.Auto)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var completer = new NavResultCompleter<TResult>();
        PushInternal(path, transition, completer, animate: _stack.Count > 0 && transition != NavTransitionKind.None);
        return completer.Task;
    }

    /// <inheritdoc />
    public void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NavStackEntry entry = CreateEntry(path, transition, completer: null);
        FinalizeActiveTransitionNoNotify();

        if (_stack.Count > 0)
        {
            NavStackEntry oldTop = _stack[^1];
            oldTop.Completer?.TryCancel();
            CleanupEntryGuardsAndRoute(oldTop.StableKey);
            _stack[^1] = entry;
            if (transition != NavTransitionKind.None)
            {
                _outgoingEntry = oldTop;
                _transitionDirection = NavTransitionDirection.Push;
                _activeTransitionKind = transition;
                _transitionGeneration++;
            }
        }
        else
        {
            _stack.Add(entry);
        }

        RecordMutation(NavigationMutationKind.Replace);
        _stackVersion++;
        NotifyChanged();
    }

    /// <summary>
    /// Clears the entire stack immediately (unguarded) and installs <paramref name="path"/> as the sole root entry
    /// (preserving its <see cref="RouteOptions.ParentPath"/> fallback metadata for deep links).
    /// </summary>
    public void ResetTo(string path, NavTransitionKind transition = NavTransitionKind.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NavStackEntry entry = CreateEntry(path, transition, completer: null);
        FinalizeActiveTransitionNoNotify();

        NavStackEntry? oldTop = _stack.Count > 0 ? _stack[^1] : null;
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            _stack[i].Completer?.TryCancel();
            CleanupEntryGuardsAndRoute(_stack[i].StableKey);
        }

        _stack.Clear();
        _stack.Add(entry);
        if (oldTop is not null && transition != NavTransitionKind.None)
        {
            _outgoingEntry = oldTop;
            _transitionDirection = NavTransitionDirection.Push;
            _activeTransitionKind = transition;
            _transitionGeneration++;
        }

        RecordMutation(NavigationMutationKind.Reset);
        _stackVersion++;
        NotifyChanged();
    }

    /// <inheritdoc />
    public bool Pop()
    {
        if (_disposed || _stack.Count <= 1)
        {
            return false;
        }

        FinalizeActiveTransitionNoNotify();
        NavStackEntry removed = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        removed.Completer?.TryCancel();
        CleanupEntryGuardsAndRoute(removed.StableKey);
        BeginPopTransition(removed, fallbackAutoIfNone: false);
        RecordMutation(NavigationMutationKind.Pop, popCount: 1);
        _stackVersion++;
        NotifyChanged();
        return true;
    }

    /// <inheritdoc />
    public bool Pop<TResult>(TResult result)
    {
        if (_disposed || _stack.Count <= 1)
        {
            return false;
        }

        FinalizeActiveTransitionNoNotify();
        NavStackEntry removed = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        if (removed.Completer is NavResultCompleter<TResult> typed)
        {
            typed.TrySetResult(result);
        }
        else
        {
            removed.Completer?.TryCancel();
        }

        CleanupEntryGuardsAndRoute(removed.StableKey);
        BeginPopTransition(removed, fallbackAutoIfNone: false);
        RecordMutation(NavigationMutationKind.Pop, popCount: 1);
        _stackVersion++;
        NotifyChanged();
        return true;
    }

    /// <inheritdoc />
    public bool NavigateBack()
    {
        if (_disposed || _stack.Count == 0)
        {
            return false;
        }

        if (_stack.Count > 1)
        {
            return Pop();
        }

        NavStackEntry current = _stack[0];
        if (!current.HasValidParentFallback ||
            string.IsNullOrEmpty(current.ResolvedParentPath) ||
            !_registry.CanMatch(current.ResolvedParentPath))
        {
            return false;
        }

        NavStackEntry parentEntry = CreateEntry(current.ResolvedParentPath, NavTransitionKind.Auto, completer: null);
        FinalizeActiveTransitionNoNotify();
        current.Completer?.TryCancel();
        CleanupEntryGuardsAndRoute(current.StableKey);
        _stack[0] = parentEntry;
        BeginPopTransition(current, fallbackAutoIfNone: true);
        RecordMutation(NavigationMutationKind.NavigateBackFallback);
        _stackVersion++;
        NotifyChanged();
        return true;
    }

    /// <inheritdoc />
    public void PopToRoot()
    {
        if (_disposed || _stack.Count <= 1)
        {
            return;
        }

        FinalizeActiveTransitionNoNotify();
        int poppedCount = _stack.Count - 1;
        NavStackEntry top = _stack[^1];
        for (int i = _stack.Count - 1; i >= 1; i--)
        {
            _stack[i].Completer?.TryCancel();
            CleanupEntryGuardsAndRoute(_stack[i].StableKey);
            _stack.RemoveAt(i);
        }

        BeginPopTransition(top, fallbackAutoIfNone: false);
        RecordMutation(NavigationMutationKind.PopToRoot, poppedCount);
        _stackVersion++;
        NotifyChanged();
    }

    /// <inheritdoc />
    public void RegisterLeaveGuard(ICanDeactivate guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (_disposed)
        {
            return;
        }

        uint targetKey = _renderingEntryKey != 0u
            ? _renderingEntryKey
            : _stack.Count > 0 ? _stack[^1].StableKey : 0u;
        if (targetKey != 0u)
        {
            _leaveGuards.Register(targetKey, guard);
        }
    }

    /// <inheritdoc />
    public void UnregisterLeaveGuard(ICanDeactivate guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _leaveGuards.Unregister(guard);
    }

    /// <summary>
    /// Synchronous, 0 B GC dirty-state query across stack entries from top down to <paramref name="lowestIndex"/> inclusive.
    /// </summary>
    public bool CanDeactivateRangeNow(int lowestIndex)
    {
        if (_stack.Count == 0)
        {
            return true;
        }

        int floor = Math.Clamp(lowestIndex, 0, _stack.Count - 1);
        for (int i = _stack.Count - 1; i >= floor; i--)
        {
            if (!CanDeactivateEntryNow(_stack[i].StableKey))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _stack.Count <= 1 || _leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (CanDeactivateNow)
        {
            return ValueTask.FromResult(Pop());
        }

        return TryPopCoreAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryPopAsync<TResult>(TResult result, CancellationToken cancellationToken = default)
    {
        if (_disposed || _stack.Count <= 1 || _leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (CanDeactivateNow)
        {
            return ValueTask.FromResult(Pop(result));
        }

        return TryPopResultCoreAsync(result, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryNavigateBackAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !CanNavigateBack || _leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (CanDeactivateNow)
        {
            return ValueTask.FromResult(NavigateBack());
        }

        return TryNavigateBackCoreAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryReplaceAsync(
        string path,
        NavTransitionKind transition = NavTransitionKind.Auto,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (_stack.Count == 0 || CanDeactivateNow)
        {
            Replace(path, transition);
            return ValueTask.FromResult(true);
        }

        return TryReplaceCoreAsync(path, transition, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryPopToRootAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _stack.Count <= 1 || _leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (CanDeactivateRangeNow(lowestIndex: 1))
        {
            PopToRoot();
            return ValueTask.FromResult(true);
        }

        return TryPopToRootCoreAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> CanDeactivateActiveAsync(
        NavigationLeaveReason reason = NavigationLeaveReason.External,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _stack.Count == 0)
        {
            return ValueTask.FromResult(true);
        }

        if (_leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (CanDeactivateNow)
        {
            return ValueTask.FromResult(true);
        }

        return EvaluateRangeGuardsAsync(_stack.Count - 1, _stack.Count - 1, reason, cancellationToken);
    }

    /// <summary>
    /// Evaluates dirty <see cref="ICanDeactivate"/> guards from top down to <paramref name="lowestIndex"/> inclusive
    /// without mutating the stack (used by <see cref="TryPopToRootAsync"/> and <see cref="ShellNavigationController"/>).
    /// </summary>
    public ValueTask<bool> CanDeactivateRangeAsync(
        int lowestIndex,
        NavigationLeaveReason reason = NavigationLeaveReason.External,
        CancellationToken cancellationToken = default) =>
        _stack.Count == 0
            ? ValueTask.FromResult(true)
            : CanDeactivateSliceAsync(
                Math.Clamp(lowestIndex, 0, _stack.Count - 1),
                _stack.Count - 1,
                reason,
                cancellationToken);

    /// <summary>
    /// Evaluates dirty <see cref="ICanDeactivate"/> guards across stack slice
    /// <c>[lowestIndex..highestIndex]</c> inclusive without re-prompting entries above <paramref name="highestIndex"/>.
    /// </summary>
    internal ValueTask<bool> CanDeactivateSliceAsync(
        int lowestIndex,
        int highestIndex,
        NavigationLeaveReason reason,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _stack.Count == 0 || lowestIndex > highestIndex)
        {
            return ValueTask.FromResult(true);
        }

        if (_leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        int ceiling = Math.Clamp(highestIndex, 0, _stack.Count - 1);
        int floor = Math.Clamp(lowestIndex, 0, ceiling);
        for (int i = ceiling; i >= floor; i--)
        {
            if (!CanDeactivateEntryNow(_stack[i].StableKey))
            {
                return EvaluateRangeGuardsAsync(floor, ceiling, reason, cancellationToken);
            }
        }

        return ValueTask.FromResult(true);
    }

    /// <summary>Commits an interactive swipe-back pop (caller manages the outgoing slide-to-1 spring directly).</summary>
    internal bool CommitInteractiveSwipePop(out NavStackEntry? poppedEntry)
    {
        if (_disposed || _stack.Count <= 1)
        {
            poppedEntry = null;
            return false;
        }

        FinalizeActiveTransitionNoNotify();
        NavStackEntry removed = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        removed.Completer?.TryCancel();
        CleanupEntryGuardsAndRoute(removed.StableKey);
        _outgoingEntry = removed;
        _transitionDirection = NavTransitionDirection.Pop;
        _activeTransitionKind = NavTransitionKind.CupertinoSlide;
        _transitionGeneration++;
        RecordMutation(NavigationMutationKind.Pop, popCount: 1);
        _stackVersion++;
        poppedEntry = removed;
        NotifyChanged();
        return true;
    }

    /// <summary>Clears any completed outgoing transition entry so <see cref="NavHost"/> unmounts it cleanly.</summary>
    internal void CompleteActiveTransition(uint expectedGeneration)
    {
        if (_transitionDirection == NavTransitionDirection.None || _transitionGeneration != expectedGeneration)
        {
            return;
        }

        if (_outgoingEntry is not null)
        {
            CleanupEntryGuardsAndRoute(_outgoingEntry.StableKey);
        }

        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        _activeTransitionKind = NavTransitionKind.Auto;
        NotifyChanged();
    }

    internal void BeginRenderEntry(uint entryStableKey) => _renderingEntryKey = entryStableKey;

    internal void EndRenderEntry() => _renderingEntryKey = 0u;

    internal void AttachMountedRoute(uint entryStableKey, RaviaComponent component)
    {
        if (entryStableKey == 0u || component is null)
        {
            return;
        }

        for (int i = 0; i < _mountedRouteCount; i++)
        {
            if (_mountedRoutes[i].EntryStableKey == entryStableKey)
            {
                _mountedRoutes[i].Component = component;
                return;
            }
        }

        if (_mountedRouteCount == _mountedRoutes.Length)
        {
            Array.Resize(ref _mountedRoutes, _mountedRoutes.Length * 2);
        }

        _mountedRoutes[_mountedRouteCount++] = new MountedRouteSlot
        {
            EntryStableKey = entryStableKey,
            Component = component,
        };
    }

    internal void DetachMountedRoutesExcept(uint keepPrimaryKey, uint keepSecondaryKey = 0u)
    {
        for (int i = _mountedRouteCount - 1; i >= 0; i--)
        {
            uint key = _mountedRoutes[i].EntryStableKey;
            if (key != keepPrimaryKey && (keepSecondaryKey == 0u || key != keepSecondaryKey))
            {
                RemoveMountedRouteAt(i);
            }
        }
    }

    internal void DetachAllMountedRoutes()
    {
        Array.Clear(_mountedRoutes, 0, _mountedRouteCount);
        _mountedRouteCount = 0;
        _renderingEntryKey = 0u;
    }

    /// <summary>Cancels all pending <see cref="PushAsync{TResult}(string, NavTransitionKind)"/> tasks on disposal.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _outgoingEntry?.Completer?.TryCancel();
        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            _stack[i].Completer?.TryCancel();
        }

        _leaveGuards.Clear();
        DetachAllMountedRoutes();
    }

    private async ValueTask<bool> TryPopCoreAsync(CancellationToken ct)
    {
        uint version = _stackVersion;
        if (!await EvaluateRangeGuardsAsync(_stack.Count - 1, _stack.Count - 1, NavigationLeaveReason.Pop, ct).ConfigureAwait(true))
        {
            return false;
        }

        return !_disposed && _stackVersion == version && Pop();
    }

    private async ValueTask<bool> TryPopResultCoreAsync<TResult>(TResult result, CancellationToken ct)
    {
        uint version = _stackVersion;
        if (!await EvaluateRangeGuardsAsync(_stack.Count - 1, _stack.Count - 1, NavigationLeaveReason.Pop, ct).ConfigureAwait(true))
        {
            return false;
        }

        return !_disposed && _stackVersion == version && Pop(result);
    }

    private async ValueTask<bool> TryNavigateBackCoreAsync(CancellationToken ct)
    {
        uint version = _stackVersion;
        if (!await EvaluateRangeGuardsAsync(_stack.Count - 1, _stack.Count - 1, NavigationLeaveReason.Back, ct).ConfigureAwait(true))
        {
            return false;
        }

        return !_disposed && _stackVersion == version && NavigateBack();
    }

    private async ValueTask<bool> TryReplaceCoreAsync(string path, NavTransitionKind transition, CancellationToken ct)
    {
        uint version = _stackVersion;
        if (!await EvaluateRangeGuardsAsync(_stack.Count - 1, _stack.Count - 1, NavigationLeaveReason.Replace, ct).ConfigureAwait(true))
        {
            return false;
        }

        if (_disposed || _stackVersion != version)
        {
            return false;
        }

        Replace(path, transition);
        return true;
    }

    private async ValueTask<bool> TryPopToRootCoreAsync(CancellationToken ct)
    {
        uint version = _stackVersion;
        if (!await EvaluateRangeGuardsAsync(1, _stack.Count - 1, NavigationLeaveReason.PopToRoot, ct).ConfigureAwait(true))
        {
            return false;
        }

        if (_disposed || _stackVersion != version || _stack.Count <= 1)
        {
            return false;
        }

        PopToRoot();
        return true;
    }

    private async ValueTask<bool> EvaluateRangeGuardsAsync(
        int lowestIndex,
        int highestIndex,
        NavigationLeaveReason reason,
        CancellationToken ct)
    {
        if (_disposed || _leaveGuardInProgress || _stack.Count == 0)
        {
            return false;
        }

        uint expectedVersion = _stackVersion;
        _guardScratch.Clear();
        int ceiling = Math.Clamp(highestIndex, 0, _stack.Count - 1);
        int floor = Math.Clamp(lowestIndex, 0, ceiling);
        for (int i = ceiling; i >= floor; i--)
        {
            uint entryKey = _stack[i].StableKey;
            _leaveGuards.CollectDirtyEntryGuards(entryKey, FindMountedRoute(entryKey), _guardScratch);
        }

        if (_guardScratch.Count == 0)
        {
            return true;
        }

        // Snapshot guards locally so _guardScratch cannot be clobbered if re-entered after disposal.
        ICanDeactivate[] guards = _guardScratch.ToArray();
        _guardScratch.Clear();

        _leaveGuardInProgress = true;
        try
        {
            for (int i = 0; i < guards.Length; i++)
            {
                bool allow = await guards[i].CanDeactivateAsync(reason, ct).ConfigureAwait(true);
                if (!allow || _disposed || _stackVersion != expectedVersion)
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            _leaveGuardInProgress = false;
        }
    }

    private bool CanDeactivateEntryNow(uint entryStableKey) =>
        _leaveGuards.CanDeactivateEntryNow(entryStableKey, FindMountedRoute(entryStableKey));

    private RaviaComponent? FindMountedRoute(uint entryStableKey)
    {
        for (int i = 0; i < _mountedRouteCount; i++)
        {
            if (_mountedRoutes[i].EntryStableKey == entryStableKey)
            {
                return _mountedRoutes[i].Component;
            }
        }

        return null;
    }

    private void CleanupEntryGuardsAndRoute(uint entryStableKey)
    {
        _leaveGuards.RemoveForEntry(entryStableKey);
        for (int i = _mountedRouteCount - 1; i >= 0; i--)
        {
            if (_mountedRoutes[i].EntryStableKey == entryStableKey)
            {
                RemoveMountedRouteAt(i);
                return;
            }
        }
    }

    private void RemoveMountedRouteAt(int index)
    {
        int tail = _mountedRouteCount - index - 1;
        if (tail > 0)
        {
            Array.Copy(_mountedRoutes, index + 1, _mountedRoutes, index, tail);
        }

        _mountedRoutes[--_mountedRouteCount] = default;
    }

    private void PushInternal(string path, NavTransitionKind transition, INavResultCompleter? completer, bool animate)
    {
        NavStackEntry entry = CreateEntry(path, transition, completer);
        FinalizeActiveTransitionNoNotify();
        _stack.Add(entry);
        if (animate)
        {
            _outgoingEntry = null;
            _transitionDirection = NavTransitionDirection.Push;
            _activeTransitionKind = transition;
            _transitionGeneration++;
        }

        RecordMutation(NavigationMutationKind.Push);
        _stackVersion++;
        NotifyChanged();
    }

    private void RecordMutation(NavigationMutationKind kind, int popCount = 0)
    {
        _lastMutationKind = kind;
        _lastPopCount = popCount;
        _lastMutationVersion++;
    }

    private NavStackEntry CreateEntry(string path, NavTransitionKind transition, INavResultCompleter? completer)
    {
        if (!_registry.TryMatchWithServices(path, out Func<RouteParams, IServiceProvider, RaviaComponent> factory, out RouteParams parameters, out RouteOptions options))
        {
            throw new InvalidOperationException($"No route registered matching '{path}'.");
        }

        string normalized = RouteRegistry.NormalizeFullPath(path);
        string? resolvedParent = RouteRegistry.ResolveParentPath(options.ParentPath, parameters);
        bool hasValidParent = !string.IsNullOrEmpty(resolvedParent) && _registry.CanMatch(resolvedParent);
        uint key = _nextEntryKey++;
        if (key == 0u)
        {
            key = _nextEntryKey++;
        }

        return new NavStackEntry(
            key,
            normalized,
            parameters,
            factory,
            transition,
            completer,
            resolvedParent,
            hasValidParent,
            options.BranchId);
    }

    private void BeginPopTransition(NavStackEntry removed, bool fallbackAutoIfNone)
    {
        NavTransitionKind effective = removed.Transition == NavTransitionKind.None && fallbackAutoIfNone
            ? NavTransitionKind.Auto
            : removed.Transition;
        if (effective == NavTransitionKind.None)
        {
            _outgoingEntry = null;
            _transitionDirection = NavTransitionDirection.None;
            _activeTransitionKind = NavTransitionKind.Auto;
            return;
        }

        _outgoingEntry = removed;
        _transitionDirection = NavTransitionDirection.Pop;
        _activeTransitionKind = effective;
        _transitionGeneration++;
    }

    private void FinalizeActiveTransitionNoNotify()
    {
        if (_outgoingEntry is not null)
        {
            CleanupEntryGuardsAndRoute(_outgoingEntry.StableKey);
        }

        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        _activeTransitionKind = NavTransitionKind.Auto;
    }
}
