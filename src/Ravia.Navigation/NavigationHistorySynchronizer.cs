namespace Ravia.Navigation;

/// <summary>
/// Bidirectional, zero-Web-dependency synchronizer keeping a <see cref="NavigationController"/> or
/// multi-branch <see cref="ShellNavigationController"/> in lockstep with a platform history stack
/// (<see cref="INavigationHistoryTransport"/>), with single-source mutation/branch version tracking,
/// journal-bounded <c>history.go(-delta)</c>, loop-safe asynchronous <see cref="ICanDeactivate"/>
/// <c>popstate</c> confirmation &amp; burst rollback, <c>bfcache</c>-safe <c>beforeunload</c> lifecycle,
/// and <c>0 B</c> steady-state GC on clean fast paths.
/// </summary>
public sealed partial class NavigationHistorySynchronizer : IDisposable
{
    private const int MaxJournalEntries = 128;

    private struct JournalEntry
    {
        public string Path;
        public int BranchIndex;
        public int HistoryIndex;
    }

    private enum PopStateActionKind : byte
    {
        None = 0,
        PopActive = 1,
        SelectBranch = 2,
        SelectBranchAndPop = 3,
        ReplaceOrDeepLink = 4,
    }

    private readonly struct ResolvedPopStatePlan
    {
        public PopStateActionKind Action { get; init; }
        public int TargetBranch { get; init; }
        public int PopCount { get; init; }
        public int MatchedJournalIndex { get; init; }
        public bool NeedsTargetResetGuard { get; init; }
        public string? CleanUrlOverride { get; init; }
    }

    private sealed class SyncObserver(NavigationHistorySynchronizer owner) : IRaviaObserver
    {
        public void OnObservableChanged() => owner.OnObservedNavigationChanged();
    }

    private readonly NavigationController? _controller;
    private readonly ShellNavigationController? _shell;
    private readonly INavigationHistoryTransport _transport;
    private readonly NavigationHistorySyncOptions _options;
    private readonly SyncObserver _observer;
    private readonly Action<string, int> _onTransportPopState;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly JournalEntry[] _historyJournal = new JournalEntry[MaxJournalEntries];
    private readonly uint[]? _lastObservedBranchMutationVersions;

    private uint _lastObservedMutationVersion;
    private uint _lastObservedBranchSelectionVersion;
    private int _journalCount;
    private int _journalCursor = -1;
    private int _sessionOriginIndex;
    private int _lastCommittedHistoryIndex;
    private int _latestObservedBrowserIndex;
    private string? _latestObservedBrowserUrl;
    private int _pendingSuppressionCount;
    private bool _popStateGuardPending;
    private bool _suppressOutgoingSync;
    private bool _beforeUnloadAttached;
    private string _lastSyncedUrl = string.Empty;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="NavigationHistorySynchronizer"/> binding <paramref name="controller"/>
    /// to <paramref name="transport"/> using <see cref="NavigationHistorySyncOptions.Default"/>.
    /// </summary>
    public NavigationHistorySynchronizer(
        NavigationController controller,
        INavigationHistoryTransport transport)
        : this(controller, transport, NavigationHistorySyncOptions.Default)
    {
    }

    /// <summary>
    /// Creates a <see cref="NavigationHistorySynchronizer"/> binding <paramref name="controller"/>
    /// to <paramref name="transport"/> with explicit <paramref name="options"/>.
    /// </summary>
    /// <param name="controller">Single-stack navigation controller to synchronize.</param>
    /// <param name="transport">Platform history transport.</param>
    /// <param name="options">
    /// Synchronization options. Note that <c>default(NavigationHistorySyncOptions)</c> disables all boolean flags;
    /// pass <see cref="NavigationHistorySyncOptions.Default"/> or use the 2-argument constructor for recommended defaults.
    /// </param>
    public NavigationHistorySynchronizer(
        NavigationController controller,
        INavigationHistoryTransport transport,
        NavigationHistorySyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(transport);
        _controller = controller;
        _transport = transport;
        _options = options;
        _observer = new SyncObserver(this);
        _onTransportPopState = OnTransportPopState;
        Initialize();
    }

    /// <summary>
    /// Creates a <see cref="NavigationHistorySynchronizer"/> binding <paramref name="shell"/>
    /// to <paramref name="transport"/> using <see cref="NavigationHistorySyncOptions.Default"/>.
    /// </summary>
    public NavigationHistorySynchronizer(
        ShellNavigationController shell,
        INavigationHistoryTransport transport)
        : this(shell, transport, NavigationHistorySyncOptions.Default)
    {
    }

    /// <summary>
    /// Creates a <see cref="NavigationHistorySynchronizer"/> binding <paramref name="shell"/>
    /// to <paramref name="transport"/> with explicit <paramref name="options"/>.
    /// </summary>
    /// <param name="shell">Multi-branch shell navigation controller to synchronize.</param>
    /// <param name="transport">Platform history transport.</param>
    /// <param name="options">
    /// Synchronization options. Note that <c>default(NavigationHistorySyncOptions)</c> disables all boolean flags;
    /// pass <see cref="NavigationHistorySyncOptions.Default"/> or use the 2-argument constructor for recommended defaults.
    /// </param>
    public NavigationHistorySynchronizer(
        ShellNavigationController shell,
        INavigationHistoryTransport transport,
        NavigationHistorySyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(transport);
        _shell = shell;
        _transport = transport;
        _options = options;
        _observer = new SyncObserver(this);
        _onTransportPopState = OnTransportPopState;
        _lastObservedBranchMutationVersions = new uint[shell.BranchCount];
        Initialize();
    }

    /// <summary>
    /// True when any mounted route (across all branches for a <see cref="ShellNavigationController"/>)
    /// currently has a dirty <see cref="ICanDeactivate"/> guard (<c>0 B</c> GC).
    /// </summary>
    public bool HasActiveDirtyGuard =>
        !_disposed && (_shell is not null ? _shell.HasAnyDirtyGuard : _controller!.HasAnyDirtyGuard);

    /// <summary>True while an asynchronous <c>popstate</c> <see cref="ICanDeactivate"/> confirmation is in flight.</summary>
    public bool IsPopStateGuardPending => _popStateGuardPending;

    /// <summary>Last URL synchronized between navigation state and <see cref="INavigationHistoryTransport"/>.</summary>
    public string LastSyncedUrl => _lastSyncedUrl;

    /// <summary>
    /// Synchronizes <see cref="INavigationHistoryTransport.SetBeforeUnloadAttached"/> strictly on state
    /// transitions (<c>0 B</c> GC steady state), preserving browser <c>bfcache</c> whenever clean.
    /// </summary>
    /// <param name="extraRootGuard">Optional root-level <see cref="ICanDeactivate"/> guard outside route entries.</param>
    /// <returns><c>true</c> when any dirty guard is active; otherwise <c>false</c>.</returns>
    public bool SyncBeforeUnload(ICanDeactivate? extraRootGuard = null)
    {
        if (_disposed)
        {
            return false;
        }

        bool dirty = HasActiveDirtyGuard || (extraRootGuard is not null && !extraRootGuard.CanDeactivateNow);
        if (dirty != _beforeUnloadAttached)
        {
            _beforeUnloadAttached = dirty;
            _transport.SetBeforeUnloadAttached(dirty);
        }

        return dirty;
    }

    /// <summary>
    /// Detaches all navigation observers, releases <c>beforeunload</c> if attached,
    /// cancels any in-flight asynchronous leave guard, and unsubscribes from <see cref="INavigationHistoryTransport.PopState"/>.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transport.PopState -= _onTransportPopState;

        if (_shell is not null)
        {
            _shell.Unsubscribe(_observer);
            for (int i = 0; i < _shell.BranchCount; i++)
            {
                _shell.GetBranchController(i).Unsubscribe(_observer);
            }
        }
        else if (_controller is not null)
        {
            _controller.Unsubscribe(_observer);
        }

        if (_beforeUnloadAttached)
        {
            _beforeUnloadAttached = false;
            _transport.SetBeforeUnloadAttached(false);
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        _disposeCts.Dispose();
    }

    private NavigationController ActiveController => _shell is not null ? _shell.ActiveController : _controller!;

    private int ActiveBranchIndex => _shell is not null ? _shell.SelectedBranchIndex : -1;

    private RouteRegistry Registry => _shell is not null ? _shell.Registry : _controller!.Registry;

    private void Initialize()
    {
        _suppressOutgoingSync = true;
        try
        {
            if (_options.SyncInitialBrowserUrl)
            {
                ReconcileInitialBrowserUrl();
            }

            SyncObservedVersions();
            string activePath = ActiveController.CurrentPath;
            _lastSyncedUrl = activePath;
            int initialIndex = _transport.CurrentIndex;
            _sessionOriginIndex = initialIndex;
            _lastCommittedHistoryIndex = initialIndex;
            _latestObservedBrowserIndex = initialIndex;
            _latestObservedBrowserUrl = activePath;

            if (!string.IsNullOrEmpty(activePath))
            {
                _historyJournal[0] = new JournalEntry
                {
                    Path = activePath,
                    BranchIndex = ActiveBranchIndex,
                    HistoryIndex = initialIndex,
                };
                _journalCount = 1;
                _journalCursor = 0;
            }
        }
        finally
        {
            _suppressOutgoingSync = false;
        }

        if (_options.SyncBeforeUnload)
        {
            SyncBeforeUnload();
        }

        if (_shell is not null)
        {
            _shell.Subscribe(_observer);
            for (int i = 0; i < _shell.BranchCount; i++)
            {
                _shell.GetBranchController(i).Subscribe(_observer);
            }
        }
        else if (_controller is not null)
        {
            _controller.Subscribe(_observer);
        }

        _transport.PopState += _onTransportPopState;
    }

    private void ReconcileInitialBrowserUrl()
    {
        string transportUrl = _transport.CurrentUrl;
        string activePath = ActiveController.CurrentPath;
        ReadOnlySpan<char> cleanInitialSpan = RouteTarget.StripFragmentSpan(
            transportUrl is null ? ReadOnlySpan<char>.Empty : transportUrl.AsSpan()).Trim();

        if (cleanInitialSpan.IsEmpty)
        {
            if (!string.IsNullOrEmpty(activePath))
            {
                _transport.ReplaceState(activePath);
            }

            return;
        }

        if (!string.IsNullOrEmpty(activePath) &&
            NavLinkPathMatcher.IsSameNormalizedPath(activePath.AsSpan(), cleanInitialSpan))
        {
            return;
        }

        string cleanInitial = RouteTarget.StripFragment(transportUrl);
        if (!Registry.CanMatch(cleanInitial))
        {
            return;
        }

        if (_shell is not null)
        {
            _ = _shell.CommitDeepLinkUnguarded(cleanInitial, NavTransitionKind.None);
        }
        else if (_controller is not null)
        {
            _controller.ResetTo(cleanInitial, NavTransitionKind.None);
        }
    }

    private void OnObservedNavigationChanged()
    {
        if (_disposed || _suppressOutgoingSync)
        {
            return;
        }

        if (_shell is not null)
        {
            OnShellNavigationChanged();
        }
        else if (_controller is not null)
        {
            OnSingleControllerChanged();
        }
    }

    private void OnSingleControllerChanged()
    {
        uint currentMutVer = _controller!.LastMutationVersion;
        if (currentMutVer == _lastObservedMutationVersion)
        {
            if (_options.SyncBeforeUnload)
            {
                SyncBeforeUnload();
            }

            return;
        }

        _lastObservedMutationVersion = currentMutVer;
        SyncActiveMutation(_controller, branchIndex: -1);
    }

    private void OnShellNavigationChanged()
    {
        int activeBranch = _shell!.SelectedBranchIndex;
        NavigationController active = _shell.ActiveController;
        uint currentBranchVer = _shell.BranchSelectionVersion;
        uint currentActiveMutVer = active.LastMutationVersion;

        bool branchSwitched = currentBranchVer != _lastObservedBranchSelectionVersion;
        bool activeMutated = currentActiveMutVer != _lastObservedBranchMutationVersions![activeBranch];

        for (int i = 0; i < _lastObservedBranchMutationVersions.Length; i++)
        {
            if (i != activeBranch)
            {
                _lastObservedBranchMutationVersions[i] = _shell.GetBranchController(i).LastMutationVersion;
            }
        }

        if (!branchSwitched && !activeMutated)
        {
            if (_options.SyncBeforeUnload)
            {
                SyncBeforeUnload();
            }

            return;
        }

        _lastObservedBranchSelectionVersion = currentBranchVer;
        _lastObservedBranchMutationVersions[activeBranch] = currentActiveMutVer;

        if (branchSwitched)
        {
            // RestoreState reconciles in place via ReplaceState; normal branch switches
            // (TrySelectBranchSync/Async) and cross-branch CommitDeepLink emit PushState(active.CurrentPath)
            // so Back history to the previous branch is preserved without reading stale LastMutationKind (D1).
            string activePath = active.CurrentPath;
            if (_shell.LastBranchSelectionWasRestore)
            {
                if (!string.IsNullOrEmpty(activePath))
                {
                    ReplaceOnTransport(activePath, activeBranch);
                }
            }
            else if (!string.IsNullOrEmpty(activePath) &&
                !NavLinkPathMatcher.IsSameNormalizedPath(_lastSyncedUrl.AsSpan(), activePath.AsSpan()))
            {
                PushToTransport(activePath, activeBranch);
            }
            else if (!string.IsNullOrEmpty(activePath) && _journalCursor >= 0)
            {
                _historyJournal[_journalCursor].BranchIndex = activeBranch;
            }

            if (_options.SyncBeforeUnload)
            {
                SyncBeforeUnload();
            }

            return;
        }

        SyncActiveMutation(active, activeBranch);
    }

    private void SyncActiveMutation(NavigationController active, int branchIndex)
    {
        string activePath = active.CurrentPath;
        if (string.IsNullOrEmpty(activePath))
        {
            if (_options.SyncBeforeUnload)
            {
                SyncBeforeUnload();
            }

            return;
        }

        switch (active.LastMutationKind)
        {
            case NavigationMutationKind.Push:
                if (!NavLinkPathMatcher.IsSameNormalizedPath(_lastSyncedUrl.AsSpan(), activePath.AsSpan()))
                {
                    PushToTransport(activePath, branchIndex);
                }

                break;

            case NavigationMutationKind.Replace:
            case NavigationMutationKind.Reset:
            case NavigationMutationKind.NavigateBackFallback:
                ReplaceOnTransport(activePath, branchIndex);
                break;

            case NavigationMutationKind.Pop:
            case NavigationMutationKind.PopToRoot:
                {
                    int delta = active.LastPopCount > 0 ? active.LastPopCount : 1;
                    if (_options.UseHistoryGoOnProgrammaticPop &&
                        CanSafelyHistoryGoBack(delta, activePath, branchIndex, out int targetJournalIdx, out int targetHistoryIdx))
                    {
                        _journalCursor = targetJournalIdx;
                        _lastSyncedUrl = activePath;
                        _lastCommittedHistoryIndex = targetHistoryIdx;
                        _latestObservedBrowserIndex = targetHistoryIdx;
                        _latestObservedBrowserUrl = activePath;
                        _pendingSuppressionCount++;
                        _transport.Go(-delta);
                    }
                    else
                    {
                        ReplaceOnTransport(activePath, branchIndex);
                    }

                    break;
                }
        }

        if (_options.SyncBeforeUnload)
        {
            SyncBeforeUnload();
        }
    }

    private void PushToTransport(string url, int branchIndex)
    {
        _transport.PushState(url);
        int historyIndex = _transport.CurrentIndex;

        int nextCount = _journalCursor + 1;
        if (nextCount >= MaxJournalEntries)
        {
            Array.Copy(_historyJournal, 1, _historyJournal, 0, MaxJournalEntries - 1);
            nextCount = MaxJournalEntries - 1;
            _sessionOriginIndex = Math.Max(_sessionOriginIndex, _historyJournal[0].HistoryIndex);
        }

        _historyJournal[nextCount] = new JournalEntry
        {
            Path = url,
            BranchIndex = branchIndex,
            HistoryIndex = historyIndex,
        };
        _journalCursor = nextCount;
        _journalCount = nextCount + 1;
        _lastSyncedUrl = url;
        _lastCommittedHistoryIndex = historyIndex;
        _latestObservedBrowserIndex = historyIndex;
        _latestObservedBrowserUrl = url;
    }

    private void ReplaceOnTransport(string url, int branchIndex)
    {
        if (!NavLinkPathMatcher.IsSameNormalizedPath(_lastSyncedUrl.AsSpan(), url.AsSpan()))
        {
            _transport.ReplaceState(url);
        }

        int historyIndex = _transport.CurrentIndex;
        if (_journalCursor < 0)
        {
            _journalCursor = 0;
            _journalCount = 1;
        }

        _historyJournal[_journalCursor] = new JournalEntry
        {
            Path = url,
            BranchIndex = branchIndex,
            HistoryIndex = historyIndex,
        };
        _lastSyncedUrl = url;
        _lastCommittedHistoryIndex = historyIndex;
        _latestObservedBrowserIndex = historyIndex;
        _latestObservedBrowserUrl = url;
    }

    private bool CanSafelyHistoryGoBack(
        int delta,
        string expectedPath,
        int expectedBranch,
        out int targetJournalIndex,
        out int targetHistoryIndex)
    {
        targetJournalIndex = -1;
        targetHistoryIndex = 0;
        if (delta <= 0 || _journalCursor < delta)
        {
            return false;
        }

        int candidateIdx = _journalCursor - delta;
        ref readonly JournalEntry candidate = ref _historyJournal[candidateIdx];
        if (candidate.BranchIndex != expectedBranch ||
            candidate.HistoryIndex < _sessionOriginIndex ||
            candidate.HistoryIndex != _lastCommittedHistoryIndex - delta ||
            !NavLinkPathMatcher.IsSameNormalizedPath(candidate.Path.AsSpan(), expectedPath.AsSpan()))
        {
            return false;
        }

        // Verify all intermediate entries in the journal are contiguous in history indices.
        for (int i = candidateIdx + 1; i <= _journalCursor; i++)
        {
            if (_historyJournal[i].HistoryIndex != _historyJournal[i - 1].HistoryIndex + 1)
            {
                return false;
            }
        }

        targetJournalIndex = candidateIdx;
        targetHistoryIndex = candidate.HistoryIndex;
        return true;
    }

    private void SyncObservedVersions()
    {
        if (_shell is not null)
        {
            _lastObservedBranchSelectionVersion = _shell.BranchSelectionVersion;
            for (int i = 0; i < _lastObservedBranchMutationVersions!.Length; i++)
            {
                _lastObservedBranchMutationVersions[i] = _shell.GetBranchController(i).LastMutationVersion;
            }
        }
        else if (_controller is not null)
        {
            _lastObservedMutationVersion = _controller.LastMutationVersion;
        }
    }
}
