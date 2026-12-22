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
        Padding = Edges.All(1f),
        BorderRadius = Corners.All(8f),
        Overflow = OverflowMode.Clip,
    };

    private static readonly Style FocusedRootStyle = DefaultRootStyle with
    {
        BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
        BorderWidth = 2f,
        Padding = Edges.Zero,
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

    private static Style GetBlockQuoteStyle(bool isRtl) => isRtl
        ? (BlockQuoteStyle with { Padding = new Edges(4f, 10f, 4f, 8f) })
        : BlockQuoteStyle;

    private static readonly Style PrefixLabelStyle = Ravia.Style.Default with
    {
        FontSize = 14f,
        LineHeight = 20f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        FlexShrink = 0f,
    };

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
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

        bool hostSurfaceFocused = !ReadOnly &&
            (b.IsFocused(id.Value, EditorSurfaceKey) || b.IsFocused(id.Value, EditorBodyKey));
        if (hostSurfaceFocused)
        {
            _editorFocused = true;
        }

        bool isEditorFocused = !ReadOnly && (_editorFocused || hostSurfaceFocused);

        Style rootStyle = isEditorFocused ? FocusedRootStyle : DefaultRootStyle;
        Style.ApplyTo(ref rootStyle);
        if (!isEditorFocused && IsHighContrast)
        {
            rootStyle.BorderWidth = MathF.Max(rootStyle.BorderWidth, 2f);
            rootStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
            rootStyle.Padding = Edges.Zero;
        }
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
        string resolvedAriaLabel = string.IsNullOrEmpty(AriaLabel) ? "Rich text editor" : AriaLabel;
        uint rootIdx = b.BeginShortcutScope(
            in rootStyle,
            _shortcuts,
            active: !ReadOnly && !_isLinkEditorOpen,
            id.Value,
            EditorSurfaceKey,
            rootFlags,
            rootEventSlot);
        b.SetAccessibilityRole(rootIdx, id.Value, EditorSurfaceKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(rootIdx, id.Value, EditorSurfaceKey, resolvedAriaLabel);
        if (!string.IsNullOrEmpty(TestId))
        {
            b.SetTestId(rootIdx, id.Value, EditorSurfaceKey, TestId);
        }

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
                ? (InteractionFlags.PointerCapture | InteractionFlags.KeyInput)
                : (InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.KeyInput));
        ushort bodySlot = ReadOnly ? ElementNode.NoEventSlot : EventSlotEditorSurface;
        ref readonly Style activeBodyStyle = ref usesInternalScroll
            ? ref (isAutoHeightWithMax ? ref AutoHeightScrollableBodyStyle : ref ScrollableBodyStyle)
            : ref BodyStyle;
        uint bodyNode = b.OpenCol(in activeBodyStyle, id.Value, EditorBodyKey, bodyFlags, bodySlot);
        _bodyNodeHint = bodyNode;
        if (bodyNode != ElementNode.NoneIndex)
        {
            b.SetAccessibilityRole(
                bodyNode,
                id.Value,
                EditorBodyKey,
                ReadOnly ? AccessibilityRole.Group : AccessibilityRole.TextInput);
            b.SetAccessibilityLabel(bodyNode, id.Value, EditorBodyKey, resolvedAriaLabel);
        }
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
            Style quoteStyle = GetBlockQuoteStyle(b.IsRtl);
            _ = b.OpenCol(in quoteStyle);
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
        // For H1..H3 blocks, attach Heading role + level on the wrapper so AccessibilityTreeBuilder
        // collects descendant rich-text UTF-8 directly from FrameArena (0 B GC) and HTML emits role="heading".
        bool isHeading = block.Kind is RichBlockKind.Heading1 or RichBlockKind.Heading2 or RichBlockKind.Heading3;
        uint headingWrapKey = isHeading ? (BlockHeadingWrapperKeyBase + (uint)blockIndex) : 0u;
        uint wrapperIdx = isHeading
            ? b.OpenBox(in BlockTextWrapperStyle, id.Value, headingWrapKey)
            : b.OpenBox(in BlockTextWrapperStyle);
        if (isHeading && wrapperIdx != ElementNode.NoneIndex)
        {
            byte headingLevel = block.Kind switch
            {
                RichBlockKind.Heading1 => 1,
                RichBlockKind.Heading2 => 2,
                _ => 3,
            };
            b.SetAccessibilityRole(wrapperIdx, id.Value, headingWrapKey, AccessibilityRole.Heading);
            b.SetAccessibilityState(wrapperIdx, id.Value, headingWrapKey, AccessibilityStates.None, headingLevel);
        }

        uint richNode = RenderRichBlockContent(ref b, id, block, blockKey, in blockTextStyle, placeholderUtf8);
        _blockNodeIndices[blockIndex] = richNode;
        if (richNode != ElementNode.NoneIndex)
        {
            if (b.TryGetPreviousLayoutBox(richNode, out LayoutBox richBox))
            {
                _blockBoxes[blockIndex] = richBox;
            }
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
            span.Color = ColorToken.FromTheme(ThemeColorId.BadgeText);
        }

        if (run.LinkUrl is not null)
        {
            span.Color = ColorToken.FromTheme(ThemeColorId.BadgeText);
            span.SetUnderline(true);
        }

        if (run.TextColor.IsVisible)
        {
            span.Color = run.TextColor;
        }

        return span;
    }
}
