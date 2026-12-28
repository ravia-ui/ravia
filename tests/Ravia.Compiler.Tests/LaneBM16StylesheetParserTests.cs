using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave <c>9A</c> Slice <c>B9a</c> (<c>M16b</c> — Stylesheet Parser) blocking Must-Fail verification
/// (<c>B9a-MF1</c>–<c>B9a-MF7</c>).
/// </summary>
public sealed class LaneBM16StylesheetParserTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class ProjectOptionsProvider(string rootNamespace, string? projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = BuildOptions(rootNamespace, projectDir);

        private static AnalyzerConfigOptions BuildOptions(string rootNamespace, string? projectDir)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
            };
            if (projectDir is not null)
            {
                dict["build_property.ProjectDir"] = projectDir;
            }

            return new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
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

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, GeneratorDriverRunResult RunResult) RunStylesheetGenerator(
        (string Path, string Content)[] files,
        string? projectDir = "/app",
        bool includeRazorGenerator = false,
        string? extraCSharpSource = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] csTrees = extraCSharpSource is null ? [] : [CSharpSyntaxTree.ParseText(extraCSharpSource, parseOpts)];
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(csTrees);
        ISourceGenerator[] generators = includeRazorGenerator
            ? [new RaviaRazorGenerator().AsSourceGenerator(), new RaviaStylesheetGenerator().AsSourceGenerator()]
            : [new RaviaStylesheetGenerator().AsSourceGenerator()];

        var options = new ProjectOptionsProvider("M16B9aApp", projectDir);
        AdditionalText[] additional = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(files[i].Path, files[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: generators,
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out ImmutableArray<Diagnostic> diags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return (result.GeneratedTrees, diags, result);
    }

    private static ResolvedStylesheetCatalog ParseAndResolve(
        string? themeCss,
        (string SystemName, string Content)[] stylesheets,
        string? themeJson = null,
        StyleHashFunc? hashFunc = null)
    {
        var themeFiles = new List<ThemeSourceFile>();
        if (themeJson is not null)
        {
            themeFiles.Add(new ThemeSourceFile("/app/ravia.theme.json", themeJson, isCss: false));
        }

        if (themeCss is not null)
        {
            themeFiles.Add(new ThemeSourceFile("/app/ravia.theme.css", themeCss, isCss: true));
        }

        CustomThemeModel theme = themeFiles.Count == 0
            ? CustomThemeModel.Empty
            : CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(themeFiles));

        var docs = new List<ParsedStylesheetDocument>(stylesheets.Length);
        for (int i = 0; i < stylesheets.Length; i++)
        {
            var src = new StylesheetSourceFile(
                $"/app/Styles/{stylesheets[i].SystemName}.ravia.css",
                stylesheets[i].SystemName,
                stylesheets[i].Content);
            docs.Add(ComponentStyleParser.Parse(src));
        }

        return ComponentStyleResolver.Resolve(EquatableArray<ParsedStylesheetDocument>.FromList(docs), theme, hashFunc);
    }

    [Fact]
    public void B9a_MF1_CompanionDiskFixturesParseZeroDiagnosticsAndMatchTailwindAndTheme()
    {
        string fixturesRoot = Path.Combine(FindRepoRoot(), "samples", "Ravia.Samples.M16", "Fixtures");
        string themeCss = File.ReadAllText(Path.Combine(fixturesRoot, "ravia.theme.css"));
        string defaultCss = File.ReadAllText(Path.Combine(fixturesRoot, "Styles", "Default.ravia.css"));
        string glassCss = File.ReadAllText(Path.Combine(fixturesRoot, "Styles", "Glass.ravia.css"));
        string compactCss = File.ReadAllText(Path.Combine(fixturesRoot, "Styles", "Compact.ravia.css"));

        // 1. End-to-end RaviaStylesheetGenerator with manifest targets produces 0 diagnostics and emits RaviaStyleProviders.g.cs in B9b.
        const string fixtureManifests = """
            [assembly: global::Ravia.RaviaStyleManifest("Acme/Panel")]
            [assembly: global::Ravia.RaviaStyleManifest("Acme/Toolbar")]
            [assembly: global::Ravia.RaviaStyleManifest("Ravia.Controls/Slider", parts: "thumb")]
            """;
        (ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> diags, _) = RunStylesheetGenerator(
            [
                ("/app/ravia.theme.css", themeCss),
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
            ],
            extraCSharpSource: fixtureManifests);
        Assert.Empty(diags);
        Assert.Contains(trees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));

        // 2. Direct parser + resolver IR matches TailwindParser + CustomThemeModel exactly.
        ResolvedStylesheetCatalog catalog = ParseAndResolve(
            themeCss,
            [
                ("Default", defaultCss),
                ("Glass", glassCss),
                ("Compact", compactCss),
            ]);

        Assert.True(catalog.Diagnostics.IsEmpty, string.Join("; ", catalog.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.False(catalog.HasImplicitDefault);
        Assert.Equal(3, catalog.Systems.Length);

        // Glass system checks
        Assert.True(catalog.TryGetSystem("Glass", out ResolvedStyleSystem glass));
        Assert.Equal(Ravia.Compiler.Styling.StyleIdentityHash.ForDesignSystem("Glass"), glass.SystemIdHash);
        Assert.True(glass.TryGetRule("Button", part: null, scope: null, variant: null, out ResolvedStyleRule glassBtn));
        Assert.True(glassBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket glassBtnBase));
        Assert.Equal(16f, glassBtnBase.Patch.PaddingLeft);
        Assert.Equal(16f, glassBtnBase.Patch.PaddingRight);
        Assert.Equal(8f, glassBtnBase.Patch.PaddingTop);
        Assert.Equal(8f, glassBtnBase.Patch.PaddingBottom);
        Assert.Equal(14f, glassBtnBase.Patch.RadiusTopLeft); // rounded-xl == 14f
        Assert.Equal(TailwindDimension.Px(96f), glassBtnBase.Patch.MinWidth);
        Assert.Equal((ushort)25, glassBtnBase.Patch.TextColor.CustomSlotIndex); // content == slot 25
        Assert.Equal(TailwindColor.FromTheme("Surface", 102), glassBtnBase.Patch.Background); // bg-surface/40 == 102
        Assert.Equal(1f, glassBtnBase.Patch.BorderWidth);
        Assert.Equal(0xFFFFFF40u, glassBtnBase.Patch.BorderColor.LiteralRgba8);
        Assert.True((glassBtnBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.BackdropGlass) != 0);
        Assert.True((glassBtnBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0);

        Assert.True(glassBtn.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket glassBtnHover));
        Assert.Equal((ushort)24, glassBtnHover.Patch.Background.CustomSlotIndex); // brand == slot 24
        Assert.Equal((byte)204, glassBtnHover.Patch.Background.AlphaScale); // /80 == 204

        Assert.True(glass.TryGetRule("Button", part: null, scope: null, variant: "primary", out ResolvedStyleRule glassPrimary));
        Assert.True(glassPrimary.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket glassPrimaryBase));
        Assert.Equal((ushort)24, glassPrimaryBase.Patch.Background.CustomSlotIndex);

        Assert.True(glass.TryGetRule("Slider", part: "thumb", scope: null, variant: null, out ResolvedStyleRule sliderThumb));
        Assert.True(sliderThumb.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket thumbBase));
        Assert.Equal(999f, thumbBase.Patch.RadiusTopLeft); // rounded-full == 999f
        Assert.Equal((ushort)24, thumbBase.Patch.Background.CustomSlotIndex);

        Assert.True(glass.TryGetRule("Button", part: null, scope: "editor", variant: null, out ResolvedStyleRule glassEditorBtn));
        Assert.True(glassEditorBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket glassEditorBase));
        Assert.Equal(4f, glassEditorBase.Patch.PaddingTop);
        Assert.Equal(8f, glassEditorBase.Patch.PaddingLeft);

        // Compact system checks
        Assert.True(catalog.TryGetSystem("Compact", out ResolvedStyleSystem compact));
        Assert.True(compact.TryGetToken(ThemeTokenKind.Spacing, "control", out CustomThemeTokenEntry compactSpacing));
        Assert.Equal(4f, compactSpacing.ValuePx);
        Assert.True(compact.TryGetRule("Toolbar", part: null, scope: null, variant: null, out ResolvedStyleRule compactToolbar));
        Assert.True(compactToolbar.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket compactToolbarBase));
        Assert.Equal(4f, compactToolbarBase.Patch.GapRow);
        Assert.Equal(4f, compactToolbarBase.Patch.GapColumn);

        Assert.True(compact.TryGetClass("surface", out ResolvedStyleRule compactSurface));
        Assert.True(compactSurface.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket compactSurfaceBase));
        Assert.Equal(0f, compactSurfaceBase.Patch.BorderWidth);
        Assert.True((compactSurfaceBase.Patch.StyleOverrideMaskBits & (ulong)Ravia.StyleOverrideMask.BorderWidth) != 0);
        Assert.True((compactSurfaceBase.Patch.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.ClearPerSideBorders) != 0);

        // 3. ravia.theme.json interop + implicit Default when Default.ravia.css is omitted.
        const string jsonTheme = """
            {
              "colors": {
                "brand": { "light": "#2563EB", "dark": "#60A5FA" },
                "content": { "light": "#18181B", "dark": "#F4F4F5" }
              }
            }
            """;
        ResolvedStylesheetCatalog jsonCatalog = ParseAndResolve(
            themeCss: null,
            stylesheets: [("Glass", "Button { background: var(--color-brand); text-color: var(--color-content); }")],
            themeJson: jsonTheme);
        Assert.True(jsonCatalog.Diagnostics.IsEmpty);
        Assert.True(jsonCatalog.HasImplicitDefault);
        Assert.True(jsonCatalog.TryGetSystem("glass", out ResolvedStyleSystem jsonGlass));
        Assert.True(jsonGlass.TryGetRule("Button", null, null, null, out ResolvedStyleRule jsonBtn));
        Assert.True(jsonBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket jsonBtnBase));
        Assert.Equal((ushort)24, jsonBtnBase.Patch.Background.CustomSlotIndex);
        Assert.Equal((ushort)25, jsonBtnBase.Patch.TextColor.CustomSlotIndex);

        // 4. Empty Styles/ yields ResolvedStylesheetCatalog.Empty with HasImplicitDefault = false.
        ResolvedStylesheetCatalog emptyCatalog = ComponentStyleResolver.Resolve(EquatableArray<ParsedStylesheetDocument>.Empty, CustomThemeModel.Empty);
        Assert.False(emptyCatalog.HasImplicitDefault);
        Assert.True(emptyCatalog.Systems.IsEmpty);
        Assert.True(emptyCatalog.Diagnostics.IsEmpty);
    }

    [Fact]
    public void B9a_MF2_MixedApplyUtilityRankChannelsAndRtlPeers()
    {
        const string themeCss = """
            @theme {
                --color-brand: #2563EB;
                --spacing-control: 8px;
            }
            """;

        const string css = """
            .btn-helper {
                @apply px-4 hover:bg-brand disabled:opacity-50;
            }
            Acme/Button {
                @apply px-5 p-4;
                @apply disabled:opacity-50 sm:hover:bg-brand/80;
            }
            Card {
                @apply px-5;
                padding: 4px 8px;
                padding-left: 0px;
            }
            Divider {
                @apply border-0;
                border-top-width: 2px;
            }
            FxClearOne {
                @apply backdrop-glass-md shadow-inner;
                @apply backdrop-glass-none;
            }
            FxClearBoth {
                @apply backdrop-glass-md shadow-inner;
                @apply backdrop-glass-none shadow-inner-none;
            }
            RtlApply {
                @apply ps-4 pe-2;
            }
            RtlDirect {
                padding-inline-start: 12px;
                padding-inline-end: 4px;
                margin-inline-start: 6px;
                margin-inline-end: -2px;
            }
            MultiBucketHost {
                @apply btn-helper;
                background: #112233;
            }
            MergeTarget { width: 100px; }
            MergeTarget { height: 40px; }
            @scope editor { MergeTarget { padding-top: 2px; } }
            @scope editor { MergeTarget { padding-bottom: 6px; } }
            """;

        ResolvedStylesheetCatalog catalog = ParseAndResolve(themeCss, [("Default", css)]);
        Assert.True(catalog.Diagnostics.IsEmpty, string.Join("; ", catalog.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.True(catalog.TryGetSystem("Default", out ResolvedStyleSystem sys));

        // 1. Utility rank inside single @apply: `@apply px-5 p-4;` -> r0 (p-4=16) then r1 (px-5=20) preserves horizontal 20px.
        Assert.True(sys.TryGetRule("Acme/Button", null, null, null, out ResolvedStyleRule btn));
        Assert.True(btn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket btnBase));
        Assert.Equal(16f, btnBase.Patch.PaddingTop);
        Assert.Equal(16f, btnBase.Patch.PaddingBottom);
        Assert.Equal(20f, btnBase.Patch.PaddingLeft);
        Assert.Equal(20f, btnBase.Patch.PaddingRight);

        // disabled: and sm:hover: buckets
        Assert.True(btn.TryGetBucket(StyleConditionBucketKind.Disabled, StyleBreakpointBucketKind.None, out ResolvedStyleBucket btnDisabled));
        Assert.Equal(0.5f, btnDisabled.Patch.Opacity);
        Assert.True((btnDisabled.Patch.StyleOverrideMaskBits & (ulong)Ravia.StyleOverrideMask.Opacity) != 0);

        Assert.True(btn.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.Sm, out ResolvedStyleBucket btnSmHover));
        Assert.Equal((ushort)24, btnSmHover.Patch.Background.CustomSlotIndex);
        Assert.Equal((byte)204, btnSmHover.Patch.Background.AlphaScale);

        // 2. Interleaved @apply + shorthand + longhand respects source order.
        Assert.True(sys.TryGetRule("Card", null, null, null, out ResolvedStyleRule card));
        Assert.True(card.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket cardBase));
        Assert.Equal(4f, cardBase.Patch.PaddingTop);
        Assert.Equal(8f, cardBase.Patch.PaddingRight);
        Assert.Equal(4f, cardBase.Patch.PaddingBottom);
        Assert.Equal(0f, cardBase.Patch.PaddingLeft);

        // 3. border-0 + border-top-width keeps ClearPerSideBorders + BorderTop without clobbering BorderWidth=0.
        Assert.True(sys.TryGetRule("Divider", null, null, null, out ResolvedStyleRule divider));
        Assert.True(divider.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket divBase));
        Assert.Equal(0f, divBase.Patch.BorderWidth);
        Assert.True((divBase.Patch.StyleOverrideMaskBits & (ulong)Ravia.StyleOverrideMask.BorderWidth) != 0);
        Assert.True((divBase.Patch.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.ClearPerSideBorders) != 0);
        Assert.True((divBase.Patch.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderTop) != 0);
        Assert.Equal(2f, divBase.Patch.LayoutPatch.BorderTopPx);

        // 4. FX clear isolation: backdrop-glass-none leaves shadow-inner intact; shadow-inner-none clears it.
        Assert.True(sys.TryGetRule("FxClearOne", null, null, null, out ResolvedStyleRule fxOne));
        Assert.True(fxOne.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket fxOneBase));
        Assert.Equal(ResolvedNodeFxPatchMask.None, fxOneBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.BackdropGlass);
        Assert.True((fxOneBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.True((fxOneBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0);

        Assert.True(sys.TryGetRule("FxClearBoth", null, null, null, out ResolvedStyleRule fxBoth));
        Assert.True(fxBoth.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket fxBothBase));
        Assert.True((fxBothBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.True((fxBothBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0);
        Assert.Equal(ResolvedNodeFxPatchMask.None, fxBothBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow);

        // 5. RTL peer edges for @apply ps-4/pe-2 and direct padding-inline-start/end + margin-inline-start/end.
        Assert.True(sys.TryGetRule("RtlApply", null, null, null, out ResolvedStyleRule rtlApply));
        Assert.True(rtlApply.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket rtlApplyBase));
        Assert.Equal(16f, rtlApplyBase.Patch.PaddingLeft);
        Assert.Equal(8f, rtlApplyBase.Patch.PaddingRight);
        Assert.NotNull(rtlApplyBase.RtlPeer);
        Assert.Equal(8f, rtlApplyBase.RtlPeer!.PaddingLeft);
        Assert.Equal(16f, rtlApplyBase.RtlPeer.PaddingRight);

        Assert.True(sys.TryGetRule("RtlDirect", null, null, null, out ResolvedStyleRule rtlDirect));
        Assert.True(rtlDirect.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket rtlDirectBase));
        Assert.Equal(12f, rtlDirectBase.Patch.PaddingLeft);
        Assert.Equal(4f, rtlDirectBase.Patch.PaddingRight);
        Assert.Equal(6f, rtlDirectBase.Patch.MarginLeft);
        Assert.Equal(-2f, rtlDirectBase.Patch.MarginRight);
        Assert.NotNull(rtlDirectBase.RtlPeer);
        Assert.Equal(4f, rtlDirectBase.RtlPeer!.PaddingLeft);
        Assert.Equal(12f, rtlDirectBase.RtlPeer.PaddingRight);
        Assert.Equal(-2f, rtlDirectBase.RtlPeer.MarginLeft);
        Assert.Equal(6f, rtlDirectBase.RtlPeer.MarginRight);

        // 6. Multi-bucket helper preserves Hover & Disabled buckets when composed with base declarations.
        Assert.True(sys.TryGetRule("MultiBucketHost", null, null, null, out ResolvedStyleRule multiHost));
        Assert.True(multiHost.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket multiBase));
        Assert.Equal(16f, multiBase.Patch.PaddingLeft);
        Assert.Equal(0x112233FFu, multiBase.Patch.Background.LiteralRgba8);
        Assert.True(multiHost.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket multiHover));
        Assert.Equal((ushort)24, multiHover.Patch.Background.CustomSlotIndex);
        Assert.True(multiHost.TryGetBucket(StyleConditionBucketKind.Disabled, StyleBreakpointBucketKind.None, out ResolvedStyleBucket multiDisabled));
        Assert.Equal(0.5f, multiDisabled.Patch.Opacity);

        // 7. Repeated Target & @scope blocks merge in source order.
        Assert.True(sys.TryGetRule("MergeTarget", null, null, null, out ResolvedStyleRule merged));
        Assert.True(merged.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket mergedBase));
        Assert.Equal(TailwindDimension.Px(100f), mergedBase.Patch.Width);
        Assert.Equal(TailwindDimension.Px(40f), mergedBase.Patch.Height);

        Assert.True(sys.TryGetRule("MergeTarget", null, "editor", null, out ResolvedStyleRule mergedScoped));
        Assert.True(mergedScoped.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket mergedScopedBase));
        Assert.Equal(2f, mergedScopedBase.Patch.PaddingTop);
        Assert.Equal(6f, mergedScopedBase.Patch.PaddingBottom);

        // 8. Round-1 regressions: helper-vs-utility source-order barriers, mutually exclusive EffectFlags,
        //    explicit shadow/FX color preservation, color-only FX helper geometry preservation, and ring/blur payloads.
        const string r1Css = """
            .tight { padding: 4px; }
            .re-glass { @apply backdrop-glass-md; }
            .no-fx { @apply shadow-none ring-0 backdrop-blur-none; }
            .with-fx { @apply shadow-md ring-2 ring-brand backdrop-blur-md blur-sm; }
            .base-is { @apply shadow-inner-lg; }
            .tint-is { @apply shadow-inner-brand; }
            HelperAfterHigherRank { @apply px-5 tight; }
            GlassAfterClear { @apply backdrop-glass-none re-glass; }
            NoFxThenWithFx { @apply no-fx with-fx; }
            WithFxThenNoFx { @apply with-fx no-fx; }
            ExplicitShadowColor {
                @apply shadow-brand;
                @apply shadow-md;
            }
            ExplicitInnerColor {
                @apply shadow-inner-brand;
                @apply shadow-inner-md;
            }
            ColorOnlyInnerHelper { @apply base-is tint-is; }
            """;

        ResolvedStylesheetCatalog r1Cat = ParseAndResolve(themeCss, [("Default", r1Css)]);
        Assert.True(r1Cat.Diagnostics.IsEmpty, string.Join("; ", r1Cat.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.True(r1Cat.TryGetSystem("Default", out ResolvedStyleSystem r1Sys));

        Assert.True(r1Sys.TryGetRule("HelperAfterHigherRank", null, null, null, out ResolvedStyleRule hhr));
        Assert.True(hhr.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket hhrBase));
        Assert.Equal(4f, hhrBase.Patch.PaddingLeft);
        Assert.Equal(4f, hhrBase.Patch.PaddingRight);

        Assert.True(r1Sys.TryGetRule("GlassAfterClear", null, null, null, out ResolvedStyleRule gac));
        Assert.True(gac.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket gacBase));
        Assert.True((gacBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.BackdropGlass) != 0);
        Assert.Equal(ResolvedNodeFxPatchMask.None, gacBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearBackdropGlass);

        Assert.True(r1Sys.TryGetRule("NoFxThenWithFx", null, null, null, out ResolvedStyleRule nfWf));
        Assert.True(nfWf.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket nfWfBase));
        Assert.Equal(ResolvedNodeEffectFlags.None, nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared);
        Assert.True((nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingSet) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingCleared);
        Assert.Equal(2f, nfWfBase.Patch.RingSpreadPx);
        Assert.Equal((ushort)24, nfWfBase.Patch.RingColor.CustomSlotIndex);
        Assert.True((nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurSet) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurCleared);
        Assert.True(nfWfBase.Patch.BackdropBlurPx > 0f);
        Assert.True((nfWfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.ForegroundBlurSet) != 0);
        Assert.True(nfWfBase.Patch.ForegroundBlurPx > 0f);

        Assert.True(r1Sys.TryGetRule("WithFxThenNoFx", null, null, null, out ResolvedStyleRule wfNf));
        Assert.True(wfNf.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket wfNfBase));
        Assert.True((wfNfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) != 0);
        Assert.True((wfNfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingCleared) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, wfNfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingSet);
        Assert.True((wfNfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurCleared) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, wfNfBase.Patch.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurSet);

        Assert.True(r1Sys.TryGetRule("ExplicitShadowColor", null, null, null, out ResolvedStyleRule esc));
        Assert.True(esc.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket escBase));
        Assert.Equal((ushort)24, escBase.Patch.ShadowColor.CustomSlotIndex);
        Assert.True(escBase.Patch.ShadowBlur > 0f);

        Assert.True(r1Sys.TryGetRule("ExplicitInnerColor", null, null, null, out ResolvedStyleRule eic));
        Assert.True(eic.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket eicBase));
        Assert.Equal((ushort)24, eicBase.Patch.FxPatch.InnerShadowColor.CustomSlotIndex);
        Assert.True(eicBase.Patch.FxPatch.InnerShadowBlur > 0f);

        Assert.True(r1Sys.TryGetRule("ColorOnlyInnerHelper", null, null, null, out ResolvedStyleRule coih));
        Assert.True(coih.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket coihBase));
        Assert.Equal((ushort)24, coihBase.Patch.FxPatch.InnerShadowColor.CustomSlotIndex);
        Assert.True(coihBase.Patch.FxPatch.InnerShadowBlur > 0f);
        Assert.True((coihBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0);
        Assert.True((coihBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadowColor) != 0);

        // 8b. Round-2 regressions: clear-then-tint helper classes preserve ShadowColorExplicit and Clear* geometry resets.
        const string r2Css = """
            .reset-tint-shadow { @apply shadow-none; @apply shadow-brand; }
            .clear-tint-is { @apply shadow-inner-none; @apply shadow-inner-brand; }
            .clear-tint-ring { @apply ring-0; @apply ring-brand; }
            ShadowResetThenPreset { @apply reset-tint-shadow; @apply shadow-md; }
            InnerClearedByTintHelper { @apply shadow-inner-lg; @apply clear-tint-is; }
            InnerTintThenPreset { @apply clear-tint-is; @apply shadow-inner-md; }
            RingClearedByTintHelper { @apply ring-2; @apply clear-tint-ring; }
            """;
        ResolvedStylesheetCatalog r2Cat = ParseAndResolve(themeCss, [("Default", r2Css)]);
        Assert.True(r2Cat.Diagnostics.IsEmpty, string.Join("; ", r2Cat.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.True(r2Cat.TryGetSystem("Default", out ResolvedStyleSystem r2Sys));

        Assert.True(r2Sys.TryGetRule("ShadowResetThenPreset", null, null, null, out ResolvedStyleRule srtp));
        Assert.True(srtp.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket srtpBase));
        Assert.Equal((ushort)24, srtpBase.Patch.ShadowColor.CustomSlotIndex);
        Assert.True(srtpBase.Patch.ShadowBlur > 0f);
        Assert.Equal(ResolvedNodeEffectFlags.None, srtpBase.Patch.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared);

        Assert.True(r2Sys.TryGetRule("InnerClearedByTintHelper", null, null, null, out ResolvedStyleRule icth));
        Assert.True(icth.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket icthBase));
        Assert.True((icthBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0);
        Assert.Equal(ResolvedNodeFxPatchMask.None, icthBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow);
        Assert.Equal(0f, icthBase.Patch.FxPatch.InnerShadowBlur);
        Assert.Equal((ushort)24, icthBase.Patch.FxPatch.InnerShadowColor.CustomSlotIndex);

        Assert.True(r2Sys.TryGetRule("InnerTintThenPreset", null, null, null, out ResolvedStyleRule ittp));
        Assert.True(ittp.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket ittpBase));
        Assert.Equal(ResolvedNodeFxPatchMask.None, ittpBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.ClearInnerShadow);
        Assert.True((ittpBase.Patch.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0);
        Assert.True(ittpBase.Patch.FxPatch.InnerShadowBlur > 0f);
        Assert.Equal((ushort)24, ittpBase.Patch.FxPatch.InnerShadowColor.CustomSlotIndex);

        Assert.True(r2Sys.TryGetRule("RingClearedByTintHelper", null, null, null, out ResolvedStyleRule rcth));
        Assert.True(rcth.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket rcthBase));
        Assert.True((rcthBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingCleared) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, rcthBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingSet);
        Assert.Equal(0f, rcthBase.Patch.RingSpreadPx);
        Assert.Equal((ushort)24, rcthBase.Patch.RingColor.CustomSlotIndex);

        // 9. Prefixed isVariant / isPrefixed restrictions and unsupported non-M16 @apply utilities emit RAV091 (never silently dropped).
        string[] rejectedApply =
        [
            "Button { @apply disabled:dir-rtl; }",
            "Button { @apply hover:ps-safe; }",
            "Button { @apply sm:transition-all; }",
            "Button { @apply disabled:animate-spin; }",
            "Button { @apply hover:ripple-accent; }",
            "Button { @apply text-center; }",
            "Button { @apply bg-gradient-to-r; }",
        ];
        foreach (string snippet in rejectedApply)
        {
            ResolvedStylesheetCatalog rejCat = ParseAndResolve(themeCss, [("Default", snippet)]);
            Assert.Contains(rejCat.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV091");
        }

        // 10. Windows backslash path duplicate system diagnostic extracts basename cleanly on all OSes.
        ParsedStylesheetDocument winDoc1 = ComponentStyleParser.Parse(new StylesheetSourceFile(@"C:\app\Styles\Glass.ravia.css", "Glass", "Button { width: 10px; }"));
        ParsedStylesheetDocument winDoc2 = ComponentStyleParser.Parse(new StylesheetSourceFile(@"C:\app\Styles\glass.ravia.css", "glass", "Button { width: 20px; }"));
        ResolvedStylesheetCatalog winDup = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([winDoc1, winDoc2]),
            CustomThemeModel.Empty);
        Assert.Contains(
            winDup.Diagnostics.AsImmutableArray(),
            d => d.DiagnosticId == "RAV093" && d.Message.Contains("'Glass.ravia.css'", StringComparison.Ordinal) && !d.Message.Contains("C:\\", StringComparison.Ordinal));
    }

    [Fact]
    public void B9a_MF3_UnsupportedSyntaxEmitsRav090WithExactSpanAcrossLineEndings()
    {
        string[] invalidSnippets =
        [
            "Panel Button { width: 10px; }",
            "Panel > Button { width: 10px; }",
            "Panel + Button { width: 10px; }",
            "Panel ~ Button { width: 10px; }",
            "Button:hover { width: 10px; }",
            "Button[disabled] { width: 10px; }",
            "#main { width: 10px; }",
            "* { width: 10px; }",
            "@container (min-width: 400px) { Button { width: 10px; } }",
            "@media (min-width: 640px) { Button { width: 10px; } }",
            "@scope a { @scope b { Button { width: 10px; } } }",
            "@scope a { .cls { width: 10px; } }",
            ".glass { border-width: 1px; }\nButton { @apply hover:glass; }",
            "/* unclosed comment\nButton { width: 10px; }",
            "Button { width: 10px height: 20px; }",
            "Button {\n    width: 10px\n    height: 20px;\n}",
            "Button {\n    @apply px-4\n    width: 10px;\n}",
        ];

        foreach (string snippet in invalidSnippets)
        {
            ResolvedStylesheetCatalog catalog = ParseAndResolve(themeCss: null, [("Bad", snippet)]);
            Assert.Contains(catalog.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV090");
        }

        // Exact line/col SourceSpan across LF, CRLF, and CR line endings.
        foreach (string nl in new[] { "\n", "\r\n", "\r" })
        {
            string docText = $"/* header */{nl}Button {{ width: 10px; }}{nl}  Panel > Button {{ width: 20px; }}";
            ParsedStylesheetDocument parsed = ComponentStyleParser.Parse(
                new StylesheetSourceFile("/app/Styles/LineTest.ravia.css", "LineTest", docText));
            StylesheetDiagnostic diag = Assert.Single(parsed.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV090");
            Assert.Equal("/app/Styles/LineTest.ravia.css", diag.FilePath);
            Assert.Equal(3, diag.Span.Line);
            Assert.Equal(3, diag.Span.Column);
        }

        // Empty blocks and optional trailing ';' before '}' are valid.
        ResolvedStylesheetCatalog valid = ParseAndResolve(
            themeCss: null,
            [("Ok", "Button { } .empty { } @scope editor { } Slider { @part thumb { width: 12px } }")]);
        Assert.True(valid.Diagnostics.IsEmpty);
    }

    [Fact]
    public void B9a_MF4_InvalidPropertiesUnitsValuesAndDuplicateAliasesEmitRav091()
    {
        string[] invalidDecls =
        [
            "Button { unknown-prop: 10px; }",
            "Button { @apply:backdrop-glass: 10px; }",
            "Button { width: 2em; }",
            "Button { padding: 50%; }",
            "Button { margin: auto; }",
            "Button { margin-left: auto; }",
            "Button { line-height: 1.5; }",
            "Button { border-radius: 8px / 4px; }",
            "Button { background: #1234; }",
            "Button { width: 10; }",
            "Button { width: NaNpx; }",
            "Button { width: Infinitypx; }",
            "Button { padding-top: -4px; }",
            "Button { border-width: -1px; }",
            "Button { font-size: 0px; }",
            "Button { font-size: -12px; }",
            "Button { line-height: 0px; }",
            "Button { color: #111111; text-color: #222222; }",
            "Button { background: #111111; background-color: #222222; }",
            "Button { width: 10px; width: 20px; }",
        ];

        foreach (string css in invalidDecls)
        {
            ResolvedStylesheetCatalog catalog = ParseAndResolve(themeCss: null, [("BadProp", css)]);
            Assert.True(
                catalog.Diagnostics.AsImmutableArray().Any(d => d.DiagnosticId == "RAV091"),
                $"Expected RAV091 for: {css}");
        }

        // Valid edge cases: line-height normal (0f) & px, signed margin, 3/6/8-digit hex, shorthand+longhand, -0px -> +0f.
        const string validCss = """
            Button {
                line-height: normal;
                margin-top: -8px;
                background: #ABC;
                border-color: #11223380;
                text-color: transparent;
                width: 50%;
                min-width: auto;
                padding: 4px 8px;
                padding-left: -0px;
                flex-direction: row-reverse;
                align-items: center;
                justify-content: space-between;
                font-weight: 600;
            }
            Text { line-height: 20px; font-size: 14px; }
            """;

        ResolvedStylesheetCatalog ok = ParseAndResolve(themeCss: null, [("Valid", validCss)]);
        Assert.True(ok.Diagnostics.IsEmpty, string.Join("; ", ok.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.True(ok.TryGetSystem("Valid", out ResolvedStyleSystem sys));
        Assert.True(sys.TryGetRule("Button", null, null, null, out ResolvedStyleRule btn));
        Assert.True(btn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket btnBase));
        Assert.Equal(0f, btnBase.Patch.LineHeight);
        Assert.Equal(-8f, btnBase.Patch.MarginTop);
        Assert.Equal(0xAABBCCFFu, btnBase.Patch.Background.LiteralRgba8);
        Assert.Equal(0x11223380u, btnBase.Patch.BorderColor.LiteralRgba8);
        Assert.Equal("Transparent", btnBase.Patch.TextColor.ThemeEnumMember);
        Assert.Equal(0L, BitConverter.DoubleToInt64Bits(btnBase.Patch.PaddingLeft));
    }

    [Fact]
    public void B9a_MF5_PerSystemThemeOverlayAndColorValidation()
    {
        const string rootTheme = """
            @theme {
                --color-base-only: #123456;
                --spacing-control: 8px;
                --spacing-pad: var(--spacing-control);
                --radius-control: 6px;
            }
            @theme dark {
                --color-only-dark: #ABCDEF;
            }
            """;

        // 1. Compact overrides --spacing-control -> 4px; root --spacing-pad re-resolves to 4px; base-only color valid; border-top-left-radius accepts --radius-*.
        const string compactCss = """
            @theme { --spacing-control: 4px; }
            Button {
                padding: var(--spacing-pad);
                border-top-left-radius: var(--radius-control);
                background: var(--color-base-only);
                text-color: var(--color-accent);
            }
            """;
        ResolvedStylesheetCatalog ok = ParseAndResolve(rootTheme, [("Compact", compactCss)]);
        Assert.True(ok.Diagnostics.IsEmpty, string.Join("; ", ok.Diagnostics.AsImmutableArray().Select(d => $"{d.DiagnosticId}: {d.Message}")));
        Assert.True(ok.TryGetSystem("Compact", out ResolvedStyleSystem compact));
        Assert.True(compact.TryGetToken(ThemeTokenKind.Spacing, "pad", out CustomThemeTokenEntry padToken));
        Assert.Equal(4f, padToken.ValuePx);
        Assert.True(compact.TryGetRule("Button", null, null, null, out ResolvedStyleRule btn));
        Assert.True(btn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket btnBase));
        Assert.Equal(4f, btnBase.Patch.PaddingTop);
        Assert.Equal(6f, btnBase.Patch.RadiusTopLeft);
        Assert.Equal("Accent", btnBase.Patch.TextColor.ThemeEnumMember);

        // 2. Dark-only color (!HasExplicitLight) and unknown --color-* emit RAV091.
        ResolvedStylesheetCatalog darkOnly = ParseAndResolve(rootTheme, [("Bad1", "Button { background: var(--color-only-dark); }")]);
        Assert.Contains(darkOnly.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV091");

        ResolvedStylesheetCatalog unknownColor = ParseAndResolve(rootTheme, [("Bad2", "Button { background: var(--color-missing); }")]);
        Assert.Contains(unknownColor.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV091");

        // 3. Mixed kind (padding-top: var(--radius-control)), @theme dark in Styles/*.ravia.css, --color-* in Styles/*.ravia.css, unknown var(--spacing-*), and overlay cycle -> RAV092.
        string[] badTokenCases =
        [
            "Button { padding-top: var(--radius-control); }",
            "@theme dark { --color-brand: #FFFFFF; }",
            "@theme { --color-brand: #FFFFFF; }",
            "Button { padding-top: var(--spacing-nope); }",
            "@theme { --spacing-control: var(--spacing-pad); }",
        ];

        foreach (string css in badTokenCases)
        {
            ResolvedStylesheetCatalog bad = ParseAndResolve(rootTheme, [("BadTok", css)]);
            Assert.True(
                bad.Diagnostics.AsImmutableArray().Any(d => d.DiagnosticId == "RAV092"),
                $"Expected RAV092 for: {css}");
        }
    }

    [Fact]
    public void B9a_MF6_DuplicateSystemsClassesUtilityCollisionsApplyCyclesAndHashCollisions()
    {
        const string rootTheme = "@theme { --color-brand: #2563EB; }";

        // 1. Duplicate normalized system name (Glass vs glass) -> RAV093.
        ResolvedStylesheetCatalog dupSys = ParseAndResolve(
            rootTheme,
            [
                ("Glass", "Button { width: 80px; }"),
                ("glass", "Button { width: 90px; }"),
            ]);
        Assert.Contains(dupSys.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV093");

        // 2. Duplicate .class in one file -> RAV093.
        ResolvedStylesheetCatalog dupClass = ParseAndResolve(
            rootTheme,
            [("Default", ".card { width: 80px; } .card { height: 40px; }")]);
        Assert.Contains(dupClass.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV093");

        // 3. Utility/class collisions -> RAV093.
        foreach (string badClass in new[] { "px-5", "bg-brand", "flex", "border-0", "shadow-inner", "hover", "inline-flex" })
        {
            ResolvedStylesheetCatalog col = ParseAndResolve(
                rootTheme,
                [("Default", $".{badClass} {{ width: 10px; }}")]);
            Assert.True(
                col.Diagnostics.AsImmutableArray().Any(d => d.DiagnosticId == "RAV093"),
                $"Expected RAV093 utility collision for '.{badClass}'.");
        }

        // 4. Cyclic @apply (.a -> .b -> .a and self-cycle) -> RAV097.
        ResolvedStylesheetCatalog cycle2 = ParseAndResolve(
            rootTheme,
            [("Default", ".a { @apply b; } .b { @apply a; } Button { @apply a; }")]);
        Assert.Contains(cycle2.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV097");

        ResolvedStylesheetCatalog selfCycle = ParseAndResolve(
            rootTheme,
            [("Default", ".self { @apply self; }")]);
        Assert.Contains(selfCycle.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV097");

        // 5. Deep 1,500-node acyclic @apply chain resolves iteratively without stack overflow.
        var deepSb = new StringBuilder();
        deepSb.AppendLine(".h0 { width: 42px; }");
        for (int i = 1; i <= 1500; i++)
        {
            deepSb.Append(".h").Append(i).Append(" { @apply h").Append(i - 1).AppendLine("; }");
        }

        deepSb.AppendLine("Button { @apply h1500; }");
        ResolvedStylesheetCatalog deepOk = ParseAndResolve(rootTheme, [("Default", deepSb.ToString())]);
        Assert.True(deepOk.Diagnostics.IsEmpty);
        Assert.True(deepOk.TryGetSystem("Default", out ResolvedStyleSystem deepSys));
        Assert.True(deepSys.TryGetRule("Button", null, null, null, out ResolvedStyleRule deepBtn));
        Assert.True(deepBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket deepBase));
        Assert.Equal(TailwindDimension.Px(42f), deepBase.Patch.Width);

        // 6. Injected 64-bit hash collision -> RAV099.
        StyleHashFunc collidingHash = static (prefix, _, _) => prefix switch
        {
            "target:ravia/" or "target:" => 0xDEAD_BEEF_CAFE_0001UL,
            _ => 0xDEAD_BEEF_CAFE_0002UL,
        };
        ResolvedStylesheetCatalog hashCol = ParseAndResolve(
            rootTheme,
            [
                ("Default", ".alpha { width: 10px; } .beta { width: 20px; } Button { width: 10px; } Text { width: 20px; }"),
                ("Glass", "Button { width: 30px; }"),
            ],
            hashFunc: collidingHash);
        Assert.Contains(hashCol.Diagnostics.AsImmutableArray(), d => d.DiagnosticId == "RAV099");
    }

    [Fact]
    public void B9a_MF7_DualGeneratorNoDoubleReportIncrementalCachingAndMsBuildGuardrails()
    {
        // 1. Running [RaviaRazorGenerator, RaviaStylesheetGenerator] together never double-reports RAV034/RAV092.
        const string invalidTheme = """
            @theme {
                --color-BadUpper: #123456;
                --spacing-bad: -4px;
            }
            """;
        const string validStyle = "Button { width: 100px; }";

        (_, ImmutableArray<Diagnostic> dualDiags, _) = RunStylesheetGenerator(
            [
                ("/app/ravia.theme.css", invalidTheme),
                ("/app/Styles/Default.ravia.css", validStyle),
            ],
            includeRazorGenerator: true);

        Assert.Single(dualDiags, d => d.Id == "RAV034");
        Assert.Single(dualDiags, d => d.Id == "RAV092");

        // 2. Incremental caching: editing an unrelated .ravia file leaves RaviaStylesheetGenerator steps Cached.
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([]);
        ISourceGenerator styleGen = new RaviaStylesheetGenerator().AsSourceGenerator();
        var options = new ProjectOptionsProvider("CacheApp", "/app");

        var styleText = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", "Button { width: 100px; }");
        var razorText1 = new InMemoryAdditionalText("/app/Home.ravia", "<Text>v1</Text>");
        var razorText2 = new InMemoryAdditionalText("/app/Home.ravia", "<Text>v2</Text>");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [styleGen],
            additionalTexts: [styleText, razorText1],
            parseOptions: parseOpts,
            optionsProvider: options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation);
        driver = driver.ReplaceAdditionalText(razorText1, razorText2);
        driver = driver.RunGenerators(compilation);

        GeneratorRunResult genResult = driver.GetRunResult().Results[0];
        Assert.True(genResult.TrackedSteps.TryGetValue("RaviaStylesheet.ResolvedCatalog", out ImmutableArray<IncrementalGeneratorRunStep> steps));
        Assert.All(steps, s => Assert.All(s.Outputs, o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected Cached/Unchanged on unrelated .ravia edit, got {o.Reason}.")));

        // 3. Cross-platform IsProjectRootStylesheetFile path normalization + guardrails.
        Assert.True(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("/app/Styles/Default.ravia.css", "/app"));
        Assert.True(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("C:\\app\\Styles\\Glass.ravia.css", "C:\\app\\"));
        Assert.False(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("/app/Fixtures/Styles/Default.ravia.css", "/app"));
        Assert.False(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("/app/Styles/Sub/A.ravia.css", "/app"));
        Assert.False(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("/app/Styles/.ravia.css", "/app"));
        Assert.True(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("Styles/Default.ravia.css", null));
        Assert.True(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("Styles\\Compact.ravia.css", string.Empty));
        Assert.False(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("Fixtures/Styles/Default.ravia.css", null));
        Assert.False(RaviaStylesheetGenerator.IsProjectRootStylesheetFile("Styles/Sub/A.ravia.css", null));

        // 4. Nested Fixtures/Styles/*.ravia.css & Styles/Sub/*.ravia.css are ignored by generator; no-style app emits 0 trees & 0 diags.
        (ImmutableArray<SyntaxTree> nestedTrees, ImmutableArray<Diagnostic> nestedDiags, _) = RunStylesheetGenerator([
            ("/app/Fixtures/Styles/Broken.ravia.css", "Panel > Button { bogus: 1em; }"),
            ("/app/Styles/Sub/Broken.ravia.css", "Panel > Button { bogus: 1em; }"),
        ]);
        Assert.Empty(nestedTrees);
        Assert.Empty(nestedDiags);

        // 5. Verify MSBuild props contract in Ravia.Compiler.props (non-recursive project-root only + opt-out).
        string propsPath = Path.Combine(FindRepoRoot(), "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        string propsText = File.ReadAllText(propsPath);
        Assert.Contains("Include=\"Styles\\*.ravia.css\"", propsText, StringComparison.Ordinal);
        Assert.Contains("<_IsDefaultRaviaStylesheet>true</_IsDefaultRaviaStylesheet>", propsText, StringComparison.Ordinal);
        Assert.Contains("Name=\"_RaviaPrepareStylesheets\"", propsText, StringComparison.Ordinal);
        Assert.Contains("EnableDefaultRaviaStylesheetItems", propsText, StringComparison.Ordinal);
        Assert.DoesNotContain("**/Styles/*.ravia.css", propsText, StringComparison.Ordinal);
        Assert.DoesNotContain("**\\Styles\\*.ravia.css", propsText, StringComparison.Ordinal);
        Assert.DoesNotContain("<RemoveDuplicates Inputs=\"@(_RaviaStyleMerged)\"", propsText, StringComparison.Ordinal);
    }

    [Fact]
    public void B9a_ReviewRegressions_CanonicalTargetsEffectInheritanceHelperResetsValidationAndComments()
    {
        CustomThemeModel theme = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList([
            new ThemeSourceFile("ravia.theme.css", """
                @theme {
                  --color-brand: #ec4899;
                  --color-accent: #3b82f6;
                }
                @theme dark {
                  --color-only-dark: #aabbcc;
                }
                """, isCss: true),
        ]));

        // Finding 3: Button and ravia/Button (root + @part) canonicalize and merge in source order without duplicate rules.
        const string canonicalCss = """
            Button {
              padding: 4px;
              @part label { font-size: 12px; }
            }
            ravia/Button {
              padding-left: 10px;
              @part label { font-weight: 700; }
            }
            """;
        ResolvedStylesheetCatalog canonCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", canonicalCss))]),
            theme);
        Assert.True(canonCat.Diagnostics.IsEmpty);
        Assert.True(canonCat.TryGetSystem("Default", out ResolvedStyleSystem canonSys));
        Assert.Equal(2, canonSys.Rules.Length); // 1 merged root rule + 1 merged @part label rule
        Assert.True(canonSys.TryGetRule("Button", null, null, null, out ResolvedStyleRule mergedBtn));
        Assert.True(canonSys.TryGetRule("ravia/Button", null, null, null, out ResolvedStyleRule mergedBtnByQual));
        Assert.Equal(mergedBtn.IdentityHash, mergedBtnByQual.IdentityHash);
        Assert.True(mergedBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket mergedBase));
        Assert.Equal(4f, mergedBase.Patch.PaddingTop);
        Assert.Equal(10f, mergedBase.Patch.PaddingLeft);
        Assert.True(canonSys.TryGetRule("Button", "label", null, null, out ResolvedStyleRule mergedPart));
        Assert.True(mergedPart.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket partBase));
        Assert.Equal(12f, partBase.Patch.FontSize);
        Assert.Equal((ushort)700, partBase.Patch.FontWeight);

        // Finding 4: hover:ring-4 / hover:shadow-lg / hover:shadow-inner-lg preserve inherited explicit base colors,
        // while standalone hover:ring-4 (no base ring) and post-clear sm:ring-0 sm:hover:ring-4 still get FocusRing default.
        const string inheritCss = """
            Button {
              @apply ring-2 ring-brand hover:ring-4;
              @apply shadow-md shadow-brand hover:shadow-lg;
              @apply shadow-inner shadow-inner-brand hover:shadow-inner-lg;
            }
            Card {
              @apply hover:ring-4;
            }
            Badge {
              @apply ring-2 ring-brand sm:ring-0 sm:hover:ring-4;
            }
            """;
        ResolvedStylesheetCatalog inheritCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", inheritCss))]),
            theme);
        Assert.True(inheritCat.Diagnostics.IsEmpty);
        Assert.True(inheritCat.TryGetSystem("Default", out ResolvedStyleSystem inheritSys));

        Assert.True(inheritSys.TryGetRule("Button", null, null, null, out ResolvedStyleRule inhBtn));
        Assert.True(inhBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket inhBase));
        Assert.True(inhBtn.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket inhHover));
        // Compiler preserves explicit vs implicit fallback provenance so runtime Merge handles all active state combinations cleanly.
        Assert.Equal(4f, inhHover.Patch.RingSpreadPx);
        Assert.True((inhHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, inhHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit);
        Assert.Equal(ResolvedNodeEffectFlags.None, inhHover.Patch.EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit);
        Assert.Equal(ResolvedNodeEffectFlags.None, inhHover.Patch.EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit);
        Assert.True((inhBase.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit) != 0);
        Assert.True((inhBase.Patch.EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0);
        Assert.True((inhBase.Patch.EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit) != 0);

        Assert.True(inheritSys.TryGetRule("Card", null, null, null, out ResolvedStyleRule cardRule));
        Assert.True(cardRule.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket cardHover));
        Assert.True((cardHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0);
        Assert.Equal("FocusRing", cardHover.Patch.RingColor.ThemeEnumMember);

        Assert.True(inheritSys.TryGetRule("Badge", null, null, null, out ResolvedStyleRule badgeRule));
        Assert.True(badgeRule.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.Sm, out ResolvedStyleBucket badgeSmHover));
        Assert.True((badgeSmHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0);
        Assert.Equal("FocusRing", badgeSmHover.Patch.RingColor.ThemeEnumMember);

        // Finding 5: Inline vs helper equivalence for ring, outer shadow, and inner shadow reset-then-preset.
        const string resetEquivCss = """
            .reset-ring {
              @apply ring-0;
              @apply ring-2;
            }
            .reset-shadow {
              @apply shadow-none;
              @apply shadow-md;
            }
            .reset-inner {
              @apply shadow-inner-none;
              @apply shadow-inner;
            }
            Button.helper {
              @apply ring-brand shadow-brand shadow-inner-brand reset-ring reset-shadow reset-inner;
            }
            Button.inline {
              @apply ring-brand shadow-brand shadow-inner-brand;
              @apply ring-0;
              @apply ring-2;
              @apply shadow-none;
              @apply shadow-md;
              @apply shadow-inner-none;
              @apply shadow-inner;
            }
            """;
        ResolvedStylesheetCatalog resetCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", resetEquivCss))]),
            theme);
        Assert.True(resetCat.Diagnostics.IsEmpty);
        Assert.True(resetCat.TryGetSystem("Default", out ResolvedStyleSystem resetSys));
        Assert.True(resetSys.TryGetRule("Button", null, null, "helper", out ResolvedStyleRule helperRule));
        Assert.True(resetSys.TryGetRule("Button", null, null, "inline", out ResolvedStyleRule inlineRule));
        Assert.True(helperRule.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket hB));
        Assert.True(inlineRule.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket iB));
        Assert.Equal(iB.Patch, hB.Patch);
        Assert.Equal("FocusRing", hB.Patch.RingColor.ThemeEnumMember);
        Assert.Equal("Shadow", hB.Patch.ShadowColor.ThemeEnumMember);
        Assert.Equal("Shadow", hB.Patch.FxPatch.InnerShadowColor.ThemeEnumMember);

        // Findings 6 & 7: Dark-only custom colors in @apply (incl. alpha) and non-positive font-size text-[0px] emit RAV091;
        // Finding 8: @apply bg-none succeeds; Finding 10: comments between declaration key and ':' parse cleanly.
        const string validCss = """
            Button {
              width /* units */: 10px;
              height /* a:b */: 24px;
              @apply text-[12px] bg-none;
            }
            """;
        ResolvedStylesheetCatalog validCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", validCss))]),
            theme);
        Assert.True(validCat.Diagnostics.IsEmpty);
        Assert.True(validCat.TryGetSystem("Default", out ResolvedStyleSystem validSys));
        Assert.True(validSys.TryGetRule("Button", null, null, null, out ResolvedStyleRule validBtn));
        Assert.True(validBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket validBase));
        Assert.Equal(10f, validBase.Patch.Width.Value);
        Assert.Equal(24f, validBase.Patch.Height.Value);
        Assert.Equal(12f, validBase.Patch.FontSize);
        Assert.True((validBase.Patch.EffectFlags & ResolvedNodeEffectFlags.GradientCleared) != 0);
        Assert.True((validBase.Patch.StyleOverrideMaskBits & (1UL << 62)) != 0);

        const string invalidCss = """
            Button {
              @apply bg-only-dark bg-only-dark/80 text-only-dark border-only-dark ring-only-dark text-[0px];
            }
            """;
        ResolvedStylesheetCatalog invalidCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", invalidCss))]),
            theme);
        Assert.Equal(6, invalidCat.Diagnostics.Length);
        Assert.All(invalidCat.Diagnostics.AsImmutableArray(), d => Assert.Equal("RAV091", d.DiagnosticId));
    }

    [Fact]
    public void B9a_FollowUpReviewRegressions_CascadeOrderHelperDefaultsBackdropResetAndZeroLineHeight()
    {
        CustomThemeModel theme = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList([
            new ThemeSourceFile("ravia.theme.css", "@theme { --color-brand: #ec4899; }", isCss: true),
        ]));

        // Finding 1: Runtime cascade order (breakpoint outer, condition inner) across breakpoints.
        const string cascadeCss = """
            Button.brandPreserved {
              @apply hover:ring-0 sm:ring-2 sm:ring-brand sm:hover:ring-4;
            }
            Button.defaultRestored {
              @apply hover:ring-2 hover:ring-brand sm:ring-0 sm:hover:ring-4;
            }
            """;
        ResolvedStylesheetCatalog cascadeCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", cascadeCss))]),
            theme);
        Assert.True(cascadeCat.Diagnostics.IsEmpty);
        Assert.True(cascadeCat.TryGetSystem("Default", out ResolvedStyleSystem cSys));

        Assert.True(cSys.TryGetRule("Button", null, null, "brandPreserved", out ResolvedStyleRule bpPreserved));
        Assert.True(bpPreserved.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.Sm, out ResolvedStyleBucket bpPreservedHover));
        Assert.Equal(ResolvedNodeEffectFlags.None, bpPreservedHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit);
        Assert.True((bpPreservedHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0);

        Assert.True(cSys.TryGetRule("Button", null, null, "defaultRestored", out ResolvedStyleRule bpRestored));
        Assert.True(bpRestored.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.Sm, out ResolvedStyleBucket bpRestoredHover));
        Assert.True((bpRestoredHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0);
        Assert.Equal(ResolvedNodeEffectFlags.None, bpRestoredHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit);
        Assert.Equal("FocusRing", bpRestoredHover.Patch.RingColor.ThemeEnumMember);

        // Finding 2: Helper expansion preserves implicit defaults when consumer clears base effect,
        // while standalone public .interactive class still omits redundant hover color.
        const string helperDefaultCss = """
            .interactive {
              @apply ring-2 ring-brand hover:ring-4;
            }
            Button.helper {
              @apply interactive;
              @apply ring-0;
            }
            Button.inline {
              @apply ring-2 ring-brand hover:ring-4;
              @apply ring-0;
            }
            """;
        ResolvedStylesheetCatalog helperCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", helperDefaultCss))]),
            theme);
        Assert.True(helperCat.Diagnostics.IsEmpty);
        Assert.True(helperCat.TryGetSystem("Default", out ResolvedStyleSystem hSys));
        Assert.True(hSys.TryGetRule("Button", null, null, "helper", out ResolvedStyleRule hRule));
        Assert.True(hSys.TryGetRule("Button", null, null, "inline", out ResolvedStyleRule iRule));
        Assert.True(hRule.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket hHover));
        Assert.True(iRule.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket iHover));
        Assert.Equal(iHover.Patch, hHover.Patch);
        Assert.Equal("FocusRing", hHover.Patch.RingColor.ThemeEnumMember);

        // Standalone public class .interactive carries implicit fallback provenance on Hover so runtime inherits Base brand.
        Assert.True(hSys.TryGetClass("interactive", out ResolvedStyleRule pubInteractive));
        Assert.True(pubInteractive.TryGetBucket(StyleConditionBucketKind.Hover, StyleBreakpointBucketKind.None, out ResolvedStyleBucket pubHover));
        Assert.Equal(ResolvedNodeEffectFlags.None, pubHover.Patch.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit);

        // Finding 3: Backdrop reset semantics preserved during helper expansion.
        const string backdropResetCss = """
            .reset-backdrop {
              @apply backdrop-blur-none;
              @apply backdrop-blur-md;
            }
            Button.helper {
              @apply backdrop-saturate-150 reset-backdrop;
            }
            Button.inline {
              @apply backdrop-saturate-150;
              @apply backdrop-blur-none;
              @apply backdrop-blur-md;
            }
            """;
        ResolvedStylesheetCatalog bdCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", backdropResetCss))]),
            theme);
        Assert.True(bdCat.Diagnostics.IsEmpty);
        Assert.True(bdCat.TryGetSystem("Default", out ResolvedStyleSystem bdSys));
        Assert.True(bdSys.TryGetRule("Button", null, null, "helper", out ResolvedStyleRule bdHelper));
        Assert.True(bdSys.TryGetRule("Button", null, null, "inline", out ResolvedStyleRule bdInline));
        Assert.True(bdHelper.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket bdHB));
        Assert.True(bdInline.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket bdIB));
        Assert.Equal(bdIB.Patch, bdHB.Patch);
        Assert.Equal(12f, bdHB.Patch.BackdropBlurPx);
        Assert.Equal(ResolvedNodeEffectFlags.None, bdHB.Patch.EffectFlags & ResolvedNodeEffectFlags.BackdropSaturationSet);

        // Finding 4: Explicit zero line-height utilities (leading-0, leading-[0px]) rejected with RAV091,
        // matching direct 'line-height: 0px;', while 'line-height: normal;' and positive 'leading-[20px]' succeed.
        const string lineHeightValidCss = """
            Button {
              line-height: normal;
            }
            Card {
              @apply leading-[20px];
            }
            """;
        ResolvedStylesheetCatalog lhValidCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", lineHeightValidCss))]),
            theme);
        Assert.True(lhValidCat.Diagnostics.IsEmpty);

        const string lineHeightInvalidCss = """
            Button {
              @apply leading-[0px] leading-0;
            }
            """;
        ResolvedStylesheetCatalog lhInvalidCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", lineHeightInvalidCss))]),
            theme);
        Assert.Equal(2, lhInvalidCat.Diagnostics.Length);
        Assert.All(lhInvalidCat.Diagnostics.AsImmutableArray(), d => Assert.Equal("RAV091", d.DiagnosticId));

        // Round 3/4 Direction independence: LTR and RTL carry identical effect colors (no cross-bucket mutation drift).
        const string rtlInheritCss = """
            Button {
              @apply shadow-inner shadow-inner-brand
                     sm:shadow-inner-lg
                     md:ps-2 md:shadow-inner-md;
              @apply animate-shimmer shimmer-brand
                     sm:animate-shimmer-fast
                     md:animate-shimmer-slow;
              @apply ring-glow ring-glow-brand
                     sm:ring-glow-lg
                     md:ring-glow-sm;
            }
            """;
        ResolvedStylesheetCatalog rtlCat = ComponentStyleResolver.Resolve(
            EquatableArray<ParsedStylesheetDocument>.FromList([ComponentStyleParser.Parse(new StylesheetSourceFile("Styles/Default.ravia.css", "Default", rtlInheritCss))]),
            theme);
        Assert.True(rtlCat.Diagnostics.IsEmpty);
        Assert.True(rtlCat.TryGetSystem("Default", out ResolvedStyleSystem rtlSys));
        Assert.True(rtlSys.TryGetRule("Button", null, null, null, out ResolvedStyleRule rtlBtn));
        Assert.True(rtlBtn.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.Md, out ResolvedStyleBucket mdBucket));
        Assert.NotNull(mdBucket.RtlPeer);
        Assert.Equal(mdBucket.Patch.FxPatch, mdBucket.RtlPeer!.FxPatch);
        Assert.Equal(mdBucket.Patch.EffectFlags, mdBucket.RtlPeer.EffectFlags);
    }

    [Fact]
    public void B9a_Finding1_MsBuildStylesheetDiscoveryPreservesCaseDistinctPathsAndSupportsOptOut()
    {
        // 1. Generator-level exact-case dedup vs case-distinct RAV093 collision.
        (_, ImmutableArray<Diagnostic> exactDupDiags, _) = RunStylesheetGenerator([
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
        ]);
        Assert.Empty(exactDupDiags);

        (_, ImmutableArray<Diagnostic> caseDistinctDiags, _) = RunStylesheetGenerator([
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
            ("/app/Styles/glass.ravia.css", "Button { padding: 8px; }"),
        ]);
        Assert.Contains(caseDistinctDiags, d => d.Id == "RAV093");

        // 2. Real MSBuild target evaluation of _RaviaPrepareStylesheets in Ravia.Compiler.props.
        string repoRoot = FindRepoRoot();
        string propsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-b9a-msbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "Styles"));
            Directory.CreateDirectory(Path.Combine(tempDir, "Fixtures", "Styles"));
            File.WriteAllText(Path.Combine(tempDir, "Styles", "Default.ravia.css"), "Button { padding: 4px; }");
            File.WriteAllText(Path.Combine(tempDir, "Fixtures", "Styles", "Ignored.ravia.css"), "Panel > Button { bogus: 1em; }");

            string projPath = Path.Combine(tempDir, "Probe.csproj");
            File.WriteAllText(projPath, $"""
                <Project>
                  <Import Project="{propsPath}" />
                  <ItemGroup Condition="'$(AddExplicitCaseDistinct)' == 'true'">
                    <RaviaStylesheet Include="Styles/Glass.ravia.css" />
                    <RaviaStylesheet Include="Styles/glass.ravia.css" />
                  </ItemGroup>
                  <ItemGroup Condition="'$(AddExplicitDefault)' == 'true'">
                    <RaviaStylesheet Include="Styles/Default.ravia.css" />
                  </ItemGroup>
                  <Target Name="PrintAdditionalFiles" DependsOnTargets="_RaviaPrepareStylesheets">
                    <Message Importance="high" Text="ADDFILES:@(AdditionalFiles, '|')" Condition="'@(AdditionalFiles)' != ''" />
                  </Target>
                </Project>
                """);

            static string RunMsBuildProbe(string projectFile, string extraArgs)
            {
                var psi = new System.Diagnostics.ProcessStartInfo("dotnet", $"msbuild \"{projectFile}\" -nologo -v:m -t:PrintAdditionalFiles {extraArgs}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using System.Diagnostics.Process proc = System.Diagnostics.Process.Start(psi)!;
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                Assert.True(proc.ExitCode == 0, $"dotnet msbuild failed (rc={proc.ExitCode}):\n{stdout}\n{stderr}");
                return stdout;
            }

            // (a) Implicit discovery includes project-root Styles/Default.ravia.css and excludes Fixtures/Styles/Ignored.ravia.css.
            string implicitOut = RunMsBuildProbe(projPath, string.Empty);
            Assert.Contains("Default.ravia.css", implicitOut, StringComparison.Ordinal);
            Assert.DoesNotContain("Ignored.ravia.css", implicitOut, StringComparison.Ordinal);

            // (b) Case-distinct explicit entries Glass.ravia.css and glass.ravia.css are BOTH preserved (never collapsed by RemoveDuplicates).
            string caseOut = RunMsBuildProbe(projPath, "-p:AddExplicitCaseDistinct=true");
            Assert.Contains("Glass.ravia.css", caseOut, StringComparison.Ordinal);
            Assert.Contains("glass.ravia.css", caseOut, StringComparison.Ordinal);

            // (c) EnableDefaultRaviaStylesheetItems=false suppresses implicit Styles/Default.ravia.css while keeping explicit items.
            string optOut = RunMsBuildProbe(projPath, "-p:EnableDefaultRaviaStylesheetItems=false -p:AddExplicitCaseDistinct=true");
            Assert.DoesNotContain("Default.ravia.css", optOut, StringComparison.Ordinal);
            Assert.Contains("Glass.ravia.css", optOut, StringComparison.Ordinal);
            Assert.Contains("glass.ravia.css", optOut, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
