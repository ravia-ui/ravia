namespace Ravia.Web;

/// <summary>
/// Translates native <see cref="FrameArena"/> <see cref="ElementNode"/> subtrees emitted by non-web-compiled
/// <see cref="RaviaComponent"/> assemblies (such as <c>Ravia.Controls</c>, <c>NavHost</c>, or <c>ErrorBoundary</c>)
/// into semantic <see cref="WebNode"/>s inside <see cref="WebTreeBuilder"/> with WAI-ARIA v2 semantics,
/// <see cref="RichTextSpan"/> projection, <see cref="FocusScope"/> projection, and merged <c>--ravia-*</c>
/// inline CSS styles (<c>0 B</c> steady-state GC on <c>RenderWeb</c> and <c>&lt;TextInput&gt;</c> paths).
/// </summary>
public static class WebFrameArenaTranslator
{
    private const uint RichTextSpanKeySalt = 0x52545350u;

    /// <summary>
    /// Translates the contiguous node slice <c>[nodeStart, nodeEnd)</c> from <paramref name="arena"/>
    /// into <paramref name="builder"/>.
    /// </summary>
    public static void TranslateRange(
        FrameArena arena,
        uint nodeStart,
        uint nodeEnd,
        scoped ref WebTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (nodeStart >= nodeEnd || nodeStart >= arena.NodeCount)
        {
            return;
        }

        uint clampedEnd = Math.Min(nodeEnd, arena.NodeCount);
        builder.Host.MarkFrameRenderedTier3Nodes();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;

        uint cursor = nodeStart;
        bool seenAbsoluteRoot = false;
        int guard = 0;
        while (cursor != ElementNode.NoneIndex && cursor >= nodeStart && cursor < clampedEnd && guard++ < FrameArena.MaxNodes)
        {
            TranslateSubtree(arena, nodes, utf8, cursor, nodeStart, clampedEnd, ref builder, depth: 0, seenAbsoluteRoot);
            if (nodes[(int)cursor].Style.Position == PositionMode.Absolute &&
                (nodes[(int)cursor].Style.Flags & StyleFlags.DisplayNone) == 0)
            {
                seenAbsoluteRoot = true;
            }

            cursor = nodes[(int)cursor].NextSiblingIndex;
        }
    }

    private static void TranslateSubtree(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<byte> utf8,
        uint nodeIndex,
        uint rangeStart,
        uint rangeEnd,
        scoped ref WebTreeBuilder builder,
        int depth,
        bool hasPrecedingAbsoluteSibling = false)
    {
        if (depth > 128 || nodeIndex >= rangeEnd || nodeIndex < rangeStart)
        {
            return;
        }

        ref readonly ElementNode el = ref nodes[(int)nodeIndex];
        if ((el.Style.Flags & StyleFlags.DisplayNone) != 0)
        {
            return;
        }

        AccessibilityMetadataTable a11y = builder.ComponentHost.AccessibilityMetadata;
        bool isTextInputRole = (el.Style.Flags & StyleFlags.RoleTextInput) != 0;

        if (isTextInputRole)
        {
            TranslateTextInputNode(arena, nodeIndex, in el, a11y, ref builder, hasPrecedingAbsoluteSibling);
            return;
        }

        if (el.Kind == ElementKind.Text)
        {
            ReadOnlySpan<byte> textBytes = SliceUtf8(utf8, el.TextUtf8Offset, el.TextUtf8Length);
            int beforeCount = builder.Tree.NodeCount;
            builder.Text(
                el.ComponentId,
                el.StableKey,
                ReadOnlySpan<byte>.Empty,
                textBytes,
                el.EventSlotId,
                el.InteractionFlags);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        if (el.Kind == ElementKind.RichText)
        {
            TranslateRichTextNode(arena, utf8, nodeIndex, in el, a11y, ref builder, hasPrecedingAbsoluteSibling);
            return;
        }

        if (el.Kind == ElementKind.Icon)
        {
            int beforeCount = builder.Tree.NodeCount;
            builder.Icon(el.ComponentId, el.StableKey, "ravia-icon"u8, el.IconId, el.EventSlotId);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        if (el.Kind == ElementKind.Image)
        {
            int beforeCount = builder.Tree.NodeCount;
            builder.Image(el.ComponentId, el.StableKey, ReadOnlySpan<byte>.Empty, source: null, alt: null, el.EventSlotId);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        if (el.Kind == ElementKind.Video)
        {
            int beforeCount = builder.Tree.NodeCount;
            builder.VideoSurface(el.ComponentId, el.StableKey, "ravia-video"u8, source: null, showControls: true, eventSlotId: el.EventSlotId);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        if (el.Kind == ElementKind.GpuViewport)
        {
            int beforeCount = builder.Tree.NodeCount;
            builder.GpuViewport(el.ComponentId, el.StableKey, "ravia-gpu-viewport"u8, viewportId: null, el.EventSlotId);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        if (el.Kind == ElementKind.NativeHost)
        {
            int beforeCount = builder.Tree.NodeCount;
            builder.NativeHost(el.ComponentId, el.StableKey, "ravia-native-host"u8, viewKind: null, el.EventSlotId);
            if (builder.Tree.NodeCount > beforeCount)
            {
                AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, beforeCount, a11y, ref builder, hasPrecedingAbsoluteSibling);
            }

            return;
        }

        bool isOverlay = (el.Style.Flags & StyleFlags.OverlayPortal) != 0;
        int webNodeIdx;
        byte overlayCloseKind = 0; // 0 = container, 1 = popover, 2 = dialog, 3 = bottomsheet

        if (isOverlay)
        {
            bool hasV2 = a11y.TryGetV2MetadataForNode(
                nodeIndex,
                out AccessibilityStates ovStates,
                out byte ovHeadingLevel,
                out bool ovHasTableInfo,
                out AccessibilityTableCellInfo ovTableInfo);
            string? ovLabel = null;
            bool hasRole = false;
            AccessibilityRole ovRole = default;
            ReadOnlySpan<byte> ovValueUtf8 = ReadOnlySpan<byte>.Empty;
            if (a11y.Count > 0)
            {
                _ = a11y.TryGetRawMetadataForNode(nodeIndex, out ovLabel, out hasRole, out ovRole, out ovValueUtf8);
            }

            bool dismissOutside = (el.Style.Flags & StyleFlags.OverlayDismissOnOutsideClick) != 0;
            bool trapFocus = (el.Style.Flags & StyleFlags.OverlayFocusTrap) != 0;
            bool isModal = (ovStates & AccessibilityStates.Modal) != 0 || trapFocus;

            if (el.Style.OverlayPlacement == OverlayPlacement.ViewportBottom)
            {
                webNodeIdx = builder.OpenBottomSheet(
                    el.ComponentId,
                    el.StableKey,
                    "ravia-bottom-sheet"u8,
                    isOpen: true,
                    isModal: isModal,
                    closeOnOutsideClick: dismissOutside,
                    trapFocus: trapFocus,
                    eventSlotId: el.EventSlotId);
                overlayCloseKind = 3;
            }
            else if (el.Style.OverlayPlacement == OverlayPlacement.ViewportCenter ||
                     (hasRole && ovRole == AccessibilityRole.Dialog) ||
                     (ovStates & AccessibilityStates.Modal) != 0)
            {
                webNodeIdx = builder.OpenDialog(
                    el.ComponentId,
                    el.StableKey,
                    "ravia-dialog"u8,
                    isOpen: true,
                    isModal: isModal,
                    closeOnOutsideClick: dismissOutside,
                    trapFocus: trapFocus,
                    eventSlotId: el.EventSlotId);
                overlayCloseKind = 2;
            }
            else
            {
                webNodeIdx = builder.OpenOverlay(
                    WebNodeKind.Popover,
                    el.ComponentId,
                    el.StableKey,
                    "ravia-popover"u8,
                    el.Style.OverlayPlacement,
                    el.Style.OverlayOffsetPx,
                    isOpen: true,
                    isTooltip: false,
                    eventSlotId: el.EventSlotId,
                    closeOnOutsideClick: dismissOutside,
                    trapFocus: trapFocus);
                overlayCloseKind = 1;
            }

            ApplyTranslatedMetadataAndStyle(
                arena,
                nodeIndex,
                in el,
                webNodeIdx,
                a11y,
                hasV2,
                ovStates,
                ovHeadingLevel,
                ovHasTableInfo,
                in ovTableInfo,
                ovLabel,
                hasRole,
                ovRole,
                ovValueUtf8,
                ref builder);
        }
        else
        {
            WebNodeKind kind = ResolveContainerKind(in el);
            ReadOnlySpan<byte> cls = kind switch
            {
                WebNodeKind.Row => "ravia-row"u8,
                WebNodeKind.Col => "ravia-col"u8,
                WebNodeKind.Button => "ravia-btn"u8,
                WebNodeKind.ScrollView => "ravia-scroll"u8,
                WebNodeKind.Canvas => "ravia-canvas"u8,
                _ => ReadOnlySpan<byte>.Empty,
            };
            webNodeIdx = builder.OpenElement(kind, el.ComponentId, el.StableKey, cls, el.EventSlotId, el.InteractionFlags);
            AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, webNodeIdx, a11y, ref builder, hasPrecedingAbsoluteSibling);
            if (kind == WebNodeKind.Canvas)
            {
                builder.AttachCanvasCommandsFromArena(webNodeIdx, arena, nodeIndex);
            }
        }

        uint child = el.FirstChildIndex;
        bool seenAbsoluteChild = false;
        int childGuard = 0;
        while (child != ElementNode.NoneIndex && child >= rangeStart && child < rangeEnd && childGuard++ < FrameArena.MaxNodes)
        {
            TranslateSubtree(arena, nodes, utf8, child, rangeStart, rangeEnd, ref builder, depth + 1, seenAbsoluteChild);
            if (nodes[(int)child].Style.Position == PositionMode.Absolute &&
                (nodes[(int)child].Style.Flags & StyleFlags.DisplayNone) == 0)
            {
                seenAbsoluteChild = true;
            }

            child = nodes[(int)child].NextSiblingIndex;
        }

        switch (overlayCloseKind)
        {
            case 1: builder.CloseOverlay(); break;
            case 2: builder.CloseDialog(); break;
            case 3: builder.CloseBottomSheet(); break;
            default: builder.CloseElement(); break;
        }
    }

    private static void TranslateTextInputNode(
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        AccessibilityMetadataTable a11y,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        // Zero-GC direct UTF-8 read from TextInputStateTable (never calls TryGetFullMetadataForNode string decode).
        TextInputStateTable textInputs = builder.ComponentHost.TextInputStates;
        _ = textInputs.TryGetInputMetadata(el.ComponentId, el.StableKey, out TextInputMetadataSnapshot meta);
        _ = textInputs.TryGetTextUtf8(el.ComponentId, el.StableKey, out ReadOnlySpan<byte> textUtf8);

        WebNodeFlags nodeFlags = WebNodeFlags.None;
        if (meta.IsPassword) nodeFlags |= WebNodeFlags.IsPassword;
        if (meta.IsReadOnly) nodeFlags |= WebNodeFlags.IsReadOnly;

        _ = a11y.TryGetTestIdForNode(nodeIndex, out string? testId);
        string? inputLabel = null;
        if (a11y.Count > 0)
        {
            _ = a11y.TryGetRawMetadataForNode(nodeIndex, out inputLabel, out _, out _, out _);
        }

        var node = new WebNode
        {
            Kind = meta.IsMultiline ? WebNodeKind.TextArea : WebNodeKind.TextInput,
            InteractionFlags = el.InteractionFlags,
            NodeFlags = nodeFlags,
            EventSlotId = el.EventSlotId,
            ComponentId = el.ComponentId,
            StableKey = el.StableKey,
            ClassUtf8 = builder.Tree.AppendUtf8(meta.IsMultiline ? "ravia-textarea"u8 : "ravia-input"u8),
            PrimaryPayloadUtf8 = builder.Tree.AppendUtf8(textUtf8),
            AriaLabelUtf8 = builder.Tree.AppendString(inputLabel),
            TestIdUtf8 = builder.Tree.AppendString(testId),
        };
        int webIdx = builder.Tree.AddNode(in node);
        AttachV2FocusAndStyle(arena, nodeIndex, in el, webIdx, a11y, ref builder, hasPrecedingAbsoluteSibling);
    }

    private static void TranslateRichTextNode(
        FrameArena arena,
        ReadOnlySpan<byte> utf8,
        uint nodeIndex,
        in ElementNode el,
        AccessibilityMetadataTable a11y,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        int webIdx = builder.OpenRichText(
            el.ComponentId,
            el.StableKey,
            "ravia-richtext"u8,
            selectable: true,
            eventSlotId: el.EventSlotId,
            flags: el.InteractionFlags);
        AttachTranslatedMetadataAndStyle(arena, nodeIndex, in el, webIdx, a11y, ref builder, hasPrecedingAbsoluteSibling);

        ReadOnlySpan<byte> fullText = SliceUtf8(utf8, el.TextUtf8Offset, el.TextUtf8Length);
        if (arena.TryGetNodeExt(nodeIndex, out NodeExt ext))
        {
            ReadOnlySpan<RichTextSpan> spans = arena.GetRichTextSpans(in ext);
            if (spans.Length > 0)
            {
                for (int i = 0; i < spans.Length; i++)
                {
                    ref readonly RichTextSpan sp = ref spans[i];
                    ReadOnlySpan<byte> seg = SliceUtf8(fullText, sp.ByteStart, sp.ByteLength);
                    bool isLink = sp.LinkId != 0;
                    int pos = 0;
                    int chunkIdx = 0;
                    while (pos <= seg.Length)
                    {
                        int nl = pos < seg.Length ? seg.Slice(pos).IndexOf((byte)'\n') : -1;
                        int end = nl >= 0 ? pos + nl : seg.Length;
                        if (end > pos)
                        {
                            uint spanKey = RaviaKeys.Combine(
                                el.StableKey,
                                RaviaKeys.Combine((uint)(i + 1) ^ RichTextSpanKeySalt, (uint)(chunkIdx + 1)));
                            int spNodeIdx = builder.RichTextSpan(
                                el.ComponentId,
                                spanKey,
                                isLink ? "ravia-richtext-link"u8 : ReadOnlySpan<byte>.Empty,
                                seg.Slice(pos, end - pos),
                                eventSlotId: sp.LinkId,
                                isInteractiveLink: isLink);
                            WebUtf8Slice spStyle = WebFrameArenaStyleEmitter.EmitRichTextSpanStyle(builder.Tree, in sp, arena);
                            if (spStyle.HasValue)
                            {
                                builder.AppendNodeInlineStyle(spNodeIdx, spStyle);
                            }

                            chunkIdx++;
                        }

                        if (nl < 0)
                        {
                            break;
                        }

                        uint brKey = RaviaKeys.Combine(
                            el.StableKey,
                            RaviaKeys.Combine((uint)(i + 1) ^ RichTextSpanKeySalt, (uint)((chunkIdx + 1) | 0x8000u)));
                        builder.LineBreak(el.ComponentId, brKey);
                        chunkIdx++;
                        pos = end + 1;
                    }
                }

                builder.CloseRichText();
                return;
            }
        }

        if (!fullText.IsEmpty)
        {
            builder.TextSpan(el.ComponentId, RaviaKeys.Combine(el.StableKey, RichTextSpanKeySalt), fullText);
        }

        builder.CloseRichText();
    }

    private static void AttachTranslatedMetadataAndStyle(
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        int webNodeIdx,
        AccessibilityMetadataTable a11y,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        bool hasRoleOverride = false;
        AccessibilityRole roleOverride = default;
        string? label = null;
        ReadOnlySpan<byte> valueUtf8 = ReadOnlySpan<byte>.Empty;
        if (a11y.Count > 0)
        {
            _ = a11y.TryGetRawMetadataForNode(nodeIndex, out label, out hasRoleOverride, out roleOverride, out valueUtf8);
        }

        bool hasV2 = a11y.TryGetV2MetadataForNode(
            nodeIndex,
            out AccessibilityStates v2States,
            out byte headingLevel,
            out bool hasTableInfo,
            out AccessibilityTableCellInfo tableInfo);

        ApplyTranslatedMetadataAndStyle(
            arena,
            nodeIndex,
            in el,
            webNodeIdx,
            a11y,
            hasV2,
            v2States,
            headingLevel,
            hasTableInfo,
            in tableInfo,
            label,
            hasRoleOverride,
            roleOverride,
            valueUtf8,
            ref builder,
            hasPrecedingAbsoluteSibling);
    }

    private static void ApplyTranslatedMetadataAndStyle(
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        int webNodeIdx,
        AccessibilityMetadataTable a11y,
        bool hasV2,
        AccessibilityStates v2States,
        byte headingLevel,
        bool hasTableInfo,
        in AccessibilityTableCellInfo tableInfo,
        string? label,
        bool hasRoleOverride,
        AccessibilityRole roleOverride,
        ReadOnlySpan<byte> valueUtf8,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        if (a11y.TryGetTestIdForNode(nodeIndex, out string? testId) && !string.IsNullOrEmpty(testId))
        {
            builder.Tree.GetNodeRef(webNodeIdx).TestIdUtf8 = builder.Tree.AppendString(testId);
        }

        if (!string.IsNullOrEmpty(label))
        {
            builder.Tree.GetNodeRef(webNodeIdx).AriaLabelUtf8 = builder.Tree.AppendString(label);
        }

        if (hasRoleOverride || hasV2 || !valueUtf8.IsEmpty)
        {
            ref WebNode target = ref builder.Tree.GetNodeRef(webNodeIdx);
            if (hasRoleOverride)
            {
                target.HasSemanticRole = true;
                target.SemanticRole = roleOverride;
            }

            if (hasV2)
            {
                target.SemanticStates |= v2States;
                if (headingLevel > 0) target.HeadingLevel = headingLevel;
                if (hasTableInfo)
                {
                    target.HasTableInfo = true;
                    target.TableInfo = tableInfo;
                }
            }

            if (!valueUtf8.IsEmpty)
            {
                target.AriaValueUtf8 = builder.Tree.AppendUtf8(valueUtf8);
            }
        }

        AttachFocusScopeAndStyle(arena, nodeIndex, in el, webNodeIdx, a11y, ref builder, hasPrecedingAbsoluteSibling);
    }

    private static void AttachV2FocusAndStyle(
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        int webNodeIdx,
        AccessibilityMetadataTable a11y,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        if (a11y.TryGetV2MetadataForNode(nodeIndex, out AccessibilityStates v2States, out byte headingLevel, out bool hasTableInfo, out AccessibilityTableCellInfo tableInfo))
        {
            ref WebNode target = ref builder.Tree.GetNodeRef(webNodeIdx);
            target.SemanticStates |= v2States;
            if (headingLevel > 0) target.HeadingLevel = headingLevel;
            if (hasTableInfo)
            {
                target.HasTableInfo = true;
                target.TableInfo = tableInfo;
            }
        }

        AttachFocusScopeAndStyle(arena, nodeIndex, in el, webNodeIdx, a11y, ref builder, hasPrecedingAbsoluteSibling);
    }

    private static void AttachFocusScopeAndStyle(
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        int webNodeIdx,
        AccessibilityMetadataTable a11y,
        scoped ref WebTreeBuilder builder,
        bool hasPrecedingAbsoluteSibling = false)
    {
        if (a11y.TryGetFocusScopeForNode(nodeIndex, out FocusScopeMode focusMode))
        {
            ref WebNode target = ref builder.Tree.GetNodeRef(webNodeIdx);
            if ((focusMode & FocusScopeMode.Trap) != 0)
            {
                target.NodeFlags |= WebNodeFlags.OverlayTrapFocus;
            }

            if (!target.HasTabIndex && el.InteractionFlags == InteractionFlags.None)
            {
                target.HasTabIndex = true;
                target.TabIndex = -1;
            }
        }

        if ((el.InteractionFlags & InteractionFlags.Focusable) != 0)
        {
            ref WebNode focusTarget = ref builder.Tree.GetNodeRef(webNodeIdx);
            if (!focusTarget.HasTabIndex &&
                focusTarget.Kind is not (WebNodeKind.Button or WebNodeKind.TextInput or WebNodeKind.TextArea or WebNodeKind.Anchor))
            {
                focusTarget.HasTabIndex = true;
                focusTarget.TabIndex = 0;
            }
        }

        if (el.EventSlotId != 0)
        {
            WebEventMask evMask = WebEventMask.None;
            if ((el.InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                evMask |= WebEventMask.Click | WebEventMask.PointerDown | WebEventMask.PointerUp | WebEventMask.PointerCancel;
            }

            if ((el.InteractionFlags & InteractionFlags.PointerCapture) != 0)
            {
                evMask |= WebEventMask.PointerDown | WebEventMask.PointerUp | WebEventMask.PointerCancel;
            }

            if ((el.InteractionFlags & InteractionFlags.PointerMove) != 0)
            {
                evMask |= WebEventMask.PointerMove | WebEventMask.PointerDown | WebEventMask.PointerUp | WebEventMask.PointerCancel;
            }

            if ((el.InteractionFlags & InteractionFlags.Focusable) != 0)
            {
                evMask |= WebEventMask.Focus | WebEventMask.Blur;
            }

            if ((el.InteractionFlags & InteractionFlags.KeyInput) != 0)
            {
                evMask |= WebEventMask.KeyDown | WebEventMask.KeyUp;
            }

            if (builder.ComponentHost.HasLayoutSettleWaiterForNode(nodeIndex))
            {
                evMask |= WebEventMask.LayoutMeasure;
            }

            if (evMask != WebEventMask.None)
            {
                builder.SetNodeEventMask(webNodeIdx, evMask);
            }
        }
        else
        {
            WebEventMask evMask = WebEventMask.None;
            if ((el.InteractionFlags & InteractionFlags.PointerMove) != 0)
            {
                evMask |= WebEventMask.PointerMove;
            }

            if (builder.ComponentHost.HasLayoutSettleWaiterForNode(nodeIndex))
            {
                evMask |= WebEventMask.LayoutMeasure;
            }

            if (evMask != WebEventMask.None)
            {
                builder.SetNodeEventMask(webNodeIdx, evMask);
            }
        }

        AccessibilityPreferences effectivePrefs = MergeAccessibilityPreferences(in arena.AccessibilityPreferences, builder.Host.AccessibilityPreferences);
        WebUtf8Slice styleSlice = WebFrameArenaStyleEmitter.EmitInlineStyle(builder.Tree, arena, nodeIndex, in el, in effectivePrefs, hasPrecedingAbsoluteSibling);
        if (styleSlice.HasValue)
        {
            builder.AppendNodeInlineStyle(webNodeIdx, styleSlice);
        }

        if (arena.TryGetNodeLayoutExt(nodeIndex, out NodeLayoutExt layoutExt) &&
            layoutExt.TextDirection is TextDirection.Ltr or TextDirection.Rtl)
        {
            builder.SetTranslatedNodeDirection(webNodeIdx, layoutExt.TextDirection);
        }
    }

    private static AccessibilityPreferences MergeAccessibilityPreferences(
        in AccessibilityPreferences arenaPrefs,
        in AccessibilityPreferences hostPrefs) =>
        new(
            prefersReducedMotion: arenaPrefs.PrefersReducedMotion || hostPrefs.PrefersReducedMotion,
            prefersReducedTransparency: arenaPrefs.PrefersReducedTransparency || hostPrefs.PrefersReducedTransparency,
            prefersHighContrast: arenaPrefs.PrefersHighContrast || hostPrefs.PrefersHighContrast,
            invertColors: arenaPrefs.InvertColors || hostPrefs.InvertColors,
            systemColorScheme: hostPrefs.SystemColorScheme,
            osTextScale: MathF.Max(arenaPrefs.OsTextScale, hostPrefs.OsTextScale),
            lowPowerMode: arenaPrefs.LowPowerMode || hostPrefs.LowPowerMode);

    private static WebNodeKind ResolveContainerKind(in ElementNode el)
    {
        if (el.Kind == ElementKind.Canvas) return WebNodeKind.Canvas;
        if (el.Kind == ElementKind.RichText) return WebNodeKind.RichText;
        if ((el.Style.Flags & StyleFlags.RoleButton) != 0) return WebNodeKind.Button;
        if ((el.Style.Flags & StyleFlags.RoleScrollArea) != 0) return WebNodeKind.ScrollView;
        return el.Style.Direction is FlexDirection.Column or FlexDirection.ColumnReverse
            ? WebNodeKind.Col
            : WebNodeKind.Row;
    }

    private static ReadOnlySpan<byte> SliceUtf8(ReadOnlySpan<byte> slab, uint offset, uint length)
    {
        if (length == 0 || offset > (uint)slab.Length || length > (uint)(slab.Length - (int)offset))
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return slab.Slice((int)offset, (int)length);
    }
}
