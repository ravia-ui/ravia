namespace Ravia.Controls;

/// <summary>
/// Virtualized adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="Select"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode,
/// supporting both single-select and buffered multi-select (<c>Done</c> / <c>Clear All</c>).
/// </summary>
internal sealed class SelectSheetModal : RaviaModalComponent<SelectSheetResult>
{
    private const uint SearchInputKey = 0x5353_4D53u; // 'SSMS'
    private const uint ScrollKey = 0x5353_4D56u; // 'SSMV'
    private const uint VirtualizeKey = 0x5353_5652u; // 'SSVR'
    private const uint ClearBtnKey = 0x5353_4D43u; // 'SSMC'
    private const uint DoneBtnKey = 0x5353_4D44u; // 'SSMD'
    private const uint OptionKeySalt = 0x5353_4F50u; // 'SSOP'
    private const ushort SearchSlotId = 1;
    private const ushort OptionSlotId = 2;
    private const ushort ClearSlotId = 3;
    private const ushort DoneSlotId = 4;

    private readonly FilteredIndexBuffer _filtered = new();
    private readonly HashSet<string> _bufferedSelection = new(StringComparer.Ordinal);
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);
    private bool _bufferedInitialized;

    [Parameter]
    public IReadOnlyList<SelectOption>? Options { get; set; }

    [Parameter]
    public string? SelectedValue { get; set; }

    [Parameter]
    public bool MultiSelect { get; set; }

    [Parameter]
    public IReadOnlyList<string>? SelectedValues { get; set; }

    [Parameter]
    public bool Searchable { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

    protected override void OnInitialized()
    {
        InitializeBufferedSelection();
    }

    protected override void OnParametersSet()
    {
        if (!_bufferedInitialized)
        {
            InitializeBufferedSelection();
        }
    }

    public override void OnUnmount()
    {
        _filtered.Clear();
        _bufferedSelection.Clear();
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
        EnsureFilteredBuffer();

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

        IReadOnlyList<SelectOption>? options = Options;
        int filteredCount = _filtered.Count;
        float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 38f, ControlMetrics.ComfortableTouchTargetPt);

        if (options is not null && filteredCount > 0)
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
                if ((uint)srcIdx >= (uint)options.Count)
                {
                    continue;
                }

                SelectOption opt = options[srcIdx];
                _ = b.BeginVirtualizeItem(window.SlotIndex, fi, Orientation.Vertical);
                RenderSheetOptionRow(ref b, selfId, srcIdx, in opt, rowMinH);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in window);
        }
        else
        {
            Style empty = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.Text(in empty, "No matching options"u8);
        }

        b.CloseScrollView();
        RenderFooterActions(ref b, selfId);
        b.CloseBox();
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == SearchSlotId && e.Kind == UiEventKind.Input)
        {
            EnsureFilteredBuffer();
            StateHasChanged();
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            if (MultiSelect)
            {
                _bufferedSelection.Clear();
                StateHasChanged();
            }
            else
            {
                Modal?.Close(new SelectSheetResult(Cleared: true, Value: null));
            }

            return;
        }

        if (slotId == DoneSlotId && e.Kind == UiEventKind.Click)
        {
            Modal?.Close(new SelectSheetResult(Cleared: _bufferedSelection.Count == 0, Value: null, Values: BuildBufferedSnapshot()));
            return;
        }

        if (slotId == OptionSlotId && e.Kind == UiEventKind.Click && Options is { } options)
        {
            int idx = (int)(e.StableKey ^ OptionKeySalt) - 1;
            if ((uint)idx < (uint)options.Count && !options[idx].IsDisabled)
            {
                if (MultiSelect)
                {
                    string val = options[idx].Value;
                    if (!_bufferedSelection.Remove(val))
                    {
                        _bufferedSelection.Add(val);
                    }

                    StateHasChanged();
                }
                else
                {
                    Modal?.Close(new SelectSheetResult(Cleared: false, Value: options[idx].Value));
                }
            }
        }
    }

    private void InitializeBufferedSelection()
    {
        _bufferedSelection.Clear();
        _bufferedInitialized = true;
        if (!MultiSelect || SelectedValues is null)
        {
            return;
        }

        for (int i = 0; i < SelectedValues.Count; i++)
        {
            string? val = SelectedValues[i];
            if (val is not null)
            {
                _bufferedSelection.Add(val);
            }
        }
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

        if (options is null || totalCount == 0 || filterUtf8.IsEmpty)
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

    private void RenderSheetOptionRow(scoped ref FrameBuilder b, ComponentId selfId, int srcIdx, in SelectOption opt, float rowMinH)
    {
        Style wrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = new Edges(2f, 0f, 2f, 0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in wrap);

        uint key = OptionKeySalt ^ (uint)(srcIdx + 1);
        bool isSelected = MultiSelect
            ? _bufferedSelection.Contains(opt.Value)
            : string.Equals(opt.Value, SelectedValue, StringComparison.Ordinal);
        bool hovered = !opt.IsDisabled && b.IsHovered(selfId.Value, key);
        bool focused = !opt.IsDisabled && b.ShouldShowFocusRing(selfId.Value, key);

        Style rowStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(rowMinH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(8f, 12f, 8f, 12f),
            GapColumn = 10f,
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(isSelected ? ThemeColorId.AccentMuted : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent)),
            BorderWidth = focused ? 2f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            Flags = StyleFlags.RoleButton,
        };
        if (opt.IsDisabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref rowStyle, in dimFx);
        }

        InteractionFlags flags = opt.IsDisabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, key, flags, opt.IsDisabled ? ElementNode.NoEventSlot : OptionSlotId);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, key, opt.Label);

        ThemeColorId fg = opt.IsDisabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary;
        if (opt.Icon.HasValue)
        {
            Style icStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(18f),
                Height = Dimension.Px(18f),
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
            FontSize = 15f,
            FontWeight = isSelected ? (ushort)600 : (ushort)500,
            TextColor = ColorToken.FromTheme(fg),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        _ = b.Text(in lblStyle, $"{opt.Label}");
        if (!string.IsNullOrEmpty(opt.Description))
        {
            Style descStyle = global::Ravia.Style.Default with
            {
                FontSize = 12f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in descStyle, $"{opt.Description}");
        }

        b.CloseBox();

        if (isSelected)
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

        b.CloseBox(); // row
        b.CloseBox(); // wrap
    }

    private void RenderFooterActions(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float btnMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        if (MultiSelect)
        {
            Style footerRow = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                GapColumn = 8f,
            };
            _ = b.OpenBox(in footerRow);

            if (Clearable)
            {
                bool clearFocused = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
                Style clearBtn = global::Ravia.Style.Default with
                {
                    FlexGrow = 1f,
                    MinHeight = Dimension.Px(btnMinH),
                    BorderRadius = Corners.All(8f),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                    BorderWidth = clearFocused ? 2f : 1f,
                    BorderColor = ColorToken.FromTheme(clearFocused ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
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
                _ = b.Text(in clearText, "Clear All"u8);
                b.CloseBox();
            }

            bool doneFocused = b.ShouldShowFocusRing(selfId.Value, DoneBtnKey);
            Style doneBtn = global::Ravia.Style.Default with
            {
                FlexGrow = 1f,
                MinHeight = Dimension.Px(btnMinH),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderWidth = doneFocused ? 2f : 0f,
                BorderColor = doneFocused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in doneBtn, selfId.Value, DoneBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, DoneSlotId);
            Style doneText = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.Text(in doneText, "Done"u8);
            b.CloseBox();

            b.CloseBox();
            return;
        }

        if (Clearable && !string.IsNullOrEmpty(SelectedValue))
        {
            bool clearFocused = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
            Style clearBtn = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(btnMinH),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = clearFocused ? 2f : 1f,
                BorderColor = ColorToken.FromTheme(clearFocused ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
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
    }

    private string[] BuildBufferedSnapshot()
    {
        int count = _bufferedSelection.Count;
        if (count == 0)
        {
            return Array.Empty<string>();
        }

        string[] result = new string[count];
        int written = 0;
        IReadOnlyList<SelectOption>? options = Options;
        if (options is not null)
        {
            for (int i = 0; i < options.Count && written < count; i++)
            {
                string val = options[i].Value;
                if (_bufferedSelection.Contains(val))
                {
                    result[written++] = val;
                }
            }
        }

        if (written < count)
        {
            foreach (string v in _bufferedSelection)
            {
                if (Array.IndexOf(result, v, 0, written) < 0 && written < count)
                {
                    result[written++] = v;
                }
            }
        }

        return written == count ? result : result[..written];
    }
}
