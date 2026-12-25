namespace Ravia.Controls;

public sealed partial class TimeSelector
{
    private void RenderSpinColumn(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        ReadOnlySpan<byte> captionUtf8,
        ReadOnlySpan<byte> displayUtf8,
        ReadOnlySpan<byte> a11yValueUtf8,
        uint upKey,
        ushort upSlotId,
        uint spinKey,
        ushort spinSlotId,
        uint downKey,
        ushort downSlotId,
        string incLabel,
        string decLabel,
        string spinLabel,
        float colW,
        float stepBtnH,
        float valBoxH)
    {
        Style colStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            GapRow = ColumnGapRowPt,
            MinWidth = Dimension.Px(colW),
        };
        _ = b.OpenBox(in colStyle);

        Style capBoxStyle = global::Ravia.Style.Default with
        {
            Height = Dimension.Px(CaptionHeightPt),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in capBoxStyle);
        Style capStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in capStyle, captionUtf8);
        b.CloseBox();

        RenderStepButton(ref b, selfId, upKey, upSlotId, RaviaIcon.ChevronUp, incLabel, colW, stepBtnH);

        bool editing = !Disabled && _editingSlotId == spinSlotId;
        bool hovered = !Disabled && b.IsHovered(selfId.Value, spinKey);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, spinKey);
        Style spinStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(colW),
            Height = Dimension.Px(valBoxH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(editing
                ? ThemeColorId.AccentMuted
                : hovered
                    ? ThemeColorId.SurfaceHover
                    : ThemeColorId.SurfaceElevated),
            BorderWidth = (editing || focused) ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(editing
                ? ThemeColorId.Accent
                : focused
                    ? ThemeColorId.FocusRing
                    : ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        InteractionFlags spinFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput;
        uint spinIdx = b.OpenBox(in spinStyle, selfId.Value, spinKey, spinFlags, Disabled ? ElementNode.NoEventSlot : spinSlotId);
        if (!Disabled)
        {
            b.RegisterGestureTarget(selfId.Value, spinKey, spinIdx, spinSlotId, GestureCapabilities.DoubleTap);
        }

        b.SetAccessibilityRole(spinIdx, selfId.Value, spinKey, AccessibilityRole.SpinButton);
        b.SetAccessibilityLabel(spinIdx, selfId.Value, spinKey, spinLabel);
        b.SetAccessibilityValue(spinIdx, selfId.Value, spinKey, a11yValueUtf8);
        b.SetAccessibilityState(spinIdx, selfId.Value, spinKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);

        Style valTxt = global::Ravia.Style.Default with
        {
            FontSize = 18f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(editing ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in valTxt, displayUtf8);
        b.CloseBox();

        RenderStepButton(ref b, selfId, downKey, downSlotId, RaviaIcon.ChevronDown, decLabel, colW, stepBtnH);

        b.CloseBox();
    }

    private void RenderStepButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slotId,
        RaviaIcon icon,
        string ariaLabel,
        float w,
        float h)
    {
        bool hovered = !Disabled && b.IsHovered(selfId.Value, key);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, key);
        Style btnStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(w),
            Height = Dimension.Px(h),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint idx = b.OpenBox(in btnStyle, selfId.Value, key, flags, Disabled ? ElementNode.NoEventSlot : slotId);
        b.SetAccessibilityLabel(idx, selfId.Value, key, ariaLabel);
        b.SetAccessibilityState(idx, selfId.Value, key, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        Style ic = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Icon(in ic, icon);
        b.CloseBox();
    }

    private static void EmitColonSeparator(scoped ref FrameBuilder b, float topOffsetPt, float valueBoxHeightPt)
    {
        Style colStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            Padding = new Edges(topOffsetPt, 0f, 0f, 0f),
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in colStyle);

        Style sepBox = global::Ravia.Style.Default with
        {
            Height = Dimension.Px(valueBoxHeightPt),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in sepBox);

        Style sep = global::Ravia.Style.Default with
        {
            FontSize = 18f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in sep, ":"u8);

        b.CloseBox();
        b.CloseBox();
    }

    private static byte[][] BuildTwoDigitTable()
    {
        byte[][] table = new byte[60][];
        for (int i = 0; i < 60; i++)
        {
            table[i] = [(byte)('0' + (i / 10)), (byte)('0' + (i % 10))];
        }

        return table;
    }

    private static byte[][] BuildSingleDigitPendingTable()
    {
        byte[][] table = new byte[10][];
        for (int i = 0; i < 10; i++)
        {
            table[i] = [(byte)('0' + i), (byte)'_'];
        }

        return table;
    }
}
