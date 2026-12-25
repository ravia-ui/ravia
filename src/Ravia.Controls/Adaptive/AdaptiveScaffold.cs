using Ravia.Navigation;

namespace Ravia.Controls;

/// <summary>
/// Tablet-first responsive navigation shell automatically adapting across <see cref="WindowSizeClass"/>:
/// Bottom Navigation Bar on <see cref="WindowSizeClass.Compact"/> (<c>&lt; 600 pt</c>),
/// Navigation Rail on <see cref="WindowSizeClass.Medium"/> (<c>600–839 pt</c>), and persistent
/// Sidebar on <see cref="WindowSizeClass.Expanded"/> (<c>&gt;= 840 pt</c>), with
/// <see cref="InputModality"/>-aware touch target sizing and zero steady-state GC allocations.
/// </summary>
[RaviaStyleTarget("AdaptiveScaffold")]
public sealed partial class AdaptiveScaffold : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.AdaptiveScaffold;

    private const uint DestKeySalt = 0x4144_5343u; // 'ADSC'
    private const uint CompactBarKey = 0x4144_5341u; // 'ADSA'
    private const uint CompactBarScrollKey = 0x4144_5342u; // 'ADSB'
    private const uint ExpandedSidebarScrollKey = 0x4144_5353u; // 'ADSS'
    private const uint MediumRailScrollKey = 0x4144_5352u; // 'ADSR'
    private const ushort DestSlotBase = 100;
    private const int MaxDestinations = 64;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private ShellNavigationController? _observedShell;
    private bool _selectionGuardPending;

    /// <summary>Ordered top-level navigation destinations.</summary>
    [Parameter]
    public IReadOnlyList<AdaptiveDestination>? Destinations { get; set; }

    /// <summary>Currently active destination index (overridden by <see cref="ShellController"/> when set).</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked when a destination is tapped or activated (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>
    /// Optional <see cref="ShellNavigationController"/> coordinating multi-branch navigation and
    /// <see cref="ICanDeactivate"/> tab-switch leave guards (uses a 0 B GC synchronous fast path when clean).
    /// </summary>
    [Parameter]
    public ShellNavigationController? ShellController { get; set; }

    /// <summary>
    /// Optional asynchronous tab-switch guard invoked when <see cref="ShellController"/> is unset;
    /// return <c>true</c> to allow switching to the requested destination index or <c>false</c> to stay put.
    /// </summary>
    [Parameter]
    public Func<int, ValueTask<bool>>? OnBeforeSelect { get; set; }

    /// <summary>Primary content pane rendered inside the scaffold.</summary>
    [Parameter]
    public RenderFragment Body { get; set; }

    /// <summary>Implicit child content fallback used when <see cref="Body"/> is not specified.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional top app bar rendered above the main body content.</summary>
    [Parameter]
    public RenderFragment TopBar { get; set; }

    /// <summary>Optional header slot rendered at the top of the Expanded Sidebar (and as fallback on Medium Rail when <see cref="RailHeader"/> is unset).</summary>
    [Parameter]
    public RenderFragment Header { get; set; }

    /// <summary>Optional narrow header slot (e.g., an icon-only brand mark) rendered at the top of the Medium NavigationRail.</summary>
    [Parameter]
    public RenderFragment RailHeader { get; set; }

    /// <summary>Optional footer slot rendered at the bottom of the Expanded Sidebar (or Medium Rail).</summary>
    [Parameter]
    public RenderFragment Footer { get; set; }

    /// <summary>Expanded sidebar width in logical points (default <c>248 pt</c>).</summary>
    [Parameter]
    public float SidebarWidth { get; set; } = 248f;

    /// <summary>Medium navigation rail width in logical points (default <c>76 pt</c>).</summary>
    [Parameter]
    public float RailWidth { get; set; } = 76f;

    /// <summary>Accessible name for the primary navigation destination list (default <c>"Navigation"</c>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>AdaptiveScaffold.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedShell, ShellController);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        Observe(ref _observedShell, ShellController);
        SyncDrawerParameter();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            SyncDrawerCloseOnLeaveCompact(next.SizeClass);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        WindowSizeClass sizeClass = _viewport.SizeClass;
        InputModality modality = _viewport.InputModality;
        SafeAreaInsets safe = _viewport.SafeArea;
        bool isCompact = sizeClass == WindowSizeClass.Compact;

        Style structuralRoot = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = isCompact ? FlexDirection.Column : FlexDirection.Row,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint rootIdx = b.OpenBox(in rootStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);

        if (sizeClass == WindowSizeClass.Expanded)
        {
            SyncDrawerCloseOnLeaveCompact(sizeClass);
            RenderExpandedSidebar(ref b, selfId, modality, in safe);
            RenderContentColumn(ref b, in safe, padTop: true, padBottom: true);
        }
        else if (sizeClass == WindowSizeClass.Medium)
        {
            SyncDrawerCloseOnLeaveCompact(sizeClass);
            RenderMediumRail(ref b, selfId, modality, in safe);
            RenderContentColumn(ref b, in safe, padTop: true, padBottom: true);
        }
        else if (CompactNavigationMode == CompactNavigationMode.Drawer)
        {
            RenderCompactDrawerChrome(ref b, selfId, modality, in safe);
            RenderContentColumn(ref b, in safe, padTop: TopBar.HasValue, padBottom: true);
        }
        else
        {
            RenderContentColumn(ref b, in safe, padTop: true, padBottom: false);
            RenderCompactBottomBar(ref b, selfId, modality, in safe);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (slotId == HamburgerSlotId)
        {
            SetDrawerOpen(!EffectiveDrawerOpen);
            return;
        }

        int index = slotId - DestSlotBase;
        IReadOnlyList<AdaptiveDestination>? destinations = Destinations;
        if (destinations is null || (uint)index >= (uint)destinations.Count)
        {
            return;
        }

        if (ShellController is { } shell)
        {
            bool popToRoot = index == shell.SelectedBranchIndex;
            if (shell.CanSelectBranchNow(index, popToRoot))
            {
                if (shell.TrySelectBranchSync(index, popToRoot) && !popToRoot)
                {
                    SelectedIndexChanged.Invoke(index);
                }

                return;
            }

            if (!shell.IsTransitionPending)
            {
                RunDeferredShellSelect(shell, index, popToRoot);
            }

            return;
        }

        if (index == SelectedIndex)
        {
            return;
        }

        if (OnBeforeSelect is { } guard)
        {
            if (!_selectionGuardPending)
            {
                RunDeferredBeforeSelect(guard, index);
            }

            return;
        }

        SelectedIndexChanged.Invoke(index);
    }

    private void RunDeferredShellSelect(ShellNavigationController shell, int index, bool popToRoot)
    {
        RunAsync(async () =>
        {
            if (await shell.TrySelectBranchAsync(index, popToRoot).ConfigureAwait(true) && !popToRoot && !IsUnmounted)
            {
                SelectedIndexChanged.Invoke(index);
            }
        });
    }

    private void RunDeferredBeforeSelect(Func<int, ValueTask<bool>> guard, int index)
    {
        RunAsync(async () =>
        {
            _selectionGuardPending = true;
            try
            {
                if (await guard(index).ConfigureAwait(true) && !IsUnmounted)
                {
                    SelectedIndexChanged.Invoke(index);
                }
            }
            finally
            {
                _selectionGuardPending = false;
            }
        });
    }

    private void RenderContentColumn(scoped ref FrameBuilder b, in SafeAreaInsets safe, bool padTop, bool padBottom)
    {
        Style colStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = FlexDirection.Column,
            Padding = new Edges(padTop ? safe.Top : 0f, safe.Right, padBottom ? safe.Bottom : 0f, 0f),
        };
        _ = b.OpenBox(in colStyle);

        if (TopBar.HasValue)
        {
            TopBar.Invoke(ref b);
        }

        Style bodyWrap = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in bodyWrap);
        if (Body.HasValue)
        {
            Body.Invoke(ref b);
        }
        else if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
        b.CloseBox();
    }

    private void RenderExpandedSidebar(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        InputModality modality,
        in SafeAreaInsets safe)
    {
        float width = float.IsFinite(SidebarWidth) && SidebarWidth > 120f ? SidebarWidth : 248f;
        Style navStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(width + safe.Left),
            FlexShrink = 0f,
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            Padding = new Edges(12f + safe.Top, 10f, 12f + safe.Bottom, 10f + safe.Left),
            GapRow = 4f,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = b.OpenBox(in navStyle);

        if (Header.HasValue)
        {
            Header.Invoke(ref b);
        }

        Style listStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinHeight = Dimension.Px(0f),
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 4f,
        };
        uint listIdx = b.OpenScrollView(
            in listStyle,
            ScrollDirection.Vertical,
            showScrollbar: false,
            selfId.Value,
            ExpandedSidebarScrollKey,
            InteractionFlags.Scrollable);
        ApplyNavigationListAccessibility(ref b, listIdx, selfId.Value, ExpandedSidebarScrollKey);
        RenderDestinations(ref b, selfId, WindowSizeClass.Expanded, modality);
        b.CloseScrollView();

        if (Footer.HasValue)
        {
            Footer.Invoke(ref b);
        }

        b.CloseBox();

        EmitVerticalDivider(ref b);
    }

    private void RenderMediumRail(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        InputModality modality,
        in SafeAreaInsets safe)
    {
        float width = float.IsFinite(RailWidth) && RailWidth > 56f ? RailWidth : 76f;
        Style railStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(width + safe.Left),
            FlexShrink = 0f,
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            Padding = new Edges(12f + safe.Top, 6f, 12f + safe.Bottom, 6f + safe.Left),
            GapRow = 8f,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = b.OpenBox(in railStyle);

        if (RailHeader.HasValue || Header.HasValue)
        {
            Style railHeaderWrap = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                OverflowY = OverflowAxis.Clip,
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in railHeaderWrap);
            if (RailHeader.HasValue)
            {
                RailHeader.Invoke(ref b);
            }
            else
            {
                Header.Invoke(ref b);
            }

            b.CloseBox();
        }

        Style listStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinHeight = Dimension.Px(0f),
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            GapRow = 6f,
        };
        uint listIdx = b.OpenScrollView(
            in listStyle,
            ScrollDirection.Vertical,
            showScrollbar: false,
            selfId.Value,
            MediumRailScrollKey,
            InteractionFlags.Scrollable);
        ApplyNavigationListAccessibility(ref b, listIdx, selfId.Value, MediumRailScrollKey);
        RenderDestinations(ref b, selfId, WindowSizeClass.Medium, modality);
        b.CloseScrollView();

        if (Footer.HasValue)
        {
            Footer.Invoke(ref b);
        }

        b.CloseBox();

        EmitVerticalDivider(ref b);
    }

    private void RenderCompactBottomBar(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        InputModality modality,
        in SafeAreaInsets safe)
    {
        EmitHorizontalDivider(ref b);

        float itemHeight = ControlMetrics.ResolveMinHeight(modality, 52f, 56f);
        float compactItemMinH = ControlMetrics.ResolveMinHeight(modality, 48f, ControlMetrics.ComfortableTouchTargetPt);
        float scrollableBarHeight = MathF.Max(itemHeight, compactItemMinH + 8f) + safe.Bottom;
        float minItemWidth = ControlMetrics.ResolveMinWidth(modality, 44f, ControlMetrics.MinTouchTargetPt);
        int count = Math.Min(Destinations?.Count ?? 0, MaxDestinations);
        float requiredCompactWidth = count > 0
            ? (count * minItemWidth) + (Math.Max(0, count - 1) * 4f) + 16f + safe.Left + safe.Right
            : 0f;
        float viewportW = b.ViewportWidth;
        bool scrollable = count > 0 && viewportW > 0f && requiredCompactWidth > viewportW;

        Style barStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = scrollable ? Dimension.Px(scrollableBarHeight) : Dimension.Auto,
            MinHeight = Dimension.Px(scrollable ? scrollableBarHeight : itemHeight + safe.Bottom),
            FlexShrink = 0f,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = scrollable ? JustifyContent.FlexStart : JustifyContent.SpaceAround,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            Padding = new Edges(4f, 8f + safe.Right, 4f + safe.Bottom, 8f + safe.Left),
            GapColumn = 4f,
        };
        if (scrollable)
        {
            uint listIdx = b.OpenScrollView(
                in barStyle,
                ScrollDirection.Horizontal,
                showScrollbar: false,
                selfId.Value,
                CompactBarScrollKey,
                InteractionFlags.Scrollable);
            ApplyNavigationListAccessibility(ref b, listIdx, selfId.Value, CompactBarScrollKey);
            RenderDestinations(ref b, selfId, WindowSizeClass.Compact, modality, compactScrollable: true);
            b.CloseScrollView();
        }
        else
        {
            uint listIdx = b.OpenBox(in barStyle, selfId.Value, CompactBarKey);
            ApplyNavigationListAccessibility(ref b, listIdx, selfId.Value, CompactBarKey);
            RenderDestinations(ref b, selfId, WindowSizeClass.Compact, modality, compactScrollable: false);
            b.CloseBox();
        }
    }

    private void ApplyNavigationListAccessibility(
        scoped ref FrameBuilder b,
        uint containerIdx,
        uint componentId,
        uint stableKey)
    {
        b.SetAccessibilityRole(containerIdx, componentId, stableKey, AccessibilityRole.TabList);
        b.SetAccessibilityLabel(
            containerIdx,
            componentId,
            stableKey,
            !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : "Navigation");
        b.SetFocusScope(containerIdx, componentId, stableKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);
    }

    private void RenderDestinations(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        WindowSizeClass sizeClass,
        InputModality modality,
        bool compactScrollable = false)
    {
        IReadOnlyList<AdaptiveDestination>? destinations = Destinations;
        if (destinations is null || destinations.Count == 0)
        {
            return;
        }

        int activeIndex = ShellController is { } shell ? shell.SelectedBranchIndex : SelectedIndex;
        int count = Math.Min(destinations.Count, MaxDestinations);
        for (int i = 0; i < count; i++)
        {
            AdaptiveDestination dest = destinations[i];
            bool selected = i == activeIndex;
            uint key = RaviaKeys.Combine(DestKeySalt, (uint)(i + 1));
            ushort slotId = (ushort)(DestSlotBase + i);
            bool hovered = b.IsHovered(selfId.Value, key);
            bool focused = b.ShouldShowFocusRing(selfId.Value, key);

            ThemeColorId bg = selected
                ? ThemeColorId.AccentMuted
                : hovered
                    ? ThemeColorId.SurfaceHover
                    : ThemeColorId.Transparent;
            ThemeColorId fg = selected ? ThemeColorId.BadgeText : ThemeColorId.TextSecondary;
            RaviaIcon icon = selected && dest.SelectedIcon.HasValue ? dest.SelectedIcon.Value : dest.Icon;

            float minH = sizeClass == WindowSizeClass.Expanded
                ? ControlMetrics.ResolveMinHeight(modality, 38f, ControlMetrics.MinTouchTargetPt)
                : ControlMetrics.ResolveMinHeight(modality, 48f, ControlMetrics.ComfortableTouchTargetPt);

            Style itemStyle = global::Ravia.Style.Default with
            {
                FlexGrow = sizeClass == WindowSizeClass.Compact && !compactScrollable ? 1f : 0f,
                FlexShrink = compactScrollable ? 0f : 1f,
                Width = sizeClass == WindowSizeClass.Compact ? Dimension.Auto : Dimension.Percent(100f),
                MinWidth = Dimension.Px(ControlMetrics.ResolveMinWidth(modality, 44f, ControlMetrics.MinTouchTargetPt)),
                MinHeight = Dimension.Px(minH),
                Direction = sizeClass == WindowSizeClass.Expanded ? FlexDirection.Row : FlexDirection.Column,
                AlignItems = AlignItems.Center,
                JustifyContent = sizeClass == WindowSizeClass.Expanded ? JustifyContent.FlexStart : JustifyContent.Center,
                Padding = sizeClass == WindowSizeClass.Expanded
                    ? new Edges(6f, 10f, 6f, 10f)
                    : new Edges(4f, 4f, 4f, 4f),
                GapColumn = 10f,
                GapRow = 2f,
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(bg),
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                Flags = StyleFlags.RoleButton,
            };

            const InteractionFlags Flags =
                InteractionFlags.Clickable |
                InteractionFlags.Hoverable |
                InteractionFlags.Focusable |
                InteractionFlags.Ripple;

            uint nodeIdx = b.OpenBox(in itemStyle, selfId.Value, key, Flags, slotId);
            b.SetAccessibilityRole(nodeIdx, selfId.Value, key, AccessibilityRole.Tab);
            b.SetAccessibilityLabel(nodeIdx, selfId.Value, key, dest.Label);
            b.SetAccessibilityState(
                nodeIdx,
                selfId.Value,
                key,
                selected ? AccessibilityStates.Selected : AccessibilityStates.None);

            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(sizeClass == WindowSizeClass.Expanded ? 18f : 20f),
                Height = Dimension.Px(sizeClass == WindowSizeClass.Expanded ? 18f : 20f),
                TextColor = ColorToken.FromTheme(fg),
                FlexShrink = 0f,
            };
            _ = b.Icon(in iconStyle, icon);

            Style labelStyle = global::Ravia.Style.Default with
            {
                FontSize = sizeClass == WindowSizeClass.Expanded ? 13f : 11f,
                FontWeight = selected ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(fg),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                FlexGrow = sizeClass == WindowSizeClass.Expanded ? 1f : 0f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
            };
            _ = b.Text(in labelStyle, $"{dest.Label}");

            if (dest.BadgeCount > 0)
            {
                EmitBadge(ref b, dest.BadgeCount, sizeClass == WindowSizeClass.Expanded);
            }

            b.CloseBox();
        }
    }

    private static void EmitBadge(scoped ref FrameBuilder b, int count, bool inline)
    {
        Style badgeStyle = global::Ravia.Style.Default with
        {
            Position = inline ? PositionMode.Relative : PositionMode.Absolute,
            Inset = inline ? Edges.Auto : new Edges(2f, 6f, float.NaN, float.NaN),
            MinWidth = Dimension.Px(18f),
            Height = Dimension.Px(18f),
            Padding = new Edges(0f, 5f, 0f, 5f),
            BorderRadius = Corners.All(9f),
            Background = ColorToken.FromTheme(ThemeColorId.Danger),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in badgeStyle);

        // Keep the semantic alert (Danger) badge; "on-danger" text uses Surface, which passes WCAG AA in both
        // themes (Dark #181C26 on #F87171 = 6.2:1, Light #FFFFFF on #DC2626 = 4.8:1), unlike TextPrimary (2.6:1 Dark).
        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 10f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.Surface),
            Flags = StyleFlags.TextNoWrap,
        };
        if (count > 99)
        {
            _ = b.Text(in textStyle, "99+"u8);
        }
        else
        {
            _ = b.Text(in textStyle, $"{count}");
        }

        b.CloseBox();
    }

    private static void EmitVerticalDivider(scoped ref FrameBuilder b)
    {
        Style div = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(1f),
            Height = Dimension.Percent(100f),
            FlexShrink = 0f,
            Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        _ = b.Box(in div);
    }

    private static void EmitHorizontalDivider(scoped ref FrameBuilder b)
    {
        Style div = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(1f),
            FlexShrink = 0f,
            Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        _ = b.Box(in div);
    }
}
