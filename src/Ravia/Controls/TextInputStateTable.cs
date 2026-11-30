namespace Ravia;

/// <summary>
/// Pre-allocated zero-GC table of active <c>&lt;TextInput&gt;</c> editing buffers and layout/typography
/// metadata owned by <see cref="ComponentHost"/>.
/// </summary>
public sealed class TextInputStateTable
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
        uint userKey = 0)
    {
        TextInputSlot slot = FindOrAllocate(ownerId, stableKey);
        slot.UserKey = userKey;
        slot.IsPassword = isPassword;
        slot.IsReadOnly = isReadOnly;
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

    /// <summary>Checks whether (<paramref name="componentId"/>, <paramref name="stableKey"/>) belongs to a mounted <c>&lt;TextInput&gt;</c>.</summary>
    public bool Contains(uint componentId, uint stableKey) => FindByStableKey(componentId, stableKey) is not null;

    /// <summary>Gets the active slot for (<paramref name="componentId"/>, <paramref name="stableKey"/>), or <c>null</c>.</summary>
    internal TextInputSlot? TryGetSlot(uint componentId, uint stableKey) => FindByStableKey(componentId, stableKey);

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
            int scalars = slot.Buffer.CountScalarsUpTo(byteIndex);
            float glyphAdvance = MeasureSingleMaskAdvance(slot, metrics);
            return scalars * glyphAdvance;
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
        return slot.Buffer.CountScalarsUpTo(byteIndex) * (slot.FontSize * 0.6f);
    }

    /// <summary>
    /// Hit-tests a logical X coordinate (relative to the text origin, already adjusted for horizontal scroll)
    /// returning a valid UTF-8 scalar boundary byte offset.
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
            int scalarIdx = (int)MathF.Round(textLocalX / glyphAdvance, MidpointRounding.AwayFromZero);
            return slot.Buffer.ScalarIndexToByteOffset(scalarIdx);
        }

        if (metrics is not null)
        {
            return metrics.HitTestX(
                slot.Buffer.Utf8Span,
                textLocalX,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale);
        }

        float approxAdvance = MathF.Max(1f, slot.FontSize * 0.6f);
        int approxScalar = (int)MathF.Round(textLocalX / approxAdvance, MidpointRounding.AwayFromZero);
        return slot.Buffer.ScalarIndexToByteOffset(approxScalar);
    }

    /// <summary>Adjusts <see cref="TextInputBuffer.HorizontalScrollX"/> so the active caret stays visible inside the inner box.</summary>
    internal static void EnsureCaretVisible(TextInputSlot slot, ITextMetricsProvider? metrics)
    {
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
            placeholderColor: placeholderRgba);
        return true;
    }

    private void ComputeNativeOverlayVisibility(FrameArena arena, uint currentFrame)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int nodeCount = nodes.Length;
        if (nodeCount == 0 || arena.RootNodeIndex >= (uint)nodeCount)
        {
            return;
        }

        // Collect Pass-2 OverlayPortal roots and occluding overlay rectangles on the stack (0 B GC).
        const int MaxOverlays = 32;
        Span<uint> overlayRoots = stackalloc uint[MaxOverlays];
        Span<float> occludeRects = stackalloc float[MaxOverlays * 4];
        Span<byte> overlayOccludes = stackalloc byte[MaxOverlays];
        int overlayCount = 0;

        float vpW = arena.LogicalWidth;
        float vpH = arena.LogicalHeight;

        // First scan Pass-2 overlays so Pass-1 base inputs know if any occluding overlay covers them.
        if (arena.HasOverlays)
        {
            CollectOverlayPortals(nodes, boxes, arena.RootNodeIndex, overlayRoots, occludeRects, overlayOccludes, ref overlayCount);
        }

        // Pass 1: base tree (skipping OverlayPortal subtrees).
        TraverseAndClipSlots(
            nodes,
            boxes,
            arena.RootNodeIndex,
            0f,
            0f,
            vpW,
            vpH,
            allowRootOverlay: false,
            occludeRects,
            overlayOccludes,
            overlayStartIndex: 0,
            overlayCount: overlayCount,
            currentFrame);

        // Pass 2: each OverlayPortal subtree (occluded only by subsequent occluding overlays j > k,
        // skipping nested OverlayPortal descendants so they are evaluated in their own Pass-2 turn).
        for (int k = 0; k < overlayCount; k++)
        {
            TraverseAndClipSlots(
                nodes,
                boxes,
                overlayRoots[k],
                0f,
                0f,
                vpW,
                vpH,
                allowRootOverlay: true,
                occludeRects,
                overlayOccludes,
                overlayStartIndex: k + 1,
                overlayCount: overlayCount,
                currentFrame);
        }
    }

    private static void CollectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        uint rootIndex,
        Span<uint> overlayRoots,
        Span<float> occludeRects,
        Span<byte> overlayOccludes,
        ref int overlayCount)
    {
        CollectDirectOverlayPortals(nodes, boxes, rootIndex, followRootSiblings: true, overlayRoots, occludeRects, overlayOccludes, ref overlayCount);

        // Drain nested OverlayPortals inside already-collected portals in exact Pass-2 GPU paint order.
        for (int i = 0; i < overlayCount; i++)
        {
            uint firstChild = nodes[(int)overlayRoots[i]].FirstChildIndex;
            if (firstChild != ElementNode.NoneIndex)
            {
                CollectDirectOverlayPortals(nodes, boxes, firstChild, followRootSiblings: true, overlayRoots, occludeRects, overlayOccludes, ref overlayCount);
            }
        }
    }

    private static void CollectDirectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        uint startIndex,
        bool followRootSiblings,
        Span<uint> overlayRoots,
        Span<float> occludeRects,
        Span<byte> overlayOccludes,
        ref int overlayCount)
    {
        int nodeCount = nodes.Length;
        Span<uint> stack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        int sp = 0;
        stack[sp++] = startIndex;

        while (sp > 0)
        {
            uint idx = stack[--sp];
            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            if ((followRootSiblings || idx != startIndex) && node.NextSiblingIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp++] = node.NextSiblingIndex;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                if (overlayCount < overlayRoots.Length)
                {
                    ref readonly LayoutBox b = ref boxes[(int)idx];
                    overlayRoots[overlayCount] = idx;
                    overlayOccludes[overlayCount] = (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0 &&
                        b.Width > 0f && b.Height > 0f
                        ? (byte)1
                        : (byte)0;
                    int r = overlayCount * 4;
                    occludeRects[r] = b.X;
                    occludeRects[r + 1] = b.Y;
                    occludeRects[r + 2] = b.X + b.Width;
                    occludeRects[r + 3] = b.Y + b.Height;
                    overlayCount++;
                }

                continue;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp++] = node.FirstChildIndex;
            }
        }
    }

    private void TraverseAndClipSlots(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        uint startIndex,
        float initClipL,
        float initClipT,
        float initClipR,
        float initClipB,
        bool allowRootOverlay,
        ReadOnlySpan<float> occludeRects,
        ReadOnlySpan<byte> overlayOccludes,
        int overlayStartIndex,
        int overlayCount,
        uint currentFrame)
    {
        int nodeCount = nodes.Length;
        Span<uint> nodeStack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        Span<float> clipL = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipT = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipR = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipB = stackalloc float[FrameBuilder.MaxDepth + 4];

        int sp = 0;
        nodeStack[sp] = startIndex;
        clipL[sp] = initClipL;
        clipT[sp] = initClipT;
        clipR[sp] = initClipR;
        clipB[sp] = initClipB;
        sp++;

        while (sp > 0)
        {
            sp--;
            uint idx = nodeStack[sp];
            float cL = clipL[sp];
            float cT = clipT[sp];
            float cR = clipR[sp];
            float cB = clipB[sp];

            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            if (idx != startIndex && node.NextSiblingIndex != ElementNode.NoneIndex && sp < nodeStack.Length)
            {
                nodeStack[sp] = node.NextSiblingIndex;
                clipL[sp] = cL;
                clipT[sp] = cT;
                clipR[sp] = cR;
                clipB[sp] = cB;
                sp++;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(allowRootOverlay && idx == startIndex))
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.RoleTextInput) != 0)
            {
                UpdateSlotOverlayClip(idx, cL, cT, cR, cB, occludeRects, overlayOccludes, overlayStartIndex, overlayCount, currentFrame);
            }

            float nextL = cL;
            float nextT = cT;
            float nextR = cR;
            float nextB = cB;

            OverflowMode ox = node.Style.EffectiveOverflowX;
            OverflowMode oy = node.Style.EffectiveOverflowY;
            if (ox is OverflowMode.Clip or OverflowMode.Scroll || oy is OverflowMode.Clip or OverflowMode.Scroll)
            {
                ref readonly LayoutBox b = ref boxes[(int)idx];
                float border = float.IsFinite(node.Style.BorderWidth) && node.Style.BorderWidth > 0f ? node.Style.BorderWidth : 0f;
                if (ox is OverflowMode.Clip or OverflowMode.Scroll)
                {
                    nextL = MathF.Max(nextL, b.X + border);
                    nextR = MathF.Min(nextR, b.X + b.Width - border);
                }

                if (oy is OverflowMode.Clip or OverflowMode.Scroll)
                {
                    nextT = MathF.Max(nextT, b.Y + border);
                    nextB = MathF.Min(nextB, b.Y + b.Height - border);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && sp < nodeStack.Length)
            {
                nodeStack[sp] = node.FirstChildIndex;
                clipL[sp] = nextL;
                clipT[sp] = nextT;
                clipR[sp] = nextR;
                clipB[sp] = nextB;
                sp++;
            }
        }
    }

    private void UpdateSlotOverlayClip(
        uint containerNodeIndex,
        float clipL,
        float clipT,
        float clipR,
        float clipB,
        ReadOnlySpan<float> occludeRects,
        ReadOnlySpan<byte> overlayOccludes,
        int overlayStartIndex,
        int overlayCount,
        uint currentFrame)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null ||
                !slot.InUse ||
                slot.ContainerNodeIndex != containerNodeIndex ||
                (currentFrame != 0 && slot.VisitedFrame != currentFrame))
            {
                continue;
            }

            float visL = MathF.Max(slot.InnerLeftX, clipL);
            float visT = MathF.Max(slot.InnerTopY, clipT);
            float visR = MathF.Min(slot.InnerLeftX + slot.InnerWidth, clipR);
            float visB = MathF.Min(slot.InnerTopY + slot.InnerHeight, clipB);
            float visW = visR - visL;
            float visH = visB - visT;
            if (visW <= 1f || visH <= 1f)
            {
                slot.IsVisibleForNativeOverlay = false;
                return;
            }

            for (int j = overlayStartIndex; j < overlayCount; j++)
            {
                if (overlayOccludes[j] == 0)
                {
                    continue;
                }

                int r = j * 4;
                if (visL < occludeRects[r + 2] && visR > occludeRects[r] &&
                    visT < occludeRects[r + 3] && visB > occludeRects[r + 1])
                {
                    slot.IsVisibleForNativeOverlay = false;
                    return;
                }
            }

            slot.IsVisibleForNativeOverlay = true;
            slot.ClippedLeftX = visL;
            slot.ClippedTopY = visT;
            slot.ClippedWidth = visW;
            slot.ClippedHeight = visH;
            return;
        }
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
        public uint VisitedFrame;
        public readonly TextInputBuffer Buffer = new();
    }
}
