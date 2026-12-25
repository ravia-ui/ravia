namespace Ravia.Controls;

/// <summary>
/// Multi-token tag editor combining wrapped removable chip pills with an inline <c>&lt;TextInput&gt;</c>.
/// Commits tokens on <c>Enter</c> or configurable <see cref="Delimiters"/> inside <see cref="UiEventKind.Input"/>
/// (supporting pasted lists and IME commits), pops the last tag on <c>Backspace</c> strictly when the
/// pre-keystroke draft buffer was already empty, enforces <see cref="AllowDuplicates"/> and <see cref="MaxTags"/>,
/// and optionally shows filtered <see cref="Suggestions"/> in a <c>trapFocus: false</c> anchored
/// <see cref="StyleFlags.OverlayPortal"/> (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("TagInput")]
public sealed class TagInput : RaviaComponent, IPopupSurfaceOwner
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithPadding(new Edges(6f, 10f, 6f, 10f))
        .WithBorderRadius(Corners.All(8f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.TagInput;

    private const uint RootKey = 0x5447_5254u; // 'TGRT'
    private const uint InputKey = 0x5447_494Eu; // 'TGIN'
    private const uint PortalKey = 0x5447_5054u; // 'TGPT'
    private const uint ScrollKey = 0x5447_5356u; // 'TGSV'
    private const uint RemoveKeySalt = 0x5447_524Du; // 'TGRM'
    private const uint SuggestionKeySalt = 0x5447_5347u; // 'TGSG'
    private const uint PresenceCallSiteId = 1u;

    private const ushort InputSlotId = 1;
    private const ushort RemoveTagSlotId = 2;
    private const ushort ClosePopupSlotId = 3;
    private const ushort SuggestionSlotId = 4;

    private readonly RaviaCallback _exitCallback;
    private readonly FilteredIndexBuffer _filteredSuggestions = new();
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private int _previousInputByteLength;
    private bool _suppressNextBackspacePop;
    private bool _suggestionsOpen;
    private bool _portalMounted;
    private int _highlightedSuggestionIndex = -1;
    private string? _cachedPlaceholderSrc;
    private byte[]? _cachedPlaceholderBytes;
    private int _cachedPlaceholderLen;
    private IReadOnlyList<string>? _lastTagsRef;
    private int _tagsVersion;

    /// <summary>Creates a <see cref="TagInput"/> control.</summary>
    public TagInput()
    {
        _exitCallback = new RaviaCallback(this, PickerThunks.OnPopupExitCompleteThunk);
    }

    /// <summary>Current ordered list of committed tag tokens (supports <c>@bind-Tags</c>).</summary>
    [Parameter]
    public IReadOnlyList<string>? Tags { get; set; }

    /// <summary>Zero-GC callback invoked whenever tags are added or removed (supports <c>@bind-Tags</c>).</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<string>> TagsChanged { get; set; }

    /// <summary>Optional suggestion candidates filtered as the user types.</summary>
    [Parameter]
    public IReadOnlyList<string>? Suggestions { get; set; }

    /// <summary>Characters that split and commit tokens when typed or pasted (default <c>","</c>).</summary>
    [Parameter]
    public string? Delimiters { get; set; } = ",";

    /// <summary>Placeholder text shown inside the inline input.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>When <c>false</c> (default), case-insensitive duplicate tags are ignored.</summary>
    [Parameter]
    public bool AllowDuplicates { get; set; }

    /// <summary>Maximum permitted tag count (<c>&lt;= 0</c> = unlimited).</summary>
    [Parameter]
    public int MaxTags { get; set; }

    /// <summary>When <c>true</c>, disables editing and tag removal.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the tag input field.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>TagInput.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>True when the anchored suggestion popup is currently open.</summary>
    public bool IsSuggestionsOpen => _suggestionsOpen;

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _filteredSuggestions.Clear();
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
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);
        InteractionState inputInteraction = Disabled ? default : b.GetInteraction(InputKey);
        bool focused = inputInteraction.IsFocused;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in inputInteraction, Disabled);
        int tagCount = Tags?.Count ?? 0;
        bool atMax = MaxTags > 0 && tagCount >= MaxTags;

        Style structuralContainer = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexWrap = FlexWrap.Wrap,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            GapRow = 6f,
            MinWidth = Dimension.Px(180f),
            MinHeight = Dimension.Px(minH),
        };
        StyleOverride localStyle = Style;
        Style containerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralContainer,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);
        ControlRootStyleHelper.EnforceTouchMinSize(ref containerStyle, _viewport.InputModality, enforceMinHeight: true);
        if (focused)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref containerStyle, minWidth: 1.5f);
        }

        if (Disabled)
        {
            if (_suggestionsOpen)
            {
                _suggestionsOpen = false;
            }

            ControlRootStyleHelper.AttachDisabledDim(ref b, ref containerStyle, in resolved);
        }

        uint rootIdx = b.OpenBox(in containerStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved, clearPerSideBorders: focused);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Group);
        b.SetAccessibilityState(rootIdx, selfId.Value, RootKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        IReadOnlyList<string>? tags = Tags;
        if (tags is not null)
        {
            float removeDim = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 20f, ControlMetrics.MinTouchTargetPt);
            for (int i = 0; i < tags.Count; i++)
            {
                RenderTagPill(ref b, selfId, i, tags[i], removeDim);
            }
        }

        float inputMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 28f, ControlMetrics.MinTouchTargetPt);
        Style inputStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(90f),
            MinHeight = Dimension.Px(inputMinH),
            Padding = new Edges(4f, 4f, 4f, 4f),
            Background = ColorToken.Transparent,
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        ControlRootStyleHelper.ApplyTextTypography(ref inputStyle, in containerStyle, in resolved);

        ReadOnlySpan<byte> placeholderUtf8 = PickerThunks.ResolvePlaceholderUtf8(
            Placeholder,
            ref _cachedPlaceholderSrc,
            ref _cachedPlaceholderBytes,
            ref _cachedPlaceholderLen,
            "Add tag..."u8);
        uint inputIdx = b.TextInput(
            in inputStyle,
            value: null,
            hasControlledValue: false,
            placeholderUtf8: placeholderUtf8,
            isPassword: false,
            isReadOnly: Disabled || atMax,
            componentId: selfId.Value,
            stableKey: InputKey,
            eventSlotId: Disabled ? ElementNode.NoEventSlot : InputSlotId);
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, inputIdx, in resolved);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(inputIdx, selfId.Value, InputKey, AriaLabel);
        }

        b.SetTestId(inputIdx, selfId.Value, InputKey, TestId);

        if (Suggestions is not { Count: > 0 } && (_portalMounted || _suggestionsOpen))
        {
            _portalMounted = false;
            _suggestionsOpen = false;
            _highlightedSuggestionIndex = -1;
        }

        if (_portalMounted && Suggestions is { Count: > 0 })
        {
            bool exiting = !_suggestionsOpen;
            Style portalStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
            };
            _ = b.OpenOverlay(
                in portalStyle,
                OverlayPlacement.BottomStart,
                offsetPx: 6,
                dismissOnOutsideClick: !exiting,
                trapFocus: false,
                occludesPointer: !exiting,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: exiting ? ElementNode.NoEventSlot : ClosePopupSlotId);

            PickerThunks.RenderPopupPresence(ref b, this, selfId, PresenceCallSiteId, _suggestionsOpen, in _exitCallback);
            b.CloseOverlay();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ClosePopupSlotId && e.Kind == UiEventKind.Close)
        {
            CloseSuggestions();
            return;
        }

        if (Disabled)
        {
            return;
        }

        if (slotId == RemoveTagSlotId && e.Kind == UiEventKind.Click)
        {
            int idx = (int)(e.StableKey ^ RemoveKeySalt) - 1;
            RemoveTagAt(idx);
            return;
        }

        if (slotId == SuggestionSlotId && e.Kind == UiEventKind.Click)
        {
            IReadOnlyList<string>? suggestions = Suggestions;
            int idx = (int)(e.StableKey ^ SuggestionKeySalt) - 1;
            if (suggestions is not null && (uint)idx < (uint)suggestions.Count)
            {
                CommitSingleTag(suggestions[idx]);
                _ = ClearInput(InputKey);
                _previousInputByteLength = 0;
                _suppressNextBackspacePop = false;
                CloseSuggestions();
                StateHasChanged();
            }

            return;
        }

        if (slotId == InputSlotId)
        {
            HandleInputEvent(in e);
        }
    }

    void IPopupSurfaceOwner.RenderPopupSurface(scoped ref FrameBuilder b, ComponentId selfId)
    {
        EnsureFilteredSuggestions();

        Style surfaceStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(180f),
            MaxWidth = Dimension.Px(320f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Padding = new Edges(6f, 6f, 6f, 6f),
            ShadowBlur = 16f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenBox(in surfaceStyle);

        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxHeight = Dimension.Px(200f),
            Direction = FlexDirection.Column,
            GapRow = 2f,
        };
        _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

        IReadOnlyList<string>? suggestions = Suggestions;
        int count = _filteredSuggestions.Count;
        float rowMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        if (suggestions is not null && count > 0)
        {
            int limit = Math.Min(count, 64);
            for (int fi = 0; fi < limit; fi++)
            {
                int srcIdx = _filteredSuggestions[fi];
                if ((uint)srcIdx >= (uint)suggestions.Count)
                {
                    continue;
                }

                string item = suggestions[srcIdx];
                uint key = SuggestionKeySalt ^ (uint)(srcIdx + 1);
                bool hovered = b.IsHovered(selfId.Value, key);
                bool highlighted = fi == _highlightedSuggestionIndex || hovered;
                Style rowStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    MinHeight = Dimension.Px(rowMinH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Padding = new Edges(6f, 10f, 6f, 10f),
                    BorderRadius = Corners.All(6f),
                    Background = ColorToken.FromTheme(highlighted ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                    Flags = StyleFlags.RoleButton,
                };
                uint rowIdx = b.OpenBox(
                    in rowStyle,
                    selfId.Value,
                    key,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Ripple,
                    SuggestionSlotId);
                b.SetAccessibilityLabel(rowIdx, selfId.Value, key, item);
                Style lblStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in lblStyle, $"{item}");
                b.CloseBox();
            }
        }
        else
        {
            Style emptyStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(8f, 10f, 8f, 10f),
            };
            _ = b.Text(in emptyStyle, "No matching suggestions"u8);
        }

        b.CloseScrollView();
        b.CloseBox();
    }

    void IPopupSurfaceOwner.OnPopupExitComplete()
    {
        if (_suggestionsOpen)
        {
            return;
        }

        _portalMounted = false;
        _highlightedSuggestionIndex = -1;
        _filteredSuggestions.Invalidate();
        StateHasChanged();
    }

    private void RenderTagPill(scoped ref FrameBuilder b, ComponentId selfId, int index, string tag, float removeDim)
    {
        Style pillStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(3f, 4f, 3f, 10f),
            GapColumn = 4f,
            BorderRadius = Corners.All(999f),
            Background = ColorToken.FromTheme(ThemeColorId.AccentMuted),
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in pillStyle);

        Style lblStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 500,
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in lblStyle, $"{tag}");

        uint rmKey = RemoveKeySalt ^ (uint)(index + 1);
        bool rmHover = !Disabled && b.IsHovered(selfId.Value, rmKey);
        bool rmFocus = !Disabled && b.ShouldShowFocusRing(selfId.Value, rmKey);
        Style rmStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(removeDim),
            Height = Dimension.Px(removeDim),
            BorderRadius = Corners.All(removeDim * 0.5f),
            Background = ColorToken.FromTheme(rmHover ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = rmFocus ? 1.5f : 0f,
            BorderColor = rmFocus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        uint rmIdx = b.OpenBox(
            in rmStyle,
            selfId.Value,
            rmKey,
            Disabled ? InteractionFlags.None : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            Disabled ? ElementNode.NoEventSlot : RemoveTagSlotId);
        b.SetAccessibilityLabel(rmIdx, selfId.Value, rmKey, tag);
        b.SetAccessibilityState(rmIdx, selfId.Value, rmKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);

        Style xStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(11f),
            Height = Dimension.Px(11f),
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
        };
        _ = b.Icon(in xStyle, RaviaIcon.Close);
        b.CloseBox(); // rm
        b.CloseBox(); // pill
    }

    private void HandleInputEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Input)
        {
            // InteractionController fires UiEventKind.Input(Backspace) before UiEventKind.KeyDown(Backspace)
            // when a character was deleted. Guard against double-deleting the last tag on 1-char drafts!
            if ((KeyCode)e.KeyCode == KeyCode.Backspace)
            {
                _suppressNextBackspacePop = true;
            }
            else
            {
                _suppressNextBackspacePop = false;
            }

            ProcessInputDelimiters();
            _previousInputByteLength = GetCurrentInputByteLength();
            UpdateSuggestionsVisibility();
            StateHasChanged();
            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            _previousInputByteLength = GetCurrentInputByteLength();
            _suppressNextBackspacePop = false;
            if (Suggestions is { Count: > 0 })
            {
                UpdateSuggestionsVisibility();
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.Submit)
        {
            if (_suggestionsOpen &&
                Suggestions is { } suggs &&
                (uint)_highlightedSuggestionIndex < (uint)_filteredSuggestions.Count)
            {
                int srcIdx = _filteredSuggestions[_highlightedSuggestionIndex];
                if ((uint)srcIdx < (uint)suggs.Count)
                {
                    CommitSingleTag(suggs[srcIdx]);
                    _ = ClearInput(InputKey);
                    _previousInputByteLength = 0;
                    _suppressNextBackspacePop = false;
                    CloseSuggestions();
                    StateHasChanged();
                    return;
                }
            }

            string draft = GetInputText(InputKey);
            if (!string.IsNullOrWhiteSpace(draft))
            {
                CommitSingleTag(draft);
                _ = ClearInput(InputKey);
                _previousInputByteLength = 0;
                _suppressNextBackspacePop = false;
                CloseSuggestions();
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Backspace)
            {
                int curLen = GetCurrentInputByteLength();
                if (_suppressNextBackspacePop)
                {
                    _suppressNextBackspacePop = false;
                }
                else if (_previousInputByteLength == 0 && curLen == 0)
                {
                    int tagCount = Tags?.Count ?? 0;
                    if (tagCount > 0)
                    {
                        RemoveTagAt(tagCount - 1);
                    }
                }

                _previousInputByteLength = curLen;
            }
            else if (key == KeyCode.Escape)
            {
                CloseSuggestions();
            }
            else if (key == KeyCode.Down && _suggestionsOpen)
            {
                EnsureFilteredSuggestions();
                int count = _filteredSuggestions.Count;
                if (count > 0)
                {
                    _highlightedSuggestionIndex = (_highlightedSuggestionIndex + 1 + count) % count;
                    StateHasChanged();
                }
            }
            else if (key == KeyCode.Up && _suggestionsOpen)
            {
                EnsureFilteredSuggestions();
                int count = _filteredSuggestions.Count;
                if (count > 0)
                {
                    _highlightedSuggestionIndex = _highlightedSuggestionIndex <= 0 ? count - 1 : _highlightedSuggestionIndex - 1;
                    StateHasChanged();
                }
            }
        }
    }

    private void ProcessInputDelimiters()
    {
        string delims = string.IsNullOrEmpty(Delimiters) ? "," : Delimiters;
        if (!TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> utf8) || utf8.IsEmpty)
        {
            return;
        }

        // Fast zero-GC scan for ASCII delimiters before decoding.
        bool foundDelimiter = false;
        for (int d = 0; d < delims.Length; d++)
        {
            char dc = delims[d];
            if (dc < 128)
            {
                if (utf8.IndexOf((byte)dc) >= 0)
                {
                    foundDelimiter = true;
                    break;
                }
            }
            else
            {
                foundDelimiter = true;
                break;
            }
        }

        if (!foundDelimiter)
        {
            return;
        }

        string text = GetInputText(InputKey);
        if (text.IndexOfAny(delims.AsSpan()) < 0)
        {
            return;
        }

        List<string> nextTags = CopyCurrentTags();
        bool addedAny = false;
        int segmentStart = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (delims.AsSpan().IndexOf(text[i]) >= 0)
            {
                ReadOnlySpan<char> part = text.AsSpan(segmentStart, i - segmentStart).Trim();
                if (!part.IsEmpty)
                {
                    addedAny |= TryAppendTag(nextTags, part.ToString());
                }

                segmentStart = i + 1;
            }
        }

        ReadOnlySpan<char> remainder = text.AsSpan(segmentStart).Trim();
        if (remainder.IsEmpty)
        {
            _ = ClearInput(InputKey);
        }
        else
        {
            // Keep trailing non-delimited fragment as active draft, or commit it when pasted multiple tokens.
            bool multiPaste = segmentStart > 0 && !remainder.IsEmpty;
            if (multiPaste)
            {
                addedAny |= TryAppendTag(nextTags, remainder.ToString());
                _ = ClearInput(InputKey);
            }
            else
            {
                Span<byte> stackBuf = stackalloc byte[256];
                ReadOnlySpan<byte> remUtf8 = PickerThunks.EncodeUtf8(remainder.ToString(), stackBuf, out byte[]? rented);
                try
                {
                    _ = SetInputUtf8(InputKey, remUtf8);
                }
                finally
                {
                    PickerThunks.ReturnRented(rented);
                }
            }
        }

        if (addedAny)
        {
            string[] snapshot = nextTags.ToArray();
            Tags = snapshot;
            _lastTagsRef = snapshot;
            _tagsVersion++;
            TagsChanged.Invoke(snapshot);
        }
    }

    private void CommitSingleTag(string rawTag)
    {
        string trimmed = rawTag.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        List<string> nextTags = CopyCurrentTags();
        if (TryAppendTag(nextTags, trimmed))
        {
            string[] snapshot = nextTags.ToArray();
            Tags = snapshot;
            _lastTagsRef = snapshot;
            _tagsVersion++;
            TagsChanged.Invoke(snapshot);
        }
    }

    private bool TryAppendTag(List<string> list, string candidate)
    {
        if (MaxTags > 0 && list.Count >= MaxTags)
        {
            return false;
        }

        if (!AllowDuplicates)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        list.Add(candidate);
        return true;
    }

    private void RemoveTagAt(int index)
    {
        IReadOnlyList<string>? current = Tags;
        if (current is null || (uint)index >= (uint)current.Count)
        {
            return;
        }

        string[] next = new string[current.Count - 1];
        int dst = 0;
        for (int i = 0; i < current.Count; i++)
        {
            if (i != index)
            {
                next[dst++] = current[i];
            }
        }

        Tags = next;
        _lastTagsRef = next;
        _tagsVersion++;
        TagsChanged.Invoke(next);
        StateHasChanged();
    }

    private List<string> CopyCurrentTags()
    {
        IReadOnlyList<string>? current = Tags;
        int count = current?.Count ?? 0;
        var list = new List<string>(count + 2);
        if (current is not null)
        {
            for (int i = 0; i < count; i++)
            {
                list.Add(current[i]);
            }
        }

        return list;
    }

    private int GetCurrentInputByteLength() =>
        TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> utf8) ? utf8.Length : 0;

    private void UpdateSuggestionsVisibility()
    {
        if (Suggestions is null || Suggestions.Count == 0 || (MaxTags > 0 && (Tags?.Count ?? 0) >= MaxTags))
        {
            CloseSuggestions();
            return;
        }

        EnsureFilteredSuggestions();
        if (_filteredSuggestions.Count > 0)
        {
            _suggestionsOpen = true;
            _portalMounted = true;
            _highlightedSuggestionIndex = 0;
        }
        else
        {
            CloseSuggestions();
        }
    }

    private void CloseSuggestions()
    {
        if (!_suggestionsOpen)
        {
            return;
        }

        _suggestionsOpen = false;
        _highlightedSuggestionIndex = -1;
        StateHasChanged();
    }

    private void EnsureFilteredSuggestions()
    {
        IReadOnlyList<string>? suggestions = Suggestions;
        int totalCount = suggestions?.Count ?? 0;
        ReadOnlySpan<byte> filterUtf8 = TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> f)
            ? f
            : ReadOnlySpan<byte>.Empty;

        if (!ReferenceEquals(_lastTagsRef, Tags))
        {
            _lastTagsRef = Tags;
            _tagsVersion++;
        }

        int tagVersion = _tagsVersion;
        if (!_filteredSuggestions.IsStale(suggestions, totalCount, filterUtf8, tagVersion))
        {
            return;
        }

        if (suggestions is null || totalCount == 0)
        {
            _filteredSuggestions.FillSequential(suggestions, 0, filterUtf8, tagVersion);
            return;
        }

        Span<char> chars = stackalloc char[PickerSearchMatcher.MaxFilterChars];
        ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(filterUtf8, chars, out bool truncated);

        _filteredSuggestions.BeginRebuild(suggestions, totalCount, filterUtf8, tagVersion);
        for (int i = 0; i < totalCount; i++)
        {
            string candidate = suggestions[i];
            if (!AllowDuplicates && ContainsTag(candidate))
            {
                continue;
            }

            if (PickerSearchMatcher.MatchesSingleText(candidate, query, filterUtf8, truncated))
            {
                _filteredSuggestions.Add(i);
            }
        }
    }

    private bool ContainsTag(string candidate)
    {
        IReadOnlyList<string>? tags = Tags;
        if (tags is null)
        {
            return false;
        }

        for (int i = 0; i < tags.Count; i++)
        {
            if (string.Equals(tags[i], candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
