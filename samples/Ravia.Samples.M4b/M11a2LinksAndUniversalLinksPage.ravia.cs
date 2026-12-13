using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>
/// Interactive code-behind for the M11a.2 <see cref="Link"/>, <see cref="NavLink"/>, typed
/// <see cref="RouteTarget"/>, and <see cref="UniversalLinkCoordinator"/> showcase page.
/// </summary>
public sealed partial class M11a2LinksAndUniversalLinksPage : ICanDeactivate
{
    private static readonly StyleOverride ActiveNavPillStyle = StyleOverride.None
        .WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground))
        .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText))
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BadgeBorder))
        .WithBorderWidth(1f)
        .WithFontWeight(600);

    private static readonly Uri SampleHttpsUri =
        new("https://app.raviaui.dev/links-and-universal-links?filter=universal#top");

    private static readonly Uri SampleCustomSchemeUri =
        new("myapp://typed-routes/notes/7?mode=Edit");

    private static readonly Uri SampleTraversalUri =
        new("https://app.raviaui.dev/notes/../admin");

    private INavigator? _guardNavigator;
    private UniversalLinkCoordinator? _demoCoordinator;
    private InMemoryDeepLinkService? _demoDeepLinks;
    private bool _hasUnsavedDraft;
    private string _lastDeepLinkStatus = "Ready (HTTPS + myapp:// allowed; cleartext http:// & /../ blocked)";

    /// <summary>Cascaded navigator provided by <see cref="NavHost"/>.</summary>
    [CascadingParameter]
    public INavigator? Navigator { get; set; }

    /// <summary>Optional cascaded multi-branch shell controller provided by <see cref="ShellNavHost"/>.</summary>
    [CascadingParameter]
    public ShellNavigationController? Shell { get; set; }

    /// <summary>Optional query filter bound via <c>[SupplyParameterFromQuery]</c>.</summary>
    [Parameter, SupplyParameterFromQuery]
    public string? Filter { get; set; }

    /// <summary>True while the interactive leave guard is toggled on.</summary>
    public bool HasUnsavedDraft => _hasUnsavedDraft;

    /// <summary>Human-readable summary of the latest Universal Link simulation result.</summary>
    public string LastDeepLinkStatus => _lastDeepLinkStatus;

    private string ActiveRouteDisplay =>
        Shell is not null
            ? Shell.ActiveController.CurrentPath
            : Navigator?.CurrentPath ?? "/links-and-universal-links";

    /// <inheritdoc />
    public bool CanDeactivateNow => !_hasUnsavedDraft;

    /// <inheritdoc />
    public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
    {
        if (!_hasUnsavedDraft)
        {
            return ValueTask.FromResult(true);
        }

        _lastDeepLinkStatus = $"Blocked by ICanDeactivate ({reason}) — clear leave guard to navigate.";
        StateHasChanged();
        return ValueTask.FromResult(false);
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        SyncLeaveGuardRegistration();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncLeaveGuardRegistration();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _guardNavigator?.UnregisterLeaveGuard(this);
        _guardNavigator = null;
        _demoCoordinator?.Dispose();
        _demoCoordinator = null;
        _demoDeepLinks = null;
        base.OnUnmount();
    }

    private void SyncLeaveGuardRegistration()
    {
        if (!ReferenceEquals(_guardNavigator, Navigator))
        {
            _guardNavigator?.UnregisterLeaveGuard(this);
            _guardNavigator = Navigator;
            _guardNavigator?.RegisterLeaveGuard(this);
        }
    }

    private void ToggleUnsavedGuard()
    {
        _hasUnsavedDraft = !_hasUnsavedDraft;
        _lastDeepLinkStatus = _hasUnsavedDraft
            ? "Leave guard armed (Replace & cross-branch navigation blocked)."
            : "Leave guard cleared (navigation allowed).";
        StateHasChanged();
    }

    private void SimulateHttpsUniversalLink() => DispatchSimulatedUri(SampleHttpsUri);

    private void SimulateCustomSchemeDeepLink() => DispatchSimulatedUri(SampleCustomSchemeUri);

    private void SimulateBlockedTraversalLink() => DispatchSimulatedUri(SampleTraversalUri);

    private void DispatchSimulatedUri(Uri uri)
    {
        UniversalLinkCoordinator? coordinator = EnsureDemoCoordinator();
        if (coordinator is null)
        {
            if (DeepLinkRouteResolver.TryResolveRoutePath(uri, CreateDemoOptions(), out string? path, out DeepLinkRejectionReason reason))
            {
                _lastDeepLinkStatus = $"Resolved '{uri.OriginalString}' -> '{path}' (standalone preview).";
            }
            else
            {
                _lastDeepLinkStatus = $"Rejected '{uri.OriginalString}' ({reason}).";
            }

            StateHasChanged();
            return;
        }

        _demoDeepLinks!.SimulateUri(uri);
        StateHasChanged();
    }

    private UniversalLinkCoordinator? EnsureDemoCoordinator()
    {
        if (_demoCoordinator is not null)
        {
            return _demoCoordinator;
        }

        UniversalLinkOptions options = CreateDemoOptions();
        if (Shell is not null)
        {
            _demoCoordinator = new UniversalLinkCoordinator(Shell, options);
        }
        else if (Navigator is NavigationController navController)
        {
            _demoCoordinator = new UniversalLinkCoordinator(navController, options);
        }
        else
        {
            return null;
        }

        _demoDeepLinks = new InMemoryDeepLinkService();
        _ = _demoCoordinator.EnsureBound(_demoDeepLinks);
        return _demoCoordinator;
    }

    private UniversalLinkOptions CreateDemoOptions() =>
        new()
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.raviaui.dev"],
            Transition = NavTransitionKind.None,
            OnNavigated = (_, routePath) =>
            {
                _lastDeepLinkStatus = $"Navigated -> '{routePath}'";
                StateHasChanged();
            },
            OnRejected = (uri, reason) =>
            {
                _lastDeepLinkStatus = $"Rejected '{uri.OriginalString}' ({reason})";
                StateHasChanged();
            },
        };
}
