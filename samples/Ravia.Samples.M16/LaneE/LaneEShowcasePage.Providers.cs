using System.Text.Unicode;
using Acme.Controls;
#if DEBUG || RAVIA_DIAGNOSTICS
using Ravia.Diagnostics;
#endif

namespace Ravia.Samples.M16.LaneE;

public sealed partial class LaneEShowcasePage
{
    private const int MaxInspectorLines = 18;
    private const int LineBufferCapacityBytes = 192;

    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;

    private static readonly StyleOverride PaddingX20 = StyleOverride.Empty.WithPaddingX(20f);
    private static readonly StyleOverride ClearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
    private static readonly StyleOverride ClearInnerShadowOnly = StyleOverride.Empty.ClearInnerShadow();

    private static readonly ImmutableStyleProvider[] ProvidersWithDebug =
    [
        CreateDefaultProvider(includeDebug: true),
        CreateGlassProvider(includeDebug: true),
        CreateCompactProvider(includeDebug: true),
    ];

    private static readonly ImmutableStyleProvider[] ProvidersNoDebug =
    [
        CreateDefaultProvider(includeDebug: false),
        CreateGlassProvider(includeDebug: false),
        CreateCompactProvider(includeDebug: false),
    ];

#if DEBUG || RAVIA_DIAGNOSTICS
    private static readonly EffectiveStyleNameTable InspectorNames = new EffectiveStyleNameTable()
        .AddTarget(ButtonTarget, "Button")
        .AddScope(EditorScope, "editor")
        .AddVariant(PrimaryVariant, "primary")
        .AddClass(SurfaceClass, "surface");
#endif

    private static readonly string[] KeyPropertiesToDisplay =
    [
        "padding-left",
        "padding-top",
        "background",
        "border-width",
        "backdrop-glass",
        "inner-shadow",
    ];

    private readonly byte[][] _lineBuffers = CreateLineBuffers();
    private readonly int[] _lineLengths = new int[MaxInspectorLines];
    private readonly bool[] _lineIsPrimary = new bool[MaxInspectorLines];
    private int _cachedLineCount;

    private static byte[][] CreateLineBuffers()
    {
        var arr = new byte[MaxInspectorLines][];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = new byte[LineBufferCapacityBytes];
        }

        return arr;
    }

    private void WriteCachedLine(int index, string text, bool isPrimary)
    {
        if (index < 0 || index >= MaxInspectorLines)
        {
            return;
        }

        byte[] buf = _lineBuffers[index];
        _ = Utf8.FromUtf16(text.AsSpan(), buf.AsSpan(), out _, out int written, replaceInvalidSequences: true);
        _lineLengths[index] = written;
        _lineIsPrimary[index] = isPrimary;
    }

    private void RebuildInspectorSummaryCache()
    {
        ImmutableStyleProvider provider = GetActiveInspectorProvider();
        StyleScopeChain scopes = _useEditorScope ? StyleScopeChain.Empty.Push(EditorScope) : StyleScopeChain.Empty;
        StyleVariantId variant = _usePrimaryVariant ? PrimaryVariant : StyleVariantId.None;
        StyleConditionFlags conditions = StyleConditionFlags.None;
        if (_simulateHover)
        {
            conditions |= StyleConditionFlags.Hover;
        }

        if (_simulateFocus)
        {
            conditions |= StyleConditionFlags.Focus;
        }

        StyleOverride localOverride = BuildLocalOverride();
        int line = 0;

#if DEBUG || RAVIA_DIAGNOSTICS
        AccessibilityPreferences prefs = _simulateReducedTransparencyCpu
            ? new AccessibilityPreferences(prefersReducedTransparency: true)
            : AccessibilityPreferences.Default;
        RenderCapabilities caps = _simulateReducedTransparencyCpu
            ? RenderCapabilities.None
            : RenderCapabilities.StandardGpu;
        RaviaRendererBackendKind backend = _simulateReducedTransparencyCpu
            ? RaviaRendererBackendKind.BuiltInCpu
            : RaviaRendererBackendKind.HardwareGpu;

        ThemePalette activePalette = _effectiveColorScheme == SystemColorScheme.Light
            ? (provider.LightPaletteOverride ?? ThemePalettes.Light)
            : (provider.DarkPaletteOverride ?? ThemePalettes.Dark);

        var request = new EffectiveStyleInspectionRequest
        {
            Provider = provider,
            Target = ButtonTarget,
            Scopes = scopes,
            Variant = variant,
            IsUnstyled = _useUnstyled,
            ActiveConditions = conditions,
            Breakpoint = StyleBreakpointBucket.None,
            LocalClassOverride = localOverride,
            Names = InspectorNames,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = activePalette,
                RequestedColorScheme = _requestedColorScheme,
                EffectiveColorScheme = _effectiveColorScheme,
                ActiveCapabilities = caps,
                ActiveBackend = backend,
                AccessibilityPreferences = prefs,
                FocusRingMode = FocusRingMode.KeyboardOnly,
                IsInteractive = true,
                IsFocused = _simulateFocus,
                IsKeyboardFocus = _simulateFocus,
                LayoutBounds = new Ravia.Testing.UiRect(0f, 0f, 96f, 36f),
            },
        };

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(request);
        string scopeText = report.ScopeChain.Length == 0 ? "(none)" : report.ScopeChain[0].ScopeName ?? "scope";
        WriteCachedLine(
            line++,
            $"System: {report.DesignSystem.DesignSystemName} v{report.DesignSystem.ProviderVersion} | Scheme: {report.DesignSystem.EffectiveColorScheme} | DebugMeta: {(report.DesignSystem.HasDebugMetadata ? "yes" : "no (stripped)")} | Scope: {scopeText} | Unstyled: {(report.IsUnstyled ? "true" : "false")}",
            isPrimary: true);

        for (int i = 0; i < KeyPropertiesToDisplay.Length && line < MaxInspectorLines - 2; i++)
        {
            string propName = KeyPropertiesToDisplay[i];
            if (!report.TryGetProperty(propName, out DiagnosticsStylePropertyEntry? entry) || entry is null)
            {
                continue;
            }

            string winLabel = entry.Winner is { } w
                ? $"{w.Origin}/{w.State} ({FormatSourceLoc(w.SourceFile, w.Line)})"
                : "(no active winner)";
            WriteCachedLine(line++, $"  {propName}: {entry.EffectiveValue}  <- {winLabel}", isPrimary: true);

            if (entry.Discarded.Length > 0 && line < MaxInspectorLines - 2)
            {
                DiagnosticsStyleDeclaration topDisc = entry.Discarded[0];
                string more = entry.Discarded.Length > 1 ? $" (+{entry.Discarded.Length - 1} more)" : string.Empty;
                WriteCachedLine(
                    line++,
                    $"    discarded: [{topDisc.Status}] {topDisc.Origin}/{topDisc.State} = {topDisc.FormattedValue} ({FormatSourceLoc(topDisc.SourceFile, topDisc.Line)}){more}",
                    isPrimary: false);
            }
        }

        if (report.SafetyAdjustments.Length > 0 && line < MaxInspectorLines)
        {
            DiagnosticsStyleSafetyAdjustment firstSafety = report.SafetyAdjustments[0];
            string extra = report.SafetyAdjustments.Length > 1 ? $" (+{report.SafetyAdjustments.Length - 1} more)" : string.Empty;
            WriteCachedLine(line++, $"Safety: [{firstSafety.Kind}] {firstSafety.Summary}{extra}", isPrimary: false);
        }
        else if (line < MaxInspectorLines)
        {
            WriteCachedLine(line++, "Safety: (no forced adjustments active)", isPrimary: false);
        }
#else
        var ctx = new ComponentStyleContext(provider, ButtonTarget, variant, _useUnstyled, conditions, StyleBreakpointBucket.None, in scopes);
        StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, in localOverride);
        WriteCachedLine(
            line++,
            $"System: {provider.Name} v{provider.Version} | Release build: Ravia.Diagnostics & debug source maps stripped (0 B overhead)",
            isPrimary: true);
        WriteCachedLine(
            line++,
            $"Scope: {(_useEditorScope ? "editor" : "(none)")} | Variant: {(_usePrimaryVariant ? "primary" : "(none)")} | Unstyled: {(_useUnstyled ? "true" : "false")} | Origins: {trace.Origins.Length}",
            isPrimary: false);

        for (int i = 0; i < KeyPropertiesToDisplay.Length && line < MaxInspectorLines; i++)
        {
            string propName = KeyPropertiesToDisplay[i];
            if (trace.TryGetOrigin(propName, out StylePropertyOriginRecord rec))
            {
                WriteCachedLine(line++, $"  {propName} <- {rec.Origin}/{rec.State}", isPrimary: true);
            }
        }
#endif

        _cachedLineCount = line;
    }

#if DEBUG || RAVIA_DIAGNOSTICS
    private static string FormatSourceLoc(string? file, int line) =>
        string.IsNullOrEmpty(file) ? "no-debug-info" : $"{file}:{line}";
#endif

    private static ImmutableStyleProvider CreateDefaultProvider(bool includeDebug)
    {
        StyleOverride baseBtn = StyleOverride.Empty
            .WithPadding(8f, 16f)
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(6f, 12f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(8f));

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 2, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 7, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 3, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 4, 5, "Button { @apply hover:bg-accent-hover; }")),
            ]
            : [];

        return ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface)],
            debugEntries: debugEntries);
    }

    private static ImmutableStyleProvider CreateGlassProvider(bool includeDebug)
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithBackdropBlur(12f)
            .WithBackdropSaturation(1.35f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false)
            .WithLiquidGlass(18f, 0.55f, 0.28f, 0.78f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF48u)))
            .WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));

        StyleOverride baseBtn = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(4f, 8f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 8, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 14, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/80; }")),
            ]
            : [];

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface)],
            debugEntries: debugEntries);
    }

    private static ImmutableStyleProvider CreateCompactProvider(bool includeDebug)
    {
        StyleOverride baseBtn = StyleOverride.Empty
            .WithPadding(4f, 8f)
            .WithWidth(Dimension.Px(120f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(2f, 6f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 2, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 8, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 4, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 5, 5, "Button { @apply hover:bg-accent-hover; }")),
            ]
            : [];

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface)],
            debugEntries: debugEntries);
    }
}
