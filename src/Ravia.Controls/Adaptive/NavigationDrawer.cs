using System.Diagnostics;
using Ravia.Navigation;

namespace Ravia.Controls;

/// <summary>Logical screen edge from which <see cref="NavigationDrawer"/> slides in (mirrored in RTL).</summary>
public enum DrawerEdge : byte
{
    /// <summary>Leading edge (physical left in LTR, physical right in RTL).</summary>
    Start = 0,

    /// <summary>Trailing edge (physical right in LTR, physical left in RTL).</summary>
    End = 1,
}

/// <summary>Compact-viewport navigation presentation mode for <see cref="AdaptiveScaffold"/>.</summary>
public enum CompactNavigationMode : byte
{
    /// <summary>Bottom navigation bar (default).</summary>
    BottomBar = 0,

    /// <summary>Modal slide-in <see cref="NavigationDrawer"/> with top-bar hamburger trigger.</summary>
    Drawer = 1,
}

/// <summary>
/// Modal spring-animated slide-in navigation drawer hosted in a Pass-2 <see cref="StyleFlags.OverlayPortal"/>
/// with an explicit clickable backdrop scrim, <c>Escape</c>/Back dismissal, RTL-mirrored directional
/// horizontal swipe-to-dismiss with velocity-preserving spring handoff, <see cref="SafeAreaInsets"/>,
/// <see cref="AccessibilityRole.Dialog"/> + <see cref="AccessibilityStates.Modal"/> semantics, and
/// optional <see cref="AdaptiveDestination"/> / <see cref="ShellNavigationController"/> integration
/// (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("NavigationDrawer")]
public sealed class NavigationDrawer : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.NavigationDrawer;

    private const uint PortalKey = 0x4E44_5054u; // 'NDPT'
    private const uint ScrimKey = 0x4E44_5343u; // 'NDSC'
    private const uint PanelKey = 0x4E44_504Eu; // 'NDPN'
    private const uint ScrollKey = 0x4E44_5356u; // 'NDSV'
    private const uint SlideSpringKey = 0x4E44_5350u; // 'NDSP'
    private const uint DestKeySalt = 0x4E44_4453u; // 'NDDS'

    private const ushort CloseSlotId = 1;
    private const ushort ScrimSlotId = 2;
    private const ushort PanelDragSlotId = 3;
    private const ushort DestSlotBase = 100;
    private const int MaxDestinations = 64;

    private const float DragSlopPt = 8f;
    private const float DragSlopSq = DragSlopPt * DragSlopPt;
    private const float HorizontalDirectionRatio = 1.5f;
    private const float VelocityAlpha = 0.45f;
    private const float DismissFraction = 0.35f;
    private const float DismissVelocityPtPerSec = 420f;

    private static readonly SpringConfig DrawerSpring = new(stiffness: 340f, damping: 34f, mass: 1f, positionEpsilon: 0.004f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private ShellNavigationController? _observedShell;
    private bool _portalMounted;
    private bool _lastIsPhysicalLeft = true;
    private bool _panArmed;
    private bool _isDragging;
    private float _dragStartX;
    private float _dragStartY;
    private float _dragLastX;
    private long _dragLastTimestamp;
    private float _dragVelocityX;
    private float _dragProgress = 1f;
    private bool _justReleasedDrag;
    private float _releasedProgress;
    private float _releasedProgressVelocity;

    /// <summary>Controls whether the modal drawer is open (supports <c>@bind-IsOpen</c>).</summary>
    [Parameter]
    public bool IsOpen { get; set; }

    /// <summary>Zero-GC callback invoked when the drawer requests open/close state change (supports <c>@bind-IsOpen</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsOpenChanged { get; set; }

    /// <summary>Logical edge from which the drawer enters (default <see cref="DrawerEdge.Start"/>; mirrored in RTL).</summary>
    [Parameter]
    public DrawerEdge Side { get; set; } = DrawerEdge.Start;

    /// <summary>Drawer panel width in logical points (default <c>280 pt</c>).</summary>
    [Parameter]
    public float Width { get; set; } = 280f;

    /// <summary>When <c>true</c> (default), scrim click, <c>Escape</c>/Back, and horizontal swipe dismiss the drawer.</summary>
    [Parameter]
    public bool Dismissible { get; set; } = true;

    /// <summary>Optional header slot rendered at the top of the drawer panel.</summary>
    [Parameter]
    public RenderFragment Header { get; set; }

    /// <summary>Optional footer slot rendered at the bottom of the drawer panel.</summary>
    [Parameter]
    public RenderFragment Footer { get; set; }

    /// <summary>Custom body content rendered inside the drawer panel.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional ordered navigation destinations rendered inside a scrollable vertical list.</summary>
    [Parameter]
    public IReadOnlyList<AdaptiveDestination>? Destinations { get; set; }

    /// <summary>Currently active destination index when <see cref="Destinations"/> is supplied.</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked when a destination is tapped (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>Optional <see cref="ShellNavigationController"/> coordinated with <see cref="Destinations"/>.</summary>
    [Parameter]
    public ShellNavigationController? ShellController { get; set; }

    private bool _selectionGuardPending;

    /// <summary>
    /// Optional asynchronous destination-switch guard invoked when <see cref="ShellController"/> is unset;
    /// return <c>true</c> to allow switching to the requested index or <c>false</c> to stay put.
    /// </summary>
    [Parameter]
    public Func<int, ValueTask<bool>>? OnBeforeSelect { get; set; }

    /// <summary>Zero-GC callback invoked when the drawer is dismissed via scrim tap, <c>Escape</c>/Back, or swipe.</summary>
    [Parameter]
    public RaviaCallback OnDismiss { get; set; }

    /// <summary>Optional explicit accessibility label for the drawer dialog surface.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key attached to the drawer panel.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override applied to the drawer panel surface.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>NavigationDrawer.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Internal isolation flag set when mounted privately inside composite controls (e.g., <see cref="AdaptiveScaffold"/>).</summary>
    internal bool SuppressGlobalTargetStyle { get; set; }

    /// <summary>True while the drawer portal is mounted (including during exit spring motion).</summary>
    internal bool IsPortalMounted => _portalMounted;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedShell, ShellController);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        Observe(ref _observedShell, ShellController);
        if (IsOpen)
        {
            _portalMounted = true;
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _panArmed = false;
        _isDragging = false;
        _justReleasedDrag = false;
        _portalMounted = false;
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y))
        {
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (IsOpen)
        {
            _portalMounted = true;
        }

        if (!_portalMounted)
        {
            return;
        }

        bool isPhysicalLeft = (Side == DrawerEdge.Start) ^ b.IsRtl;
        _lastIsPhysicalLeft = isPhysicalLeft;

        SafeAreaInsets safe = _viewport.SafeArea;
        float panelBaseW = ResolveDrawerWidth();
        float maxViewportW = b.ViewportWidth > 0f ? MathF.Max(200f, b.ViewportWidth - 48f) : panelBaseW;
        float panelW = MathF.Min(panelBaseW, maxViewportW);

        bool exiting = !IsOpen;
        float progress;
        if (_isDragging && !exiting)
        {
            progress = Math.Clamp(_dragProgress, 0f, 1f);
            b.SetSpringValue(selfId, SlideSpringKey, progress, in DrawerSpring);
        }
        else
        {
            if (_justReleasedDrag)
            {
                _justReleasedDrag = false;
                b.SetSpringValue(selfId, SlideSpringKey, _releasedProgress, in DrawerSpring);
                if (MathF.Abs(_releasedProgressVelocity) > 0.01f)
                {
                    b.SetSpringVelocity(selfId, SlideSpringKey, _releasedProgressVelocity);
                }

                _releasedProgressVelocity = 0f;
            }

            progress = Math.Clamp(b.UseSpring(selfId, SlideSpringKey, IsOpen ? 1f : 0f, in DrawerSpring, out bool isAnimating), 0f, 1f);
            if (exiting && !isAnimating && progress <= 0.01f)
            {
                _portalMounted = false;
                return;
            }
        }

        Style portalStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
        };

        _ = b.OpenOverlay(
            in portalStyle,
            OverlayPlacement.ViewportCenter,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: !exiting,
            occludesPointer: !exiting,
            componentId: selfId.Value,
            stableKey: PortalKey,
            interaction: InteractionFlags.None,
            eventSlotId: exiting ? ElementNode.NoEventSlot : CloseSlotId);

        // Explicit clickable scrim filling the full-viewport portal behind the sliding panel.
        Style scrimStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = Edges.Zero,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ControlAccessibilityStyle.ResolveModalScrim(in _a11y, opacityScale: progress),
        };
        uint scrimIdx = b.OpenBox(
            in scrimStyle,
            selfId.Value,
            ScrimKey,
            !exiting && Dismissible ? InteractionFlags.Clickable : InteractionFlags.None,
            !exiting && Dismissible ? ScrimSlotId : ElementNode.NoEventSlot);
        b.SetAccessibilityLabel(scrimIdx, selfId.Value, ScrimKey, "Dismiss navigation drawer");
        b.CloseBox();

        float safeEdge = isPhysicalLeft ? safe.Left : safe.Right;
        float translateX = (isPhysicalLeft ? -1f : 1f) * (panelW + safeEdge) * (1f - progress);
        Edges panelInset = isPhysicalLeft
            ? new Edges(top: 0f, right: float.NaN, bottom: 0f, left: 0f)
            : new Edges(top: 0f, right: 0f, bottom: 0f, left: float.NaN);

        Style structuralPanel = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = panelInset,
            Width = Dimension.Px(panelW + safeEdge),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithPadding(Edges.All(12f))
            .WithShadows(new ShadowLayer(isPhysicalLeft ? 6f : -6f, 0f, 24f, 0f, ColorToken.FromTheme(ThemeColorId.Shadow)));

        bool hasSlide = MathF.Abs(translateX) > 0.1f;
        StyleOverride localStyle = Style;
        Style panelStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralPanel,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: !hasSlide,
            out StyleOverride resolved);
        panelStyle.Padding = new Edges(
            panelStyle.Padding.Top + safe.Top,
            panelStyle.Padding.Right + (isPhysicalLeft ? 0f : safe.Right),
            panelStyle.Padding.Bottom + safe.Bottom,
            panelStyle.Padding.Left + (isPhysicalLeft ? safe.Left : 0f));
        bool highContrast = ControlAccessibilityStyle.IsHighContrast(in _a11y);
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref panelStyle, in _a11y);

        if (hasSlide)
        {
            ControlRootStyleHelper.AttachComposedVisualEffect(ref b, ref panelStyle, in resolved, addTranslateX: translateX);
        }

        InteractionFlags panelFlags = exiting
            ? InteractionFlags.None
            : Dismissible
                ? InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.PointerMove
                : InteractionFlags.Clickable;
        uint panelIdx = b.OpenBox(
            in panelStyle,
            selfId.Value,
            PanelKey,
            panelFlags,
            exiting ? ElementNode.NoEventSlot : PanelDragSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, panelIdx, in resolved, clearPerSideBorders: highContrast);
        b.SetAccessibilityRole(panelIdx, selfId.Value, PanelKey, AccessibilityRole.Dialog);
        b.SetAccessibilityState(panelIdx, selfId.Value, PanelKey, AccessibilityStates.Modal);
        b.SetAccessibilityLabel(panelIdx, selfId.Value, PanelKey, !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : "Navigation drawer");
        b.SetTestId(panelIdx, selfId.Value, PanelKey, TestId);

        if (Header.HasValue)
        {
            Header.Invoke(ref b);
        }

        if (Destinations is { Count: > 0 })
        {
            Style listStyle = global::Ravia.Style.Default with
            {
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinHeight = Dimension.Px(0f),
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 4f,
            };
            uint listIdx = b.OpenScrollView(in listStyle, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, ScrollKey, InteractionFlags.Scrollable);
            b.SetAccessibilityRole(listIdx, selfId.Value, ScrollKey, AccessibilityRole.TabList);
            b.SetAccessibilityLabel(listIdx, selfId.Value, ScrollKey, !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : "Navigation");
            b.SetFocusScope(listIdx, selfId.Value, ScrollKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);
            RenderDestinationItems(ref b, selfId, exiting);
            b.CloseScrollView();
        }

        if (ChildContent.HasValue)
        {
            Style bodyStyle = global::Ravia.Style.Default with
            {
                FlexGrow = Destinations is { Count: > 0 } ? 0f : 1f,
                FlexShrink = 1f,
                MinHeight = Dimension.Px(0f),
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in bodyStyle);
            ChildContent.Invoke(ref b);
            b.CloseBox();
        }

        if (Footer.HasValue)
        {
            Footer.Invoke(ref b);
        }

        b.CloseBox(); // panel
        b.CloseOverlay();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId && e.Kind == UiEventKind.Close)
        {
            if (IsOpen && Dismissible)
            {
                DismissDrawer();
            }

            return;
        }

        if (slotId == ScrimSlotId && e.Kind == UiEventKind.Click)
        {
            if (IsOpen && Dismissible)
            {
                DismissDrawer();
            }

            return;
        }

        if (slotId == PanelDragSlotId)
        {
            HandlePanelDragEvent(in e);
            return;
        }

        if (e.Kind != UiEventKind.Click)
        {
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
            }
            else
            {
                if (!shell.IsTransitionPending)
                {
                    RunDeferredShellSelect(shell, index, popToRoot);
                }

                return;
            }
        }
        else if (index != SelectedIndex)
        {
            if (OnBeforeSelect is { } guard)
            {
                if (!_selectionGuardPending)
                {
                    RunDeferredBeforeSelect(guard, index);
                }

                return;
            }

            SelectedIndex = index;
            SelectedIndexChanged.Invoke(index);
        }

        if (IsOpen)
        {
            IsOpen = false;
            IsOpenChanged.Invoke(false);
            StateHasChanged();
        }
    }

    private void RunDeferredBeforeSelect(Func<int, ValueTask<bool>> guard, int index)
    {
        RunAsync(async () =>
        {
            _selectionGuardPending = true;
            try
            {
                if (await guard(index).ConfigureAwait(true))
                {
                    if (IsUnmounted)
                    {
                        return;
                    }

                    SelectedIndex = index;
                    SelectedIndexChanged.Invoke(index);
                    if (IsOpen)
                    {
                        IsOpen = false;
                        IsOpenChanged.Invoke(false);
                    }

                    StateHasChanged();
                }
            }
            finally
            {
                _selectionGuardPending = false;
            }
        });
    }

    private void HandlePanelDragEvent(in UiEvent e)
    {
        if (!IsOpen || !Dismissible)
        {
            if (e.Kind is UiEventKind.PointerUp or UiEventKind.PointerCancel)
            {
                _panArmed = false;
                _isDragging = false;
            }

            return;
        }

        float w = ResolveDrawerWidth();
        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _panArmed = true;
                _isDragging = false;
                _dragStartX = e.PointerX;
                _dragStartY = e.PointerY;
                _dragLastX = e.PointerX;
                _dragLastTimestamp = Stopwatch.GetTimestamp();
                _dragVelocityX = 0f;
                break;

            case UiEventKind.PointerMove:
                if (!_panArmed)
                {
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                double dt = (now - _dragLastTimestamp) / (double)Stopwatch.Frequency;
                float stepDx = e.PointerX - _dragLastX;
                if (dt > 0.004 && dt < 0.25 && double.IsFinite(dt))
                {
                    float instVx = (float)(stepDx / dt);
                    bool reversed = (_dragVelocityX > 0f && instVx < 0f) || (_dragVelocityX < 0f && instVx > 0f);
                    _dragVelocityX = reversed
                        ? instVx
                        : (_dragVelocityX * (1f - VelocityAlpha)) + (instVx * VelocityAlpha);
                }
                else if ((stepDx < 0f && _dragVelocityX > 0f) || (stepDx > 0f && _dragVelocityX < 0f))
                {
                    _dragVelocityX = 0f;
                }

                _dragLastX = e.PointerX;
                _dragLastTimestamp = now;

                float totalDx = e.PointerX - _dragStartX;
                float totalDy = e.PointerY - _dragStartY;
                if (!_isDragging)
                {
                    if ((totalDx * totalDx) + (totalDy * totalDy) < DragSlopSq)
                    {
                        return;
                    }

                    if (MathF.Abs(totalDx) <= MathF.Abs(totalDy) * HorizontalDirectionRatio)
                    {
                        // Vertical drag: disarm horizontal swipe so destination scrolling never fights.
                        _panArmed = false;
                        return;
                    }

                    _isDragging = true;
                }

                float dismissDist = _lastIsPhysicalLeft ? MathF.Max(0f, -totalDx) : MathF.Max(0f, totalDx);
                _dragProgress = Math.Clamp(1f - (dismissDist / w), 0f, 1f);
                StateHasChanged();
                break;

            case UiEventKind.PointerUp:
            case UiEventKind.PointerCancel:
                bool cancelled = e.Kind == UiEventKind.PointerCancel;
                _panArmed = false;
                if (!_isDragging)
                {
                    return;
                }

                float endDx = e.PointerX - _dragStartX;
                float endDist = _lastIsPhysicalLeft ? MathF.Max(0f, -endDx) : MathF.Max(0f, endDx);
                float endVel = _lastIsPhysicalLeft ? -_dragVelocityX : _dragVelocityX;
                float progress = Math.Clamp(1f - (endDist / w), 0f, 1f);

                _isDragging = false;
                _justReleasedDrag = true;
                _releasedProgress = progress;
                _releasedProgressVelocity = -endVel / w;

                if (!cancelled && (endDist >= w * DismissFraction || endVel >= DismissVelocityPtPerSec))
                {
                    DismissDrawer();
                }
                else
                {
                    StateHasChanged();
                }

                break;
        }
    }

    private void DismissDrawer()
    {
        IsOpen = false;
        IsOpenChanged.Invoke(false);
        OnDismiss.Invoke();
        StateHasChanged();
    }

    private float ResolveDrawerWidth() =>
        float.IsFinite(Width) && Width >= 180f ? Width : 280f;

    private void RenderDestinationItems(scoped ref FrameBuilder b, ComponentId selfId, bool exiting)
    {
        IReadOnlyList<AdaptiveDestination>? destinations = Destinations;
        if (destinations is null)
        {
            return;
        }

        int activeIndex = ShellController is { } shell ? shell.SelectedBranchIndex : SelectedIndex;
        int count = Math.Min(destinations.Count, MaxDestinations);
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);

        for (int i = 0; i < count; i++)
        {
            AdaptiveDestination dest = destinations[i];
            bool selected = i == activeIndex;
            uint key = RaviaKeys.Combine(DestKeySalt, (uint)(i + 1));
            ushort slotId = (ushort)(DestSlotBase + i);
            bool hovered = b.IsHovered(selfId.Value, key);
            bool focused = b.ShouldShowFocusRing(selfId.Value, key);

            Style itemStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(minH),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Padding = new Edges(6f, 10f, 6f, 10f),
                GapColumn = 10f,
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(selected ? ThemeColorId.AccentMuted : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent)),
                BorderWidth = focused ? 1.5f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                Flags = StyleFlags.RoleButton,
            };

            uint idx = b.OpenBox(
                in itemStyle,
                selfId.Value,
                key,
                exiting ? InteractionFlags.None : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                exiting ? ElementNode.NoEventSlot : slotId);
            b.SetAccessibilityRole(idx, selfId.Value, key, AccessibilityRole.Tab);
            b.SetAccessibilityLabel(idx, selfId.Value, key, dest.Label);
            b.SetAccessibilityState(idx, selfId.Value, key, selected ? AccessibilityStates.Selected : AccessibilityStates.None);

            ThemeColorId fg = selected ? ThemeColorId.BadgeText : ThemeColorId.TextSecondary;
            RaviaIcon icon = selected && dest.SelectedIcon.HasValue ? dest.SelectedIcon.Value : dest.Icon;
            Style icStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(18f),
                Height = Dimension.Px(18f),
                TextColor = ColorToken.FromTheme(fg),
                FlexShrink = 0f,
            };
            _ = b.Icon(in icStyle, icon);

            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = selected ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(fg),
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in lblStyle, $"{dest.Label}");
            b.CloseBox();
        }
    }

    private void RunDeferredShellSelect(ShellNavigationController shell, int index, bool popToRoot)
    {
        RunAsync(async () =>
        {
            if (await shell.TrySelectBranchAsync(index, popToRoot).ConfigureAwait(true))
            {
                if (IsUnmounted)
                {
                    return;
                }

                if (!popToRoot)
                {
                    SelectedIndexChanged.Invoke(index);
                }

                if (IsOpen)
                {
                    IsOpen = false;
                    IsOpenChanged.Invoke(false);
                    StateHasChanged();
                }
            }
        });
    }
}
