using System.Collections.Immutable;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LocalizationGeneratorTests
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

    private sealed class L10nOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;
        private readonly Dictionary<string, AnalyzerConfigOptions> _perFile;

        public L10nOptionsProvider(
            Dictionary<string, string> global,
            Dictionary<string, Dictionary<string, string>>? perFile = null)
        {
            _global = new DictOptions(global);
            _perFile = new Dictionary<string, AnalyzerConfigOptions>(StringComparer.OrdinalIgnoreCase);
            if (perFile is not null)
            {
                foreach (KeyValuePair<string, Dictionary<string, string>> kvp in perFile)
                {
                    _perFile[kvp.Key] = new DictOptions(kvp.Value);
                }
            }
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            _perFile.TryGetValue(textFile.Path, out AnalyzerConfigOptions? opts) ? opts : _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> GeneratorDiags, CSharpCompilation BaseComp, CSharpCompilation Updated, GeneratorDriver Driver) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string[]? csharpSources = null,
        Dictionary<string, string>? globalProps = null,
        Dictionary<string, Dictionary<string, string>>? perFileMetadata = null,
        bool allowUnsafe = false,
        bool enableXmlDoc = false)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithDocumentationMode(enableXmlDoc ? DocumentationMode.Diagnose : DocumentationMode.Parse);

        SyntaxTree[] parsedTrees = csharpSources is { Length: > 0 }
            ? csharpSources.Select(s => CSharpSyntaxTree.ParseText(s, parseOpts)).ToArray()
            : [];
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation(parsedTrees);
        CSharpCompilationOptions compOpts = baseComp.Options
            .WithAllowUnsafe(allowUnsafe)
            .WithNullableContextOptions(NullableContextOptions.Enable);
        if (enableXmlDoc)
        {
            compOpts = compOpts.WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic>
            {
                ["CS1570"] = ReportDiagnostic.Error,
                ["CS1571"] = ReportDiagnostic.Error,
                ["CS1572"] = ReportDiagnostic.Error,
                ["CS1573"] = ReportDiagnostic.Error,
                ["CS1574"] = ReportDiagnostic.Error,
            });
        }

        CSharpCompilation compilation = baseComp
            .AddReferences(MetadataReference.CreateFromFile(typeof(System.Buffers.IBufferWriter<byte>).Assembly.Location))
            .WithOptions(compOpts);

        var globals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "MyApp",
            ["build_property.ProjectDir"] = "/app",
        };
        if (globalProps is not null)
        {
            foreach (KeyValuePair<string, string> kv in globalProps)
            {
                globals[kv.Key] = kv.Value;
            }
        }

        AdditionalText[] additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: new L10nOptionsProvider(globals, perFileMetadata),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diags);
        return (driver.GetRunResult().GeneratedTrees, diags, compilation, (CSharpCompilation)updated, driver);
    }

    [Fact]
    public void MustFail1_ArbAndRaviaJson_GeneratesTypedCatalog_CompilesWithoutUnsafe_AndHandlesUnicodeBomAndIcuSemantics()
    {
        // Leading UTF-8 BOM (\uFEFF), @@* file metadata ignored, \uXXXX + surrogate pair emoji,
        // XML special chars (<>&) + newlines in description, offset:1 (=0 raw vs # offset),
        // nested select inside plural with #, ICU apostrophe escaping, reordered/subset placeholders, and 5-arg message.
        const string enArb = "\uFEFF" + """
            {
              "@@locale": "en",
              "@@last_modified": "2026-12-11T12:00:00Z",
              "@@author": "Ravia Team",
              "@@context": "Showcase",
              "page_title": "Don't break '{braces}' \uD83D\uDE80",
              "@page_title": {
                "description": "Header with <tags> & symbols\nand a second line"
              },
              "inviteSummary": "{count, plural, offset:1 =0{Nobody else invited} =1{Only {host} is going} one{{host} and {gender, select, female{her # friend} other{their # friend}}} other{{host} and {gender, select, female{her # friends} other{their # friends}}}}",
              "@inviteSummary": {
                "placeholders": {
                  "host": { "type": "String" },
                  "gender": { "type": "String" },
                  "count": { "type": "int", "format": "N0" }
                }
              },
              "fiveArgs": "{a}-{b:N1}-{c:d}-{d}-{e}",
              "@fiveArgs": {
                "placeholders": {
                  "a": { "type": "String" },
                  "b": { "type": "double" },
                  "c": { "type": "DateOnly" },
                  "d": { "type": "bool" },
                  "e": { "type": "Guid" }
                }
              },
              "ordinalPlace": "{rank, selectordinal, one{#st} two{#nd} few{#rd} other{#th}}",
              "@ordinalPlace": {
                "placeholders": {
                  "rank": { "type": "int" }
                }
              }
            }
            """;

        // Polish .ravia.l10n.json mixing formats, reordering placeholders, and omitting unused placeholder in =0 branch.
        const string plJson = """
            {
              "locale": "pl",
              "messages": {
                "page_title": "Cze\u015B\u0107 '{nawiasy}'",
                "inviteSummary": {
                  "text": "{count, plural, offset:1 =0{Nikt inny} =1{Tylko {host}} one{{gender, select, female{Jej # znajomy} other{# znajomy}} od {host}} few{# znajomych od {host}} many{# znajomych od {host}} other{# znajomego}}"
                },
                "fiveArgs": "{e}/{d}/{c:d}/{b:N1}/{a}",
                "ordinalPlace": "{rank, selectordinal, other{#.}}"
              }
            }
            """;

        var (trees, genDiags, _, updated, _) = RunGenerator(
            [
                ("/app/l10n/app_en.arb", enArb),
                ("/app/l10n/strings.pl.ravia.l10n.json", plJson),
            ],
            allowUnsafe: false,
            enableXmlDoc: true);

        Assert.Empty(genDiags);
        SyntaxTree l10nTree = Assert.Single(trees, t => t.FilePath.EndsWith("MyApp.AppStrings.l10n.g.cs", StringComparison.Ordinal));
        string src = l10nTree.GetText().ToString();

        Assert.Contains("public sealed partial class AppStrings : global::Ravia.Localization.RaviaCompiledLocalizationBase, global::Ravia.Localization.ILocalizedCatalog0", src, StringComparison.Ordinal);
        Assert.Contains("public global::Ravia.Localization.LocalizedText<AppStrings> PageTitle =>", src, StringComparison.Ordinal);
        Assert.Contains("public FiveArgsText FiveArgs(", src, StringComparison.Ordinal);
        Assert.Contains("&lt;tags&gt; &amp; symbols", src, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", src, StringComparison.Ordinal);

        // Compile full updated compilation with AllowUnsafeBlocks=false and XML doc diagnostics enabled!
        ImmutableArray<Diagnostic> compErrors = updated.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compErrors);
    }

    [Fact]
    public void MustFail2_Diagnostics_RAV040_Through_RAV045_ReportExactSpansSeverities_AndNeverCascadeCs0246()
    {
        // 1. RAV040: Malformed JSON, orphan @key, missing/invalid locale, invalid key/placeholder/class/ns identifiers.
        var (_, badJsonDiags, _, _, _) = RunGenerator([("/app/l10n/app_en.arb", "{ invalid")]);
        Diagnostic badJson = Assert.Single(badJsonDiags, d => d.Id == "RAV040" && d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(new LinePosition(0, 2), badJson.Location.GetLineSpan().StartLinePosition);

        var (_, orphanAndKeyDiags, _, _, _) = RunGenerator([
            ("/app/l10n/app_en.arb",
                "{\n" +
                "  \"@@locale\": \"en\",\n" +
                "  \"123bad\": \"Starts with digit\",\n" +
                "  \"@ghostKey\": { \"description\": \"Orphan\" },\n" +
                "  \"badPh\": \"Hello\",\n" +
                "  \"@badPh\": { \"placeholders\": { \"foo-bar\": { \"type\": \"String\" } } }\n" +
                "}\n"),
        ]);
        Diagnostic[] rav040List = orphanAndKeyDiags.Where(d => d.Id == "RAV040").ToArray();
        Assert.Equal(3, rav040List.Length);
        Assert.Contains(rav040List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(2, 2)); // "123bad"
        Assert.Contains(rav040List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(3, 2)); // "@ghostKey"
        Assert.Contains(rav040List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(5, 32)); // "foo-bar"

        var (_, noLocaleDiags, _, _, _) = RunGenerator([("/app/l10n/messages.arb", """{ "hello": "Hi" }""")]);
        Assert.Contains(noLocaleDiags, d => d.Id == "RAV040");

        var (_, badClassNsDiags, _, _, _) = RunGenerator(
            [("/app/l10n/app_en.arb", """{ "@@locale": "en", "hello": "Hi" }""")],
            globalProps: new() { ["build_property.RaviaLocalizationClassName"] = "class" });
        Assert.Contains(badClassNsDiags, d => d.Id == "RAV040");

        var (_, badNsDiags, _, _, _) = RunGenerator(
            [("/app/l10n/app_en.arb", """{ "@@locale": "en", "hello": "Hi" }""")],
            globalProps: new() { ["build_property.RaviaLocalizationNamespace"] = "MyApp.123Bad" });
        Assert.Contains(badNsDiags, d => d.Id == "RAV040");

        // 2. RAV041: Missing key warning still emits AppStrings without cascading CS0246 in .ravia consumer!
        const string enBase = """
            {
              "@@locale": "en",
              "hello": "Hello",
              "goodbye": "Goodbye"
            }
            """;
        const string plMissing = """
            {
              "@@locale": "pl",
              "hello": "Cześć"
            }
            """;
        const string consumerRavia = """
            @inject AppStrings L
            <Text>@L.Goodbye</Text>
            """;
        var (missingTrees, missingDiags, _, missingUpdated, _) = RunGenerator([
            ("/app/l10n/app_en.arb", enBase),
            ("/app/l10n/app_pl.arb", plMissing),
            ("/app/Consumer.ravia", consumerRavia),
        ]);
        Diagnostic rav041 = Assert.Single(missingDiags, d => d.Id == "RAV041");
        Assert.Equal(DiagnosticSeverity.Warning, rav041.Severity);
        Assert.Equal(new LinePosition(0, 0), rav041.Location.GetLineSpan().StartLinePosition);
        Assert.Contains(missingTrees, t => t.FilePath.EndsWith("MyApp.AppStrings.l10n.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(missingUpdated.GetDiagnostics(), d => d.Id == "CS0246" || d.Severity == DiagnosticSeverity.Error);

        // 3. RAV042: Unknown placeholder & incompatible selector kind with exact value span line/col.
        var (_, rav042Diags, _, _, _) = RunGenerator([
            ("/app/l10n/app_en.arb",
                "{\n" +
                "  \"@@locale\": \"en\",\n" +
                "  \"items\": \"{count, plural, one{# item} other{# items}}\"\n" +
                "}\n"),
            ("/app/l10n/app_pl.arb",
                "{\n" +
                "  \"@@locale\": \"pl\",\n" +
                "  \"items\": \"{unknown} {count, select, a{A} other{B}}\"\n" +
                "}\n"),
        ]);
        Diagnostic[] rav042List = rav042Diags.Where(d => d.Id == "RAV042" && d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(2, rav042List.Length);
        Assert.All(rav042List, d => Assert.Equal(new LinePosition(2, 11), d.Location.GetLineSpan().StartLinePosition));

        // 4. RAV043: Unclosed '{', unclosed quoted '{, missing 'other', '#' outside plural, invalid offset, Int32 overflow.
        var (_, rav043Diags, _, _, _) = RunGenerator([
            ("/app/l10n/app_en.arb",
                "{\n" +
                "  \"@@locale\": \"en\",\n" +
                "  \"unclosedBrace\": \"Hello {name\",\n" +
                "  \"unclosedQuote\": \"Bad '{unclosed\",\n" +
                "  \"missingOther\": \"{n, plural, one{#}}\",\n" +
                "  \"strayPound\": \"Outside # plural\",\n" +
                "  \"badOffset\": \"{n, plural, offset:-2 other{#}}\",\n" +
                "  \"hugeExact\": \"{n, plural, =3000000000{Big} other{#}}\"\n" +
                "}\n"),
        ]);
        Diagnostic[] rav043List = rav043Diags.Where(d => d.Id == "RAV043" && d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(6, rav043List.Length);
        Assert.Contains(rav043List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(2, 19));
        Assert.Contains(rav043List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(5, 16));
        Assert.Contains(rav043List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(7, 15));

        // 5. RAV044: Duplicate JSON key, normalized collision, base/object/5+-arg Text collisions, duplicate locale, duplicate catalog HintName.
        var (_, rav044Diags, _, _, _) = RunGenerator([
            ("/app/l10n/app_en.arb",
                "{\n" +
                "  \"@@locale\": \"en\",\n" +
                "  \"dup\": \"A\",\n" +
                "  \"dup\": \"B\",\n" +
                "  \"item_count\": \"One\",\n" +
                "  \"itemCount\": \"Two\",\n" +
                "  \"set_culture\": \"Collides with base\",\n" +
                "  \"get_string\": \"Collides with ILocalizedCatalog0\",\n" +
                "  \"app_strings\": \"Collides with class\",\n" +
                "  \"fiveArgs\": \"{a}{b}{c}{d}{e}\",\n" +
                "  \"fiveArgsText\": \"Collides with generated 5-arg nested struct\"\n" +
                "}\n"),
            ("/app/l10n/other_en.arb", """{ "@@locale": "en", "hello": "Dup locale" }"""),
        ]);
        Diagnostic[] rav044List = rav044Diags.Where(d => d.Id == "RAV044" && d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(rav044List.Length >= 7);
        Assert.Contains(rav044List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(3, 2)); // second "dup"
        Assert.Contains(rav044List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(5, 2)); // "itemCount"
        Assert.Contains(rav044List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(10, 2)); // "fiveArgsText"

        // Duplicate (Namespace, ClassName) catalog HintName collision (case-insensitive HintName).
        var (_, dupCatalogDiags, _, _, _) = RunGenerator(
            [
                ("/app/l10n/a_en.arb", """{ "@@locale": "en", "hello": "A" }"""),
                ("/app/l10n/b_en.arb", """{ "@@locale": "en", "hello": "B" }"""),
            ],
            perFileMetadata: new()
            {
                ["/app/l10n/a_en.arb"] = new() { ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "SharedStrings" },
                ["/app/l10n/b_en.arb"] = new() { ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "sharedstrings" },
            });
        Assert.Contains(dupCatalogDiags, d => d.Id == "RAV044" && d.Severity == DiagnosticSeverity.Error);

        // 6. RAV045: Unknown type, :fmt on string, [Rr] on decimal, 'U' on DateTimeOffset, time format on DateOnly, Flutter skeleton.
        var (_, rav045Diags, _, _, _) = RunGenerator([
            ("/app/l10n/app_en.arb",
                "{\n" +
                "  \"@@locale\": \"en\",\n" +
                "  \"badTypes\": \"{x} {s:N2} {dec:R} {dto:U} {d:t} {c}\",\n" +
                "  \"@badTypes\": {\n" +
                "    \"placeholders\": {\n" +
                "      \"x\": { \"type\": \"BigInteger\" },\n" +
                "      \"s\": { \"type\": \"String\" },\n" +
                "      \"dec\": { \"type\": \"decimal\" },\n" +
                "      \"dto\": { \"type\": \"DateTimeOffset\" },\n" +
                "      \"d\": { \"type\": \"DateOnly\" },\n" +
                "      \"c\": { \"type\": \"double\", \"format\": \"compactCurrency\" }\n" +
                "    }\n" +
                "  }\n" +
                "}\n"),
        ]);
        Diagnostic[] rav045List = rav045Diags.Where(d => d.Id == "RAV045" && d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(rav045List.Length >= 6);
        Assert.Contains(rav045List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(5, 6)); // "x"
        Assert.Contains(rav045List, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(2, 14)); // value span
    }

    [Fact]
    public void MustFail3_IncrementalCaching_PreGenDiObservation_AndMsBuildProjection()
    {
        // (a) @inject AppStrings L across @using namespace + .ravia.cs [Inject] & constructor DI (IErrorTypeSymbol)
        const string enArb = """
            {
              "@@locale": "en",
              "hello": "Hello"
            }
            """;
        const string plArbV1 = """
            {
              "@@locale": "pl",
              "hello": "Cześć"
            }
            """;
        const string plArbV2 = """
            {
              "@@locale": "pl",
              "hello": "Witaj"
            }
            """;
        const string viewRavia = """
            @using MyApp.L10n
            @inject AppStrings L
            <Col>
                <Text>@L.Hello</Text>
                <CodeBehindChild />
            </Col>
            """;
        const string childRavia = """
            <Text>@Strings.Hello</Text>
            """;
        const string childCodeBehind = """
            using Ravia;
            using MyApp.L10n;

            namespace MyApp;

            public partial class CodeBehindChild : RaviaComponent
            {
                private readonly AppStrings _ctorStrings;

                public CodeBehindChild(AppStrings ctorStrings)
                {
                    _ctorStrings = ctorStrings;
                }

                [Inject]
                public AppStrings Strings { get; set; } = default!;
            }
            """;

        var globals1 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "MyApp",
            ["build_property.ProjectDir"] = "/app",
            ["build_property.RaviaLocalizationNamespace"] = "MyApp.L10n",
            ["build_property._RaviaAssetManifest"] = "assets/a.png",
        };

        var (trees1, diags1, baseComp, updated1, driver1) = RunGenerator(
            [
                ("/app/l10n/app_en.arb", enArb),
                ("/app/l10n/app_pl.arb", plArbV1),
                ("/app/View.ravia", viewRavia),
                ("/app/CodeBehindChild.ravia", childRavia),
            ],
            csharpSources: [childCodeBehind],
            globalProps: globals1);

        Assert.Empty(diags1);
        Assert.Empty(updated1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        string viewSrc = Assert.Single(trees1, t => t.FilePath.Contains("View.ravia", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("Observe(__loc_L);", viewSrc, StringComparison.Ordinal);
        Assert.Contains("GetRequiredService<global::MyApp.L10n.AppStrings>", viewSrc, StringComparison.Ordinal);

        string childSrc = Assert.Single(trees1, t => t.FilePath.Contains("CodeBehindChild.ravia", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("Observe(__loc_Strings);", childSrc, StringComparison.Ordinal);

        // (b) Editing translation text in app_pl.arb must keep RaviaRazorEmit Cached/Unchanged while RaviaLocalization is Modified!
        // Reuse the EXACT same baseComp instance across driver1 -> driver2 -> driver3.
        AdditionalText[] editedPl =
        [
            new InMemoryAdditionalText("/app/l10n/app_en.arb", enArb),
            new InMemoryAdditionalText("/app/l10n/app_pl.arb", plArbV2),
            new InMemoryAdditionalText("/app/View.ravia", viewRavia),
            new InMemoryAdditionalText("/app/CodeBehindChild.ravia", childRavia),
        ];
        GeneratorDriver driver2 = driver1.ReplaceAdditionalTexts(ImmutableArray.Create(editedPl));
        driver2 = driver2.RunGenerators(baseComp);
        GeneratorRunResult run2 = driver2.GetRunResult().Results[0];

        Assert.True(run2.TrackedSteps.TryGetValue("RaviaLocalization", out ImmutableArray<IncrementalGeneratorRunStep> run2L10nSteps));
        Assert.Contains(run2L10nSteps.SelectMany(s => s.Outputs), o => o.Reason == IncrementalStepRunReason.Modified);

        Assert.True(run2.TrackedSteps.TryGetValue("RaviaRazorEmit", out ImmutableArray<IncrementalGeneratorRunStep> run2RazorSteps));
        Assert.NotEmpty(run2RazorSteps);
        Assert.All(
            run2RazorSteps.SelectMany(s => s.Outputs),
            o => Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));

        string updatedL10nSrc = Assert.Single(run2.GeneratedSources, s => s.HintName == "MyApp.L10n.AppStrings.l10n.g.cs").SourceText.ToString();
        Assert.Contains("Witaj", updatedL10nSrc, StringComparison.Ordinal);

        // (c) Editing unrelated _RaviaAssetManifest must keep RaviaLocalization Cached/Unchanged!
        var globalsAssetEdit = new Dictionary<string, string>(globals1, StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaAssetManifest"] = "assets/a.png|assets/b.png",
        };
        GeneratorDriver driver3 = driver2.WithUpdatedAnalyzerConfigOptions(new L10nOptionsProvider(globalsAssetEdit));
        driver3 = driver3.RunGenerators(baseComp);
        GeneratorRunResult run3 = driver3.GetRunResult().Results[0];

        Assert.True(run3.TrackedSteps.TryGetValue("RaviaLocalization", out ImmutableArray<IncrementalGeneratorRunStep> run3L10nSteps));
        Assert.NotEmpty(run3L10nSteps);
        Assert.All(
            run3L10nSteps.SelectMany(s => s.Outputs),
            o => Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));

        // (d) Verify Ravia.Compiler.props XML structure (evaluation-order safety, CompileDesignTime, deduplication).
        string propsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props"));
        string propsXml = File.ReadAllText(propsPath);
        XDocument doc = XDocument.Parse(propsXml);
        Assert.Contains("_IsDefaultRaviaL10n", propsXml, StringComparison.Ordinal);
        Assert.Contains("CompileDesignTime", propsXml, StringComparison.Ordinal);
        Assert.Contains("Remove=\"@(RaviaLocalization);@(_RaviaL10nFinal)\"", propsXml, StringComparison.Ordinal);
        Assert.Contains("RaviaLocalizationClassName", propsXml, StringComparison.Ordinal);
        Assert.Contains("RaviaLocalizationNamespace", propsXml, StringComparison.Ordinal);
        Assert.Contains("RaviaLocalizationLocale", propsXml, StringComparison.Ordinal);
        Assert.Contains("RaviaLocalizationIsTemplate", propsXml, StringComparison.Ordinal);
        Assert.NotNull(doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Target" && e.Attribute("Name")?.Value == "_RaviaPrepareLocalization"));
    }

    [Fact]
    public void MultiCatalog_PerFileMetadata_AndRegionalFallback_EmitSeparateCatalogsCleanly()
    {
        const string checkoutEn = """
            {
              "@@locale": "en",
              "payNow": "Pay {amount, number, currency}"
            }
            """;
        const string checkoutPl = """
            {
              "@@locale": "pl",
              "payNow": "Zapłać {amount, number, currency}"
            }
            """;
        const string checkoutPlPl = """
            {
              "@@locale": "pl-PL"
            }
            """;

        var perFile = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["/app/l10n/checkout_en.arb"] = new() { ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "CheckoutStrings" },
            ["/app/l10n/checkout_pl.arb"] = new() { ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "CheckoutStrings" },
            ["/app/l10n/checkout_pl_PL.arb"] = new() { ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "CheckoutStrings" },
        };

        var (trees, diags, _, updated, _) = RunGenerator(
            [
                ("/app/l10n/checkout_en.arb", checkoutEn),
                ("/app/l10n/checkout_pl.arb", checkoutPl),
                ("/app/l10n/checkout_pl_PL.arb", checkoutPlPl),
            ],
            perFileMetadata: perFile);

        // pl-PL misses payNow -> RAV041 warning, falls back to parent 'pl' ("Zapłać"), compiles cleanly!
        Assert.Single(diags, d => d.Id == "RAV041" && d.Severity == DiagnosticSeverity.Warning);
        SyntaxTree checkoutTree = Assert.Single(trees, t => t.FilePath.EndsWith("MyApp.CheckoutStrings.l10n.g.cs", StringComparison.Ordinal));
        string src = checkoutTree.GetText().ToString();
        Assert.Contains("public sealed partial class CheckoutStrings", src, StringComparison.Ordinal);
        Assert.Contains("Zapłać ", src, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void ReviewRound1Regressions_CollidingParamNames_QuotedHashOutsidePlural_AndRightToLeftLocaleInference()
    {
        // 1. Everyday placeholder names colliding with formatter parameters/locals compile cleanly in both <=4 and 5+ arg forms.
        const string enArb = """
            {
              "@@locale": "en",
              "routeTo": "To {destination} in {culture} ({localeIndex}, {bytesWritten})",
              "fiveColliding": "{destination}-{culture}-{__w}-{__loc}-{__c}",
              "issueHash": "Issue '#'42",
              "outsideHash": "Outside '#' plural",
              "controlChars": "Line\b\f\u001b\u0085\u2028\u2029End"
            }
            """;

        var (trees, diags, _, updated, _) = RunGenerator([("/app/l10n/app_en.arb", enArb)], allowUnsafe: false, enableXmlDoc: true);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        string src = Assert.Single(trees, t => t.FilePath.EndsWith("MyApp.AppStrings.l10n.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("\"Issue #42\"u8", src, StringComparison.Ordinal);
        Assert.Contains("\"Outside # plural\"u8", src, StringComparison.Ordinal);
        Assert.Contains("\\u0085\\u2028\\u2029", src, StringComparison.Ordinal);

        // 2. Right-to-left underscore BCP-47 filename inference for both .arb and .ravia.l10n.json, and separator-free -> RAV040.
        var (inferredTrees, inferredDiags, _, inferredUpdated, _) = RunGenerator([
            ("/app/l10n/my_app_en_US.arb", """{ "hello": "Hi US" }"""),
            ("/app/l10n/my_app_pl.arb", """{ "hello": "Cześć" }"""),
        ]);
        Assert.Empty(inferredDiags);
        Assert.Empty(inferredUpdated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        string inferredSrc = Assert.Single(inferredTrees, t => t.FilePath.EndsWith("MyApp.AppStrings.l10n.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("\"en-US\"", inferredSrc, StringComparison.Ordinal);
        Assert.Contains("\"pl\"", inferredSrc, StringComparison.Ordinal);

        var (jsonTrees, jsonDiags, _, _, _) = RunGenerator([
            ("/app/l10n/strings_en_US.ravia.l10n.json", """{ "messages": { "hello": "Hi US JSON" } }"""),
        ]);
        Assert.Empty(jsonDiags);
        string jsonSrc = Assert.Single(jsonTrees, t => t.FilePath.EndsWith("MyApp.AppStrings.l10n.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("\"en-US\"", jsonSrc, StringComparison.Ordinal);

        var (_, sepFreeDiags, _, _, _) = RunGenerator([
            ("/app/l10n/app.ravia.l10n.json", """{ "messages": { "hello": "No locale" } }"""),
        ]);
        Assert.Contains(sepFreeDiags, d => d.Id == "RAV040" && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Coverage_JsonReaderEscapesErrors_IcuParserErrors_AndPlaceholderValidationMatrix()
    {
        // 1. Valid JSON exercising all escape sequences, surrogate pairs, numbers, booleans, nulls, arrays, and all 12 placeholder types + ICU styles.
        const string richEn = """
            {
              "@@locale": "en",
              "@@context": "coverage",
              "@@meta": { "arr": [1, -2, 3.14, 1e2, true, false, null, "nested\/\"\\\/\b\f\n\r\t\u0041\uD83D\uDE00"] },
              "escapes": "Quotes \" slash \\ solidus \/ ctrl \b\f\n\r\t ascii \u0041 emoji \uD83D\uDE00",
              "allTypes": "{s} {i} {l} {d:N2} {f:R} {m:C} {b} {dt:g} {dto:O} {donly:d} {tonly:t} {g}",
              "@allTypes": {
                "description": "Tests <all> & \"12\" types\nacross lines",
                "placeholders": {
                  "s": { "type": "string" },
                  "i": { "type": "int" },
                  "l": { "type": "long" },
                  "d": { "type": "double" },
                  "f": { "type": "float" },
                  "m": { "type": "decimal" },
                  "b": { "type": "bool" },
                  "dt": { "type": "DateTime" },
                  "dto": { "type": "DateTimeOffset" },
                  "donly": { "type": "DateOnly" },
                  "tonly": { "type": "TimeOnly" },
                  "g": { "type": "Guid" }
                }
              },
              "icuStyles": "{n1, number, integer} {n2, number, decimal} {n3, number, percent} {n4, number, currency} {dt1, date, short} {dt2, date, medium} {dt3, date, long} {dt4, date, full} {tm1, time, short} {tm2, time, long}",
              "arbAliases": "{a} {b} {c} {d}",
              "@arbAliases": {
                "placeholders": {
                  "a": { "type": "double", "format": "decimalPattern" },
                  "b": { "type": "double", "format": "percentPattern" },
                  "c": { "type": "decimal", "format": "currency" },
                  "d": { "type": "DateTime", "format": "yMd" }
                }
              },
              "nestedPluralSelect": "{count, plural, offset:1 =0{none} one{{role, select, admin{Admin #} other{User #}}} other{# total}}",
              "ordMsg": "{rank, selectordinal, one{#st} two{#nd} few{#rd} other{#th}}"
            }
            """;

        var (_, richDiags, _, richUpdated, _) = RunGenerator([("/app/l10n/rich_en.arb", richEn)], allowUnsafe: false, enableXmlDoc: true);
        Assert.Empty(richDiags);
        Assert.Empty(richUpdated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // 2. Malformed JSON inputs covering L10nJsonReader error branches.
        string[] brokenJsons =
        [
            "",
            "[1, 2, 3]",
            """{ "a": "unterminated""",
            """{ "a": "bad \q escape" }""",
            """{ "a": "bad \u12G4 hex" }""",
            """{ "a": "bad \uD83D lone high" }""",
            """{ "a": "bad \uDC00 lone low" }""",
            """{ "a" "missing colon" }""",
            """{ "a": "ok", }""",
            """{ "a": tru }""",
            """{ "a": fals }""",
            """{ "a": nul }""",
            """{ "a": 1. }""",
            """{ "a": 1e }""",
            """{ "a": [1, 2 }""",
            """{ "a": "ok" } trailing""",
            "{ \"a\": \"ctrl\u0001raw\" }",
            "{ \"@@locale\": \"en\", \"a\": 123 }",
            "{ \"@@locale\": \"en\", \"@orphan\": {} }",
            "{ \"@@locale\": \"en\", \"1badKey\": \"v\" }",
        ];

        foreach (string badJson in brokenJsons)
        {
            var (_, badDiags, _, _, _) = RunGenerator([("/app/l10n/bad_en.arb", badJson)]);
            Assert.Contains(badDiags, d => d.Id == "RAV040" && d.Severity == DiagnosticSeverity.Error);
        }

        // 3. Invalid ICU syntax & RAV045 type/format/range/keyword/namespace diagnostics.
        const string icuAndFormatErrors = """
            {
              "@@locale": "en",
              "unclosedBrace": "Hi {name",
              "strayClose": "Hi } there",
              "emptyPlaceholder": "Hi {}",
              "unclosedQuote": "Hi '{unclosed",
              "missingOtherPlural": "{n, plural, one{# item}}",
              "missingOtherSelect": "{r, select, admin{Admin}}",
              "badOffset": "{n, plural, offset:abc other{#}}",
              "negOffset": "{n, plural, offset:-1 other{#}}",
              "hugeExact": "{n, plural, =9999999999999{huge} other{#}}",
              "badPluralKey": "{n, plural, bogus{#} other{#}}",
              "badKind": "{n, unknownkind, other{#}}",
              "badNumStyle": "{n, number, bogusStyle}",
              "badDateStyle": "{d, date, bogusStyle}",
              "badStringFmt": "{s:N2}",
              "badBoolFmt": "{b:N0}",
              "badGuidFmt": "{g:Z}",
              "badDtoU": "{dto:U}",
              "badDecR": "{dec:R}",
              "badIntR": "{cnt:r}",
              "badType": "{x}",
              "badIntl": "{d}",
              "@badStringFmt": { "placeholders": { "s": { "type": "string" } } },
              "@badBoolFmt": { "placeholders": { "b": { "type": "bool" } } },
              "@badGuidFmt": { "placeholders": { "g": { "type": "Guid" } } },
              "@badDtoU": { "placeholders": { "dto": { "type": "DateTimeOffset" } } },
              "@badDecR": { "placeholders": { "dec": { "type": "decimal" } } },
              "@badIntR": { "placeholders": { "cnt": { "type": "int" } } },
              "@badType": { "placeholders": { "x": { "type": "Widget" } } },
              "@badIntl": { "placeholders": { "d": { "type": "DateTime", "format": "yMMMMEEEEd" } } }
            }
            """;

        var (_, errDiags, _, _, _) = RunGenerator([("/app/l10n/err_en.arb", icuAndFormatErrors)]);
        Assert.Contains(errDiags, d => d.Id == "RAV043" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(errDiags, d => d.Id == "RAV045" && d.Severity == DiagnosticSeverity.Error);

        // 4. Keyword ClassName and malformed Namespace -> RAV040.
        var (_, kwDiags, _, _, _) = RunGenerator(
            [("/app/l10n/app_en.arb", """{ "@@locale": "en", "hi": "Hi" }""")],
            perFileMetadata: new Dictionary<string, Dictionary<string, string>>
            {
                ["/app/l10n/app_en.arb"] = new()
                {
                    ["build_metadata.AdditionalFiles.RaviaLocalizationClassName"] = "class",
                    ["build_metadata.AdditionalFiles.RaviaLocalizationNamespace"] = "Bad..Ns",
                },
            });
        Assert.Contains(kwDiags, d => d.Id == "RAV040" && d.Severity == DiagnosticSeverity.Error);

        // 5. Incompatible plural vs select across locales -> RAV042.
        var (_, mismatchDiags, _, _, _) = RunGenerator([
            ("/app/l10n/m_en.arb", """{ "@@locale": "en", "k": "{x, plural, one{#} other{#}}" }"""),
            ("/app/l10n/m_pl.arb", """{ "@@locale": "pl", "k": "{x, select, a{A} other{B}}" }"""),
        ]);
        Assert.Contains(mismatchDiags, d => d.Id == "RAV042" && d.Severity == DiagnosticSeverity.Error);

        // 6. .ravia.l10n.json metadata/structured entries, @@x-class/@@x-namespace, dot/script/numeric-region filenames, and ICU quoting/syntax edge branches.
        const string structuredJson = """
            {
              "@@locale": "en",
              "className": "StructuredStrings",
              "namespace": "MyApp.Structured",
              "isTemplate": "true",
              "messages": {
                "hello_world": { "text": "It''s '{a''b}' ok", "description": "Quoted apostrophes" },
                "cta-btn": "Click",
                "nav.home": "Home",
                "badPluralType": { "text": "{p, plural, other{#}}", "placeholders": { "p": { "type": "string" } } },
                "badSelectType": { "text": "{s, select, a{A} other{B}}", "placeholders": { "s": { "type": "int" } } },
                "missingTextObj": { "description": "No text field" },
                "untermFmt": "{n:N2",
                "emptyFmt": "{n:}",
                "badSep": "{n!}",
                "missingKeyword": "{n,}",
                "untermClause": "{n, number",
                "untermBranch": "{n, plural, other{open",
                "deepNest": "{a, select, other{{b, select, other{{c, select, other{{d, select, other{{e, select, other{{f, select, other{{g, select, other{{h, select, other{{i, select, other{too deep}}}}}}}}}}}}}}}}}}"
              }
            }
            """;
        var (_, structDiags, _, _, _) = RunGenerator([
            ("/app/l10n/structured.en-US.ravia.l10n.json", structuredJson),
            ("/app/l10n/bad_messages_en.ravia.l10n.json", """{ "locale": "en", "messages": 123 }"""),
            ("/app/l10n/arb_x_en.arb", """{ "@@locale": "en", "@@x-class": "XStrings", "@@x-namespace": "MyApp.X", "k": "{s} {n, plural, one{#} other{#}}" }"""),
            ("/app/l10n/arb_x_zh_Hans_CN.arb", """{ "k": "{s, plural, other{#}} {n, select, a{A} other{B}} {extra}" }"""),
            ("/app/l10n/arb_x_es_419.arb", """{ "k": "{s} {n, plural, one{#} other{#}}" }"""),
            ("/app/l10n/arb_x-fr-CA.arb", """{ "k": "{s} {n, plural, one{#} other{#}}" }"""),
        ]);
        Assert.Contains(structDiags, d => d.Id == "RAV040");
        Assert.Contains(structDiags, d => d.Id == "RAV042");
        Assert.Contains(structDiags, d => d.Id == "RAV043");
    }
}
