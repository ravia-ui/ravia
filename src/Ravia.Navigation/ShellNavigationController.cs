namespace Ravia.Navigation;

/// <summary>
/// Declarative branch definition for a shell-preserving tab inside <see cref="ShellNavigationController"/>.
/// </summary>
/// <param name="Id">Unique branch identifier matched against <see cref="RouteOptions.BranchId"/>.</param>
/// <param name="InitialPath">Initial root route path pushed onto this branch's navigation stack.</param>
public readonly record struct ShellBranch(string Id, string InitialPath);

/// <summary>
/// Observable, NativeAOT-safe multi-branch navigation coordinator keeping an adaptive shell mounted while
/// preserving each branch's nested drill-in <see cref="NavigationController"/> stack, enforcing
/// <see cref="ICanDeactivate"/> leave guards on branch switches and deep links, and routing deep links to
/// their owning branch with <see cref="RouteOptions.ParentPath"/> fallback.
/// </summary>
public sealed partial class ShellNavigationController : RaviaObservable, IDisposable
{
    private readonly RouteRegistry _registry;
    private readonly ShellBranch[] _branches;
    private readonly NavigationController[] _controllers;
    private int _selectedBranchIndex;
    private uint _branchSelectionVersion;
    private bool _lastBranchSelectionWasRestore;
    private bool _transitionPending;
    private bool _disposed;

    /// <summary>Creates a <see cref="ShellNavigationController"/> owning one <see cref="NavigationController"/> per branch.</summary>
    public ShellNavigationController(
        RouteRegistry registry,
        IReadOnlyList<ShellBranch> branches,
        int initialBranchIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(branches);
        if (branches.Count == 0)
        {
            throw new ArgumentException("ShellNavigationController requires at least one branch.", nameof(branches));
        }

        _registry = registry;
        _branches = new ShellBranch[branches.Count];
        _controllers = new NavigationController[branches.Count];

        for (int i = 0; i < branches.Count; i++)
        {
            ShellBranch branch = branches[i];
            if (string.IsNullOrWhiteSpace(branch.Id))
            {
                throw new ArgumentException($"Shell branch at index {i} must have a non-empty Id.", nameof(branches));
            }

            string trimmedId = branch.Id.Trim();
            for (int j = 0; j < i; j++)
            {
                if (string.Equals(_branches[j].Id, trimmedId, StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Duplicate shell branch Id '{trimmedId}'.", nameof(branches));
                }
            }

            _branches[i] = new ShellBranch(trimmedId, branch.InitialPath);
        }

        for (int i = 0; i < _branches.Length; i++)
        {
            try
            {
                _controllers[i] = new NavigationController(registry, _branches[i].InitialPath);
            }
            catch
            {
                for (int j = 0; j < i; j++)
                {
                    _controllers[j].Dispose();
                }

                throw;
            }
        }

        _selectedBranchIndex = Math.Clamp(initialBranchIndex, 0, _branches.Length - 1);
    }

    /// <summary>Shared route registry across all shell branches.</summary>
    public RouteRegistry Registry => _registry;

    /// <summary>Total number of registered shell branches.</summary>
    public int BranchCount => _branches.Length;

    /// <summary>Zero-based index of the currently active shell branch.</summary>
    public int SelectedBranchIndex => _selectedBranchIndex;

    /// <summary>Descriptor of the currently active shell branch.</summary>
    public ShellBranch ActiveBranch => _branches[_selectedBranchIndex];

    /// <summary>Active branch's <see cref="NavigationController"/>.</summary>
    public NavigationController ActiveController => _controllers[_selectedBranchIndex];

    /// <summary>True while an asynchronous branch switch or deep-link leave-guard prompt is in flight.</summary>
    public bool IsTransitionPending => _transitionPending || ActiveController.IsLeaveGuardPending;

    /// <summary>
    /// Synchronous, 0 B GC dirty-state query returning <c>true</c> when any route across any branch
    /// currently has a dirty <see cref="ICanDeactivate"/> leave guard.
    /// </summary>
    public bool HasAnyDirtyGuard
    {
        get
        {
            for (int i = 0; i < _controllers.Length; i++)
            {
                if (_controllers[i].HasAnyDirtyGuard)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal uint BranchSelectionVersion => _branchSelectionVersion;

    internal bool LastBranchSelectionWasRestore => _lastBranchSelectionWasRestore;

    internal bool SelectBranchUnguarded(int branchIndex)
    {
        if (_disposed || (uint)branchIndex >= (uint)_branches.Length)
        {
            return false;
        }

        if (branchIndex == _selectedBranchIndex)
        {
            return true;
        }

        _selectedBranchIndex = branchIndex;
        _lastBranchSelectionWasRestore = false;
        _branchSelectionVersion++;
        NotifyChanged();
        return true;
    }

    internal bool CommitDeepLinkUnguarded(string cleanPath, NavTransitionKind transition = NavTransitionKind.Auto)
    {
        if (_disposed || string.IsNullOrWhiteSpace(cleanPath))
        {
            return false;
        }

        if (!_registry.TryMatch(cleanPath, out _, out RouteParams parameters, out RouteOptions options))
        {
            return false;
        }

        int targetIndex = FindBranchIndex(options.BranchId);
        if (targetIndex < 0)
        {
            targetIndex = _selectedBranchIndex;
        }

        NavigationController targetController = _controllers[targetIndex];
        string? resolvedParent = RouteRegistry.ResolveParentPath(options.ParentPath, parameters);
        bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
            string.Equals(targetController.CurrentPath, resolvedParent, StringComparison.Ordinal);

        CommitDeepLink(targetIndex, cleanPath, transition, pushOnParent);
        return true;
    }

    /// <summary>Gets the branch descriptor at <paramref name="index"/>.</summary>
    public ShellBranch GetBranch(int index) => _branches[index];

    /// <summary>Gets the <see cref="NavigationController"/> owned by branch <paramref name="index"/>.</summary>
    public NavigationController GetBranchController(int index) => _controllers[index];

    /// <summary>Finds the branch index matching <paramref name="branchId"/>, or <c>-1</c> if not found.</summary>
    public int FindBranchIndex(string? branchId)
    {
        if (string.IsNullOrWhiteSpace(branchId))
        {
            return -1;
        }

        for (int i = 0; i < _branches.Length; i++)
        {
            if (string.Equals(_branches[i].Id, branchId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Synchronous, 0 B GC check returning <c>true</c> when selecting <paramref name="branchIndex"/> can complete
    /// immediately without awaiting any dirty <see cref="ICanDeactivate"/> leave guard.
    /// </summary>
    public bool CanSelectBranchNow(int branchIndex, bool popToRootIfSelected = false)
    {
        if (_disposed || (uint)branchIndex >= (uint)_branches.Length || IsTransitionPending)
        {
            return false;
        }

        if (branchIndex == _selectedBranchIndex)
        {
            return !popToRootIfSelected ||
                !ActiveController.CanPop ||
                ActiveController.CanDeactivateRangeNow(lowestIndex: 1);
        }

        return ActiveController.CanDeactivateNow;
    }

    /// <summary>
    /// Synchronous, 0 B GC branch switch fast path used when <see cref="CanSelectBranchNow"/> is <c>true</c>.
    /// Returns <c>false</c> without mutating state when a dirty guard requires <see cref="TrySelectBranchAsync"/>.
    /// </summary>
    public bool TrySelectBranchSync(int branchIndex, bool popToRootIfSelected = false)
    {
        if (!CanSelectBranchNow(branchIndex, popToRootIfSelected))
        {
            return false;
        }

        if (branchIndex == _selectedBranchIndex)
        {
            if (popToRootIfSelected && ActiveController.CanPop)
            {
                ActiveController.PopToRoot();
            }

            return true;
        }

        _selectedBranchIndex = branchIndex;
        _lastBranchSelectionWasRestore = false;
        _branchSelectionVersion++;
        NotifyChanged();
        return true;
    }

    /// <summary>
    /// Selects branch <paramref name="branchIndex"/> after evaluating any dirty <see cref="ICanDeactivate"/>
    /// leave guards (<see cref="NavigationLeaveReason.SwitchBranch"/> or <see cref="NavigationLeaveReason.PopToRoot"/>).
    /// </summary>
    public ValueTask<bool> TrySelectBranchAsync(
        int branchIndex,
        bool popToRootIfSelected = false,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || (uint)branchIndex >= (uint)_branches.Length || IsTransitionPending)
        {
            return ValueTask.FromResult(false);
        }

        if (CanSelectBranchNow(branchIndex, popToRootIfSelected))
        {
            return ValueTask.FromResult(TrySelectBranchSync(branchIndex, popToRootIfSelected));
        }

        return TrySelectBranchCoreAsync(branchIndex, popToRootIfSelected, cancellationToken);
    }

    /// <summary>
    /// Routes a deep link <paramref name="path"/> to its owning branch (resolved via <see cref="RouteOptions.BranchId"/>,
    /// defaulting to the active branch), honoring <see cref="ICanDeactivate"/> leave guards on both the leaving branch
    /// and any replaced routes on the target branch. Pushes smoothly when the target branch is already on the route's
    /// resolved parent path; otherwise resets the target branch with <see cref="RouteOptions.ParentPath"/> fallback ready.
    /// </summary>
    public ValueTask<bool> NavigateDeepLinkAsync(
        string path,
        NavTransitionKind transition = NavTransitionKind.Auto,
        CancellationToken cancellationToken = default)
    {
        string cleanPath = RouteTarget.StripFragment(path);
        if (_disposed || string.IsNullOrWhiteSpace(cleanPath) || IsTransitionPending)
        {
            return ValueTask.FromResult(false);
        }

        if (!_registry.TryMatch(cleanPath, out _, out RouteParams parameters, out RouteOptions options))
        {
            return ValueTask.FromResult(false);
        }

        int targetIndex = FindBranchIndex(options.BranchId);
        if (targetIndex < 0)
        {
            targetIndex = _selectedBranchIndex;
        }

        NavigationController targetController = _controllers[targetIndex];
        string normalized = RouteRegistry.NormalizeFullPath(cleanPath);
        if (targetIndex == _selectedBranchIndex &&
            string.Equals(targetController.CurrentPath, normalized, StringComparison.Ordinal))
        {
            return ValueTask.FromResult(true);
        }

        string? resolvedParent = RouteRegistry.ResolveParentPath(options.ParentPath, parameters);
        if (targetController.IsLeaveGuardPending)
        {
            return ValueTask.FromResult(false);
        }

        bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
            string.Equals(targetController.CurrentPath, resolvedParent, StringComparison.Ordinal);

        bool activeClean = targetIndex == _selectedBranchIndex || ActiveController.CanDeactivateNow;
        bool targetClean = pushOnParent || targetController.CanDeactivateRangeNow(lowestIndex: 0);
        if (activeClean && targetClean)
        {
            CommitDeepLink(targetIndex, cleanPath, transition, pushOnParent);
            return ValueTask.FromResult(true);
        }

        return NavigateDeepLinkCoreAsync(targetIndex, cleanPath, resolvedParent, transition, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _controllers.Length; i++)
        {
            _controllers[i].Dispose();
        }
    }

    private async ValueTask<bool> TrySelectBranchCoreAsync(
        int branchIndex,
        bool popToRootIfSelected,
        CancellationToken ct)
    {
        _transitionPending = true;
        try
        {
            if (branchIndex == _selectedBranchIndex)
            {
                if (!popToRootIfSelected || !ActiveController.CanPop)
                {
                    return true;
                }

                return await ActiveController.TryPopToRootAsync(ct).ConfigureAwait(true);
            }

            int expectedBranch = _selectedBranchIndex;
            bool allow = await ActiveController.CanDeactivateActiveAsync(NavigationLeaveReason.SwitchBranch, ct).ConfigureAwait(true);
            if (!allow || _disposed || _selectedBranchIndex != expectedBranch)
            {
                return false;
            }

            _selectedBranchIndex = branchIndex;
            _lastBranchSelectionWasRestore = false;
            _branchSelectionVersion++;
            NotifyChanged();
            return true;
        }
        finally
        {
            _transitionPending = false;
        }
    }

    private async ValueTask<bool> NavigateDeepLinkCoreAsync(
        int targetIndex,
        string path,
        string? resolvedParent,
        NavTransitionKind transition,
        CancellationToken ct)
    {
        _transitionPending = true;
        try
        {
            int expectedBranch = _selectedBranchIndex;
            NavigationController activeController = _controllers[expectedBranch];
            if (targetIndex != _selectedBranchIndex)
            {
                bool allowLeaveActive = await activeController
                    .CanDeactivateActiveAsync(NavigationLeaveReason.External, ct)
                    .ConfigureAwait(true);
                if (!allowLeaveActive || _disposed || _selectedBranchIndex != expectedBranch)
                {
                    return false;
                }
            }

            uint expectedActiveVersion = activeController.StackVersion;
            NavigationController targetController = _controllers[targetIndex];
            bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
                string.Equals(targetController.CurrentPath, resolvedParent, StringComparison.Ordinal);
            if (!pushOnParent)
            {
                bool allowResetTarget = await targetController
                    .CanDeactivateRangeAsync(lowestIndex: 0, NavigationLeaveReason.External, ct)
                    .ConfigureAwait(true);
                if (!allowResetTarget ||
                    _disposed ||
                    _selectedBranchIndex != expectedBranch ||
                    (targetIndex != expectedBranch && activeController.StackVersion != expectedActiveVersion))
                {
                    return false;
                }

                // Re-check pushOnParent in case targetController settled onto resolvedParent during await.
                pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
                    string.Equals(targetController.CurrentPath, resolvedParent, StringComparison.Ordinal);
            }

            CommitDeepLink(targetIndex, path, transition, pushOnParent);
            return true;
        }
        finally
        {
            _transitionPending = false;
        }
    }

    private void CommitDeepLink(int targetIndex, string path, NavTransitionKind transition, bool pushOnParent)
    {
        bool branchChanged = _selectedBranchIndex != targetIndex;
        _selectedBranchIndex = targetIndex;
        if (branchChanged)
        {
            _lastBranchSelectionWasRestore = false;
            _branchSelectionVersion++;
        }

        NavigationController target = _controllers[targetIndex];
        if (pushOnParent)
        {
            target.Push(path, transition);
        }
        else
        {
            target.ResetTo(path, transition);
        }

        if (branchChanged)
        {
            NotifyChanged();
        }
    }
}
