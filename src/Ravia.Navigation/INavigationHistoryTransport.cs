namespace Ravia.Navigation;

/// <summary>Categorizes the most recent stack mutation committed by <see cref="NavigationController"/>.</summary>
public enum NavigationMutationKind : byte
{
    /// <summary>No mutation has been recorded yet.</summary>
    None = 0,

    /// <summary>A new route was pushed onto the stack.</summary>
    Push = 1,

    /// <summary>The active top route was replaced in place.</summary>
    Replace = 2,

    /// <summary>The active top route was popped from the stack.</summary>
    Pop = 3,

    /// <summary>One or more routes above the root entry were popped to root.</summary>
    PopToRoot = 4,

    /// <summary>The entire stack was reset to a single root route.</summary>
    Reset = 5,

    /// <summary>A root-depth back navigation fell back to <see cref="RouteOptions.ParentPath"/>.</summary>
    NavigateBackFallback = 6,
}

/// <summary>
/// Platform-agnostic browser/host history transport bridged to <see cref="NavigationHistorySynchronizer"/>
/// without introducing any dependency from <c>Ravia.Navigation</c> on <c>Ravia.Web</c>.
/// </summary>
public interface INavigationHistoryTransport
{
    /// <summary>Current normalized URL/path reported by the host history stack.</summary>
    string CurrentUrl { get; }

    /// <summary>Monotonic history index used for loop-safe guarded <c>popstate</c> restoration.</summary>
    int CurrentIndex { get; }

    /// <summary>Pushes a new history entry.</summary>
    /// <param name="url">Normalized route URL/path to push.</param>
    /// <param name="title">Optional document title.</param>
    void PushState(string url, string? title = null);

    /// <summary>Replaces the active history entry in place.</summary>
    /// <param name="url">Normalized route URL/path to replace the active entry with.</param>
    /// <param name="title">Optional document title.</param>
    void ReplaceState(string url, string? title = null);

    /// <summary>Moves history by <paramref name="delta"/> (e.g., <c>-1</c> for Back, <c>+2</c> to roll back a vetoed Back burst).</summary>
    /// <param name="delta">Relative history offset.</param>
    void Go(int delta);

    /// <summary>Attaches or detaches the host's <c>beforeunload</c> dirty-state guard (no-op when unsupported).</summary>
    /// <param name="attached"><c>true</c> when at least one route has unsaved changes; <c>false</c> to detach for <c>bfcache</c>.</param>
    void SetBeforeUnloadAttached(bool attached) { _ = attached; }

    /// <summary>Raised on host history traversal (<c>popstate</c>) with normalized <c>(targetUrl, targetIndex)</c>.</summary>
    event Action<string, int>? PopState;
}

/// <summary>Configuration options for <see cref="NavigationHistorySynchronizer"/>.</summary>
/// <remarks>
/// Use <see cref="Default"/> or <c>new NavigationHistorySyncOptions()</c> for recommended defaults (all flags
/// <c>true</c>). Using <c>default(NavigationHistorySyncOptions)</c> zero-initializes all boolean flags to <c>false</c>.
/// </remarks>
/// <param name="SyncInitialBrowserUrl">
/// When <c>true</c> (default), reconciles the controller with <see cref="INavigationHistoryTransport.CurrentUrl"/>
/// on construction (deep-linking matched initial URLs or replacing empty browser URLs with the active route).
/// </param>
/// <param name="PreserveBranchStackOnPopState">
/// When <c>true</c> (default), browser <c>popstate</c> entries matching another shell branch switch to that branch
/// while preserving its existing nested stack.
/// </param>
/// <param name="SyncBeforeUnload">
/// When <c>true</c> (default), updates <see cref="INavigationHistoryTransport.SetBeforeUnloadAttached"/> on dirty
/// <see cref="ICanDeactivate"/> state transitions (always detaching when clean or disposed to preserve <c>bfcache</c>).
/// </param>
/// <param name="UseHistoryGoOnProgrammaticPop">
/// When <c>true</c> (default), programmatic <see cref="NavigationController.Pop()"/> and
/// <see cref="NavigationController.PopToRoot"/> emit <see cref="INavigationHistoryTransport.Go"/> when all popped steps
/// are proven present in the in-session history journal, falling back safely to <see cref="INavigationHistoryTransport.ReplaceState"/> otherwise.
/// </param>
public readonly record struct NavigationHistorySyncOptions(
    bool SyncInitialBrowserUrl = true,
    bool PreserveBranchStackOnPopState = true,
    bool SyncBeforeUnload = true,
    bool UseHistoryGoOnProgrammaticPop = true)
{
    /// <summary>Creates default synchronization options with all recommended browser behaviors enabled.</summary>
    public NavigationHistorySyncOptions()
        : this(
            SyncInitialBrowserUrl: true,
            PreserveBranchStackOnPopState: true,
            SyncBeforeUnload: true,
            UseHistoryGoOnProgrammaticPop: true)
    {
    }

    /// <summary>Default synchronization options with all recommended browser behaviors enabled.</summary>
    public static NavigationHistorySyncOptions Default => new();
}
