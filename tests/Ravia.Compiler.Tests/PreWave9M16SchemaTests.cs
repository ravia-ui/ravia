using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.Compiler.WebCss;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// <c>M16.0</c> compiler-internal contract tests (<c>MF1</c> hash parity, <c>MF4</c> compiling
/// non-color <c>@theme</c> token fixture, <see cref="StylePropertySchema"/> 7-family &amp; bit-mask parity,
/// <c>RAV090</c>–<c>RAV099</c> diagnostics, and <see cref="WebCssStylesheetEmitter.M16LayerOrderDeclaration"/>).
/// </summary>
public sealed class PreWave9M16SchemaTests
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

    private sealed class ThemeOptionsProvider(string rootNamespace, string projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] files)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([]);
        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new ThemeOptionsProvider("M16TokenApp", "/app");

        AdditionalText[] additional = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(files[i].Path, files[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diags);
        return (driver.GetRunResult().GeneratedTrees, diags, (CSharpCompilation)updated);
    }

    [Fact]
    public void MF1_CompilerAndRuntimeIdentityHashesMatchByteForByte()
    {
        Assert.Equal(Ravia.StyleTargetId.ForPrimitive("Button").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForPrimitiveTarget("Button"));
        Assert.Equal(Ravia.StyleTargetId.ForPrimitive("Text").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForPrimitiveTarget("Text"));
        Assert.Equal(Ravia.StyleTargetId.ForQualified("Acme/Meter").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForQualifiedTarget("Acme/Meter"));
        Assert.Equal(Ravia.StyleTargetId.ForQualified("Acme/Button").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForQualifiedTarget("Acme/Button"));
        Assert.Equal(Ravia.StylePartId.FromName("thumb").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForPart("thumb"));
        Assert.Equal(Ravia.StylePartId.FromName("fill").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForPart("fill"));
        Assert.Equal(Ravia.StyleScopeId.FromName("editor").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForScope("editor"));
        Assert.Equal(Ravia.StyleVariantId.FromName("primary").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForVariant("primary"));
        Assert.Equal(Ravia.StyleClassId.FromName("surface").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForPublicClass("surface"));
        Assert.Equal(Ravia.DesignSystemId.Default.Value, Ravia.Compiler.Styling.StyleIdentityHash.ForDesignSystem("Default"));
        Assert.Equal(Ravia.DesignSystemId.FromName("Glass").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForDesignSystem("glass"));
        Assert.Equal(Ravia.DesignSystemId.FromName("Compact").Value, Ravia.Compiler.Styling.StyleIdentityHash.ForDesignSystem("COMPACT"));

        // Unicode / non-ASCII UTF-8 parity.
        Assert.Equal(
            Ravia.StyleScopeId.FromName("edytor-łódź-🎨").Value,
            Ravia.Compiler.Styling.StyleIdentityHash.ForScope("edytor-łódź-🎨"));

        // Distinct domains never collide on the same name.
        Assert.NotEqual(
            Ravia.Compiler.Styling.StyleIdentityHash.ForPrimitiveTarget("Button"),
            Ravia.Compiler.Styling.StyleIdentityHash.ForQualifiedTarget("Acme/Button"));
        Assert.NotEqual(
            Ravia.Compiler.Styling.StyleIdentityHash.ForScope("surface"),
            Ravia.Compiler.Styling.StyleIdentityHash.ForPublicClass("surface"));
        Assert.Equal(
            Ravia.StyleIdentityHash.Compute(ReadOnlySpan<char>.Empty, "abc".AsSpan()),
            Ravia.Compiler.Styling.StyleIdentityHash.Compute(null!, "abc"));
    }

    [Fact]
    public void MF4_CanonicalThemeTokenFixtureCompilesCleanlyAndValidatesNegativeCases()
    {
        string diskThemePath = Path.Combine(FindRepoRoot(), "samples", "Ravia.Samples.M16", "Fixtures", "ravia.theme.css");
        Assert.True(File.Exists(diskThemePath), $"Expected disk theme fixture at '{diskThemePath}'.");
        string canonicalThemeCss = File.ReadAllText(diskThemePath);

        const string viewRavia = """
            <Col Class="bg-brand p-4">
                <Text Class="text-content">Token Fixture</Text>
            </Col>
            """;

        // 1. End-to-end Roslyn RaviaRazorGenerator compilation of the disk fixture passes with zero errors and emits RaviaThemeTokens.
        (ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> diags, CSharpCompilation updated) = RunGenerator(
            [
                ("/app/ravia.theme.css", canonicalThemeCss),
                ("/app/TokenView.ravia", viewRavia),
            ]);

        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains(trees, t => t.FilePath.EndsWith("RaviaThemeTokens.g.cs", StringComparison.Ordinal));

        // 2. Direct CustomThemeParser model asserts exact resolved non-color token values & existing color slots.
        CustomThemeModel parsed = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile("/app/ravia.theme.css", canonicalThemeCss, isCss: true)]));
        Assert.True(parsed.Diagnostics.IsEmpty);
        Assert.True(parsed.HasColors);
        Assert.True(parsed.HasNonColorTokens);
        Assert.True(parsed.TryGetCustomColor("brand", out CustomThemeColorEntry brand));
        Assert.Equal(CustomThemeModel.FirstCustomSlot, brand.SlotIndex);
        Assert.True(parsed.TryGetNonColorToken(ThemeTokenKind.Spacing, "control", out CustomThemeTokenEntry spacing));
        Assert.Equal(8f, spacing.ValuePx);
        Assert.True(parsed.TryGetNonColorToken(ThemeTokenKind.Radius, "control", out CustomThemeTokenEntry radius));
        Assert.Equal(8f, radius.ValuePx);
        Assert.True(parsed.TryGetNonColorToken(ThemeTokenKind.FontSize, "body", out CustomThemeTokenEntry fontSize));
        Assert.Equal(14f, fontSize.ValuePx);

        // Same-kind var() alias + -0px canonicalization to +0f (consistent bit-equality & hash code).
        CustomThemeModel aliasAndZero = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile(
                "/app/ravia.theme.css",
                "@theme { --spacing-a: 8px; --spacing-b: var(--spacing-a); --spacing-negzero: -0px; --spacing-poszero: 0px; }",
                isCss: true)]));
        Assert.True(aliasAndZero.Diagnostics.IsEmpty);
        Assert.True(aliasAndZero.TryGetNonColorToken(ThemeTokenKind.Spacing, "b", out CustomThemeTokenEntry aliasEntry));
        Assert.Equal(8f, aliasEntry.ValuePx);
        Assert.True(aliasAndZero.TryGetNonColorToken(ThemeTokenKind.Spacing, "negzero", out CustomThemeTokenEntry negZero));
        Assert.True(aliasAndZero.TryGetNonColorToken(ThemeTokenKind.Spacing, "poszero", out CustomThemeTokenEntry posZero));
        Assert.Equal(
            new CustomThemeTokenEntry(ThemeTokenKind.Spacing, "z", negZero.ValuePx),
            new CustomThemeTokenEntry(ThemeTokenKind.Spacing, "z", posZero.ValuePx));
        Assert.Equal(0L, BitConverter.DoubleToInt64Bits(negZero.ValuePx));

        // 3. Negative cases emit RAV092 deterministically (including whitespace before px and empty suffix).
        string[] invalidThemes =
        [
            "@theme { --spacing-control: 8px; } @theme dark { --spacing-control: 4px; }",
            "@theme { --spacing-bad: -4px; }",
            "@theme { --spacing-bad: 8 px; }",
            "@theme { --spacing-: 8px; }",
            "@theme { --font-size-bad: 0px; }",
            "@theme { --spacing-a: 8px; --radius-bad: var(--spacing-a); }",
        ];

        foreach (string badCss in invalidThemes)
        {
            (_, ImmutableArray<Diagnostic> badDiags, _) = RunGenerator([("/app/ravia.theme.css", badCss)]);
            Assert.Contains(badDiags, d => d.Id == "RAV092" && d.Severity == DiagnosticSeverity.Error);
        }

        // 4. Failed-token memoization: 2-node alias cycle and shared invalid target emit exactly 1 RAV092 each (no duplicates).
        CustomThemeModel cycleModel = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile(
                "/app/ravia.theme.css",
                "@theme { --spacing-a: var(--spacing-b); --spacing-b: var(--spacing-a); --spacing-c: var(--spacing-a); }",
                isCss: true)]));
        Assert.Equal(1, cycleModel.Diagnostics.Length);
        Assert.Equal("RAV092", cycleModel.Diagnostics[0].DiagnosticId);

        CustomThemeModel sharedBadModel = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile(
                "/app/ravia.theme.css",
                "@theme { --spacing-a: var(--spacing-bad); --spacing-b: var(--spacing-bad); --spacing-bad: -4px; }",
                isCss: true)]));
        Assert.Equal(1, sharedBadModel.Diagnostics.Length);
        Assert.Equal("RAV092", sharedBadModel.Diagnostics[0].DiagnosticId);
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

    [Fact]
    public void MF4_StylePropertySchemaDiagnosticsAndWebCssLayerOrderContract()
    {
        // 1. Verify all 7 property families and exact bit-mask parity with Ravia.StyleOverrideMask.
        Assert.True(StylePropertySchema.TryGetProperty("width", out StylePropertySchemaEntry width));
        Assert.Equal((ulong)Ravia.StyleOverrideMask.Width, width.StyleOverrideMaskBits);
        Assert.Equal(StylePropertyFamily.Dimensions, width.Family);

        Assert.True(StylePropertySchema.TryGetProperty("padding", out StylePropertySchemaEntry padding));
        Assert.Equal((ulong)Ravia.StyleOverrideMask.PaddingAll, padding.StyleOverrideMaskBits);
        Assert.Equal(StylePropertyValueKind.NonNegativeSpacingShorthand, padding.ValueKind);

        Assert.True(StylePropertySchema.TryGetProperty("margin", out StylePropertySchemaEntry margin));
        Assert.Equal(StylePropertyValueKind.SignedSpacingShorthand, margin.ValueKind);

        Assert.True(StylePropertySchema.TryGetProperty("flex-direction", out StylePropertySchemaEntry flexDir));
        Assert.Equal((ulong)Ravia.StyleOverrideMask.Direction, flexDir.StyleOverrideMaskBits);

        Assert.True(StylePropertySchema.TryGetProperty("font-size", out StylePropertySchemaEntry fontSize));
        Assert.Equal((ulong)Ravia.StyleOverrideMask.FontSize, fontSize.StyleOverrideMaskBits);
        Assert.True((fontSize.Impact & StylePropertyImpactKind.Metrics) != 0);

        // Alias color -> text-color.
        Assert.True(StylePropertySchema.TryGetProperty("color", out StylePropertySchemaEntry colorAlias));
        Assert.Equal("text-color", colorAlias.CanonicalName);
        Assert.Equal((ulong)Ravia.StyleOverrideMask.TextColor, colorAlias.StyleOverrideMaskBits);

        Assert.True(StylePropertySchema.TryGetProperty("border-width", out StylePropertySchemaEntry borderWidth));
        Assert.Equal((ulong)Ravia.StyleOverrideMask.BorderWidth, borderWidth.StyleOverrideMaskBits);
        Assert.Equal(StylePropertyResetKind.ClearPerSideBorders, borderWidth.ResetKind);

        // Per-side border widths live on NodeLayoutPatch (0UL StyleOverrideMaskBits, never StyleOverrideMask.BorderWidth).
        foreach (string sideBorder in new[] { "border-top-width", "border-right-width", "border-bottom-width", "border-left-width" })
        {
            Assert.True(StylePropertySchema.TryGetProperty(sideBorder, out StylePropertySchemaEntry sideEntry));
            Assert.Equal(0UL, sideEntry.StyleOverrideMaskBits);
        }

        Assert.True(StylePropertySchema.TryGetProperty("@apply:backdrop-glass", out StylePropertySchemaEntry glass));
        Assert.Equal(StylePropertyCapability.BackdropGlass, glass.Capability);
        Assert.Equal(StylePropertyResetKind.ClearBackdropGlass, glass.ResetKind);

        // All 7 families represented.
        HashSet<StylePropertyFamily> families = StylePropertySchema.Entries.Select(e => e.Family).ToHashSet();
        Assert.Equal(7, families.Count);

        // 2. Verify RAV090..RAV099 resolve to distinct non-fallback descriptors.
        for (int code = 90; code <= 99; code++)
        {
            string id = $"RAV0{code}";
            DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(id);
            Assert.Equal(id, desc.Id);
            Assert.Equal("Ravia.Styling", desc.Category);
        }

        // 3. Verify unified locked Web CSS layer order (B9d / M16g.1): state-outer, breakpoint-inner,
        //    origin layers strictly ordered before legacy ravia-r0..r3 (aligned with local), and ravia-a11y strictly last.
        Assert.Equal(WebCssStylesheetEmitter.M16LayerOrderDeclaration, WebCssStylesheetEmitter.LayerOrderDeclaration);

        string m16Order = WebCssStylesheetEmitter.M16LayerOrderDeclaration;
        int idxDefault = m16Order.IndexOf("ravia-orig-default", StringComparison.Ordinal);
        int idxGlobal = m16Order.IndexOf("ravia-orig-global", StringComparison.Ordinal);
        int idxScope = m16Order.IndexOf("ravia-orig-scope", StringComparison.Ordinal);
        int idxVariant = m16Order.IndexOf("ravia-orig-variant", StringComparison.Ordinal);
        int idxClass = m16Order.IndexOf("ravia-orig-class", StringComparison.Ordinal);
        int idxLegacyR0 = m16Order.IndexOf("ravia-r0", StringComparison.Ordinal);
        int idxLegacyR3 = m16Order.IndexOf("ravia-r3", StringComparison.Ordinal);
        int idxLocal = m16Order.IndexOf("ravia-orig-local", StringComparison.Ordinal);
        int idxSm = m16Order.IndexOf("ravia-sm", StringComparison.Ordinal);
        int idxMd = m16Order.IndexOf("ravia-md", StringComparison.Ordinal);
        int idxXl = m16Order.IndexOf("ravia-xl", StringComparison.Ordinal);
        int idxHover = m16Order.IndexOf("ravia-hover", StringComparison.Ordinal);
        int idxDisabled = m16Order.IndexOf("ravia-disabled", StringComparison.Ordinal);
        int idxA11y = m16Order.IndexOf("ravia-a11y", StringComparison.Ordinal);

        Assert.True(idxDefault > 0 && idxDefault < idxGlobal);
        Assert.True(idxGlobal < idxScope);
        Assert.True(idxScope < idxVariant);
        Assert.True(idxVariant < idxClass);
        Assert.True(idxClass < idxLegacyR0 && idxLegacyR0 < idxLegacyR3 && idxLegacyR3 < idxLocal);
        Assert.True(idxLocal < idxSm && idxSm < idxMd && idxMd < idxXl);
        Assert.True(idxXl < idxHover && idxHover < idxDisabled && idxDisabled < idxA11y);
    }

    [Fact]
    public void MF4_NonColorTokenEdgeCasesSchemaAndHashCoverage()
    {
        // 1. StyleIdentityHash edge cases: empty name, 3-byte UTF-8, 4-byte surrogate pair parity with runtime.
        Assert.Equal(0UL, Ravia.Compiler.Styling.StyleIdentityHash.Compute("target:", string.Empty));
        Assert.Equal(
            Ravia.StyleIdentityHash.Compute("target:".AsSpan(), "日本語".AsSpan()),
            Ravia.Compiler.Styling.StyleIdentityHash.Compute("target:", "日本語"));
        Assert.Equal(
            Ravia.StyleIdentityHash.Compute("target:".AsSpan(), "🎨".AsSpan()),
            Ravia.Compiler.Styling.StyleIdentityHash.Compute("target:", "🎨"));

        // 2. StylePropertySchema helpers: TryClassifyThemeToken, GetThemeTokenPrefix, unknown property lookup.
        Assert.False(StylePropertySchema.TryGetProperty("nonexistent-prop", out _));
        Assert.False(StylePropertySchema.TryGetProperty(string.Empty, out _));
        Assert.True(StylePropertySchema.TryClassifyThemeToken("--color-brand", out ThemeTokenKind ck, out string cn));
        Assert.Equal(ThemeTokenKind.Color, ck);
        Assert.Equal("brand", cn);
        Assert.True(StylePropertySchema.TryClassifyThemeToken("--font-size-lg", out ThemeTokenKind fk, out string fn));
        Assert.Equal(ThemeTokenKind.FontSize, fk);
        Assert.Equal("lg", fn);
        Assert.False(StylePropertySchema.TryClassifyThemeToken("--other-x", out _, out _));
        Assert.Equal("--color-", StylePropertySchema.GetThemeTokenPrefix(ThemeTokenKind.Color));
        Assert.Equal("--spacing-", StylePropertySchema.GetThemeTokenPrefix(ThemeTokenKind.Spacing));
        Assert.Equal("--radius-", StylePropertySchema.GetThemeTokenPrefix(ThemeTokenKind.Radius));
        Assert.Equal("--font-size-", StylePropertySchema.GetThemeTokenPrefix(ThemeTokenKind.FontSize));
        Assert.Equal("--", StylePropertySchema.GetThemeTokenPrefix((ThemeTokenKind)99));

        // 3. CustomThemeTokenEntry & CustomThemeDiagnostic Equals(object) / GetHashCode (including default structs).
        CustomThemeTokenEntry defTok = default;
        _ = defTok.GetHashCode();
        var tokA = new CustomThemeTokenEntry(ThemeTokenKind.Spacing, "sm", 4f);
        var tokB = new CustomThemeTokenEntry(ThemeTokenKind.Spacing, "sm", 4f);
        Assert.True(tokA.Equals((object)tokB));
        Assert.False(tokA.Equals((object?)null));
        Assert.Equal(tokA.GetHashCode(), tokB.GetHashCode());

        CustomThemeDiagnostic defDiag = default;
        _ = defDiag.GetHashCode();
        var dA = new CustomThemeDiagnostic("a.css", "--spacing-a", "err", "RAV092");
        var dB = new CustomThemeDiagnostic("a.css", "--spacing-a", "err", "RAV092");
        Assert.True(dA.Equals((object)dB));
        Assert.False(dA.Equals((object?)null));
        Assert.Equal(dA.GetHashCode(), dB.GetHashCode());

        // 4. CustomThemeParser.NonColorTokens edge branches: identical duplicate (ok), unitless 0 (ok),
        //    conflicting duplicate, invalid uppercase name, unsupported var() target, unknown var() target,
        //    var() with fallback comma, unitless non-zero, NaNpx, and @theme dark non-color empty suffix.
        CustomThemeModel okEdge = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile(
                "/app/ravia.theme.css",
                "@theme { --spacing-z: 0; --spacing-z: 0; --radius-r: 4px; --font-size-f: 12px; }",
                isCss: true)]));
        Assert.True(okEdge.Diagnostics.IsEmpty);
        Assert.True(okEdge.TryGetNonColorToken(ThemeTokenKind.Spacing, "z", out CustomThemeTokenEntry zeroEntry));
        Assert.Equal(0f, zeroEntry.ValuePx);

        string[] extraInvalid =
        [
            "@theme { --spacing-dup: 4px; --spacing-dup: 8px; }",
            "@theme { --spacing-BadUpper: 4px; }",
            "@theme { --spacing-a: var(--unknown-prefix); }",
            "@theme { --spacing-a: var(--spacing-missing); }",
            "@theme { --spacing-a: var(--spacing-b, 4px); }",
            "@theme { --spacing-a: 8; }",
            "@theme { --spacing-a: px; }",
            "@theme { --spacing-a: NaNpx; }",
            "@theme { --radius-a: -1px; }",
            "@theme dark { --radius-: 4px; }",
            "@theme dark { --font-size-body: 14px; }",
        ];

        foreach (string css in extraInvalid)
        {
            CustomThemeModel bad = CustomThemeParser.Parse(
                EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile("/app/ravia.theme.css", css, isCss: true)]));
            Assert.True(bad.Diagnostics.Length >= 1, $"Expected RAV092 for '{css}'.");
            Assert.Equal("RAV092", bad.Diagnostics[0].DiagnosticId);
        }

        // 5. [P2 #6] Iterative alias resolution handles 2,000-node acyclic chains and 2,000-node cycles without stack overflow.
        var acyclicSb = new System.Text.StringBuilder("@theme {\n    --spacing-n0: 12px;\n");
        for (int i = 1; i <= 2000; i++)
        {
            acyclicSb.Append("    --spacing-n").Append(i).Append(": var(--spacing-n").Append(i - 1).Append(");\n");
        }

        acyclicSb.Append('}');
        CustomThemeModel deepAcyclic = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile("/app/ravia.theme.css", acyclicSb.ToString(), isCss: true)]));
        Assert.True(deepAcyclic.Diagnostics.IsEmpty);
        Assert.True(deepAcyclic.TryGetNonColorToken(ThemeTokenKind.Spacing, "n2000", out CustomThemeTokenEntry leafAlias));
        Assert.Equal(12f, leafAlias.ValuePx);

        var cyclicSb = new System.Text.StringBuilder("@theme {\n");
        for (int i = 0; i < 2000; i++)
        {
            int next = (i + 1) % 2000;
            cyclicSb.Append("    --spacing-c").Append(i).Append(": var(--spacing-c").Append(next).Append(");\n");
        }

        cyclicSb.Append('}');
        CustomThemeModel deepCyclic = CustomThemeParser.Parse(
            EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile("/app/ravia.theme.css", cyclicSb.ToString(), isCss: true)]));
        Assert.Equal(1, deepCyclic.Diagnostics.Length);
        Assert.Equal("RAV092", deepCyclic.Diagnostics[0].DiagnosticId);

        // 6. [P3 #11 & #8 R2] RAV092 diagnostics preserve exact single-line start AND end positions even after
        //    multi-line comments and on multi-line wrapped declarations.
        const string multiLineBadCss = """
            /* Header comment
               spanning two lines */
            @theme {
                --color-brand: #2563EB;
                --spacing-ok: 8px;
                --spacing-neg:
                    -4px;
                --spacing-cyc-a: var(--spacing-cyc-b);
                --spacing-cyc-b: var(--spacing-cyc-a);
            }
            """;
        (_, ImmutableArray<Diagnostic> spanDiags, _) = RunGenerator([("/app/ravia.theme.css", multiLineBadCss)]);
        Diagnostic[] rav092s = spanDiags.Where(d => d.Id == "RAV092").OrderBy(d => d.Location.GetLineSpan().StartLinePosition.Line).ToArray();
        Assert.Equal(2, rav092s.Length);
        Microsoft.CodeAnalysis.FileLinePositionSpan negSpan = rav092s[0].Location.GetLineSpan();
        Assert.Equal(6, negSpan.StartLinePosition.Line + 1);
        Assert.Equal(6, negSpan.EndLinePosition.Line + 1);
        Assert.Equal("--spacing-neg".Length, negSpan.EndLinePosition.Character - negSpan.StartLinePosition.Character);
        Microsoft.CodeAnalysis.FileLinePositionSpan cycSpan = rav092s[1].Location.GetLineSpan();
        Assert.Equal(8, cycSpan.StartLinePosition.Line + 1);
        Assert.Equal(8, cycSpan.EndLinePosition.Line + 1);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void MF4_NonColorThemeDiagnosticsTrackLineEndingsAcrossLfCrLfAndCr(string eol)
    {
        string css = string.Join(
            eol,
            "/* comment line 1",
            "   comment line 2 */",
            "@theme {",
            "    --spacing-ok: 8px;",
            "    --spacing-bad: -4px;",
            "}");

        (_, ImmutableArray<Diagnostic> diags, _) = RunGenerator([("/app/ravia.theme.css", css)]);
        Diagnostic rav092 = Assert.Single(diags, d => d.Id == "RAV092");
        Microsoft.CodeAnalysis.FileLinePositionSpan span = rav092.Location.GetLineSpan();
        Assert.Equal(5, span.StartLinePosition.Line + 1);
        Assert.Equal(5, span.EndLinePosition.Line + 1);
        Assert.Equal(5, span.StartLinePosition.Character + 1);
        Assert.Equal("--spacing-bad".Length, span.EndLinePosition.Character - span.StartLinePosition.Character);
    }
}
