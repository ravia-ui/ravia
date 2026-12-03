namespace Ravia.Controls;

/// <summary>
/// Immutable action entry rendered inside <see cref="Menu"/>.
/// </summary>
/// <param name="Id">Stable action identifier passed to <see cref="Menu.OnSelect"/>.</param>
/// <param name="Label">Visible action label.</param>
/// <param name="Icon">Optional leading monochrome icon.</param>
/// <param name="Shortcut">Optional trailing keyboard shortcut hint (e.g., <c>"⌘D"</c>).</param>
/// <param name="IsDisabled">When <c>true</c>, item cannot be focused or selected.</param>
/// <param name="IsDestructive">When <c>true</c>, tints icon and label with <see cref="ThemeColorId.Danger"/>.</param>
/// <param name="IsSeparator">When <c>true</c>, renders a 1px horizontal divider instead of an action row.</param>
public readonly record struct RaviaMenuItem(
    string Id,
    string Label,
    RaviaIcon? Icon = null,
    string? Shortcut = null,
    bool IsDisabled = false,
    bool IsDestructive = false,
    bool IsSeparator = false);

/// <summary>
/// Anchored popup/context menu built on <see cref="StyleFlags.OverlayPortal"/> with viewport auto-flip,
/// <see cref="AnimatedPresence"/> scale-fade motion, keyboard <c>Up</c>/<c>Down</c>/<c>Home</c>/<c>End</c>/<c>Enter</c>/<c>Escape</c>
/// navigation, and <see cref="InputModality"/>-aware touch sizing (0 B steady-state GC).
/// </summary>
public sealed class Menu : RaviaComponent
{
    private const uint PortalKey = 0x4D45_4E55u; // 'MENU'
    private const uint PresenceCallSiteId = 1u;
    private const uint ItemKeySalt = 0x4D4E_4954u; // 'MNIT'
    private const ushort CloseSlotId = 1;
    private const ushort ItemSlotBase = 100;
    private const int MaxMenuItems = 128;

    private static readonly RenderFragmentDelegate s_renderMenuBodyThunk = static (owner, ref b, ownerId, _) =>
        ((Menu)owner).RenderMenuSurface(ref b, ownerId);

    private static readonly RaviaCallbackDelegate s_onExitCompleteThunk = static owner =>
        ((Menu)owner).OnMenuExitComplete();

    private readonly RaviaCallback _exitCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private bool _portalMounted;
    private int _highlightedIndex = -1;

    /// <summary>Creates a <see cref="Menu"/> component.</summary>
    public Menu()
    {
        _exitCallback = new RaviaCallback(this, s_onExitCompleteThunk);
    }

    /// <summary>Controls whether the menu popover is open.</summary>
    [Parameter]
    public bool IsOpen { get; set; }

    /// <summary>Zero-GC callback invoked when the menu requests open/close state change (supports <c>@bind-IsOpen</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsOpenChanged { get; set; }

    /// <summary>Ordered menu action entries.</summary>
    [Parameter]
    public IReadOnlyList<RaviaMenuItem>? Items { get; set; }

    /// <summary>Zero-GC callback invoked with <see cref="RaviaMenuItem.Id"/> when an item is chosen.</summary>
    [Parameter]
    public RaviaCallback<string> OnSelect { get; set; }

    /// <summary>
    /// Zero-GC callback invoked strictly when the menu is dismissed via outside click, <c>Escape</c>, or Back
    /// (never fired when an item is clicked or activated via <see cref="OnSelect"/>).
    /// </summary>
    [Parameter]
    public RaviaCallback OnDismiss { get; set; }

    /// <summary>Zero-GC callback invoked once the menu's <see cref="AnimatedPresence"/> exit transition finishes.</summary>
    [Parameter]
    public RaviaCallback OnExitComplete { get; set; }

    /// <summary>Optional logical viewport X coordinate for pointer-anchored context menus (<see cref="OverlayPlacement.ViewportPoint"/>).</summary>
    [Parameter]
    public float? AnchorX { get; set; }

    /// <summary>Optional logical viewport Y coordinate for pointer-anchored context menus (<see cref="OverlayPlacement.ViewportPoint"/>).</summary>
    [Parameter]
    public float? AnchorY { get; set; }

    /// <summary>Trigger element that anchors the menu popover.</summary>
    [Parameter]
    public RenderFragment Trigger { get; set; }

    /// <summary>Implicit child content fallback used as the trigger when <see cref="Trigger"/> is unset.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Preferred anchor placement with automatic viewport edge flipping (default <see cref="OverlayPlacement.BottomStart"/>).</summary>
    [Parameter]
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomStart;

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key attached to the open menu portal surface.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Current keyboard-highlighted menu item index (or <c>-1</c> when none).</summary>
    public int HighlightedIndex => _highlightedIndex;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (IsOpen)
        {
            _portalMounted = true;
            if (_highlightedIndex < 0)
            {
                _highlightedIndex = FindFirstEnabledIndex();
            }
        }
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        bool useViewportPoint = AnchorX.HasValue && AnchorY.HasValue;
        bool emitAnchorBox = !useViewportPoint || Trigger.HasValue || ChildContent.HasValue;

        if (emitAnchorBox)
        {
            Style anchorStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenBox(in anchorStyle);

            if (Trigger.HasValue)
            {
                Trigger.Invoke(ref b);
            }
            else if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        if (IsOpen)
        {
            _portalMounted = true;
        }

        if (_portalMounted)
        {
            bool exiting = !IsOpen;
            Style portalStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
            };

            OverlayPlacement effectivePlacement = Placement;
            short offsetPx = 6;
            if (useViewportPoint)
            {
                float px = float.IsFinite(AnchorX!.Value) ? AnchorX.Value : 0f;
                float py = float.IsFinite(AnchorY!.Value) ? AnchorY.Value : 0f;
                portalStyle.Inset = new Edges(top: py, right: float.NaN, bottom: float.NaN, left: px);
                effectivePlacement = OverlayPlacement.ViewportPoint;
                offsetPx = 2;
            }

            // Clear occlusion, focus trap, outside-click dismissal, and eventSlotId during exit animation.
            uint portalIdx = b.OpenOverlay(
                in portalStyle,
                effectivePlacement,
                offsetPx: offsetPx,
                dismissOnOutsideClick: !exiting,
                trapFocus: !exiting,
                occludesPointer: !exiting,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: exiting ? ElementNode.NoEventSlot : CloseSlotId);
            b.SetTestId(portalIdx, selfId.Value, PortalKey, TestId);

            if (!b.TryGetChild(selfId, PresenceCallSiteId, 0u, out AnimatedPresence? presence, out ComponentId presenceId))
            {
                presence = new AnimatedPresence();
                presenceId = b.MountChild(selfId, PresenceCallSiteId, 0u, presence);
            }

            bool changed = false;
            if (presence.Visible != IsOpen)
            {
                presence.Visible = IsOpen;
                changed = true;
            }

            if (!presence.Enter.Equals(PresenceTransition.ScaleFade))
            {
                presence.Enter = PresenceTransition.ScaleFade;
                changed = true;
            }

            if (!presence.Exit.Equals(PresenceTransition.ScaleFade))
            {
                presence.Exit = PresenceTransition.ScaleFade;
                changed = true;
            }

            if (presence.OnExitComplete != _exitCallback)
            {
                presence.OnExitComplete = _exitCallback;
                changed = true;
            }

            var fragment = new RenderFragment(this, selfId, s_renderMenuBodyThunk);
            if (presence.ChildContent != fragment)
            {
                presence.ChildContent = fragment;
                changed = true;
            }

            b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
            b.CloseOverlay();
        }

        if (emitAnchorBox)
        {
            b.CloseBox();
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId && e.Kind == UiEventKind.Close)
        {
            if (IsOpen)
            {
                IsOpenChanged.Invoke(false);
                OnDismiss.Invoke();
            }

            return;
        }

        int itemIndex = slotId - ItemSlotBase;
        IReadOnlyList<RaviaMenuItem>? items = Items;
        if (items is null || (uint)itemIndex >= (uint)items.Count)
        {
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            RaviaMenuItem focusedItem = items[itemIndex];
            if (!focusedItem.IsDisabled && !focusedItem.IsSeparator && _highlightedIndex != itemIndex)
            {
                _highlightedIndex = itemIndex;
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Down)
            {
                MoveHighlight(+1);
            }
            else if (key == KeyCode.Up)
            {
                MoveHighlight(-1);
            }
            else if (key == KeyCode.Home)
            {
                _highlightedIndex = FindFirstEnabledIndex();
                StateHasChanged();
            }
            else if (key == KeyCode.End)
            {
                _highlightedIndex = FindLastEnabledIndex();
                StateHasChanged();
            }

            // Enter / Space activation is handled strictly in UiEventKind.Click below so InteractionController's
            // dual KeyDown + Click dispatch never double-invokes OnSelect.
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            // If Enter/Space was pressed on a focused menu item after arrow-key navigation, activate the highlighted item.
            int effectiveIndex = (e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) &&
                _highlightedIndex >= 0 &&
                _highlightedIndex < items.Count
                ? _highlightedIndex
                : itemIndex;
            RaviaMenuItem item = items[effectiveIndex];
            if (!item.IsDisabled && !item.IsSeparator)
            {
                IsOpenChanged.Invoke(false);
                OnSelect.Invoke(item.Id);
            }
        }
    }

    private void OnMenuExitComplete()
    {
        if (IsOpen)
        {
            return;
        }

        _portalMounted = false;
        _highlightedIndex = -1;
        OnExitComplete.Invoke();
        StateHasChanged();
    }

    private void RenderMenuSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style surfaceStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(196f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Padding = new Edges(6f, 6f, 6f, 6f),
            GapRow = 2f,
            ShadowBlur = 18f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        Style.ApplyTo(ref surfaceStyle);
        _ = b.OpenBox(in surfaceStyle);

        IReadOnlyList<RaviaMenuItem>? items = Items;
        if (items is not null)
        {
            int count = Math.Min(items.Count, MaxMenuItems);
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);

            for (int i = 0; i < count; i++)
            {
                RaviaMenuItem item = items[i];
                if (item.IsSeparator)
                {
                    Style sep = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Percent(100f),
                        Height = Dimension.Px(1f),
                        Margin = new Edges(4f, 4f, 4f, 4f),
                        Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                    };
                    _ = b.Box(in sep);
                    continue;
                }

                uint key = RaviaKeys.Combine(ItemKeySalt, (uint)(i + 1));
                ushort slotId = (ushort)(ItemSlotBase + i);
                bool hovered = !item.IsDisabled && b.IsHovered(selfId.Value, key);
                bool focused = !item.IsDisabled && b.IsFocused(selfId.Value, key);
                bool showFocusRing = !item.IsDisabled && b.ShouldShowFocusRing(selfId.Value, key);
                bool highlighted = !item.IsDisabled && (i == _highlightedIndex || hovered || focused);

                ThemeColorId fg = item.IsDisabled
                    ? ThemeColorId.TextMuted
                    : item.IsDestructive
                        ? ThemeColorId.Danger
                        : ThemeColorId.TextPrimary;

                Style rowStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    MinHeight = Dimension.Px(rowMinH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Padding = new Edges(6f, 10f, 6f, 10f),
                    GapColumn = 10f,
                    BorderRadius = Corners.All(6f),
                    Background = ColorToken.FromTheme(highlighted ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                    BorderWidth = showFocusRing ? 1f : 0f,
                    BorderColor = showFocusRing ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                    Flags = StyleFlags.RoleButton,
                };

                InteractionFlags flags = item.IsDisabled
                    ? InteractionFlags.None
                    : InteractionFlags.Clickable |
                      InteractionFlags.Hoverable |
                      InteractionFlags.Focusable |
                      InteractionFlags.KeyInput |
                      InteractionFlags.Ripple;

                uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, key, flags, item.IsDisabled ? ElementNode.NoEventSlot : slotId);
                b.SetAccessibilityLabel(rowIdx, selfId.Value, key, item.Label);

                if (item.Icon.HasValue)
                {
                    Style iconStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(16f),
                        Height = Dimension.Px(16f),
                        TextColor = ColorToken.FromTheme(fg),
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in iconStyle, item.Icon.Value);
                }

                Style labelStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = 500,
                    TextColor = ColorToken.FromTheme(fg),
                    FlexGrow = 1f,
                    FlexShrink = 1f,
                    MinWidth = Dimension.Px(0f),
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in labelStyle, $"{item.Label}");

                if (!string.IsNullOrEmpty(item.Shortcut))
                {
                    Style scStyle = global::Ravia.Style.Default with
                    {
                        FontSize = 11f,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                        FlexShrink = 0f,
                        Flags = StyleFlags.TextNoWrap,
                    };
                    _ = b.Text(in scStyle, $"{item.Shortcut}");
                }

                b.CloseBox();
            }
        }

        b.CloseBox();
    }

    private void MoveHighlight(int delta)
    {
        IReadOnlyList<RaviaMenuItem>? items = Items;
        if (items is null || items.Count == 0)
        {
            return;
        }

        int count = Math.Min(items.Count, MaxMenuItems);
        int start = _highlightedIndex;
        for (int step = 0; step < count; step++)
        {
            int idx = start < 0
                ? (delta > 0 ? 0 : count - 1)
                : ((start + delta + count) % count);
            start = idx;
            RaviaMenuItem candidate = items[idx];
            if (!candidate.IsSeparator && !candidate.IsDisabled)
            {
                _highlightedIndex = idx;
                StateHasChanged();
                return;
            }
        }
    }

    private int FindFirstEnabledIndex()
    {
        IReadOnlyList<RaviaMenuItem>? items = Items;
        if (items is null)
        {
            return -1;
        }

        int count = Math.Min(items.Count, MaxMenuItems);
        for (int i = 0; i < count; i++)
        {
            if (!items[i].IsSeparator && !items[i].IsDisabled)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindLastEnabledIndex()
    {
        IReadOnlyList<RaviaMenuItem>? items = Items;
        if (items is null)
        {
            return -1;
        }

        int count = Math.Min(items.Count, MaxMenuItems);
        for (int i = count - 1; i >= 0; i--)
        {
            if (!items[i].IsSeparator && !items[i].IsDisabled)
            {
                return i;
            }
        }

        return -1;
    }
}
