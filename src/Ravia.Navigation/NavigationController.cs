namespace Ravia.Navigation;

/// <summary>
/// Cascaded zero-reflection navigation contract consumed by routes via <c>[CascadingParameter] INavigator</c>.
/// </summary>
public interface INavigator
{
    /// <summary>True when more than one route is on the stack and <see cref="Pop()"/> can navigate back.</summary>
    bool CanPop { get; }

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

    /// <summary>Replaces the active top route with a route matched from <paramref name="path"/>.</summary>
    void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto);

    /// <summary>Pops the top route if <see cref="CanPop"/> is <c>true</c>, returning <c>true</c> when popped.</summary>
    bool Pop();

    /// <summary>Pops the top route and delivers <paramref name="result"/> to any awaiting <see cref="PushAsync{TResult}"/> caller.</summary>
    bool Pop<TResult>(TResult result);

    /// <summary>Pops all routes above the root entry, cancelling any pending awaited route tasks.</summary>
    void PopToRoot();
}

/// <summary>
/// Observable, NativeAOT-safe navigation stack controller coordinating route pushes, pops,
/// awaitable typed results, and outgoing transition retention for <see cref="NavHost"/>.
/// </summary>
public sealed class NavigationController : RaviaObservable, INavigator, IDisposable
{
    private readonly RouteRegistry _registry;
    private readonly List<NavStackEntry> _stack = new(8);
    private uint _nextEntryKey = 1u;
    private uint _transitionGeneration;
    private NavTransitionDirection _transitionDirection;
    private NavTransitionKind _activeTransitionKind;
    private NavStackEntry? _outgoingEntry;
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
        BeginPopTransition(removed);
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

        BeginPopTransition(removed);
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
        NavStackEntry top = _stack[^1];
        for (int i = _stack.Count - 1; i >= 1; i--)
        {
            _stack[i].Completer?.TryCancel();
            _stack.RemoveAt(i);
        }

        BeginPopTransition(top);
        NotifyChanged();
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
        _outgoingEntry = removed;
        _transitionDirection = NavTransitionDirection.Pop;
        _activeTransitionKind = NavTransitionKind.CupertinoSlide;
        _transitionGeneration++;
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

        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        _activeTransitionKind = NavTransitionKind.Auto;
        NotifyChanged();
    }

    /// <summary>Cancels all pending <see cref="PushAsync{TResult}"/> tasks on disposal.</summary>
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

        NotifyChanged();
    }

    private NavStackEntry CreateEntry(string path, NavTransitionKind transition, INavResultCompleter? completer)
    {
        if (!_registry.TryMatch(path, out Func<RouteParams, RaviaComponent> factory, out RouteParams parameters))
        {
            throw new InvalidOperationException($"No route registered matching '{path}'.");
        }

        string normalized = RouteRegistry.NormalizeFullPath(path);
        uint key = _nextEntryKey++;
        if (key == 0u)
        {
            key = _nextEntryKey++;
        }

        return new NavStackEntry(key, normalized, parameters, factory, transition, completer);
    }

    private void BeginPopTransition(NavStackEntry removed)
    {
        if (removed.Transition == NavTransitionKind.None)
        {
            _outgoingEntry = null;
            _transitionDirection = NavTransitionDirection.None;
            _activeTransitionKind = NavTransitionKind.Auto;
            return;
        }

        _outgoingEntry = removed;
        _transitionDirection = NavTransitionDirection.Pop;
        _activeTransitionKind = removed.Transition;
        _transitionGeneration++;
    }

    private void FinalizeActiveTransitionNoNotify()
    {
        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        _activeTransitionKind = NavTransitionKind.Auto;
    }
}
