using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class SafeAreaCompilerTests
{
    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }

        public override string Path { get; }

        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static (string? Generated, ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompileDiagnostics)
        RunGeneratorAndCompile(string razorSource)
    {
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Runtime.dll")),
            MetadataReference.CreateFromFile(typeof(Ravia.FrameBuilder).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.Bridge.IRaviaBridge).Assembly.Location),
        };

        var compilation = CSharpCompilation.Create(
            "Ravia.SafeAreaGenTest",
            syntaxTrees: Array.Empty<SyntaxTree>(),
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: [new InMemoryAdditionalText("/app/Views/MobileView.razor", razorSource)]);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> genDiags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string? generated = result.GeneratedTrees.Length > 0 ? result.GeneratedTrees[0].GetText().ToString() : null;
        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        return (generated, genDiags, compileErrors);
    }

    [Fact]
    public void SafeAreaTokens_EmitAdditiveStaticMethods_AndCompileCleanly()
    {
        const string razor = """
            @namespace App.Views
            <Col Class="w-full h-full p-4 pt-safe pl-safe pr-safe pb-keyboard gap-2">
                <Row Class="px-safe py-safe">
                    <Text Class="text-sm text-primary">Header</Text>
                </Row>
                <Box Class="p-safe pb-keyboard" />
                <Box Class="pb-keyboard p-safe" />
                <Box Class="pb-4 pb-safe" />
                <Box Class="@(_compact ? "p-safe" : "p-4")" />
            </Col>
            @code {
                private bool _compact = true;
            }
            """;

        (string? code, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compileErrors) =
            RunGeneratorAndCompile(razor);

        Assert.Empty(genDiags);
        Assert.NotNull(code);
        Assert.Empty(compileErrors);

        // Hot Reload invariant: static methods taking `in SafeAreaInsets`, never static readonly fields.
        Assert.DoesNotContain("static readonly", code, StringComparison.Ordinal);
        Assert.Contains("(in global::Ravia.SafeAreaInsets safe)", code, StringComparison.Ordinal);
        Assert.Contains("(in b.SafeAreaInsets)", code, StringComparison.Ordinal);

        // Additive fixed + safe math: `p-4 pt-safe pl-safe pr-safe pb-keyboard`
        Assert.Contains("new global::Ravia.Edges(16f + safe.Top, 16f + safe.Right, 16f + safe.EffectiveBottom, 16f + safe.Left)", code, StringComparison.Ordinal);

        // `p-safe pb-keyboard` and `pb-keyboard p-safe` must use EffectiveBottom once (never double-count Bottom).
        Assert.Contains("new global::Ravia.Edges(safe.Top, safe.Right, safe.EffectiveBottom, safe.Left)", code, StringComparison.Ordinal);

        // `pb-4 pb-safe` uses chrome Bottom inset, NOT KeyboardBottom.
        Assert.Contains("new global::Ravia.Edges(0f, 0f, 16f + safe.Bottom, 0f)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SafeAreaTokens_OnStateVariants_AreRejectedWithRAV012()
    {
        const string razor = """
            @namespace App.Views
            <Col Class="hover:pt-safe focus:pb-keyboard active:p-safe" />
            """;

        (_, ImmutableArray<Diagnostic> diags, _) = RunGeneratorAndCompile(razor);
        Assert.Equal(3, diags.Length);
        Assert.All(diags, static d => Assert.Equal("RAV012", d.Id));
    }

    [Fact]
    public void SafeAreaToken_Typo_EmitsRAV010WithSuggestion()
    {
        const string razor = """
            @namespace App.Views
            <Col Class="pt-saf pb-keybord" />
            """;

        (_, ImmutableArray<Diagnostic> diags, _) = RunGeneratorAndCompile(razor);
        Assert.Equal(2, diags.Length);
        Assert.All(diags, static d => Assert.Equal("RAV010", d.Id));
        Assert.Contains("pt-safe", diags[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("pb-keyboard", diags[1].GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void ScrollView_ScrollToEndKey_EmitsAndCompilesCleanly()
    {
        const string razor = """
            @namespace App.Views
            <ScrollView ScrollToEndKey="@_scrollVersion" Class="flex-1">
                <Text>Hello</Text>
            </ScrollView>
            @code {
                private int _scrollVersion = 1;
            }
            """;

        (string? code, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compileErrors) = RunGeneratorAndCompile(razor);
        Assert.Empty(genDiags);
        Assert.NotNull(code);
        Assert.Empty(compileErrors);
        Assert.Contains("b.OpenScrollView(", code, StringComparison.Ordinal);
        Assert.Contains("_scrollVersion", code, StringComparison.Ordinal);
    }
}
