namespace Ravia.Controls;

/// <summary>
/// Unconstrained generic typeahead picker supporting synchronous zero-GC local filtering
/// (<see cref="Items"/>) and asynchronous query loading (<see cref="ItemsProvider"/> with
/// generation-guarded <see cref="CancellationTokenSource"/> supersession). Renders an anchored
/// virtualized suggestion <see cref="StyleFlags.OverlayPortal"/> with <c>trapFocus: false</c> on
/// <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/> so the inline
/// <c>&lt;TextInput&gt;</c> retains focus across every keystroke, and an adaptive modal sheet on
/// <see cref="WindowSizeClass.Compact"/> (0 B steady-state GC, Hot Reload <c>ENC0021</c>-safe).
/// </summary>
/// <typeparam name="TItem">Item model type (unconstrained; supports both reference and value types without boxing).</typeparam>
[RaviaStyleTarget("Autocomplete")]
public sealed partial class Autocomplete<TItem> : RaviaComponent, IPopupSurfaceOwner
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Autocomplete;

    private const uint InputKey = 0x4143_494Eu; // 'ACIN'
    private const uint ClearBtnKey = 0x4143_434Cu; // 'ACCL'
    private const uint PortalKey = 0x4143_5054u; // 'ACPT'
    private const uint ScrollKey = 0x4143_5356u; // 'ACSV'
    private const uint VirtualizeKey = 0x4143_5652u; // 'ACVR'
    private const uint OptionKeySalt = 0x4143_4F50u; // 'ACOP'
    private const uint PresenceCallSiteId = 1u;
    private const uint SpinnerCallSiteId = 2u;

    private const ushort InputSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;
    private const ushort OptionSlotId = 4;

    private readonly RaviaCallback _exitCallback;
    private readonly FilteredIndexBuffer _filtered = new();
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private IReadOnlyList<TItem>? _asyncItems;
    private CancellationTokenSource? _asyncCts;
    private long _asyncGeneration;
    private int _asyncVersion;
    private bool _isLoading;
    private bool _hasPendingInputSync;
    private string? _pendingInputText;
    private bool _isOpen;
    private bool _portalMounted;
    private bool _sheetOpen;
    private int _highlightedFilteredIndex = -1;
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;
    private TItem _lastSyncedValue = default!;
    private bool _lastSyncedHasValue;
    private bool _valueSynced;
    private string? _cachedPlaceholderSrc;
    private byte[]? _cachedPlaceholderBytes;
    private int _cachedPlaceholderLen;

    /// <summary>Creates an <see cref="Autocomplete{TItem}"/> component.</summary>
    public Autocomplete()
    {
        _exitCallback = new RaviaCallback(this, PickerThunks.OnPopupExitCompleteThunk);
    }

    /// <summary>Currently selected item (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public TItem Value { get; set; } = default!;

    /// <summary>Zero-GC callback invoked when an item is selected or cleared (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<TItem> ValueChanged { get; set; }

    /// <summary>
    /// Optional explicit selection state override for non-nullable value types whose <c>default(TItem)</c>
    /// is a valid selectable entry in <see cref="Items"/>.
    /// </summary>
    [Parameter]
    public bool? HasValue { get; set; }

    /// <summary>When <c>true</c>, renders a sibling clear (<c>×</c>) button when a value or query is present.</summary>
    [Parameter]
    public bool Clearable { get; set; }

    /// <summary>Zero-GC callback invoked when the clear (<c>×</c>) button is clicked.</summary>
    [Parameter]
    public RaviaCallback OnClear { get; set; }

    /// <summary>Synchronous local item list filtered zero-GC via <see cref="ItemTextSelector"/>.</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Optional asynchronous typeahead provider invoked when the query changes (cancels prior in-flight queries).</summary>
    [Parameter]
    public Func<string, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? ItemsProvider { get; set; }

    /// <summary>Extracts the primary display text for an item (defaults to <c>item?.ToString()</c>).</summary>
    [Parameter]
    public Func<TItem, string>? ItemTextSelector { get; set; }

    /// <summary>Optional secondary description selector displayed beneath the item text.</summary>
    [Parameter]
    public Func<TItem, string?>? ItemDescriptionSelector { get; set; }

    /// <summary>Optional custom item template rendered inside each virtualized suggestion row.</summary>
    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    /// <summary>Placeholder text displayed when the input is empty.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>Empty-state message displayed inside the suggestion popup when zero items match.</summary>
    [Parameter]
    public string? EmptyText { get; set; }

    /// <summary>Minimum query character count before opening suggestions or querying <see cref="ItemsProvider"/> (default <c>0</c>).</summary>
    [Parameter]
    public int MinQueryLength { get; set; }

    /// <summary>Optional debounce delay in milliseconds before invoking <see cref="ItemsProvider"/> (default <c>0</c>).</summary>
    [Parameter]
    public int DebounceMs { get; set; }

    /// <summary>When <c>true</c>, disables editing and closes any active suggestion popup.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Preferred popup anchor placement (default <see cref="OverlayPlacement.BottomStart"/>).</summary>
    [Parameter]
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomStart;

    /// <summary>Adaptive presentation mode (default <see cref="PickerPresentationMode.Auto"/>).</summary>
    [Parameter]
    public PickerPresentationMode Presentation { get; set; } = PickerPresentationMode.Auto;

    /// <summary>Maximum suggestion dropdown height in logical points (default <c>260 pt</c>).</summary>
    [Parameter]
    public float MaxDropdownHeight { get; set; } = 260f;

    /// <summary>Optional title used when presenting in adaptive Compact sheet mode.</summary>
    [Parameter]
    public string? SheetTitle { get; set; }

    /// <summary>Optional explicit accessibility label for the typeahead input.</summary>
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

    /// <summary>True when the suggestion popup or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

    /// <summary>True while an asynchronous <see cref="ItemsProvider"/> query is in flight.</summary>
    public bool IsLoading => _isLoading;

    /// <summary>Current highlighted index within the filtered suggestion list (or <c>-1</c>).</summary>
    public int HighlightedFilteredIndex => _highlightedFilteredIndex;

    internal string GetInputTextForTest() => GetInputText(InputKey);

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Disabled && (_isLoading || _asyncCts is not null))
        {
            CancelAsyncQuery();
            _isLoading = false;
        }

        bool effectiveHasValue = ResolveHasValue();
        if (!_valueSynced ||
            _lastSyncedHasValue != effectiveHasValue ||
            !EqualityComparer<TItem>.Default.Equals(_lastSyncedValue, Value))
        {
            _lastSyncedValue = Value;
            _lastSyncedHasValue = effectiveHasValue;
            _valueSynced = true;
            if (!_isOpen)
            {
                SyncInputText(effectiveHasValue ? GetItemText(Value) : string.Empty);
            }
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        CancelAsyncQuery();
        _filtered.Clear();
        _asyncItems = null;
        base.OnUnmount();
    }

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
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        bool hasInputText = TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> liveUtf8) && !liveUtf8.IsEmpty;
        bool hasSelection = ResolveHasValue();
        bool showClear = Clearable && !Disabled && (hasSelection || hasInputText);
        bool useSheet = ShouldUseSheet();

        InteractionState inputInteraction = Disabled ? default : b.GetInteraction(InputKey);
        bool inputFocused = inputInteraction.IsFocused;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in inputInteraction, Disabled);

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 4f,
            MinWidth = Dimension.Px(160f),
        };
        StyleOverride visualOuter = StyleOverride.None;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualOuter,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolvedOuter);

        if (Disabled)
        {
            if (_isOpen)
            {
                _isOpen = false;
            }

            if (_isLoading || _asyncCts is not null)
            {
                CancelAsyncQuery();
                _isLoading = false;
            }

            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolvedOuter);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolvedOuter);

        Style triggerWrapStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            Padding = new Edges(0f, 10f, 0f, 10f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = inputFocused || IsOpen ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(inputFocused || IsOpen ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
        };
        ControlRootStyleHelper.StripUnstyledTriggerChrome(ref triggerWrapStyle, Unstyled, inputFocused || IsOpen);
        _ = b.OpenBox(in triggerWrapStyle);

        Style searchIconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(15f),
            Height = Dimension.Px(15f),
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

        ReadOnlySpan<byte> placeholderUtf8 = PickerThunks.ResolvePlaceholderUtf8(
            Placeholder,
            ref _cachedPlaceholderSrc,
            ref _cachedPlaceholderBytes,
            ref _cachedPlaceholderLen,
            "Type to search..."u8);
        bool seedInitialText = _hasPendingInputSync;
        string? initialText = seedInitialText ? _pendingInputText : null;
        if (seedInitialText)
        {
            _hasPendingInputSync = false;
            _pendingInputText = null;
        }

        uint inputIdx = b.TextInput(
            in inputStyle,
            value: initialText,
            hasControlledValue: seedInitialText,
            placeholderUtf8: placeholderUtf8,
            isPassword: false,
            isReadOnly: Disabled || useSheet,
            componentId: selfId.Value,
            stableKey: InputKey,
            eventSlotId: Disabled ? ElementNode.NoEventSlot : InputSlotId);
        b.SetAccessibilityRole(inputIdx, selfId.Value, InputKey, AccessibilityRole.ComboBox);
        if (useSheet && (_isOpen || _portalMounted))
        {
            _isOpen = false;
            _portalMounted = false;
            CancelAsyncQuery();
        }

        b.SetAccessibilityState(
            inputIdx,
            selfId.Value,
            InputKey,
            (Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None) |
            (IsOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed));
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(inputIdx, selfId.Value, InputKey, AriaLabel);
        }

        b.SetTestId(inputIdx, selfId.Value, InputKey, TestId);

        // Suggestion OverlayPortal: trapFocus: false so the inline <TextInput> retains focus across keystrokes!
        if (_portalMounted && !useSheet)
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
                trapFocus: false,
                occludesPointer: !exiting,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: exiting ? ElementNode.NoEventSlot : CloseSlotId);

            PickerThunks.RenderPopupPresence(ref b, this, selfId, PresenceCallSiteId, _isOpen, in _exitCallback);
            b.CloseOverlay();
        }

        b.CloseBox(); // triggerWrap

        if (showClear)
        {
            RenderClearButton(ref b, selfId, minH);
        }

        b.CloseBox(); // outer
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId && e.Kind == UiEventKind.Close)
        {
            ClosePopup();
            return;
        }

        if (Disabled)
        {
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            ClearSelection();
            return;
        }

        if (slotId == InputSlotId)
        {
            HandleInputEvent(in e);
            return;
        }

        if (slotId == OptionSlotId && e.Kind == UiEventKind.Click)
        {
            HandleOptionClick(e.StableKey);
        }
    }

    private void HandleInputEvent(in UiEvent e)
    {
        if (ShouldUseSheet())
        {
            if (e.Kind == UiEventKind.Click ||
                (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode is KeyCode.Down or KeyCode.Up or KeyCode.Enter))
            {
                OpenAdaptiveSheet();
            }

            return;
        }

        if (e.Kind == UiEventKind.Input)
        {
            OnQueryEdited();
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            if (!_isOpen && MeetsMinQueryLength())
            {
                OpenInlinePopup(triggerAsync: ItemsProvider is not null);
            }

            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            if (_isOpen)
            {
                CommitHighlightedItem();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Escape)
            {
                ClosePopup();
            }
            else if (key == KeyCode.Down)
            {
                if (!_isOpen)
                {
                    OpenInlinePopup(triggerAsync: ItemsProvider is not null);
                }
                else
                {
                    MoveHighlight(+1);
                }
            }
            else if (key == KeyCode.Up)
            {
                if (_isOpen)
                {
                    MoveHighlight(-1);
                }
            }
            else if (key == KeyCode.PageDown && _isOpen)
            {
                MoveHighlight(+8);
            }
            else if (key == KeyCode.PageUp && _isOpen)
            {
                MoveHighlight(-8);
            }
            else if (key == KeyCode.Home && _isOpen && IsQueryEmpty())
            {
                SetHighlightFiltered(_filtered.Count > 0 ? 0 : -1);
            }
            else if (key == KeyCode.End && _isOpen && IsQueryEmpty())
            {
                SetHighlightFiltered(_filtered.Count > 0 ? _filtered.Count - 1 : -1);
            }
        }
    }

    private void OnQueryEdited()
    {
        if (!MeetsMinQueryLength())
        {
            CancelAsyncQuery();
            _isLoading = false;
            ClosePopup();
            return;
        }

        _isOpen = true;
        _portalMounted = true;
        if (ItemsProvider is not null)
        {
            StartAsyncQuery(GetInputText(InputKey));
        }
        else
        {
            EnsureFilteredBuffer();
            _highlightedFilteredIndex = _filtered.Count > 0 ? 0 : -1;
            RequestEnsureVisible(_highlightedFilteredIndex);
        }

        StateHasChanged();
    }

    private void OpenInlinePopup(bool triggerAsync)
    {
        if (!MeetsMinQueryLength())
        {
            return;
        }

        _isOpen = true;
        _portalMounted = true;
        if (triggerAsync && ItemsProvider is not null)
        {
            StartAsyncQuery(GetInputText(InputKey));
        }
        else
        {
            EnsureFilteredBuffer();
            _highlightedFilteredIndex = _filtered.Count > 0 ? 0 : -1;
            RequestEnsureVisible(_highlightedFilteredIndex);
        }

        StateHasChanged();
    }

    private void StartAsyncQuery(string query)
    {
        Func<string, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? provider = ItemsProvider;
        if (provider is null)
        {
            return;
        }

        CancelAsyncQuery();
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

                if (IsUnmounted || Disabled || ct.IsCancellationRequested || gen != _asyncGeneration)
                {
                    return;
                }

                IReadOnlyList<TItem> results = await provider(query, ct).ConfigureAwait(true);
                if (IsUnmounted || Disabled || ct.IsCancellationRequested || gen != _asyncGeneration)
                {
                    return;
                }

                _asyncItems = results;
                _asyncVersion++;
                _isLoading = false;
                EnsureFilteredBuffer();
                _highlightedFilteredIndex = _filtered.Count > 0 ? 0 : -1;
                RequestEnsureVisible(_highlightedFilteredIndex);
                StateHasChanged();
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Faulted provider must clear spinner and settle to 0% idle CPU.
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

    private void CancelAsyncQuery()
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

    private void ClearSelection()
    {
        CancelAsyncQuery();
        _isLoading = false;
        ClosePopup();
        _ = ClearInput(InputKey);
        _lastSyncedValue = default!;
        _lastSyncedHasValue = false;
        Value = default!;
        ValueChanged.Invoke(default!);
        OnClear.Invoke();
        StateHasChanged();
    }

    private bool ResolveHasValue() =>
        HasValue ?? !EqualityComparer<TItem>.Default.Equals(Value, default!);

    private bool ShouldUseSheet() =>
        _overlayService is not null &&
        (Presentation == PickerPresentationMode.Sheet ||
         (Presentation == PickerPresentationMode.Auto && _viewport.SizeClass == WindowSizeClass.Compact));

    private bool IsQueryEmpty() =>
        !TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> f) || f.IsEmpty;

    private bool MeetsMinQueryLength()
    {
        int minLen = MinQueryLength;
        if (minLen <= 0)
        {
            return true;
        }

        return TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> utf8) &&
               System.Text.Encoding.UTF8.GetCharCount(utf8) >= minLen;
    }

    private string GetItemText(TItem item)
    {
        if (ItemTextSelector is { } selector)
        {
            return selector(item) ?? string.Empty;
        }

        return item?.ToString() ?? string.Empty;
    }

    private string? GetItemDescription(TItem item) =>
        ItemDescriptionSelector is { } selector ? selector(item) : null;

    private void SyncInputText(string text)
    {
        if (!Id.IsValid)
        {
            _hasPendingInputSync = true;
            _pendingInputText = text;
            return;
        }

        Span<byte> stackBuf = stackalloc byte[256];
        ReadOnlySpan<byte> utf8 = PickerThunks.EncodeUtf8(text, stackBuf, out byte[]? rented);
        try
        {
            if (!SetInputUtf8(InputKey, utf8))
            {
                _hasPendingInputSync = true;
                _pendingInputText = text;
            }
            else
            {
                _hasPendingInputSync = false;
                _pendingInputText = null;
            }
        }
        finally
        {
            PickerThunks.ReturnRented(rented);
        }
    }

    private void RenderClearButton(scoped ref FrameBuilder b, ComponentId selfId, float minH)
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
        b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear autocomplete");
        Style xIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Icon(in xIcon, RaviaIcon.Close);
        b.CloseBox();
    }
}
