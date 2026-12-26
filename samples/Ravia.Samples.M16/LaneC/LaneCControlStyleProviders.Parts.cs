using Acme.Controls;
using Ravia.Controls;

namespace Ravia.Samples.M16.LaneC;

public static partial class LaneCControlStyleProviders
{
    private static StyleRuleEntry PartRule(
        StyleTargetId target,
        StylePartId part,
        in StyleOverride patch,
        StyleScopeId scope = default,
        StyleVariantId variant = default,
        StyleConditionBucket state = StyleConditionBucket.Base,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None) =>
        new(new StyleRuleLookupKey(target, part, scope, variant, state, breakpoint), in patch);

    private static StyleRuleEntry[] ConcatRules(StyleRuleEntry[] baseRules, StyleRuleEntry[] partRules)
    {
        var merged = new StyleRuleEntry[baseRules.Length + partRules.Length];
        Array.Copy(baseRules, 0, merged, 0, baseRules.Length);
        Array.Copy(partRules, 0, merged, baseRules.Length, partRules.Length);
        return merged;
    }

    private static StyleRuleEntry[] BuildDefaultPartRules()
    {
        StyleOverride track = StyleOverride.Empty
            .WithHeight(Dimension.Px(4f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.BorderStrong))
            .WithBorderRadius(Corners.All(2f));
        StyleOverride fill = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(2f));
        StyleOverride thumb = StyleOverride.Empty
            .WithWidth(Dimension.Px(20f))
            .WithHeight(Dimension.Px(20f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderWidth(2f);
        StyleOverride editorThumb = StyleOverride.Empty
            .WithWidth(Dimension.Px(18f))
            .WithHeight(Dimension.Px(18f))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent));

        StyleOverride stepperHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));
        StyleOverride gridHeader = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        StyleOverride gridCell = StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        StyleOverride treeRow = StyleOverride.Empty.WithBorderRadius(Corners.All(6f));
        StyleOverride treeToggleHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride treeLabel = StyleOverride.Empty.WithFontSize(13f);

        StyleOverride knobRoot = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(Corners.All(8f));
        StyleOverride knobDial = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));
        StyleOverride knobIndicator = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride editorKnobDial = StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent));

        StyleOverride meterRoot = StyleOverride.Empty
            .WithWidth(Dimension.Px(120f))
            .WithBorderRadius(Corners.All(6f));
        StyleOverride meterFill = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        return
        [
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, in track),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderFill, in fill),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, in thumb),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, in editorThumb, scope: M16FakeStyleProviders.EditorScope),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, in stepperHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, in stepperHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader, in gridHeader),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell, in gridCell),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, in treeRow),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewToggle, in treeToggleHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewLabel, in treeLabel),
            Rule(CustomKnob.TargetId, in knobRoot),
            PartRule(CustomKnob.TargetId, CustomKnob.DialPart, in knobDial),
            PartRule(CustomKnob.TargetId, CustomKnob.IndicatorPart, in knobIndicator),
            PartRule(CustomKnob.TargetId, CustomKnob.DialPart, in editorKnobDial, scope: M16FakeStyleProviders.EditorScope),
            Rule(M16FakeStyleProviders.AcmeMeterTarget, in meterRoot),
            PartRule(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart, in meterFill),
        ];
    }

    private static StyleRuleEntry[] BuildGlassPartRules()
    {
        StyleOverride track = StyleOverride.Empty
            .WithHeight(Dimension.Px(6f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderRadius(Corners.All(999f));
        StyleOverride fill = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(999f));
        StyleOverride thumb = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty
                .WithWidth(Dimension.Px(22f))
                .WithHeight(Dimension.Px(22f))
                .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
                .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
                .WithBorderWidth(2f)
                .WithBorderRadius(Corners.All(999f)));
        StyleOverride editorTrack = StyleOverride.Empty.WithHeight(Dimension.Px(4f));
        StyleOverride editorThumb = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty
                .WithWidth(Dimension.Px(18f))
                .WithHeight(Dimension.Px(18f))
                .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
                .WithBorderRadius(Corners.All(999f)));

        StyleOverride nfInput = StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride nfStepper = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderRadius(Corners.All(6f));
        StyleOverride nfStepperHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));

        StyleOverride gridHeader = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty
                .WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.SurfaceElevated, 36))
                .WithBorderRadius(Corners.Zero));
        StyleOverride gridRow = StyleOverride.Empty.WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 24));
        StyleOverride gridCell = StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

        StyleOverride treeRow = StyleOverride.Empty
            .WithBorderRadius(Corners.All(8f))
            .WithPadding(Edges.Symmetric(4f, 10f));
        StyleOverride treeRowHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));
        StyleOverride treeToggle = StyleOverride.Empty.WithBorderRadius(Corners.All(6f));
        StyleOverride treeToggleHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride treeLabel = StyleOverride.Empty.WithFontSize(14f);

        StyleOverride knobRoot = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty.WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26)));
        StyleOverride knobDial = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty
                .WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.SurfaceElevated, 36))
                .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
                .WithBorderRadius(Corners.All(999f)));
        StyleOverride knobIndicator = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride editorKnobDial = StyleOverride.Empty.WithBorderWidth(2f);

        // Read-only Acme/Meter calls ApplyStyleChannels directly (ApplyNodeEffectPatch runs before ApplyNodeFxPatch),
        // so pair BackdropBlur with explicit BackdropFallbackColor so reduced-transparency fallback is always attached.
        StyleOverride meterRoot = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty
                .WithWidth(Dimension.Px(120f))
                .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
                .WithBorderRadius(Corners.All(999f))
                .WithBackdropBlur(6f)
                .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), forceSolid: false));
        StyleOverride meterFill = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(999f))
            .WithBackdropBlur(4f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Accent), forceSolid: false);
        StyleOverride editorMeterFill = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));

        return
        [
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, in track),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderFill, in fill),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, in thumb),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, in editorTrack, scope: M16FakeStyleProviders.EditorScope),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, in editorThumb, scope: M16FakeStyleProviders.EditorScope),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldInput, in nfInput),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, in nfStepper),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, in nfStepper),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, in nfStepperHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, in nfStepperHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader, in gridHeader),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow, in gridRow),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell, in gridCell),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, in treeRow),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, in treeRowHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewToggle, in treeToggle),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewToggle, in treeToggleHover, state: StyleConditionBucket.Hover),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewLabel, in treeLabel),
            Rule(CustomKnob.TargetId, in knobRoot),
            PartRule(CustomKnob.TargetId, CustomKnob.DialPart, in knobDial),
            PartRule(CustomKnob.TargetId, CustomKnob.IndicatorPart, in knobIndicator),
            PartRule(CustomKnob.TargetId, CustomKnob.DialPart, in editorKnobDial, scope: M16FakeStyleProviders.EditorScope),
            Rule(M16FakeStyleProviders.AcmeMeterTarget, in meterRoot),
            PartRule(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart, in meterFill),
            PartRule(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart, in editorMeterFill, scope: M16FakeStyleProviders.EditorScope),
        ];
    }

    private static StyleRuleEntry[] BuildCompactPartRules()
    {
        StyleOverride track = StyleOverride.Empty
            .WithHeight(Dimension.Px(3f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.BorderStrong))
            .WithBorderRadius(Corners.All(2f));
        StyleOverride fill = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(2f));
        StyleOverride thumb = StyleOverride.Empty
            .WithWidth(Dimension.Px(16f))
            .WithHeight(Dimension.Px(16f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderWidth(2f);
        StyleOverride editorTrack = StyleOverride.Empty.WithHeight(Dimension.Px(2f));

        StyleOverride nfInput = StyleOverride.Empty.WithFontSize(13f);
        StyleOverride nfStepper = StyleOverride.Empty.WithBorderRadius(Corners.All(4f));
        StyleOverride gridHeader = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride gridCell = StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        StyleOverride treeRow = StyleOverride.Empty
            .WithBorderRadius(Corners.All(4f))
            .WithPadding(Edges.Symmetric(2f, 6f));
        StyleOverride treeLabel = StyleOverride.Empty.WithFontSize(12f);

        StyleOverride knobRoot = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(Corners.All(4f));
        StyleOverride knobDial = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));
        StyleOverride knobIndicator = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        StyleOverride meterRoot = StyleOverride.Empty
            .WithWidth(Dimension.Px(104f))
            .WithBorderRadius(Corners.All(3f));
        StyleOverride meterFill = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        return
        [
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, in track),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderFill, in fill),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, in thumb),
            PartRule(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, in editorTrack, scope: M16FakeStyleProviders.EditorScope),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldInput, in nfInput),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, in nfStepper),
            PartRule(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, in nfStepper),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader, in gridHeader),
            PartRule(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell, in gridCell),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, in treeRow),
            PartRule(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewLabel, in treeLabel),
            Rule(CustomKnob.TargetId, in knobRoot),
            PartRule(CustomKnob.TargetId, CustomKnob.DialPart, in knobDial),
            PartRule(CustomKnob.TargetId, CustomKnob.IndicatorPart, in knobIndicator),
            Rule(M16FakeStyleProviders.AcmeMeterTarget, in meterRoot),
            PartRule(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart, in meterFill),
        ];
    }
}
