namespace Ravia.Controls;

/// <summary>
/// Standalone zero-GC search input with leading search icon, optional loading <see cref="Spinner"/>,
/// trailing clear (<c>×</c>) button when non-empty, immediate <see cref="OnSearch"/> on submit, and
/// demand-driven one-shot <see cref="DebounceMs"/> scheduling (<c>0.0%</c> idle CPU).
/// </summary>
[RaviaStyleTarget("SearchBar")]
public sealed class SearchBar : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithPadding(new Edges(0f, 10f, 0f, 10f))
        .WithBorderRadius(Corners.All(8f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SearchBar;

    private const uint InputKey = 0x5342_494Eu; // 'SBIN'
    private const uint ClearBtnKey = 0x5342_434Cu; // 'SBCL'
    private const uint SpinnerCallSiteId = 1u;

    private const ushort InputSlotId = 1;
    private const ushort ClearSlotId = 2;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private CancellationTokenSource? _debounceCts;
    private long _debounceGeneration;
    private string? _lastSyncedValue;
    private bool _valueSynced;
    private string? _cachedPlaceholderSrc;
    private byte[]? _cachedPlaceholderBytes;
    private int _cachedPlaceholderLen;

    /// <summary>Current search query text (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Zero-GC callback invoked on every text edit or clear (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<string> ValueChanged { get; set; }

    /// <summary>Zero-GC callback invoked immediately on <c>Enter</c>/clear or after <see cref="DebounceMs"/> settles.</summary>
    [Parameter]
    public RaviaCallback<string> OnSearch { get; set; }

    /// <summary>Zero-GC callback invoked when the user clicks the clear (<c>×</c>) button.</summary>
    [Parameter]
    public RaviaCallback OnClear { get; set; }

    /// <summary>Placeholder text displayed when the search query is empty.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>Optional debounce delay in milliseconds before <see cref="OnSearch"/> fires on typing (<c>0</c> = immediate).</summary>
    [Parameter]
    public int DebounceMs { get; set; }

    /// <summary>When <c>true</c>, renders a compact loading <see cref="Spinner"/> inside the search bar.</summary>
    [Parameter]
    public bool IsLoading { get; set; }

    /// <summary>When <c>true</c> (default), displays a trailing clear (<c>×</c>) button whenever the query is non-empty.</summary>
    [Parameter]
    public bool ShowClearButton { get; set; } = true;

    /// <summary>When <c>true</c>, disables editing and dims the search bar.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the search input.</summary>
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

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Disabled)
        {
            CancelPendingDebounce();
        }

        if (!_valueSynced || !string.Equals(_lastSyncedValue, Value, StringComparison.Ordinal))
        {
            _lastSyncedValue = Value;
            _valueSynced = true;
            SyncExternalValueToInput(Value);
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        CancelPendingDebounce();
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        InteractionState inputInteraction = Disabled ? default : b.GetInteraction(InputKey);
        bool focused = inputInteraction.IsFocused;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in inputInteraction, Disabled);
        bool hasSlot = TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> liveUtf8);
        bool hasText = hasSlot ? !liveUtf8.IsEmpty : !string.IsNullOrEmpty(Value);

        Style structuralBase = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
            MinWidth = Dimension.Px(160f),
            MinHeight = Dimension.Px(minH),
        };
        Style containerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in s_rootVisualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolvedRoot);

        ControlRootStyleHelper.EnforceTouchMinSize(ref containerStyle, _viewport.InputModality);
        if (focused)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref containerStyle, 1.5f);
        }

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref containerStyle, in resolvedRoot);
        }

        uint rootIdx = b.OpenBox(in containerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolvedRoot, clearPerSideBorders: focused);

        Style searchIconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            FlexShrink = 0f,
        };
        _ = b.Icon(in searchIconStyle, RaviaIcon.Search);

        Style inputStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(minH),
            Padding = new Edges(6f, 2f, 6f, 2f),
            Background = ColorToken.Transparent,
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        ControlRootStyleHelper.ApplyTextTypography(ref inputStyle, in containerStyle, in resolvedRoot);

        ReadOnlySpan<byte> placeholderUtf8 = PickerThunks.ResolvePlaceholderUtf8(
            Placeholder,
            ref _cachedPlaceholderSrc,
            ref _cachedPlaceholderBytes,
            ref _cachedPlaceholderLen,
            "Search..."u8);
        uint inputIdx = b.TextInput(
            in inputStyle,
            value: Value,
            hasControlledValue: Value is not null,
            placeholderUtf8: placeholderUtf8,
            isPassword: false,
            isReadOnly: Disabled,
            componentId: selfId.Value,
            stableKey: InputKey,
            eventSlotId: Disabled ? ElementNode.NoEventSlot : InputSlotId);
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, inputIdx, in resolvedRoot);

        b.SetAccessibilityState(inputIdx, selfId.Value, InputKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(inputIdx, selfId.Value, InputKey, AriaLabel);
        }

        b.SetTestId(inputIdx, selfId.Value, InputKey, TestId);

        if (IsLoading)
        {
            if (!b.TryGetChild(selfId, SpinnerCallSiteId, 0u, out Spinner? spinner, out ComponentId spinnerId))
            {
                spinner = new Spinner { Size = 16f, StrokeWidth = 2f, SuppressGlobalTargetStyle = true };
                spinnerId = b.MountChild(selfId, SpinnerCallSiteId, 0u, spinner);
            }

            bool spinnerChanged = false;
            if (!spinner.Active)
            {
                spinner.Active = true;
                spinnerChanged = true;
            }

            b.RenderChild(spinner, spinnerId, paramsChanged: spinnerChanged);
        }

        if (ShowClearButton && hasText && !Disabled)
        {
            float btnDim = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 24f, ControlMetrics.MinTouchTargetPt);
            bool clearHover = b.IsHovered(selfId.Value, ClearBtnKey);
            bool clearFocus = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
            Style clearStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(btnDim),
                Height = Dimension.Px(btnDim),
                BorderRadius = Corners.All(btnDim * 0.5f),
                Background = ColorToken.FromTheme(clearHover ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = clearFocus ? 1.5f : 0f,
                BorderColor = clearFocus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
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
            b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear search");

            Style xIcon = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in xIcon, RaviaIcon.Close);
            b.CloseBox();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled)
        {
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            CancelPendingDebounce();
            _ = ClearInput(InputKey);
            _lastSyncedValue = string.Empty;
            Value = string.Empty;
            ValueChanged.Invoke(string.Empty);
            OnClear.Invoke();
            OnSearch.Invoke(string.Empty);
            StateHasChanged();
            return;
        }

        if (slotId != InputSlotId)
        {
            return;
        }

        if (e.Kind == UiEventKind.Input)
        {
            string text = GetInputText(InputKey);
            _lastSyncedValue = text;
            Value = text;
            ValueChanged.Invoke(text);

            int debounce = DebounceMs;
            if (debounce > 0)
            {
                ScheduleDebouncedSearch(text, debounce);
            }
            else
            {
                CancelPendingDebounce();
                OnSearch.Invoke(text);
            }

            StateHasChanged();
            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            CancelPendingDebounce();
            string text = GetInputText(InputKey);
            _lastSyncedValue = text;
            Value = text;
            OnSearch.Invoke(text);
            StateHasChanged();
        }
    }

    private void SyncExternalValueToInput(string? text)
    {
        if (!Id.IsValid)
        {
            return;
        }

        Span<byte> stackBuf = stackalloc byte[256];
        ReadOnlySpan<byte> utf8 = PickerThunks.EncodeUtf8(text, stackBuf, out byte[]? rented);
        try
        {
            _ = SetInputUtf8(InputKey, utf8);
        }
        finally
        {
            PickerThunks.ReturnRented(rented);
        }
    }

    private void ScheduleDebouncedSearch(string query, int delayMs)
    {
        CancelPendingDebounce();
        long gen = ++_debounceGeneration;
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        CancellationToken ct = cts.Token;

        RunAsync(async () =>
        {
            try
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                if (ReferenceEquals(_debounceCts, cts))
                {
                    _debounceCts = null;
                }

                cts.Dispose();
            }

            if (IsUnmounted || Disabled || ct.IsCancellationRequested || gen != _debounceGeneration)
            {
                return;
            }

            OnSearch.Invoke(query);
            StateHasChanged();
        });
    }

    private void CancelPendingDebounce()
    {
        _debounceGeneration++;
        CancellationTokenSource? cts = _debounceCts;
        _debounceCts = null;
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
}
