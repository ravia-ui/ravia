using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host;

public sealed partial class ComponentScene<TRoot>
{
    private struct MobileTargetEntry
    {
        public uint ComponentId;
        public IMobileTextInputTarget? Target;
    }

    private FrameArena? _lastLaidOutArena;
    private MobileTargetEntry[] _mobileTargets = [];
    private int _mobileTargetCount;

    /// <inheritdoc />
    void IMobileTextInputRegistry.RegisterMobileTextInputTarget(uint componentId, IMobileTextInputTarget target)
    {
        if (componentId == 0 || target is null)
        {
            return;
        }

        int freeSlot = -1;
        for (int i = 0; i < _mobileTargetCount; i++)
        {
            ref MobileTargetEntry entry = ref _mobileTargets[i];
            if (entry.ComponentId == componentId || ReferenceEquals(entry.Target, target))
            {
                entry.ComponentId = componentId;
                entry.Target = target;
                return;
            }

            if (entry.Target is null && freeSlot < 0)
            {
                freeSlot = i;
            }
        }

        if (freeSlot >= 0)
        {
            _mobileTargets[freeSlot] = new MobileTargetEntry { ComponentId = componentId, Target = target };
            return;
        }

        if (_mobileTargetCount == _mobileTargets.Length)
        {
            Array.Resize(ref _mobileTargets, _mobileTargets.Length == 0 ? 4 : _mobileTargets.Length * 2);
        }

        _mobileTargets[_mobileTargetCount++] = new MobileTargetEntry { ComponentId = componentId, Target = target };
    }

    /// <inheritdoc />
    void IMobileTextInputRegistry.UnregisterMobileTextInputTarget(uint componentId, IMobileTextInputTarget target)
    {
        for (int i = 0; i < _mobileTargetCount; i++)
        {
            ref MobileTargetEntry entry = ref _mobileTargets[i];
            if ((componentId != 0 && entry.ComponentId == componentId) || ReferenceEquals(entry.Target, target))
            {
                entry = default;
            }
        }

        while (_mobileTargetCount > 0 && _mobileTargets[_mobileTargetCount - 1].Target is null)
        {
            _mobileTargetCount--;
        }
    }

    private void ClearMobileTextInputTargets()
    {
        if (_mobileTargetCount > 0)
        {
            Array.Clear(_mobileTargets, 0, _mobileTargetCount);
            _mobileTargetCount = 0;
        }
    }

    private bool TryGetMobileTextInputTarget(uint componentId, [NotNullWhen(true)] out IMobileTextInputTarget? target)
    {
        if (componentId != 0 && _mobileTargetCount > 0)
        {
            var id = new ComponentId(componentId);
            for (int i = 0; i < _mobileTargetCount; i++)
            {
                ref MobileTargetEntry entry = ref _mobileTargets[i];
                if (entry.ComponentId == componentId && entry.Target is not null)
                {
                    if (!_host.IsMounted(id))
                    {
                        entry = default;
                        break;
                    }

                    target = entry.Target;
                    return true;
                }
            }
        }

        target = null;
        return false;
    }

    /// <inheritdoc />
    public bool IsCustomMobileTextInputTarget(uint componentId, uint stableKey)
    {
        if (componentId == 0 || stableKey == 0 || _host.TextInputStates.Contains(componentId, stableKey))
        {
            return false;
        }

        return TryGetMobileTextInputTarget(componentId, out IMobileTextInputTarget? resolved) && resolved is not null;
    }

    /// <inheritdoc />
    public bool TryGetNativeTextInputOverlaySpec(in ThemePalette palette, out NativeTextInputOverlaySpec spec) =>
        TryGetNativeTextInputOverlaySpec(in palette, out spec, out _);

    /// <inheritdoc />
    public bool TryGetNativeTextInputOverlaySpec(
        in ThemePalette palette,
        out NativeTextInputOverlaySpec spec,
        out bool isImeProxy)
    {
        if (_interaction.TryGetNativeTextInputOverlaySpec(_host, in palette, out spec))
        {
            isImeProxy = false;
            return true;
        }

        isImeProxy = false;
        if (!_host.TextInputStates.UseNativeTextInputOverlay || _lastLaidOutArena is not { } arena)
        {
            spec = default;
            return false;
        }

        InteractionSnapshot snapshot = _interaction.Snapshot;
        uint compId = snapshot.FocusedComponentId;
        uint focusedKey = snapshot.FocusedStableKey;
        if (compId == 0 ||
            focusedKey == 0 ||
            !TryGetMobileTextInputTarget(compId, out IMobileTextInputTarget? target) ||
            !target.TryGetMobileTextInputSession(focusedKey, out MobileTextInputSessionSpec session) ||
            session.IsReadOnly)
        {
            spec = default;
            return false;
        }

        uint anchorKey = session.AnchorStableKey != 0 ? session.AnchorStableKey : focusedKey;
        if (!TryResolveClippedNodeBounds(
                arena,
                compId,
                anchorKey,
                out LayoutBox anchorBox,
                out float clipL,
                out float clipT,
                out float clipR,
                out float clipB) &&
            (anchorKey == focusedKey ||
             !TryResolveClippedNodeBounds(
                 arena,
                 compId,
                 focusedKey,
                 out anchorBox,
                 out clipL,
                 out clipT,
                 out clipR,
                 out clipB)))
        {
            spec = default;
            return false;
        }

        float rawX = anchorBox.X + session.LocalX;
        float rawY = anchorBox.Y + session.LocalY;
        float rawW = session.Width > 0f ? session.Width : anchorBox.Width;
        float rawH = session.Height > 0f ? session.Height : anchorBox.Height;

        float visL = MathF.Max(rawX, clipL);
        float visT = MathF.Max(rawY, clipT);
        float visR = MathF.Min(rawX + rawW, clipR);
        float visB = MathF.Min(rawY + rawH, clipB);
        float visW = visR - visL;
        float visH = visB - visT;
        if (visW <= 1f || visH <= 1f)
        {
            spec = default;
            return false;
        }

        ThemeColorRgba textRgba = palette.GetColor(ThemeColorId.TextPrimary);
        ThemeColorRgba placeholderRgba = palette.GetColor(ThemeColorId.TextMuted);
        isImeProxy = session.IsImeProxy;
        spec = new NativeTextInputOverlaySpec(
            isActive: true,
            componentId: compId,
            stableKey: focusedKey,
            x: visL,
            y: visT,
            width: visW,
            height: visH,
            fontSize: session.FontSize,
            fontWeight: session.FontWeight,
            isPassword: false,
            isReadOnly: false,
            selectionStartUtf16: session.SelectionStartUtf16,
            selectionLengthUtf16: session.SelectionLengthUtf16,
            textRevision: session.TextRevision,
            textColor: textRgba,
            placeholderColor: placeholderRgba,
            isMultiline: session.IsMultiline,
            autofillContentType: AutofillContentType.None);
        return true;
    }

    /// <inheritdoc />
    public bool TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? placeholder)
    {
        if (_interaction.TryGetFocusedTextInputTextAndPlaceholder(_host, out text, out placeholder))
        {
            return true;
        }

        InteractionSnapshot snapshot = _interaction.Snapshot;
        if (snapshot.FocusedComponentId != 0 &&
            snapshot.FocusedStableKey != 0 &&
            TryGetMobileTextInputTarget(snapshot.FocusedComponentId, out IMobileTextInputTarget? target))
        {
            return target.TryGetMobileTextInputBuffer(snapshot.FocusedStableKey, out text, out placeholder);
        }

        text = string.Empty;
        placeholder = null;
        return false;
    }

    /// <inheritdoc />
    public bool OnNativeOverlayEdit(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleNativeOverlayEdit(
            _host,
            componentId,
            stableKey,
            utf8,
            selectionStartUtf16,
            selectionLengthUtf16,
            out newRevision);
        if (!handled &&
            componentId != 0 &&
            stableKey != 0 &&
            TryGetMobileTextInputTarget(componentId, out IMobileTextInputTarget? target))
        {
            handled = target.HandleMobileTextInputEdit(
                stableKey,
                utf8,
                selectionStartUtf16,
                selectionLengthUtf16,
                out newRevision);
        }

        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnNativeOverlaySelectionChanged(
        uint componentId,
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        if (componentId == 0 || stableKey == 0)
        {
            return false;
        }

        bool handled = false;
        if (_host.TextInputStates.TryGetTextUtf8(componentId, stableKey, out ReadOnlySpan<byte> slotUtf8))
        {
            int startByte = MapUtf16ToUtf8Offset(slotUtf8, Math.Max(0, selectionStartUtf16));
            int endByte = MapUtf16ToUtf8Offset(slotUtf8, Math.Max(0, selectionStartUtf16) + Math.Max(0, selectionLengthUtf16));
            handled = _host.TextInputStates.SetSelection(
                new ComponentId(componentId),
                stableKey,
                startByte,
                endByte,
                _host);
        }
        else if (TryGetMobileTextInputTarget(componentId, out IMobileTextInputTarget? target))
        {
            handled = target.HandleMobileTextInputSelectionChanged(
                stableKey,
                selectionStartUtf16,
                selectionLengthUtf16);
        }

        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnNativeOverlayBlur(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleNativeOverlayBlur(_host, componentId, stableKey);
        if (handled &&
            componentId != 0 &&
            stableKey != 0 &&
            TryGetMobileTextInputTarget(componentId, out IMobileTextInputTarget? target))
        {
            target.OnMobileTextInputBlur(stableKey);
        }

        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnNativeOverlaySubmit(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleNativeOverlaySubmit(_host, componentId, stableKey);
        if (!handled &&
            componentId != 0 &&
            stableKey != 0 &&
            TryGetMobileTextInputTarget(componentId, out IMobileTextInputTarget? target))
        {
            handled = target.HandleMobileTextInputSubmit(stableKey);
        }

        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    private static int MapUtf16ToUtf8Offset(ReadOnlySpan<byte> utf8, int targetUtf16)
    {
        if (targetUtf16 <= 0 || utf8.IsEmpty)
        {
            return 0;
        }

        int bytePos = 0;
        int utf16Pos = 0;
        while (bytePos < utf8.Length && utf16Pos < targetUtf16)
        {
            System.Buffers.OperationStatus status = Rune.DecodeFromUtf8(utf8[bytePos..], out Rune rune, out int consumed);
            if (status != System.Buffers.OperationStatus.Done || consumed <= 0)
            {
                bytePos++;
                utf16Pos++;
                continue;
            }

            if (utf16Pos + rune.Utf16SequenceLength > targetUtf16)
            {
                break;
            }

            bytePos += consumed;
            utf16Pos += rune.Utf16SequenceLength;
        }

        return bytePos;
    }

    /// <summary>
    /// Resolves the laid-out <see cref="LayoutBox"/> and effective visible clip rectangle for
    /// (<paramref name="componentId"/>, <paramref name="stableKey"/>) using the two-pass
    /// <see cref="StyleFlags.OverlayPortal"/> paint-order occlusion model (0 B GC).
    /// </summary>
    private static bool TryResolveClippedNodeBounds(
        FrameArena arena,
        uint componentId,
        uint stableKey,
        out LayoutBox targetBox,
        out float outClipL,
        out float outClipT,
        out float outClipR,
        out float outClipB)
    {
        targetBox = default;
        outClipL = outClipT = outClipR = outClipB = 0f;

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int nodeCount = nodes.Length;
        if (nodeCount == 0 || arena.RootNodeIndex >= (uint)nodeCount)
        {
            return false;
        }

        const int MaxOverlays = 32;
        Span<uint> overlayRoots = stackalloc uint[MaxOverlays];
        Span<float> occludeRects = stackalloc float[MaxOverlays * 4];
        Span<byte> overlayOccludes = stackalloc byte[MaxOverlays];
        int overlayCount = 0;

        float vpW = arena.LogicalWidth;
        float vpH = arena.LogicalHeight;
        if (arena.HasOverlays)
        {
            CollectOverlayPortals(
                nodes,
                boxes,
                arena.ActiveVisualEffects,
                arena.RootNodeIndex,
                overlayRoots,
                occludeRects,
                overlayOccludes,
                ref overlayCount);
        }

        // Pass 1: base tree (occluded by any Pass-2 overlay with OverlayOccludesPointer).
        if (TryFindNodeInSubtree(
                nodes,
                boxes,
                arena.RootNodeIndex,
                componentId,
                stableKey,
                0f,
                0f,
                vpW,
                vpH,
                allowRootOverlay: false,
                occludeRects,
                overlayOccludes,
                overlayStartIndex: 0,
                overlayCount: overlayCount,
                out targetBox,
                out outClipL,
                out outClipT,
                out outClipR,
                out outClipB))
        {
            return true;
        }

        // Pass 2: each OverlayPortal k is occluded strictly by subsequent portals j > k.
        for (int k = 0; k < overlayCount; k++)
        {
            if (TryFindNodeInSubtree(
                    nodes,
                    boxes,
                    overlayRoots[k],
                    componentId,
                    stableKey,
                    0f,
                    0f,
                    vpW,
                    vpH,
                    allowRootOverlay: true,
                    occludeRects,
                    overlayOccludes,
                    overlayStartIndex: k + 1,
                    overlayCount: overlayCount,
                    out targetBox,
                    out outClipL,
                    out outClipT,
                    out outClipR,
                    out outClipB))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint rootIndex,
        Span<uint> overlayRoots,
        Span<float> occludeRects,
        Span<byte> overlayOccludes,
        ref int overlayCount)
    {
        CollectDirectOverlayPortals(
            nodes,
            boxes,
            visualEffects,
            rootIndex,
            followRootSiblings: true,
            overlayRoots,
            occludeRects,
            overlayOccludes,
            ref overlayCount);
        for (int i = 0; i < overlayCount; i++)
        {
            uint firstChild = nodes[(int)overlayRoots[i]].FirstChildIndex;
            if (firstChild != ElementNode.NoneIndex)
            {
                CollectDirectOverlayPortals(
                    nodes,
                    boxes,
                    visualEffects,
                    firstChild,
                    followRootSiblings: true,
                    overlayRoots,
                    occludeRects,
                    overlayOccludes,
                    ref overlayCount);
            }
        }
    }

    private static void CollectDirectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> visualEffects,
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

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                if (overlayCount < overlayRoots.Length)
                {
                    ref readonly LayoutBox b = ref boxes[(int)idx];
                    float left = b.X;
                    float top = b.Y;
                    float right = b.X + b.Width;
                    float bottom = b.Y + b.Height;
                    bool visible = b.Width > 0f && b.Height > 0f;

                    uint fxIdx = node.Style.VisualEffectIndex;
                    if (visible && fxIdx > 0 && fxIdx <= (uint)visualEffects.Length)
                    {
                        ref readonly VisualEffect fx = ref visualEffects[(int)(fxIdx - 1)];
                        if (fx.Opacity <= 0.001f || MathF.Abs(fx.ScaleX) <= 0.001f || MathF.Abs(fx.ScaleY) <= 0.001f)
                        {
                            visible = false;
                        }
                        else
                        {
                            float pivotX = b.X + (b.Width * fx.OriginX);
                            float pivotY = b.Y + (b.Height * fx.OriginY);
                            float sx = MathF.Abs(fx.ScaleX);
                            float sy = MathF.Abs(fx.ScaleY);
                            float halfW = (b.Width * sx) * 0.5f;
                            float halfH = (b.Height * sy) * 0.5f;
                            float cx = pivotX + (((b.X + (b.Width * 0.5f)) - pivotX) * sx) + fx.TranslateX;
                            float cy = pivotY + (((b.Y + (b.Height * 0.5f)) - pivotY) * sy) + fx.TranslateY;
                            left = cx - halfW;
                            top = cy - halfH;
                            right = cx + halfW;
                            bottom = cy + halfH;
                        }
                    }

                    overlayRoots[overlayCount] = idx;
                    overlayOccludes[overlayCount] = (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0 && visible
                        ? (byte)1
                        : (byte)0;
                    int r = overlayCount * 4;
                    occludeRects[r] = left;
                    occludeRects[r + 1] = top;
                    occludeRects[r + 2] = right;
                    occludeRects[r + 3] = bottom;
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

    private static bool TryFindNodeInSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        uint startIndex,
        uint targetCompId,
        uint targetKey,
        float initClipL,
        float initClipT,
        float initClipR,
        float initClipB,
        bool allowRootOverlay,
        ReadOnlySpan<float> occludeRects,
        ReadOnlySpan<byte> overlayOccludes,
        int overlayStartIndex,
        int overlayCount,
        out LayoutBox foundBox,
        out float foundClipL,
        out float foundClipT,
        out float foundClipR,
        out float foundClipB)
    {
        foundBox = default;
        foundClipL = foundClipT = foundClipR = foundClipB = 0f;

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

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(allowRootOverlay && idx == startIndex))
            {
                continue;
            }

            if (node.ComponentId == targetCompId && node.StableKey == targetKey)
            {
                ref readonly LayoutBox b = ref boxes[(int)idx];
                float visL = MathF.Max(b.X, cL);
                float visT = MathF.Max(b.Y, cT);
                float visR = MathF.Min(b.X + b.Width, cR);
                float visB = MathF.Min(b.Y + b.Height, cB);
                if (visR - visL <= 1f || visB - visT <= 1f)
                {
                    return false;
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
                        return false;
                    }
                }

                foundBox = b;
                foundClipL = cL;
                foundClipT = cT;
                foundClipR = cR;
                foundClipB = cB;
                return true;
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

        return false;
    }
}
