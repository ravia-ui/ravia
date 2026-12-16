namespace Ravia.MapLibre;

/// <summary>
/// Zero-GC MapLibre-style floating navigation control group (Zoom In <c>+</c>, Zoom Out <c>−</c>,
/// live-rotating Compass / Reset North needle, and 2D/3D Flat/Perspective toggle) rendered in the
/// top-right corner of <see cref="MapLibreView"/>.
/// </summary>
internal static class MapLibreNavigationControl
{
    private const uint NavGroupStableKey = 0x4D4C_4E47u; // 'MLNG'
    private const uint ZoomInStableKey = 0x4D4C_4E31u;   // 'MLN1'
    private const uint ZoomOutStableKey = 0x4D4C_4E32u;  // 'MLN2'
    private const uint CompassStableKey = 0x4D4C_4E33u;  // 'MLN3'
    private const uint PitchStableKey = 0x4D4C_4E34u;    // 'MLN4'

    private const float ButtonSizePt = 32f;

    internal static void Render(
        ref FrameBuilder b,
        ComponentId ownerId,
        double bearingDegrees,
        double pitchDegrees,
        ushort zoomInSlot,
        ushort zoomOutSlot,
        ushort compassSlot,
        ushort pitchSlot)
    {
        Style stackStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(12f, 12f, float.NaN, float.NaN),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderWidth = 1f,
            BorderRadius = Corners.All(8f),
            Overflow = OverflowMode.Clip,
        };

        _ = b.OpenBox(in stackStyle, ownerId.Value, NavGroupStableKey);

        RenderTextButton(ref b, ownerId, ZoomInStableKey, zoomInSlot, "+"u8, "Zoom in", "maplibre-nav-zoom-in", fontSize: 16f, isActive: false);
        RenderDivider(ref b);
        RenderTextButton(ref b, ownerId, ZoomOutStableKey, zoomOutSlot, "\u2212"u8, "Zoom out", "maplibre-nav-zoom-out", fontSize: 16f, isActive: false);
        RenderDivider(ref b);
        RenderCompassButton(ref b, ownerId, CompassStableKey, compassSlot, bearingDegrees);
        RenderDivider(ref b);

        bool is3d = pitchDegrees >= 1.0;
        RenderTextButton(
            ref b,
            ownerId,
            PitchStableKey,
            pitchSlot,
            is3d ? "2D"u8 : "3D"u8,
            is3d ? "Switch to flat 2D view" : "Switch to 3D perspective view",
            "maplibre-nav-pitch",
            fontSize: 11f,
            isActive: is3d);

        b.CloseBox();
    }

    private static void RenderTextButton(
        ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        ushort eventSlot,
        ReadOnlySpan<byte> labelUtf8,
        string ariaLabel,
        string testId,
        float fontSize,
        bool isActive)
    {
        Style btnStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(ButtonSizePt),
            Height = Dimension.Px(ButtonSizePt),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Background = isActive
                ? ColorToken.FromTheme(ThemeColorId.Accent)
                : ColorToken.Transparent,
        };

        uint idx = b.OpenBox(
            in btnStyle,
            ownerId.Value,
            stableKey,
            InteractionFlags.Hoverable | InteractionFlags.Clickable,
            eventSlot);
        if (idx != ElementNode.NoneIndex)
        {
            _ = b.TryAttachCursorStyle(idx, CursorStyle.Pointer);
            b.SetAccessibilityRole(idx, ownerId.Value, stableKey, AccessibilityRole.Button);
            b.SetAccessibilityLabel(idx, ownerId.Value, stableKey, ariaLabel);
            b.SetTestId(idx, ownerId.Value, stableKey, testId);
        }

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = fontSize,
            FontWeight = 700,
            TextColor = isActive
                ? ColorToken.FromHexRgba(0xFFFF_FFFFu)
                : ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in textStyle, labelUtf8);
        b.CloseBox();
    }

    private static void RenderCompassButton(
        ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        ushort eventSlot,
        double bearingDegrees)
    {
        Style btnStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(ButtonSizePt),
            Height = Dimension.Px(ButtonSizePt),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Background = ColorToken.Transparent,
        };

        uint idx = b.OpenBox(
            in btnStyle,
            ownerId.Value,
            stableKey,
            InteractionFlags.Hoverable | InteractionFlags.Clickable,
            eventSlot);
        if (idx != ElementNode.NoneIndex)
        {
            _ = b.TryAttachCursorStyle(idx, CursorStyle.Pointer);
            b.SetAccessibilityRole(idx, ownerId.Value, stableKey, AccessibilityRole.Button);
            b.SetAccessibilityLabel(idx, ownerId.Value, stableKey, "Reset bearing to north");
            b.SetTestId(idx, ownerId.Value, stableKey, "maplibre-nav-compass");
        }

        // Rotating 2-tone compass needle (red tip points geographic North = -Bearing).
        float rad = double.IsFinite(bearingDegrees)
            ? (float)(-bearingDegrees * (Math.PI / 180.0))
            : 0f;
        Style needleHost = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(18f),
            Height = Dimension.Px(18f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };
        VisualEffect rotFx = VisualEffect.Identity with { RotationRadians = rad };
        b.AttachVisualEffect(ref needleHost, in rotFx);
        _ = b.OpenBox(in needleHost);

        Style northHalf = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(5f),
            Height = Dimension.Px(8f),
            Background = ColorToken.FromHexRgba(0xEF44_44FFu),
            BorderRadius = new Corners(3f, 3f, 0.5f, 0.5f),
        };
        _ = b.OpenBox(in northHalf);
        b.CloseBox();

        Style southHalf = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(5f),
            Height = Dimension.Px(8f),
            Margin = new Edges(1f, 0f, 0f, 0f),
            Background = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            BorderRadius = new Corners(0.5f, 0.5f, 3f, 3f),
        };
        _ = b.OpenBox(in southHalf);
        b.CloseBox();

        b.CloseBox(); // needleHost
        b.CloseBox(); // btn
    }

    private static void RenderDivider(ref FrameBuilder b)
    {
        Style divStyle = global::Ravia.Style.Default with
        {
            // A percentage here can size the auto-width stack against the entire map.
            Width = Dimension.Px(ButtonSizePt),
            Height = Dimension.Px(1f),
            Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        _ = b.OpenBox(in divStyle);
        b.CloseBox();
    }
}
