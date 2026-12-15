namespace Ravia.Navigation;

public sealed partial class NavigationHistorySynchronizer
{
    /// <summary>
    /// Synchronously or asynchronously processes an incoming history traversal (<c>popstate</c>).
    /// Clean fast paths (same-path, active stack ancestor pops, and journal/branch-top hits, including
    /// <c>#fragment</c> URLs) complete synchronously with <c>0 B</c> GC.
    /// </summary>
    /// <param name="targetUrl">Target URL reported by the history transport.</param>
    /// <param name="targetIndex">Monotonic history index reported by the history transport.</param>
    /// <param name="cancellationToken">Optional cancellation token for asynchronous leave guards.</param>
    /// <returns><c>true</c> if navigation state changed; <c>false</c> if suppressed, no-op, unmatched, or vetoed.</returns>
    public ValueTask<bool> HandlePopStateAsync(
        string targetUrl,
        int targetIndex,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return ValueTask.FromResult(false);
        }

        if (_pendingSuppressionCount > 0)
        {
            _pendingSuppressionCount--;
            return ValueTask.FromResult(false);
        }

        _latestObservedBrowserIndex = targetIndex;
        _latestObservedBrowserUrl = targetUrl;

        if (_popStateGuardPending)
        {
            return ValueTask.FromResult(false);
        }

        ReadOnlySpan<char> cleanSpan = RouteTarget.StripFragmentSpan(
            targetUrl is null ? ReadOnlySpan<char>.Empty : targetUrl.AsSpan()).Trim();
        if (cleanSpan.IsEmpty)
        {
            return ValueTask.FromResult(false);
        }

        NavigationController active = ActiveController;
        int activeBranch = ActiveBranchIndex;

        // Fast path (a): already on the same normalized route (0 B GC).
        if (NavLinkPathMatcher.IsSameNormalizedPath(active.CurrentPath.AsSpan(), cleanSpan))
        {
            _lastCommittedHistoryIndex = targetIndex;
            int exactIdx = FindExactJournalIndex(targetIndex, cleanSpan);
            if (exactIdx >= 0)
            {
                _journalCursor = exactIdx;
            }

            return ValueTask.FromResult(false);
        }

        ResolvedPopStatePlan plan = ResolvePopStatePlan(targetUrl!, cleanSpan, targetIndex, active, activeBranch);
        if (plan.Action == PopStateActionKind.None)
        {
            return ValueTask.FromResult(false);
        }

        int activeLowestGuardIndex = GetActiveGuardLowestIndex(plan, active);
        bool activeClean = active.CanDeactivateRangeNow(activeLowestGuardIndex);
        int targetLowestGuardIndex = GetTargetGuardLowestIndex(plan, activeBranch);
        bool targetClean = targetLowestGuardIndex < 0 ||
            _shell is null ||
            _shell.GetBranchController(plan.TargetBranch).CanDeactivateRangeNow(targetLowestGuardIndex);

        if (activeClean && targetClean)
        {
            CommitPopStatePlan(plan, targetUrl!, targetIndex);
            return ValueTask.FromResult(true);
        }

        NavigationLeaveReason reason = targetIndex <= _lastCommittedHistoryIndex
            ? NavigationLeaveReason.Back
            : NavigationLeaveReason.External;
        return AwaitPopStateGuardAsync(plan, targetUrl!, targetIndex, active, activeBranch, reason, cancellationToken);
    }

    private ResolvedPopStatePlan ResolvePopStatePlan(
        string rawTargetUrl,
        ReadOnlySpan<char> cleanSpan,
        int targetIndex,
        NavigationController active,
        int activeBranch)
    {
        bool isBack = targetIndex <= _lastCommittedHistoryIndex;
        int exactJournalIdx = FindExactJournalIndex(targetIndex, cleanSpan);
        bool exactPointsToOtherBranch = _shell is not null &&
            exactJournalIdx >= 0 &&
            _historyJournal[exactJournalIdx].BranchIndex >= 0 &&
            _historyJournal[exactJournalIdx].BranchIndex != activeBranch;

        // Fast path (b): ancestor entry on the active stack when traversing Back (1..N steps, 0 B GC).
        if (isBack && !exactPointsToOtherBranch)
        {
            int activeAncestorIdx = FindAncestorStackIndex(active, cleanSpan);
            if (activeAncestorIdx >= 0)
            {
                return new ResolvedPopStatePlan
                {
                    Action = PopStateActionKind.PopActive,
                    TargetBranch = activeBranch,
                    PopCount = active.Depth - 1 - activeAncestorIdx,
                    MatchedJournalIndex = exactJournalIdx,
                };
            }
        }

        // Fast path (c): in-session journal hit (0 B GC, skips RouteRegistry.CanMatch).
        // MatchedJournalIndex is only populated on an exact HistoryIndex match so mismatched
        // external indices never truncate valid in-session journal entries.
        int hintJournalIdx = exactJournalIdx >= 0 ? exactJournalIdx : FindPathOnlyJournalIndex(cleanSpan);
        if (hintJournalIdx >= 0)
        {
            ref readonly JournalEntry entry = ref _historyJournal[hintJournalIdx];
            if (_shell is not null && entry.BranchIndex >= 0 && entry.BranchIndex < _shell.BranchCount)
            {
                NavigationController targetCtrl = _shell.GetBranchController(entry.BranchIndex);
                if (entry.BranchIndex != activeBranch)
                {
                    if (_options.PreserveBranchStackOnPopState &&
                        NavLinkPathMatcher.IsSameNormalizedPath(targetCtrl.CurrentPath.AsSpan(), cleanSpan))
                    {
                        return new ResolvedPopStatePlan
                        {
                            Action = PopStateActionKind.SelectBranch,
                            TargetBranch = entry.BranchIndex,
                            MatchedJournalIndex = exactJournalIdx,
                        };
                    }

                    if (isBack)
                    {
                        int targetAncestorIdx = FindAncestorStackIndex(targetCtrl, cleanSpan);
                        if (targetAncestorIdx >= 0)
                        {
                            return new ResolvedPopStatePlan
                            {
                                Action = PopStateActionKind.SelectBranchAndPop,
                                TargetBranch = entry.BranchIndex,
                                PopCount = targetCtrl.Depth - 1 - targetAncestorIdx,
                                MatchedJournalIndex = exactJournalIdx,
                            };
                        }
                    }

                    return new ResolvedPopStatePlan
                    {
                        Action = PopStateActionKind.ReplaceOrDeepLink,
                        TargetBranch = entry.BranchIndex,
                        MatchedJournalIndex = exactJournalIdx,
                        NeedsTargetResetGuard = true,
                        CleanUrlOverride = entry.Path,
                    };
                }

                return new ResolvedPopStatePlan
                {
                    Action = PopStateActionKind.ReplaceOrDeepLink,
                    TargetBranch = activeBranch,
                    MatchedJournalIndex = exactJournalIdx,
                    CleanUrlOverride = entry.Path,
                };
            }

            return new ResolvedPopStatePlan
            {
                Action = PopStateActionKind.ReplaceOrDeepLink,
                TargetBranch = -1,
                MatchedJournalIndex = exactJournalIdx,
                CleanUrlOverride = entry.Path,
            };
        }

        // Fast path (c2): inactive shell branch top already matches cleanSpan (0 B GC).
        if (_shell is not null && _options.PreserveBranchStackOnPopState)
        {
            for (int b = 0; b < _shell.BranchCount; b++)
            {
                if (b != activeBranch &&
                    NavLinkPathMatcher.IsSameNormalizedPath(_shell.GetBranchController(b).CurrentPath.AsSpan(), cleanSpan))
                {
                    return new ResolvedPopStatePlan
                    {
                        Action = PopStateActionKind.SelectBranch,
                        TargetBranch = b,
                        MatchedJournalIndex = exactJournalIdx,
                    };
                }
            }
        }

        // Fallback (Step 5): non-journal URL validated via RouteRegistry.
        string cleanUrl = RouteTarget.StripFragment(rawTargetUrl);
        RouteRegistry registry = Registry;
        if (!registry.CanMatch(cleanUrl))
        {
            return default;
        }

        int resolvedBranch = activeBranch;
        bool needsTargetResetGuard = false;
        if (_shell is not null && registry.TryMatch(cleanUrl, out _, out RouteParams parameters, out RouteOptions routeOptions))
        {
            int branchIdx = _shell.FindBranchIndex(routeOptions.BranchId);
            if (branchIdx >= 0)
            {
                resolvedBranch = branchIdx;
            }

            if (resolvedBranch != activeBranch)
            {
                NavigationController targetCtrl = _shell.GetBranchController(resolvedBranch);
                string? resolvedParent = RouteRegistry.ResolveParentPath(routeOptions.ParentPath, parameters);
                bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
                    string.Equals(targetCtrl.CurrentPath, resolvedParent, StringComparison.Ordinal);
                needsTargetResetGuard = !pushOnParent;
            }
        }

        return new ResolvedPopStatePlan
        {
            Action = PopStateActionKind.ReplaceOrDeepLink,
            TargetBranch = resolvedBranch,
            MatchedJournalIndex = -1,
            NeedsTargetResetGuard = needsTargetResetGuard,
            CleanUrlOverride = cleanUrl,
        };
    }

    private static int FindAncestorStackIndex(NavigationController controller, ReadOnlySpan<char> cleanSpan)
    {
        IReadOnlyList<NavStackEntry> entries = controller.Entries;
        for (int i = entries.Count - 2; i >= 0; i--)
        {
            if (NavLinkPathMatcher.IsSameNormalizedPath(entries[i].Path.AsSpan(), cleanSpan))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindExactJournalIndex(int targetIndex, ReadOnlySpan<char> cleanSpan)
    {
        for (int i = _journalCount - 1; i >= 0; i--)
        {
            if (_historyJournal[i].HistoryIndex == targetIndex &&
                NavLinkPathMatcher.IsSameNormalizedPath(_historyJournal[i].Path.AsSpan(), cleanSpan))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindPathOnlyJournalIndex(ReadOnlySpan<char> cleanSpan)
    {
        for (int i = _journalCount - 1; i >= 0; i--)
        {
            if (NavLinkPathMatcher.IsSameNormalizedPath(_historyJournal[i].Path.AsSpan(), cleanSpan))
            {
                return i;
            }
        }

        return -1;
    }

    private static int GetActiveGuardLowestIndex(ResolvedPopStatePlan plan, NavigationController active)
    {
        if (active.Depth == 0)
        {
            return 0;
        }

        if (plan.Action == PopStateActionKind.PopActive)
        {
            int count = plan.PopCount > 0 ? plan.PopCount : 1;
            return Math.Max(1, active.Depth - count);
        }

        return active.Depth - 1;
    }

    private int GetTargetGuardLowestIndex(ResolvedPopStatePlan plan, int activeBranch)
    {
        if (_shell is null || plan.TargetBranch < 0 || plan.TargetBranch == activeBranch)
        {
            return -1;
        }

        if (plan.NeedsTargetResetGuard)
        {
            return 0;
        }

        if (plan.Action == PopStateActionKind.SelectBranchAndPop)
        {
            NavigationController targetCtrl = _shell.GetBranchController(plan.TargetBranch);
            int count = plan.PopCount > 0 ? plan.PopCount : 1;
            return Math.Max(1, targetCtrl.Depth - count);
        }

        return -1;
    }

    private void CommitPopStatePlan(ResolvedPopStatePlan plan, string rawTargetUrl, int committedIndex)
    {
        bool isForward = committedIndex > _lastCommittedHistoryIndex;
        _suppressOutgoingSync = true;
        try
        {
            switch (plan.Action)
            {
                case PopStateActionKind.PopActive:
                    PopEntries(ActiveController, plan.PopCount > 0 ? plan.PopCount : 1);
                    break;

                case PopStateActionKind.SelectBranch:
                    _ = _shell!.SelectBranchUnguarded(plan.TargetBranch);
                    break;

                case PopStateActionKind.SelectBranchAndPop:
                    if (_shell!.SelectBranchUnguarded(plan.TargetBranch))
                    {
                        PopEntries(_shell.ActiveController, plan.PopCount > 0 ? plan.PopCount : 1);
                    }

                    break;

                case PopStateActionKind.ReplaceOrDeepLink:
                    {
                        string cleanUrl = plan.CleanUrlOverride ?? RouteTarget.StripFragment(rawTargetUrl);
                        if (_shell is not null)
                        {
                            if (plan.TargetBranch >= 0 && plan.TargetBranch != _shell.SelectedBranchIndex)
                            {
                                _ = _shell.CommitDeepLinkUnguarded(cleanUrl, NavTransitionKind.Auto);
                            }
                            else if (isForward)
                            {
                                _shell.ActiveController.Push(cleanUrl);
                            }
                            else
                            {
                                _shell.ActiveController.Replace(cleanUrl);
                            }
                        }
                        else if (_controller is not null)
                        {
                            if (isForward)
                            {
                                _controller.Push(cleanUrl);
                            }
                            else
                            {
                                _controller.Replace(cleanUrl);
                            }
                        }

                        break;
                    }
            }

            SyncObservedVersions();
            string activePath = ActiveController.CurrentPath;
            _lastSyncedUrl = activePath;
            _lastCommittedHistoryIndex = committedIndex;
            if (plan.MatchedJournalIndex >= 0)
            {
                _journalCursor = plan.MatchedJournalIndex;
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
    }

    private static void PopEntries(NavigationController controller, int popCount)
    {
        if (popCount <= 0 || controller.Depth <= 1)
        {
            return;
        }

        if (popCount >= controller.Depth - 1)
        {
            controller.PopToRoot();
            return;
        }

        for (int i = 0; i < popCount && controller.CanPop; i++)
        {
            _ = controller.Pop();
        }
    }

    private async ValueTask<bool> AwaitPopStateGuardAsync(
        ResolvedPopStatePlan initialPlan,
        string initialTargetUrl,
        int initialTargetIndex,
        NavigationController active,
        int activeBranch,
        NavigationLeaveReason reason,
        CancellationToken cancellationToken)
    {
        int expectedBranch = activeBranch;
        uint expectedActiveStackVersion = active.StackVersion;
        uint expectedBranchSelectionVersion = _shell is not null ? _shell.BranchSelectionVersion : 0u;

        _popStateGuardPending = true;
        CancellationTokenSource? linkedCts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token)
            : null;
        CancellationToken effectiveToken = linkedCts is not null ? linkedCts.Token : _disposeCts.Token;

        try
        {
            int approvedActiveLowestIndex = active.Depth;
            int initialActiveLowest = GetActiveGuardLowestIndex(initialPlan, active);
            bool allow = await active.CanDeactivateRangeAsync(initialActiveLowest, reason, effectiveToken).ConfigureAwait(true);
            if (_disposed || IsNavigationStateStale(expectedBranch, active, expectedActiveStackVersion, expectedBranchSelectionVersion))
            {
                return false;
            }

            if (!allow)
            {
                RollbackVetoedPopState(active);
                return false;
            }

            approvedActiveLowestIndex = initialActiveLowest;

            int approvedTargetBranch = -1;
            int approvedTargetLowestIndex = int.MaxValue;
            int initialTargetLowest = GetTargetGuardLowestIndex(initialPlan, activeBranch);
            if (initialTargetLowest >= 0 && _shell is not null)
            {
                NavigationController targetCtrl = _shell.GetBranchController(initialPlan.TargetBranch);
                uint expectedTargetVersion = targetCtrl.StackVersion;
                NavigationLeaveReason targetReason = initialPlan.NeedsTargetResetGuard ? NavigationLeaveReason.External : reason;
                allow = await targetCtrl.CanDeactivateRangeAsync(initialTargetLowest, targetReason, effectiveToken).ConfigureAwait(true);
                if (_disposed ||
                    IsNavigationStateStale(expectedBranch, active, expectedActiveStackVersion, expectedBranchSelectionVersion) ||
                    targetCtrl.StackVersion != expectedTargetVersion)
                {
                    return false;
                }

                if (!allow)
                {
                    RollbackVetoedPopState(active);
                    return false;
                }

                approvedTargetBranch = initialPlan.TargetBranch;
                approvedTargetLowestIndex = initialTargetLowest;
            }

            int resolvedIndex = initialTargetIndex;
            string resolvedUrl = initialTargetUrl;
            ResolvedPopStatePlan resolvedPlan = initialPlan;

            // Reconcile any Back/Forward burst that landed while leave-guard confirmation was pending.
            while (true)
            {
                int latestIndex = _latestObservedBrowserIndex;
                string latestUrl = _latestObservedBrowserUrl ?? initialTargetUrl;
                if (latestIndex == resolvedIndex && string.Equals(latestUrl, resolvedUrl, StringComparison.Ordinal))
                {
                    break;
                }

                ReadOnlySpan<char> latestCleanSpan = RouteTarget.StripFragmentSpan(latestUrl.AsSpan()).Trim();
                if (latestCleanSpan.IsEmpty)
                {
                    return false;
                }

                // Back -> Forward returning to the active route: preserve live component state without Replace.
                if (NavLinkPathMatcher.IsSameNormalizedPath(active.CurrentPath.AsSpan(), latestCleanSpan))
                {
                    _lastCommittedHistoryIndex = latestIndex;
                    int exactIdx = FindExactJournalIndex(latestIndex, latestCleanSpan);
                    if (exactIdx >= 0)
                    {
                        _journalCursor = exactIdx;
                    }

                    return false;
                }

                ResolvedPopStatePlan updated = ResolvePopStatePlan(latestUrl, latestCleanSpan, latestIndex, active, activeBranch);
                if (updated.Action == PopStateActionKind.None)
                {
                    return false;
                }

                NavigationLeaveReason latestReason = latestIndex <= _lastCommittedHistoryIndex
                    ? NavigationLeaveReason.Back
                    : NavigationLeaveReason.External;

                int neededActiveLowest = GetActiveGuardLowestIndex(updated, active);
                if (neededActiveLowest < approvedActiveLowestIndex)
                {
                    bool extraAllow = await active
                        .CanDeactivateSliceAsync(neededActiveLowest, approvedActiveLowestIndex - 1, latestReason, effectiveToken)
                        .ConfigureAwait(true);
                    if (_disposed || IsNavigationStateStale(expectedBranch, active, expectedActiveStackVersion, expectedBranchSelectionVersion))
                    {
                        return false;
                    }

                    if (!extraAllow)
                    {
                        RollbackVetoedPopState(active);
                        return false;
                    }

                    approvedActiveLowestIndex = neededActiveLowest;
                }

                int neededTargetLowest = GetTargetGuardLowestIndex(updated, activeBranch);
                if (neededTargetLowest >= 0 && _shell is not null)
                {
                    NavigationController targetCtrl = _shell.GetBranchController(updated.TargetBranch);
                    int sliceHighest = updated.TargetBranch == approvedTargetBranch
                        ? approvedTargetLowestIndex - 1
                        : targetCtrl.Depth - 1;
                    if (neededTargetLowest <= sliceHighest)
                    {
                        uint expectedTargetVersion = targetCtrl.StackVersion;
                        NavigationLeaveReason targetReason = updated.NeedsTargetResetGuard
                            ? NavigationLeaveReason.External
                            : latestReason;
                        bool targetAllow = await targetCtrl
                            .CanDeactivateSliceAsync(neededTargetLowest, sliceHighest, targetReason, effectiveToken)
                            .ConfigureAwait(true);
                        if (_disposed ||
                            IsNavigationStateStale(expectedBranch, active, expectedActiveStackVersion, expectedBranchSelectionVersion) ||
                            targetCtrl.StackVersion != expectedTargetVersion)
                        {
                            return false;
                        }

                        if (!targetAllow)
                        {
                            RollbackVetoedPopState(active);
                            return false;
                        }

                        if (updated.TargetBranch != approvedTargetBranch || neededTargetLowest < approvedTargetLowestIndex)
                        {
                            approvedTargetBranch = updated.TargetBranch;
                            approvedTargetLowestIndex = neededTargetLowest;
                        }
                    }
                }

                resolvedIndex = latestIndex;
                resolvedUrl = latestUrl;
                resolvedPlan = updated;
            }

            CommitPopStatePlan(resolvedPlan, resolvedUrl, resolvedIndex);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _popStateGuardPending = false;
            linkedCts?.Dispose();
        }
    }

    private bool IsNavigationStateStale(
        int expectedBranch,
        NavigationController expectedActive,
        uint expectedActiveStackVersion,
        uint expectedBranchSelectionVersion)
    {
        if (expectedActive.StackVersion != expectedActiveStackVersion)
        {
            return true;
        }

        if (_shell is not null)
        {
            return _shell.SelectedBranchIndex != expectedBranch ||
                   _shell.BranchSelectionVersion != expectedBranchSelectionVersion;
        }

        return false;
    }

    private void RollbackVetoedPopState(NavigationController active)
    {
        int delta = _lastCommittedHistoryIndex - _latestObservedBrowserIndex;
        string currentPath = active.CurrentPath;
        if (delta != 0)
        {
            _pendingSuppressionCount++;
            _latestObservedBrowserIndex = _lastCommittedHistoryIndex;
            _latestObservedBrowserUrl = currentPath;
            _transport.Go(delta);
        }
        else if (!string.IsNullOrEmpty(currentPath) &&
                 (_latestObservedBrowserUrl is null ||
                  !NavLinkPathMatcher.IsSameNormalizedPath(
                      currentPath.AsSpan(),
                      RouteTarget.StripFragmentSpan(_latestObservedBrowserUrl.AsSpan()).Trim())))
        {
            _transport.ReplaceState(currentPath);
        }
    }

    private void OnTransportPopState(string targetUrl, int targetIndex)
    {
        ValueTask<bool> task = HandlePopStateAsync(targetUrl, targetIndex);
        if (!task.IsCompleted)
        {
            _ = ObservePopStateAsync(task);
        }
    }

    private static async Task ObservePopStateAsync(ValueTask<bool> task)
    {
        try
        {
            _ = await task.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Disposed while awaiting leave guard.
        }
    }
}
