namespace Ravia.Controls;

/// <summary>Compact trigger and anchored popover of <see cref="ColorPicker"/>.</summary>
public sealed partial class ColorPicker
{
    private void RenderCompact(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float h = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        InteractionState trigInteraction = Disabled ? default : b.GetInteraction(TriggerKey);
        bool focus = trigInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in trigInteraction, Disabled);
        Style structuralAnchor = global::Ravia.Style.Default with { Direction = FlexDirection.Column, AlignItems = AlignItems.FlexStart };
        StyleOverride localStyle = Style;
        Style anchor = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralAnchor,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        uint anchorIdx = b.OpenBox(in anchor);
        ControlRootStyleHelper.ApplyChannels(ref b, anchorIdx, in resolved);

        Style trigger = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
            MinHeight = Dimension.Px(h),
            Padding = new Edges(4f, 10f, 4f, 6f),
            BorderRadius = Corners.All(8f),
            BorderWidth = focus || _open ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(focus || _open ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            Flags = StyleFlags.RoleButton,
        };
        ControlRootStyleHelper.StripUnstyledTriggerChrome(ref trigger, Unstyled, focus || _open);
        if (Disabled)
        {
            var dim = new VisualEffect(0f, 0f, 1f, 1f, 0.5f);
            b.AttachVisualEffect(ref trigger, in dim);
        }

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable |
              InteractionFlags.KeyInput | InteractionFlags.Ripple;
        uint idx = b.OpenBox(in trigger, selfId.Value, TriggerKey, flags, Disabled ? ElementNode.NoEventSlot : TriggerSlotId);
        b.SetTestId(idx, selfId.Value, TriggerKey, TestId);
        b.SetAccessibilityRole(idx, selfId.Value, TriggerKey, AccessibilityRole.ComboBox);
        b.SetAccessibilityLabel(idx, selfId.Value, TriggerKey, string.IsNullOrEmpty(AriaLabel) ? "Color" : AriaLabel);
        Span<byte> hex = stackalloc byte[9];
        int len = Value.FormatHex(hex, ShowAlpha && Value.A != 255);
        b.SetAccessibilityValue(idx, selfId.Value, TriggerKey, hex[..len]);
        AccessibilityStates triggerStates = _open ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed;
        if (Disabled)
        {
            triggerStates |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(idx, selfId.Value, TriggerKey, triggerStates);

        Style chip = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(20f),
            Height = Dimension.Px(20f),
            FlexShrink = 0f,
            BorderRadius = Corners.All(4f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            Background = Value.ToColorToken(),
        };
        _ = b.Box(in chip);
        Style text = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in text, hex[..len]);
        b.CloseBox();

        if (!_open)
        {
            // Kept alive under DisplayNone so text-input state survives open/close with 0 B GC.
            Style hidden = global::Ravia.Style.Default with { Flags = StyleFlags.DisplayNone };
            _ = b.OpenBox(in hidden);
            RenderBody(ref b, selfId, inPopover: true);
            b.CloseBox();
        }
        else
        {
            Style portal = global::Ravia.Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenOverlay(
                in portal,
                OverlayPlacement.BottomStart,
                offsetPx: 6,
                dismissOnOutsideClick: true,
                trapFocus: true,
                occludesPointer: true,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: CloseSlotId);
            Style card = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = new Edges(12f, 12f, 12f, 12f),
                BorderRadius = Corners.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                ShadowBlur = 18f,
                ShadowOffsetY = 6f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };
            _ = b.OpenBox(in card);
            RenderBody(ref b, selfId, inPopover: true);
            b.CloseBox();
            b.CloseOverlay();
        }

        b.CloseBox();
    }
}
