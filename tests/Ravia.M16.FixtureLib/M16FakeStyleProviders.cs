using Ravia;

namespace Acme.Controls;

/// <summary>
/// Frozen zero-GC <see cref="IStyleProvider"/> fixtures (<c>Default</c>, <c>Glass</c>, <c>Compact</c>)
/// faithfully implementing the <c>doc/roadmap/design/m16/{stylesheet-language,style-resolution}.md</c>
/// oracle for <c>M16.0</c>, Wave <c>9A</c>–<c>9B</c> parallel lanes, and the Design System Playground.
/// </summary>
public static class M16FakeStyleProviders
{
    public static readonly DesignSystemId DefaultId = DesignSystemId.Default;
    public static readonly DesignSystemId GlassId = DesignSystemId.FromName("Glass");
    public static readonly DesignSystemId CompactId = DesignSystemId.FromName("Compact");

    public static readonly StyleTargetId ButtonTarget = StyleTargetId.ForPrimitive("Button");
    public static readonly StyleTargetId TextTarget = StyleTargetId.ForPrimitive("Text");
    public static readonly StyleTargetId BoxTarget = StyleTargetId.ForPrimitive("Box");
    public static readonly StyleTargetId SliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
    public static readonly StyleTargetId PanelTarget = Panel.PanelTargetId;
    public static readonly StyleTargetId ToolbarTarget = Toolbar.ToolbarTargetId;
    public static readonly StyleTargetId AcmeButtonTarget = Button.ButtonTargetId;
    public static readonly StyleTargetId AcmeMeterTarget = Meter.MeterTargetId;

    public static readonly StylePartId SliderThumbPart = StylePartId.FromName("thumb");
    public static readonly StylePartId MeterFillPart = Meter.FillPartId;

    public static readonly StyleScopeId EditorScope = StyleScopeId.FromName("editor");
    public static readonly StyleVariantId PrimaryVariant = StyleVariantId.FromName("primary");
    public static readonly StyleClassId SurfaceClass = StyleClassId.FromName("surface");

    public static IStyleProvider Default { get; } = new DefaultFixtureProvider();
    public static IStyleProvider Glass { get; } = new GlassFixtureProvider();
    public static IStyleProvider Compact { get; } = new CompactFixtureProvider();

    public static IStyleProvider[] All { get; } = [Default, Glass, Compact];

    /// <summary>Helper constructing an explicit horizontal-only padding <see cref="StyleOverride"/> (<c>px-*</c>) preserving vertical edges.</summary>
    public static StyleOverride PaddingX(float px)
    {
        Ravia.Style values = Ravia.Style.Default with { Padding = new Edges(0f, px, 0f, px) };
        return new StyleOverride(in values, StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight);
    }

    /// <summary>Helper constructing an explicit vertical-only padding <see cref="StyleOverride"/> (<c>py-*</c>) preserving horizontal edges.</summary>
    public static StyleOverride PaddingY(float px)
    {
        Ravia.Style values = Ravia.Style.Default with { Padding = new Edges(px, 0f, px, 0f) };
        return new StyleOverride(in values, StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingBottom);
    }

    /// <summary>Helper constructing an explicit 2-axis padding <see cref="StyleOverride"/> (<c>padding: v h</c>).</summary>
    public static StyleOverride PaddingSymmetric(float verticalPx, float horizontalPx)
    {
        Ravia.Style values = Ravia.Style.Default with { Padding = Edges.Symmetric(verticalPx, horizontalPx) };
        return new StyleOverride(in values, StyleOverrideMask.PaddingAll);
    }

    private static readonly StyleOverride GlassSurfacePatch = StyleOverride.Empty
        .WithLiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f, dispersion: 0.12f, fresnelIntensity: 0.45f)
        .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
        .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface)) // without glass, white would hide light text
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

    private static bool IsKnownTarget(StyleTargetId target) =>
        target == ButtonTarget ||
        target == TextTarget ||
        target == PanelTarget ||
        target == ToolbarTarget ||
        target == SliderTarget ||
        target == AcmeButtonTarget ||
        target == AcmeMeterTarget;

    private sealed class DefaultFixtureProvider : IStyleProvider
    {
        private static readonly StyleOverride SurfacePatch = StyleOverride.Empty
            .WithBorderWidth(1f)
            .WithBorderRadius(Corners.All(8f));

        private static readonly StyleOverride ButtonBase = StyleOverride.Merge(
            PaddingSymmetric(8f, 16f),
            StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        private static readonly StyleOverride ButtonPrimary = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        private static readonly StyleOverride EditorButton = PaddingSymmetric(6f, 12f);

        private static readonly StyleOverride TextBase = StyleOverride.Empty.WithFontSize(14f);

        private static readonly StyleOverride ToolbarBase = StyleOverride.Empty.WithGap(8f);

        private static readonly StyleOverride AcmeButtonBase = StyleOverride.Merge(
            PaddingSymmetric(8f, 16f),
            StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Surface)));

        private static readonly StyleOverride MeterBase = StyleOverride.Empty.WithWidth(Dimension.Px(120f));
        private static readonly StyleOverride MeterFill = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        public DesignSystemId Id => DefaultId;
        public string Name => "Default";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => IsKnownTarget(target);
        public bool HasPublicClass(StyleClassId classId) => classId == SurfaceClass;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.State != StyleConditionBucket.Base || key.Breakpoint != StyleBreakpointBucket.None)
            {
                return false;
            }

            if (key.Target == ButtonTarget && key.Part == StylePartId.None)
            {
                if (key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                {
                    target = StyleOverride.Merge(in target, in ButtonBase);
                    impact |= StyleImpact.Layout | StyleImpact.Paint;
                    return true;
                }

                if (key.Scope == EditorScope && key.Variant == StyleVariantId.None)
                {
                    target = StyleOverride.Merge(in target, in EditorButton);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == StyleScopeId.None && key.Variant == PrimaryVariant)
                {
                    target = StyleOverride.Merge(in target, in ButtonPrimary);
                    impact |= StyleImpact.Paint;
                    return true;
                }
            }
            else if (key.Target == TextTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in TextBase);
                impact |= StyleImpact.Metrics | StyleImpact.Layout;
                return true;
            }
            else if (key.Target == PanelTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in SurfacePatch);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }
            else if (key.Target == ToolbarTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in ToolbarBase);
                impact |= StyleImpact.Layout;
                return true;
            }
            else if (key.Target == AcmeButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in AcmeButtonBase);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }
            else if (key.Target == AcmeMeterTarget && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                if (key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in MeterBase);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Part == MeterFillPart)
                {
                    target = StyleOverride.Merge(in target, in MeterFill);
                    impact |= StyleImpact.Paint;
                    return true;
                }
            }

            return false;
        }

        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact)
        {
            if (classId == SurfaceClass && state == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in SurfacePatch);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }

            return false;
        }

        private static bool IsDefaultButtonBase(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None;

        private static bool IsDefaultButtonEditor(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == EditorScope && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None;

        private static bool IsDefaultButtonPrimary(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == PrimaryVariant && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None;

        public bool TryGetDebugMetadata(in StyleRuleLookupKey key, out StyleRuleDebugInfo info)
        {
            if (IsDefaultButtonEditor(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.Scope, key.State, key.Breakpoint, "Styles/Default.ravia.css", 7, 1, "@scope editor { Button }");
                return true;
            }

            if (IsDefaultButtonPrimary(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.Variant, key.State, key.Breakpoint, "Styles/Default.ravia.css", 3, 1, "Button.primary");
                return true;
            }

            if (IsDefaultButtonBase(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.GlobalBase, key.State, key.Breakpoint, "Styles/Default.ravia.css", 2, 1, "Button");
                return true;
            }

            info = default;
            return false;
        }
    }

    private sealed class GlassFixtureProvider : IStyleProvider
    {
        private static readonly StyleOverride ButtonBase = StyleOverride.Merge(
            GlassSurfacePatch,
            StyleOverride.Merge(
                PaddingSymmetric(8f, 16f),
                StyleOverride.Empty
                    .WithBorderRadius(Corners.All(12f))
                    .WithMinWidth(Dimension.Px(96f))
                    .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))));

        private static readonly StyleOverride ButtonHover = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));

        private static readonly StyleOverride ButtonPrimary = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        private static readonly StyleOverride EditorButton = PaddingSymmetric(4f, 8f);

        private static readonly StyleOverride TextBase = StyleOverride.Empty.WithFontSize(14f);

        private static readonly StyleOverride PanelBase = StyleOverride.Merge(
            GlassSurfacePatch,
            StyleOverride.Empty.WithPadding(Edges.All(16f)));

        private static readonly StyleOverride ToolbarBase = StyleOverride.Merge(
            GlassSurfacePatch,
            StyleOverride.Empty.WithGap(8f));

        private static readonly StyleOverride SliderThumb = StyleOverride.Empty
            .WithBorderRadius(Corners.All(9999f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        private static readonly StyleOverride AcmeButtonBase = StyleOverride.Merge(
            GlassSurfacePatch,
            PaddingSymmetric(8f, 16f));

        private static readonly StyleOverride MeterBase = StyleOverride.Empty.WithWidth(Dimension.Px(120f));
        private static readonly StyleOverride MeterFill = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        public DesignSystemId Id => GlassId;
        public string Name => "Glass";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => IsKnownTarget(target);
        public bool HasPublicClass(StyleClassId classId) => classId == SurfaceClass;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Breakpoint != StyleBreakpointBucket.None)
            {
                return false;
            }

            if (key.Target == ButtonTarget && key.Part == StylePartId.None)
            {
                if (key.State == StyleConditionBucket.Hover && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                {
                    target = StyleOverride.Merge(in target, in ButtonHover);
                    impact |= StyleImpact.Paint;
                    return true;
                }

                if (key.State == StyleConditionBucket.Base)
                {
                    if (key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                    {
                        target = StyleOverride.Merge(in target, in ButtonBase);
                        impact |= StyleImpact.Layout | StyleImpact.Paint;
                        return true;
                    }

                    if (key.Scope == EditorScope && key.Variant == StyleVariantId.None)
                    {
                        target = StyleOverride.Merge(in target, in EditorButton);
                        impact |= StyleImpact.Layout;
                        return true;
                    }

                    if (key.Scope == StyleScopeId.None && key.Variant == PrimaryVariant)
                    {
                        target = StyleOverride.Merge(in target, in ButtonPrimary);
                        impact |= StyleImpact.Paint;
                        return true;
                    }
                }
            }
            else if (key.State == StyleConditionBucket.Base && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                if (key.Target == TextTarget && key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in TextBase);
                    impact |= StyleImpact.Metrics | StyleImpact.Layout;
                    return true;
                }

                if (key.Target == PanelTarget && key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in PanelBase);
                    impact |= StyleImpact.Layout | StyleImpact.Paint;
                    return true;
                }

                if (key.Target == ToolbarTarget && key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in ToolbarBase);
                    impact |= StyleImpact.Layout | StyleImpact.Paint;
                    return true;
                }

                if (key.Target == SliderTarget && key.Part == SliderThumbPart)
                {
                    target = StyleOverride.Merge(in target, in SliderThumb);
                    impact |= StyleImpact.Paint;
                    return true;
                }

                if (key.Target == AcmeButtonTarget && key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in AcmeButtonBase);
                    impact |= StyleImpact.Layout | StyleImpact.Paint;
                    return true;
                }

                if (key.Target == AcmeMeterTarget)
                {
                    if (key.Part == StylePartId.None)
                    {
                        target = StyleOverride.Merge(in target, in MeterBase);
                        impact |= StyleImpact.Layout;
                        return true;
                    }

                    if (key.Part == MeterFillPart)
                    {
                        target = StyleOverride.Merge(in target, in MeterFill);
                        impact |= StyleImpact.Paint;
                        return true;
                    }
                }
            }

            return false;
        }

        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact)
        {
            if (classId == SurfaceClass && state == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in GlassSurfacePatch);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }

            return false;
        }

        private static bool IsGlassButtonHover(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Hover && key.Breakpoint == StyleBreakpointBucket.None;

        private static bool IsGlassButtonEditor(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == EditorScope && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None;

        private static bool IsGlassButtonBase(in StyleRuleLookupKey key) =>
            key.Target == ButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None;

        public bool TryGetDebugMetadata(in StyleRuleLookupKey key, out StyleRuleDebugInfo info)
        {
            if (IsGlassButtonHover(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.GlobalBase, key.State, key.Breakpoint, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/80; }");
                return true;
            }

            if (IsGlassButtonEditor(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.Scope, key.State, key.Breakpoint, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }");
                return true;
            }

            if (IsGlassButtonBase(in key))
            {
                info = new StyleRuleDebugInfo(StyleOrigin.GlobalBase, key.State, key.Breakpoint, "Styles/Glass.ravia.css", 8, 1, "Button");
                return true;
            }

            info = default;
            return false;
        }
    }

    private sealed class CompactFixtureProvider : IStyleProvider
    {
        private static readonly StyleOverride SurfacePatch = StyleOverride.Empty.WithBorderWidth(0f);

        private static readonly StyleOverride ButtonBase = StyleOverride.Merge(
            PaddingSymmetric(4f, 8f),
            StyleOverride.Empty
                .WithWidth(Dimension.Px(120f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        private static readonly StyleOverride ButtonPrimary = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        private static readonly StyleOverride EditorButton = PaddingSymmetric(2f, 6f);

        private static readonly StyleOverride TextBase = StyleOverride.Empty.WithFontSize(13f);

        private static readonly StyleOverride ToolbarBase = StyleOverride.Empty.WithGap(4f);

        private static readonly StyleOverride AcmeButtonBase = PaddingSymmetric(4f, 8f);

        private static readonly StyleOverride MeterBase = StyleOverride.Empty.WithWidth(Dimension.Px(100f));
        private static readonly StyleOverride MeterFill = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        public DesignSystemId Id => CompactId;
        public string Name => "Compact";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => IsKnownTarget(target);
        public bool HasPublicClass(StyleClassId classId) => classId == SurfaceClass;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.State != StyleConditionBucket.Base || key.Breakpoint != StyleBreakpointBucket.None)
            {
                return false;
            }

            if (key.Target == ButtonTarget && key.Part == StylePartId.None)
            {
                if (key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
                {
                    target = StyleOverride.Merge(in target, in ButtonBase);
                    impact |= StyleImpact.Layout | StyleImpact.Paint;
                    return true;
                }

                if (key.Scope == EditorScope && key.Variant == StyleVariantId.None)
                {
                    target = StyleOverride.Merge(in target, in EditorButton);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Scope == StyleScopeId.None && key.Variant == PrimaryVariant)
                {
                    target = StyleOverride.Merge(in target, in ButtonPrimary);
                    impact |= StyleImpact.Paint;
                    return true;
                }
            }
            else if (key.Target == TextTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in TextBase);
                impact |= StyleImpact.Metrics | StyleImpact.Layout;
                return true;
            }
            else if (key.Target == PanelTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in SurfacePatch);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }
            else if (key.Target == ToolbarTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in ToolbarBase);
                impact |= StyleImpact.Layout;
                return true;
            }
            else if (key.Target == AcmeButtonTarget && key.Part == StylePartId.None && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                target = StyleOverride.Merge(in target, in AcmeButtonBase);
                impact |= StyleImpact.Layout;
                return true;
            }
            else if (key.Target == AcmeMeterTarget && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None)
            {
                if (key.Part == StylePartId.None)
                {
                    target = StyleOverride.Merge(in target, in MeterBase);
                    impact |= StyleImpact.Layout;
                    return true;
                }

                if (key.Part == MeterFillPart)
                {
                    target = StyleOverride.Merge(in target, in MeterFill);
                    impact |= StyleImpact.Paint;
                    return true;
                }
            }

            return false;
        }

        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact)
        {
            if (classId == SurfaceClass && state == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in SurfacePatch);
                impact |= StyleImpact.Layout | StyleImpact.Paint;
                return true;
            }

            return false;
        }
    }
}
