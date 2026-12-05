using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M5a1CompilerTests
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

    private sealed class M5a1OptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M5a1OptionsProvider(
            string rootNamespace,
            string projectDir,
            string? fontManifest = null,
            string? packageId = null)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.ProjectDir"] = projectDir,
            };
            if (fontManifest is not null) dict["build_property._RaviaFontManifest"] = fontManifest;
            if (packageId is not null) dict["build_property._RaviaPackageId"] = packageId;
            _global = new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string? fontManifest = null,
        string? packageId = null,
        MetadataReference[]? extraRefs = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([]);
        if (extraRefs is { Length: > 0 })
        {
            compilation = compilation.AddReferences(extraRefs);
        }

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new M5a1OptionsProvider("MyApp", "/app", fontManifest, packageId);
        AdditionalText[] additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult().GeneratedTrees, genDiags, (CSharpCompilation)updated);
    }

    [Fact]
    public void RaviaFont_EmitsManifest_Constants_AndConsumerBootstrapAcrossReferencedFontOnlyLibrary()
    {
        // 1. Compile a font-only NuGet library assembly with <RaviaFont>
        var (libTrees, libDiags, libComp) = RunGenerator(
            additionalFiles: [],
            fontManifest: "Inter=assets/fonts/Inter-Variable.ttf|Playfair Display=assets/fonts/Playfair.otf",
            packageId: "MyFontKit");

        Assert.Empty(libDiags);
        string libPkgSource = libTrees.Single(t => t.FilePath.EndsWith("RaviaFontPackage.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("[assembly: global::Ravia.RaviaFontPackageAttribute(\"MyFontKit\"", libPkgSource, StringComparison.Ordinal);
        Assert.Contains("public static class __RaviaFontAnchor", libPkgSource, StringComparison.Ordinal);
        Assert.Contains("public const string Inter = \"Inter\";", libPkgSource, StringComparison.Ordinal);
        Assert.Contains("public const string Playfair_Display = \"Playfair Display\";", libPkgSource, StringComparison.Ordinal);

        // Emit the font-only library to an in-memory PE MetadataReference
        using var peStream = new MemoryStream();
        var emitResult = libComp.Emit(peStream);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));
        peStream.Position = 0;
        MetadataReference libRef = MetadataReference.CreateFromStream(peStream);

        // 2. Compile a consuming app assembly that declares NO local fonts of its own, referencing MyFontKit
        var (appTrees, appDiags, appComp) = RunGenerator(
            additionalFiles: [("/app/Home.ravia", "<Text Class=\"font-[Inter]\">Hello</Text>")],
            fontManifest: null,
            packageId: "ConsumerApp",
            extraRefs: [libRef]);

        Assert.Empty(appDiags);
        string bootstrap = appTrees.Single(t => t.FilePath.EndsWith("RaviaFontBootstrap.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", bootstrap, StringComparison.Ordinal);
        Assert.Contains("Ravia.GeneratedFonts.MyFontKit.__RaviaFontAnchor", bootstrap, StringComparison.Ordinal);
        Assert.Contains("RegisterEmbedded(\"Inter\"", bootstrap, StringComparison.Ordinal);
        Assert.Contains("RegisterEmbedded(\"Playfair Display\"", bootstrap, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> compileErrors = appComp.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Theory]
    [InlineData("=assets/fonts/Inter.ttf", "RAV035")]
    [InlineData("Inter=assets/fonts/Inter.woff2", "RAV035")]
    [InlineData("MalformedEntryWithoutEquals", "RAV035")]
    [InlineData("Inter=assets/fonts/Inter.ttf|Inter=assets/fonts/Inter.ttf", "RAV035")]
    public void RaviaFont_InvalidManifest_EmitsRAV035(string manifest, string expectedId)
    {
        var (_, diags, _) = RunGenerator([], fontManifest: manifest, packageId: "BadFonts");
        Assert.Contains(diags, d => d.Id == expectedId);
    }

    [Fact]
    public void TypographyTokens_ContainerInheritance_RichText_ForeachKeyedLinks_AndSelectionArea_CompileCleanly()
    {
        const string markup = """
            <SelectionArea Class="flex-col gap-3 p-4 font-[Inter] tracking-wide italic" TestId="article">
                <Text Class="font-[Playfair_Display] font-extrabold not-italic text-2xl text-center text-scale-none text-fade">
                    Autumn in Kyoto
                </Text>
                <RichText Class="text-sm text-secondary" TestId="summary">
                    <Span>Published by </Span>
                    <Span Class="font-bold text-primary">Ada Lovelace</Span>
                    <Span> — </Span>
                    <Span Class="tabular-nums font-light text-primary">@($"{PhotoCount:D4}")</Span>
                    <Span> photos 📸 · </Span>
                    <Span Class="line-through text-muted">Draft</Span>
                    @foreach (string tag in Tags)
                    {
                        <Span Class="underline text-accent" OnClick="@(() => FilterTag(tag))">@($"#{tag}")</Span>
                        <Span> </Span>
                    }
                    <Span Class="underline text-accent" OnClick="@OpenHelp">Help</Span>
                </RichText>
                <Button Class="px-3 py-1 bg-surface rounded" Selectable="false" OnClick="@OpenHelp">
                    <Text Class="text-xs text-muted">Share</Text>
                </Button>
                <SelectionOptOut Class="p-2">
                    <Text Class="text-xs">Badge</Text>
                </SelectionOptOut>
            </SelectionArea>

            @code {
                public int PhotoCount { get; set; } = 7;
                public string[] Tags { get; set; } = ["kyoto", "autumn"];
                private void FilterTag(string tag) { _ = tag; }
                private void OpenHelp() { }
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/ArticleView.ravia", markup)]);
        Assert.Empty(diags);

        string generated = trees.Single(t => t.FilePath.Contains("ArticleView", StringComparison.Ordinal)).ToString();
        Assert.Contains("b.BeginSelectionArea(", generated, StringComparison.Ordinal);
        Assert.Contains("b.EndSelectionArea();", generated, StringComparison.Ordinal);
        Assert.Contains("b.BeginRichText(", generated, StringComparison.Ordinal);
        Assert.Contains("b.EndRichText();", generated, StringComparison.Ordinal);
        Assert.Contains("b.AddRichTextSpan(", generated, StringComparison.Ordinal);
        Assert.Contains("b.PushSelectionOptOut(", generated, StringComparison.Ordinal);
        Assert.Contains("b.BeginSelectionOptOut(", generated, StringComparison.Ordinal);
        Assert.Contains("RaviaFontRegistry.GetOrRegisterId(\"Inter\")", generated, StringComparison.Ordinal);
        Assert.Contains("RaviaFontRegistry.GetOrRegisterId(\"Playfair Display\")", generated, StringComparison.Ordinal);
        // Verify container typography inherited onto RichText (Inter)
        Assert.Contains("InvokeKeyedEvent", generated, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void LowercaseSpan_StillEmitsRAV001_WhileStandaloneSpanAndInvalidRichTextEmitRAV036()
    {
        var (_, htmlSpanDiags, _) = RunGenerator([("/app/BadHtml.ravia", "<Box><span>nope</span></Box>")]);
        Assert.Contains(htmlSpanDiags, static d => d.Id == "RAV001");

        var (_, standaloneSpanDiags, _) = RunGenerator([("/app/StandaloneSpan.ravia", "<Box><Span>nope</Span></Box>")]);
        Assert.Contains(standaloneSpanDiags, static d => d.Id == "RAV036");

        var (_, badChildDiags, _) = RunGenerator([("/app/BadChild.ravia", "<RichText><Box><Text>x</Text></Box></RichText>")]);
        Assert.Contains(badChildDiags, static d => d.Id == "RAV036");

        var (_, badSpanUtilityDiags, _) = RunGenerator([("/app/BadUtil.ravia", "<RichText><Span Class=\"p-4 bg-surface\">x</Span></RichText>")]);
        Assert.Contains(badSpanUtilityDiags, static d => d.Id == "RAV036");

        var (_, badSpanVariantDiags, _) = RunGenerator([("/app/BadVar.ravia", "<RichText><Span Class=\"hover:text-accent\">x</Span></RichText>")]);
        Assert.Contains(badSpanVariantDiags, static d => d.Id == "RAV036");

        var (_, badFontBracket, _) = RunGenerator([("/app/BadFont.ravia", "<Text Class=\"font-[]\">x</Text>")]);
        Assert.Contains(badFontBracket, static d => d.Id == "RAV012");

        var (_, badFontSpace, _) = RunGenerator([("/app/BadFont2.ravia", "<Text Class=\"font-[   ] font-[Bad|Name] tracking-[] tracking-[badpx] tracking-[badem]\">x</Text>")]);
        Assert.True(badFontSpace.Count(static d => d.Id == "RAV012") >= 4);

        var (_, badTrackingBracket, _) = RunGenerator([("/app/BadTrack.ravia", "<Text Class=\"tracking-[abc]\">x</Text>")]);
        Assert.Contains(badTrackingBracket, static d => d.Id == "RAV012");
    }

    [Fact]
    public void AllNineFontWeights_AndTrackingValues_ParseCleanly()
    {
        const string markup = """
            <Col Class="gap-1">
                <Text Class="font-thin tracking-tighter text-left">1</Text>
                <Text Class="font-extralight tracking-tight text-start">2</Text>
                <Text Class="font-light tracking-normal text-center">3</Text>
                <Text Class="font-normal tracking-wide text-right">4</Text>
                <Text Class="font-medium tracking-wider text-end">5</Text>
                <Text Class="font-semibold tracking-widest tabular-nums">6</Text>
                <Text Class="font-bold tracking-[0.5px] normal-nums">7</Text>
                <Text Class="font-extrabold tracking-[0.04em] underline no-underline">8</Text>
                <Text Class="font-black font-sans line-through no-line-through">9</Text>
            </Col>
            """;

        var (_, diags, updated) = RunGenerator([("/app/Weights.ravia", markup)]);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void RichTextAndSelectionArea_ConditionalResponsiveInteractiveTypography_AndEdgePaths_CompileCleanly()
    {
        const string markup = """
            <SelectionArea @key="1" AriaLabel="doc" TestId="area" Class="flex-col gap-2">
                <Text Class="italic md:underline hover:tracking-wider @(IsActive ? "md:line-through hover:italic" : "md:no-line-through hover:not-italic")" Selectable="@IsActive">Hello @Count</Text>
                <Text Selectable="true">Always selectable</Text>
                <RichText @key="2" AriaLabel="rich" TestId="rt" Selectable="@IsActive" Style="@DynamicStyle" Class="text-sm @(IsActive ? "font-[Inter] italic" : "font-sans not-italic")">
                    Plain lead
                    @if (IsActive)
                    {
                        <Span Class="font-bold italic underline line-through tabular-nums tracking-[0.6px] text-lg font-[Inter] text-accent" OnClick="OnSpanClick">Active @Count</Span>
                    }
                    else
                    {
                        <Span Class="not-italic no-underline no-line-through normal-nums font-sans text-muted" OnClick="() => OnTag(Label)">Inactive</Span>
                    }
                    @foreach (var item in Items)
                    {
                        <Span Class="underline text-accent" OnClick="() => OnTag(item)"> #@item</Span>
                    }
                    @for (int idx = 0; idx < 2; idx++)
                    {
                        <Span Class="tabular-nums"> [@idx]</Span>
                    }
                    @switch (Count)
                    {
                        case 7:
                            <Span Class="font-semibold"> lucky</Span>
                            break;
                        default:
                            <Span> other</Span>
                            break;
                    }
                </RichText>
                <SelectionOptOut @key="3" Class="p-2">
                    <Text>Excluded</Text>
                </SelectionOptOut>
            </SelectionArea>
            @code {
                public bool IsActive { get; set; } = true;
                public int Count { get; set; } = 7;
                public string Label { get; set; } = "beta";
                public string[] Items { get; set; } = ["a", "b"];
                public Ravia.Style DynamicStyle { get; set; } = Ravia.Style.Default;
                private void OnSpanClick() { }
                private void OnTag(string tag) { _ = tag; }
            }
            """;

        var (sources, diags, updated) = RunGenerator([("/app/RichFull.ravia", markup)]);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string gen = string.Join("\n", sources);
        Assert.Contains("BeginSelectionArea", gen, StringComparison.Ordinal);
        Assert.Contains("BeginSelectionOptOut", gen, StringComparison.Ordinal);
        Assert.Contains("BeginRichText", gen, StringComparison.Ordinal);
        Assert.Contains("PushSelectionOptOut", gen, StringComparison.Ordinal);
        Assert.Contains("IsBreakpointActive", gen, StringComparison.Ordinal);
    }

    [Fact]
    public void RichTextAndSelectionArea_InvalidAttributesAndSpanErrors_EmitStructuredDiagnostics()
    {
        var (_, richAttrDiags, _) = RunGenerator([("/app/BadRichAttr.ravia", "<RichText Bogus=\"1\">hi</RichText>")]);
        Assert.Contains(richAttrDiags, static d => d.Id == "RAV004");

        var (_, selAttrDiags, _) = RunGenerator([("/app/BadSelAttr.ravia", "<SelectionArea Bogus=\"1\"><Text>hi</Text></SelectionArea>")]);
        Assert.Contains(selAttrDiags, static d => d.Id == "RAV004");

        var (_, optAttrDiags, _) = RunGenerator([("/app/BadOptAttr.ravia", "<SelectionOptOut Bogus=\"1\"><Text>hi</Text></SelectionOptOut>")]);
        Assert.Contains(optAttrDiags, static d => d.Id == "RAV004");

        var (_, spanAttrDiags, _) = RunGenerator([("/app/BadSpanAttr.ravia", "<RichText><Span Bogus=\"1\">hi</Span></RichText>")]);
        Assert.Contains(spanAttrDiags, static d => d.Id == "RAV036");

        var (_, nestedSpanDiags, _) = RunGenerator([("/app/NestedSpan.ravia", "<RichText><Span><Span>deep</Span></Span></RichText>")]);
        Assert.Contains(nestedSpanDiags, static d => d.Id == "RAV036");
    }

    [Fact]
    public void RichText_WithOnClick_ConditionalSpanClasses_AndNonConditionalResponsiveNodeExt_CompilesCleanly()
    {
        const string markup = """
            <Col Class="gap-2">
                <Text Class="md:italic lg:underline xl:tracking-wider">Responsive ext</Text>
                <RichText OnClick="OnRichClick" Class="text-base">
                    <Span Class="@(IsBold ? "font-bold italic underline text-accent" : "font-normal not-italic no-underline text-muted")" OnClick="OnRichClick">StaticClick</Span>
                    <Span Class="font-semibold" OnClick="() => OnTag(Tag)">LiteralKeyed</Span>
                    <Span>@("Expr" + Count)</Span>
                </RichText>
            </Col>
            @code {
                public bool IsBold { get; set; } = true;
                public int Count { get; set; } = 3;
                public string Tag { get; set; } = "hello";
                private void OnRichClick() { }
                private void OnTag(string t) { _ = t; }
            }
            """;

        var (_, diags, updated) = RunGenerator([("/app/RichExtra.ravia", markup)]);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void FontManifest_MultipleFontsDuplicatesAndInvalidEntries_EmitCleanFontPackage()
    {
        const string validManifest = "Inter=assets/fonts/Inter-Variable.ttf|JetBrains_Mono=assets/fonts/JetBrainsMono.ttf";
        var (sources, diags, updated) = RunGenerator(
            [("/app/FontMulti.ravia", "<Text Class=\"font-[Inter] tracking-[0.5px]\">Hi</Text>")],
            fontManifest: validManifest);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string gen = string.Join("\n", sources);
        Assert.Contains("RaviaFontPackageAttribute", gen, StringComparison.Ordinal);
        Assert.Contains("assets/fonts/JetBrainsMono.ttf", gen, StringComparison.Ordinal);

        const string badManifest = "Inter=assets/fonts/a.ttf|Inter=assets/fonts/b.ttf|malformed-line|=missing-fam.ttf|EmptyRes=|BadExt=assets/fonts/foo.woff2";
        var (_, badDiags, _) = RunGenerator(
            [("/app/FontBad.ravia", "<Text>Hi</Text>")],
            fontManifest: badManifest);
        Assert.Contains(badDiags, static d => d.Id == "RAV035");

        // Incremental generator cache hit exercises FontManifestEntry/FontManifestDiagnostic/ParsedFontManifest/FontPackageEntry Equals & GetHashCode
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([]);
        var opts = new M5a1OptionsProvider("IncFontApp", "/app", validManifest, "IncFontApp");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("/app/Inc.ravia", "<Text Class=\"font-[Inter]\">Hi</Text>")],
            parseOptions: parseOpts,
            optionsProvider: opts);
        driver = driver.RunGenerators(comp);
        GeneratorDriver driver2 = driver.RunGenerators(comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// comment", parseOpts)));
        Assert.NotEmpty(driver2.GetRunResult().GeneratedTrees);

        var badOpts = new M5a1OptionsProvider("BadFontApp", "/app", badManifest, "BadFontApp");
        GeneratorDriver badDriver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("/app/IncBad.ravia", "<Text>Hi</Text>")],
            parseOptions: parseOpts,
            optionsProvider: badOpts);
        badDriver = badDriver.RunGenerators(comp);
        GeneratorDriver badDriver2 = badDriver.RunGenerators(comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// comment2", parseOpts)));
        Assert.Contains(badDriver2.GetRunResult().Diagnostics, static d => d.Id == "RAV035");
    }

    [Fact]
    public void RichTextSpan_PreservesBoundaryWhitespace_AndContainerNodeExtInheritsOntoBareText()
    {
        const string markup = """
            <Col Class="gap-2">
                <RichText Class="text-sm">
                    <Span>Published by </Span>
                    <Span Class="font-bold">Ada</Span>
                    <Span> — </Span>
                    <Span> </Span>
                    <Span>End</Span>
                </RichText>
                <Button Class="font-[Inter] italic">Save</Button>
            </Col>
            """;

        var (sources, diags, updated) = RunGenerator([("/app/SpanWhitespaceAndBareExt.ravia", markup)]);
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string gen = string.Join("\n", sources);
        Assert.Contains("\"Published by \"u8", gen, StringComparison.Ordinal);
        Assert.Contains("\"Ada\"u8", gen, StringComparison.Ordinal);
        Assert.Contains("\" — \"u8", gen, StringComparison.Ordinal);
        Assert.Contains("\" \"u8", gen, StringComparison.Ordinal);
        Assert.Contains("\"End\"u8", gen, StringComparison.Ordinal);
        Assert.Contains("_BareExt", gen, StringComparison.Ordinal);
        Assert.Contains("RaviaFontRegistry.GetOrRegisterId(\"Inter\")", gen, StringComparison.Ordinal);
    }
}
