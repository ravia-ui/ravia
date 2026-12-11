using Ravia.Bridge;

namespace Ravia.RichText;

public sealed partial class RichTextEditor
{
    private static readonly ColorToken SelectionHighlightColor = ColorToken.FromRgba(59, 130, 246, 102);

    private static readonly Style DefaultRootStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        BorderWidth = 1f,
        BorderRadius = Corners.All(8f),
        Overflow = OverflowMode.Clip,
    };

    private static readonly Style FocusedRootStyle = DefaultRootStyle with
    {
        BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
    };

    private static readonly Style ToolbarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        FlexWrap = FlexWrap.Wrap,
        AlignItems = AlignItems.Center,
        GapColumn = 4f,
        GapRow = 4f,
        Padding = Edges.Symmetric(6f, 8f),
        Width = Dimension.Percent(100f),
        FlexShrink = 0f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static readonly Style ToolbarDividerStyle = Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Px(1f),
        FlexShrink = 0f,
        Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
    };

    private static readonly Style ToolbarSeparatorStyle = Ravia.Style.Default with
    {
        Width = Dimension.Px(1f),
        Height = Dimension.Px(18f),
        Margin = Edges.Symmetric(0f, 3f),
        Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        FlexShrink = 0f,
    };

    private static readonly Style ToolbarButtonStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        JustifyContent = JustifyContent.Center,
        AlignItems = AlignItems.Center,
        Padding = Edges.Symmetric(4f, 8f),
        BorderRadius = Corners.All(4f),
        Background = ColorToken.Transparent,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        FontSize = 13f,
        FontWeight = 600,
    };

    private static readonly Style ToolbarButtonActiveStyle = ToolbarButtonStyle with
    {
        Background = ColorToken.FromTheme(ThemeColorId.AccentMuted),
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Style ToolbarButtonDisabledStyle = ToolbarButtonStyle with
    {
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static readonly Style LinkBarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        FlexWrap = FlexWrap.Wrap,
        AlignItems = AlignItems.Center,
        GapColumn = 6f,
        GapRow = 6f,
        Padding = Edges.Symmetric(6f, 10f),
        Width = Dimension.Percent(100f),
        FlexShrink = 0f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static readonly Style LinkInputStyle = Ravia.Style.Default with
    {
        FlexGrow = 1f,
        MinWidth = Dimension.Px(200f),
        MinHeight = Dimension.Px(32f),
        Padding = Edges.Symmetric(4f, 8f),
        BorderRadius = Corners.All(4f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        FontSize = 13f,
        LineHeight = 18f,
    };

    private static readonly Style LinkActionButtonStyle = ToolbarButtonStyle with
    {
        Padding = Edges.Symmetric(5f, 10f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        BorderWidth = 1f,
        FontSize = 12f,
    };

    private static readonly Style LinkApplyButtonStyle = LinkActionButtonStyle with
    {
        Background = ColorToken.FromTheme(ThemeColorId.AccentMuted),
        BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Style BodyStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        GapRow = 6f,
        Padding = Edges.All(12f),
        Width = Dimension.Percent(100f),
        FlexGrow = 1f,
    };

    private static readonly Style BodyScrollStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        FlexGrow = 1f,
        FlexShrink = 1f,
        MinHeight = Dimension.Px(0f),
        Overflow = OverflowMode.Scroll,
    };

    private static readonly Style ScrollableBodyStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        GapRow = 6f,
        Padding = Edges.All(12f),
        Width = Dimension.Percent(100f),
        MinHeight = Dimension.Percent(100f),
        FlexShrink = 0f,
    };

    private static readonly Style AutoHeightScrollableBodyStyle = ScrollableBodyStyle with
    {
        MinHeight = Dimension.Auto,
    };

    private static readonly Style BlockRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.FlexStart,
        Width = Dimension.Percent(100f),
        GapColumn = 8f,
    };

    private static readonly Style BlockTextWrapperStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        FlexGrow = 1f,
        MinWidth = Dimension.Px(0f),
    };

    private static readonly Style BlockQuoteStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Padding = new Edges(4f, 8f, 4f, 10f),
        BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
        BorderWidth = 2f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        BorderRadius = Corners.All(4f),
    };

    private static readonly Style PrefixLabelStyle = Ravia.Style.Default with
    {
        FontSize = 14f,
        LineHeight = 20f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        FlexShrink = 0f,
    };

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId id)
    {
        if (_registeredMobileRegistry is null &&
            b.TryReadCascadingValue(null, out IMobileTextInputRegistry? imeRegistry) &&
            imeRegistry is not null)
        {
            _registeredMobileRegistry = imeRegistry;
            _registeredComponentId = id.Value;
            imeRegistry.RegisterMobileTextInputTarget(id.Value, this);
        }
        else if (_registeredMobileRegistry is not null && _registeredComponentId != id.Value)
        {
            _registeredMobileRegistry.UnregisterMobileTextInputTarget(_registeredComponentId, this);
            _registeredComponentId = id.Value;
            _registeredMobileRegistry.RegisterMobileTextInputTarget(id.Value, this);
        }

        EnsureObservedDocument();
        UpdatePlaceholderCache();

        RichDocument doc = EffectiveDocument;
        _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
        if (_blockBoxes.Length < doc.BlockCount)
        {
            Array.Resize(ref _blockBoxes, Math.Max(doc.BlockCount, 8));
        }

        if (_blockNodeIndices.Length < doc.BlockCount)
        {
            int oldLen = _blockNodeIndices.Length;
            Array.Resize(ref _blockNodeIndices, Math.Max(doc.BlockCount, 8));
            Array.Fill(_blockNodeIndices, ElementNode.NoneIndex, oldLen, _blockNodeIndices.Length - oldLen);
        }

        bool hostSurfaceFocused = !ReadOnly && b.IsFocused(id.Value, EditorSurfaceKey);
        if (hostSurfaceFocused)
        {
            _editorFocused = true;
        }

        bool isEditorFocused = !ReadOnly && (_editorFocused || hostSurfaceFocused);

        Style rootStyle = isEditorFocused ? FocusedRootStyle : DefaultRootStyle;
        Style.ApplyTo(ref rootStyle);
        bool usesInternalScroll =
            rootStyle.Height.Unit != DimensionUnit.Auto ||
            rootStyle.MaxHeight.Unit != DimensionUnit.Auto ||
            rootStyle.FlexGrow > 0f;
        bool isAutoHeightWithMax = usesInternalScroll &&
            rootStyle.Height.Unit == DimensionUnit.Auto &&
            rootStyle.FlexGrow <= 0f;
        _usesInternalScroll = usesInternalScroll;
        bool docVersionChanged = doc.Version != _lastRenderedDocVersion;
        _lastRenderedDocVersion = doc.Version;
        if (usesInternalScroll)
        {
            float kbBottom = isEditorFocused ? b.SafeAreaInsets.KeyboardBottom : 0f;
            float computedOcclusion = 0f;
            if (kbBottom > 0.5f &&
                _scrollNodeHint != ElementNode.NoneIndex &&
                b.TryGetPreviousLayoutBox(_scrollNodeHint, out LayoutBox prevScrollBox) &&
                prevScrollBox.Height > 1f &&
                b.ViewportHeight > 1f)
            {
                float visibleBottomLimit = b.ViewportHeight - kbBottom;
                if (visibleBottomLimit > 0f)
                {
                    if (isAutoHeightWithMax)
                    {
                        if (_bodyNodeHint != ElementNode.NoneIndex &&
                            b.TryGetPreviousLayoutBox(_bodyNodeHint, out LayoutBox prevBodyBox) &&
                            prevBodyBox.Height > 1f)
                        {
                            float spacerExtra = _lastEmittedKeyboardSpacer > 0.5f
                                ? (_lastEmittedKeyboardSpacer + (doc.BlockCount > 0 ? AutoHeightScrollableBodyStyle.GapRow : 0f))
                                : 0f;
                            float unspacedBodyH = MathF.Max(0f, prevBodyBox.Height - spacerExtra);
                            // Only emit an internal keyboard spacer once unspaced content has reached MaxHeight and
                            // overflows ScrollView (where prevScrollBox.Y and prevScrollBox.Height are invariant);
                            // otherwise an internal spacer only inflates empty box height and can oscillate Y in justify-end layouts.
                            if (unspacedBodyH > prevScrollBox.Height + 0.5f)
                            {
                                float unexpandedBottom = prevScrollBox.Y + prevScrollBox.Height;
                                computedOcclusion = MathF.Min(kbBottom, MathF.Max(0f, unexpandedBottom - visibleBottomLimit));
                            }
                        }
                    }
                    else
                    {
                        float unexpandedBottom = prevScrollBox.Y + prevScrollBox.Height;
                        computedOcclusion = MathF.Min(kbBottom, MathF.Max(0f, unexpandedBottom - visibleBottomLimit));
                    }
                }
            }

            bool kbChanged = MathF.Abs(kbBottom - _lastObservedKeyboardBottom) > 0.5f ||
                MathF.Abs(computedOcclusion - _keyboardOccludedBottom) > 0.5f;
            _lastObservedKeyboardBottom = kbBottom;
            _keyboardOccludedBottom = computedOcclusion;
            if ((kbChanged && isEditorFocused && kbBottom > 0.5f) ||
                (docVersionChanged && isAutoHeightWithMax && _lastEmittedKeyboardSpacer > 0.5f))
            {
                _pendingScrollCaretFrames = Math.Max(_pendingScrollCaretFrames, (byte)2);
            }

            if (_pendingScrollCaretFrames > 0)
            {
                EnsureCaretVisibleInScrollView(doc, in b);
                _pendingScrollCaretFrames--;
                if (_pendingScrollCaretFrames > 0)
                {
                    StateHasChanged();
                }
            }
        }
        else
        {
            _keyboardOccludedBottom = 0f;
            _lastObservedKeyboardBottom = 0f;
            _lastEmittedKeyboardSpacer = 0f;
            _pendingScrollCaretFrames = 0;
        }

        InteractionFlags rootFlags = ReadOnly
            ? InteractionFlags.None
            : InteractionFlags.Focusable | InteractionFlags.KeyInput;
        ushort rootEventSlot = ReadOnly ? ElementNode.NoEventSlot : EventSlotEditorSurface;
        _ = b.BeginShortcutScope(
            in rootStyle,
            _shortcuts,
            active: !ReadOnly && !_isLinkEditorOpen,
            id.Value,
            EditorSurfaceKey,
            rootFlags,
            rootEventSlot);

        bool isTouchModality = b.TryReadCascadingValue(null, out ViewportInfo viewport) &&
            viewport.InputModality == InputModality.Touch;

        if (!ReadOnly && ToolbarMode != RichTextToolbarMode.None)
        {
            RenderToolbar(ref b, id, doc, isTouchModality);
            _ = b.OpenBox(in ToolbarDividerStyle);
            b.CloseBox();
        }

        if (!ReadOnly && _isLinkEditorOpen)
        {
            RenderLinkEditorBar(ref b, id, isTouchModality);
            _ = b.OpenBox(in ToolbarDividerStyle);
            b.CloseBox();
        }

        if (usesInternalScroll)
        {
            _scrollNodeHint = b.OpenScrollView(
                in BodyScrollStyle,
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: id.Value,
                stableKey: EditorScrollKey);
        }
        else
        {
            _scrollNodeHint = ElementNode.NoneIndex;
        }

        // Omit PointerMove under Touch modality so HasRawPointerMoveCapture stays false (preserving
        // TouchScrollGestureRecognizer scroll-slop takeover), while keeping PointerCapture so touch taps
        // dispatch PointerDown (caret placement) and scroll takeover dispatches PointerCancel (selection restore).
        InteractionFlags bodyFlags = ReadOnly
            ? InteractionFlags.None
            : (isTouchModality
                ? InteractionFlags.PointerCapture
                : (InteractionFlags.PointerCapture | InteractionFlags.PointerMove));
        ushort bodySlot = ReadOnly ? ElementNode.NoEventSlot : EventSlotEditorSurface;
        ref readonly Style activeBodyStyle = ref usesInternalScroll
            ? ref (isAutoHeightWithMax ? ref AutoHeightScrollableBodyStyle : ref ScrollableBodyStyle)
            : ref BodyStyle;
        uint bodyNode = b.OpenCol(in activeBodyStyle, id.Value, EditorBodyKey, bodyFlags, bodySlot);
        _bodyNodeHint = bodyNode;
        if (!ReadOnly && bodyNode != ElementNode.NoneIndex)
        {
            NodeExt bodyExt = NodeExt.Default;
            bodyExt.CursorStyle = CursorStyle.Text;
            _ = b.TryAttachNodeExt(bodyNode, in bodyExt);
        }

        RichDocumentSelection selection = doc.Selection;
        bool hasRangeSelection = !selection.IsCollapsed;
        RichDocumentPosition selStart = selection.Start;
        RichDocumentPosition selEnd = selection.End;

        int numberedCounter = 0;
        for (int i = 0; i < doc.BlockCount; i++)
        {
            RichBlock block = doc.GetBlock(i);
            if (block.Kind == RichBlockKind.NumberedListItem)
            {
                numberedCounter++;
            }
            else
            {
                numberedCounter = 0;
            }

            uint blockKey = GetBlockStableKey(i);
            RenderRichBlock(
                ref b,
                id,
                doc,
                block,
                i,
                blockKey,
                numberedCounter,
                isEditorFocused,
                hasRangeSelection,
                selStart,
                selEnd,
                selection.Focus);
        }

        if (usesInternalScroll && _keyboardOccludedBottom > 0.5f)
        {
            Style kbSpacerStyle = Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(_keyboardOccludedBottom),
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in kbSpacerStyle);
            b.CloseBox();
            _lastEmittedKeyboardSpacer = _keyboardOccludedBottom;
        }
        else
        {
            _lastEmittedKeyboardSpacer = 0f;
        }

        b.CloseCol(); // Body
        if (usesInternalScroll)
        {
            b.CloseScrollView();
        }

        b.EndShortcutScope();
    }

    private void RenderToolbar(scoped ref FrameBuilder b, ComponentId id, RichDocument doc, bool isTouch)
    {
        _ = b.OpenRow(in ToolbarStyle);

        RichDocumentSelection sel = doc.Selection;
        bool hasBold;
        bool hasItalic;
        bool hasUnderline;
        bool hasStrike;
        bool hasCode;
        if (!sel.IsCollapsed)
        {
            hasBold = doc.HasMark(RichInlineMarks.Bold, sel);
            hasItalic = doc.HasMark(RichInlineMarks.Italic, sel);
            hasUnderline = doc.HasMark(RichInlineMarks.Underline, sel);
            hasStrike = doc.HasMark(RichInlineMarks.Strikethrough, sel);
            hasCode = doc.HasMark(RichInlineMarks.Code, sel);
        }
        else
        {
            RichInlineMarks typing = ActiveTypingMarks;
            hasBold = (typing & RichInlineMarks.Bold) != 0;
            hasItalic = (typing & RichInlineMarks.Italic) != 0;
            hasUnderline = (typing & RichInlineMarks.Underline) != 0;
            hasStrike = (typing & RichInlineMarks.Strikethrough) != 0;
            hasCode = (typing & RichInlineMarks.Code) != 0;
        }

        bool hasLink = _isLinkEditorOpen || doc.GetCommonLinkUrl(sel) is not null;
        RichBlockKind activeKind = doc.GetBlock(_activeBlockIndex).Kind;

        RenderToolbarButton(ref b, id, EventSlotToolbarBold, "B"u8, hasBold, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarItalic, "I"u8, hasItalic, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarUnderline, "U"u8, hasUnderline, isTouch: isTouch);
        if (ToolbarMode == RichTextToolbarMode.Standard)
        {
            RenderToolbarButton(ref b, id, EventSlotToolbarStrike, "S"u8, hasStrike, isTouch: isTouch);
        }

        RenderToolbarButton(ref b, id, EventSlotToolbarCode, "<>"u8, hasCode, isTouch: isTouch);

        if (ToolbarMode == RichTextToolbarMode.Standard)
        {
            _ = b.OpenBox(in ToolbarSeparatorStyle);
            b.CloseBox();
            RenderToolbarButton(ref b, id, EventSlotToolbarH1, "H1"u8, activeKind == RichBlockKind.Heading1, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarH2, "H2"u8, activeKind == RichBlockKind.Heading2, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarH3, "H3"u8, activeKind == RichBlockKind.Heading3, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarBullet, "UL"u8, activeKind == RichBlockKind.BulletListItem, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarNumbered, "OL"u8, activeKind == RichBlockKind.NumberedListItem, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarQuote, "Q"u8, activeKind == RichBlockKind.BlockQuote, isTouch: isTouch);

            _ = b.OpenBox(in ToolbarSeparatorStyle);
            b.CloseBox();
            RenderToolbarButton(ref b, id, EventSlotToolbarLink, "Link"u8, hasLink, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarClear, "Tx"u8, active: false, isTouch: isTouch);
        }

        _ = b.OpenBox(in ToolbarSeparatorStyle);
        b.CloseBox();
        RenderToolbarButton(ref b, id, EventSlotToolbarUndo, "Undo"u8, active: false, disabled: !doc.CanUndo, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarRedo, "Redo"u8, active: false, disabled: !doc.CanRedo, isTouch: isTouch);

        b.CloseRow();
    }

    private void RenderLinkEditorBar(scoped ref FrameBuilder b, ComponentId id, bool isTouch)
    {
        _ = b.OpenRow(in LinkBarStyle);

        Style labelStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in labelStyle, "Link URL:"u8);

        bool syncDraft = _syncLinkInputOnNextRender;
        _syncLinkInputOnNextRender = false;
        Style linkInputStyle = isTouch
            ? (LinkInputStyle with { MinHeight = Dimension.Px(44f) })
            : LinkInputStyle;
        _ = b.TextInput(
            in linkInputStyle,
            value: syncDraft ? _linkUrlDraft : null,
            hasControlledValue: syncDraft,
            placeholderUtf8: "https://example.com"u8,
            componentId: id.Value,
            stableKey: LinkInputKey,
            eventSlotId: EventSlotLinkInput);

        RenderLinkBarButton(ref b, id, EventSlotLinkApply, "Apply"u8, primary: true, isTouch);
        RenderLinkBarButton(ref b, id, EventSlotLinkRemove, "Unlink"u8, primary: false, isTouch);
        RenderLinkBarButton(ref b, id, EventSlotLinkCancel, "Cancel"u8, primary: false, isTouch);

        b.CloseRow();
    }

    private static void RenderLinkBarButton(
        scoped ref FrameBuilder b,
        ComponentId id,
        ushort slotId,
        ReadOnlySpan<byte> labelUtf8,
        bool primary,
        bool isTouch)
    {
        Style btnStyle = primary ? LinkApplyButtonStyle : LinkActionButtonStyle;
        if (isTouch)
        {
            btnStyle = btnStyle with
            {
                MinWidth = Dimension.Px(44f),
                MinHeight = Dimension.Px(44f),
            };
        }

        _ = b.OpenBox(
            in btnStyle,
            id.Value,
            GetToolbarStableKey(slotId),
            InteractionFlags.Clickable | InteractionFlags.Hoverable,
            slotId);
        Style textStyle = Ravia.Style.Default with
        {
            FontSize = btnStyle.FontSize,
            FontWeight = btnStyle.FontWeight,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in textStyle, labelUtf8);
        b.CloseBox();
    }

    private static void RenderToolbarButton(
        scoped ref FrameBuilder b,
        ComponentId id,
        ushort slotId,
        ReadOnlySpan<byte> labelUtf8,
        bool active,
        bool disabled = false,
        bool isTouch = false)
    {
        // Deliberately omit InteractionFlags.Focusable so pointer down hits the ancestor
        // EditorSurfaceKey and preserves focus & text selection cleanly.
        Style btnStyle = disabled
            ? ToolbarButtonDisabledStyle
            : (active ? ToolbarButtonActiveStyle : ToolbarButtonStyle);
        if (isTouch)
        {
            btnStyle = btnStyle with
            {
                MinWidth = Dimension.Px(44f),
                MinHeight = Dimension.Px(44f),
            };
        }
        uint key = GetToolbarStableKey(slotId);
        InteractionFlags flags = disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable;
        _ = b.OpenBox(in btnStyle, id.Value, key, flags, disabled ? ElementNode.NoEventSlot : slotId);
        Style textStyle = Ravia.Style.Default with
        {
            FontSize = btnStyle.FontSize,
            FontWeight = btnStyle.FontWeight,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in textStyle, labelUtf8);
        b.CloseBox();
    }

    private void RenderRichBlock(
        scoped ref FrameBuilder b,
        ComponentId id,
        RichDocument doc,
        RichBlock block,
        int blockIndex,
        uint blockKey,
        int numberedIndex,
        bool isEditorFocused,
        bool hasRangeSelection,
        RichDocumentPosition selStart,
        RichDocumentPosition selEnd,
        RichDocumentPosition caretPos)
    {
        bool wrappedInRow = block.Kind is RichBlockKind.BulletListItem or RichBlockKind.NumberedListItem;
        bool wrappedInQuote = block.Kind == RichBlockKind.BlockQuote;

        if (wrappedInQuote)
        {
            _ = b.OpenCol(in BlockQuoteStyle);
        }
        else if (wrappedInRow)
        {
            _ = b.OpenRow(in BlockRowStyle);
            if (block.Kind == RichBlockKind.BulletListItem)
            {
                _ = b.Text(in PrefixLabelStyle, "\u2022"u8);
            }
            else
            {
                _ = b.Text(in PrefixLabelStyle, $"{numberedIndex}.");
            }
        }

        Style blockTextStyle = ResolveBlockTypographyStyle(block.Kind);
        ReadOnlySpan<byte> placeholderUtf8 = doc.BlockCount == 1 && blockIndex == 0
            ? _placeholderUtf8.AsSpan()
            : ReadOnlySpan<byte>.Empty;

        // Relative wrapper box lets us overlay a pixel-accurate absolute caret bar without layout shift.
        _ = b.OpenBox(in BlockTextWrapperStyle);

        uint richNode = RenderRichBlockContent(ref b, id, block, blockKey, in blockTextStyle, placeholderUtf8);
        _blockNodeIndices[blockIndex] = richNode;
        if (richNode != ElementNode.NoneIndex && b.TryGetPreviousLayoutBox(richNode, out LayoutBox richBox))
        {
            _blockBoxes[blockIndex] = richBox;
        }

        // Emit native behind-text GPU selection highlights across single or multiple blocks.
        if (hasRangeSelection &&
            richNode != ElementNode.NoneIndex &&
            blockIndex >= selStart.BlockIndex &&
            blockIndex <= selEnd.BlockIndex)
        {
            if (block.LengthBytes > 0)
            {
                int hlStart = blockIndex == selStart.BlockIndex ? selStart.ByteOffset : 0;
                int hlEnd = blockIndex == selEnd.BlockIndex ? selEnd.ByteOffset : block.LengthBytes;
                if (hlEnd > hlStart)
                {
                    _ = b.AddSelectionHighlight(richNode, hlStart, hlEnd, SelectionHighlightColor);
                }
            }
            else if (selStart.BlockIndex != selEnd.BlockIndex)
            {
                // Empty block spanned by a multi-block selection: highlight its placeholder space byte.
                _ = b.AddSelectionHighlight(richNode, 0, 1, SelectionHighlightColor);
            }
        }

        // Overlay crisp caret bar at the focused block when collapsed (or at active focus endpoint).
        if (isEditorFocused &&
            !_isLinkEditorOpen &&
            !hasRangeSelection &&
            caretPos.BlockIndex == blockIndex)
        {
            MeasureCaretInRichBlock(block, blockIndex, caretPos.ByteOffset, out float caretX, out float caretY, out float caretH);
            Style caretStyle = Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(caretY, float.NaN, float.NaN, caretX),
                Width = Dimension.Px(2f),
                Height = Dimension.Px(caretH),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderRadius = Corners.All(1f),
            };
            _ = b.OpenBox(in caretStyle);
            b.CloseBox();
        }

        b.CloseBox(); // BlockTextWrapper

        if (wrappedInQuote)
        {
            b.CloseCol();
        }
        else if (wrappedInRow)
        {
            b.CloseRow();
        }
    }

    private uint RenderRichBlockContent(
        scoped ref FrameBuilder b,
        ComponentId id,
        RichBlock block,
        uint blockKey,
        in Style blockTextStyle,
        ReadOnlySpan<byte> placeholderUtf8)
    {
        NodeExt ext = BuildBlockNodeExt(block.Kind);
        b.BeginRichText(in blockTextStyle, in ext, id.Value, blockKey, InteractionFlags.None, ElementNode.NoEventSlot);

        ReadOnlySpan<byte> utf8 = block.Utf8Span;
        if (utf8.IsEmpty)
        {
            if (!placeholderUtf8.IsEmpty)
            {
                RichTextSpan phSpan = RichTextSpan.Inherit;
                phSpan.Color = ColorToken.FromTheme(ThemeColorId.TextSecondary);
                _ = b.AddRichTextSpan(placeholderUtf8, in phSpan);
            }
            else
            {
                _ = b.AddRichTextSpan(" "u8);
            }
        }
        else
        {
            ReadOnlySpan<RichSpanRun> runs = block.Runs;
            if (runs.IsEmpty)
            {
                _ = b.AddRichTextSpan(utf8);
            }
            else
            {
                for (int i = 0; i < runs.Length; i++)
                {
                    RichSpanRun run = runs[i];
                    if (run.LengthBytes <= 0 || run.StartByte < 0 || run.EndByte > utf8.Length)
                    {
                        continue;
                    }

                    RichTextSpan spanStyle = BuildRichTextSpanStyle(in run, blockTextStyle.FontSize);
                    _ = b.AddRichTextSpan(utf8.Slice(run.StartByte, run.LengthBytes), in spanStyle);
                }
            }
        }

        return b.EndRichText();
    }

    private static NodeExt BuildBlockNodeExt(RichBlockKind kind)
    {
        NodeExt ext = NodeExt.Default;
        if (kind == RichBlockKind.BlockQuote)
        {
            ext.IsItalic = true;
        }

        return ext;
    }

    private static Style ResolveBlockTypographyStyle(RichBlockKind kind)
    {
        return kind switch
        {
            RichBlockKind.Heading1 => Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FontSize = 24f,
                LineHeight = 32f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            },
            RichBlockKind.Heading2 => Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FontSize = 20f,
                LineHeight = 27f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            },
            RichBlockKind.Heading3 => Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FontSize = 17f,
                LineHeight = 23f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            },
            RichBlockKind.BlockQuote => Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FontSize = 14f,
                LineHeight = 20f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            },
            _ => Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FontSize = 14f,
                LineHeight = 20f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            },
        };
    }

    private static RichTextSpan BuildRichTextSpanStyle(in RichSpanRun run, float baseFontSize)
    {
        RichTextSpan span = RichTextSpan.Inherit;
        if ((run.Marks & RichInlineMarks.Bold) != 0)
        {
            span.FontWeight = 700;
        }

        if ((run.Marks & RichInlineMarks.Italic) != 0)
        {
            span.SetItalic(true);
        }

        if ((run.Marks & RichInlineMarks.Underline) != 0)
        {
            span.SetUnderline(true);
        }

        if ((run.Marks & RichInlineMarks.Strikethrough) != 0)
        {
            span.SetStrikethrough(true);
        }

        if ((run.Marks & RichInlineMarks.Code) != 0)
        {
            span.FontSize = MathF.Max(11f, baseFontSize - 1f);
            span.LetterSpacingPx = 0.5f;
            span.Color = ColorToken.FromTheme(ThemeColorId.Accent);
        }

        if (run.LinkUrl is not null)
        {
            span.Color = ColorToken.FromTheme(ThemeColorId.Accent);
            span.SetUnderline(true);
        }

        if (run.TextColor.IsVisible)
        {
            span.Color = run.TextColor;
        }

        return span;
    }
}
