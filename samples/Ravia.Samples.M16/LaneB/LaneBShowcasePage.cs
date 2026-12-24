using Acme.Controls;

namespace Ravia.Samples.M16.LaneB;

/// <summary>
/// Isolated Lane B (<c>B9a</c> — Stylesheet Parser &amp; Resolver) showcase page fitting the
/// <c>904 x 470</c> <see cref="Shared.M16ShowcaseShell"/> body with <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed class LaneBShowcasePage : RaviaComponent
{
    private static readonly Ravia.Style RootColStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        GapRow = 10f,
    };

    private static readonly Ravia.Style HeaderRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        GapColumn = 8f,
    };

    private static readonly Ravia.Style TitleStyle = Ravia.Style.Default with
    {
        FontSize = 15f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style BadgeStyle = Ravia.Style.Default with
    {
        Padding = Edges.Symmetric(vertical: 3f, horizontal: 8f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
        Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
    };

    private static readonly Ravia.Style BadgeTextStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
    };

    private static readonly Ravia.Style ColumnsRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        FlexGrow = 1f,
        GapColumn = 12f,
    };

    private static readonly Ravia.Style CardStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        FlexGrow = 1f,
        FlexBasis = Dimension.Px(0f),
        Padding = Edges.All(12f),
        GapRow = 8f,
        BorderRadius = Corners.All(8f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static readonly Ravia.Style CardHeadingStyle = Ravia.Style.Default with
    {
        FontSize = 13f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style MonoLineStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static readonly Ravia.Style PreviewRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        GapColumn = 8f,
    };

    private static readonly Ravia.Style FooterBarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        Padding = Edges.Symmetric(vertical: 6f, horizontal: 10f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static readonly Ravia.Style FooterTextStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
    };

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider? activeProvider = b.ActiveStyleProvider;
        string systemLabel = activeProvider is not null ? activeProvider.Name : "None (Unstyled)";

        _ = b.OpenCol(in RootColStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        // Header bar
        _ = b.OpenRow(in HeaderRowStyle, stableKey: 10u);
        _ = b.Text(in TitleStyle, "Lane B (B9a) — Incremental .ravia.css Parser, Token Overlay & @apply Resolver"u8, stableKey: 11u);
        _ = b.OpenBox(in BadgeStyle, stableKey: 12u);
        _ = b.Text(in BadgeTextStyle, $"System: {systemLabel}", stableKey: 13u);
        b.CloseBox();
        b.CloseRow();

        // Main 2-column grid (fits 904 x 470 cleanly)
        _ = b.OpenRow(in ColumnsRowStyle, stableKey: 20u);

        // Left card: Grammar & Validation Contract
        _ = b.OpenCol(in CardStyle, stableKey: 30u);
        _ = b.Text(in CardHeadingStyle, "Parsed Grammar & Token Overlay (Styles/*.ravia.css)"u8, stableKey: 31u);
        _ = b.Text(in MonoLineStyle, "Discovery: project-root Styles/*.ravia.css (_RaviaPrepareStylesheets)"u8, stableKey: 32u);
        _ = b.Text(in MonoLineStyle, "@theme overlay: raw root tokens re-resolved per system (Compact: 4px)"u8, stableKey: 33u);
        _ = b.Text(in MonoLineStyle, "@apply engine: r0..r3 utility rank + sm..xl + hover/focus/active/disabled"u8, stableKey: 34u);
        _ = b.Text(in MonoLineStyle, "Multi-channel IR: StyleOverrideMask + NodeLayoutPatch + NodeFxPatch + RTL"u8, stableKey: 35u);
        _ = b.Text(in MonoLineStyle, "Selectors: .class, Target, Alias/Target, .variant, @part, @scope"u8, stableKey: 36u);
        _ = b.Text(in MonoLineStyle, "Diagnostics: RAV090..RAV093, RAV097 cycles, RAV099 64-bit hash check"u8, stableKey: 37u);
        b.CloseCol();

        // Right card: Live Provider-Resolved Button & Effect Previews
        _ = b.OpenCol(in CardStyle, stableKey: 40u);
        _ = b.Text(in CardHeadingStyle, "Live Resolved Targets (Toggle Default / Glass / Compact Above)"u8, stableKey: 41u);

        // Row 1: Default Button + Button.primary
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 42u);
        RenderStyledButtonPreview(ref b, 50u, StyleVariantId.None, StyleOverride.None, "Button (base)"u8);
        RenderStyledButtonPreview(ref b, 52u, M16FakeStyleProviders.PrimaryVariant, StyleOverride.None, "Button.primary"u8);
        b.CloseRow();

        // Row 2: @scope editor + Button.primary + px-5
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 43u);
        using (StyleScopeHandle scope = b.PushStyleScope(M16FakeStyleProviders.EditorScope))
        {
            RenderStyledButtonPreview(ref b, 54u, M16FakeStyleProviders.PrimaryVariant, M16FakeStyleProviders.PaddingX(20f), "@scope editor + px-5"u8);
        }

        // Effect-clear isolation preview (backdrop-glass-none + border-0 keeping shadow-inner)
        StyleOverride clearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
        RenderStyledButtonPreview(ref b, 56u, StyleVariantId.None, in clearGlassAndBorder, "glass-none + border-0"u8);
        b.CloseRow();

        _ = b.Text(in MonoLineStyle, "Dual-generator safe: RaviaStylesheetGenerator suppresses theme duplicates."u8, stableKey: 44u);
        _ = b.Text(in MonoLineStyle, "Incremental cache: unrelated .ravia edits stay Cached (0 .g.cs in B9a)."u8, stableKey: 45u);
        b.CloseCol();

        b.CloseRow();

        // Footer status strip
        _ = b.OpenRow(in FooterBarStyle, stableKey: 60u);
        _ = b.Text(in FooterTextStyle, "Gates: B9a-MF1..MF8 | RS1035-clean | <= 1,000 LOC/file | 0 B GC"u8, stableKey: 61u);
        if (activeProvider is not null)
        {
            _ = b.Text(in FooterTextStyle, $"Provider v{activeProvider.Version}", stableKey: 62u);
        }
        else
        {
            _ = b.Text(in FooterTextStyle, "No Active Provider"u8, stableKey: 62u);
        }
        b.CloseRow();

        b.CloseCol();
    }

    private static void RenderStyledButtonPreview(
        ref FrameBuilder b,
        uint baseKey,
        StyleVariantId variant,
        in StyleOverride localPatch,
        ReadOnlySpan<byte> labelUtf8)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget, variant: variant);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localPatch);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(in btnStyle, componentId: b.OwnerId.Value, stableKey: baseKey);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with
        {
            FontSize = 13f,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: baseKey + 1u);
        b.CloseButton();
    }
}
