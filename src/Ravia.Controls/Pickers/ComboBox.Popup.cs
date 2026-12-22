namespace Ravia.Controls;

public sealed partial class ComboBox<TItem>
{
    void IPopupSurfaceOwner.RenderPopupSurface(scoped ref FrameBuilder b, ComponentId selfId) =>
        RenderPopoverSurface(ref b, selfId);

    void IPopupSurfaceOwner.OnPopupExitComplete() => OnPopoverExitComplete();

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
        EnsureFilteredBuffer();
        int selIdx = FindSelectedSourceIndex();
        int selFiltered = selIdx >= 0 ? _filtered.IndexOfSource(selIdx) : -1;
        _highlightedFilteredIndex = selFiltered >= 0 ? selFiltered : (_filtered.Count > 0 ? 0 : -1);
        RequestEnsureVisible(_highlightedFilteredIndex);
        StateHasChanged();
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
        _highlightedFilteredIndex = -1;
        _ = ClearInput(SearchInputKey);
        _filtered.Invalidate();
        StateHasChanged();
    }

    private void EnsureFilteredBuffer()
    {
        IReadOnlyList<TItem>? items = Items;
        int totalCount = items?.Count ?? 0;
        ReadOnlySpan<byte> filterUtf8 = Searchable && TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;

        if (!_filtered.IsStale(items, totalCount, filterUtf8))
        {
            return;
        }

        if (items is null || totalCount == 0 || filterUtf8.IsEmpty)
        {
            _filtered.FillSequential(items, totalCount, filterUtf8);
            return;
        }

        Span<char> chars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, chars, out bool truncated);
        if (query.IsEmpty && !truncated)
        {
            _filtered.FillSequential(items, totalCount, filterUtf8);
            return;
        }

        _filtered.BeginRebuild(items, totalCount, filterUtf8);
        for (int i = 0; i < totalCount; i++)
        {
            TItem item = items[i];
            if (PickerSearchMatcher.MatchesText(GetItemText(item), GetItemDescription(item), query, filterUtf8, truncated))
            {
                _filtered.Add(i);
            }
        }
    }

    private void RenderPopoverSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        EnsureFilteredBuffer();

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
        _ = b.BeginShortcutScope(in surfaceStyle, this, _isOpen, selfId.Value, SurfaceScopeKey);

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
            GapRow = 0f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<TItem>? items = Items;
        int filteredCount = _filtered.Count;
        if (items is not null && filteredCount > 0)
        {
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);
            VirtualizeWindow window = b.BeginVirtualize(
                selfId.Value,
                VirtualizeKey,
                itemCount: filteredCount,
                estimatedItemSize: rowMinH + 2f,
                overscan: 4,
                resetKey: _filtered.ResetKey,
                orientation: Orientation.Vertical,
                ensureVisibleIndex: _ensureVisibleIndex,
                ensureVisibleMargin: 4f,
                ensureVisibleKey: _ensureVisibleKey);

            EqualityComparer<TItem> comparer = EqualityComparer<TItem>.Default;
            bool hasVal = ResolveHasValue();
            for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
            {
                int srcIdx = _filtered[fi];
                if ((uint)srcIdx >= (uint)items.Count)
                {
                    continue;
                }

                TItem item = items[srcIdx];
                bool isSelected = hasVal && comparer.Equals(item, Value);
                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderOptionRow(ref b, selfId, srcIdx, fi, in item, isSelected, rowMinH);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in window);
        }
        else
        {
            Style emptyStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(10f, 10f, 10f, 10f),
            };
            _ = b.Text(in emptyStyle, "No matching items"u8);
        }

        b.CloseScrollView();
        b.EndShortcutScope();
    }

    /// <inheritdoc />
    public bool TryHandleShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        _ = isRepeat;
        _ = primaryModifier;
        if (!_isOpen || Disabled || isTextInputFocused || modifiers != KeyModifiers.None)
        {
            return false;
        }

        if (key is KeyCode.Down or KeyCode.Up or KeyCode.PageDown or KeyCode.PageUp or KeyCode.Home or KeyCode.End)
        {
            HandleNavKey(key, allowHomeEnd: true);
            return true;
        }

        if (key == KeyCode.Enter)
        {
            CommitHighlighted();
            return true;
        }

        return false;
    }

    private void RenderOptionRow(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int srcIdx,
        int filteredIdx,
        in TItem item,
        bool isSelected,
        float rowMinH)
    {
        Style wrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = new Edges(1f, 0f, 1f, 0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in wrap);

        uint key = OptionKeySalt ^ (uint)(srcIdx + 1);
        bool hovered = b.IsHovered(selfId.Value, key);
        bool focused = b.IsFocused(selfId.Value, key);
        bool showFocusRing = b.ShouldShowFocusRing(selfId.Value, key);
        bool highlighted = filteredIdx == _highlightedFilteredIndex || hovered || focused;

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

        uint rowIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Ripple,
            OptionSlotId);
        string text = GetItemText(item);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, key, text);
        if (isSelected)
        {
            b.SetAccessibilityState(rowIdx, selfId.Value, key, AccessibilityStates.Selected);
        }

        if (ItemTemplate.HasValue)
        {
            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(srcIdx + 1));
        }
        else
        {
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
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in lblStyle, $"{text}");
            string? desc = GetItemDescription(item);
            if (!string.IsNullOrEmpty(desc))
            {
                Style descStyle = global::Ravia.Style.Default with
                {
                    FontSize = 11f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in descStyle, $"{desc}");
            }

            b.CloseBox();
        }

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
        b.CloseBox();
    }

    private void HandleSearchEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Input)
        {
            EnsureFilteredBuffer();
            _highlightedFilteredIndex = _filtered.Count > 0 ? 0 : -1;
            RequestEnsureVisible(_highlightedFilteredIndex);
            StateHasChanged();
            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            CommitHighlighted();
            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            HandleNavKey((KeyCode)e.KeyCode, allowHomeEnd: !TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f) || f.IsEmpty);
        }
    }

    private void HandleOptionEvent(in UiEvent e)
    {
        IReadOnlyList<TItem>? items = Items;
        if (items is null || items.Count == 0)
        {
            return;
        }

        EnsureFilteredBuffer();
        int srcIdx = (int)(e.StableKey ^ OptionKeySalt) - 1;
        if ((uint)srcIdx >= (uint)items.Count)
        {
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            int fi = _filtered.IndexOfSource(srcIdx);
            if (fi >= 0 && _highlightedFilteredIndex != fi)
            {
                _highlightedFilteredIndex = fi;
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            HandleNavKey((KeyCode)e.KeyCode, allowHomeEnd: true);
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int effectiveSrc = (e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) &&
                (uint)_highlightedFilteredIndex < (uint)_filtered.Count
                ? _filtered[_highlightedFilteredIndex]
                : srcIdx;
            if ((uint)effectiveSrc < (uint)items.Count)
            {
                CommitItem(items[effectiveSrc]);
            }
        }
    }

    private void HandleNavKey(KeyCode key, bool allowHomeEnd)
    {
        if (key == KeyCode.Down)
        {
            MoveHighlight(+1);
        }
        else if (key == KeyCode.Up)
        {
            MoveHighlight(-1);
        }
        else if (key == KeyCode.PageDown)
        {
            MoveHighlight(+8);
        }
        else if (key == KeyCode.PageUp)
        {
            MoveHighlight(-8);
        }
        else if (key == KeyCode.Home && allowHomeEnd && _filtered.Count > 0)
        {
            SetHighlightFiltered(0);
        }
        else if (key == KeyCode.End && allowHomeEnd && _filtered.Count > 0)
        {
            SetHighlightFiltered(_filtered.Count - 1);
        }
        else if (key == KeyCode.Escape)
        {
            ClosePopover();
        }
    }

    private void MoveHighlight(int delta)
    {
        EnsureFilteredBuffer();
        int count = _filtered.Count;
        if (count == 0)
        {
            return;
        }

        int next = Math.Abs(delta) > 1
            ? (_highlightedFilteredIndex < 0 ? (delta > 0 ? 0 : count - 1) : Math.Clamp(_highlightedFilteredIndex + delta, 0, count - 1))
            : (_highlightedFilteredIndex < 0 ? (delta > 0 ? 0 : count - 1) : ((_highlightedFilteredIndex + delta + count) % count));
        SetHighlightFiltered(next);
    }

    private void SetHighlightFiltered(int filteredIndex)
    {
        _highlightedFilteredIndex = filteredIndex;
        RequestEnsureVisible(filteredIndex);
        StateHasChanged();
    }

    private void RequestEnsureVisible(int filteredIndex)
    {
        if (filteredIndex >= 0)
        {
            _ensureVisibleIndex = filteredIndex;
            _ensureVisibleKey++;
        }
    }

    private void CommitHighlighted()
    {
        EnsureFilteredBuffer();
        IReadOnlyList<TItem>? items = Items;
        if (items is null || (uint)_highlightedFilteredIndex >= (uint)_filtered.Count)
        {
            return;
        }

        int srcIdx = _filtered[_highlightedFilteredIndex];
        if ((uint)srcIdx < (uint)items.Count)
        {
            CommitItem(items[srcIdx]);
        }
    }

    private void CommitItem(TItem chosen)
    {
        ClosePopover();
        bool changed = !ResolveHasValue() || !EqualityComparer<TItem>.Default.Equals(chosen, Value);
        Value = chosen;
        if (changed)
        {
            ValueChanged.Invoke(chosen);
        }

        StateHasChanged();
    }

    private ComboBoxSheetModal<TItem> CreateSheetModal() => new()
    {
        Items = Items,
        SelectedItem = Value,
        HasSelectedItem = ResolveHasValue(),
        ItemTextSelector = ItemTextSelector,
        ItemDescriptionSelector = ItemDescriptionSelector,
        ItemTemplate = ItemTemplate,
        Searchable = Searchable,
        Clearable = Clearable,
    };

    private void OpenAdaptiveSheet()
    {
        if (_sheetOpen || _overlayService is null)
        {
            return;
        }

        _sheetOpen = true;
        StateHasChanged();

        string title = SheetTitle ?? Placeholder ?? "Select";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<ComboBoxSheetResult<TItem>> result = await service
                    .ShowSheetAsync<ComboBoxSheetResult<TItem>>(
                        new SheetOptions(title, CompactHeightFraction: 0.6f),
                        CreateSheetModal)
                    .ConfigureAwait(true);

                if (IsUnmounted)
                {
                    return;
                }

                if (result.IsConfirmed)
                {
                    if (result.Value.Cleared)
                    {
                        ClearSelection();
                    }
                    else
                    {
                        CommitItem(result.Value.Item);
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
}

internal readonly record struct ComboBoxSheetResult<TItem>(bool Cleared, TItem Item);

/// <summary>Compact modal bottom sheet for <see cref="ComboBox{TItem}"/> with virtualized list rendering.</summary>
internal sealed class ComboBoxSheetModal<TItem> : RaviaModalComponent<ComboBoxSheetResult<TItem>>
{
    private const uint SearchInputKey = 0x4353_494Eu; // 'CSIN'
    private const uint ScrollKey = 0x4353_5356u; // 'CSSV'
    private const uint VirtualizeKey = 0x4353_5652u; // 'CSVR'
    private const uint ClearBtnKey = 0x4353_434Cu; // 'CSCL'
    private const uint OptionKeySalt = 0x4353_4F50u; // 'CSOP'

    private const ushort SearchSlotId = 1;
    private const ushort OptionSlotId = 2;
    private const ushort ClearSlotId = 3;

    private readonly FilteredIndexBuffer _filtered = new();
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);

    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    [Parameter]
    public TItem SelectedItem { get; set; } = default!;

    [Parameter]
    public bool HasSelectedItem { get; set; }

    [Parameter]
    public Func<TItem, string>? ItemTextSelector { get; set; }

    [Parameter]
    public Func<TItem, string?>? ItemDescriptionSelector { get; set; }

    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    [Parameter]
    public bool Searchable { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

    public override void OnUnmount()
    {
        _filtered.Clear();
        base.OnUnmount();
    }

    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = base.ApplyCascadingParameters(ref b);
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        return changed;
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        EnsureFiltered();

        Style root = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 10f,
        };
        _ = b.OpenBox(in root);

        if (Searchable)
        {
            Style searchStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt)),
                Padding = new Edges(8f, 12f, 8f, 12f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                FontSize = 14f,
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
                eventSlotId: SearchSlotId);
        }

        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxHeight = Dimension.Px(340f),
            Direction = FlexDirection.Column,
            GapRow = 0f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<TItem>? items = Items;
        int filteredCount = _filtered.Count;
        float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 38f, ControlMetrics.ComfortableTouchTargetPt);
        if (items is not null && filteredCount > 0)
        {
            VirtualizeWindow window = b.BeginVirtualize(
                selfId.Value,
                VirtualizeKey,
                itemCount: filteredCount,
                estimatedItemSize: rowMinH + 4f,
                overscan: 4,
                resetKey: _filtered.ResetKey,
                orientation: Orientation.Vertical);

            EqualityComparer<TItem> comparer = EqualityComparer<TItem>.Default;
            for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
            {
                int srcIdx = _filtered[fi];
                if ((uint)srcIdx >= (uint)items.Count)
                {
                    continue;
                }

                TItem item = items[srcIdx];
                bool selected = HasSelectedItem && comparer.Equals(item, SelectedItem);
                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderRow(ref b, selfId, srcIdx, in item, selected, rowMinH);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in window);
        }
        else
        {
            Style empty = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.Text(in empty, "No matching items"u8);
        }

        b.CloseScrollView();

        if (Clearable && HasSelectedItem)
        {
            Style clearBtn = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt)),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in clearBtn, selfId.Value, ClearBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, ClearSlotId);
            Style clearText = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.Danger),
            };
            _ = b.Text(in clearText, "Clear Selection"u8);
            b.CloseBox();
        }

        b.CloseBox();
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == SearchSlotId && e.Kind == UiEventKind.Input)
        {
            EnsureFiltered();
            StateHasChanged();
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            Modal?.Close(new ComboBoxSheetResult<TItem>(Cleared: true, Item: default!));
            return;
        }

        if (slotId == OptionSlotId && e.Kind == UiEventKind.Click && Items is { } items)
        {
            int idx = (int)(e.StableKey ^ OptionKeySalt) - 1;
            if ((uint)idx < (uint)items.Count)
            {
                Modal?.Close(new ComboBoxSheetResult<TItem>(Cleared: false, Item: items[idx]));
            }
        }
    }

    private void RenderRow(scoped ref FrameBuilder b, ComponentId selfId, int srcIdx, in TItem item, bool selected, float rowMinH)
    {
        Style wrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = new Edges(2f, 0f, 2f, 0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in wrap);

        uint key = OptionKeySalt ^ (uint)(srcIdx + 1);
        bool hovered = b.IsHovered(selfId.Value, key);
        Style rowStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(rowMinH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(8f, 12f, 8f, 12f),
            GapColumn = 10f,
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(selected ? ThemeColorId.AccentMuted : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent)),
            Flags = StyleFlags.RoleButton,
        };
        uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, key, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, OptionSlotId);
        string text = GetText(item);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, key, text);

        if (ItemTemplate.HasValue)
        {
            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(srcIdx + 1));
        }
        else
        {
            Style lblStyle = global::Ravia.Style.Default with
            {
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
                FontSize = 15f,
                FontWeight = selected ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in lblStyle, $"{text}");
        }

        if (selected)
        {
            Style chkStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
                FlexShrink = 0f,
            };
            _ = b.Icon(in chkStyle, RaviaIcon.Check);
        }

        b.CloseBox();
        b.CloseBox();
    }

    private void EnsureFiltered()
    {
        IReadOnlyList<TItem>? items = Items;
        int totalCount = items?.Count ?? 0;
        ReadOnlySpan<byte> filterUtf8 = Searchable && TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;

        if (!_filtered.IsStale(items, totalCount, filterUtf8))
        {
            return;
        }

        if (items is null || totalCount == 0 || filterUtf8.IsEmpty)
        {
            _filtered.FillSequential(items, totalCount, filterUtf8);
            return;
        }

        Span<char> chars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, chars, out bool truncated);
        if (query.IsEmpty && !truncated)
        {
            _filtered.FillSequential(items, totalCount, filterUtf8);
            return;
        }

        _filtered.BeginRebuild(items, totalCount, filterUtf8);
        for (int i = 0; i < totalCount; i++)
        {
            TItem item = items[i];
            string? desc = ItemDescriptionSelector is { } ds ? ds(item) : null;
            if (PickerSearchMatcher.MatchesText(GetText(item), desc, query, filterUtf8, truncated))
            {
                _filtered.Add(i);
            }
        }
    }

    private string GetText(TItem item) =>
        ItemTextSelector is { } sel ? (sel(item) ?? string.Empty) : (item?.ToString() ?? string.Empty);
}
