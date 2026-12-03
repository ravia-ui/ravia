namespace Ravia.Controls;

/// <summary>
/// Adaptive selection control rendering an anchored <see cref="StyleFlags.OverlayPortal"/> popover with
/// <see cref="AnimatedPresence"/> motion on <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>
/// and an adaptive modal bottom sheet via cascaded <see cref="IOverlayService"/> on
/// <see cref="WindowSizeClass.Compact"/> (0 B steady-state GC).
/// </summary>
public sealed class Select : RaviaComponent
{
    private const uint TriggerKey = 0x5345_4C54u; // 'SELT'
    private const uint ClearBtnKey = 0x5345_4C43u; // 'SELC'
    private const uint PortalKey = 0x5345_4C50u; // 'SELP'
    private const uint SearchInputKey = 0x5345_4C53u; // 'SELS'
    private const uint ScrollKey = 0x5345_4C56u; // 'SELV'
    private const uint ChevronSpringKey = 0x5345_4348u; // 'SECH'
    private const uint OptionKeySalt = 0x534C_4F50u; // 'SLOP'
    private const uint PresenceCallSiteId = 1u;

    private const ushort TriggerSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;
    private const ushort SearchInputSlotId = 4;
    private const ushort OptionSlotId = 5;

    private static readonly SpringConfig ChevronSpring = new(stiffness: 420f, damping: 32f, mass: 1f, positionEpsilon: 0.01f);

    private static readonly RenderFragmentDelegate s_renderPopoverThunk = static (owner, ref b, ownerId, _) =>
        ((Select)owner).RenderPopoverSurface(ref b, ownerId);

    private static readonly RaviaCallbackDelegate s_onExitCompleteThunk = static owner =>
        ((Select)owner).OnPopoverExitComplete();

    private readonly RaviaCallback _exitCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private bool _isOpen;
    private bool _portalMounted;
    private bool _sheetOpen;
    private int _highlightedIndex = -1;

    /// <summary>Creates a <see cref="Select"/> control.</summary>
    public Select()
    {
        _exitCallback = new RaviaCallback(this, s_onExitCompleteThunk);
    }

    /// <summary>Ordered selectable options.</summary>
    [Parameter]
    public IReadOnlyList<SelectOption>? Options { get; set; }

    /// <summary>Currently selected option value (matching <see cref="SelectOption.Value"/>).</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Zero-GC callback invoked when selection changes or clears (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<string?> ValueChanged { get; set; }

    /// <summary>Placeholder text displayed when no option is selected.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>When <c>true</c>, renders a sibling clear (<c>×</c>) button whenever a value is selected.</summary>
    [Parameter]
    public bool Clearable { get; set; }

    /// <summary>When <c>true</c>, displays a zero-GC filter input inside the dropdown/sheet.</summary>
    [Parameter]
    public bool Searchable { get; set; }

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

    /// <summary>Optional sheet title when opened in adaptive sheet mode.</summary>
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

    /// <summary>True when the dropdown popover or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

    /// <summary>Current keyboard-highlighted option index in <see cref="Options"/> (or <c>-1</c>).</summary>
    public int HighlightedIndex => _highlightedIndex;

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
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        SelectOption? selected = FindSelectedOption(Options, Value, out _);
        bool showClear = Clearable && !Disabled && !string.IsNullOrEmpty(Value);

        Style outerStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 4f,
            MinWidth = Dimension.Px(140f),
        };
        Style.ApplyTo(ref outerStyle);

        if (Disabled)
        {
            if (_isOpen)
            {
                _isOpen = false;
            }

            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref outerStyle, in dimFx);
        }

        _ = b.OpenBox(in outerStyle);

        // Trigger button (AccessibilityRole.ComboBox leaf; Clear button lives as sibling below for a11y reachability).
        bool hovered = !Disabled && b.IsHovered(selfId.Value, TriggerKey);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, TriggerKey);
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
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(triggerIdx, selfId.Value, TriggerKey, AriaLabel);
        }

        b.SetTestId(triggerIdx, selfId.Value, TriggerKey, TestId);

        if (selected.HasValue)
        {
            Span<byte> valBuf = stackalloc byte[128];
            int valLen = EncodeUtf8Prefix(selected.Value.Label, valBuf);
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, valBuf[..valLen]);
        }
        else
        {
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, ReadOnlySpan<byte>.Empty);
        }

        Style leftRow = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in leftRow);

        if (selected is { Icon: { } selIcon })
        {
            Style icStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                FlexShrink = 0f,
            };
            _ = b.Icon(in icStyle, selIcon);
        }

        string displayLabel = selected?.Label ?? Placeholder ?? "Select...";
        Style txtStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(selected.HasValue ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        _ = b.Text(in txtStyle, $"{displayLabel}");
        b.CloseBox();

        float chevAngle = b.UseSpring(selfId, ChevronSpringKey, IsOpen ? MathF.PI : 0f, in ChevronSpring, out _);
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

        // Anchored OverlayPortal mounted as child of trigger so Placement anchors cleanly to the ComboBox.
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

            if (!b.TryGetChild(selfId, PresenceCallSiteId, 0u, out AnimatedPresence? presence, out ComponentId presenceId))
            {
                presence = new AnimatedPresence();
                presenceId = b.MountChild(selfId, PresenceCallSiteId, 0u, presence);
            }

            bool changed = false;
            if (presence.Visible != _isOpen)
            {
                presence.Visible = _isOpen;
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

            var fragment = new RenderFragment(this, selfId, s_renderPopoverThunk);
            if (presence.ChildContent != fragment)
            {
                presence.ChildContent = fragment;
                changed = true;
            }

            b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
            b.CloseOverlay();
        }

        b.CloseBox(); // trigger

        if (showClear)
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

        b.CloseBox(); // outer row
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
            ClosePopover();
            ValueChanged.Invoke(null);
            StateHasChanged();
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

    private void OpenPicker()
    {
        bool useSheet = _overlayService is not null &&
            (Presentation == PickerPresentationMode.Sheet ||
             (Presentation == PickerPresentationMode.Auto && _viewport.SizeClass == WindowSizeClass.Compact));

        if (useSheet)
        {
            OpenAdaptiveSheet();
            return;
        }

        _isOpen = true;
        _portalMounted = true;
        _ = ClearInput(SearchInputKey);
        _highlightedIndex = FindInitialHighlightIndex();
        StateHasChanged();
    }

    private void OpenAdaptiveSheet()
    {
        if (_sheetOpen || _overlayService is null)
        {
            return;
        }

        _sheetOpen = true;
        StateHasChanged();

        IReadOnlyList<SelectOption>? capturedOptions = Options;
        string? capturedValue = Value;
        bool capturedSearchable = Searchable;
        bool capturedClearable = Clearable;
        string title = SheetTitle ?? Placeholder ?? "Select";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<SelectSheetResult> result = await service.ShowSheetAsync<SelectSheetResult>(
                    new SheetOptions(title, CompactHeightFraction: 0.6f),
                    () => new SelectSheetModal
                    {
                        Options = capturedOptions,
                        SelectedValue = capturedValue,
                        Searchable = capturedSearchable,
                        Clearable = capturedClearable,
                    }).ConfigureAwait(true);

                if (IsUnmounted)
                {
                    return;
                }

                if (result.IsConfirmed)
                {
                    string? next = result.Value.Cleared ? null : result.Value.Value;
                    if (!string.Equals(next, Value, StringComparison.Ordinal))
                    {
                        ValueChanged.Invoke(next);
                    }
                }
            }
            finally
            {
                _sheetOpen = false;
                if (!IsUnmounted)
                {
                    StateHasChanged();
                }
            }
        });
    }

    private void ClosePopover()
    {
        if (!_isOpen)
        {
            return;
        }

        _isOpen = false;
        _ = ClearInput(SearchInputKey);
        StateHasChanged();
    }

    private void OnPopoverExitComplete()
    {
        if (_isOpen)
        {
            return;
        }

        _portalMounted = false;
        _highlightedIndex = -1;
        _ = ClearInput(SearchInputKey);
        StateHasChanged();
    }

    private void HandleSearchEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Input)
        {
            _highlightedIndex = FindFirstMatchingEnabledIndex();
            StateHasChanged();
            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            SelectHighlightedIfValid();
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
            else if (key == KeyCode.Home && IsSearchBufferEmpty())
            {
                _highlightedIndex = FindFirstMatchingEnabledIndex();
                StateHasChanged();
            }
            else if (key == KeyCode.End && IsSearchBufferEmpty())
            {
                _highlightedIndex = FindLastMatchingEnabledIndex();
                StateHasChanged();
            }
        }
    }

    private void HandleOptionEvent(in UiEvent e)
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null || options.Count == 0)
        {
            return;
        }

        int optionIndex = UnpackOptionIndex(e.StableKey);
        if ((uint)optionIndex >= (uint)options.Count)
        {
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            if (!options[optionIndex].IsDisabled && _highlightedIndex != optionIndex)
            {
                _highlightedIndex = optionIndex;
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
                _highlightedIndex = FindFirstMatchingEnabledIndex();
                StateHasChanged();
            }
            else if (key == KeyCode.End)
            {
                _highlightedIndex = FindLastMatchingEnabledIndex();
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int effectiveIndex = (e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) &&
                (uint)_highlightedIndex < (uint)options.Count
                ? _highlightedIndex
                : optionIndex;
            SelectOption chosen = options[effectiveIndex];
            if (!chosen.IsDisabled)
            {
                ClosePopover();
                if (!string.Equals(chosen.Value, Value, StringComparison.Ordinal))
                {
                    ValueChanged.Invoke(chosen.Value);
                }
            }
        }
    }

    private void SelectHighlightedIfValid()
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null || (uint)_highlightedIndex >= (uint)options.Count)
        {
            return;
        }

        SelectOption chosen = options[_highlightedIndex];
        if (!chosen.IsDisabled && MatchesCurrentFilter(in chosen))
        {
            ClosePopover();
            if (!string.Equals(chosen.Value, Value, StringComparison.Ordinal))
            {
                ValueChanged.Invoke(chosen.Value);
            }
        }
    }

    private void RenderPopoverSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float maxH = float.IsFinite(MaxDropdownHeight) && MaxDropdownHeight >= 80f ? MaxDropdownHeight : 260f;
        Style surfaceStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(220f),
            MaxWidth = Dimension.Px(360f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Padding = new Edges(6f, 6f, 6f, 6f),
            GapRow = 6f,
            ShadowBlur = 18f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenBox(in surfaceStyle);

        if (Searchable)
        {
            Style searchStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt)),
                Padding = new Edges(6f, 10f, 6f, 10f),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(
                in searchStyle,
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Search..."u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: SearchInputKey,
                eventSlotId: SearchInputSlotId);
        }

        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxHeight = Dimension.Px(maxH),
            Direction = FlexDirection.Column,
            GapRow = 2f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<SelectOption>? options = Options;
        int renderedCount = 0;
        if (options is not null)
        {
            ReadOnlySpan<byte> filterUtf8 = Searchable && TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
                ? f
                : ReadOnlySpan<byte>.Empty;
            Span<char> filterChars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
            ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, filterChars, out bool filterTruncated);
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);

            for (int i = 0; i < options.Count; i++)
            {
                SelectOption opt = options[i];
                if (!PickerSearchMatcher.MatchesDecoded(in opt, query, filterUtf8, filterTruncated))
                {
                    continue;
                }

                renderedCount++;
                uint key = PackOptionKey(i);
                bool isSelected = string.Equals(opt.Value, Value, StringComparison.Ordinal);
                bool hovered = !opt.IsDisabled && b.IsHovered(selfId.Value, key);
                bool focused = !opt.IsDisabled && b.IsFocused(selfId.Value, key);
                bool showFocusRing = !opt.IsDisabled && b.ShouldShowFocusRing(selfId.Value, key);
                bool highlighted = !opt.IsDisabled && (i == _highlightedIndex || hovered || focused);

                Style rowStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    MinHeight = Dimension.Px(rowMinH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Padding = new Edges(6f, 10f, 6f, 10f),
                    GapColumn = 8f,
                    BorderRadius = Corners.All(6f),
                    Background = ColorToken.FromTheme(highlighted ? ThemeColorId.SurfaceHover : (isSelected ? ThemeColorId.AccentMuted : ThemeColorId.Transparent)),
                    BorderWidth = showFocusRing ? 1f : 0f,
                    BorderColor = showFocusRing ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                    Flags = StyleFlags.RoleButton,
                };

                InteractionFlags flags = opt.IsDisabled
                    ? InteractionFlags.None
                    : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Ripple;

                uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, key, flags, opt.IsDisabled ? ElementNode.NoEventSlot : OptionSlotId);
                b.SetAccessibilityLabel(rowIdx, selfId.Value, key, opt.Label);

                ThemeColorId fg = opt.IsDisabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary;
                if (opt.Icon.HasValue)
                {
                    Style icStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(16f),
                        Height = Dimension.Px(16f),
                        TextColor = ColorToken.FromTheme(fg),
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in icStyle, opt.Icon.Value);
                }

                Style textCol = global::Ravia.Style.Default with
                {
                    FlexGrow = 1f,
                    FlexShrink = 1f,
                    MinWidth = Dimension.Px(0f),
                    Direction = FlexDirection.Column,
                    GapRow = 2f,
                };
                _ = b.OpenBox(in textCol);
                Style lblStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = isSelected ? (ushort)600 : (ushort)500,
                    TextColor = ColorToken.FromTheme(fg),
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in lblStyle, $"{opt.Label}");
                if (!string.IsNullOrEmpty(opt.Description))
                {
                    Style descStyle = global::Ravia.Style.Default with
                    {
                        FontSize = 11f,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                        Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                    };
                    _ = b.Text(in descStyle, $"{opt.Description}");
                }

                b.CloseBox();

                if (isSelected)
                {
                    Style chkStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(14f),
                        Height = Dimension.Px(14f),
                        TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in chkStyle, RaviaIcon.Check);
                }

                b.CloseBox();
            }
        }

        if (renderedCount == 0)
        {
            Style emptyStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(10f, 10f, 10f, 10f),
            };
            _ = b.Text(in emptyStyle, "No matching options"u8);
        }

        b.CloseScrollView();
        b.CloseBox();
    }

    private bool IsSearchBufferEmpty() =>
        !TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f) || f.IsEmpty;

    private bool MatchesCurrentFilter(in SelectOption option)
    {
        if (!Searchable || !TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> filterUtf8))
        {
            return true;
        }

        return PickerSearchMatcher.Matches(in option, filterUtf8);
    }

    private int FindInitialHighlightIndex()
    {
        _ = FindSelectedOption(Options, Value, out int idx);
        return idx >= 0 && Options is not null && !Options[idx].IsDisabled
            ? idx
            : FindFirstMatchingEnabledIndex();
    }

    private int FindFirstMatchingEnabledIndex()
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null) return -1;
        for (int i = 0; i < options.Count; i++)
        {
            SelectOption opt = options[i];
            if (!opt.IsDisabled && MatchesCurrentFilter(in opt)) return i;
        }

        return -1;
    }

    private int FindLastMatchingEnabledIndex()
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null) return -1;
        for (int i = options.Count - 1; i >= 0; i--)
        {
            SelectOption opt = options[i];
            if (!opt.IsDisabled && MatchesCurrentFilter(in opt)) return i;
        }

        return -1;
    }

    private void MoveHighlight(int delta)
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null || options.Count == 0) return;

        int count = options.Count;
        int start = _highlightedIndex;
        for (int step = 0; step < count; step++)
        {
            int idx = start < 0
                ? (delta > 0 ? 0 : count - 1)
                : ((start + delta + count) % count);
            start = idx;
            SelectOption opt = options[idx];
            if (!opt.IsDisabled && MatchesCurrentFilter(in opt))
            {
                _highlightedIndex = idx;
                StateHasChanged();
                return;
            }
        }
    }

    private static SelectOption? FindSelectedOption(IReadOnlyList<SelectOption>? options, string? value, out int index)
    {
        if (options is not null && value is not null)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Value, value, StringComparison.Ordinal))
                {
                    index = i;
                    return options[i];
                }
            }
        }

        index = -1;
        return null;
    }

    private static int EncodeUtf8Prefix(string text, Span<byte> buffer)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int len = Math.Min(text.Length, 40);
        return System.Text.Encoding.UTF8.GetBytes(text.AsSpan(0, len), buffer);
    }

    private static uint PackOptionKey(int index) => OptionKeySalt ^ (uint)(index + 1);

    private static int UnpackOptionIndex(uint stableKey) => (int)(stableKey ^ OptionKeySalt) - 1;
}
