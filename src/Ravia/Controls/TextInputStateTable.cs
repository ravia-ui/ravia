namespace Ravia;

/// <summary>
/// Read-only metadata snapshot for a mounted <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> slot,
/// queried on demand by <c>Ravia.Testing</c> and inspection tools with 0 B GC.
/// </summary>
/// <param name="IsPassword"><c>true</c> when input text must be masked (e.g., <c>'\u2022'</c>) in dumps and accessibility.</param>
/// <param name="IsReadOnly"><c>true</c> when edits are rejected.</param>
/// <param name="IsMultiline"><c>true</c> for wrapped multi-line <c>&lt;TextArea&gt;</c> slots.</param>
/// <param name="TextNodeIndex">Arena node index of the internal shaped text node, or <see cref="ElementNode.NoneIndex"/>.</param>
public readonly record struct TextInputMetadataSnapshot(
    bool IsPassword,
    bool IsReadOnly,
    bool IsMultiline,
    uint TextNodeIndex);

/// <summary>
/// Pre-allocated zero-GC table of active <c>&lt;TextInput&gt;</c> editing buffers and layout/typography
/// metadata owned by <see cref="ComponentHost"/>.
/// </summary>
public sealed partial class TextInputStateTable
{
    private const int InitialCapacity = 16;

    private TextInputSlot?[] _slots = new TextInputSlot?[InitialCapacity];
    private Action? _onExternalImeReset;
    private uint _activeNativeOverlayComponentId;
    private uint _activeNativeOverlayStableKey;

    /// <summary>
    /// Opt-in flag enabled strictly by mobile hosts (<c>Ravia.Host.iOS</c> / <c>Ravia.Host.Android</c>)
    /// to delegate focused editable <c>&lt;TextInput&gt;</c> rendering and IME to a single pooled native
    /// <c>UITextField</c> / <c>EditText</c> overlay. Always <c>false</c> on desktop hosts.
    /// </summary>
    public bool UseNativeTextInputOverlay { get; set; }

    /// <summary>
    /// True when <see cref="UseNativeTextInputOverlay"/> is active and at least one focused <c>&lt;TextInput&gt;</c>
    /// or <c>&lt;TextArea&gt;</c> slot suppressed its GPU text during the most recent render (0 B GC).
    /// </summary>
    public bool HasSuppressedGpuText
    {
        get
        {
            if (!UseNativeTextInputOverlay)
            {
                return false;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] is { InUse: true, WasFocusedDuringRender: true, WasGpuTextSuppressed: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Updates <see cref="UseNativeTextInputOverlay"/> and marks any focused <c>&lt;TextInput&gt;</c> / <c>&lt;TextArea&gt;</c>
    /// whose GPU text suppression state changed dirty on <paramref name="host"/>.
    /// </summary>
    public void SetUseNativeTextInputOverlay(bool enabled, ComponentHost? host)
    {
        if (UseNativeTextInputOverlay == enabled)
        {
            return;
        }

        UseNativeTextInputOverlay = enabled;
        if (host is not null)
        {
            DirtySlotsWithMismatchedGpuSuppression(host);
        }
    }

    /// <summary>
    /// Temporarily suppresses mobile native <c>&lt;TextInput&gt;</c> focus activation and GPU text hiding
    /// while a touch sequence is within slop disambiguation, preventing blank text or accidental keyboard
    /// popups during scroll drags.
    /// </summary>
    public bool SuppressNativeOverlayActivation { get; set; }

    /// <summary>
    /// Updates <see cref="SuppressNativeOverlayActivation"/> and dirties any focused <c>&lt;TextInput&gt;</c>
    /// whose GPU text suppression state now disagrees with its last rendered state.
    /// </summary>
    public void SetSuppressNativeOverlayActivation(bool suppress, ComponentHost? host)
    {
        if (SuppressNativeOverlayActivation == suppress)
        {
            return;
        }

        SuppressNativeOverlayActivation = suppress;
        if (!suppress && host is not null)
        {
            DirtySlotsWithMismatchedGpuSuppression(host);
        }
    }

    /// <summary>
    /// Records the currently visible pooled native mobile overlay target (<c>0, 0</c> when hidden),
    /// ensuring an already-visible overlay stays GPU-suppressed during subsequent touch drags and
    /// dirtying any focused <c>&lt;TextInput&gt;</c> whose GPU suppression state changed.
    /// </summary>
    public void SetActiveNativeOverlayTarget(uint componentId, uint stableKey, ComponentHost? host)
    {
        if (_activeNativeOverlayComponentId == componentId && _activeNativeOverlayStableKey == stableKey)
        {
            return;
        }

        _activeNativeOverlayComponentId = componentId;
        _activeNativeOverlayStableKey = stableKey;
        if (host is not null)
        {
            DirtySlotsWithMismatchedGpuSuppression(host);
        }
    }

    internal bool ShouldSuppressGpuTextForNativeOverlay(TextInputSlot? slot)
    {
        if (!UseNativeTextInputOverlay || slot is not { IsReadOnly: false, IsVisibleForNativeOverlay: true })
        {
            return false;
        }

        if (!SuppressNativeOverlayActivation)
        {
            return true;
        }

        return slot.OwnerId.Value == _activeNativeOverlayComponentId &&
            slot.StableKey == _activeNativeOverlayStableKey;
    }

    private void DirtySlotsWithMismatchedGpuSuppression(ComponentHost host)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null || !slot.InUse || !slot.WasFocusedDuringRender)
            {
                continue;
            }

            if (slot.WasGpuTextSuppressed != ShouldSuppressGpuTextForNativeOverlay(slot))
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    /// <summary>Registers a host callback invoked when a programmatic <c>Value</c> change interrupts active IME composition.</summary>
    public void SetExternalImeResetHandler(Action? handler) => _onExternalImeReset = handler;

    /// <summary>
    /// Acquires or updates the <see cref="TextInputSlot"/> for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)
    /// during <c>Render</c> with 0 B steady-state GC allocation.
    /// </summary>
    internal TextInputSlot AcquireForRender(
        ComponentId ownerId,
        uint stableKey,
        string? controlledValue,
        bool hasControlledValue,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        uint currentFrame,
        uint userKey = 0,
        bool isMultiline = false,
        AutofillContentType autofillContentType = AutofillContentType.None)
    {
        TextInputSlot slot = FindOrAllocate(ownerId, stableKey);
        slot.UserKey = userKey;
        slot.IsMultiline = isMultiline;
        slot.Buffer.IsMultiline = isMultiline;
        slot.IsPassword = isPassword;
        slot.IsReadOnly = isReadOnly;
        slot.AutofillContentType = autofillContentType;
        slot.EventSlotId = eventSlotId;
        slot.FontSize = fontSize;
        slot.LineHeight = lineHeight;
        slot.FontWeight = fontWeight;
        slot.DpiScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        slot.VisitedFrame = currentFrame;

        if ((isPassword || isReadOnly) && slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.CancelMarkedText();
            _onExternalImeReset?.Invoke();
        }

        if (hasControlledValue && slot.Buffer.SyncExternalValue(controlledValue))
        {
            _onExternalImeReset?.Invoke();
        }

        return slot;
    }

    /// <summary>
    /// Acquires or updates the <see cref="TextInputSlot"/> for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)
    /// and optionally synchronizes its buffer from <paramref name="syncUtf8"/> on Frame 1 / external updates with 0 B GC.
    /// </summary>
    internal TextInputSlot AcquireForRenderWithUtf8Sync(
        ComponentId ownerId,
        uint stableKey,
        ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        uint currentFrame,
        uint userKey = 0,
        AutofillContentType autofillContentType = AutofillContentType.None,
        bool isMultiline = false)
    {
        TextInputSlot slot = FindOrAllocate(ownerId, stableKey);
        slot.UserKey = userKey;
        slot.IsMultiline = isMultiline;
        slot.Buffer.IsMultiline = isMultiline;
        slot.IsPassword = isPassword;
        slot.IsReadOnly = isReadOnly;
        slot.AutofillContentType = autofillContentType;
        slot.EventSlotId = eventSlotId;
        slot.FontSize = fontSize;
        slot.LineHeight = lineHeight;
        slot.FontWeight = fontWeight;
        slot.DpiScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        slot.VisitedFrame = currentFrame;

        if ((isPassword || isReadOnly) && slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.CancelMarkedText();
            _onExternalImeReset?.Invoke();
        }

        if (applySyncUtf8 && slot.Buffer.SyncExternalUtf8(syncUtf8))
        {
            _onExternalImeReset?.Invoke();
        }

        return slot;
    }

    /// <summary>Checks whether (<paramref name="componentId"/>, <paramref name="stableKey"/>) belongs to a mounted <c>&lt;TextInput&gt;</c>.</summary>
    public bool Contains(uint componentId, uint stableKey) => FindByStableKey(componentId, stableKey) is not null;

    /// <summary>Gets the active slot for (<paramref name="componentId"/>, <paramref name="stableKey"/>), or <c>null</c>.</summary>
    internal TextInputSlot? TryGetSlot(uint componentId, uint stableKey) => FindByStableKey(componentId, stableKey);

    /// <summary>
    /// Looks up read-only metadata (<c>IsPassword</c>, <c>IsReadOnly</c>, <c>IsMultiline</c>, <c>TextNodeIndex</c>)
    /// for (<paramref name="componentId"/>, <paramref name="stableKey"/>) with 0 B GC.
    /// </summary>
    public bool TryGetInputMetadata(uint componentId, uint stableKey, out TextInputMetadataSnapshot snapshot)
    {
        TextInputSlot? slot = FindByStableKey(componentId, stableKey);
        if (slot is null)
        {
            snapshot = default;
            return false;
        }

        snapshot = new TextInputMetadataSnapshot(
            slot.IsPassword,
            slot.IsReadOnly,
            slot.IsMultiline,
            slot.TextNodeIndex);
        return true;
    }

    /// <summary>Reads the UTF-8 editing buffer slice for (<paramref name="componentId"/>, <paramref name="stableKey"/>) with 0 B GC.</summary>
    public bool TryGetTextUtf8(uint componentId, uint stableKey, out ReadOnlySpan<byte> utf8)
    {
        TextInputSlot? slot = FindByStableOrUserKey(componentId, stableKey);
        if (slot is null)
        {
            utf8 = ReadOnlySpan<byte>.Empty;
            return false;
        }

        utf8 = slot.Buffer.Utf8Span;
        return true;
    }

    /// <summary>Decodes the editing buffer for (<paramref name="componentId"/>, <paramref name="stableKey"/>) as a managed <see cref="string"/>.</summary>
    public string GetTextString(uint componentId, uint stableKey)
    {
        TextInputSlot? slot = FindByStableOrUserKey(componentId, stableKey);
        return slot is null ? string.Empty : slot.Buffer.GetString();
    }

    /// <summary>Replaces the editing buffer for (<paramref name="ownerId"/>, <paramref name="stableKey"/>) with UTF-8 bytes (0 B GC).</summary>
    public bool SetTextUtf8(ComponentId ownerId, uint stableKey, ReadOnlySpan<byte> utf8, IComponentHost host)
    {
        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, stableKey);
        if (slot is null)
        {
            return false;
        }

        bool hadMarked = slot.Buffer.HasMarkedText;
        slot.Buffer.SetUtf8(utf8);
        if (hadMarked && !slot.Buffer.HasMarkedText)
        {
            _onExternalImeReset?.Invoke();
        }

        host.MarkComponentDirty(ownerId);
        return true;
    }

    /// <summary>Clears the editing buffer for (<paramref name="ownerId"/>, <paramref name="stableKey"/>) with 0 B GC.</summary>
    public bool ClearText(ComponentId ownerId, uint stableKey, IComponentHost host)
    {
        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, stableKey);
        if (slot is null)
        {
            return false;
        }

        bool hadMarked = slot.Buffer.HasMarkedText;
        slot.Buffer.Clear();
        if (hadMarked)
        {
            _onExternalImeReset?.Invoke();
        }

        host.MarkComponentDirty(ownerId);
        return true;
    }

    /// <summary>
    /// Measures logical caret X for <paramref name="byteIndex"/> inside <paramref name="slot"/>,
    /// handling both proportional normal text (<see cref="ITextMetricsProvider"/>) and scalar-based
    /// <c>·</c> password masking.
    /// </summary>
    internal static float MeasureCaretX(TextInputSlot slot, int byteIndex, ITextMetricsProvider? metrics)
    {
        if (slot.Buffer.LengthBytes == 0 || byteIndex <= 0)
        {
            return 0f;
        }

        if (slot.IsPassword)
        {
            int graphemes = slot.Buffer.CountGraphemesUpTo(byteIndex);
            float glyphAdvance = MeasureSingleMaskAdvance(slot, metrics);
            return graphemes * glyphAdvance;
        }

        if (metrics is not null)
        {
            return metrics.MeasureCaretX(
                slot.Buffer.Utf8Span,
                byteIndex,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale);
        }

        // Deterministic fallback when no native metrics provider is attached (pure unit tests).
        return slot.Buffer.CountGraphemesUpTo(byteIndex) * (slot.FontSize * 0.6f);
    }

    /// <summary>
    /// Hit-tests a logical X coordinate (relative to the text origin, already adjusted for horizontal scroll)
    /// returning a valid UAX #29 extended grapheme cluster boundary byte offset.
    /// </summary>
    internal static int HitTestX(TextInputSlot slot, float textLocalX, ITextMetricsProvider? metrics)
    {
        if (slot.Buffer.LengthBytes == 0 || !float.IsFinite(textLocalX) || textLocalX <= 0f)
        {
            return 0;
        }

        if (slot.IsPassword)
        {
            float glyphAdvance = MathF.Max(1f, MeasureSingleMaskAdvance(slot, metrics));
            int graphemeIdx = (int)MathF.Round(textLocalX / glyphAdvance, MidpointRounding.AwayFromZero);
            return slot.Buffer.GraphemeIndexToByteOffset(graphemeIdx);
        }

        if (metrics is not null)
        {
            int nativeOffset = metrics.HitTestX(
                slot.Buffer.Utf8Span,
                textLocalX,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale);
            return Utf8TextSegmentation.ClampToGraphemeBoundary(slot.Buffer.Utf8Span, nativeOffset);
        }

        float approxAdvance = MathF.Max(1f, slot.FontSize * 0.6f);
        int approxGrapheme = (int)MathF.Round(textLocalX / approxAdvance, MidpointRounding.AwayFromZero);
        return slot.Buffer.GraphemeIndexToByteOffset(approxGrapheme);
    }

    /// <summary>Adjusts scroll offset so the active caret stays visible inside the inner box.</summary>
    internal static void EnsureCaretVisible(TextInputSlot slot, ITextMetricsProvider? metrics)
    {
        if (slot.IsMultiline)
        {
            EnsureMultilineCaretVisible(slot, metrics);
            return;
        }

        float caretX = MeasureCaretX(slot, slot.Buffer.CaretByteIndex, metrics);
        float innerW = slot.InnerWidth;
        if (innerW <= 4f)
        {
            slot.Buffer.HorizontalScrollX = 0f;
            return;
        }

        const float CaretMargin = 2f;
        float scrollX = slot.Buffer.HorizontalScrollX;
        if (caretX < scrollX)
        {
            scrollX = MathF.Max(0f, caretX - CaretMargin);
        }
        else if (caretX > scrollX + innerW - CaretMargin)
        {
            scrollX = MathF.Max(0f, caretX - innerW + CaretMargin);
        }

        float totalW = MeasureCaretX(slot, slot.Buffer.LengthBytes, metrics);
        float maxScroll = MathF.Max(0f, totalW - innerW + CaretMargin);
        slot.Buffer.HorizontalScrollX = Math.Clamp(scrollX, 0f, maxScroll);
    }

    /// <summary>Updates inner clip width and screen-space text origin from <see cref="FrameArena.ActiveLayoutBoxes"/>.</summary>
    public void SyncFromLayout(FrameArena arena, uint currentFrame = 0, ComponentHost? host = null)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int count = nodes.Length;

        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null ||
                !slot.InUse ||
                (currentFrame != 0 && slot.VisitedFrame != currentFrame) ||
                slot.ContainerNodeIndex >= (uint)count)
            {
                continue;
            }

            ref readonly ElementNode containerNode = ref nodes[(int)slot.ContainerNodeIndex];
            ref readonly LayoutBox containerBox = ref boxes[(int)slot.ContainerNodeIndex];
            bool hiddenInLayout = (containerNode.Style.Flags & StyleFlags.DisplayNone) != 0 ||
                (containerBox.Width <= 0f && containerBox.Height <= 0f);
            if (!hiddenInLayout)
            {
                float border = float.IsFinite(containerNode.Style.BorderWidth) && containerNode.Style.BorderWidth > 0f
                    ? containerNode.Style.BorderWidth
                    : 0f;
                float padL = float.IsFinite(containerNode.Style.Padding.Left) && containerNode.Style.Padding.Left > 0f
                    ? containerNode.Style.Padding.Left
                    : 0f;
                float padR = float.IsFinite(containerNode.Style.Padding.Right) && containerNode.Style.Padding.Right > 0f
                    ? containerNode.Style.Padding.Right
                    : 0f;

                float padT = float.IsFinite(containerNode.Style.Padding.Top) && containerNode.Style.Padding.Top > 0f
                    ? containerNode.Style.Padding.Top
                    : 0f;
                float padB = float.IsFinite(containerNode.Style.Padding.Bottom) && containerNode.Style.Padding.Bottom > 0f
                    ? containerNode.Style.Padding.Bottom
                    : 0f;

                slot.InnerLeftX = containerBox.X + border + padL;
                slot.InnerWidth = MathF.Max(0f, containerBox.Width - (border * 2f) - padL - padR);
                slot.InnerTopY = containerBox.Y + border + padT;
                slot.InnerHeight = MathF.Max(0f, containerBox.Height - (border * 2f) - padT - padB);
                if (slot.IsMultiline)
                {
                    float maxScrollY = MathF.Max(0f, slot.MultilineContentHeight - slot.InnerHeight);
                    slot.Buffer.VerticalScrollY = Math.Clamp(slot.Buffer.VerticalScrollY, 0f, maxScrollY);
                }
            }

            slot.TextColor = containerNode.Style.TextColor;
            slot.IsVisibleForNativeOverlay = false;
            slot.ClippedLeftX = 0f;
            slot.ClippedTopY = 0f;
            slot.ClippedWidth = 0f;
            slot.ClippedHeight = 0f;
        }

        if (UseNativeTextInputOverlay)
        {
            ComputeNativeOverlayVisibility(arena, currentFrame);
            if (host is not null)
            {
                for (int i = 0; i < _slots.Length; i++)
                {
                    TextInputSlot? slot = _slots[i];
                    if (slot is null ||
                        !slot.InUse ||
                        !slot.WasFocusedDuringRender ||
                        (currentFrame != 0 && slot.VisitedFrame != currentFrame))
                    {
                        continue;
                    }

                    bool shouldSuppressNow = ShouldSuppressGpuTextForNativeOverlay(slot);
                    if (slot.WasGpuTextSuppressed != shouldSuppressNow)
                    {
                        host.MarkComponentDirty(slot.OwnerId);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Builds the zero-GC <see cref="NativeTextInputOverlaySpec"/> for (<paramref name="componentId"/>,
    /// <paramref name="stableKey"/>) using resolved colors from <paramref name="palette"/>.
    /// Returns <c>false</c> when native overlay mode is disabled, the slot is read-only, or it is clipped/occluded.
    /// </summary>
    public bool TryGetNativeOverlaySpec(
        uint componentId,
        uint stableKey,
        in ThemePalette palette,
        out NativeTextInputOverlaySpec spec)
    {
        if (!UseNativeTextInputOverlay || componentId == 0 || stableKey == 0)
        {
            spec = default;
            return false;
        }

        TextInputSlot? slot = FindByStableKey(componentId, stableKey);
        if (slot is null ||
            slot.IsReadOnly ||
            !slot.IsVisibleForNativeOverlay ||
            slot.ClippedWidth <= 1f ||
            slot.ClippedHeight <= 1f)
        {
            spec = default;
            return false;
        }

        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        int startUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.SelectionStart);
        int endUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.SelectionEnd);
        ThemeColorRgba textRgba = palette.Resolve(slot.TextColor);
        ThemeColorRgba placeholderRgba = palette.GetColor(ThemeColorId.TextMuted);

        spec = new NativeTextInputOverlaySpec(
            isActive: true,
            componentId: componentId,
            stableKey: stableKey,
            x: slot.ClippedLeftX,
            y: slot.ClippedTopY,
            width: slot.ClippedWidth,
            height: slot.ClippedHeight,
            fontSize: slot.FontSize,
            fontWeight: slot.FontWeight,
            isPassword: slot.IsPassword,
            isReadOnly: slot.IsReadOnly,
            selectionStartUtf16: startUtf16,
            selectionLengthUtf16: Math.Max(0, endUtf16 - startUtf16),
            textRevision: slot.Buffer.TextRevision,
            textColor: textRgba,
            placeholderColor: placeholderRgba,
            isMultiline: slot.IsMultiline,
            autofillContentType: slot.AutofillContentType);
        return true;
    }

    /// <summary>Rebases tracked node indices for a memoized component subtree.</summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null || !slot.InUse || slot.OwnerId.Value != ownerId.Value)
            {
                continue;
            }

            slot.VisitedFrame = currentFrame;
            if (slot.ContainerNodeIndex != ElementNode.NoneIndex)
            {
                slot.ContainerNodeIndex = (uint)((long)slot.ContainerNodeIndex + nodeDelta);
            }

            if (slot.TextNodeIndex != ElementNode.NoneIndex)
            {
                slot.TextNodeIndex = (uint)((long)slot.TextNodeIndex + nodeDelta);
            }
        }
    }

    /// <summary>Prunes conditionally unrendered text-input slots whose <c>VisitedFrame</c> differs from <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        bool hadMarked = false;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.VisitedFrame != currentFrame)
            {
                if (slot.Buffer.HasMarkedText)
                {
                    hadMarked = true;
                }

                slot.InUse = false;
                _slots[i] = null;
            }
        }

        if (hadMarked)
        {
            _onExternalImeReset?.Invoke();
        }
    }

    /// <summary>Releases all text-input buffers owned by an unmounted component.</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        bool hadMarked = false;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.OwnerId.Value == ownerId.Value)
            {
                if (slot.Buffer.HasMarkedText)
                {
                    hadMarked = true;
                }

                slot.InUse = false;
                _slots[i] = null;
            }
        }

        if (hadMarked)
        {
            _onExternalImeReset?.Invoke();
        }
    }

    /// <summary>Clears all text-input state.</summary>
    public void Clear()
    {
        bool hadMarked = false;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.Buffer.HasMarkedText)
            {
                hadMarked = true;
                break;
            }
        }

        Array.Clear(_slots);
        if (hadMarked)
        {
            _onExternalImeReset?.Invoke();
        }
    }

    private static float MeasureSingleMaskAdvance(TextInputSlot slot, ITextMetricsProvider? metrics)
    {
        if (metrics is not null)
        {
            ReadOnlySpan<byte> mask = TextInputBuffer.PasswordMaskGlyphUtf8;
            float w = metrics.MeasureCaretX(mask, mask.Length, slot.FontSize, slot.LineHeight, slot.FontWeight, slot.DpiScale);
            if (w > 0f && float.IsFinite(w))
            {
                return w;
            }
        }

        return slot.FontSize * 0.55f;
    }

    private TextInputSlot? FindByStableKey(uint componentId, uint stableKey)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? s = _slots[i];
            if (s is not null && s.InUse && s.OwnerId.Value == componentId && s.StableKey == stableKey)
            {
                return s;
            }
        }

        return null;
    }

    private TextInputSlot? FindByStableOrUserKey(uint componentId, uint key)
    {
        TextInputSlot? userMatch = null;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? s = _slots[i];
            if (s is null || !s.InUse || s.OwnerId.Value != componentId)
            {
                continue;
            }

            if (s.StableKey == key)
            {
                return s;
            }

            if (userMatch is null && key != 0 && s.UserKey == key)
            {
                userMatch = s;
            }
        }

        return userMatch;
    }

    private TextInputSlot FindOrAllocate(ComponentId ownerId, uint stableKey)
    {
        int freeIdx = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? s = _slots[i];
            if (s is not null && s.InUse && s.OwnerId.Value == ownerId.Value && s.StableKey == stableKey)
            {
                return s;
            }

            if (freeIdx < 0 && (s is null || !s.InUse))
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _slots.Length;
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        var created = new TextInputSlot
        {
            InUse = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            ContainerNodeIndex = ElementNode.NoneIndex,
            TextNodeIndex = ElementNode.NoneIndex,
        };
        _slots[freeIdx] = created;
        return created;
    }

    internal sealed class TextInputSlot
    {
        public bool InUse;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint UserKey;
        public ushort EventSlotId;
        public uint ContainerNodeIndex;
        public uint TextNodeIndex;
        public float FontSize = 14f;
        public float LineHeight;
        public ushort FontWeight = 400;
        public float DpiScale = 1f;
        public float InnerLeftX;
        public float InnerWidth;
        public float InnerTopY;
        public float InnerHeight;
        public float ClippedLeftX;
        public float ClippedTopY;
        public float ClippedWidth;
        public float ClippedHeight;
        public ColorToken TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary);
        public bool IsVisibleForNativeOverlay;
        public bool WasFocusedDuringRender;
        public bool WasGpuTextSuppressed;
        public bool IsPassword;
        public bool IsReadOnly;
        public bool IsMultiline;
        public AutofillContentType AutofillContentType;
        public float MultilineContentHeight;
        public uint VisitedFrame;
        public readonly TextInputBuffer Buffer = new();
    }
}
