namespace Ravia.Controls;

public sealed partial class Select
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
        _highlightedFilteredIndex = FindInitialFilteredHighlight();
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
        IReadOnlyList<SelectOption>? options = Options;
        int totalCount = options?.Count ?? 0;
        ReadOnlySpan<byte> filterUtf8 = Searchable && TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;

        if (!_filtered.IsStale(options, totalCount, filterUtf8))
        {
            return;
        }

        if (options is null || totalCount == 0)
        {
            _filtered.FillSequential(options, 0, filterUtf8);
            return;
        }

        if (filterUtf8.IsEmpty)
        {
            _filtered.FillSequential(options, totalCount, filterUtf8);
            return;
        }

        Span<char> filterChars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, filterChars, out bool filterTruncated);
        if (query.IsEmpty && !filterTruncated)
        {
            _filtered.FillSequential(options, totalCount, filterUtf8);
            return;
        }

        _filtered.BeginRebuild(options, totalCount, filterUtf8);
        for (int i = 0; i < totalCount; i++)
        {
            SelectOption opt = options[i];
            if (PickerSearchMatcher.MatchesDecoded(in opt, query, filterUtf8, filterTruncated))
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

        // GapRow = 0f is mandatory for exact Fenwick virtualization extents; spacing lives in per-item Padding.
        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxHeight = Dimension.Px(maxH),
            Direction = FlexDirection.Column,
            GapRow = 0f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<SelectOption>? options = Options;
        int filteredCount = _filtered.Count;
        if (options is not null && filteredCount > 0)
        {
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);
            float estimatedRowH = rowMinH + 2f;

            VirtualizeWindow window = b.BeginVirtualize(
                selfId.Value,
                VirtualizeKey,
                itemCount: filteredCount,
                estimatedItemSize: estimatedRowH,
                overscan: 4,
                resetKey: _filtered.ResetKey,
                orientation: Orientation.Vertical,
                ensureVisibleIndex: _ensureVisibleIndex,
                ensureVisibleMargin: 4f,
                ensureVisibleKey: _ensureVisibleKey);

            for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
            {
                int srcIdx = _filtered[fi];
                if ((uint)srcIdx >= (uint)options.Count)
                {
                    continue;
                }

                SelectOption opt = options[srcIdx];
                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderOptionRow(ref b, selfId, srcIdx, fi, in opt, rowMinH);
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
            _ = b.Text(in emptyStyle, "No matching options"u8);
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

        if (key == KeyCode.Down)
        {
            MoveFilteredHighlight(+1);
            return true;
        }

        if (key == KeyCode.Up)
        {
            MoveFilteredHighlight(-1);
            return true;
        }

        if (key == KeyCode.PageDown)
        {
            MoveFilteredHighlight(+8);
            return true;
        }

        if (key == KeyCode.PageUp)
        {
            MoveFilteredHighlight(-8);
            return true;
        }

        if (key == KeyCode.Home)
        {
            SetHighlightFiltered(FindFirstEnabledFilteredIndex());
            return true;
        }

        if (key == KeyCode.End)
        {
            SetHighlightFiltered(FindLastEnabledFilteredIndex());
            return true;
        }

        if (key == KeyCode.Enter)
        {
            ActivateHighlightedFilteredOption();
            return true;
        }

        return false;
    }

    private void RenderOptionRow(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int sourceIndex,
        int filteredIndex,
        in SelectOption opt,
        float rowMinH)
    {
        Style padWrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = new Edges(1f, 0f, 1f, 0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in padWrap);

        uint key = PackOptionKey(sourceIndex);
        bool isSelected = MultiSelect
            ? _selectedSet.Contains(opt.Value)
            : string.Equals(opt.Value, Value, StringComparison.Ordinal);
        bool hovered = !opt.IsDisabled && b.IsHovered(selfId.Value, key);
        bool focused = !opt.IsDisabled && b.IsFocused(selfId.Value, key);
        bool showFocusRing = !opt.IsDisabled && b.ShouldShowFocusRing(selfId.Value, key);
        bool highlighted = !opt.IsDisabled && (filteredIndex == _highlightedFilteredIndex || hovered || focused);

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
        AccessibilityStates optStates = AccessibilityStates.None;
        if (isSelected)
        {
            optStates |= MultiSelect ? (AccessibilityStates.Checked | AccessibilityStates.Selected) : AccessibilityStates.Selected;
        }

        if (opt.IsDisabled)
        {
            optStates |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(rowIdx, selfId.Value, key, optStates);

        ThemeColorId fg = opt.IsDisabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary;
        if (MultiSelect)
        {
            RenderMultiCheckboxIndicator(ref b, isSelected, opt.IsDisabled);
        }
        else if (opt.Icon.HasValue)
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

        if (!MultiSelect && isSelected)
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

        b.CloseBox(); // row
        b.CloseBox(); // padWrap
    }

    private void HandleSearchEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Input)
        {
            EnsureFilteredBuffer();
            _highlightedFilteredIndex = FindFirstEnabledFilteredIndex();
            RequestEnsureVisible(_highlightedFilteredIndex);
            StateHasChanged();
            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            ActivateHighlightedFilteredOption();
            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Down)
            {
                MoveFilteredHighlight(+1);
            }
            else if (key == KeyCode.Up)
            {
                MoveFilteredHighlight(-1);
            }
            else if (key == KeyCode.PageDown)
            {
                MoveFilteredHighlight(+8);
            }
            else if (key == KeyCode.PageUp)
            {
                MoveFilteredHighlight(-8);
            }
            else if (key == KeyCode.Home && IsSearchBufferEmpty())
            {
                SetHighlightFiltered(FindFirstEnabledFilteredIndex());
            }
            else if (key == KeyCode.End && IsSearchBufferEmpty())
            {
                SetHighlightFiltered(FindLastEnabledFilteredIndex());
            }
            else if (key == KeyCode.Escape)
            {
                ClosePopover();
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

        EnsureFilteredBuffer();
        int optionIndex = UnpackOptionIndex(e.StableKey);
        if ((uint)optionIndex >= (uint)options.Count)
        {
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            int fi = _filtered.IndexOfSource(optionIndex);
            if (fi >= 0 && !options[optionIndex].IsDisabled && _highlightedFilteredIndex != fi)
            {
                _highlightedFilteredIndex = fi;
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Down)
            {
                MoveFilteredHighlight(+1);
            }
            else if (key == KeyCode.Up)
            {
                MoveFilteredHighlight(-1);
            }
            else if (key == KeyCode.PageDown)
            {
                MoveFilteredHighlight(+8);
            }
            else if (key == KeyCode.PageUp)
            {
                MoveFilteredHighlight(-8);
            }
            else if (key == KeyCode.Home)
            {
                SetHighlightFiltered(FindFirstEnabledFilteredIndex());
            }
            else if (key == KeyCode.End)
            {
                SetHighlightFiltered(FindLastEnabledFilteredIndex());
            }
            else if (key == KeyCode.Escape)
            {
                ClosePopover();
            }

            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int effectiveIndex = (e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) &&
                (uint)_highlightedFilteredIndex < (uint)_filtered.Count
                ? _filtered[_highlightedFilteredIndex]
                : optionIndex;
            if ((uint)effectiveIndex < (uint)options.Count)
            {
                ActivateOption(options[effectiveIndex]);
            }
        }
    }

    private void ActivateHighlightedFilteredOption()
    {
        EnsureFilteredBuffer();
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null || (uint)_highlightedFilteredIndex >= (uint)_filtered.Count)
        {
            return;
        }

        int srcIdx = _filtered[_highlightedFilteredIndex];
        if ((uint)srcIdx < (uint)options.Count)
        {
            ActivateOption(options[srcIdx]);
        }
    }

    private void ActivateOption(in SelectOption chosen)
    {
        if (chosen.IsDisabled)
        {
            return;
        }

        if (MultiSelect)
        {
            ToggleMultiValue(chosen.Value);
            return;
        }

        ClosePopover();
        if (!string.Equals(chosen.Value, Value, StringComparison.Ordinal))
        {
            ValueChanged.Invoke(chosen.Value);
        }
    }

    private bool IsSearchBufferEmpty() =>
        !TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f) || f.IsEmpty;

    private int FindInitialFilteredHighlight()
    {
        if (!MultiSelect)
        {
            _ = FindSelectedOption(Options, Value, out int srcIdx);
            if (srcIdx >= 0 && Options is not null && !Options[srcIdx].IsDisabled)
            {
                int fi = _filtered.IndexOfSource(srcIdx);
                if (fi >= 0)
                {
                    return fi;
                }
            }
        }

        return FindFirstEnabledFilteredIndex();
    }

    private int FindFirstEnabledFilteredIndex()
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null)
        {
            return -1;
        }

        int count = _filtered.Count;
        for (int fi = 0; fi < count; fi++)
        {
            int srcIdx = _filtered[fi];
            if ((uint)srcIdx < (uint)options.Count && !options[srcIdx].IsDisabled)
            {
                return fi;
            }
        }

        return -1;
    }

    private int FindLastEnabledFilteredIndex()
    {
        IReadOnlyList<SelectOption>? options = Options;
        if (options is null)
        {
            return -1;
        }

        for (int fi = _filtered.Count - 1; fi >= 0; fi--)
        {
            int srcIdx = _filtered[fi];
            if ((uint)srcIdx < (uint)options.Count && !options[srcIdx].IsDisabled)
            {
                return fi;
            }
        }

        return -1;
    }

    private void MoveFilteredHighlight(int delta)
    {
        EnsureFilteredBuffer();
        IReadOnlyList<SelectOption>? options = Options;
        int count = _filtered.Count;
        if (options is null || count == 0)
        {
            return;
        }

        int dir = delta >= 0 ? 1 : -1;
        int magnitude = Math.Abs(delta);
        int cursor;
        if (magnitude > 1)
        {
            cursor = _highlightedFilteredIndex < 0
                ? (dir > 0 ? 0 : count - 1)
                : Math.Clamp(_highlightedFilteredIndex + delta, 0, count - 1);
            for (int step = 0; step < count; step++)
            {
                int candidate = (cursor + (step * dir) + count) % count;
                int srcIdx = _filtered[candidate];
                if ((uint)srcIdx < (uint)options.Count && !options[srcIdx].IsDisabled)
                {
                    SetHighlightFiltered(candidate);
                    return;
                }
            }

            return;
        }

        cursor = _highlightedFilteredIndex;
        for (int step = 0; step < count; step++)
        {
            int next = cursor < 0
                ? (dir > 0 ? 0 : count - 1)
                : ((cursor + dir + count) % count);
            cursor = next;
            int srcIdx = _filtered[next];
            if ((uint)srcIdx < (uint)options.Count && !options[srcIdx].IsDisabled)
            {
                SetHighlightFiltered(next);
                return;
            }
        }
    }

    private void SetHighlightFiltered(int filteredIndex)
    {
        if (filteredIndex < 0)
        {
            return;
        }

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
}
