using Ravia.Host;

namespace Ravia.Samples.M0;

/// <summary>
/// Hand-written 20-node Flexbox walking skeleton proving 0-GC UTF-8 arena formatting,
/// analytic SDF drop shadows, 1px hairline borders, hierarchical clipping, and O(1) theme swaps.
/// </summary>
internal sealed class M0ShowcaseScene : IRaviaScene
{
    private int _renderedFrames;
    private bool _darkTheme = true;

    /// <inheritdoc />
    public ThemePalette InitialPalette => ThemePalettes.Dark;

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
    {
        if (key == KeyCode.T)
        {
            _darkTheme = !_darkTheme;
            // O(1) uniform buffer swap: redraws in 1 frame with zero Flexbox relayout.
            invalidation.SwapThemePalette(_darkTheme ? ThemePalettes.Dark : ThemePalettes.Light);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public void Render(ref FrameBuilder b, ViewportMetrics viewport)
    {
        _renderedFrames++;

        // Node 1: Root full-window column container (OpenCol forces Style.Direction = Column)
        b.OpenCol(StyleRoot());
        {
            // Nodes 2–5: Top header bar (brand title + flexible spacer + live DPI/frame badge)
            b.OpenRow(StyleHeaderBar());
            b.Text(StyleTitle(), "Ravia UI · M0 Direct Metal Skeleton"u8);
            b.Box(StyleSpacer());
            b.Text(StyleBadge(), $"Scale {viewport.DpiScale:F2}x · Frame #{_renderedFrames}");
            b.CloseRow();

            // Nodes 6–17: Three metric cards with analytic SDF drop shadows, rounded corners, & hairline 1px borders
            b.OpenRow(StyleCardRow());
            RenderMetricCard(ref b, "Resident Footprint"u8, "< 35 MB"u8, "NativeAOT + 4 MB FrameArena"u8);
            RenderMetricCard(ref b, "Managed Heap / Frame"u8, "0 Bytes"u8, "UTF-8 Arena InterpolatedHandler"u8);
            RenderMetricCard(ref b, "GPU Render Pass"u8, "120 Hz · 1 Pass"u8, "SDF Quads + Shadows + Glyph Atlas"u8);
            b.CloseRow();

            // Nodes 18–20: Footer status bar with live viewport dimensions
            b.OpenRow(StyleFooterBar());
            b.Box(StyleStatusDot());
            b.Text(StyleFooterText(), $"Viewport {viewport.LogicalWidth:F0}x{viewport.LogicalHeight:F0} pt · Press [T] for O(1) Light/Dark palette swap");
            b.CloseRow();
        }
        b.CloseCol();
    }

    private static void RenderMetricCard(
        ref FrameBuilder b,
        ReadOnlySpan<byte> labelUtf8,
        ReadOnlySpan<byte> valueUtf8,
        ReadOnlySpan<byte> detailUtf8)
    {
        b.OpenCol(StyleCard());
        b.Text(StyleCardLabel(), labelUtf8);
        b.Text(StyleCardValue(), valueUtf8);
        b.Text(StyleCardDetail(), detailUtf8);
        b.CloseCol();
    }

    // Pure static style methods (establishing M1 Hot Reload convention from Day 1 — never static readonly fields).
    private static Style StyleRoot() => Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        Padding = Edges.All(24f),
        GapRow = 20f,
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static Style StyleHeaderBar() => Style.Default with
    {
        Width = Dimension.Percent(100f),
        Padding = Edges.Symmetric(14f, 18f),
        AlignItems = AlignItems.Center,
        GapColumn = 12f,
        BorderRadius = Corners.All(12f),
        BorderWidth = 1f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
    };

    private static Style StyleTitle() => Style.Default with
    {
        FontSize = 20f,
        FontWeight = 700,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static Style StyleSpacer() => Style.Default with
    {
        FlexGrow = 1f,
    };

    private static Style StyleBadge() => Style.Default with
    {
        Padding = Edges.Symmetric(6f, 12f),
        BorderRadius = Corners.All(999f),
        BorderWidth = 1f,
        FontSize = 13f,
        FontWeight = 600,
        Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
        TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
    };

    private static Style StyleCardRow() => Style.Default with
    {
        Width = Dimension.Percent(100f),
        FlexGrow = 1f,
        GapColumn = 18f,
        AlignItems = AlignItems.Stretch,
    };

    private static Style StyleCard() => Style.Default with
    {
        FlexGrow = 1f,
        FlexBasis = Dimension.Px(0f),
        Padding = Edges.All(20f),
        GapRow = 10f,
        Overflow = OverflowMode.Clip,
        BorderRadius = Corners.All(14f),
        BorderWidth = 1f,
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        ShadowOffsetX = 0f,
        ShadowOffsetY = 8f,
        ShadowBlur = 20f,
        ShadowSpread = 0f,
        ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
    };

    private static Style StyleCardLabel() => Style.Default with
    {
        FontSize = 13f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static Style StyleCardValue() => Style.Default with
    {
        FontSize = 28f,
        FontWeight = 700,
        TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
    };

    private static Style StyleCardDetail() => Style.Default with
    {
        FontSize = 13f,
        FontWeight = 400,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
    };

    private static Style StyleFooterBar() => Style.Default with
    {
        Width = Dimension.Percent(100f),
        Padding = Edges.Symmetric(12f, 16f),
        AlignItems = AlignItems.Center,
        GapColumn = 10f,
        BorderRadius = Corners.All(10f),
        BorderWidth = 1f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
    };

    private static Style StyleStatusDot() => Style.Default with
    {
        Width = Dimension.Px(10f),
        Height = Dimension.Px(10f),
        BorderRadius = Corners.All(5f),
        Background = ColorToken.FromTheme(ThemeColorId.StatusSuccess),
    };

    private static Style StyleFooterText() => Style.Default with
    {
        FontSize = 13f,
        FontWeight = 500,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };
}
