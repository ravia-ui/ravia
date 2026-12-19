namespace Ravia.RichText;

public sealed partial class RichTextEditor
{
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

    private void RenderToolbar(scoped ref FrameBuilder b, ComponentId id, RichDocument doc, bool isTouch)
    {
        uint toolbarIdx = b.OpenRow(in ToolbarStyle, id.Value, ToolbarKey);
        b.SetAccessibilityRole(toolbarIdx, id.Value, ToolbarKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(toolbarIdx, id.Value, ToolbarKey, "Formatting toolbar");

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

        RenderToolbarButton(ref b, id, EventSlotToolbarBold, "B"u8, "Bold", hasBold, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarItalic, "I"u8, "Italic", hasItalic, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarUnderline, "U"u8, "Underline", hasUnderline, isTouch: isTouch);
        if (ToolbarMode == RichTextToolbarMode.Standard)
        {
            RenderToolbarButton(ref b, id, EventSlotToolbarStrike, "S"u8, "Strikethrough", hasStrike, isTouch: isTouch);
        }

        RenderToolbarButton(ref b, id, EventSlotToolbarCode, "<>"u8, "Inline code", hasCode, isTouch: isTouch);

        if (ToolbarMode == RichTextToolbarMode.Standard)
        {
            _ = b.OpenBox(in ToolbarSeparatorStyle);
            b.CloseBox();
            RenderToolbarButton(ref b, id, EventSlotToolbarH1, "H1"u8, "Heading 1", activeKind == RichBlockKind.Heading1, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarH2, "H2"u8, "Heading 2", activeKind == RichBlockKind.Heading2, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarH3, "H3"u8, "Heading 3", activeKind == RichBlockKind.Heading3, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarBullet, "UL"u8, "Bullet list", activeKind == RichBlockKind.BulletListItem, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarNumbered, "OL"u8, "Numbered list", activeKind == RichBlockKind.NumberedListItem, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarQuote, "Q"u8, "Block quote", activeKind == RichBlockKind.BlockQuote, isTouch: isTouch);

            _ = b.OpenBox(in ToolbarSeparatorStyle);
            b.CloseBox();
            RenderToolbarButton(ref b, id, EventSlotToolbarLink, "Link"u8, "Insert or edit link", hasLink, isTouch: isTouch);
            RenderToolbarButton(ref b, id, EventSlotToolbarClear, "Tx"u8, "Clear formatting", active: false, isTouch: isTouch);
        }

        _ = b.OpenBox(in ToolbarSeparatorStyle);
        b.CloseBox();
        RenderToolbarButton(ref b, id, EventSlotToolbarUndo, "Undo"u8, "Undo", active: false, disabled: !doc.CanUndo, isTouch: isTouch);
        RenderToolbarButton(ref b, id, EventSlotToolbarRedo, "Redo"u8, "Redo", active: false, disabled: !doc.CanRedo, isTouch: isTouch);

        b.CloseRow();
    }

    private void RenderLinkEditorBar(scoped ref FrameBuilder b, ComponentId id, bool isTouch)
    {
        uint barIdx = b.OpenRow(in LinkBarStyle, id.Value, LinkBarKey);
        b.SetAccessibilityRole(barIdx, id.Value, LinkBarKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(barIdx, id.Value, LinkBarKey, "Edit link");
        b.SetFocusScope(barIdx, id.Value, LinkBarKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);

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
        uint linkInputIdx = b.TextInput(
            in linkInputStyle,
            value: syncDraft ? _linkUrlDraft : null,
            hasControlledValue: syncDraft,
            placeholderUtf8: "https://example.com"u8,
            componentId: id.Value,
            stableKey: LinkInputKey,
            eventSlotId: EventSlotLinkInput);
        b.SetAccessibilityLabel(linkInputIdx, id.Value, LinkInputKey, "Link URL");

        RenderLinkBarButton(ref b, id, EventSlotLinkApply, "Apply"u8, "Apply link", primary: true, isTouch, IsHighContrast);
        RenderLinkBarButton(ref b, id, EventSlotLinkRemove, "Unlink"u8, "Remove link", primary: false, isTouch, IsHighContrast);
        RenderLinkBarButton(ref b, id, EventSlotLinkCancel, "Cancel"u8, "Cancel link edit", primary: false, isTouch, IsHighContrast);

        b.CloseRow();
    }

    private static void RenderLinkBarButton(
        scoped ref FrameBuilder b,
        ComponentId id,
        ushort slotId,
        ReadOnlySpan<byte> labelUtf8,
        string ariaLabel,
        bool primary,
        bool isTouch,
        bool highContrast)
    {
        uint key = GetToolbarStableKey(slotId);
        bool focused = b.ShouldShowFocusRing(id.Value, key);
        Style btnStyle = primary ? LinkApplyButtonStyle : LinkActionButtonStyle;
        if (isTouch)
        {
            btnStyle = btnStyle with
            {
                MinWidth = Dimension.Px(44f),
                MinHeight = Dimension.Px(44f),
            };
        }

        if (focused)
        {
            btnStyle.BorderWidth = 2f;
            btnStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
        }
        else if (highContrast)
        {
            btnStyle.BorderWidth = MathF.Max(btnStyle.BorderWidth, 2f);
            btnStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
        }

        uint btnIdx = b.OpenButton(
            in btnStyle,
            id.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
            slotId);
        b.SetAccessibilityLabel(btnIdx, id.Value, key, ariaLabel);

        Style textStyle = Ravia.Style.Default with
        {
            FontSize = btnStyle.FontSize,
            FontWeight = btnStyle.FontWeight,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in textStyle, labelUtf8);
        b.CloseButton();
    }

    private void RenderToolbarButton(
        scoped ref FrameBuilder b,
        ComponentId id,
        ushort slotId,
        ReadOnlySpan<byte> labelUtf8,
        string ariaLabel,
        bool active,
        bool disabled = false,
        bool isTouch = false)
    {
        // Deliberately omit InteractionFlags.Focusable so pointer down hits the ancestor
        // EditorSurfaceKey and preserves focus & text selection cleanly on Desktop/WebGPU,
        // while OpenButton emits StyleFlags.RoleButton (<button type="button">) on Web.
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

        if (active && !disabled && IsHighContrast)
        {
            btnStyle.BorderWidth = MathF.Max(btnStyle.BorderWidth, 2f);
            btnStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
        }

        uint key = GetToolbarStableKey(slotId);
        InteractionFlags flags = disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable;
        uint btnIdx = b.OpenButton(in btnStyle, id.Value, key, flags, disabled ? ElementNode.NoEventSlot : slotId);
        b.SetAccessibilityLabel(btnIdx, id.Value, key, ariaLabel);

        AccessibilityStates states = disabled
            ? AccessibilityStates.Disabled
            : (active ? AccessibilityStates.Selected : AccessibilityStates.None);
        if (states != AccessibilityStates.None)
        {
            b.SetAccessibilityState(btnIdx, id.Value, key, states);
        }

        Style textStyle = Ravia.Style.Default with
        {
            FontSize = btnStyle.FontSize,
            FontWeight = btnStyle.FontWeight,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in textStyle, labelUtf8);
        b.CloseButton();
    }
}
