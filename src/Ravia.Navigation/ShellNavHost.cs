namespace Ravia.Navigation;

/// <summary>
/// Zero-GC multi-branch navigation host mounting one <see cref="NavHost"/> per branch owned by a
/// <see cref="ShellNavigationController"/>, preserving inactive branch drill-in stacks and scroll state
/// under <see cref="StyleFlags.DisplayNone"/> + <see cref="InteractionSuppressionScope"/> while ensuring
/// only the active branch handles Back, Escape, and iOS swipe-back gestures.
/// </summary>
public sealed class ShellNavHost : RaviaComponent
{
    private const uint BranchNavHostCallSiteId = 1u;
    private const uint CascadingShellCallSiteId = 2u;

    private ShellNavigationController? _observedController;

    /// <summary>Multi-branch shell navigation controller.</summary>
    [Parameter]
    public ShellNavigationController? Controller { get; set; }

    /// <summary>Platform transition and gesture style applied to every branch <see cref="NavHost"/>.</summary>
    [Parameter]
    public NavigationPlatformStyle PlatformStyle { get; set; } = NavigationPlatformStyle.Auto;

    /// <summary>Forwarded to each branch <see cref="NavHost.KeepInactiveRoutesMounted"/> (default <c>true</c>).</summary>
    [Parameter]
    public bool KeepInactiveRoutesMounted { get; set; } = true;

    /// <summary>Forwarded to each branch <see cref="NavHost.EnableSwipeBack"/> (default <c>true</c>).</summary>
    [Parameter]
    public bool EnableSwipeBack { get; set; } = true;

    /// <summary>Forwarded to each branch <see cref="NavHost.PopOnEscape"/> (default <c>false</c>).</summary>
    [Parameter]
    public bool PopOnEscape { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedController, Controller);
        if (Bridge.TryGetService<UniversalLinkCoordinator>(out UniversalLinkCoordinator? coordinator))
        {
            _ = coordinator.EnsureBound(Bridge.DeepLinks);
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        Observe(ref _observedController, Controller);
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style rootStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        Style.ApplyTo(ref rootStyle);

        _ = b.OpenBox(in rootStyle);

        ShellNavigationController? shell = Controller;
        if (shell is not null)
        {
            using CascadingValueScope<ShellNavigationController> shellScope = b.PushCascadingValue(
                selfId,
                CascadingShellCallSiteId,
                0u,
                in shell,
                name: null,
                isFixed: false);

            int selected = shell.SelectedBranchIndex;
            int count = shell.BranchCount;
            for (int i = 0; i < count; i++)
            {
                bool isActive = i == selected;
                NavigationController branchNav = shell.GetBranchController(i);
                uint branchKey = (uint)(i + 1);

                if (isActive)
                {
                    Style activeStyle = global::Ravia.Style.Default with
                    {
                        FlexGrow = 1f,
                        FlexShrink = 1f,
                        Width = Dimension.Percent(100f),
                        Height = Dimension.Percent(100f),
                        MinWidth = Dimension.Px(0f),
                        MinHeight = Dimension.Px(0f),
                        Direction = FlexDirection.Column,
                    };
                    _ = b.OpenBox(in activeStyle);
                    MountAndRenderBranch(ref b, selfId, branchKey, branchNav, isActive: true);
                    b.CloseBox();
                }
                else
                {
                    Style hiddenStyle = global::Ravia.Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(0f, 0f, 0f, 0f),
                        Width = Dimension.Percent(100f),
                        Height = Dimension.Percent(100f),
                        Flags = StyleFlags.DisplayNone,
                    };
                    using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                    _ = b.OpenBox(in hiddenStyle);
                    MountAndRenderBranch(ref b, selfId, branchKey, branchNav, isActive: false);
                    b.CloseBox();
                }
            }
        }

        b.CloseBox();
    }

    private void MountAndRenderBranch(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint branchKey,
        NavigationController branchNav,
        bool isActive)
    {
        if (!b.TryGetChild(selfId, BranchNavHostCallSiteId, branchKey, out NavHost? navHost, out ComponentId childId))
        {
            navHost = new NavHost();
            childId = b.MountChild(selfId, BranchNavHostCallSiteId, branchKey, navHost);
        }

        bool changed = false;
        if (!ReferenceEquals(navHost.Controller, branchNav))
        {
            navHost.Controller = branchNav;
            changed = true;
        }

        if (navHost.PlatformStyle != PlatformStyle)
        {
            navHost.PlatformStyle = PlatformStyle;
            changed = true;
        }

        if (navHost.KeepInactiveRoutesMounted != KeepInactiveRoutesMounted)
        {
            navHost.KeepInactiveRoutesMounted = KeepInactiveRoutesMounted;
            changed = true;
        }

        if (navHost.EnableSwipeBack != EnableSwipeBack)
        {
            navHost.EnableSwipeBack = EnableSwipeBack;
            changed = true;
        }

        if (navHost.PopOnEscape != PopOnEscape)
        {
            navHost.PopOnEscape = PopOnEscape;
            changed = true;
        }

        if (navHost.IsActive != isActive)
        {
            navHost.IsActive = isActive;
            changed = true;
        }

        b.RenderChild(navHost, childId, paramsChanged: changed);
    }
}
