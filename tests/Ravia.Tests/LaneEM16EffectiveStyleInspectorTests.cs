using System.Text.Json;
using Acme.Controls;
using Ravia.Diagnostics;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 9C Lane E (<c>E9a</c> / <c>M16i</c>) blocking tests for <see cref="EffectiveStyleInspector"/>,
/// <see cref="TailwindStylePatchParser"/> M13 FX tokens, discarded layers, <c>Unstyled</c> stripping,
/// lazy <see cref="StyleRuleDebugInfo"/> (including Release missing-metadata handling), forced safety
/// adjustments, and bit-identical parity with <see cref="ComponentStyleContext"/> &amp; <see cref="StyleResolver"/>.
/// </summary>
public sealed class LaneEM16EffectiveStyleInspectorTests
{
    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleTargetId MeterTarget = M16FakeStyleProviders.AcmeMeterTarget;
    private static readonly StylePartId MeterFillPart = M16FakeStyleProviders.MeterFillPart;
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleScopeId SidebarScope = StyleScopeId.FromName("sidebar");
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;

    // -------------------------------------------------------------------------
    // E9a-MF1: T2 Oracle Cascade, M13 Token Order & Lossless Clears
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF1_GlassEditorPrimaryPx5_PreservesVerticalPaddingAndTracksDiscardedLayers()
    {
        ImmutableStyleProvider glass = CreateDebugGlassProvider();
        StyleScopeChain scopes = StyleScopeChain.Empty.Push(EditorScope);
        EffectiveStyleNameTable names = CreateDefaultNames();

        var request = new EffectiveStyleInspectionRequest
        {
            Provider = glass,
            Target = ButtonTarget,
            Scopes = scopes,
            Variant = PrimaryVariant,
            ActiveConditions = StyleConditionFlags.Hover,
            Breakpoint = StyleBreakpointBucket.None,
            LocalClassOverride = StyleOverride.Empty.WithPaddingX(20f),
            Names = names,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = ThemePalettes.Dark,
                RequestedColorScheme = ColorScheme.Dark,
                EffectiveColorScheme = SystemColorScheme.Dark,
                ActiveCapabilities = RenderCapabilities.StandardGpu,
                AccessibilityPreferences = AccessibilityPreferences.Default,
                FocusRingMode = FocusRingMode.ExplicitOnly,
            },
        };

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(request, out StyleOverride resolved);

        Assert.Equal("Glass", report.DesignSystem.DesignSystemName);
        Assert.True(report.DesignSystem.HasDebugMetadata);
        Assert.Equal("Button", report.TargetName);
        Assert.Single(report.ScopeChain);
        Assert.Equal("editor", report.ScopeChain[0].ScopeName);
        Assert.Equal(20f, resolved.Values.Padding.Left, precision: 3);
        Assert.Equal(20f, resolved.Values.Padding.Right, precision: 3);
        Assert.Equal(4f, resolved.Values.Padding.Top, precision: 3);
        Assert.Equal(4f, resolved.Values.Padding.Bottom, precision: 3);

        // padding-left: won by LocalClass (20px), discarded Scope (8px) then GlobalBase (16px) in reverse cascade order
        Assert.True(report.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? pl));
        Assert.NotNull(pl!.Winner);
        Assert.Equal(StyleOrigin.LocalClass, pl.Winner!.Origin);
        Assert.Equal("20px", pl.Winner.FormattedValue);
        Assert.Equal(StyleDeclarationStatus.Applied, pl.Winner.Status);
        Assert.Equal(2, pl.Discarded.Length);
        Assert.Equal(StyleOrigin.Scope, pl.Discarded[0].Origin);
        Assert.Equal("editor", pl.Discarded[0].ScopeName);
        Assert.Equal("8px", pl.Discarded[0].FormattedValue);
        Assert.Equal("Styles/Glass.ravia.css", pl.Discarded[0].SourceFile);
        Assert.Equal(19, pl.Discarded[0].Line);
        Assert.Equal(StyleDeclarationStatus.Overridden, pl.Discarded[0].Status);
        Assert.Equal(StyleOrigin.GlobalBase, pl.Discarded[1].Origin);
        Assert.Equal("16px", pl.Discarded[1].FormattedValue);
        Assert.Equal(8, pl.Discarded[1].Line);
        Assert.True(pl.Winner.CascadeOrder > pl.Discarded[0].CascadeOrder);
        Assert.True(pl.Discarded[0].CascadeOrder > pl.Discarded[1].CascadeOrder);

        // padding-top: preserved from @scope editor (4px), discarding GlobalBase (8px)
        Assert.True(report.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? pt));
        Assert.NotNull(pt!.Winner);
        Assert.Equal(StyleOrigin.Scope, pt.Winner!.Origin);
        Assert.Equal("4px", pt.Winner.FormattedValue);
        Assert.Equal("Styles/Glass.ravia.css", pt.Winner.SourceFile);
        Assert.Equal(19, pt.Winner.Line);
        Assert.Single(pt.Discarded);
        Assert.Equal(StyleOrigin.GlobalBase, pt.Discarded[0].Origin);
        Assert.Equal("8px", pt.Discarded[0].FormattedValue);

        // background: won by GlobalBase Hover, discarding Variant (Base) and GlobalBase (Base)
        Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
        Assert.NotNull(bg!.Winner);
        Assert.Equal(StyleOrigin.GlobalBase, bg.Winner!.Origin);
        Assert.Equal(StyleConditionBucket.Hover, bg.Winner.State);
        Assert.Equal(12, bg.Winner.Line);
        Assert.Equal(2, bg.Discarded.Length);
        Assert.Equal(StyleOrigin.Variant, bg.Discarded[0].Origin);
        Assert.Equal("primary", bg.Discarded[0].VariantName);
        Assert.Equal(StyleOrigin.GlobalBase, bg.Discarded[1].Origin);
        Assert.Equal(StyleConditionBucket.Base, bg.Discarded[1].State);
    }

    [Fact]
    public void E9a_MF1_BackdropGlassNoneAndBorder0_PreservesInnerShadowUntilShadowInnerNone()
    {
        ImmutableStyleProvider glass = CreateDebugGlassProvider();
        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-glass-none border-0", out StyleOverride clearGlassAndBorder, out string? err1), err1);
        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-glass-none border-0 shadow-inner-none", out StyleOverride clearAll, out string? err2), err2);

        DiagnosticsEffectiveStyleInspection step1 = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glass,
            Target = ButtonTarget,
            LocalClassOverride = clearGlassAndBorder,
            LiveContext = new EffectiveStyleLiveContext { ActiveCapabilities = RenderCapabilities.StandardGpu },
        });

        Assert.True(step1.TryGetProperty("border-width", out DiagnosticsStylePropertyEntry? bw));
        Assert.Equal(StyleOrigin.LocalClass, bw!.Winner!.Origin);
        Assert.Equal("0px", bw.Winner.FormattedValue);
        Assert.True(bw.Winner.IsExplicitClear);
        Assert.Single(bw.Discarded);
        Assert.Equal("1px", bw.Discarded[0].FormattedValue);

        Assert.True(step1.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? bgGlass));
        Assert.Equal(StyleOrigin.LocalClass, bgGlass!.Winner!.Origin);
        Assert.True(bgGlass.Winner.IsExplicitClear);
        Assert.Single(bgGlass.Discarded);
        Assert.Contains("liquid-glass", bgGlass.Discarded[0].FormattedValue, StringComparison.Ordinal);

        // inner-shadow MUST remain intact from Glass GlobalBase!
        Assert.True(step1.TryGetProperty("inner-shadow", out DiagnosticsStylePropertyEntry? inner1));
        Assert.Equal(StyleOrigin.GlobalBase, inner1!.Winner!.Origin);
        Assert.False(inner1.Winner.IsExplicitClear);
        Assert.Empty(inner1.Discarded);

        DiagnosticsEffectiveStyleInspection step2 = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glass,
            Target = ButtonTarget,
            LocalClassOverride = clearAll,
            LiveContext = new EffectiveStyleLiveContext { ActiveCapabilities = RenderCapabilities.StandardGpu },
        });

        Assert.True(step2.TryGetProperty("inner-shadow", out DiagnosticsStylePropertyEntry? inner2));
        Assert.Equal(StyleOrigin.LocalClass, inner2!.Winner!.Origin);
        Assert.True(inner2.Winner.IsExplicitClear);
        Assert.Single(inner2.Discarded);
        Assert.Equal(StyleOrigin.GlobalBase, inner2.Discarded[0].Origin);
    }

    [Fact]
    public void E9a_MF1_TailwindM13Parser_PresetsAndTokenOrderMatchCompiler()
    {
        // Token order: backdrop-glass-md followed by backdrop-blur-none must clear glass!
        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-glass-md backdrop-blur-none", out StyleOverride cleared, out string? err), err);
        Assert.Equal(NodeFxPatchMask.None, cleared.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
        Assert.NotEqual(NodeFxPatchMask.None, cleared.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass);

        // Reverse token order: backdrop-blur-none followed by backdrop-glass-xl sets xl glass preset
        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-blur-none backdrop-glass-xl", out StyleOverride xlGlass, out string? err2), err2);
        Assert.NotEqual(NodeFxPatchMask.None, xlGlass.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
        Assert.Equal(28f, xlGlass.FxPatch.GlassParam0, precision: 3);
        Assert.Equal(0.68f, xlGlass.FxPatch.GlassParam1, precision: 3);
        Assert.Equal(0.24f, xlGlass.FxPatch.GlassParam2, precision: 3);
        Assert.Equal(0.85f, xlGlass.FxPatch.GlassParam3, precision: 3);

        // Compiler-parity presets: shadow-inner = (0, 2, 6, 0), shadow-inner-sm = (0, 1, 3, 0), backdrop-fluted-none clears glass
        Assert.True(TailwindStylePatchParser.TryParseClasses("shadow-inner bg-dither bg-grain-md animate-shimmer-fast ring-glow-lg", out StyleOverride fx, out string? err3), err3);
        Assert.Equal(2f, fx.FxPatch.InnerShadow.OffsetY, precision: 3);
        Assert.Equal(6f, fx.FxPatch.InnerShadow.BlurPx, precision: 3);
        Assert.NotEqual(NodeFxPatchMask.None, fx.FxPatch.Mask & NodeFxPatchMask.Dither);
        Assert.Equal(0.08f, fx.FxPatch.GrainIntensity, precision: 3);
        Assert.Equal(2.0f, fx.FxPatch.ShimmerSpeed, precision: 3);
        Assert.Equal(14f, fx.FxPatch.RingGlowRadiusPx, precision: 3);
        Assert.Equal(1.35f, fx.FxPatch.RingGlowIntensity, precision: 3);

        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-fluted-h backdrop-fluted-none", out StyleOverride flutedCleared, out string? err4), err4);
        Assert.NotEqual(NodeFxPatchMask.None, flutedCleared.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass);
        Assert.Equal(NodeFxPatchMask.None, flutedCleared.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
    }

    // -------------------------------------------------------------------------
    // E9a-MF2: Unstyled Stripping, Mid-Cascade Exclusions, Debug & Release
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF2_UnstyledStripsDefaultsAndGlobalRulesWhileKeepingPublicClassAndLocal()
    {
        ImmutableStyleProvider glass = CreateDebugGlassProvider();
        StyleScopeChain scopes = StyleScopeChain.Empty.Push(EditorScope);

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = glass,
                Target = ButtonTarget,
                Scopes = scopes,
                Variant = PrimaryVariant,
                IsUnstyled = true,
                PublicClasses = [SurfaceClass],
                VisualDefaults = StyleOverride.Empty.WithPadding(8f, 12f),
                LocalClassOverride = StyleOverride.Empty.WithPaddingX(20f),
                Names = CreateDefaultNames(),
                LiveContext = new EffectiveStyleLiveContext { ActiveCapabilities = RenderCapabilities.StandardGpu },
            },
            out StyleOverride resolved);

        Assert.True(report.IsUnstyled);
        // PaddingLeft won by LocalClass; stripped Scope/GlobalBase/VisualDefault appear in Discarded with StrippedByUnstyled
        Assert.True(report.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? pl));
        Assert.Equal(StyleOrigin.LocalClass, pl!.Winner!.Origin);
        Assert.Equal("20px", pl.Winner.FormattedValue);
        Assert.Contains(pl.Discarded, static d => d.Status == StyleDeclarationStatus.StrippedByUnstyled && d.Origin == StyleOrigin.Scope);
        Assert.Contains(pl.Discarded, static d => d.Status == StyleDeclarationStatus.StrippedByUnstyled && d.Origin == StyleOrigin.GlobalBase && d.SourceFile == "Styles/Glass.ravia.css");
        Assert.Contains(pl.Discarded, static d => d.Status == StyleDeclarationStatus.StrippedByUnstyled && d.Origin == StyleOrigin.VisualDefault);

        // PaddingTop was ONLY in stripped rules -> Winner is null, Discarded contains StrippedByUnstyled
        Assert.True(report.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? pt));
        Assert.Null(pt!.Winner);
        Assert.All(pt.Discarded, static d => Assert.Equal(StyleDeclarationStatus.StrippedByUnstyled, d.Status));
        Assert.Equal(StyleOverrideMask.None, resolved.Mask & StyleOverrideMask.PaddingTop);

        // PublicClass (.surface) IS STILL applied under Unstyled="true" (matching ComponentStyleContext)
        Assert.True(report.TryGetProperty("border-width", out DiagnosticsStylePropertyEntry? bw));
        Assert.NotNull(bw!.Winner);
        Assert.Equal(StyleOrigin.PublicClass, bw.Winner!.Origin);
        Assert.Equal("surface", bw.Winner.ClassName);
        Assert.Equal("Styles/Glass.ravia.css", bw.Winner.SourceFile);
    }

    [Fact]
    public void E9a_MF2_MidCascadeMutualExclusionsAndNonImmutableOrReleaseDebugMetadata()
    {
        // Mid-cascade mutual exclusions: flex-col -> grid -> flex-row, and border-t-2 -> border-0 -> border-b-4
        StyleOverride baseRule = StyleOverride.Empty
            .WithDirection(FlexDirection.Column)
            .WithBorderTop(2f);
        StyleOverride scopeRule = StyleOverride.Empty
            .WithGridColumns(3)
            .WithBorderWidth(0f);
        StyleOverride localRule = StyleOverride.Empty
            .WithDirection(FlexDirection.Row)
            .WithBorderBottom(4f);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Exclusions"),
            "Exclusions",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in baseRule),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), in scopeRule),
            ]);

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = provider,
            Target = ButtonTarget,
            Scopes = StyleScopeChain.Empty.Push(EditorScope),
            LocalStyleOverride = localRule,
        });

        // flex-direction: base Column was cleared by Scope's grid, then LocalStyle set Row
        Assert.True(report.TryGetProperty("flex-direction", out DiagnosticsStylePropertyEntry? dir));
        Assert.Equal(StyleOrigin.LocalStyle, dir!.Winner!.Origin);
        Assert.True(dir.Discarded.Length >= 2);
        Assert.Contains(dir.Discarded, static d => d.Origin == StyleOrigin.Scope && d.IsExplicitClear);
        Assert.Contains(dir.Discarded, static d => d.Origin == StyleOrigin.GlobalBase);

        // border-top-width: base 2px was cleared by Scope's uniform border-0 (ClearPerSideBorders)
        Assert.True(report.TryGetProperty("border-top-width", out DiagnosticsStylePropertyEntry? bt));
        Assert.Contains(bt!.Discarded, static d => d.Origin == StyleOrigin.GlobalBase && d.FormattedValue == "2px");
        Assert.True(report.TryGetProperty("border-bottom-width", out DiagnosticsStylePropertyEntry? bb));
        Assert.Equal(StyleOrigin.LocalStyle, bb!.Winner!.Origin);
        Assert.Equal("4px", bb.Winner.FormattedValue);

        // Non-ImmutableStyleProvider debug metadata: M16FakeStyleProviders.Default/Glass -> HasDebugMetadata = true
        DiagnosticsEffectiveStyleInspection fakeGlass = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = M16FakeStyleProviders.Glass,
            Target = ButtonTarget,
            Scopes = StyleScopeChain.Empty.Push(EditorScope),
        });
        Assert.True(fakeGlass.DesignSystem.HasDebugMetadata);
        Assert.True(fakeGlass.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? fgPt));
        Assert.Equal("Styles/Glass.ravia.css", fgPt!.Winner!.SourceFile);

        // Release / Compact (no debug metadata): HasDebugMetadata = false, SourceFile = null, Line = 0
        DiagnosticsEffectiveStyleInspection fakeCompact = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = M16FakeStyleProviders.Compact,
            Target = ButtonTarget,
        });
        Assert.False(fakeCompact.DesignSystem.HasDebugMetadata);
        Assert.True(fakeCompact.TryGetProperty("width", out DiagnosticsStylePropertyEntry? compactW));
        Assert.Null(compactW!.Winner!.SourceFile);
        Assert.Equal(0, compactW.Winner.Line);

        // Null provider sentinel
        DiagnosticsEffectiveStyleInspection nullProviderReport = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            LocalClassOverride = StyleOverride.Empty.WithPaddingX(16f),
        });
        Assert.Equal(0UL, nullProviderReport.DesignSystem.DesignSystemId);
        Assert.Equal("None", nullProviderReport.DesignSystem.DesignSystemName);
        Assert.Equal(0u, nullProviderReport.DesignSystem.ProviderVersion);
        Assert.False(nullProviderReport.DesignSystem.HasDebugMetadata);
    }

    // -------------------------------------------------------------------------
    // E9a-MF3: Forced Safety, FocusRingMode & Capability Fallbacks
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF3_CapabilityAndAccessibilitySafetyAdjustments_NoFalsePositives()
    {
        ImmutableStyleProvider glass = CreateDebugGlassProvider();

        // 1. CPU / RenderCapabilities.None degrades translucent Glass background -> Safety opaque fill + SkippedByCapability
        DiagnosticsEffectiveStyleInspection cpuReport = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glass,
            Target = ButtonTarget,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = ThemePalettes.Dark,
                ActiveCapabilities = RenderCapabilities.None,
                ActiveBackend = RaviaRendererBackendKind.BuiltInCpu,
                AccessibilityPreferences = AccessibilityPreferences.Default,
                FocusRingMode = FocusRingMode.KeyboardOnly,
                IsInteractive = true,
                IsFocused = true,
                IsKeyboardFocus = false, // mouse focus must NOT emit FocusRing under KeyboardOnly!
                LayoutBounds = new UiRect(0f, 0f, 96f, 36f),
            },
        });

        Assert.True(cpuReport.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? glassProp));
        Assert.Null(glassProp!.Winner);
        Assert.Contains(glassProp.Discarded, static d => d.Status == StyleDeclarationStatus.SkippedByCapability);
        Assert.True(cpuReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bgProp));
        Assert.True(bgProp!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.Safety, bgProp.Winner!.Origin);
        Assert.Contains(cpuReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "backdrop-glass");
        Assert.Contains(cpuReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);
        Assert.DoesNotContain(cpuReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);

        // 2. Opaque background (Button.primary) under ReducedTransparency preserves background winner while degrading glass
        DiagnosticsEffectiveStyleInspection opaqueReducedTransp = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glass,
            Target = ButtonTarget,
            Variant = PrimaryVariant,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = ThemePalettes.Dark,
                ActiveCapabilities = RenderCapabilities.StandardGpu,
                AccessibilityPreferences = new AccessibilityPreferences(prefersReducedTransparency: true, prefersHighContrast: true),
                FocusRingMode = FocusRingMode.KeyboardOnly,
                IsInteractive = true,
                IsFocused = true,
                IsKeyboardFocus = true, // keyboard focus MUST emit FocusRing!
                LayoutBounds = new UiRect(0f, 0f, 120f, 48f), // >= 44x44 -> NO TouchTargetMinimum!
            },
        });

        Assert.True(opaqueReducedTransp.TryGetProperty("background", out DiagnosticsStylePropertyEntry? primaryBg));
        Assert.False(primaryBg!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.Variant, primaryBg.Winner!.Origin);
        Assert.Contains(opaqueReducedTransp.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.ReducedTransparencyFallback);
        Assert.Contains(opaqueReducedTransp.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.HighContrast);
        Assert.Contains(opaqueReducedTransp.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
        Assert.DoesNotContain(opaqueReducedTransp.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);

        // 3. FocusRingMode.ExplicitOnly never emits FocusRing; Auto/DisplayNone with null LayoutBounds never false-positives TouchTargetMinimum; ReducedMotion freezes Shimmer
        DiagnosticsEffectiveStyleInspection explicitOnlyAndShimmer = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            LocalStyleOverride = StyleOverride.Empty.WithShimmer(1.5f).WithDisplayNone(false),
            LiveContext = new EffectiveStyleLiveContext
            {
                ActiveCapabilities = RenderCapabilities.StandardGpu,
                AccessibilityPreferences = new AccessibilityPreferences(prefersReducedMotion: true),
                FocusRingMode = FocusRingMode.ExplicitOnly,
                IsInteractive = true,
                IsFocused = true,
                IsKeyboardFocus = true,
                LayoutBounds = null, // Width/Height are Auto -> no TouchTargetMinimum false positive
            },
        });

        Assert.DoesNotContain(explicitOnlyAndShimmer.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
        Assert.DoesNotContain(explicitOnlyAndShimmer.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);
        Assert.Contains(explicitOnlyAndShimmer.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.ReducedMotionFreeze && a.PropertyName == "shimmer");
    }

    // -------------------------------------------------------------------------
    // E9a-MF7: Bit-Identical Parity with ComponentStyleContext & StyleResolver
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF7_MatchesComponentStyleContextBitForBitAndStyleResolverOnNonFallbackRules()
    {
        ImmutableStyleProvider glass = CreateDebugGlassProvider();
        StyleScopeChain scopes = StyleScopeChain.Empty.Push(SidebarScope).Push(EditorScope);
        StyleOverride defaults = StyleOverride.Empty.WithPadding(6f, 10f).WithBorderRadius(Corners.All(4f));
        StyleOverride localBase = StyleOverride.Empty.WithPaddingX(20f);
        StyleClassId[] publicClasses = [SurfaceClass];

        var ctx = new ComponentStyleContext(
            glass,
            ButtonTarget,
            PrimaryVariant,
            isUnstyled: false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus | StyleConditionFlags.Active,
            StyleBreakpointBucket.Md,
            in scopes);

        StyleOverride expectedResolved = ctx.ResolveRoot(in defaults, in localBase, publicClasses, out StyleImpact expectedImpact);
        StyleResolutionTrace coreTrace = StyleResolver.TraceRoot(in ctx, in defaults, in localBase, publicClasses);

        DiagnosticsEffectiveStyleInspection inspected = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = glass,
                Target = ButtonTarget,
                Scopes = scopes,
                Variant = PrimaryVariant,
                ActiveConditions = StyleConditionFlags.Hover | StyleConditionFlags.Focus | StyleConditionFlags.Active,
                Breakpoint = StyleBreakpointBucket.Md,
                PublicClasses = publicClasses,
                VisualDefaults = defaults,
                LocalClassOverride = localBase,
                LiveContext = new EffectiveStyleLiveContext
                {
                    ActiveCapabilities = RenderCapabilities.AllGpu,
                    FocusRingMode = FocusRingMode.ExplicitOnly,
                },
            },
            out StyleOverride inspectorResolved);

        // Bit-identical StyleOverride and provider CombinedImpact parity with ComponentStyleContext!
        Assert.Equal(expectedResolved, inspectorResolved);
        Assert.Equal(expectedImpact, inspected.CombinedImpact);

        // Winning-origin parity with StyleResolver on non-fallback/non-safety rules (mapping LocalClass -> LocalStyle)
        foreach (StylePropertyOriginRecord coreOrigin in coreTrace.Origins)
        {
            Assert.True(inspected.TryGetProperty(coreOrigin.PropertyName, out DiagnosticsStylePropertyEntry? prop), $"Missing property '{coreOrigin.PropertyName}'.");
            Assert.NotNull(prop!.Winner);
            StyleOrigin normalizedInspectorOrigin = prop.Winner!.Origin == StyleOrigin.LocalClass ? StyleOrigin.LocalStyle : prop.Winner.Origin;
            Assert.Equal(coreOrigin.Origin, normalizedInspectorOrigin);
            Assert.Equal(coreOrigin.State, prop.Winner.State);
            Assert.Equal(coreOrigin.Breakpoint, prop.Winner.Breakpoint);
        }

        // Part resolution parity (PublicClasses ignored on parts, matching ComponentStyleContext.ResolvePart & StyleResolver.TracePart)
        var partCtx = new ComponentStyleContext(M16FakeStyleProviders.Default, MeterTarget, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
        StyleOverride expectedPart = partCtx.ResolvePart(MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact expectedPartImpact);
        StyleResolutionTrace corePartTrace = StyleResolver.TracePart(in partCtx, MeterFillPart, StyleOverride.None, StyleOverride.None);
        DiagnosticsEffectiveStyleInspection inspectedPart = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = M16FakeStyleProviders.Default,
                Target = MeterTarget,
                Part = MeterFillPart,
                PublicClasses = [SurfaceClass], // Ignored on parts
            },
            out StyleOverride actualPart);
        Assert.Equal(expectedPart, actualPart);
        Assert.Equal(expectedPartImpact, inspectedPart.CombinedImpact);
        foreach (StylePropertyOriginRecord partOrigin in corePartTrace.Origins)
        {
            Assert.True(inspectedPart.TryGetProperty(partOrigin.PropertyName, out DiagnosticsStylePropertyEntry? partProp));
            Assert.NotNull(partProp!.Winner);
            Assert.Equal(partOrigin.Origin, partProp.Winner!.Origin);
            Assert.Equal(partOrigin.State, partProp.Winner.State);
            Assert.Equal(partOrigin.Breakpoint, partProp.Winner.Breakpoint);
        }

        // Unstyled=true + Grid/Flex/border/backdrop exclusion parity with ComponentStyleContext
        var unstyledCtx = new ComponentStyleContext(glass, ButtonTarget, PrimaryVariant, isUnstyled: true, StyleConditionFlags.Hover, StyleBreakpointBucket.None, in scopes);
        StyleOverride exclusionLocal = StyleOverride.Empty.WithDirection(FlexDirection.Column).WithBorderTop(2f);
        StyleOverride expectedUnstyled = unstyledCtx.ResolveRoot(in defaults, in exclusionLocal, publicClasses, out StyleImpact expectedUnstyledImpact);
        DiagnosticsEffectiveStyleInspection inspectedUnstyled = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = glass,
                Target = ButtonTarget,
                Scopes = scopes,
                Variant = PrimaryVariant,
                IsUnstyled = true,
                ActiveConditions = StyleConditionFlags.Hover,
                PublicClasses = publicClasses,
                VisualDefaults = defaults,
                LocalClassOverride = exclusionLocal,
            },
            out StyleOverride actualUnstyled);
        Assert.Equal(expectedUnstyled, actualUnstyled);
        Assert.Equal(expectedUnstyledImpact, inspectedUnstyled.CombinedImpact);

        // Explicit ComponentStyleContext.ResolveRoot bit-identical parity on mutual-exclusion transitions:
        // (a) Grid/Flex mutual exclusion: Direction+FlexWrap+FlexBasis -> GridColumns(3)+GridColSpan(2)+GridRowSpan(2)
        var nullProviderCtx = new ComponentStyleContext(null, ButtonTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
        StyleOverride flexDefaults = StyleOverride.Empty
            .WithDirection(FlexDirection.Column)
            .WithFlexWrap(FlexWrap.Wrap)
            .WithFlexBasis(Dimension.Px(120f));
        StyleOverride gridOverride = StyleOverride.Empty
            .WithGridColumns(3)
            .WithGridColSpan(2)
            .WithGridRowSpan(2);
        StyleOverride expectedFlexToGrid = nullProviderCtx.ResolveRoot(in flexDefaults, in gridOverride, ReadOnlySpan<StyleClassId>.Empty, out StyleImpact expectedFlexToGridImpact);
        DiagnosticsEffectiveStyleInspection inspectedFlexToGrid = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = flexDefaults,
                LocalClassOverride = gridOverride,
            },
            out StyleOverride actualFlexToGrid);
        Assert.Equal(expectedFlexToGrid, actualFlexToGrid);
        Assert.Equal(expectedFlexToGridImpact, inspectedFlexToGrid.CombinedImpact);
        Assert.True(inspectedFlexToGrid.TryGetProperty("flex-direction", out DiagnosticsStylePropertyEntry? flexDirExcl));
        Assert.True(flexDirExcl!.Winner!.IsExplicitClear);
        Assert.Contains(flexDirExcl.Discarded, static d => d.Status == StyleDeclarationStatus.Overridden);
        Assert.True(inspectedFlexToGrid.TryGetProperty("flex-wrap", out DiagnosticsStylePropertyEntry? flexWrapExcl));
        Assert.True(flexWrapExcl!.Winner!.IsExplicitClear);
        Assert.True(inspectedFlexToGrid.TryGetProperty("flex-basis", out DiagnosticsStylePropertyEntry? flexBasisExcl));
        Assert.True(flexBasisExcl!.Winner!.IsExplicitClear);
        Assert.True(inspectedFlexToGrid.TryGetProperty("grid-template-columns", out DiagnosticsStylePropertyEntry? gridLayoutWin));
        Assert.NotNull(gridLayoutWin!.Winner);
        Assert.True(inspectedFlexToGrid.TryGetProperty("grid-column", out DiagnosticsStylePropertyEntry? gridColWin));
        Assert.NotNull(gridColWin!.Winner);
        Assert.True(inspectedFlexToGrid.TryGetProperty("grid-row", out DiagnosticsStylePropertyEntry? gridRowWin));
        Assert.NotNull(gridRowWin!.Winner);

        // (a2) Reverse GridSpan -> FlexBasis mutual exclusion
        StyleOverride gridSpanDefaults = StyleOverride.Empty.WithGridColSpan(2).WithGridRowSpan(2);
        StyleOverride flexBasisOverride = StyleOverride.Empty.WithFlexBasis(Dimension.Px(80f));
        StyleOverride expectedGridToBasis = nullProviderCtx.ResolveRoot(in gridSpanDefaults, in flexBasisOverride, ReadOnlySpan<StyleClassId>.Empty, out StyleImpact expectedGridToBasisImpact);
        DiagnosticsEffectiveStyleInspection inspectedGridToBasis = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = gridSpanDefaults,
                LocalClassOverride = flexBasisOverride,
            },
            out StyleOverride actualGridToBasis);
        Assert.Equal(expectedGridToBasis, actualGridToBasis);
        Assert.Equal(expectedGridToBasisImpact, inspectedGridToBasis.CombinedImpact);
        Assert.True(inspectedGridToBasis.TryGetProperty("grid-column", out DiagnosticsStylePropertyEntry? clearedColSpan));
        Assert.True(clearedColSpan!.Winner!.IsExplicitClear);
        Assert.True(inspectedGridToBasis.TryGetProperty("grid-row", out DiagnosticsStylePropertyEntry? clearedRowSpan));
        Assert.True(clearedRowSpan!.Winner!.IsExplicitClear);
        Assert.True(inspectedGridToBasis.TryGetProperty("flex-basis", out DiagnosticsStylePropertyEntry? winningBasis));
        Assert.Equal("80px", winningBasis!.EffectiveValue);

        // (b) Uniform border clearing per-side border: WithBorderTop(2f) -> WithBorderWidth(1f)
        StyleOverride perSideBorderDefaults = StyleOverride.Empty.WithBorderTop(2f);
        StyleOverride uniformBorderOverride = StyleOverride.Empty.WithBorderWidth(1f);
        StyleOverride expectedUniformBorder = nullProviderCtx.ResolveRoot(in perSideBorderDefaults, in uniformBorderOverride, ReadOnlySpan<StyleClassId>.Empty, out StyleImpact expectedUniformBorderImpact);
        DiagnosticsEffectiveStyleInspection inspectedUniformBorder = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = perSideBorderDefaults,
                LocalClassOverride = uniformBorderOverride,
            },
            out StyleOverride actualUniformBorder);
        Assert.Equal(expectedUniformBorder, actualUniformBorder);
        Assert.Equal(expectedUniformBorderImpact, inspectedUniformBorder.CombinedImpact);
        Assert.True(inspectedUniformBorder.TryGetProperty("border-width", out DiagnosticsStylePropertyEntry? uniformBorderWin));
        Assert.Equal("1px", uniformBorderWin!.EffectiveValue);
        Assert.True(inspectedUniformBorder.TryGetProperty("border-top-width", out DiagnosticsStylePropertyEntry? clearedTopBorder));
        Assert.True(clearedTopBorder!.Winner!.IsExplicitClear);
        Assert.Contains(clearedTopBorder.Discarded, static d => d.Status == StyleDeclarationStatus.Overridden);

        // (c) Backdrop exclusion: BackdropGlass -> ClearBackdrop (direct patch & backdrop-blur-none)
        StyleOverride backdropGlassDefaults = StyleOverride.Empty.WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f);
        StyleOverride clearBackdropPatch = StyleOverride.Empty.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop));
        StyleOverride expectedBackdropClear = nullProviderCtx.ResolveRoot(in backdropGlassDefaults, in clearBackdropPatch, ReadOnlySpan<StyleClassId>.Empty, out StyleImpact expectedBackdropClearImpact);
        DiagnosticsEffectiveStyleInspection inspectedBackdropClear = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = backdropGlassDefaults,
                LocalClassOverride = clearBackdropPatch,
            },
            out StyleOverride actualBackdropClear);
        Assert.Equal(expectedBackdropClear, actualBackdropClear);
        Assert.Equal(expectedBackdropClearImpact, inspectedBackdropClear.CombinedImpact);
        Assert.True(inspectedBackdropClear.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? clearedGlass));
        Assert.True(clearedGlass!.Winner!.IsExplicitClear);
        Assert.Contains(clearedGlass.Discarded, static d => d.Status == StyleDeclarationStatus.Overridden);

        Assert.True(TailwindStylePatchParser.TryParseClasses("backdrop-blur-none", out StyleOverride blurNonePatch, out string? blurNoneErr), blurNoneErr);
        StyleOverride expectedBlurNone = nullProviderCtx.ResolveRoot(in backdropGlassDefaults, in blurNonePatch, ReadOnlySpan<StyleClassId>.Empty, out _);
        DiagnosticsEffectiveStyleInspection inspectedBlurNone = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = backdropGlassDefaults,
                LocalClassOverride = blurNonePatch,
            },
            out StyleOverride actualBlurNone);
        Assert.Equal(expectedBlurNone, actualBlurNone);
        Assert.True(inspectedBlurNone.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? blurNoneGlass));
        Assert.True(blurNoneGlass!.Winner!.IsExplicitClear);

        // Intentional inspector fidelity: tint-only InnerShadowColor and RingColor on inactive effects are IgnoredFallback
        StyleOverride tintOnly = StyleOverride.Empty.WithFxPatch(new NodeFxPatch(
            NodeFxPatchMask.InnerShadowColor,
            innerShadow: new InnerShadow(0f, 0f, 0f, 0f, ColorToken.FromHexRgba(0xFF0000FFu))));
        Assert.True(TailwindStylePatchParser.TryParseClasses("ring-accent", out StyleOverride inactiveRingTint, out string? ringErr), ringErr);
        DiagnosticsEffectiveStyleInspection fallbackReport = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            LocalStyleOverride = StyleOverride.Merge(in tintOnly, in inactiveRingTint),
        });
        Assert.True(fallbackReport.TryGetProperty("inner-shadow", out DiagnosticsStylePropertyEntry? innerTint));
        Assert.Null(innerTint!.Winner);
        Assert.Contains(innerTint.Discarded, static d => d.Status == StyleDeclarationStatus.IgnoredFallback);
        Assert.True(fallbackReport.TryGetProperty("ring", out DiagnosticsStylePropertyEntry? ringTint));
        Assert.Null(ringTint!.Winner);
        Assert.Contains(ringTint.Discarded, static d => d.Status == StyleDeclarationStatus.IgnoredFallback);

        // ShadowColorIsFallback via public StyleOverride.Merge probe preserves visible outer shadow and emits IgnoredFallback
        Style visibleShadowStyle = Style.Default with
        {
            ShadowOffsetY = 4f,
            ShadowBlur = 8f,
            ShadowColor = ColorToken.FromHexRgba(0xAA0000FFu),
        };
        var visibleShadowPatch = new StyleOverride(
            in visibleShadowStyle,
            StyleOverrideMask.ShadowOffsetY | StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowColor);
        Style fallbackShadowStyle = Style.Default with { ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow) };
        StyleOverride fallbackShadowPatch = new StyleOverride(in fallbackShadowStyle, StyleOverrideMask.ShadowColor).WithShadowColorFallback(true);
        DiagnosticsEffectiveStyleInspection shadowFallbackReport = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = null,
                Target = ButtonTarget,
                VisualDefaults = visibleShadowPatch,
                LocalStyleOverride = fallbackShadowPatch,
            },
            out StyleOverride resolvedShadow);
        Assert.Equal(ColorToken.FromHexRgba(0xAA0000FFu), resolvedShadow.Values.ShadowColor);
        Assert.True(shadowFallbackReport.TryGetProperty("shadow", out DiagnosticsStylePropertyEntry? shadowEntry));
        Assert.Equal(StyleOrigin.VisualDefault, shadowEntry!.Winner!.Origin);
        Assert.Contains(shadowEntry.Discarded, static d => d.Status == StyleDeclarationStatus.IgnoredFallback && d.Origin == StyleOrigin.LocalStyle);
    }

    [Fact]
    public void E9a_R1Regressions_SingleStepEmissionsCursorKebabM13ShadowColorAndNullBucketSafety()
    {
        // 1. M13 shadow-inner uses ThemeColorId.Shadow (matching TailwindParser.M13Fx.cs)
        Assert.True(TailwindStylePatchParser.TryParseClasses("shadow-inner", out StyleOverride innerPreset, out string? err1), err1);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Shadow), innerPreset.FxPatch.InnerShadow.Color);

        // 2. Same-step inline shadow + ClearExtraShadows emits "shadow" once (inline preserved, 0 discarded duplicates)
        //    Same-step AspectRatioPreset + CustomAspectRatio emits "aspect-ratio" once (custom preferred)
        //    Same-step TextAlign + TextAlignPhysical emits "text-align" once ("center (physical)")
        //    Same-step ClearBackdrop + ClearBackdropGlass emits "backdrop-glass" once (no duplicate clear)
        Assert.True(TailwindStylePatchParser.TryParseClasses("shadow-md aspect-video aspect-[2.5] backdrop-blur-none", out StyleOverride parsedCombo, out string? err2), err2);
        StyleOverride sameStep = parsedCombo
            .WithTextAlign(TextAlign.Center)
            .WithTextAlignPhysical(true)
            .WithCursor(CursorStyle.NotAllowed)
            .WithWidth(Dimension.Px(100f))
            .WithHeight(Dimension.Px(32f));
        StyleOverride priorGlass = StyleOverride.Empty.WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f);

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            VisualDefaults = priorGlass,
            LocalClassOverride = sameStep,
            LocalBucketOverrides = [null!], // null bucket element must not throw
            LiveContext = new EffectiveStyleLiveContext
            {
                ActiveCapabilities = RenderCapabilities.StandardGpu,
                FocusRingMode = FocusRingMode.ExplicitOnly,
                IsInteractive = true,
                LayoutBounds = null,
            },
        });

        Assert.True(report.TryGetProperty("shadow", out DiagnosticsStylePropertyEntry? shadow));
        Assert.NotNull(shadow!.Winner);
        Assert.False(shadow.Winner!.IsExplicitClear);
        Assert.Empty(shadow.Discarded);

        Assert.True(report.TryGetProperty("aspect-ratio", out DiagnosticsStylePropertyEntry? ar));
        Assert.Equal("2.5", ar!.EffectiveValue);
        Assert.Empty(ar.Discarded);

        Assert.True(report.TryGetProperty("text-align", out DiagnosticsStylePropertyEntry? ta));
        Assert.Equal("center (physical)", ta!.EffectiveValue);
        Assert.Empty(ta.Discarded);

        Assert.True(report.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? bg));
        Assert.True(bg!.Winner!.IsExplicitClear);
        Assert.Single(bg.Discarded); // Only priorGlass (no duplicate same-step clear!)

        // 3. CursorStyle kebab-case formatting (zero Enum.ToString reflection)
        Assert.True(report.TryGetProperty("cursor", out DiagnosticsStylePropertyEntry? cur));
        Assert.Equal("not-allowed", cur!.EffectiveValue);

        // 4. TouchTargetMinimum with LayoutBounds == null reports actual masked width (100px x 32px, not auto x 32px)
        DiagnosticsStyleSafetyAdjustment touch = Assert.Single(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);
        Assert.Contains("100px", touch.Summary, StringComparison.Ordinal);
        Assert.Contains("32px", touch.Summary, StringComparison.Ordinal);
    }

    // -------------------------------------------------------------------------
    // NativeAOT JSON Context Round-Trip (ulong[] + [Flags] enums)
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF4_JsonContext_RoundTripsFlagsEnumsAndUlongArraysWithoutReflection()
    {
        var req = new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Acme/Meter",
            PartName = "fill",
            ScopeIds = [EditorScope.Value, SidebarScope.Value],
            PublicClassIds = [SurfaceClass.Value],
            ActiveConditions = StyleConditionFlags.Hover | StyleConditionFlags.Focus,
            Breakpoint = StyleBreakpointBucket.Lg,
        };

        byte[] reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, RaviaDiagnosticsJsonContext.Default.DiagnosticsInspectEffectiveStyleParams);
        DiagnosticsInspectEffectiveStyleParams? reqBack = JsonSerializer.Deserialize(reqBytes, RaviaDiagnosticsJsonContext.Default.DiagnosticsInspectEffectiveStyleParams);
        Assert.NotNull(reqBack);
        Assert.Equal(StyleConditionFlags.Hover | StyleConditionFlags.Focus, reqBack!.ActiveConditions);
        Assert.NotNull(reqBack!.ScopeIds);
        Assert.NotNull(reqBack.PublicClassIds);
        Assert.Equal([EditorScope.Value, SidebarScope.Value], reqBack.ScopeIds!);
        Assert.Equal([SurfaceClass.Value], reqBack.PublicClassIds!);

        DiagnosticsEffectiveStyleInspection inspection = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = CreateDebugGlassProvider(),
            Target = ButtonTarget,
            Scopes = StyleScopeChain.Empty.Push(EditorScope),
            ActiveConditions = StyleConditionFlags.Hover | StyleConditionFlags.Focus,
            Names = CreateDefaultNames(),
        });

        byte[] respBytes = JsonSerializer.SerializeToUtf8Bytes(inspection, RaviaDiagnosticsJsonContext.Default.DiagnosticsEffectiveStyleInspection);
        DiagnosticsEffectiveStyleInspection? respBack = JsonSerializer.Deserialize(respBytes, RaviaDiagnosticsJsonContext.Default.DiagnosticsEffectiveStyleInspection);
        Assert.NotNull(respBack);
        Assert.Equal(inspection.DesignSystem.DesignSystemName, respBack!.DesignSystem.DesignSystemName);
        Assert.Equal(inspection.ActiveConditions, respBack.ActiveConditions);
        Assert.Equal(inspection.CombinedImpact, respBack.CombinedImpact);
        Assert.Equal(inspection.Properties.Length, respBack.Properties.Length);
    }

    [Fact]
    public void E9a_AllStyleChannelsFormatting_ShadowFallbackProbeAndCapabilityDegradation()
    {
        // Exercise core Style, VisualEffect, Gradient, NodeExt, NodeEffect, NodeLayout, NodeFx channels & M13 parser tokens
        Assert.True(TailwindStylePatchParser.TryParseClasses(
            "backdrop-glass-sm backdrop-glass-[18px] backdrop-glass-[0px] backdrop-fluted-sm backdrop-fluted-lg backdrop-fluted-[32] " +
            "shadow-inner-sm shadow-inner-md shadow-inner-lg shadow-inner-#FF0000 " +
            "bg-dither bg-dither-none bg-dither bg-grain-sm bg-grain-lg bg-grain-[0] bg-grain-[0.12] " +
            "animate-shimmer-slow animate-shimmer-[0] animate-shimmer-[1.5] shimmer-#FFAA00 " +
            "ring-glow-sm ring-glow-xl ring-glow-[0px] ring-glow-[12px] ring-glow-#00FF00 " +
            "backdrop-blur-md backdrop-saturate-150 blur-sm ring-2 ring-accent",
            out StyleOverride richFx,
            out string? fxErr), fxErr);

        StyleOverride richBase = StyleOverride.Empty
            .WithDirection(FlexDirection.RowReverse)
            .WithJustifyContent(JustifyContent.SpaceBetween)
            .WithAlignItems(AlignItems.Center)
            .WithFlexWrap(FlexWrap.Wrap)
            .WithPosition(PositionMode.Absolute)
            .WithOverflow(OverflowMode.Scroll)
            .WithFontWeight(700)
            .WithWidth(Dimension.Percent(50f))
            .WithHeight(Dimension.Px(32f)) // < 44pt -> triggers TouchTargetMinimum when LayoutBounds == null
            .WithMinWidth(Dimension.Auto)
            .WithMaxWidth(Dimension.Px(300f))
            .WithMargin(Edges.All(4f))
            .WithInset(Edges.All(2f))
            .WithFlexGrow(1f)
            .WithFlexShrink(0f)
            .WithFlexBasis(Dimension.Px(100f))
            .WithGap(8f)
            .WithLineHeight(22f)
            .WithOpacity(0.85f)
            .WithTranslate(4f, -2f)
            .WithScale(1.1f, 0.9f)
            .WithTransformOrigin(0.25f, 0.75f)
            .WithRotationDegrees(45f)
            .WithGradient(GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent, (byte)204), ColorToken.FromTheme(ThemeColorId.Surface), ColorToken.FromHexRgba(0x112233FFu)))
            .WithTextAlign(TextAlign.Center)
            .WithItalic(true)
            .WithUnderline(true)
            .WithStrikethrough(true)
            .WithTabularNums(true)
            .WithIgnoreTextScale(true)
            .WithLetterSpacing(0.8f)
            .WithTextOverflow(TextOverflow.Fade)
            .WithCursor(CursorStyle.Pointer)
            .WithTextDirection(TextDirection.Rtl)
            .WithTextAlignPhysical(true)
            .WithBorderSides(1f, 2f, 3f, 4f);

        Style outerShadowStyle = Style.Default with
        {
            ShadowOffsetX = 0f,
            ShadowOffsetY = 4f,
            ShadowBlur = 8f,
            ShadowSpread = 0f,
            ShadowColor = ColorToken.FromHexRgba(0xAA0000FFu),
        };
        var outerShadowPatch = new StyleOverride(
            in outerShadowStyle,
            StyleOverrideMask.ShadowOffsetX | StyleOverrideMask.ShadowOffsetY | StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowSpread | StyleOverrideMask.ShadowColor);
        richBase = StyleOverride.Merge(in richBase, in outerShadowPatch);

        // Merge with a fallback shadow color preset (using ShadowColorIsFallback via Merge probe)
        Style fallbackStyle = Style.Default with { ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow) };
        var fallbackShadowStep = new StyleOverride(
            in fallbackStyle,
            StyleOverrideMask.ShadowColor,
            VisualEffect.Identity,
            default,
            default,
            false,
            default,
            default,
            default);
        // Also test tint-only ring / shimmer / ring-glow no-ops when inactive
        StyleOverride mergedRich = StyleOverride.Merge(in richBase, in richFx);

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            VisualDefaults = mergedRich,
            LocalStyleOverride = fallbackShadowStep,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = ThemePalettes.Dark,
                ActiveCapabilities = RenderCapabilities.None, // Degrades fluted-glass, backdrop-blur, inner-shadow, dither, grain, shimmer, ring-glow!
                ActiveBackend = RaviaRendererBackendKind.BuiltInCpu,
                AccessibilityPreferences = new AccessibilityPreferences(lowPowerMode: true),
                FocusRingMode = FocusRingMode.Always,
                IsInteractive = true,
                IsFocused = true,
                LayoutBounds = null,
            },
        });

        Assert.True(report.TryGetProperty("background-gradient", out DiagnosticsStylePropertyEntry? grad));
        Assert.Contains("linear-gradient", grad!.EffectiveValue, StringComparison.Ordinal);
        Assert.Contains("80%", grad.EffectiveValue, StringComparison.Ordinal);
        Assert.True(report.TryGetProperty("rotate", out DiagnosticsStylePropertyEntry? rot));
        Assert.Equal("45deg", rot!.EffectiveValue);
        Assert.True(report.TryGetProperty("direction", out DiagnosticsStylePropertyEntry? dir));
        Assert.Equal("rtl", dir!.EffectiveValue);

        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "backdrop-glass");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "backdrop-blur");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "inner-shadow");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "dither");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "grain");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "shimmer");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.CapabilityFallback && a.PropertyName == "ring-glow");
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);

        // LowPowerMode freezes shimmer when GPU capability IS present; DisplayNone skips FocusRing & TouchTargetMinimum
        DiagnosticsEffectiveStyleInspection hiddenReport = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = null,
            Target = ButtonTarget,
            LocalStyleOverride = StyleOverride.Empty.WithDisplayNone(true).WithWidth(Dimension.Px(10f)).WithShimmer(1.0f),
            LiveContext = new EffectiveStyleLiveContext
            {
                ActiveCapabilities = RenderCapabilities.StandardGpu,
                AccessibilityPreferences = new AccessibilityPreferences(lowPowerMode: true),
                FocusRingMode = FocusRingMode.Always,
                IsInteractive = true,
                IsFocused = true,
            },
        });
        Assert.DoesNotContain(hiddenReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
        Assert.DoesNotContain(hiddenReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.TouchTargetMinimum);
        Assert.Contains(hiddenReport.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.ReducedMotionFreeze && a.PropertyName == "shimmer");
    }

    [Fact]
    public void E9a_MF8_AllTouchedAndAddedNonTestFilesStayWithin1000Lines()
    {
        string repoRoot = FindRepoRoot();
        string[] nonTestFiles =
        [
            "src/Ravia.Diagnostics/Protocol/DiagnosticsStyleInspectorTypes.cs",
            "src/Ravia.Diagnostics/Protocol/RaviaDiagnosticsJsonContext.cs",
            "src/Ravia.Diagnostics/Styling/TailwindStylePatchParser.cs",
            "src/Ravia.Diagnostics/Styling/TailwindStylePatchParser.M13.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Properties.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Formatting.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Safety.cs",
            "src/Ravia.Diagnostics/Server/RaviaDiagnosticsAgent.Rpc.cs",
            "src/Ravia.Diagnostics/Server/RaviaDiagnosticsAgent.Styling.cs",
            "src/Ravia.Diagnostics/Client/RaviaRemoteDriver.Styling.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.Providers.cs",
        ];

        foreach (string relPath in nonTestFiles)
        {
            string fullPath = Path.Combine(repoRoot, relPath);
            Assert.True(File.Exists(fullPath), $"Expected file '{relPath}' to exist.");
            int lineCount = File.ReadLines(fullPath).Count();
            Assert.True(lineCount <= 1000, $"Non-test file '{relPath}' has {lineCount} lines (> 1,000 LOC cap).");
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing RaviaUi.slnx.");
    }

    private static EffectiveStyleNameTable CreateDefaultNames() =>
        new EffectiveStyleNameTable()
            .AddTarget(ButtonTarget, "Button")
            .AddTarget(MeterTarget, "Acme/Meter")
            .AddPart(MeterFillPart, "fill")
            .AddScope(EditorScope, "editor")
            .AddScope(SidebarScope, "sidebar")
            .AddVariant(PrimaryVariant, "primary")
            .AddClass(SurfaceClass, "surface");

    private static ImmutableStyleProvider CreateDebugGlassProvider()
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

        StyleOverride btnBase = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));
        StyleOverride btnEditor = StyleOverride.Empty.WithPadding(4f, 8f);
        StyleOverride btnPrimary = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride btnHover = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride btnMd = StyleOverride.Empty.WithPaddingX(24f);

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);
        var kMd = new StyleRuleLookupKey(ButtonTarget, Breakpoint: StyleBreakpointBucket.Md);

        return ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Glass"),
            "Glass",
            version: 1u,
            rules: [
                new(kBase, in btnBase),
                new(kEditor, in btnEditor),
                new(kPrimary, in btnPrimary),
                new(kHover, in btnHover),
                new(kMd, in btnMd),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
            ],
            debugEntries: [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 8, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 14, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/80; }")),
                new(kMd, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.Md, "Styles/Glass.ravia.css", 13, 5, "Button { @apply md:px-6; }")),
            ],
            publicClassDebugEntries: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, new StyleRuleDebugInfo(StyleOrigin.PublicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 1, 1, ".surface")),
            ]);
    }
}
