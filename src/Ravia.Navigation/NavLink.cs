namespace Ravia.Navigation;

/// <summary>
/// Zero-GC active-state-aware declarative navigation link extending <see cref="Link"/> ergonomics with
/// query-aware <see cref="NavLinkPathMatcher"/> matching (<see cref="Exact"/> / <see cref="Match"/>),
/// <see cref="ActiveStyle"/> + WCAG-AA theme defaults, <see cref="ActiveContent"/> (<see cref="RenderFragment{TContext}"/>),
/// <see cref="ActiveClass"/> metadata for <c>Ravia.Web</c>, <see cref="AccessibilityStates.Selected"/>,
/// and live multi-controller observation across <see cref="ShellNavigationController"/> branch switches.
/// </summary>
public sealed class NavLink : RaviaComponent
{
    private INavigator? _cascadedNavigator;
    private ShellNavigationController? _cascadedShell;
    private ShellNavigationController? _observedShell;
    private IRaviaObservable? _observedNav;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private bool _isNavigating;

    /// <summary>Target route path or <see cref="RouteTarget"/> (implicitly converts from <see cref="string"/> and <c>Routes.*</c>).</summary>
    [Parameter]
    public RouteTarget To { get; set; }

    /// <summary>Optional label text styled directly from <see cref="Style"/> + <see cref="ActiveStyle"/> at <c>0 B</c> GC.</summary>
    [Parameter]
    public string? Text { get; set; }

    /// <summary>Optional leading monochrome <see cref="RaviaIcon"/> tinted with the resolved text color.</summary>
    [Parameter]
    public RaviaIcon? Icon { get; set; }

    /// <summary>Optional custom child markup rendered when <see cref="ActiveContent"/> is not provided.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>
    /// Optional active-aware templated content receiving <c>bool isActive</c> (e.g.,
    /// <c>&lt;ActiveContent Context="isActive"&gt;...&lt;/ActiveContent&gt;</c>) at <c>0 B</c> GC.
    /// </summary>
    [Parameter]
    public RenderFragment<bool> ActiveContent { get; set; }

    /// <summary>When <c>true</c>, requires an exact path match (equivalent to <see cref="Match"/> = <see cref="NavLinkMatch.Exact"/>).</summary>
    [Parameter]
    public bool Exact { get; set; }

    /// <summary>Path-matching strategy (defaults to <see cref="NavLinkMatch.Prefix"/>).</summary>
    [Parameter]
    public NavLinkMatch Match { get; set; } = NavLinkMatch.Prefix;

    /// <summary>True when either <see cref="Exact"/> is <c>true</c> or <see cref="Match"/> is <see cref="NavLinkMatch.Exact"/>.</summary>
    public bool IsExact => Exact || Match == NavLinkMatch.Exact;

    /// <summary>Optional compile-time style override merged onto <see cref="Style"/> while this link is active.</summary>
    [Parameter]
    public StyleOverride ActiveStyle { get; set; }

    /// <summary>
    /// Optional CSS/Tailwind active class metadata exposed for lossless <c>Ravia.Web</c> HTML adapter binding
    /// (native GPU rendering uses <see cref="ActiveStyle"/> and WCAG-AA theme defaults at <c>0 B</c> GC).
    /// </summary>
    [Parameter]
    public string? ActiveClass { get; set; }

    /// <summary>When <c>true</c>, replaces the active top route instead of pushing (respects <see cref="ICanDeactivate"/>).</summary>
    [Parameter]
    public bool Replace { get; set; }

    /// <summary>Optional transition kind overriding <see cref="RouteTarget.Transition"/> when not <see cref="NavTransitionKind.Auto"/>.</summary>
    [Parameter]
    public NavTransitionKind Transition { get; set; } = NavTransitionKind.Auto;

    /// <summary>
    /// When <c>true</c> and targeting another shell branch's <see cref="ShellBranch.InitialPath"/>,
    /// selects that branch via <see cref="ShellNavigationController.TrySelectBranchAsync"/> to preserve
    /// its drill-in stack instead of deep-link resetting it.
    /// </summary>
    [Parameter]
    public bool PreserveBranchStack { get; set; }

    /// <summary>
    /// When <c>true</c> (default) and <see cref="Replace"/> is <c>false</c>, clicking a link that already
    /// matches the active route path and query performs a <c>0 B</c> GC no-op instead of pushing a duplicate entry.
    /// </summary>
    [Parameter]
    public bool PreventDuplicatePush { get; set; } = true;

    /// <summary>When <c>true</c>, disables click/keyboard activation, dims opacity, and sets <see cref="AccessibilityStates.Disabled"/>.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit <see cref="ShellNavigationController"/> override (enables <see cref="NavLink"/> in sibling shell chrome).</summary>
    [Parameter]
    public ShellNavigationController? Shell { get; set; }

    /// <summary>Optional explicit <see cref="INavigator"/> override.</summary>
    [Parameter]
    public INavigator? Navigator { get; set; }

    /// <summary>Optional explicit accessible label (falls back to <see cref="Text"/>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional test identifier for <c>Ravia.Testing</c> and E2E selectors.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional zero-GC callback invoked when the link is activated.</summary>
    [Parameter]
    public RaviaCallback OnClick { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b) =>
        Link.SyncLinkCascades(ref b, ref _cascadedNavigator, ref _cascadedShell, ref _viewport);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        ShellNavigationController? effectiveShell = Shell ?? _cascadedShell;
        INavigator? effectiveNav = Navigator ?? _cascadedNavigator ?? effectiveShell?.ActiveController;

        // Re-sync observation at the top of Render (0 B GC pointer-equality fast path) so shell branch
        // switches immediately observe the newly active branch's NavigationController.
        Observe(ref _observedShell, effectiveShell);
        IRaviaObservable? observableNav = Navigator is not null
            ? Navigator as IRaviaObservable
            : (effectiveShell?.ActiveController as IRaviaObservable) ?? (effectiveNav as IRaviaObservable);
        Observe(ref _observedNav, observableNav);

        string currentPath = Navigator is not null
            ? Navigator.CurrentPath
            : effectiveShell is not null
                ? effectiveShell.ActiveController.CurrentPath
                : effectiveNav?.CurrentPath ?? string.Empty;

        bool isActive = NavLinkPathMatcher.IsMatch(
            currentPath.AsSpan(),
            To.Path.AsSpan(),
            IsExact ? NavLinkMatch.Exact : NavLinkMatch.Prefix);

        StyleOverride baseStyle = Style;
        StyleOverride activeStyle = ActiveStyle;
        Link.RenderLinkBox(
            ref b,
            selfId,
            in baseStyle,
            in activeStyle,
            isActive: isActive,
            hasActiveContent: ActiveContent.HasValue,
            disabled: Disabled,
            modality: _viewport.InputModality,
            icon: Icon,
            text: Text,
            ariaLabel: AriaLabel,
            testId: TestId,
            childContent: ChildContent,
            activeContent: ActiveContent);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != Link.ClickSlotId || e.Kind != UiEventKind.Click)
        {
            return;
        }

        Link.ActivateLink(
            this,
            ref _isNavigating,
            To,
            Replace,
            Transition,
            PreserveBranchStack,
            PreventDuplicatePush,
            Shell ?? _cascadedShell,
            Navigator,
            _cascadedNavigator,
            OnClick);
    }

    internal void AwaitNavigation(ValueTask<bool> pending)
    {
        RunAsync(async () =>
        {
            try
            {
                _ = await pending.ConfigureAwait(true);
            }
            finally
            {
                _isNavigating = false;
            }
        });
    }
}
