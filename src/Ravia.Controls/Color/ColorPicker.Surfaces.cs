namespace Ravia.Controls;

/// <summary>GPU-gradient picking surfaces, inputs and swatches of <see cref="ColorPicker"/>.</summary>
public sealed partial class ColorPicker
{
    private const float SvHeightPt = 160f;
    private const float StripHeightPt = 12f;
    private const float ThumbPt = 14f;
    private const int MaxCheckerRects = 64;

    private static readonly uint[] HueStops =
    [
        0xFF0000FFu, 0xFFFF00FFu, 0x00FF00FFu, 0x00FFFFFFu, 0x0000FFFFu, 0xFF00FFFFu, 0xFF0000FFu,
    ];

    private float StripHitHeight => ControlMetrics.ResolveMinHeight(_viewport.InputModality, 24f, ControlMetrics.MinTouchTargetPt);

    private InteractionFlags SurfaceFlags => Disabled
        ? InteractionFlags.None
        : InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Focusable |
          InteractionFlags.KeyInput | InteractionFlags.Hoverable;

    private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId, bool inPopover)
    {
        Style structuralBody = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 10f,
            Width = inPopover ? Dimension.Px(260f) : Dimension.Percent(100f),
            MinWidth = Dimension.Px(200f),
            MaxWidth = Dimension.Px(inPopover ? 260f : 360f),
        };

        Style body;
        StyleOverride resolved = StyleOverride.None;
        if (!inPopover)
        {
            InteractionState svInteraction = Disabled ? default : b.GetInteraction(SvKey);
            StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in svInteraction, Disabled);
            StyleOverride localStyle = Style;
            body = ControlRootStyleHelper.ResolveRoot(
                ref b,
                in structuralBody,
                StyleOverride.None,
                in localStyle,
                StyleVariant,
                PublicClass,
                Unstyled,
                conditions,
                suppressGlobalRules: false,
                attachVisualEffect: !Disabled,
                out resolved);
            if (Disabled)
            {
                ControlRootStyleHelper.AttachDisabledDim(ref b, ref body, in resolved, dimOpacity: 0.5f);
            }
        }
        else
        {
            body = structuralBody;
            if (Disabled)
            {
                var dim = new VisualEffect(0f, 0f, 1f, 1f, 0.5f);
                b.AttachVisualEffect(ref body, in dim);
            }
        }

        uint bodyIdx = b.OpenBox(in body, selfId.Value, BodyKey);
        if (!inPopover)
        {
            ControlRootStyleHelper.ApplyChannels(ref b, bodyIdx, in resolved);
            b.SetTestId(bodyIdx, selfId.Value, BodyKey, TestId);
        }

        // Color axes are physical: never mirror the surfaces under RTL.
        using (b.PushDirection(TextDirection.Ltr))
        {
            RenderSvSquare(ref b, selfId);
            RenderHueStrip(ref b, selfId);
            if (ShowAlpha)
            {
                RenderAlphaStrip(ref b, selfId);
            }
        }

        if (ShowHexInput || ShowRgbInputs)
        {
            RenderInputs(ref b, selfId);
        }

        if (Swatches is { Count: > 0 })
        {
            RenderSwatches(ref b, selfId);
        }

        b.CloseBox();
    }

    private void RenderSvSquare(scoped ref FrameBuilder b, ComponentId selfId)
    {
        bool focus = !Disabled && b.ShouldShowFocusRing(selfId.Value, SvKey);
        Style sv = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(SvHeightPt),
            FlexShrink = 0f,
            BorderRadius = Corners.All(6f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Background = RgbaColor.FromHsv(_h, 1f, 1f).ToColorToken(),
            BorderWidth = focus ? 2f : 0f,
            BorderColor = focus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
        };
        uint idx = b.OpenBox(in sv, selfId.Value, SvKey, SurfaceFlags, Disabled ? ElementNode.NoEventSlot : SvSlotId);
        b.SetAccessibilityRole(idx, selfId.Value, SvKey, AccessibilityRole.Slider);
        b.SetAccessibilityLabel(idx, selfId.Value, SvKey, "Saturation and brightness");
        Span<byte> value = stackalloc byte[32];
        int len = WriteSvValue(value);
        b.SetAccessibilityValue(idx, selfId.Value, SvKey, value[..len]);

        Style overlay = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
        };
        uint white = b.Box(in overlay);
        _ = b.TryAttachGradient(white, GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFFFFFFFFu), ColorToken.FromHexRgba(0xFFFFFF00u)));
        uint black = b.Box(in overlay);
        _ = b.TryAttachGradient(black, GradientSpec.Linear(180f, ColorToken.FromHexRgba(0x00000000u), ColorToken.FromHexRgba(0x000000FFu)));

        // Thumb placed with flex spacers (no settle round-trip): saturation → x, value → y (inverted).
        Style column = overlay with { Direction = FlexDirection.Column };
        _ = b.OpenBox(in column);
        Spacer(ref b, 1f - _v, vertical: true);
        Style row = global::Ravia.Style.Default with { Direction = FlexDirection.Row, Height = Dimension.Px(ThumbPt), FlexShrink = 0f };
        _ = b.OpenBox(in row);
        Spacer(ref b, _s, vertical: false);
        Style thumb = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(ThumbPt),
            Height = Dimension.Px(ThumbPt),
            FlexShrink = 0f,
            BorderRadius = Corners.All(ThumbPt * 0.5f),
            BorderWidth = 2f,
            BorderColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
            Background = Value.ToColorToken(),
            ShadowBlur = 3f,
            ShadowColor = ColorToken.FromHexRgba(0x00000099u),
        };
        _ = b.Box(in thumb);
        Spacer(ref b, 1f - _s, vertical: false);
        b.CloseBox();
        Spacer(ref b, _v, vertical: true);
        b.CloseBox();
        b.CloseBox();
    }

    private void RenderHueStrip(scoped ref FrameBuilder b, ComponentId selfId)
    {
        uint idx = OpenStripHit(ref b, selfId, HueKey, HueSlotId, "Hue");
        Span<byte> value = stackalloc byte[16];
        int len = FormatInt((int)MathF.Round(_h), value);
        value[len++] = 0xC2;
        value[len++] = 0xB0; // '°'
        b.SetAccessibilityValue(idx, selfId.Value, HueKey, value[..len]);

        Style strip = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(StripHeightPt),
            Direction = FlexDirection.Row,
            BorderRadius = Corners.All(StripHeightPt * 0.5f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = b.OpenBox(in strip);
        Style seg = global::Ravia.Style.Default with { FlexGrow = 1f, FlexBasis = Dimension.Px(0f), Height = Dimension.Percent(100f) };
        for (int i = 0; i < 6; i++)
        {
            uint segIdx = b.Box(in seg);
            _ = b.TryAttachGradient(segIdx, GradientSpec.Linear(90f, ColorToken.FromHexRgba(HueStops[i]), ColorToken.FromHexRgba(HueStops[i + 1])));
        }

        b.CloseBox();
        RenderStripThumb(ref b, _h / 360f);
        b.CloseBox();
    }

    private void RenderAlphaStrip(scoped ref FrameBuilder b, ComponentId selfId)
    {
        uint idx = OpenStripHit(ref b, selfId, AlphaKey, AlphaSlotId, "Opacity");
        Span<byte> value = stackalloc byte[8];
        int len = FormatInt((int)MathF.Round(_a / 255f * 100f), value);
        value[len++] = (byte)'%';
        b.SetAccessibilityValue(idx, selfId.Value, AlphaKey, value[..len]);

        Style strip = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(StripHeightPt),
            BorderRadius = Corners.All(StripHeightPt * 0.5f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = b.OpenBox(in strip);
        Style canvasStyle = global::Ravia.Style.Default with { Position = PositionMode.Absolute, Inset = new Edges(0f, 0f, 0f, 0f) };
        CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint canvasIdx, out float w, out float h, selfId.Value, AlphaKey + 0x10u);
        if (w > 0f && h > 0f)
        {
            DrawChecker(ref ctx, w, h);
        }

        b.CommitCanvasCommands(canvasIdx, ctx);
        b.EndCanvas();

        Style gradientStyle = canvasStyle;
        uint g = b.Box(in gradientStyle);
        RgbaColor c = Value;
        _ = b.TryAttachGradient(g, GradientSpec.Linear(90f, (c with { A = 0 }).ToColorToken(), (c with { A = 255 }).ToColorToken()));
        b.CloseBox();
        RenderStripThumb(ref b, _a / 255f);
        b.CloseBox();
    }

    internal static int CheckerCellSize(float width, float height)
    {
        int cell = 6;
        while (cell < 512)
        {
            int cols = (int)MathF.Ceiling(width / cell);
            int rows = (int)MathF.Ceiling(height / cell);
            if (1 + (((cols * rows) + 1) / 2) <= MaxCheckerRects)
            {
                break;
            }

            cell += 2;
        }

        return cell;
    }

    private static void DrawChecker(ref CanvasDrawContext ctx, float w, float h)
    {
        ctx.FillRect(0f, 0f, w, h, ColorToken.FromHexRgba(0xFFFFFFFFu));
        int cell = CheckerCellSize(w, h);
        int cols = (int)MathF.Ceiling(w / cell);
        int rows = (int)MathF.Ceiling(h / cell);
        ColorToken dark = ColorToken.FromHexRgba(0xCCCCCCFFu);
        for (int r = 0; r < rows; r++)
        {
            for (int col = r & 1; col < cols; col += 2)
            {
                float x = col * cell;
                float y = r * cell;
                ctx.FillRect(x, y, MathF.Min(cell, w - x), MathF.Min(cell, h - y), dark);
            }
        }
    }

    private uint OpenStripHit(scoped ref FrameBuilder b, ComponentId selfId, uint key, ushort slot, string label)
    {
        bool focus = !Disabled && b.ShouldShowFocusRing(selfId.Value, key);
        Style hit = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(StripHitHeight),
            FlexShrink = 0f,
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.Center,
            BorderRadius = Corners.All(6f),
            BorderWidth = focus ? 2f : 0f,
            BorderColor = focus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
        };
        uint idx = b.OpenBox(in hit, selfId.Value, key, SurfaceFlags, Disabled ? ElementNode.NoEventSlot : slot);
        b.SetAccessibilityRole(idx, selfId.Value, key, AccessibilityRole.Slider);
        b.SetAccessibilityLabel(idx, selfId.Value, key, label);
        return idx;
    }

    private static void RenderStripThumb(scoped ref FrameBuilder b, float fraction)
    {
        float f = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
        Style overlay = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenBox(in overlay);
        Spacer(ref b, f, vertical: false);
        Style thumb = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(6f),
            Height = Dimension.Px(StripHeightPt + 8f),
            FlexShrink = 0f,
            BorderRadius = Corners.All(3f),
            BorderWidth = 2f,
            BorderColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
            ShadowBlur = 3f,
            ShadowColor = ColorToken.FromHexRgba(0x00000099u),
        };
        _ = b.Box(in thumb);
        Spacer(ref b, 1f - f, vertical: false);
        b.CloseBox();
    }

    private static void Spacer(scoped ref FrameBuilder b, float grow, bool vertical)
    {
        float g = float.IsFinite(grow) ? Math.Clamp(grow, 0f, 1f) : 0f;
        Style s = global::Ravia.Style.Default with
        {
            FlexGrow = g,
            FlexShrink = 1f,
            FlexBasis = Dimension.Px(0f),
            Width = vertical ? Dimension.Percent(100f) : Dimension.Auto,
            Height = vertical ? Dimension.Auto : Dimension.Percent(100f),
        };
        _ = b.Box(in s);
    }

    private void RenderInputs(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float h = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        Style row = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenBox(in row);
        Style preview = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(28f),
            Height = Dimension.Px(28f),
            FlexShrink = 0f,
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            Background = Value.ToColorToken(),
        };
        _ = b.Box(in preview);

        InteractionFlags inputFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable |
              InteractionFlags.KeyInput | InteractionFlags.PointerCapture;
        Style input = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(h),
            Padding = new Edges(4f, 8f, 4f, 8f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            FontSize = 13f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        if (ShowHexInput)
        {
            Span<byte> hex = stackalloc byte[9];
            int len = Value.FormatHex(hex, ShowAlpha);
            uint idx = b.TextInputUtf8Sync(
                in input,
                syncUtf8: hex[..len],
                applySyncUtf8: !_hexEditing,
                placeholderUtf8: "#RRGGBB"u8,
                isPassword: false,
                isReadOnly: Disabled,
                componentId: selfId.Value,
                stableKey: HexKey,
                interaction: inputFlags,
                eventSlotId: Disabled ? ElementNode.NoEventSlot : HexSlotId);
            b.SetAccessibilityLabel(idx, selfId.Value, HexKey, "Hex color");
        }

        if (ShowRgbInputs)
        {
            Style channel = input with { FlexGrow = 0f, Width = Dimension.Px(52f) };
            Span<byte> buf = stackalloc byte[3];
            for (int i = 0; i < 3; i++)
            {
                byte v = i == 0 ? Value.R : i == 1 ? Value.G : Value.B;
                int len = FormatByte(v, buf);
                uint key = RgbKeyBase + (uint)i;
                uint idx = b.TextInputUtf8Sync(
                    in channel,
                    syncUtf8: buf[..len],
                    applySyncUtf8: (_rgbEditingMask & (1 << i)) == 0,
                    placeholderUtf8: default,
                    isPassword: false,
                    isReadOnly: Disabled,
                    componentId: selfId.Value,
                    stableKey: key,
                    interaction: inputFlags,
                    eventSlotId: Disabled ? ElementNode.NoEventSlot : RgbSlotId);
                b.SetAccessibilityLabel(idx, selfId.Value, key, i == 0 ? "Red" : i == 1 ? "Green" : "Blue");
            }
        }

        b.CloseBox();
    }

    private void RenderSwatches(scoped ref FrameBuilder b, ComponentId selfId)
    {
        IReadOnlyList<RgbaColor> list = Swatches!;
        int count = Math.Min(list.Count, MaxSwatches);
        float size = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 24f, ControlMetrics.MinTouchTargetPt);
        Style row = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 6f,
            GapRow = 6f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenBox(in row);
        Span<byte> hex = stackalloc byte[9];
        for (int i = 0; i < count; i++)
        {
            RgbaColor c = list[i];
            uint key = SwatchKeyBase + (uint)i;
            bool selected = c == Value;
            bool focus = b.ShouldShowFocusRing(selfId.Value, key);
            Style sw = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(size),
                Height = Dimension.Px(size),
                FlexShrink = 0f,
                BorderRadius = Corners.All(6f),
                Background = c.ToColorToken(),
                BorderWidth = selected || focus ? 2f : 1f,
                BorderColor = ColorToken.FromTheme(focus ? ThemeColorId.FocusRing : selected ? ThemeColorId.TextPrimary : ThemeColorId.BorderSubtle),
                Flags = StyleFlags.RoleButton,
            };
            InteractionFlags flags = Disabled
                ? InteractionFlags.None
                : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable;
            uint idx = b.Box(in sw, selfId.Value, key, flags, Disabled ? ElementNode.NoEventSlot : SwatchSlotId);
            b.SetAccessibilityLabel(idx, selfId.Value, key, "Swatch");
            int len = c.FormatHex(hex, c.A != 255);
            b.SetAccessibilityValue(idx, selfId.Value, key, hex[..len]);
        }

        b.CloseBox();
    }

    private int WriteSvValue(Span<byte> dest)
    {
        int len = 0;
        dest[len++] = (byte)'S';
        dest[len++] = (byte)' ';
        len += FormatInt((int)MathF.Round(_s * 100f), dest[len..]);
        dest[len++] = (byte)'%';
        dest[len++] = (byte)',';
        dest[len++] = (byte)' ';
        dest[len++] = (byte)'B';
        dest[len++] = (byte)' ';
        len += FormatInt((int)MathF.Round(_v * 100f), dest[len..]);
        dest[len++] = (byte)'%';
        return len;
    }

    private static int FormatInt(int value, Span<byte> dest) =>
        value.TryFormat(dest, out int written, default, System.Globalization.CultureInfo.InvariantCulture) ? written : 0;
}
