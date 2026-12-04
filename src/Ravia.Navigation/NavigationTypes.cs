namespace Ravia.Navigation;

/// <summary>
/// Platform transition and gesture profile applied by <see cref="NavHost"/>.
/// </summary>
public enum NavigationPlatformStyle : byte
{
    /// <summary>Automatically selects Cupertino on iOS, Material on Android, and Desktop on macOS/Windows/Linux.</summary>
    Auto = 0,

    /// <summary>iOS horizontal slide + underlying parallax + left-edge interactive swipe-back gesture.</summary>
    Cupertino = 1,

    /// <summary>Android Material subtle upward slide + opacity fade + system Back navigation.</summary>
    Material = 2,

    /// <summary>Desktop crisp short horizontal slide + opacity fade.</summary>
    Desktop = 3,
}

/// <summary>
/// Transition animation style for a route push or pop operation.
/// </summary>
public enum NavTransitionKind : byte
{
    /// <summary>Follows <see cref="NavHost.PlatformStyle"/>.</summary>
    Auto = 0,

    /// <summary>Full-width horizontal slide with underlying <c>-30%</c> parallax and subtle scrim.</summary>
    CupertinoSlide = 1,

    /// <summary>Material <c>28 pt</c> vertical fade-up transition.</summary>
    MaterialFadeUp = 2,

    /// <summary>Desktop subtle <c>16 pt</c> horizontal fade-slide transition.</summary>
    DesktopFadeSlide = 3,

    /// <summary>Instant cut with zero transition animation.</summary>
    None = 4,
}

/// <summary>
/// Non-boxing result returned when awaiting <see cref="INavigator.PushAsync{TResult}"/>.
/// </summary>
/// <typeparam name="T">Result payload type popped back to the caller.</typeparam>
public readonly struct NavResult<T>
{
    /// <summary>Cancelled/dismissed result with <see cref="IsCompleted"/> set to <c>false</c>.</summary>
    public static NavResult<T> Cancelled => default;

    /// <summary>True when the route completed via <see cref="INavigator.Pop{TResult}"/>; false when popped without result or cancelled.</summary>
    public readonly bool IsCompleted;

    /// <summary>Optional payload supplied to <see cref="INavigator.Pop{TResult}"/>.</summary>
    public readonly T? Value;

    /// <summary>Creates a <see cref="NavResult{T}"/>.</summary>
    public NavResult(bool isCompleted, T? value)
    {
        IsCompleted = isCompleted;
        Value = value;
    }

    /// <summary>Creates a completed <see cref="NavResult{T}"/> carrying <paramref name="value"/>.</summary>
    public static NavResult<T> Completed(T value) => new(true, value);
}

internal enum NavTransitionDirection : byte
{
    None = 0,
    Push = 1,
    Pop = 2,
}

internal interface INavResultCompleter
{
    void TryCancel();
}

internal sealed class NavResultCompleter<TResult> : INavResultCompleter
{
    private readonly TaskCompletionSource<NavResult<TResult>> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<NavResult<TResult>> Task => _tcs.Task;

    public void TrySetResult(TResult value) => _tcs.TrySetResult(NavResult<TResult>.Completed(value));

    public void TryCancel() => _tcs.TrySetResult(NavResult<TResult>.Cancelled);
}

/// <summary>
/// Immutable route stack entry storing a NativeAOT-safe factory delegate and stable key rather than
/// a single-use <see cref="RaviaComponent"/> instance, ensuring safe remounting across tab switches
/// and <see cref="NavHost.KeepInactiveRoutesMounted"/> toggles.
/// </summary>
public sealed class NavStackEntry
{
    internal NavStackEntry(
        uint stableKey,
        string path,
        RouteParams parameters,
        Func<RouteParams, IServiceProvider, RaviaComponent> factory,
        NavTransitionKind transition,
        INavResultCompleter? completer,
        string? resolvedParentPath = null,
        bool hasValidParentFallback = false,
        string? branchId = null)
    {
        StableKey = stableKey;
        Path = path;
        Params = parameters;
        Factory = factory;
        Transition = transition;
        Completer = completer;
        ResolvedParentPath = resolvedParentPath;
        HasValidParentFallback = hasValidParentFallback;
        BranchId = branchId;
    }

    /// <summary>Monotonic stable reconciliation key for <see cref="NavHost"/> child mounting.</summary>
    public uint StableKey { get; }

    /// <summary>Normalized route path (including any query string).</summary>
    public string Path { get; }

    /// <summary>Decoded path and query parameters extracted during route matching.</summary>
    public RouteParams Params { get; }

    /// <summary>Preferred transition kind for this stack entry.</summary>
    public NavTransitionKind Transition { get; }

    /// <summary>Resolved logical parent route path substituted from <see cref="RouteOptions.ParentPath"/>, or <c>null</c>.</summary>
    public string? ResolvedParentPath { get; }

    /// <summary>True when <see cref="ResolvedParentPath"/> resolves to a currently registered route in <see cref="RouteRegistry"/>.</summary>
    public bool HasValidParentFallback { get; }

    /// <summary>Optional shell branch identifier declared on <see cref="RouteOptions.BranchId"/>.</summary>
    public string? BranchId { get; }

    internal Func<RouteParams, IServiceProvider, RaviaComponent> Factory { get; }

    internal INavResultCompleter? Completer { get; }

    internal RaviaComponent CreateComponent(IServiceProvider services) => Factory(Params, services);
}
