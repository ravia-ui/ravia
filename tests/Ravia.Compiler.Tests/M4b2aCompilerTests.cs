using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4b2aCompilerTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunM4b2a(
        (string FileName, string Content)[] files,
        string? extraCs = null)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestM4b2a", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        Diagnostic[] errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(errors);

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        ms.Position = 0;
        return Assembly.Load(ms.ToArray());
    }

    [Fact]
    public void ScrollView_RefreshAndPaging_Attributes_Emit_And_Compile()
    {
        const string markup = """
            @namespace TestM4b2a
            @using Ravia

            <ScrollView Class="flex-1"
                        IsRefreshing="@_loading"
                        PullToRefreshThreshold="72"
                        EndReachedThreshold="150"
                        OnRefresh="HandleRefresh"
                        OnEndReached="HandleEnd">
                <Text>Row</Text>
            </ScrollView>

            @code {
                private bool _loading;
                private void HandleRefresh() { }
                private void HandleEnd() { }
            }
            """;

        var (result, output) = RunM4b2a([("FeedView.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single(t => t.FilePath.Contains("FeedView", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("b.OpenScrollView(", generated, StringComparison.Ordinal);
        Assert.Contains("72f", generated, StringComparison.Ordinal);
        Assert.Contains("150f", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.ScrollRefresh", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.ScrollEndReached", generated, StringComparison.Ordinal);

        _ = EmitAssembly(output);
    }

    [Fact]
    public void TypedRaviaCallback_NamedMethod_LowersToStaticThunk_AndRejectsLambda()
    {
        const string childMarkup = """
            @namespace TestM4b2a
            @using Ravia

            <Box />
            @code {
                [Parameter] public RaviaCallback<string> OnSelect { get; set; }
            }
            """;

        const string parentOk = """
            @namespace TestM4b2a
            @using Ravia

            <ActionMenu OnSelect="HandleAction" />
            @code {
                public string? LastSelected;
                private void HandleAction(string id) { LastSelected = id; }
            }
            """;

        var (okResult, okOutput) = RunM4b2a([("ActionMenu.ravia", childMarkup), ("HostOk.ravia", parentOk)]);
        Assert.Empty(okResult.Diagnostics);

        string okCode = okResult.GeneratedTrees.Single(t => t.FilePath.Contains("HostOk", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("private static void __TypedCallback_", okCode, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.RaviaCallback<string>(this, __TypedCallback_", okCode, StringComparison.Ordinal);
        _ = EmitAssembly(okOutput);

        const string parentBadLambda = """
            @namespace TestM4b2a
            @using Ravia

            <ActionMenu OnSelect="(id) => HandleAction(id)" />
            @code {
                private void HandleAction(string id) { }
            }
            """;

        var (badResult, _) = RunM4b2a([("ActionMenu.ravia", childMarkup), ("HostBad.ravia", parentBadLambda)]);
        Assert.Contains(badResult.Diagnostics, d => string.Equals(d.Id, "RAV020", StringComparison.Ordinal));
    }

    [Fact]
    public void Popover_ViewportBottom_Placement_Emits_And_Compiles()
    {
        const string markup = """
            @namespace TestM4b2a
            @using Ravia

            <Box>
                <Popover Open="true" Placement="ViewportBottom">
                    <Text>Docked</Text>
                </Popover>
            </Box>
            """;

        var (result, output) = RunM4b2a([("SheetDoc.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single(t => t.FilePath.Contains("SheetDoc", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("global::Ravia.OverlayPlacement.ViewportBottom", generated, StringComparison.Ordinal);
        _ = EmitAssembly(output);
    }
}
