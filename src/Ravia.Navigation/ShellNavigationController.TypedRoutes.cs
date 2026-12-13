namespace Ravia.Navigation;

public sealed partial class ShellNavigationController
{
    /// <summary>Pushes <paramref name="target"/> onto the currently active branch's <see cref="NavigationController"/>.</summary>
    public void Push(RouteTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ActiveController.Push(target);
    }

    /// <summary>Replaces the active branch's top route immediately (unguarded) with <paramref name="target"/>.</summary>
    public void Replace(RouteTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ActiveController.Replace(target);
    }

    /// <summary>
    /// Navigates to <paramref name="target"/> across shell branches when its <see cref="RouteOptions.BranchId"/>
    /// targets another branch, or pushes/replaces within the active branch when targeting the active branch.
    /// </summary>
    public ValueTask<bool> TryNavigateAsync(
        RouteTarget target,
        bool preserveBranchStack = false,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || target.IsEmpty || IsTransitionPending)
        {
            return ValueTask.FromResult(false);
        }

        if (!_registry.TryMatch(target.Path, out _, out _, out RouteOptions options))
        {
            return ValueTask.FromResult(false);
        }

        int targetBranchIdx = FindBranchIndex(options.BranchId);
        if (targetBranchIdx >= 0 && targetBranchIdx != _selectedBranchIndex)
        {
            if (preserveBranchStack &&
                NavLinkPathMatcher.IsSameNormalizedPath(
                    _branches[targetBranchIdx].InitialPath.AsSpan(),
                    target.Path.AsSpan()))
            {
                return TrySelectBranchAsync(targetBranchIdx, popToRootIfSelected: false, cancellationToken);
            }

            return NavigateDeepLinkAsync(target.Path, target.Transition, cancellationToken);
        }

        return ActiveController.TryNavigateAsync(target, cancellationToken);
    }

    /// <summary>Routes a deep link <paramref name="target"/> to its owning shell branch.</summary>
    public ValueTask<bool> NavigateDeepLinkAsync(
        RouteTarget target,
        CancellationToken cancellationToken = default) =>
        NavigateDeepLinkAsync(target.Path, target.Transition, cancellationToken);

    /// <summary>
    /// Validates and normalizes an external <paramref name="uri"/> via <see cref="DeepLinkRouteResolver"/>
    /// before routing it to its owning shell branch.
    /// </summary>
    public ValueTask<bool> NavigateDeepLinkAsync(
        Uri uri,
        UniversalLinkOptions? options = null,
        NavTransitionKind transition = NavTransitionKind.Auto,
        CancellationToken cancellationToken = default)
    {
        if (!DeepLinkRouteResolver.TryResolveRoutePath(uri, options, out string? routePath, out _))
        {
            return ValueTask.FromResult(false);
        }

        NavTransitionKind effectiveTransition = transition != NavTransitionKind.Auto
            ? transition
            : options?.Transition ?? NavTransitionKind.Auto;
        return NavigateDeepLinkAsync(routePath, effectiveTransition, cancellationToken);
    }
}
