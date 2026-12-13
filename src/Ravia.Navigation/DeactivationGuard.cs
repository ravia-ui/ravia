namespace Ravia.Navigation;

/// <summary>
/// Categorizes the navigation action attempting to leave a mounted route guarded by <see cref="ICanDeactivate"/>.
/// </summary>
public enum NavigationLeaveReason : byte
{
    /// <summary>Explicit programmatic or button-driven pop (<see cref="INavigator.TryPopAsync(CancellationToken)"/>).</summary>
    Pop = 0,

    /// <summary>System Back, Escape, or parent-fallback Back navigation (<see cref="INavigator.TryNavigateBackAsync"/>).</summary>
    Back = 1,

    /// <summary>In-place route replacement (<see cref="INavigator.TryReplaceAsync"/>).</summary>
    Replace = 2,

    /// <summary>Popping one or more routes back to the branch root (<see cref="INavigator.TryPopToRootAsync"/>).</summary>
    PopToRoot = 3,

    /// <summary>
    /// Switching to another tab/branch in <see cref="ShellNavigationController"/> or <c>&lt;AdaptiveScaffold&gt;</c>.
    /// Note that confirming a branch switch keeps the route mounted under <see cref="StyleFlags.DisplayNone"/>,
    /// so dirty state persists unless the guard explicitly resets or saves it.
    /// </summary>
    SwitchBranch = 4,

    /// <summary>External navigation trigger (such as an incoming deep link via <see cref="ShellNavigationController.NavigateDeepLinkAsync(string, NavTransitionKind, CancellationToken)"/>).</summary>
    External = 5,
}

/// <summary>
/// NativeAOT-safe, zero-GC-friendly route deactivation guard implemented by route pages or descendant
/// editors (registered via <see cref="INavigator.RegisterLeaveGuard"/>) to prevent accidental loss of
/// unsaved form changes across Android Back, iOS swipe-back, Escape, and shell tab switches.
/// </summary>
public interface ICanDeactivate
{
    /// <summary>
    /// Synchronous, 0 B GC dirty-state gate queried on hot paths (including iOS left-edge swipe-back
    /// hit-testing and clean Back/tab-switch fast paths). Return <c>true</c> when safe to leave immediately
    /// without prompting; return <c>false</c> when dirty/guarded so interactive swipe-back is disabled and
    /// <see cref="CanDeactivateAsync"/> is awaited before leaving.
    /// </summary>
    bool CanDeactivateNow { get; }

    /// <summary>
    /// Asynchronous confirmation hook invoked when <see cref="CanDeactivateNow"/> is <c>false</c> and a
    /// guarded navigation attempt occurs (e.g., opening a <c>ConfirmDialog</c> via <c>IOverlayService</c>).
    /// Return <c>true</c> to allow leaving; return <c>false</c> to remain on the current route.
    /// </summary>
    ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default);
}

internal sealed class LeaveGuardTable
{
    private struct Entry
    {
        public uint EntryStableKey;
        public ICanDeactivate Guard;
    }

    private Entry[] _entries = new Entry[8];
    private int _count;

    public void Register(uint entryStableKey, ICanDeactivate guard)
    {
        if (entryStableKey == 0u || guard is null)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].EntryStableKey == entryStableKey && ReferenceEquals(_entries[i].Guard, guard))
            {
                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new Entry { EntryStableKey = entryStableKey, Guard = guard };
    }

    public void Unregister(ICanDeactivate guard)
    {
        if (guard is null || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_entries[i].Guard, guard))
            {
                RemoveAt(i);
            }
        }
    }

    public void RemoveForEntry(uint entryStableKey)
    {
        if (entryStableKey == 0u || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].EntryStableKey == entryStableKey)
            {
                RemoveAt(i);
            }
        }
    }

    public bool CanDeactivateEntryNow(uint entryStableKey, RaviaComponent? mountedRoute)
    {
        if (mountedRoute is ICanDeactivate routeGuard && !routeGuard.CanDeactivateNow)
        {
            return false;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].EntryStableKey == entryStableKey && !_entries[i].Guard.CanDeactivateNow)
            {
                return false;
            }
        }

        return true;
    }

    public void CollectDirtyEntryGuards(uint entryStableKey, RaviaComponent? mountedRoute, List<ICanDeactivate> buffer)
    {
        // Descendant guards registered later run first (LIFO), followed by the route component itself.
        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].EntryStableKey == entryStableKey)
            {
                ICanDeactivate g = _entries[i].Guard;
                if (!g.CanDeactivateNow && !ContainsRef(buffer, g))
                {
                    buffer.Add(g);
                }
            }
        }

        if (mountedRoute is ICanDeactivate routeGuard &&
            !routeGuard.CanDeactivateNow &&
            !ContainsRef(buffer, routeGuard))
        {
            buffer.Add(routeGuard);
        }
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private static bool ContainsRef(List<ICanDeactivate> list, ICanDeactivate guard)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], guard))
            {
                return true;
            }
        }

        return false;
    }

    private void RemoveAt(int index)
    {
        int tail = _count - index - 1;
        if (tail > 0)
        {
            Array.Copy(_entries, index + 1, _entries, index, tail);
        }

        _entries[--_count] = default;
    }
}
