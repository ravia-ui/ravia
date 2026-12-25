namespace Ravia.Controls;

/// <summary>
/// Unconstrained generic single-select picker with zero-boxing <see cref="EqualityComparer{T}.Default"/>
/// comparisons, optional <see cref="HasValue"/>/<see cref="Clearable"/> support for non-nullable value types,
/// virtualized anchored dropdown popover on <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>,
/// and adaptive bottom sheet on <see cref="WindowSizeClass.Compact"/> (0 B steady-state GC, Hot Reload <c>ENC0021</c>-safe).
/// </summary>
/// <typeparam name="TItem">Item model type (unconstrained; supports enums, structs, and reference types without boxing).</typeparam>
[RaviaStyleTarget("ComboBox")]
public sealed partial class ComboBox<TItem> : RaviaComponent, IPopupSurfaceOwner, IShortcutHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ComboBox;

    private const uint TriggerKey = 0x4342_5452u; // 'CBTR'
    private const uint ClearBtnKey = 0x4342_434Cu; // 'CBCL'
    private const uint PortalKey = 0x4342_5054u; // 'CBPT'
    private const uint SurfaceScopeKey = 0x4342_5343u; // 'CBSC'
    private const uint SearchInputKey = 0x4342_5352u; // 'CBSR'
    private const uint ScrollKey = 0x4342_5356u; // 'CBSV'
    private const uint VirtualizeKey = 0x4342_5652u; // 'CBVR'
    private const uint ChevronSpringKey = 0x4342_4348u; // 'CBCH'
    private const uint OptionKeySalt = 0x4342_4F50u; // 'CBOP'
    private const uint PresenceCallSiteId = 1u;

    private const ushort TriggerSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;
    private const ushort SearchInputSlotId = 4;
    private const ushort OptionSlotId = 5;

    private readonly RaviaCallback _exitCallback;
    private readonly FilteredIndexBuffer _filtered = new();
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private bool _isOpen;
    private bool _portalMounted;
    private bool _sheetOpen;
    private int _highlightedFilteredIndex = -1;
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;

    /// <summary>Creates a <see cref="ComboBox{TItem}"/> control.</summary>
    public ComboBox()
    {
        _exitCallback = new RaviaCallback(this, PickerThunks.OnPopupExitCompleteThunk);
    }

    /// <summary>Ordered selectable items.</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Currently selected item (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public TItem Value { get; set; } = default!;

    /// <summary>Zero-GC callback invoked when selection changes or clears (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<TItem> ValueChanged { get; set; }

    /// <summary>
    /// Optional explicit selection flag for non-nullable value types where <c>default(TItem)</c> is a valid
    /// selectable item in <see cref="Items"/>.
    /// </summary>
    [Parameter]
    public bool? HasValue { get; set; }

    /// <summary>When <c>true</c>, renders a sibling clear (<c>×</c>) button whenever an item is selected.</summary>
    [Parameter]
    public bool Clearable { get; set; }

    /// <summary>Zero-GC callback invoked when the clear (<c>×</c>) button clears the selection.</summary>
    [Parameter]
    public RaviaCallback OnClear { get; set; }

    /// <summary>Extracts the primary display text for each item (defaults to <c>item?.ToString()</c>).</summary>
    [Parameter]
    public Func<TItem, string>? ItemTextSelector { get; set; }

    /// <summary>Optional secondary description text selector for each item.</summary>
    [Parameter]
    public Func<TItem, string?>? ItemDescriptionSelector { get; set; }

    /// <summary>Optional custom item template rendered inside each dropdown row.</summary>
    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    /// <summary>When <c>true</c>, displays a zero-GC filter input inside the dropdown/sheet.</summary>
    [Parameter]
    public bool Searchable { get; set; }

    /// <summary>Placeholder text displayed when no item is selected.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>When <c>true</c>, disables interaction and dims the trigger.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Preferred popover anchor placement (default <see cref="OverlayPlacement.BottomStart"/>).</summary>
    [Parameter]
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomStart;

    /// <summary>Adaptive presentation mode (default <see cref="PickerPresentationMode.Auto"/>).</summary>
    [Parameter]
    public PickerPresentationMode Presentation { get; set; } = PickerPresentationMode.Auto;

    /// <summary>Maximum dropdown scroll height in logical points (default <c>260 pt</c>).</summary>
    [Parameter]
    public float MaxDropdownHeight { get; set; } = 260f;

    /// <summary>Optional title used when opened in adaptive Compact sheet mode.</summary>
    [Parameter]
    public string? SheetTitle { get; set; }

    /// <summary>Optional explicit accessibility label for the combo box trigger.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>True when the dropdown popover or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

    /// <summary>Current keyboard-highlighted source index in <see cref="Items"/> (or <c>-1</c>).</summary>
    public int HighlightedIndex =>
        (uint)_highlightedFilteredIndex < (uint)_filtered.Count
            ? _filtered[_highlightedFilteredIndex]
            : -1;

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _filtered.Clear();
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo nextVp) && !_viewport.Equals(nextVp))
        {
            _viewport = nextVp;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out IOverlayService? nextOv) && !ReferenceEquals(_overlayService, nextOv))
        {
            _overlayService = nextOv;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        bool hasSelected = ResolveHasValue();
        bool showClear = Clearable && !Disabled && hasSelected;

        InteractionState trigInteraction = Disabled ? default : b.GetInteraction(TriggerKey);
        bool hovered = trigInteraction.IsHovered;
        bool focused = trigInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in trigInteraction, Disabled);

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 4f,
            MinWidth = Dimension.Px(140f),
        };
        StyleOverride visualOuter = StyleOverride.None;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualOuter,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolvedOuter);

        if (Disabled)
        {
            if (_isOpen)
            {
                _isOpen = false;
            }

            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolvedOuter);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolvedOuter);

        Style triggerStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            Padding = new Edges(6f, 12f, 6f, 12f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            BorderWidth = focused || IsOpen ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(focused || IsOpen ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
        };
        ControlRootStyleHelper.StripUnstyledTriggerChrome(ref triggerStyle, Unstyled, focused || IsOpen);

        InteractionFlags triggerFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable |
              InteractionFlags.Hoverable |
              InteractionFlags.Focusable |
              InteractionFlags.KeyInput |
              InteractionFlags.Ripple;

        uint triggerIdx = b.OpenBox(
            in triggerStyle,
            selfId.Value,
            TriggerKey,
            triggerFlags,
            Disabled ? ElementNode.NoEventSlot : TriggerSlotId);
        b.SetAccessibilityRole(triggerIdx, selfId.Value, TriggerKey, AccessibilityRole.ComboBox);
        b.SetAccessibilityState(
            triggerIdx,
            selfId.Value,
            TriggerKey,
            (Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None) |
            (IsOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed));
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(triggerIdx, selfId.Value, TriggerKey, AriaLabel);
        }

        b.SetTestId(triggerIdx, selfId.Value, TriggerKey, TestId);

        string displayLabel = hasSelected ? GetItemText(Value) : (Placeholder ?? "Select...");
        if (hasSelected)
        {
            Span<byte> valBuf = stackalloc byte[128];
            int valLen = PickerThunks.EncodeUtf8Prefix(displayLabel, valBuf);
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, valBuf[..valLen]);
        }
        else
        {
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, ReadOnlySpan<byte>.Empty);
        }

        Style txtStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(hasSelected ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        _ = b.Text(in txtStyle, $"{displayLabel}");

        float chevAngle = b.UseSpring(selfId, ChevronSpringKey, IsOpen ? MathF.PI : 0f, in PickerThunks.ChevronSpring, out _);
        Style chevStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            FlexShrink = 0f,
        };
        if (MathF.Abs(chevAngle) > 0.005f)
        {
            var chevFx = new VisualEffect(0f, 0f, 1f, 1f, 1f, chevAngle, 0.5f, 0.5f);
            b.AttachVisualEffect(ref chevStyle, in chevFx);
        }

        _ = b.Icon(in chevStyle, RaviaIcon.ChevronDown);

        if (_portalMounted)
        {
            bool exiting = !_isOpen;
            Style portalStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
            };
            _ = b.OpenOverlay(
                in portalStyle,
                Placement,
                offsetPx: 6,
                dismissOnOutsideClick: !exiting,
                trapFocus: !exiting,
                occludesPointer: !exiting,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: exiting ? ElementNode.NoEventSlot : CloseSlotId);

            PickerThunks.RenderPopupPresence(ref b, this, selfId, PresenceCallSiteId, _isOpen, in _exitCallback);
            b.CloseOverlay();
        }

        b.CloseBox(); // trigger

        if (showClear)
        {
            RenderClearButton(ref b, selfId, minH);
        }

        b.CloseBox(); // outer
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId && e.Kind == UiEventKind.Close)
        {
            ClosePopover();
            return;
        }

        if (Disabled)
        {
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            ClearSelection();
            return;
        }

        if (slotId == TriggerSlotId)
        {
            if (e.Kind == UiEventKind.Click)
            {
                if (_isOpen)
                {
                    ClosePopover();
                }
                else
                {
                    OpenPicker();
                }
            }
            else if (e.Kind == UiEventKind.KeyDown &&
                     (KeyCode)e.KeyCode is KeyCode.Down or KeyCode.Up &&
                     !IsOpen)
            {
                OpenPicker();
            }

            return;
        }

        if (slotId == SearchInputSlotId)
        {
            HandleSearchEvent(in e);
            return;
        }

        if (slotId == OptionSlotId)
        {
            HandleOptionEvent(in e);
        }
    }

    private void ClearSelection()
    {
        ClosePopover();
        Value = default!;
        ValueChanged.Invoke(default!);
        OnClear.Invoke();
        StateHasChanged();
    }

    private bool ResolveHasValue()
    {
        if (HasValue.HasValue)
        {
            return HasValue.Value;
        }

        return !EqualityComparer<TItem>.Default.Equals(Value, default!);
    }

    private string GetItemText(TItem item)
    {
        if (ItemTextSelector is { } sel)
        {
            return sel(item) ?? string.Empty;
        }

        return item?.ToString() ?? string.Empty;
    }

    private string? GetItemDescription(TItem item) =>
        ItemDescriptionSelector is { } sel ? sel(item) : null;

    private int FindSelectedSourceIndex()
    {
        IReadOnlyList<TItem>? items = Items;
        if (items is null || !ResolveHasValue())
        {
            return -1;
        }

        EqualityComparer<TItem> comparer = EqualityComparer<TItem>.Default;
        for (int i = 0; i < items.Count; i++)
        {
            if (comparer.Equals(items[i], Value))
            {
                return i;
            }
        }

        return -1;
    }

    private void RenderClearButton(scoped ref FrameBuilder b, ComponentId selfId, float minH)
    {
        float clearSize = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        bool clearHover = b.IsHovered(selfId.Value, ClearBtnKey);
        bool clearFocus = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
        Style clearStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(clearSize),
            Height = Dimension.Px(minH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(clearHover ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            BorderWidth = clearFocus ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(clearFocus ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        uint clearIdx = b.OpenBox(
            in clearStyle,
            selfId.Value,
            ClearBtnKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            ClearSlotId);
        b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear selection");
        Style xIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Icon(in xIcon, RaviaIcon.Close);
        b.CloseBox();
    }
}
