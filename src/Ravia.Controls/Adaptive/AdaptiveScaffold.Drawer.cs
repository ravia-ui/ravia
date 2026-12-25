namespace Ravia.Controls;

public sealed partial class AdaptiveScaffold
{
    private const uint DrawerCallSiteId = 1u;
    private const uint HamburgerBtnKey = 0x4144_4842u; // 'ADHB'
    private const ushort HamburgerSlotId = 1;

    private static readonly RaviaCallbackDelegate<bool> s_drawerOpenChangedThunk = static (owner, open) =>
        ((AdaptiveScaffold)owner).HandleChildDrawerOpenChanged(open);

    private static readonly RaviaCallbackDelegate<int> s_drawerSelectedChangedThunk = static (owner, idx) =>
        ((AdaptiveScaffold)owner).HandleChildDrawerSelectedChanged(idx);

    private bool _internalDrawerOpen;
    private bool _lastDrawerParamOpen;
    private bool _hasDrawerParamSynced;

    /// <summary>Compact-viewport navigation presentation mode (default <see cref="CompactNavigationMode.BottomBar"/>).</summary>
    [Parameter]
    public CompactNavigationMode CompactNavigationMode { get; set; } = CompactNavigationMode.BottomBar;

    /// <summary>Controls whether the compact modal <see cref="NavigationDrawer"/> is open (supports <c>@bind-IsDrawerOpen</c>).</summary>
    [Parameter]
    public bool IsDrawerOpen { get; set; }

    /// <summary>Zero-GC callback invoked when the compact drawer opens or closes (supports <c>@bind-IsDrawerOpen</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsDrawerOpenChanged { get; set; }

    private bool EffectiveDrawerOpen => IsDrawerOpenChanged.HasValue ? IsDrawerOpen : _internalDrawerOpen;

    private void SyncDrawerParameter()
    {
        if (!_hasDrawerParamSynced || _lastDrawerParamOpen != IsDrawerOpen)
        {
            _hasDrawerParamSynced = true;
            _lastDrawerParamOpen = IsDrawerOpen;
            _internalDrawerOpen = IsDrawerOpen;
        }
    }

    private void SyncDrawerCloseOnLeaveCompact(WindowSizeClass nextSizeClass)
    {
        if (nextSizeClass != WindowSizeClass.Compact && EffectiveDrawerOpen)
        {
            SetDrawerOpen(false);
        }
    }

    private void SetDrawerOpen(bool next)
    {
        _internalDrawerOpen = next;
        if (IsDrawerOpen != next)
        {
            IsDrawerOpen = next;
            IsDrawerOpenChanged.Invoke(next);
        }
        else if (IsDrawerOpenChanged.HasValue)
        {
            IsDrawerOpenChanged.Invoke(next);
        }

        StateHasChanged();
    }

    private void HandleChildDrawerOpenChanged(bool open)
    {
        if (EffectiveDrawerOpen != open)
        {
            SetDrawerOpen(open);
        }
    }

    private void HandleChildDrawerSelectedChanged(int index)
    {
        SelectedIndexChanged.Invoke(index);
    }

    private void RenderCompactDrawerChrome(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        InputModality modality,
        in SafeAreaInsets safe)
    {
        if (!TopBar.HasValue)
        {
            RenderBuiltInCompactDrawerTopBar(ref b, selfId, modality, in safe);
        }

        if (!b.TryGetChild(selfId, DrawerCallSiteId, 0u, out NavigationDrawer? drawer, out ComponentId drawerId))
        {
            drawer = new NavigationDrawer { SuppressGlobalTargetStyle = true };
            drawerId = b.MountChild(selfId, DrawerCallSiteId, 0u, drawer);
        }

        drawer.SuppressGlobalTargetStyle = true;

        bool drawerOpen = EffectiveDrawerOpen;
        bool changed = false;
        if (drawer.IsOpen != drawerOpen)
        {
            drawer.IsOpen = drawerOpen;
            changed = true;
        }

        var openCb = new RaviaCallback<bool>(this, s_drawerOpenChangedThunk);
        if (drawer.IsOpenChanged != openCb)
        {
            drawer.IsOpenChanged = openCb;
            changed = true;
        }

        if (!ReferenceEquals(drawer.Destinations, Destinations))
        {
            drawer.Destinations = Destinations;
            changed = true;
        }

        if (drawer.SelectedIndex != SelectedIndex)
        {
            drawer.SelectedIndex = SelectedIndex;
            changed = true;
        }

        var selCb = new RaviaCallback<int>(this, s_drawerSelectedChangedThunk);
        if (drawer.SelectedIndexChanged != selCb)
        {
            drawer.SelectedIndexChanged = selCb;
            changed = true;
        }

        if (!ReferenceEquals(drawer.ShellController, ShellController))
        {
            drawer.ShellController = ShellController;
            changed = true;
        }

        if (!ReferenceEquals(drawer.OnBeforeSelect, OnBeforeSelect))
        {
            drawer.OnBeforeSelect = OnBeforeSelect;
            changed = true;
        }

        if (drawer.Header != Header)
        {
            drawer.Header = Header;
            changed = true;
        }

        if (drawer.Footer != Footer)
        {
            drawer.Footer = Footer;
            changed = true;
        }

        b.RenderChild(drawer, drawerId, paramsChanged: changed);
    }

    private void RenderBuiltInCompactDrawerTopBar(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        InputModality modality,
        in SafeAreaInsets safe)
    {
        float btnSize = ControlMetrics.ResolveMinHeight(modality, 36f, ControlMetrics.MinTouchTargetPt);
        bool hovered = b.IsHovered(selfId.Value, HamburgerBtnKey);
        bool focused = b.ShouldShowFocusRing(selfId.Value, HamburgerBtnKey);

        Style barStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(btnSize + 8f + safe.Top),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(4f + safe.Top, 12f + safe.Right, 4f, 12f + safe.Left),
            GapColumn = 10f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in barStyle);

        Style btnStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(btnSize),
            Height = Dimension.Px(btnSize),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        uint btnIdx = b.OpenBox(
            in btnStyle,
            selfId.Value,
            HamburgerBtnKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            HamburgerSlotId);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, HamburgerBtnKey, "Open navigation menu");
        b.SetAccessibilityState(
            btnIdx,
            selfId.Value,
            HamburgerBtnKey,
            EffectiveDrawerOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed);

        Style menuIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(20f),
            Height = Dimension.Px(20f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Icon(in menuIcon, RaviaIcon.Menu);
        b.CloseBox();

        b.CloseBox();
        EmitHorizontalDivider(ref b);
    }
}
