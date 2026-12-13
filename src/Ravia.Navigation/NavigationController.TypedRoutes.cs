namespace Ravia.Navigation;

public sealed partial class NavigationController
{
    /// <inheritdoc />
    public bool CanMatch(string path)
    {
        if (_disposed)
        {
            return false;
        }

        string cleanPath = RouteTarget.StripFragment(path);
        return !string.IsNullOrWhiteSpace(cleanPath) && _registry.CanMatch(cleanPath);
    }

    /// <summary>Pushes a route described by <paramref name="target"/> onto the navigation stack.</summary>
    public void Push(RouteTarget target) => Push(target.Path, target.Transition);

    /// <summary>Pushes a route described by <paramref name="target"/> and awaits its typed result when popped.</summary>
    public Task<NavResult<TResult>> PushAsync<TResult>(RouteTarget target) =>
        PushAsync<TResult>(target.Path, target.Transition);

    /// <summary>Replaces the active top route immediately (unguarded) with <paramref name="target"/>.</summary>
    public void Replace(RouteTarget target) => Replace(target.Path, target.Transition);

    /// <summary>Clears the entire stack immediately (unguarded) and installs <paramref name="target"/> as root.</summary>
    public void ResetTo(RouteTarget target) => ResetTo(target.Path, target.Transition);

    /// <summary>Evaluates active leave guards and replaces the top route with <paramref name="target"/> if allowed.</summary>
    public ValueTask<bool> TryReplaceAsync(
        RouteTarget target,
        CancellationToken cancellationToken = default) =>
        TryReplaceAsync(target.Path, target.Transition, cancellationToken);

    /// <inheritdoc />
    public void Navigate(RouteTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (target.Replace)
        {
            Replace(target.Path, target.Transition);
        }
        else
        {
            Push(target.Path, target.Transition);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> TryNavigateAsync(
        RouteTarget target,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || target.IsEmpty || _leaveGuardInProgress || !_registry.CanMatch(target.Path))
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

    /// <summary>
    /// Routes a deep link <paramref name="path"/> into this single-stack controller without throwing on
    /// unknown or empty routes. Strips any <c>#fragment</c>, treats an identical normalized active path as
    /// a dirty-safe no-op returning <c>true</c>, pushes smoothly when already on the route's resolved
    /// <see cref="RouteOptions.ParentPath"/>, and otherwise guards <see cref="ResetTo(string, NavTransitionKind)"/>
    /// with <see cref="CanDeactivateRangeAsync"/>.
    /// </summary>
    public ValueTask<bool> NavigateDeepLinkAsync(
        string path,
        NavTransitionKind transition = NavTransitionKind.Auto,
        CancellationToken cancellationToken = default)
    {
        string cleanPath = RouteTarget.StripFragment(path);
        if (_disposed || string.IsNullOrWhiteSpace(cleanPath) || _leaveGuardInProgress)
        {
            return ValueTask.FromResult(false);
        }

        if (!_registry.TryMatch(cleanPath, out _, out RouteParams parameters, out RouteOptions options))
        {
            return ValueTask.FromResult(false);
        }

        string normalized = RouteRegistry.NormalizeFullPath(cleanPath);
        if (_stack.Count > 0 && string.Equals(CurrentPath, normalized, StringComparison.Ordinal))
        {
            return ValueTask.FromResult(true);
        }

        string? resolvedParent = RouteRegistry.ResolveParentPath(options.ParentPath, parameters);
        bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
            string.Equals(CurrentPath, resolvedParent, StringComparison.Ordinal);

        if (pushOnParent)
        {
            Push(cleanPath, transition);
            return ValueTask.FromResult(true);
        }

        if (_stack.Count == 0 || CanDeactivateRangeNow(lowestIndex: 0))
        {
            ResetTo(cleanPath, transition);
            return ValueTask.FromResult(true);
        }

        return NavigateDeepLinkCoreAsync(cleanPath, resolvedParent, transition, cancellationToken);
    }

    /// <summary>Routes a deep link <paramref name="target"/> into this controller.</summary>
    public ValueTask<bool> NavigateDeepLinkAsync(
        RouteTarget target,
        CancellationToken cancellationToken = default) =>
        NavigateDeepLinkAsync(target.Path, target.Transition, cancellationToken);

    /// <summary>
    /// Validates and normalizes an external <paramref name="uri"/> via <see cref="DeepLinkRouteResolver"/>
    /// before routing it into this controller.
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

    private async ValueTask<bool> NavigateDeepLinkCoreAsync(
        string cleanPath,
        string? resolvedParent,
        NavTransitionKind transition,
        CancellationToken ct)
    {
        uint expectedVersion = _stackVersion;
        bool allowReset = await CanDeactivateRangeAsync(lowestIndex: 0, NavigationLeaveReason.External, ct)
            .ConfigureAwait(true);
        if (!allowReset || _disposed || _stackVersion != expectedVersion)
        {
            return false;
        }

        bool pushOnParent = !string.IsNullOrEmpty(resolvedParent) &&
            string.Equals(CurrentPath, resolvedParent, StringComparison.Ordinal);
        if (pushOnParent)
        {
            Push(cleanPath, transition);
        }
        else
        {
            ResetTo(cleanPath, transition);
        }

        return true;
    }
}
