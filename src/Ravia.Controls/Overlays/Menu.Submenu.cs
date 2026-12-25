namespace Ravia.Controls;

public sealed partial class Menu
{
    private static readonly StyleOverride s_surfaceVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(10f))
        .WithPadding(Edges.All(6f))
        .WithShadows(new ShadowLayer(0f, 6f, 18f, 0f, ColorToken.FromTheme(ThemeColorId.Shadow)));

    private void RenderMenuSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        RenderMenuLevel(ref b, selfId, depth: 0, Items, exiting: !IsOpen);
    }

    private void RenderMenuLevel(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int depth,
        IReadOnlyList<RaviaMenuItem>? items,
        bool exiting)
    {
        Style surfaceStyle;
        StyleOverride resolvedSurface = StyleOverride.None;
        bool highContrast = ControlAccessibilityStyle.IsHighContrast(in _a11y);
        if (depth == 0)
        {
            Style structuralSurface = global::Ravia.Style.Default with
            {
                MinWidth = Dimension.Px(196f),
                Direction = FlexDirection.Column,
                GapRow = 2f,
            };
            StyleOverride localStyle = Style;
            surfaceStyle = ControlRootStyleHelper.ResolveRoot(
                ref b,
                in structuralSurface,
                in s_surfaceVisualDefaults,
                in localStyle,
                StyleVariant,
                PublicClass,
                Unstyled,
                StyleConditionFlags.None,
                suppressGlobalRules: false,
                attachVisualEffect: true,
                out resolvedSurface);
        }
        else
        {
            surfaceStyle = global::Ravia.Style.Default with
            {
                MinWidth = Dimension.Px(196f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(10f),
                Padding = new Edges(6f, 6f, 6f, 6f),
                GapRow = 2f,
                ShadowBlur = 18f,
                ShadowOffsetY = 6f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };
        }

        ControlAccessibilityStyle.ApplyHighContrastBorder(ref surfaceStyle, in _a11y);

        uint surfIdx = b.OpenBox(in surfaceStyle);
        if (depth == 0)
        {
            ControlRootStyleHelper.ApplyChannels(ref b, surfIdx, in resolvedSurface, clearPerSideBorders: highContrast);
        }

        if (items is not null)
        {
            int count = Math.Min(items.Count, MaxMenuItems);
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);
            bool isRtl = b.IsRtl;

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

                uint key = PackItemKey(depth, i);
                bool hasSub = item.HasSubItems && depth + 1 < MaxSubmenuDepth;
                bool isSubmenuOpen = hasSub && _openPath[depth] == i;
                bool hovered = !item.IsDisabled && b.IsHovered(selfId.Value, key);
                bool focused = depth == 0 && !item.IsDisabled && b.IsFocused(selfId.Value, key);
                bool showFocusRing = depth == 0 && !item.IsDisabled && b.ShouldShowFocusRing(selfId.Value, key);
                bool highlighted = !item.IsDisabled &&
                    (i == _highlightedIndices[depth] || isSubmenuOpen || hovered || focused);

                ThemeColorId fg = item.IsDisabled
                    ? ThemeColorId.TextMuted
                    : item.IsDestructive
                        ? ThemeColorId.Danger
                        : ThemeColorId.TextPrimary;

                bool destructiveHighlighted = highlighted && item.IsDestructive;
                ColorToken rowBg = destructiveHighlighted
                    ? ColorToken.FromTheme(ThemeColorId.Surface)
                    : ColorToken.FromTheme(highlighted ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent);
                float rowBorderWidth = showFocusRing ? 2f : (destructiveHighlighted ? 1f : 0f);
                ColorToken rowBorderColor = showFocusRing
                    ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                    : (destructiveHighlighted ? ColorToken.FromTheme(ThemeColorId.Danger) : ColorToken.Transparent);

                Style rowStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    MinHeight = Dimension.Px(rowMinH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Padding = new Edges(6f, 10f, 6f, 10f),
                    GapColumn = 10f,
                    BorderRadius = Corners.All(6f),
                    Background = rowBg,
                    BorderWidth = rowBorderWidth,
                    BorderColor = rowBorderColor,
                    Flags = StyleFlags.RoleButton,
                };
                if (item.IsDisabled)
                {
                    var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
                    b.AttachVisualEffect(ref rowStyle, in dimFx);
                }

                // Child submenu rows omit Focusable so popping a submenu never drops focus from the root focus trap.
                InteractionFlags flags = item.IsDisabled
                    ? InteractionFlags.None
                    : depth == 0
                        ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Ripple
                        : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Ripple;

                uint rowIdx = b.OpenBox(
                    in rowStyle,
                    selfId.Value,
                    key,
                    flags,
                    item.IsDisabled ? ElementNode.NoEventSlot : ItemSlotId);
                b.SetAccessibilityLabel(rowIdx, selfId.Value, key, item.Label);
                AccessibilityStates itemStates = AccessibilityStates.None;
                if (item.IsDisabled)
                {
                    itemStates |= AccessibilityStates.Disabled;
                }

                if (hasSub)
                {
                    itemStates |= isSubmenuOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed;
                }

                b.SetAccessibilityState(rowIdx, selfId.Value, key, itemStates);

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

                if (hasSub)
                {
                    Style chevStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(14f),
                        Height = Dimension.Px(14f),
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in chevStyle, isRtl ? RaviaIcon.ChevronLeft : RaviaIcon.ChevronRight);
                }
                else if (!string.IsNullOrEmpty(item.Shortcut))
                {
                    Style scStyle = global::Ravia.Style.Default with
                    {
                        FontSize = 11f,
                        TextColor = ColorToken.FromTheme(item.IsDisabled ? ThemeColorId.TextMuted : ThemeColorId.TextSecondary),
                        FlexShrink = 0f,
                        Flags = StyleFlags.TextNoWrap,
                    };
                    _ = b.Text(in scStyle, $"{item.Shortcut}");
                }

                if (isSubmenuOpen)
                {
                    RenderChildSubmenuPortal(ref b, selfId, depth + 1, item.SubItems!, exiting, isRtl);
                }

                b.CloseBox();
            }
        }

        b.CloseBox();
    }

    private void RenderChildSubmenuPortal(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int childDepth,
        IReadOnlyList<RaviaMenuItem> subItems,
        bool exiting,
        bool isRtl)
    {
        Style subPortalStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
        };
        uint subPortalKey = RaviaKeys.Combine(SubmenuPortalKeySalt, (uint)childDepth);
        OverlayPlacement subPlacement = isRtl ? OverlayPlacement.LeftCenter : OverlayPlacement.RightCenter;
        ushort closeSlot = exiting ? ElementNode.NoEventSlot : (ushort)(SubmenuCloseSlotBase + childDepth);

        // Child submenu portals occlude clicks/scrolls underneath, pop 1 level on Escape via SubmenuCloseSlotBase + depth,
        // and leave outside-click dismissal + focus trapping to the root menu portal.
        _ = b.OpenOverlay(
            in subPortalStyle,
            subPlacement,
            offsetPx: 4,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: !exiting,
            componentId: selfId.Value,
            stableKey: subPortalKey,
            interaction: InteractionFlags.None,
            eventSlotId: closeSlot);

        RenderMenuLevel(ref b, selfId, childDepth, subItems, exiting);
        b.CloseOverlay();
    }

    private void HandleItemHover(int depth, int itemIndex, in RaviaMenuItem item)
    {
        if (item.IsDisabled || item.IsSeparator)
        {
            return;
        }

        bool changed = false;
        if (_activeDepth != depth)
        {
            _activeDepth = depth;
            changed = true;
        }

        if (_highlightedIndices[depth] != itemIndex)
        {
            _highlightedIndices[depth] = itemIndex;
            changed = true;
        }

        if (item.HasSubItems && depth + 1 < MaxSubmenuDepth)
        {
            if (_openPath[depth] != itemIndex)
            {
                _openPath[depth] = itemIndex;
                ClearOpenPathFrom(depth + 1);
                _highlightedIndices[depth + 1] = FindFirstEnabledIndex(item.SubItems);
                changed = true;
            }
        }
        else if (_openPath[depth] >= 0)
        {
            // Hovering a different leaf sibling at this depth closes any previously open submenu at this depth.
            ClearOpenPathFrom(depth);
            changed = true;
        }

        if (changed)
        {
            StateHasChanged();
        }
    }

    private void HandleMenuKeyDown(KeyCode key)
    {
        int depth = _activeDepth;
        IReadOnlyList<RaviaMenuItem>? items = GetItemsAtDepth(depth);
        if (items is null || items.Count == 0)
        {
            return;
        }

        KeyCode openSubKey = _lastIsRtl ? KeyCode.Left : KeyCode.Right;
        KeyCode closeSubKey = _lastIsRtl ? KeyCode.Right : KeyCode.Left;

        if (key == KeyCode.Down)
        {
            MoveHighlight(depth, items, +1);
        }
        else if (key == KeyCode.Up)
        {
            MoveHighlight(depth, items, -1);
        }
        else if (key == KeyCode.Home)
        {
            _highlightedIndices[depth] = FindFirstEnabledIndex(items);
            StateHasChanged();
        }
        else if (key == KeyCode.End)
        {
            _highlightedIndices[depth] = FindLastEnabledIndex(items);
            StateHasChanged();
        }
        else if (key == openSubKey)
        {
            int hi = _highlightedIndices[depth];
            if ((uint)hi < (uint)items.Count && items[hi].HasSubItems && depth + 1 < MaxSubmenuDepth)
            {
                OpenSubmenuAt(depth, hi, items[hi].SubItems!);
            }
        }
        else if (key == closeSubKey && depth > 0)
        {
            PopSubmenuToDepth(depth - 1);
        }
    }

    private void HandleItemClick(int depth, int itemIndex, in UiEvent e)
    {
        bool isKeyActivation = e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space;
        int effectiveDepth = isKeyActivation ? _activeDepth : depth;
        IReadOnlyList<RaviaMenuItem>? items = GetItemsAtDepth(effectiveDepth);
        if (items is null || items.Count == 0)
        {
            return;
        }

        int effectiveIndex = isKeyActivation && (uint)_highlightedIndices[effectiveDepth] < (uint)items.Count
            ? _highlightedIndices[effectiveDepth]
            : itemIndex;
        if ((uint)effectiveIndex >= (uint)items.Count)
        {
            return;
        }

        RaviaMenuItem item = items[effectiveIndex];
        if (item.IsDisabled || item.IsSeparator)
        {
            return;
        }

        if (item.HasSubItems && effectiveDepth + 1 < MaxSubmenuDepth)
        {
            OpenSubmenuAt(effectiveDepth, effectiveIndex, item.SubItems!);
            return;
        }

        ResetSubmenuState();
        IsOpenChanged.Invoke(false);
        OnSelect.Invoke(item.Id);
        StateHasChanged();
    }

    private void OpenSubmenuAt(int parentDepth, int parentItemIndex, IReadOnlyList<RaviaMenuItem> subItems)
    {
        _openPath[parentDepth] = parentItemIndex;
        ClearOpenPathFrom(parentDepth + 1);
        int nextDepth = parentDepth + 1;
        _activeDepth = nextDepth;
        _highlightedIndices[nextDepth] = FindFirstEnabledIndex(subItems);
        StateHasChanged();
    }

    private void PopSubmenuToDepth(int targetDepth)
    {
        int clamped = Math.Clamp(targetDepth, 0, MaxSubmenuDepth - 1);
        ClearOpenPathFrom(clamped);
        _activeDepth = clamped;
        StateHasChanged();
    }

    private void ClearOpenPathFrom(int startDepth)
    {
        for (int d = startDepth; d < MaxSubmenuDepth; d++)
        {
            _openPath[d] = -1;
            if (d > startDepth)
            {
                _highlightedIndices[d] = -1;
            }
        }
    }

    private IReadOnlyList<RaviaMenuItem>? GetItemsAtDepth(int depth)
    {
        if ((uint)depth >= MaxSubmenuDepth)
        {
            return null;
        }

        IReadOnlyList<RaviaMenuItem>? current = Items;
        for (int d = 0; d < depth; d++)
        {
            int idx = _openPath[d];
            if (current is null || (uint)idx >= (uint)current.Count)
            {
                return null;
            }

            current = current[idx].SubItems;
        }

        return current;
    }

    private void MoveHighlight(int depth, IReadOnlyList<RaviaMenuItem> items, int delta)
    {
        int count = Math.Min(items.Count, MaxMenuItems);
        int start = _highlightedIndices[depth];
        for (int step = 0; step < count; step++)
        {
            int idx = start < 0
                ? (delta > 0 ? 0 : count - 1)
                : ((start + delta + count) % count);
            start = idx;
            RaviaMenuItem candidate = items[idx];
            if (!candidate.IsSeparator && !candidate.IsDisabled)
            {
                _highlightedIndices[depth] = idx;
                StateHasChanged();
                return;
            }
        }
    }

    private static int FindFirstEnabledIndex(IReadOnlyList<RaviaMenuItem>? items)
    {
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

    private static int FindLastEnabledIndex(IReadOnlyList<RaviaMenuItem>? items)
    {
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
