using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Zero-GC projected GPS accuracy ring and directional compass heading puck rendered as native
/// <c>.ravia</c> primitives over <see cref="MapLibreView"/> (0 B steady-state GC, automatic globe
/// far-hemisphere occlusion via <see cref="MapViewportSnapshot.TryProject"/>).
/// </summary>
internal static class MapLibreHeadingPuck
{
    private const float PuckDiameterPt = 16f;
    private const float ArrowContainerPt = 28f;
    private const float MinAccuracyDiameterPt = 24f;
    private const float MaxAccuracyDiameterPt = 160f;

    internal static void Render(
        ref FrameBuilder b,
        in MapViewportSnapshot viewport,
        in MapLocationFix fix,
        double mapBearingDegrees)
    {
        if (!viewport.HasSettledSize || !fix.Position.IsFinite)
        {
            return;
        }

        if (!viewport.TryProject(fix.Position.Latitude, fix.Position.Longitude, out float px, out float py))
        {
            return;
        }

        const float Cull = 96f;
        if (px < -Cull || px > viewport.Width + Cull || py < -Cull || py > viewport.Height + Cull)
        {
            return;
        }

        // 1. Optional horizontal accuracy ring scaled via frame-matched MetersPerPixelAt.
        if (fix.AccuracyMeters is double accMeters && double.IsFinite(accMeters) && accMeters > 0.0)
        {
            double mpp = viewport.CustomProjector is not null
                ? viewport.CustomProjector.MetersPerPixelAt(fix.Position.Latitude)
                : WebMercatorProjection.MetersPerLogicalPixel(fix.Position.Latitude, viewport.Zoom, viewport.TileSize);

            if (double.IsFinite(mpp) && mpp > 1e-6)
            {
                float diameter = (float)Math.Clamp((accMeters * 2.0) / mpp, MinAccuracyDiameterPt, MaxAccuracyDiameterPt);
                float radius = diameter * 0.5f;
                Style ringStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                    Width = Dimension.Px(diameter),
                    Height = Dimension.Px(diameter),
                    BorderRadius = Corners.All(radius),
                    Background = ColorToken.FromHexRgba(0x2563_EB33u), // translucent blue halo
                    BorderColor = ColorToken.FromHexRgba(0x2563_EB88u),
                    BorderWidth = 1f,
                };
                VisualEffect ringFx = VisualEffect.Identity with
                {
                    TranslateX = px - radius,
                    TranslateY = py - radius,
                };
                b.AttachVisualEffect(ref ringStyle, in ringFx);
                _ = b.OpenBox(in ringStyle);
                b.CloseBox();
            }
        }

        // 2. Optional directional compass heading indicator rotated relative to map bearing.
        if (fix.HeadingDegrees is double headingDeg && double.IsFinite(headingDeg))
        {
            float relRad = (float)((headingDeg - mapBearingDegrees) * (Math.PI / 180.0));
            float halfArrow = ArrowContainerPt * 0.5f;
            Style arrowHostStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                Width = Dimension.Px(ArrowContainerPt),
                Height = Dimension.Px(ArrowContainerPt),
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.FlexStart,
            };
            VisualEffect arrowFx = VisualEffect.Identity with
            {
                TranslateX = px - halfArrow,
                TranslateY = py - halfArrow,
                RotationRadians = relRad,
            };
            b.AttachVisualEffect(ref arrowHostStyle, in arrowFx);
            _ = b.OpenBox(in arrowHostStyle);

            Style tipStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(6f),
                Height = Dimension.Px(8f),
                BorderRadius = new Corners(3f, 3f, 1f, 1f),
                Background = ColorToken.FromHexRgba(0x2563_EBFFu),
            };
            _ = b.OpenBox(in tipStyle);
            b.CloseBox();
            b.CloseBox();
        }

        // 3. Crisp center GPS dot with white halo.
        float halfPuck = PuckDiameterPt * 0.5f;
        Style dotStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Width = Dimension.Px(PuckDiameterPt),
            Height = Dimension.Px(PuckDiameterPt),
            BorderRadius = Corners.All(halfPuck),
            Background = ColorToken.FromHexRgba(0x2563_EBFFu),
            BorderColor = ColorToken.FromHexRgba(0xFFFF_FFFFu),
            BorderWidth = 2.5f,
        };
        VisualEffect dotFx = VisualEffect.Identity with
        {
            TranslateX = px - halfPuck,
            TranslateY = py - halfPuck,
        };
        b.AttachVisualEffect(ref dotStyle, in dotFx);
        _ = b.OpenBox(in dotStyle);
        b.CloseBox();
    }
}
