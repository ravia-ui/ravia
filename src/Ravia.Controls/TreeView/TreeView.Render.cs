namespace Ravia.Controls;

public sealed partial class TreeView<TItem>
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f))
        .WithPadding(Edges.All(4f));

    private static readonly StyleOverride s_rowIdleDefaults = StyleOverride.Empty
        .WithPadding(Edges.Symmetric(4f, 8f))
        .WithBorderRadius(Corners.All(6f))
        .WithBackground(ColorToken.Transparent);

    private static readonly StyleOverride s_rowHoverDefaults = StyleOverride.Empty
        .WithPadding(Edges.Symmetric(4f, 8f))
        .WithBorderRadius(Corners.All(6f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));

    private static readonly StyleOverride s_rowSelectedDefaults = StyleOverride.Empty
        .WithPadding(Edges.Symmetric(4f, 8f))
        .WithBorderRadius(Corners.All(6f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.AccentMuted));

    private static readonly StyleOverride s_toggleIdleDefaults = StyleOverride.Empty
        .WithBorderRadius(Corners.All(4f))
        .WithBackground(ColorToken.Transparent);

    private static readonly StyleOverride s_toggleHoverDefaults = StyleOverride.Empty
        .WithBorderRadius(Corners.All(4f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));

    private static ref readonly StyleOverride SelectRowVisualDefaults(bool isSelected, bool highlighted)
    {
        if (isSelected)
        {
            return ref s_rowSelectedDefaults;
        }

        return ref (highlighted ? ref s_rowHoverDefaults : ref s_rowIdleDefaults);
    }

    private static Style ApplyPartStyle(scoped ref FrameBuilder b, in Style structural, in StyleOverride resolved) =>
        resolved.HasVisualEffect ? b.BuildStyle(in structural, in resolved) : resolved.Apply(in structural);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        EnsureFlattened();
        _lastIsRtl = b.IsRtl;

        Style structuralScroll = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(120f),
            Direction = FlexDirection.Column,
            GapRow = 0f,
        };
        StyleOverride localStyle = Style;
        Style scrollStyle = ControlRootStyleHelper.ResolveRootWithContext(
            ref b,
            in structuralScroll,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot,
            out ComponentStyleContext rootCtx);
        scrollStyle.GapRow = 0f; // Always enforce GapRow = 0f for exact Fenwick virtualization extents.

        uint scrollIdx = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);
        ControlRootStyleHelper.ApplyChannels(ref b, scrollIdx, in resolvedRoot);
        b.SetAccessibilityRole(scrollIdx, selfId.Value, ScrollKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(scrollIdx, selfId.Value, ScrollKey, AriaLabel);
        }

        b.SetTestId(scrollIdx, selfId.Value, ScrollKey, TestId);

        if (_rowCount > 0)
        {
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
            float indent = float.IsFinite(IndentPx) && IndentPx >= 4f ? IndentPx : 20f;

            // Pre-resolve idle base @part patches ONCE per frame; only interactive rows/toggles re-query.
            ComponentStyleContext idleCtx = ControlRootStyleHelper.WithPartConditions(in rootCtx, StyleConditionFlags.None);
            StyleOverride baseRowResolved = idleCtx.ResolvePart(RaviaControlStyleTargets.TreeViewRow, in s_rowIdleDefaults, StyleOverride.None, out _);
            StyleOverride baseToggleResolved = idleCtx.ResolvePart(RaviaControlStyleTargets.TreeViewToggle, in s_toggleIdleDefaults, StyleOverride.None, out _);
            StyleOverride baseLabelResolved = idleCtx.ResolvePart(RaviaControlStyleTargets.TreeViewLabel, StyleOverride.None, StyleOverride.None, out _);

            VirtualizeWindow window = b.BeginVirtualize(
                selfId.Value,
                VirtualizeKey,
                itemCount: _rowCount,
                estimatedItemSize: rowMinH + 2f,
                overscan: 4,
                resetKey: _flatResetKey,
                orientation: Orientation.Vertical,
                ensureVisibleIndex: _ensureVisibleIndex,
                ensureVisibleMargin: 4f,
                ensureVisibleKey: _ensureVisibleKey);

            EqualityComparer<TItem> comparer = EqualityComparer<TItem>.Default;
            for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
            {
                if ((uint)fi >= (uint)_rowCount)
                {
                    break;
                }

                ref readonly FlatTreeRow<TItem> row = ref _rows[fi];
                bool isSelected = SelectionMode switch
                {
                    TreeSelectionMode.Single => comparer.Equals(row.Item, SelectedItem),
                    TreeSelectionMode.Multi => _selectedKeySet.Contains(row.Key),
                    _ => false,
                };

                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderTreeRow(
                    ref b,
                    selfId,
                    fi,
                    in row,
                    isSelected,
                    rowMinH,
                    indent,
                    _lastIsRtl,
                    in scrollStyle,
                    in resolvedRoot,
                    in rootCtx,
                    in baseRowResolved,
                    in baseToggleResolved,
                    in baseLabelResolved);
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
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.Text(in emptyStyle, "Empty tree"u8);
        }

        b.CloseScrollView();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ToggleSlotId && e.Kind == UiEventKind.Click)
        {
            int idx = (int)(e.StableKey ^ ToggleKeySalt) - 1;
            ToggleExpand(idx);
            return;
        }

        if (slotId != RowSlotId)
        {
            return;
        }

        EnsureFlattened();
        int rowIdx = (int)(e.StableKey ^ RowKeySalt) - 1;
        if ((uint)rowIdx >= (uint)_rowCount)
        {
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            if (_highlightedFlatIndex != rowIdx)
            {
                _highlightedFlatIndex = rowIdx;
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            HandleKeyboardNav((KeyCode)e.KeyCode, rowIdx);
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int effectiveIdx = (e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) &&
                (uint)_highlightedFlatIndex < (uint)_rowCount
                ? _highlightedFlatIndex
                : rowIdx;
            if (SelectionMode != TreeSelectionMode.None)
            {
                SelectRow(effectiveIdx);
            }
            else if (_rows[effectiveIdx].HasChildren)
            {
                ToggleExpand(effectiveIdx);
            }
        }
    }

    private void RenderTreeRow(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int flatIndex,
        in FlatTreeRow<TItem> row,
        bool isSelected,
        float rowMinH,
        float indentStep,
        bool isRtl,
        in Style rootStyle,
        in StyleOverride resolvedRoot,
        in ComponentStyleContext rootCtx,
        in StyleOverride baseRowResolved,
        in StyleOverride baseToggleResolved,
        in StyleOverride baseLabelResolved)
    {
        Style padWrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = new Edges(1f, 0f, 1f, 0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in padWrap);

        uint rowKey = RowKeySalt ^ (uint)(flatIndex + 1);
        uint toggleKey = ToggleKeySalt ^ (uint)(flatIndex + 1);
        InteractionState rowInteraction = b.GetInteraction(rowKey);
        bool hovered = rowInteraction.IsHovered;
        bool focused = rowInteraction.IsFocused;
        bool showFocusRing = rowInteraction.ShowFocusRing;
        bool highlighted = flatIndex == _highlightedFlatIndex || hovered || focused;
        StyleConditionFlags rowConds = StyleConditionFlagsHelper.FromInteraction(in rowInteraction);

        StyleOverride rowResolved;
        if (rowConds == StyleConditionFlags.None && !highlighted && !isSelected)
        {
            rowResolved = baseRowResolved;
        }
        else
        {
            ComponentStyleContext rowCtx = ControlRootStyleHelper.WithPartConditions(in rootCtx, rowConds);
            ref readonly StyleOverride rowDefaults = ref SelectRowVisualDefaults(isSelected, highlighted);
            rowResolved = rowCtx.ResolvePart(RaviaControlStyleTargets.TreeViewRow, in rowDefaults, StyleOverride.None, out _);
        }

        Style rowStructural = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(rowMinH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            Flags = StyleFlags.RoleButton,
        };
        Style rowStyle = ApplyPartStyle(ref b, in rowStructural, in rowResolved);

        // Apply logical depth indentation post-resolve onto inline-start padding so @part row padding never wipes hierarchy indent.
        float logicalIndent = row.Depth * indentStep;
        if (logicalIndent > 0f)
        {
            rowStyle.Padding = isRtl
                ? new Edges(rowStyle.Padding.Top, rowStyle.Padding.Right + logicalIndent, rowStyle.Padding.Bottom, rowStyle.Padding.Left)
                : new Edges(rowStyle.Padding.Top, rowStyle.Padding.Right, rowStyle.Padding.Bottom, rowStyle.Padding.Left + logicalIndent);
        }

        rowStyle.Width = Dimension.Percent(100f);
        rowStyle.Direction = FlexDirection.Row;
        rowStyle.AlignItems = AlignItems.Center;
        rowStyle.Flags |= StyleFlags.RoleButton;
        ControlRootStyleHelper.EnforceTouchMinSize(ref rowStyle, _viewport.InputModality, enforceMinHeight: true);

        bool appliedSelectionFill = false;
        if (isSelected && !Unstyled)
        {
            bool interactiveBgOverridden = rowConds != StyleConditionFlags.None &&
                ((rowResolved.Mask & StyleOverrideMask.Background) != (baseRowResolved.Mask & StyleOverrideMask.Background) ||
                 !rowResolved.Values.Background.Equals(baseRowResolved.Values.Background));
            if (!interactiveBgOverridden)
            {
                rowStyle.Background = ColorToken.FromTheme(ThemeColorId.AccentMuted);
                appliedSelectionFill = true;
            }
        }

        if (showFocusRing)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref rowStyle, minWidth: 1f);
        }

        const InteractionFlags RowFlags =
            InteractionFlags.Clickable |
            InteractionFlags.Hoverable |
            InteractionFlags.Focusable |
            InteractionFlags.KeyInput |
            InteractionFlags.Ripple;

        uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, rowKey, RowFlags, RowSlotId);
        ControlRootStyleHelper.ApplyPartChannels(
            ref b,
            rowIdx,
            in rowResolved,
            glassFallbackColor: ThemeColorId.Surface,
            clearPerSideBorders: showFocusRing,
            clearGradient: appliedSelectionFill);
        string text = GetItemText(row.Item);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, rowKey, text);

        AccessibilityStates states = AccessibilityStates.None;
        if (row.HasChildren)
        {
            states |= row.IsExpanded ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed;
        }

        if (isSelected)
        {
            states |= AccessibilityStates.Selected;
        }

        if (row.IsLoading)
        {
            states |= AccessibilityStates.Busy;
        }

        if (states != AccessibilityStates.None)
        {
            b.SetAccessibilityState(rowIdx, selfId.Value, rowKey, states);
        }

        // Leading disclosure chevron (@part toggle) or per-node loading spinner.
        float chevSize = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 22f, ControlMetrics.MinTouchTargetPt);
        if (row.IsLoading)
        {
            Style spinBox = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(chevSize),
                Height = Dimension.Px(chevSize),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in spinBox);
            uint spinKey = (uint)(flatIndex + 1);
            if (!b.TryGetChild(selfId, SpinnerCallSiteId, spinKey, out Spinner? spinner, out ComponentId spinnerId))
            {
                spinner = new Spinner { Size = 14f, StrokeWidth = 2f, SuppressGlobalTargetStyle = true };
                spinnerId = b.MountChild(selfId, SpinnerCallSiteId, spinKey, spinner);
            }

            b.RenderChild(spinner, spinnerId, paramsChanged: false);
            b.CloseBox();
        }
        else if (row.HasChildren)
        {
            InteractionState toggleInteraction = b.GetInteraction(toggleKey);
            StyleConditionFlags toggleConds = StyleConditionFlagsHelper.FromInteraction(in toggleInteraction);
            ref readonly StyleOverride toggleDefaults = ref (toggleInteraction.IsHovered ? ref s_toggleHoverDefaults : ref s_toggleIdleDefaults);
            StyleOverride toggleResolved = toggleConds == StyleConditionFlags.None
                ? baseToggleResolved
                : ControlRootStyleHelper.WithPartConditions(in rootCtx, toggleConds).ResolvePart(
                    RaviaControlStyleTargets.TreeViewToggle,
                    in toggleDefaults,
                    StyleOverride.None,
                    out _);

            Style toggleStructural = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(chevSize),
                Height = Dimension.Px(chevSize),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };
            Style toggleStyle = ApplyPartStyle(ref b, in toggleStructural, in toggleResolved);
            toggleStyle.JustifyContent = JustifyContent.Center;
            toggleStyle.AlignItems = AlignItems.Center;
            toggleStyle.FlexShrink = 0f;
            toggleStyle.Flags |= StyleFlags.RoleButton;
            ControlRootStyleHelper.EnforceTouchMinSize(ref toggleStyle, _viewport.InputModality, enforceMinHeight: true, enforceMinWidth: true);
            if (_viewport.InputModality == InputModality.Touch)
            {
                if (toggleStyle.Width.Unit == DimensionUnit.Pixels && !(toggleStyle.Width.Value >= ControlMetrics.MinTouchTargetPt))
                {
                    toggleStyle.Width = Dimension.Px(ControlMetrics.MinTouchTargetPt);
                }

                if (toggleStyle.Height.Unit == DimensionUnit.Pixels && !(toggleStyle.Height.Value >= ControlMetrics.MinTouchTargetPt))
                {
                    toggleStyle.Height = Dimension.Px(ControlMetrics.MinTouchTargetPt);
                }
            }

            uint toggleIdx = b.OpenBox(
                in toggleStyle,
                selfId.Value,
                toggleKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Ripple,
                ToggleSlotId);
            ControlRootStyleHelper.ApplyPartChannels(ref b, toggleIdx, in toggleResolved, glassFallbackColor: ThemeColorId.SurfaceElevated);
            b.SetAccessibilityLabel(toggleIdx, selfId.Value, toggleKey, row.IsExpanded ? "Collapse" : "Expand");

            RaviaIcon chevIcon = row.IsExpanded
                ? RaviaIcon.ChevronDown
                : (isRtl ? RaviaIcon.ChevronLeft : RaviaIcon.ChevronRight);
            ColorToken chevColor = (toggleResolved.Mask & StyleOverrideMask.TextColor) != 0
                ? toggleStyle.TextColor
                : ColorToken.FromTheme(ThemeColorId.TextSecondary);
            Style chevStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = chevColor,
            };
            _ = b.Icon(in chevStyle, chevIcon);
            b.CloseBox();
        }
        else
        {
            Style spacer = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(chevSize),
                Height = Dimension.Px(1f),
                FlexShrink = 0f,
            };
            _ = b.Box(in spacer);
        }

        if (ItemTemplate.HasValue)
        {
            // Custom ItemTemplate owns row content; @part label is intentionally bypassed.
            var ctx = new TreeNodeContext<TItem>(
                row.Item,
                row.Key,
                row.Depth,
                row.HasChildren,
                row.IsExpanded,
                isSelected,
                row.IsLoading);
            ItemTemplate.Invoke(ref b, in ctx, itemKey: (uint)(flatIndex + 1));
        }
        else
        {
            RaviaIcon? icon = ItemIconSelector is { } iconSel ? iconSel(row.Item) : null;
            if (icon.HasValue)
            {
                Style icStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(16f),
                    Height = Dimension.Px(16f),
                    TextColor = ColorToken.FromTheme(isSelected ? ThemeColorId.Accent : ThemeColorId.TextSecondary),
                    FlexShrink = 0f,
                };
                _ = b.Icon(in icStyle, icon.Value);
            }

            StyleOverride labelResolved = rowConds == StyleConditionFlags.None
                ? baseLabelResolved
                : ControlRootStyleHelper.WithPartConditions(in rootCtx, rowConds).ResolvePart(
                    RaviaControlStyleTargets.TreeViewLabel,
                    StyleOverride.None,
                    StyleOverride.None,
                    out _);

            Style lblStructural = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = isSelected ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(isSelected && !Unstyled ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            ControlRootStyleHelper.ApplyTextTypography(ref lblStructural, in rootStyle, in resolvedRoot);
            Style lblStyle = ApplyPartStyle(ref b, in lblStructural, in labelResolved);
            lblStyle.FlexGrow = 1f;
            lblStyle.FlexShrink = 1f;
            lblStyle.MinWidth = Dimension.Px(0f);
            uint lblIdx = b.Text(in lblStyle, $"{text}");
            ControlRootStyleHelper.ApplyLabelNodeExt(ref b, lblIdx, in resolvedRoot);
            ControlRootStyleHelper.ApplyPartChannels(ref b, lblIdx, in labelResolved, glassFallbackColor: ThemeColorId.Surface);
        }

        b.CloseBox(); // row
        b.CloseBox(); // padWrap
    }

    private void HandleKeyboardNav(KeyCode key, int fallbackRowIdx)
    {
        int cur = (uint)_highlightedFlatIndex < (uint)_rowCount ? _highlightedFlatIndex : fallbackRowIdx;
        if ((uint)cur >= (uint)_rowCount)
        {
            return;
        }

        KeyCode expandKey = _lastIsRtl ? KeyCode.Left : KeyCode.Right;
        KeyCode collapseKey = _lastIsRtl ? KeyCode.Right : KeyCode.Left;

        if (key == KeyCode.Down)
        {
            MoveHighlight(Math.Min(_rowCount - 1, cur + 1));
        }
        else if (key == KeyCode.Up)
        {
            MoveHighlight(Math.Max(0, cur - 1));
        }
        else if (key == KeyCode.PageDown)
        {
            MoveHighlight(Math.Min(_rowCount - 1, cur + 8));
        }
        else if (key == KeyCode.PageUp)
        {
            MoveHighlight(Math.Max(0, cur - 8));
        }
        else if (key == KeyCode.Home)
        {
            MoveHighlight(0);
        }
        else if (key == KeyCode.End)
        {
            MoveHighlight(_rowCount - 1);
        }
        else if (key == expandKey)
        {
            FlatTreeRow<TItem> row = _rows[cur];
            if (row.HasChildren)
            {
                if (!row.IsExpanded)
                {
                    ToggleExpand(cur);
                }
                else if (cur + 1 < _rowCount && _rows[cur + 1].Depth > row.Depth)
                {
                    MoveHighlight(cur + 1);
                }
            }
        }
        else if (key == collapseKey)
        {
            FlatTreeRow<TItem> row = _rows[cur];
            if (row.HasChildren && row.IsExpanded)
            {
                ToggleExpand(cur);
            }
            else if (row.ParentFlatIndex >= 0 && row.ParentFlatIndex < _rowCount)
            {
                MoveHighlight(row.ParentFlatIndex);
            }
        }
    }

    private void MoveHighlight(int nextFlatIndex)
    {
        if ((uint)nextFlatIndex >= (uint)_rowCount)
        {
            return;
        }

        _highlightedFlatIndex = nextFlatIndex;
        _ensureVisibleIndex = nextFlatIndex;
        _ensureVisibleKey++;
        StateHasChanged();
    }
}
