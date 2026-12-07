namespace Ravia.A2Ui;

public sealed partial class A2UiSurface
{
    private void RenderFlex(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiFlexProps props,
        A2UiSlotEntry slotEntry,
        bool isRow,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey)
    {
        Style style = global::Ravia.Style.Default with
        {
            Direction = isRow ? FlexDirection.Row : FlexDirection.Column,
            AlignItems = MapAlign(props.Align, isRow),
            JustifyContent = MapJustify(props.Justify),
            GapColumn = isRow ? props.Gap : 0f,
            GapRow = isRow ? 0f : props.Gap,
        };
        ApplyWeight(ref style, record.Weight);

        uint idx = isRow ? b.OpenRow(in style, selfId.Value, stableKey) : b.OpenCol(in style, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, idx, selfId, stableKey, record, slotEntry);

        RenderChildList(ref b, selfId, state, in props.Children, slotEntry, scopePrefix, scopeStableHash, renderDepth, visitedBits);

        if (isRow) b.CloseRow();
        else b.CloseCol();
    }

    private void RenderList(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiListProps props,
        A2UiSlotEntry slotEntry,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey)
    {
        Style scrollStyle = global::Ravia.Style.Default with
        {
            Direction = props.Horizontal ? FlexDirection.Row : FlexDirection.Column,
            AlignItems = MapAlign(props.Align, props.Horizontal),
            GapColumn = props.Horizontal ? props.Gap : 0f,
            GapRow = props.Horizontal ? 0f : props.Gap,
            MaxHeight = props.Horizontal ? Dimension.Auto : Dimension.Px(props.MaxHeight ?? EffectiveOptions.DefaultListMaxHeight),
        };
        ApplyWeight(ref scrollStyle, record.Weight);

        ScrollDirection dir = props.Horizontal ? ScrollDirection.Horizontal : ScrollDirection.Vertical;
        uint scrollIdx = b.OpenScrollView(in scrollStyle, dir, showScrollbar: true, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, scrollIdx, selfId, stableKey, record, slotEntry);

        if (props.Children.IsTemplate && !string.IsNullOrEmpty(props.Children.TemplateComponentId) &&
            !string.IsNullOrEmpty(props.Children.TemplatePath))
        {
            if (state.TryGetComponentSlot(props.Children.TemplateComponentId, out int templateSlot) &&
                state.DataModel.TryGetValue(props.Children.TemplatePath, out A2UiValue arrVal, out _, scopePrefix) &&
                arrVal.Kind == A2UiValueKind.Array)
            {
                int totalCount = Math.Min(state.DataModel.GetArrayLength(arrVal.ContainerHandle), state.Limits.MaxTemplateItems);
                string[] scopes = GetOrBuildTemplateScopes(slotEntry, props.Children.TemplatePath, scopePrefix, totalCount);

                // Restrict BeginVirtualize strictly to bounded vertical template lists.
                if (!props.Horizontal && totalCount > 0)
                {
                    uint virtKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x5649_5254u);
                    VirtualizeWindow window = b.BeginVirtualize(selfId.Value, virtKey, totalCount, estimatedItemSize: 44f, overscan: 3);
                    int slotIdx = 0;
                    for (int i = window.StartIndex; i < window.EndIndex; i++)
                    {
                        b.BeginVirtualizeItem(slotIdx++, i);
                        RenderTemplateItem(ref b, selfId, state, templateSlot, arrVal.ContainerHandle, scopes[i], i, renderDepth, visitedBits);
                        b.EndVirtualizeItem();
                    }

                    b.EndVirtualize(in window);
                }
                else
                {
                    for (int i = 0; i < totalCount; i++)
                    {
                        RenderTemplateItem(ref b, selfId, state, templateSlot, arrVal.ContainerHandle, scopes[i], i, renderDepth, visitedBits);
                    }
                }
            }
        }
        else
        {
            RenderChildList(ref b, selfId, state, in props.Children, slotEntry, scopePrefix, scopeStableHash, renderDepth, visitedBits);
        }

        b.CloseScrollView();
    }

    private static string[] GetOrBuildTemplateScopes(
        A2UiSlotEntry slotEntry,
        string templatePath,
        string? scopePrefix,
        int totalCount)
    {
        if (string.Equals(slotEntry.CachedTemplatePath, templatePath, StringComparison.Ordinal) &&
            string.Equals(slotEntry.CachedTemplateScopePrefix, scopePrefix, StringComparison.Ordinal) &&
            slotEntry.CachedTemplateScopes is { } existing &&
            existing.Length >= totalCount)
        {
            return existing;
        }

        string basePointer = A2UiPointer.Resolve(templatePath, scopePrefix);
        var scopes = totalCount == 0 ? Array.Empty<string>() : new string[totalCount];
        for (int i = 0; i < totalCount; i++)
        {
            scopes[i] = A2UiPointer.AppendIndex(basePointer, i);
        }

        slotEntry.CachedTemplatePath = templatePath;
        slotEntry.CachedTemplateScopePrefix = scopePrefix;
        slotEntry.CachedTemplateBase = basePointer;
        slotEntry.CachedTemplateScopes = scopes;
        return scopes;
    }

    private void RenderTemplateItem(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        int templateSlot,
        int arrayHandle,
        string itemScope,
        int index,
        int renderDepth,
        scoped Span<ulong> visitedBits)
    {
        uint itemStableHash;
        if (state.DataModel.TryGetArrayItem(arrayHandle, index, out A2UiValue elem) && elem.StableNodeId != 0u)
        {
            itemStableHash = elem.StableNodeId;
        }
        else
        {
            itemStableHash = unchecked((uint)(index + 1) * 2654435761u);
        }

        RenderComponentBySlot(
            ref b,
            selfId,
            state,
            templateSlot,
            itemScope,
            itemStableHash,
            renderDepth + 1,
            visitedBits,
            modalTriggerSlot: -1,
            modalTriggerSlotKey: 0UL);
    }

    private void RenderChildList(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        in A2UiChildList childList,
        A2UiSlotEntry slotEntry,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits)
    {
        if (childList.IsTemplate)
        {
            if (string.IsNullOrEmpty(childList.TemplateComponentId) || string.IsNullOrEmpty(childList.TemplatePath))
            {
                return;
            }

            if (state.TryGetComponentSlot(childList.TemplateComponentId, out int templateSlot) &&
                state.DataModel.TryGetValue(childList.TemplatePath, out A2UiValue arrVal, out _, scopePrefix) &&
                arrVal.Kind == A2UiValueKind.Array)
            {
                int total = Math.Min(state.DataModel.GetArrayLength(arrVal.ContainerHandle), state.Limits.MaxTemplateItems);
                string[] scopes = GetOrBuildTemplateScopes(slotEntry, childList.TemplatePath, scopePrefix, total);
                for (int i = 0; i < total; i++)
                {
                    RenderTemplateItem(ref b, selfId, state, templateSlot, arrVal.ContainerHandle, scopes[i], i, renderDepth, visitedBits);
                }
            }

            return;
        }

        if (childList.StaticIds is not { Length: > 0 } ids)
        {
            return;
        }

        for (int i = 0; i < ids.Length; i++)
        {
            if (state.TryGetComponentSlot(ids[i], out int childSlot))
            {
                RenderComponentBySlot(
                    ref b,
                    selfId,
                    state,
                    childSlot,
                    scopePrefix,
                    scopeStableHash,
                    renderDepth + 1,
                    visitedBits,
                    modalTriggerSlot: -1,
                    modalTriggerSlotKey: 0UL);
            }
        }
    }

    private void RenderCard(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiCardProps props,
        A2UiSlotEntry slotEntry,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey)
    {
        Style cardStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = new Edges(14f, 16f, 14f, 16f),
            BorderRadius = Corners.All(12f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            GapRow = 8f,
        };
        ApplyWeight(ref cardStyle, record.Weight);

        uint idx = b.OpenCol(in cardStyle, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, idx, selfId, stableKey, record, slotEntry);

        if (!string.IsNullOrEmpty(props.ChildId) && state.TryGetComponentSlot(props.ChildId, out int childSlot))
        {
            RenderComponentBySlot(ref b, selfId, state, childSlot, scopePrefix, scopeStableHash, renderDepth + 1, visitedBits, -1, 0UL);
        }

        b.CloseCol();
    }

    private void RenderTabs(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiTabsProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey)
    {
        int tabCount = props.Tabs.Length;
        if (tabCount == 0)
        {
            return;
        }

        if (slotEntry.ActiveTabIndex < 0 || slotEntry.ActiveTabIndex >= tabCount)
        {
            slotEntry.ActiveTabIndex = Math.Clamp(slotEntry.ActiveTabIndex, 0, tabCount - 1);
        }

        if (cacheDirty || slotEntry.CachedTabTitleUtf8 is null || slotEntry.CachedTabTitleUtf8.Length != tabCount)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            slotEntry.CachedTabTitleUtf8 = new byte[tabCount][];
            for (int i = 0; i < tabCount; i++)
            {
                A2UiDynamicValue tabTitleDyn = props.Tabs[i].Title;
                string title = EvaluateToString(in tabTitleDyn, in evalCtx);
                slotEntry.CachedTabTitleUtf8[i] = string.IsNullOrEmpty(title)
                    ? System.Text.Encoding.UTF8.GetBytes($"Tab {i + 1}")
                    : System.Text.Encoding.UTF8.GetBytes(title);
            }
        }

        Style outerStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 10f,
        };
        ApplyWeight(ref outerStyle, record.Weight);

        uint rootIdx = b.OpenCol(in outerStyle, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, rootIdx, selfId, stableKey, record, slotEntry);

        Style barStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 6f,
            Padding = new Edges(4f, 4f, 4f, 4f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        uint barKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x5441_4242u);
        uint barIdx = b.OpenRow(in barStyle, selfId.Value, barKey);
        b.SetAccessibilityRole(barIdx, selfId.Value, barKey, AccessibilityRole.TabList);

        for (int i = 0; i < tabCount; i++)
        {
            bool active = i == slotEntry.ActiveTabIndex;
            uint tabKey = ComputeStableKey(record.SlotIndex, scopeStableHash, (uint)(0x5441_4200 + i));
            Style tabStyle = global::Ravia.Style.Default with
            {
                Padding = new Edges(8f, 12f, 8f, 12f),
                BorderRadius = Corners.All(6f),
                Background = active ? ColorToken.FromTheme(ThemeColorId.Accent) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };

            uint tabIdx = b.OpenButton(
                in tabStyle,
                selfId.Value,
                tabKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                TabEventSlot);
            b.SetAccessibilityRole(tabIdx, selfId.Value, tabKey, AccessibilityRole.Tab);
            b.SetAccessibilityValue(tabIdx, selfId.Value, tabKey, active ? "Selected"u8 : "Unselected"u8);
            b.BindKeyedEvent(selfId, tabKey, TabEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex, i), s_onTabClick);

            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = active ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(active ? ThemeColorId.TextPrimary : ThemeColorId.TextSecondary),
            };
            _ = b.Text(in lblStyle, slotEntry.CachedTabTitleUtf8[i]);
            b.CloseButton();
        }

        b.CloseRow();

        string activeChildId = props.Tabs[slotEntry.ActiveTabIndex].ChildId;
        if (state.TryGetComponentSlot(activeChildId, out int childSlot))
        {
            RenderComponentBySlot(ref b, selfId, state, childSlot, scopePrefix, scopeStableHash, renderDepth + 1, visitedBits, -1, 0UL);
        }

        b.CloseCol();
    }

    private void RenderModal(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiModalProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string title = EvaluateToString(in props.Title, in evalCtx);
            A2UiSlotEntry.WriteUtf8(title, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);
        }

        Style wrapStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column };
        uint rootIdx = b.OpenCol(in wrapStyle, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, rootIdx, selfId, stableKey, record, slotEntry);

        // Render trigger: if trigger is a Button, pass modalTriggerSlot so clicking the Button opens this modal;
        // otherwise wrap trigger in a clickable Box.
        if (!string.IsNullOrEmpty(props.TriggerChildId) && state.TryGetComponentSlot(props.TriggerChildId, out int trigSlot))
        {
            A2UiComponentRecord trigRec = state.GetComponentBySlot(trigSlot);
            if (trigRec.BasicKind == A2UiBasicComponentKind.Button)
            {
                RenderComponentBySlot(
                    ref b,
                    selfId,
                    state,
                    trigSlot,
                    scopePrefix,
                    scopeStableHash,
                    renderDepth + 1,
                    visitedBits,
                    modalTriggerSlot: record.SlotIndex,
                    modalTriggerSlotKey: slotKey);
            }
            else
            {
                uint trigWrapKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x4D54_5247u);
                Style trigStyle = global::Ravia.Style.Default;
                _ = b.OpenBox(
                    in trigStyle,
                    selfId.Value,
                    trigWrapKey,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    ModalTriggerEventSlot);
                b.BindKeyedEvent(selfId, trigWrapKey, ModalTriggerEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onModalTriggerClick);
                RenderComponentBySlot(ref b, selfId, state, trigSlot, scopePrefix, scopeStableHash, renderDepth + 1, visitedBits, -1, 0UL);
                b.CloseBox();
            }
        }

        if (slotEntry.IsModalOpen)
        {
            uint overlayKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x4D4F_564Cu);
            Style overlayStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };

            // Path A locked Modal hierarchy: dismissOnOutsideClick: false + dimmed clickable backdrop Box as earlier SIBLING
            // behind the dialog panel OpenBox + Escape UiEventKind.Close.
            _ = b.OpenOverlay(
                in overlayStyle,
                OverlayPlacement.ViewportCenter,
                offsetPx: 0,
                dismissOnOutsideClick: false,
                trapFocus: true,
                occludesPointer: true,
                selfId.Value,
                overlayKey,
                InteractionFlags.None,
                ModalCloseEventSlot);
            b.BindKeyedEvent(selfId, overlayKey, ModalCloseEventSlot, UiEventKind.Close, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onModalClose);

            uint backdropKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x4D42_434Bu);
            Style backdropStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = Edges.All(0f),
                Background = ColorToken.FromRgba(0, 0, 0, 153),
            };
            _ = b.Box(in backdropStyle, selfId.Value, backdropKey, InteractionFlags.Clickable, ModalCloseEventSlot);
            b.BindKeyedEvent(selfId, backdropKey, ModalCloseEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onModalClose);

            Style dialogStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                MinWidth = Dimension.Px(300f),
                MaxWidth = Dimension.Px(540f),
                Padding = new Edges(18f, 20f, 18f, 20f),
                BorderRadius = Corners.All(14f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                GapRow = 12f,
            };
            _ = b.OpenCol(in dialogStyle);

            // Header with optional title and close button
            Style hdrStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.SpaceBetween,
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenRow(in hdrStyle);
            if (slotEntry.CachedLabelUtf8Length > 0)
            {
                Style titleStyle = global::Ravia.Style.Default with
                {
                    FontSize = 16f,
                    FontWeight = 700,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = b.Text(in titleStyle, slotEntry.LabelUtf8Span);
            }
            else
            {
                _ = b.Box(global::Ravia.Style.Default);
            }

            uint closeBtnKey = ComputeStableKey(record.SlotIndex, scopeStableHash, 0x4D43_4C53u);
            Style closeBtnStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(28f),
                Height = Dimension.Px(28f),
                BorderRadius = Corners.All(6f),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };
            uint closeBtnIdx = b.OpenButton(
                in closeBtnStyle,
                selfId.Value,
                closeBtnKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ModalCloseEventSlot);
            b.SetAccessibilityLabel(closeBtnIdx, selfId.Value, closeBtnKey, "Close modal");
            b.BindKeyedEvent(selfId, closeBtnKey, ModalCloseEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onModalClose);
            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in iconStyle, RaviaIcon.Close);
            b.CloseButton();
            b.CloseRow();

            if (!string.IsNullOrEmpty(props.ContentChildId) && state.TryGetComponentSlot(props.ContentChildId, out int contentSlot))
            {
                RenderComponentBySlot(ref b, selfId, state, contentSlot, scopePrefix, scopeStableHash, renderDepth + 1, visitedBits, -1, 0UL);
            }

            b.CloseCol();
            b.CloseOverlay();
        }

        b.CloseCol();
    }

    private void RenderDivider(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiComponentRecord record,
        A2UiDividerProps props,
        A2UiSlotEntry slotEntry,
        uint stableKey)
    {
        Style style = props.Vertical
            ? global::Ravia.Style.Default with
            {
                Width = Dimension.Px(1f),
                Height = Dimension.Percent(100f),
                MinHeight = Dimension.Px(16f),
                Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            }
            : global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(1f),
                Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };

        uint idx = b.Box(in style, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, idx, selfId, stableKey, record, slotEntry);
    }

    private void HandleTabClick(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            if (entry.ActiveTabIndex != key.SubIndex)
            {
                entry.ActiveTabIndex = key.SubIndex;
                StateHasChanged();
            }
        }
    }

    private void HandleModalTriggerClick(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            entry.IsModalOpen = true;
            StateHasChanged();
        }
    }

    private void HandleModalClose(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind is not (UiEventKind.Click or UiEventKind.Close)) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null && entry.IsModalOpen)
        {
            entry.IsModalOpen = false;
            StateHasChanged();
        }
    }

    private static AlignItems MapAlign(string? align, bool isRow) => align switch
    {
        "start" or "flex-start" => AlignItems.FlexStart,
        "center" => AlignItems.Center,
        "end" or "flex-end" => AlignItems.FlexEnd,
        "stretch" => AlignItems.Stretch,
        _ => isRow ? AlignItems.Center : AlignItems.Stretch,
    };

    private static JustifyContent MapJustify(string? justify) => justify switch
    {
        "center" => JustifyContent.Center,
        "end" or "flex-end" => JustifyContent.FlexEnd,
        "spaceBetween" or "space-between" => JustifyContent.SpaceBetween,
        "spaceAround" or "space-around" => JustifyContent.SpaceAround,
        "spaceEvenly" or "space-evenly" => JustifyContent.SpaceEvenly,
        _ => JustifyContent.FlexStart,
    };
}
