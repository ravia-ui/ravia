namespace Ravia.Controls;

/// <summary>
/// Adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="Select"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode.
/// </summary>
internal sealed class SelectSheetModal : RaviaModalComponent<SelectSheetResult>
{
    private const uint SearchInputKey = 0x5353_4D53u; // 'SSMS'
    private const uint ScrollKey = 0x5353_4D56u; // 'SSMV'
    private const uint ClearBtnKey = 0x5353_4D43u; // 'SSMC'
    private const uint OptionKeySalt = 0x5353_4F50u; // 'SSOP'
    private const ushort SearchSlotId = 1;
    private const ushort OptionSlotId = 2;
    private const ushort ClearSlotId = 3;

    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);

    [Parameter]
    public IReadOnlyList<SelectOption>? Options { get; set; }

    [Parameter]
    public string? SelectedValue { get; set; }

    [Parameter]
    public bool Searchable { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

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

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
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
            GapRow = 4f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<SelectOption>? options = Options;
        ReadOnlySpan<byte> filterUtf8 = Searchable && TryGetInputUtf8(SearchInputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;
        float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 38f, ControlMetrics.ComfortableTouchTargetPt);
        int matched = 0;

        if (options is not null)
        {
            Span<char> filterChars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
            ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, filterChars, out bool filterTruncated);
            for (int i = 0; i < options.Count; i++)
            {
                SelectOption opt = options[i];
                if (!PickerSearchMatcher.MatchesDecoded(in opt, query, filterUtf8, filterTruncated))
                {
                    continue;
                }

                matched++;
                uint key = OptionKeySalt ^ (uint)(i + 1);
                bool isSelected = string.Equals(opt.Value, SelectedValue, StringComparison.Ordinal);
                bool hovered = !opt.IsDisabled && b.IsHovered(selfId.Value, key);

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
                    Flags = StyleFlags.RoleButton,
                };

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
                        Width = Dimension.Px(16f),
                        Height = Dimension.Px(16f),
                        TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in chkStyle, RaviaIcon.Check);
                }

                b.CloseBox();
            }
        }

        if (matched == 0)
        {
            Style empty = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.Text(in empty, "No matching options"u8);
        }

        b.CloseScrollView();

        if (Clearable && !string.IsNullOrEmpty(SelectedValue))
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
            StateHasChanged();
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            Modal?.Close(new SelectSheetResult(Cleared: true, Value: null));
            return;
        }

        if (slotId == OptionSlotId && e.Kind == UiEventKind.Click && Options is { } options)
        {
            int idx = (int)(e.StableKey ^ OptionKeySalt) - 1;
            if ((uint)idx < (uint)options.Count && !options[idx].IsDisabled)
            {
                Modal?.Close(new SelectSheetResult(Cleared: false, Value: options[idx].Value));
            }
        }
    }
}
