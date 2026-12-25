namespace Ravia.Controls;

public sealed partial class Autocomplete<TItem>
{
    void IPopupSurfaceOwner.RenderPopupSurface(scoped ref FrameBuilder b, ComponentId selfId) =>
        RenderSuggestionSurface(ref b, selfId);

    void IPopupSurfaceOwner.OnPopupExitComplete() => OnSuggestionExitComplete();

    private void ClosePopup()
    {
        if (!_isOpen)
        {
            return;
        }

        _isOpen = false;
        CancelAsyncQuery();
        StateHasChanged();
    }

    private void OnSuggestionExitComplete()
    {
        if (_isOpen)
        {
            return;
        }

        _portalMounted = false;
        _highlightedFilteredIndex = -1;
        _filtered.Invalidate();
        StateHasChanged();
    }

    private IReadOnlyList<TItem>? ActiveItems => ItemsProvider is not null ? _asyncItems : Items;

    private void EnsureFilteredBuffer()
    {
        IReadOnlyList<TItem>? source = ActiveItems;
        int totalCount = source?.Count ?? 0;

        if (ItemsProvider is not null)
        {
            if (_filtered.IsStale(source, totalCount, ReadOnlySpan<byte>.Empty, _asyncVersion))
            {
                _filtered.FillSequential(source, totalCount, ReadOnlySpan<byte>.Empty, _asyncVersion);
            }

            return;
        }

        ReadOnlySpan<byte> filterUtf8 = TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;
        if (!_filtered.IsStale(source, totalCount, filterUtf8))
        {
            return;
        }

        if (source is null || totalCount == 0 || filterUtf8.IsEmpty)
        {
            _filtered.FillSequential(source, totalCount, filterUtf8);
            return;
        }

        Span<char> filterChars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, filterChars, out bool filterTruncated);
        if (query.IsEmpty && !filterTruncated)
        {
            _filtered.FillSequential(source, totalCount, filterUtf8);
            return;
        }

        _filtered.BeginRebuild(source, totalCount, filterUtf8);
        for (int i = 0; i < totalCount; i++)
        {
            TItem item = source[i];
            if (PickerSearchMatcher.MatchesText(GetItemText(item), GetItemDescription(item), query, filterUtf8, filterTruncated))
            {
                _filtered.Add(i);
            }
        }
    }

    private void RenderSuggestionSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        EnsureFilteredBuffer();

        float maxH = float.IsFinite(MaxDropdownHeight) && MaxDropdownHeight >= 80f ? MaxDropdownHeight : 260f;
        Style surfaceStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(220f),
            MaxWidth = Dimension.Px(380f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Padding = new Edges(6f, 6f, 6f, 6f),
            GapRow = 4f,
            ShadowBlur = 18f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenBox(in surfaceStyle);

        if (_isLoading)
        {
            Style loadingRow = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
                Padding = new Edges(10f, 10f, 10f, 10f),
            };
            _ = b.OpenBox(in loadingRow);
            if (!b.TryGetChild(selfId, SpinnerCallSiteId, 0u, out Spinner? spinner, out ComponentId spinnerId))
            {
                spinner = new Spinner { Size = 16f, StrokeWidth = 2f, SuppressGlobalTargetStyle = true };
                spinnerId = b.MountChild(selfId, SpinnerCallSiteId, 0u, spinner);
            }

            b.RenderChild(spinner, spinnerId, paramsChanged: false);
            Style loadText = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
            };
            _ = b.Text(in loadText, "Searching..."u8);
            b.CloseBox();
            b.CloseBox();
            return;
        }

        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxHeight = Dimension.Px(maxH),
            Direction = FlexDirection.Column,
            GapRow = 0f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<TItem>? source = ActiveItems;
        int filteredCount = _filtered.Count;
        if (source is not null && filteredCount > 0)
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
            bool hasCurrent = ResolveHasValue();
            for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
            {
                int srcIdx = _filtered[fi];
                if ((uint)srcIdx >= (uint)source.Count)
                {
                    continue;
                }

                TItem item = source[srcIdx];
                bool isSelected = hasCurrent && comparer.Equals(item, Value);
                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderSuggestionRow(ref b, selfId, srcIdx, fi, in item, isSelected, rowMinH);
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
            if (string.IsNullOrEmpty(EmptyText))
            {
                _ = b.Text(in emptyStyle, "No results"u8);
            }
            else
            {
                _ = b.Text(in emptyStyle, $"{EmptyText}");
            }
        }

        b.CloseScrollView();
        b.CloseBox();
    }

    private void RenderSuggestionRow(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int sourceIndex,
        int filteredIndex,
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

        uint key = OptionKeySalt ^ (uint)(sourceIndex + 1);
        bool hovered = b.IsHovered(selfId.Value, key);
        bool highlighted = filteredIndex == _highlightedFilteredIndex || hovered;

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
            Flags = StyleFlags.RoleButton,
        };

        // Intentionally non-Focusable so clicking/hovering suggestions never steals focus from inline <TextInput>.
        uint rowIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Ripple,
            OptionSlotId);
        string text = GetItemText(item);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, key, text);
        b.SetAccessibilityState(
            rowIdx,
            selfId.Value,
            key,
            (isSelected || highlighted) ? AccessibilityStates.Selected : AccessibilityStates.None);

        if (ItemTemplate.HasValue)
        {
            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(sourceIndex + 1));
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

        b.CloseBox(); // row
        b.CloseBox(); // wrap
    }

    private void HandleOptionClick(uint stableKey)
    {
        IReadOnlyList<TItem>? source = ActiveItems;
        int idx = (int)(stableKey ^ OptionKeySalt) - 1;
        if (source is not null && (uint)idx < (uint)source.Count)
        {
            CommitItem(source[idx]);
        }
    }

    private void CommitHighlightedItem()
    {
        EnsureFilteredBuffer();
        IReadOnlyList<TItem>? source = ActiveItems;
        if (source is null || (uint)_highlightedFilteredIndex >= (uint)_filtered.Count)
        {
            return;
        }

        int srcIdx = _filtered[_highlightedFilteredIndex];
        if ((uint)srcIdx < (uint)source.Count)
        {
            CommitItem(source[srcIdx]);
        }
    }

    private void CommitItem(TItem item)
    {
        CancelAsyncQuery();
        _isLoading = false;
        _isOpen = false;
        _lastSyncedValue = item;
        _lastSyncedHasValue = true;
        Value = item;
        SyncInputText(GetItemText(item));
        ValueChanged.Invoke(item);
        StateHasChanged();
    }

    private void MoveHighlight(int delta)
    {
        EnsureFilteredBuffer();
        int count = _filtered.Count;
        if (count == 0)
        {
            return;
        }

        int next;
        if (Math.Abs(delta) > 1)
        {
            next = _highlightedFilteredIndex < 0
                ? (delta > 0 ? 0 : count - 1)
                : Math.Clamp(_highlightedFilteredIndex + delta, 0, count - 1);
        }
        else
        {
            next = _highlightedFilteredIndex < 0
                ? (delta > 0 ? 0 : count - 1)
                : ((_highlightedFilteredIndex + delta + count) % count);
        }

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

    private AutocompleteSheetModal<TItem> CreateSheetModal() => new()
    {
        Items = Items,
        ItemsProvider = ItemsProvider,
        ItemTextSelector = ItemTextSelector,
        ItemDescriptionSelector = ItemDescriptionSelector,
        ItemTemplate = ItemTemplate,
        InitialQuery = GetInputText(InputKey),
        EmptyText = EmptyText,
        DebounceMs = DebounceMs,
        MinQueryLength = MinQueryLength,
        Clearable = Clearable && ResolveHasValue(),
        HasSelectedValue = ResolveHasValue(),
        SelectedValue = Value,
    };

    private void OpenAdaptiveSheet()
    {
        if (_sheetOpen || _overlayService is null)
        {
            return;
        }

        _sheetOpen = true;
        StateHasChanged();

        string title = SheetTitle ?? Placeholder ?? "Search";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<AutocompleteSheetResult<TItem>> result = await service
                    .ShowSheetAsync<AutocompleteSheetResult<TItem>>(
                        new SheetOptions(title, CompactHeightFraction: 0.7f),
                        CreateSheetModal)
                    .ConfigureAwait(true);

                if (IsUnmounted || Disabled)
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

internal readonly record struct AutocompleteSheetResult<TItem>(bool Cleared, TItem Item);

/// <summary>
/// Compact modal sheet for <see cref="Autocomplete{TItem}"/> supporting both synchronous <see cref="Items"/>
/// and asynchronous <see cref="ItemsProvider"/> queries with generation-guarded cancellation.
/// </summary>
internal sealed class AutocompleteSheetModal<TItem> : RaviaModalComponent<AutocompleteSheetResult<TItem>>
{
    private const uint SearchInputKey = 0x4153_494Eu; // 'ASIN'
    private const uint ScrollKey = 0x4153_5356u; // 'ASSV'
    private const uint VirtualizeKey = 0x4153_5652u; // 'ASVR'
    private const uint ClearBtnKey = 0x4153_434Cu; // 'ASCL'
    private const uint OptionKeySalt = 0x4153_4F50u; // 'ASOP'
    private const uint SpinnerCallSiteId = 1u;

    private const ushort SearchSlotId = 1;
    private const ushort OptionSlotId = 2;
    private const ushort ClearSlotId = 3;

    private readonly FilteredIndexBuffer _filtered = new();
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);
    private IReadOnlyList<TItem>? _asyncItems;
    private CancellationTokenSource? _asyncCts;
    private long _asyncGeneration;
    private int _asyncVersion;
    private bool _isLoading;
    private bool _initializedQuery;

    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    [Parameter]
    public Func<string, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? ItemsProvider { get; set; }

    [Parameter]
    public Func<TItem, string>? ItemTextSelector { get; set; }

    [Parameter]
    public Func<TItem, string?>? ItemDescriptionSelector { get; set; }

    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    [Parameter]
    public string? InitialQuery { get; set; }

    [Parameter]
    public string? EmptyText { get; set; }

    [Parameter]
    public int DebounceMs { get; set; }

    [Parameter]
    public int MinQueryLength { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

    [Parameter]
    public bool HasSelectedValue { get; set; }

    [Parameter]
    public TItem? SelectedValue { get; set; }

    public override void OnUnmount()
    {
        CancelAsync();
        _filtered.Clear();
        _asyncItems = null;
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
        bool seedInitial = !_initializedQuery;
        if (seedInitial)
        {
            _initializedQuery = true;
            if (ItemsProvider is not null && MeetsMinQueryLengthString(InitialQuery))
            {
                StartAsyncQuery(InitialQuery ?? string.Empty);
            }
        }

        Style root = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 10f,
        };
        _ = b.OpenBox(in root);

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
            value: seedInitial ? InitialQuery : null,
            hasControlledValue: seedInitial && !string.IsNullOrEmpty(InitialQuery),
            placeholderUtf8: "Type to search..."u8,
            isPassword: false,
            isReadOnly: false,
            componentId: selfId.Value,
            stableKey: SearchInputKey,
            eventSlotId: SearchSlotId);

        EnsureFiltered();

        if (_isLoading)
        {
            Style loadRow = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
                Padding = new Edges(8f, 8f, 8f, 8f),
            };
            _ = b.OpenBox(in loadRow);
            if (!b.TryGetChild(selfId, SpinnerCallSiteId, 0u, out Spinner? spinner, out ComponentId spinnerId))
            {
                spinner = new Spinner { Size = 16f, StrokeWidth = 2f, SuppressGlobalTargetStyle = true };
                spinnerId = b.MountChild(selfId, SpinnerCallSiteId, 0u, spinner);
            }

            b.RenderChild(spinner, spinnerId, paramsChanged: false);
            Style loadLbl = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
            };
            _ = b.Text(in loadLbl, "Searching..."u8);
            b.CloseBox();
        }
        else
        {
            Style scrollStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MaxHeight = Dimension.Px(340f),
                Direction = FlexDirection.Column,
                GapRow = 0f,
            };
            _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

            IReadOnlyList<TItem>? source = ItemsProvider is not null ? _asyncItems : Items;
            int filteredCount = _filtered.Count;
            float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 38f, ControlMetrics.ComfortableTouchTargetPt);

            if (source is not null && filteredCount > 0)
            {
                VirtualizeWindow window = b.BeginVirtualize(
                    selfId.Value,
                    VirtualizeKey,
                    itemCount: filteredCount,
                    estimatedItemSize: rowMinH + 4f,
                    overscan: 4,
                    resetKey: _filtered.ResetKey,
                    orientation: Orientation.Vertical);

                for (int fi = window.StartIndex; fi < window.EndIndex; fi++)
                {
                    int srcIdx = _filtered[fi];
                    if ((uint)srcIdx >= (uint)source.Count)
                    {
                        continue;
                    }

                    TItem item = source[srcIdx];
                    _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                    RenderSheetRow(ref b, selfId, srcIdx, in item, rowMinH);
                    b.EndVirtualizeItem();
                }

                b.EndVirtualize(in window);
            }
            else
            {
                Style emptyStyle = global::Ravia.Style.Default with
                {
                    FontSize = 14f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                    Padding = new Edges(12f, 12f, 12f, 12f),
                };
                if (string.IsNullOrEmpty(EmptyText))
                {
                    _ = b.Text(in emptyStyle, "No results"u8);
                }
                else
                {
                    _ = b.Text(in emptyStyle, $"{EmptyText}");
                }
            }

            b.CloseScrollView();
        }

        if (Clearable)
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
            if (!MeetsMinQueryLength())
            {
                CancelAsync();
                _isLoading = false;
                _asyncItems = null;
                _asyncVersion++;
                _filtered.Clear();
            }
            else if (ItemsProvider is not null)
            {
                StartAsyncQuery(GetInputText(SearchInputKey));
            }
            else
            {
                EnsureFiltered();
            }

            StateHasChanged();
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            Modal?.Close(new AutocompleteSheetResult<TItem>(Cleared: true, Item: default!));
            return;
        }

        if (slotId == OptionSlotId && e.Kind == UiEventKind.Click)
        {
            IReadOnlyList<TItem>? source = ItemsProvider is not null ? _asyncItems : Items;
            int idx = (int)(e.StableKey ^ OptionKeySalt) - 1;
            if (source is not null && (uint)idx < (uint)source.Count)
            {
                Modal?.Close(new AutocompleteSheetResult<TItem>(Cleared: false, Item: source[idx]));
            }
        }
    }

    private void RenderSheetRow(scoped ref FrameBuilder b, ComponentId selfId, int srcIdx, in TItem item, float rowMinH)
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
        bool isSelected = HasSelectedValue && EqualityComparer<TItem>.Default.Equals(item, SelectedValue);
        bool highlighted = isSelected || hovered || b.IsFocused(selfId.Value, key);
        Style rowStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(rowMinH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(8f, 12f, 8f, 12f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : (isSelected ? ThemeColorId.AccentMuted : ThemeColorId.Transparent)),
            Flags = StyleFlags.RoleButton,
        };
        uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, key, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, OptionSlotId);
        string text = GetText(item);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, key, text);
        b.SetAccessibilityState(rowIdx, selfId.Value, key, highlighted ? AccessibilityStates.Selected : AccessibilityStates.None);

        if (ItemTemplate.HasValue)
        {
            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(srcIdx + 1));
        }
        else
        {
            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 15f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in lblStyle, $"{text}");
        }

        b.CloseBox();
        b.CloseBox();
    }

    private bool MeetsMinQueryLength()
    {
        int minLen = MinQueryLength;
        if (minLen <= 0)
        {
            return true;
        }

        return TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> utf8) &&
               System.Text.Encoding.UTF8.GetCharCount(utf8) >= minLen;
    }

    private bool MeetsMinQueryLengthString(string? query) =>
        MinQueryLength <= 0 || (!string.IsNullOrEmpty(query) && query.Length >= MinQueryLength);

    private void EnsureFiltered()
    {
        if (!MeetsMinQueryLength())
        {
            _filtered.Clear();
            return;
        }

        IReadOnlyList<TItem>? source = ItemsProvider is not null ? _asyncItems : Items;
        int totalCount = source?.Count ?? 0;
        if (ItemsProvider is not null)
        {
            if (_filtered.IsStale(source, totalCount, ReadOnlySpan<byte>.Empty, _asyncVersion))
            {
                _filtered.FillSequential(source, totalCount, ReadOnlySpan<byte>.Empty, _asyncVersion);
            }

            return;
        }

        ReadOnlySpan<byte> filterUtf8 = TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;
        if (!_filtered.IsStale(source, totalCount, filterUtf8))
        {
            return;
        }

        if (source is null || totalCount == 0 || filterUtf8.IsEmpty)
        {
            _filtered.FillSequential(source, totalCount, filterUtf8);
            return;
        }

        Span<char> chars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, chars, out bool truncated);
        if (query.IsEmpty && !truncated)
        {
            _filtered.FillSequential(source, totalCount, filterUtf8);
            return;
        }

        _filtered.BeginRebuild(source, totalCount, filterUtf8);
        for (int i = 0; i < totalCount; i++)
        {
            TItem item = source[i];
            string? desc = ItemDescriptionSelector is { } ds ? ds(item) : null;
            if (PickerSearchMatcher.MatchesText(GetText(item), desc, query, filterUtf8, truncated))
            {
                _filtered.Add(i);
            }
        }
    }

    private void StartAsyncQuery(string query)
    {
        Func<string, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? provider = ItemsProvider;
        if (provider is null)
        {
            return;
        }

        CancelAsync();
        long gen = ++_asyncGeneration;
        var cts = new CancellationTokenSource();
        _asyncCts = cts;
        CancellationToken ct = cts.Token;
        _isLoading = true;
        int debounce = DebounceMs;

        RunAsync(async () =>
        {
            try
            {
                if (debounce > 0)
                {
                    await Task.Delay(debounce, ct).ConfigureAwait(true);
                }

                if (IsUnmounted || ct.IsCancellationRequested || gen != _asyncGeneration)
                {
                    return;
                }

                IReadOnlyList<TItem> results = await provider(query, ct).ConfigureAwait(true);
                if (IsUnmounted || ct.IsCancellationRequested || gen != _asyncGeneration)
                {
                    return;
                }

                _asyncItems = results;
                _asyncVersion++;
                _isLoading = false;
                StateHasChanged();
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Faulted provider clears loading spinner and settles to 0% idle CPU.
            }
            finally
            {
                bool stoppedLoading = false;
                if (ReferenceEquals(_asyncCts, cts))
                {
                    _asyncCts = null;
                    if (gen == _asyncGeneration && _isLoading)
                    {
                        _isLoading = false;
                        stoppedLoading = true;
                    }
                }

                cts.Dispose();
                if (stoppedLoading && !IsUnmounted)
                {
                    StateHasChanged();
                }
            }
        });
    }

    private void CancelAsync()
    {
        _asyncGeneration++;
        CancellationTokenSource? cts = _asyncCts;
        _asyncCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private string GetText(TItem item) =>
        ItemTextSelector is { } sel ? (sel(item) ?? string.Empty) : (item?.ToString() ?? string.Empty);
}
