using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M5b2FlipCompilerTests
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

    private sealed class M5b2OptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M5b2OptionsProvider(string rootNamespace, string projectDir)
        {
            _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.ProjectDir"] = projectDir,
            });
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string[]? csharpSources = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] syntaxTrees = csharpSources is null
            ? []
            : csharpSources.Select(s => CSharpSyntaxTree.ParseText(s, parseOpts)).ToArray();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);

        var additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: new M5b2OptionsProvider("M5b2Demo", "/proj"));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diags);
        return (driver.GetRunResult().GeneratedTrees, diags, (CSharpCompilation)updated);
    }

    [Fact]
    public void Compiler_TransitionLayout_LoweringTiming_SpringVsTimed_AndConditionalReset()
    {
        const string markup = """
            <Col Class="gap-2">
                @foreach (int id in _ids)
                {
                    <Box @key="id" Class="transition-layout p-2 bg-surface">
                        <Text>@id</Text>
                    </Box>
                }
                <Box Class="transition-layout duration-200 ease-out p-2" />
                <Box Class="transition-layout transition-colors duration-150 ease-spring p-2" />
                <Box Class="transition-layout transition-none p-2" />
                <Box Class="@(_animate ? "transition-layout duration-300 ease-in-out" : "transition-none") p-2" />
                <Box Class="transition-all p-2" />
            </Col>

            @code {
                private readonly int[] _ids = [1, 2, 3];
                private bool _animate = true;
            }
            """;

        (ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> diags, CSharpCompilation updated) = RunGenerator(
            [("/proj/FlipPage.ravia", markup)]);

        Assert.Empty(diags);
        Assert.DoesNotContain(updated.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        string generated = trees.Single().GetText().ToString();
        // Default spring FLIP (true)
        Assert.Contains("new global::Ravia.FlipLayoutSpec(0.15f, global::Ravia.EasingCurve.EaseInOut, true)", generated, StringComparison.Ordinal);
        // Explicit duration + ease-out -> timed FLIP (false)
        Assert.Contains("new global::Ravia.FlipLayoutSpec(0.2f, global::Ravia.EasingCurve.EaseOut, false)", generated, StringComparison.Ordinal);
        // Explicit ease-spring with duration-150 -> spring FLIP (true) while transition-colors uses ApplyTransition
        Assert.Contains("new global::Ravia.FlipLayoutSpec(0.15f, global::Ravia.EasingCurve.EaseInOut, true)", generated, StringComparison.Ordinal);
        Assert.Contains("b.ApplyTransition(", generated, StringComparison.Ordinal);
        Assert.Contains("b.RegisterFlipLayoutTarget(selfId,", generated, StringComparison.Ordinal);
        // transition-layout alone must NOT pass TransitionProperty.Layout to ApplyTransition
        Assert.DoesNotContain("TransitionProperty.Layout", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_TransitionLayout_VariantEmitsRav012_CustomComponentEmitsRav029()
    {
        const string variantMarkup = """
            <Box Class="hover:transition-layout p-2" />
            """;

        (_, ImmutableArray<Diagnostic> variantDiags, _) = RunGenerator(
            [("/proj/VariantFail.ravia", variantMarkup)]);
        Assert.Contains(variantDiags, static d => d.Id == "RAV012");

        const string customCompCode = """
            using Ravia;
            namespace M5b2Demo;
            public sealed class MyCard : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                public override void DispatchEvent(int slotId, in UiEvent e) { }
            }
            """;

        const string customCompMarkup = """
            <MyCard Class="transition-layout p-2" />
            """;

        (_, ImmutableArray<Diagnostic> compDiags, _) = RunGenerator(
            [("/proj/CustomFail.ravia", customCompMarkup)],
            csharpSources: [customCompCode]);
        Assert.Contains(compDiags, static d => d.Id == "RAV029");
    }

    [Fact]
    public void Compiler_TransitionLayout_Rav037WarningInUnkeyedLoop_SuppressedByExplicitOrAncestorKey()
    {
        const string unkeyedLoopMarkup = """
            <Col>
                @foreach (int id in _ids)
                {
                    <Box Class="transition-layout p-2"><Text>@id</Text></Box>
                }
            </Col>
            @code { private readonly int[] _ids = [1, 2]; }
            """;

        (_, ImmutableArray<Diagnostic> unkeyedDiags, CSharpCompilation updated1) = RunGenerator(
            [("/proj/UnkeyedLoop.ravia", unkeyedLoopMarkup)]);
        Diagnostic rav037 = Assert.Single(unkeyedDiags, static d => d.Id == "RAV037");
        Assert.Equal(DiagnosticSeverity.Warning, rav037.Severity);
        Assert.DoesNotContain(updated1.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        const string keyedAncestorMarkup = """
            <Col>
                @foreach (int id in _ids)
                {
                    <Box @key="id" Class="p-1">
                        <Row Class="transition-layout p-2"><Text>@id</Text></Row>
                    </Box>
                }
            </Col>
            @code { private readonly int[] _ids = [1, 2]; }
            """;

        (_, ImmutableArray<Diagnostic> keyedAncestorDiags, CSharpCompilation updated2) = RunGenerator(
            [("/proj/KeyedAncestor.ravia", keyedAncestorMarkup)]);
        Assert.DoesNotContain(keyedAncestorDiags, static d => d.Id == "RAV037");
        Assert.DoesNotContain(updated2.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Compiler_TransitionLayout_Rav037DetectsUnkeyedOuterLoopInNestedLoops_AndClearsWhenAllLoopScopesKeyed()
    {
        const string unkeyedOuterKeyedInnerMarkup = """
            <Col>
                @foreach (int groupId in _groups)
                {
                    <Col>
                        @foreach (int itemId in _items)
                        {
                            <Box @key="itemId" Class="transition-layout p-2"><Text>@groupId:@itemId</Text></Box>
                        }
                    </Col>
                }
            </Col>
            @code {
                private readonly int[] _groups = [1, 2];
                private readonly int[] _items = [10, 20];
            }
            """;

        (_, ImmutableArray<Diagnostic> outerUnkeyedDiags1, CSharpCompilation updated1) = RunGenerator(
            [("/proj/OuterUnkeyedInnerKeyed.ravia", unkeyedOuterKeyedInnerMarkup)]);
        Diagnostic rav037A = Assert.Single(outerUnkeyedDiags1, static d => d.Id == "RAV037");
        Assert.Equal(DiagnosticSeverity.Warning, rav037A.Severity);
        Assert.DoesNotContain(updated1.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        const string unkeyedOuterKeyedWrapperMarkup = """
            <Col>
                @foreach (int groupId in _groups)
                {
                    @foreach (int itemId in _items)
                    {
                        <Box @key="itemId" Class="p-1">
                            <Row Class="transition-layout p-2"><Text>@groupId:@itemId</Text></Row>
                        </Box>
                    }
                }
            </Col>
            @code {
                private readonly int[] _groups = [1, 2];
                private readonly int[] _items = [10, 20];
            }
            """;

        (_, ImmutableArray<Diagnostic> outerUnkeyedDiags2, CSharpCompilation updated2) = RunGenerator(
            [("/proj/OuterUnkeyedInnerWrapperKeyed.ravia", unkeyedOuterKeyedWrapperMarkup)]);
        Diagnostic rav037B = Assert.Single(outerUnkeyedDiags2, static d => d.Id == "RAV037");
        Assert.Equal(DiagnosticSeverity.Warning, rav037B.Severity);
        Assert.DoesNotContain(updated2.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        const string bothLoopsKeyedMarkup = """
            <Col>
                @foreach (int groupId in _groups)
                {
                    <Col @key="groupId">
                        @foreach (int itemId in _items)
                        {
                            <Box @key="itemId" Class="transition-layout p-2">
                                <Row Class="transition-layout p-1"><Text>@groupId:@itemId</Text></Row>
                            </Box>
                        }
                    </Col>
                }
            </Col>
            @code {
                private readonly int[] _groups = [1, 2];
                private readonly int[] _items = [10, 20];
            }
            """;

        (_, ImmutableArray<Diagnostic> bothKeyedDiags, CSharpCompilation updated3) = RunGenerator(
            [("/proj/BothLoopsKeyed.ravia", bothLoopsKeyedMarkup)]);
        Assert.DoesNotContain(bothKeyedDiags, static d => d.Id == "RAV037");
        Assert.DoesNotContain(updated3.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }
}
