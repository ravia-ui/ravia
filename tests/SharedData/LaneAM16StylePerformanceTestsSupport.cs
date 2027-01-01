using Acme.Controls;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneAM16StylePerformanceTests</c> cases, used by more than one suite.</summary>
internal static class LaneAM16StylePerformanceTestsSupport
{
    internal const int LargeControlCount = 1000;

    internal static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    internal static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    internal static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    internal static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;
    internal static readonly StyleClassId PillClass = StyleClassId.FromName("pill");

    internal sealed class ThousandStyledButtonsRoot : RaviaComponent
    {
        public StyleOverride LocalPx5 { get; set; }
        public int Count { get; set; } = LargeControlCount;
        public uint FirstButtonNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            StyleOverride px5 = LocalPx5;
            Ravia.Style rootCol = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(320f),
                Height = Dimension.Px(240f),
                Background = ColorToken.FromHexRgba(0x101828FFu),
            };
            _ = b.OpenCol(in rootCol, componentId: b.OwnerId.Value, stableKey: 1u);
            for (int i = 0; i < Count; i++)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(
                    ButtonTarget,
                    variant: (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in px5);
                Ravia.Style st = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
                uint idx = b.OpenButton(in st, componentId: b.OwnerId.Value, stableKey: (uint)(i + 10));
                if (i == 0)
                {
                    FirstButtonNodeIndex = idx;
                }

                b.ApplyStyleChannels(idx, in resolved);
                b.CloseButton();
            }

            b.CloseCol();
        }
    }

    internal static ImmutableStyleProvider CreateGlassImmutableProvider()
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

        StyleOverride buttonBase = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithMinHeight(Dimension.Px(32f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in buttonBase),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x3B82F640u))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in glassSurface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(8f)),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
                new(PillClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(999f))),
            ]);
    }

    internal static ImmutableStyleProvider CreateCompactImmutableProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f).WithWidth(Dimension.Px(120f)).WithMinHeight(Dimension.Px(28f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(2f, 6f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(13f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(4f)),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
                new(PillClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(999f))),
            ]);
    }
}
