namespace Ravia.Controls;

/// <summary>
/// Immutable action entry rendered inside <see cref="Menu"/>, with optional cascading
/// <see cref="SubItems"/> for nested submenus.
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
    bool IsSeparator = false)
{
    /// <summary>Optional nested child menu items rendered in a cascading submenu portal.</summary>
    public IReadOnlyList<RaviaMenuItem>? SubItems { get; init; }

    /// <summary>Convenience constructor creating a menu item with nested <paramref name="subItems"/>.</summary>
    public RaviaMenuItem(
        string id,
        string label,
        RaviaIcon? icon,
        string? shortcut,
        bool isDisabled,
        bool isDestructive,
        bool isSeparator,
        IReadOnlyList<RaviaMenuItem>? subItems)
        : this(id, label, icon, shortcut, isDisabled, isDestructive, isSeparator)
    {
        SubItems = subItems;
    }

    /// <summary>True when this item opens a non-empty cascading submenu.</summary>
    internal bool HasSubItems => !IsSeparator && SubItems is { Count: > 0 };
}

/// <summary>
/// Anchored popup/context menu built on <see cref="StyleFlags.OverlayPortal"/> with viewport auto-flip,
/// <see cref="AnimatedPresence"/> scale-fade motion, cascading nested submenus (<see cref="RaviaMenuItem.SubItems"/>),
/// keyboard <c>Up</c>/<c>Down</c>/<c>Left</c>/<c>Right</c>/<c>Home</c>/<c>End</c>/<c>Enter</c>/<c>Escape</c>
/// navigation with RTL mirroring, and <see cref="InputModality"/>-aware touch sizing (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Menu")]
public sealed partial class Menu : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Menu;

    private const uint PortalKey = 0x4D45_4E55u; // 'MENU'
    private const uint SubmenuPortalKeySalt = 0x4D4E_5350u; // 'MNSP'
    private const uint PresenceCallSiteId = 1u;
    private const uint ItemKeySalt = 0x4D4E_4954u; // 'MNIT'
    private const ushort CloseSlotId = 1;
    private const ushort ItemSlotId = 2;
    private const ushort SubmenuCloseSlotBase = 10;
    private const int MaxMenuItems = 128;
    private const int MaxSubmenuDepth = 4;

    private static readonly RenderFragmentDelegate s_renderMenuBodyThunk = static (owner, ref b, ownerId, _) =>
        ((Menu)owner).RenderMenuSurface(ref b, ownerId);

    private static readonly RaviaCallbackDelegate s_onExitCompleteThunk = static owner =>
        ((Menu)owner).OnMenuExitComplete();

    private readonly RaviaCallback _exitCallback;
    private readonly int[] _openPath = new int[MaxSubmenuDepth];
    private readonly int[] _highlightedIndices = new int[MaxSubmenuDepth];
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private bool _portalMounted;
    private bool _wasOpen;
    private int _activeDepth;
    private bool _lastIsRtl;

    /// <summary>Creates a <see cref="Menu"/> component.</summary>
    public Menu()
    {
        _exitCallback = new RaviaCallback(this, s_onExitCompleteThunk);
        ResetSubmenuState();
    }

    /// <summary>Controls whether the menu popover is open.</summary>
    [Parameter]
    public bool IsOpen { get; set; }

    /// <summary>Zero-GC callback invoked when the menu requests open/close state change (supports <c>@bind-IsOpen</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsOpenChanged { get; set; }

    /// <summary>Ordered menu action entries (each may carry nested <see cref="RaviaMenuItem.SubItems"/>).</summary>
    [Parameter]
    public IReadOnlyList<RaviaMenuItem>? Items { get; set; }

    /// <summary>Zero-GC callback invoked with <see cref="RaviaMenuItem.Id"/> when a leaf item is chosen.</summary>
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

    /// <summary>Optional named style variant selector matched against stylesheet <c>Menu.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key attached to the open menu portal surface.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Current keyboard-highlighted menu item index at the active depth (or <c>-1</c> when none).</summary>
    public int HighlightedIndex => _highlightedIndices[_activeDepth];

    /// <summary>Active cascading submenu depth (<c>0</c> = root menu, <c>1..3</c> = nested submenus).</summary>
    public int ActiveDepth => _activeDepth;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (IsOpen)
        {
            if (!_wasOpen)
            {
                ResetSubmenuState();
            }

            _portalMounted = true;
            int itemCount = Items?.Count ?? 0;
            if (_highlightedIndices[0] < 0 || _highlightedIndices[0] >= itemCount)
            {
                _highlightedIndices[0] = FindFirstEnabledIndex(Items);
            }
        }

        _wasOpen = IsOpen;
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
        _lastIsRtl = b.IsRtl;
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
            b.SetAccessibilityRole(portalIdx, selfId.Value, PortalKey, AccessibilityRole.Popover);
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
                ResetSubmenuState();
                IsOpenChanged.Invoke(false);
                OnDismiss.Invoke();
            }

            return;
        }

        if (slotId > SubmenuCloseSlotBase && slotId < SubmenuCloseSlotBase + MaxSubmenuDepth && e.Kind == UiEventKind.Close)
        {
            int closedDepth = slotId - SubmenuCloseSlotBase;
            PopSubmenuToDepth(closedDepth - 1);
            return;
        }

        if (slotId != ItemSlotId)
        {
            return;
        }

        UnpackItemKey(e.StableKey, out int depth, out int itemIndex);
        IReadOnlyList<RaviaMenuItem>? items = GetItemsAtDepth(depth);
        if (items is null || (uint)itemIndex >= (uint)items.Count)
        {
            return;
        }

        if (e.Kind == UiEventKind.PointerEnter)
        {
            HandleItemHover(depth, itemIndex, items[itemIndex]);
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            RaviaMenuItem focusedItem = items[itemIndex];
            if (!focusedItem.IsDisabled && !focusedItem.IsSeparator)
            {
                if (_activeDepth == depth && _highlightedIndices[depth] != itemIndex)
                {
                    _highlightedIndices[depth] = itemIndex;
                    StateHasChanged();
                }
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            HandleMenuKeyDown((KeyCode)e.KeyCode);
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            HandleItemClick(depth, itemIndex, in e);
        }
    }

    private void OnMenuExitComplete()
    {
        if (IsOpen)
        {
            return;
        }

        _portalMounted = false;
        ResetSubmenuState();
        OnExitComplete.Invoke();
        StateHasChanged();
    }

    private void ResetSubmenuState()
    {
        _activeDepth = 0;
        for (int i = 0; i < MaxSubmenuDepth; i++)
        {
            _openPath[i] = -1;
            _highlightedIndices[i] = -1;
        }
    }

    private static uint PackItemKey(int depth, int itemIndex) =>
        ItemKeySalt ^ (((uint)(depth & 0xF) << 12) | (uint)((itemIndex + 1) & 0xFFF));

    private static void UnpackItemKey(uint stableKey, out int depth, out int itemIndex)
    {
        uint raw = stableKey ^ ItemKeySalt;
        depth = (int)((raw >> 12) & 0xF);
        itemIndex = (int)(raw & 0xFFF) - 1;
    }
}
