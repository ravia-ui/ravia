using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class CustomThemeAndOpacityTests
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
        var options = new ThemeOptionsProvider("MyApp", "/app");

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
    public void CustomThemeJsonAndCss_GeneratesRaviaThemeTokens_AndSupportsOpacityModifiers()
    {
        const string themeJson = """
            {
              "colors": {
                "brand-teal": { "light": "#0D9488", "dark": "#2DD4BF" },
                "accent": { "light": "#0284C7", "dark": "#38BDF8" }
              }
            }
            """;

        const string themeCss = """
            @theme {
              --color-brand-coral: #EA580C;
            }
            @theme dark {
              --color-brand-coral: #FB923C;
            }
            """;

        // Subfolder theme file must be ignored (root-only policy).
        const string nestedIgnoredJson = """
            { "colors": { "nested-ignored": { "light": "#112233", "dark": "#445566" } } }
            """;

        const string viewRavia = """
            <Col Class="bg-brand-teal border border-brand-coral/40">
                <Box Class="bg-accent/50">
                    <Box Class="bg-badge/25">
                        <Box Class="bg-[#1E293B]/60">
                            <Box Class="bg-[#1E293B80]">
                                <Text Class="text-brand-coral">Themed</Text>
                                <Text Class="text-primary/80">Muted</Text>
                            </Box>
                        </Box>
                    </Box>
                </Box>
            </Col>
            """;

        var (trees, diags, updated) = RunGenerator([
            ("/app/ravia.theme.json", themeJson),
            ("/app/ravia.theme.css", themeCss),
            ("/app/Sub/ravia.theme.json", nestedIgnoredJson),
            ("/app/View.ravia", viewRavia),
        ]);

        Assert.Empty(diags);
        SyntaxTree themeTree = Assert.Single(trees, t => t.FilePath.EndsWith("RaviaThemeTokens.g.cs", StringComparison.Ordinal));
        string themeSrc = themeTree.GetText().ToString();
        Assert.Contains("public static partial class RaviaThemeTokens", themeSrc, StringComparison.Ordinal);
        Assert.Contains("BrandTealSlot", themeSrc, StringComparison.Ordinal);
        Assert.Contains("BrandCoralSlot", themeSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("NestedIgnored", themeSrc, StringComparison.Ordinal);

        SyntaxTree viewTree = Assert.Single(trees, t => t.FilePath.Contains("View", StringComparison.Ordinal));
        string viewSrc = viewTree.GetText().ToString();
        // Custom colors are sorted alphabetically: brand-coral -> slot 24, brand-teal -> slot 25.
        Assert.Contains("ColorToken.FromThemeSlot(25)", viewSrc, StringComparison.Ordinal);
        Assert.Contains("ColorToken.FromThemeSlot(24, 102)", viewSrc, StringComparison.Ordinal);
        Assert.Contains("ColorToken.FromTheme(global::Ravia.ThemeColorId.Accent, 128)", viewSrc, StringComparison.Ordinal);
        Assert.Contains("ColorToken.FromTheme(global::Ravia.ThemeColorId.BadgeBackground, 64)", viewSrc, StringComparison.Ordinal);
        Assert.Contains("ColorToken.FromHexRgba(0x1E293B80u)", viewSrc, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void CustomTheme_MustFail_OnSlotOverflowDuplicateAndMalformedHex()
    {
        // > 40 custom colors -> RAV034.
        var sb = new StringBuilder();
        sb.AppendLine("{ \"colors\": {");
        for (int i = 0; i < 41; i++)
        {
            sb.Append($"  \"slot-{i:D2}\": {{ \"light\": \"#112233\", \"dark\": \"#445566\" }}");
            sb.AppendLine(i < 40 ? "," : string.Empty);
        }

        sb.AppendLine("} }");

        var (_, overflowDiags, _) = RunGenerator([("/app/ravia.theme.json", sb.ToString())]);
        Assert.Contains(overflowDiags, d => d.Id == "RAV034");

        // Duplicate across JSON and CSS -> RAV034.
        var (_, dupDiags, _) = RunGenerator([
            ("/app/ravia.theme.json", "{ \"colors\": { \"dup\": { \"light\": \"#112233\", \"dark\": \"#445566\" } } }"),
            ("/app/ravia.theme.css", "@theme { --color-dup: #112233; }"),
        ]);
        Assert.Contains(dupDiags, d => d.Id == "RAV034");

        // Invalid opacity > 100 -> RAV012.
        var (_, badOpacityDiags, _) = RunGenerator([("/app/Bad.ravia", "<Box Class=\"bg-accent/150\" />")]);
        Assert.Contains(badOpacityDiags, d => d.Id == "RAV012");
    }

    [Fact]
    public void CustomThemeParser_CoversHexVariantsCssCommentsShorthandsAndErrorDiagnostics()
    {
        // String shorthand, 3-digit #RGB, 8-digit #RRGGBBAA, CSS comments, built-in override in CSS, dark-only override.
        const string json = """
            {
              "colors": {
                "short-rgb": "#0F8",
                "alpha-hex": { "light": "#112233CC", "dark": "#445566EE" },
                "light-only": { "light": "#AABBCC" }
              }
            }
            """;

        const string css = """
            /* Header comment */
            @theme {
              /* inline comment */
              --color-accent: #123456;
              --color-css-only: #0F8;
            }
            @theme dark {
              --color-accent: #654321;
              --color-css-only: #F08;
              --color-dark-only: #998877;
            }
            """;

        var (trees, diags, updated) = RunGenerator([
            ("/app/ravia.theme.json", json),
            ("/app/ravia.theme.css", css),
            ("/app/Sample.ravia", "<Col Class=\"bg-short-rgb/50 text-alpha-hex/25 border-css-only/0\"><Text Class=\"text-dark-only\">Ok</Text></Col>"),
        ]);

        Assert.Empty(diags);
        Assert.Contains(trees, t => t.FilePath.EndsWith("RaviaThemeTokens.g.cs", StringComparison.Ordinal));
        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);

        // Malformed JSON / malformed CSS / bad hex / bad token names / missing colors object -> RAV034.
        var (_, badJsonDiags, _) = RunGenerator([("/app/ravia.theme.json", "{ not-valid-json ")]);
        Assert.Contains(badJsonDiags, d => d.Id == "RAV034");

        var (_, badColorValDiags, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\": { \"bad-hex\": \"#ZZZZZZ\", \"123bad\": \"#112233\", \"bad-obj\": 42, \"missing-light\": { \"dark\": \"#112233\" } } }")]);
        Assert.Contains(badColorValDiags, d => d.Id == "RAV034");

        var (_, badCssDiags, _) = RunGenerator([("/app/ravia.theme.css", "@theme { --not-color: #112233; --color-bad: nothex; } @theme unknown { --color-x: #112233; }")]);
        Assert.Contains(badCssDiags, d => d.Id == "RAV034");

        // Additional JSON/CSS parser error & skip-value branches + value-equality invariants.
        var (_, skipBranchesDiags, _) = RunGenerator([
            ("/app/ravia.theme.json", "{ \"meta\": [1, 2.5, true, false, null, { \"nested\": \"a\\nb\\t\\\\\\\"\\u0041\" }], \"colors\": { \"ok\": { \"light\": \"#123456\", \"dark\": \"#654321\" } } }"),
        ]);
        Assert.Empty(skipBranchesDiags);

        var (_, extraPropDiag, _) = RunGenerator([
            ("/app/ravia.theme.json", "{ \"colors\": { \"ok\": { \"light\": \"#123456\", \"extra\": true } } }"),
        ]);
        Assert.Contains(extraPropDiag, d => d.Id == "RAV034");

        var (_, badJsonCases1, _) = RunGenerator([("/app/ravia.theme.json", "[]")]);
        Assert.Contains(badJsonCases1, d => d.Id == "RAV034");
        var (_, badJsonCases2, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\": \"not-obj\" }")]);
        Assert.Contains(badJsonCases2, d => d.Id == "RAV034");
        var (_, badJsonCases3, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\": { \"x\": \"#123456\" } \"trailing\": 1 }")]);
        Assert.Contains(badJsonCases3, d => d.Id == "RAV034");
        var (_, badCssUnclosed, _) = RunGenerator([("/app/ravia.theme.css", "/* unclosed")]);
        Assert.Empty(badCssUnclosed);
        var (_, badCssUnclosedBlock, _) = RunGenerator([("/app/ravia.theme.css", "@theme { --color-a: #112233;")]);
        Assert.Contains(badCssUnclosedBlock, d => d.Id == "RAV034");
        var (_, badCssNoBrace, _) = RunGenerator([("/app/ravia.theme.css", "@theme --color-a: #112233;")]);
        Assert.Contains(badCssNoBrace, d => d.Id == "RAV034");
        var (_, badCssNoColon, _) = RunGenerator([("/app/ravia.theme.css", "@theme { --color-a #112233; }")]);
        Assert.Contains(badCssNoColon, d => d.Id == "RAV034");
        var (_, conflictDiags, _) = RunGenerator([
            ("/app/ravia.theme.json", "{ \"colors\": { \"dup\": \"#112233\" } }"),
            ("/app/ravia.theme.css", "@theme { --color-dup: #445566; }"),
        ]);
        Assert.Contains(conflictDiags, d => d.Id == "RAV034");
        var (_, sameCssDupDiags, _) = RunGenerator([
            ("/app/ravia.theme.css", "@theme { --color-dup: #112233; --color-dup: #445566; }"),
        ]);
        Assert.Contains(sameCssDupDiags, d => d.Id == "RAV034");
        var (_, darkBuiltInCss, _) = RunGenerator([
            ("/app/ravia.theme.css", "@theme dark { --color-surface: #111111; --color-text-primary: #EEEEEE; }"),
            ("/app/DarkOnlyOverride.ravia", "<Box Class=\"bg-surface\"><Text Class=\"text-primary\">Ok</Text></Box>"),
        ]);
        Assert.Empty(darkBuiltInCss);
        var (_, badJsonUnclosedStr, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\": { \"a\": \"#112233")]);
        Assert.Contains(badJsonUnclosedStr, d => d.Id == "RAV034");
        var (_, badJsonMissingColon, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\" {} }")]);
        Assert.Contains(badJsonMissingColon, d => d.Id == "RAV034");
        var (_, badJsonEmptyColors, _) = RunGenerator([("/app/ravia.theme.json", "{ \"colors\": { \"a\": {} } }")]);
        Assert.Contains(badJsonEmptyColors, d => d.Id == "RAV034");

        // Incremental generator caching re-run exercises value equality across CustomThemeModel / CustomThemeColorEntry / ThemeSourceFile.
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([]);
        var gen = new RaviaRazorGenerator().AsSourceGenerator();
        var opts = new ThemeOptionsProvider("MyApp", "/app");
        AdditionalText[] inputs =
        [
            new InMemoryAdditionalText("/app/ravia.theme.json", "{ \"colors\": { \"brand-a\": \"#112233\" } }"),
            new InMemoryAdditionalText("/app/ThemedPage.ravia", "<Box Class=\"bg-brand-a/50\" />"),
        ];
        GeneratorDriver driver = CSharpGeneratorDriver.Create([gen], inputs, parseOpts, opts);
        driver = driver.RunGenerators(comp);
        driver = driver.RunGenerators(comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// noop", options: parseOpts)));
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }
}
