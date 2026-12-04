using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4d2PreviewAndAttributeTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static (ImmutableArray<SyntaxTree> GeneratedTrees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation UpdatedCompilation) RunGenerator(
        (string Path, string Content)[] razorFiles,
        string? extraCSharp = null,
        string[]? preprocessorSymbols = null)
    {
        CSharpParseOptions parseOpts = preprocessorSymbols is null
            ? CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)
            : CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithPreprocessorSymbols(preprocessorSymbols);

        SyntaxTree[] syntaxTrees = extraCSharp is null
            ? []
            : [CSharpSyntaxTree.ParseText(extraCSharp, options: parseOpts, path: "/app/Views/Extra.cs")];

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("App.Views", "/app");
        AdditionalText[] additional = new AdditionalText[razorFiles.Length];
        for (int i = 0; i < razorFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(razorFiles[i].Path, razorFiles[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> genDiags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return (result.GeneratedTrees, genDiags, (CSharpCompilation)updated);
    }

    [Fact]
    public void PreviewDiscovery_EmitsProviderAndRegistry_ForRazorAttributeCodeBehindAndStaticMethods()
    {
        const string razorA = """
            @namespace App.Views
            @attribute [RaviaPreview(Name = "NotesCard", Group = "Cards", Viewports = new[] { "phone", "desktop" }, Themes = new[] { "light", "dark" })]
            <Box Class="p-4 bg-surface">
                <Text>Notes</Text>
            </Box>
            @code {
                [RaviaPreview(Name = "NotesEmpty", Viewports = ["phone"], Themes = ["dark"])]
                public static RaviaComponent CreateEmpty() => new NotesCard();
            }
            """;

        const string razorB = """
            @namespace App.Views
            <Box Class="p-2"><Text>CodeBehindPreview</Text></Box>
            """;

        const string extraCs = """
            using Ravia;
            namespace App.Views;

            [RaviaPreview("CodeBehindCard", Group = "Screens", Viewports = ["tablet"])]
            public partial class CodeBehindPage
            {
            }

            public static class StandalonePreviews
            {
                [RaviaPreview(Name = "StandaloneFactory", Group = "Forms")]
                public static RaviaComponent Build() => new NotesCard();
            }
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/Views/NotesCard.ravia", razorA), ("/app/Views/CodeBehindPage.ravia", razorB)],
            extraCs,
            preprocessorSymbols: ["DEBUG"]);

        Assert.Empty(diags);

        SyntaxTree? registryTree = trees.FirstOrDefault(static t => t.FilePath.EndsWith("RaviaPreviewRegistry.g.cs", StringComparison.Ordinal));
        Assert.NotNull(registryTree);
        string src = registryTree!.GetText().ToString();

        Assert.Contains("#if DEBUG || RAVIA_PREVIEW", src, StringComparison.Ordinal);
        Assert.Contains("[assembly: global::Ravia.RaviaPreviewProviderAttribute(typeof(global::Ravia.Previews.Generated.__RaviaPreviewProvider))]", src, StringComparison.Ordinal);
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", src, StringComparison.Ordinal);
        Assert.Contains("name: \"NotesCard\"", src, StringComparison.Ordinal);
        Assert.Contains("static () => new global::App.Views.NotesCard()", src, StringComparison.Ordinal);
        Assert.Contains("name: \"NotesEmpty\"", src, StringComparison.Ordinal);
        Assert.Contains("static () => global::App.Views.NotesCard.CreateEmpty()", src, StringComparison.Ordinal);
        Assert.Contains("name: \"CodeBehindCard\"", src, StringComparison.Ordinal);
        Assert.Contains("static () => new global::App.Views.CodeBehindPage()", src, StringComparison.Ordinal);
        Assert.Contains("name: \"StandaloneFactory\"", src, StringComparison.Ordinal);
        Assert.Contains("static () => global::App.Views.StandalonePreviews.Build()", src, StringComparison.Ordinal);

        // Generated code must compile cleanly with 0 errors under DEBUG.
        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void PreviewDiscovery_SkipsEmittingRegistry_WhenNoPreviewsExist()
    {
        const string razor = """
            @namespace App.Views
            <Box Class="p-2"><Text>Hello</Text></Box>
            """;

        var (trees, diags, _) = RunGenerator([("/app/Views/Plain.ravia", razor)]);
        Assert.Empty(diags);
        Assert.DoesNotContain(trees, static t => t.FilePath.EndsWith("RaviaPreviewRegistry.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void PreviewDiscovery_ReportsRav030_ForInvalidTargetsSignaturesAccessibilityAndDuplicates()
    {
        const string extraCs = """
            using Ravia;
            namespace App.Views;

            [RaviaPreview]
            public sealed class NotAComponent { }

            [RaviaPreview]
            public abstract class AbstractComp : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            [RaviaPreview]
            public sealed class GenericComp<T> : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            [RaviaPreview]
            public sealed class MissingDefaultCtorComp : RaviaComponent
            {
                public MissingDefaultCtorComp(int id) { _ = id; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public sealed class BadMethods : RaviaComponent
            {
                [RaviaPreview]
                public RaviaComponent InstanceMethod() => this;

                [RaviaPreview]
                public static RaviaComponent ParamMethod(int x) => new BadMethods();

                [RaviaPreview]
                public static string WrongReturn() => "nope";

                [RaviaPreview]
                private static RaviaComponent PrivateMethod() => new BadMethods();

                [RaviaPreview("DupName")]
                public static RaviaComponent FirstDup() => new BadMethods();

                [RaviaPreview("DupName")]
                public static RaviaComponent SecondDup() => new BadMethods();

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        var (_, diags, _) = RunGenerator([], extraCs);
        Diagnostic[] rav030 = diags.Where(static d => d.Id == "RAV030").ToArray();
        Assert.Equal(9, rav030.Length);
    }

    [Fact]
    public void RazorAttributeDirective_ValidatesSyntaxAndJsInterop()
    {
        const string badSyntax = """
            @namespace App.Views
            @attribute NotBracketed
            <Text>Hi</Text>
            """;

        const string emptyList = """
            @namespace App.Views
            @attribute []
            <Text>Hi</Text>
            """;

        const string jsForbidden = """
            @namespace App.Views
            @attribute [MyAttr(typeof(IJSRuntime))]
            <Text>Hi</Text>
            """;

        var (_, diags1, _) = RunGenerator([("/app/Views/Bad1.ravia", badSyntax)]);
        Assert.Contains(diags1, static d => d.Id == "RAV003");

        var (_, diags2, _) = RunGenerator([("/app/Views/Bad2.ravia", emptyList)]);
        Assert.Contains(diags2, static d => d.Id == "RAV003");

        var (_, diags3, _) = RunGenerator([("/app/Views/Bad3.ravia", jsForbidden)]);
        Assert.Contains(diags3, static d => d.Id == "RAV002");
    }

    [Fact]
    public void PreviewDiscovery_ReportsRav030_ForCodeBehindMissingDefaultCtorAndCodeBlockPrivateMethod()
    {
        const string razor = """
            @namespace App.Views
            @attribute [RaviaPreview("NeedsArg")]
            <Text>Needs arg</Text>
            @code {
                [RaviaPreview("HiddenFactory")]
                private static RaviaComponent Make() => null!;
            }
            """;

        const string extraCs = """
            namespace App.Views;
            public partial class NeedsArgPage
            {
                public NeedsArgPage(string required) { _ = required; }
            }
            """;

        var (_, diags, _) = RunGenerator([("/app/Views/NeedsArgPage.ravia", razor)], extraCs);
        Assert.Equal(2, diags.Count(static d => d.Id == "RAV030"));
    }

    [Fact]
    public void PreviewDiscovery_ValidatesSyntaxArgumentsCodeBlockSignaturesAndIncrementalEquality()
    {
        const string badRazor = """
            @namespace App.Views
            @attribute [RaviaPreview(name: "ValidNamed", Viewports = null, Themes = null)]
            @attribute [RaviaPreview(Name = nameof(BadArgsPage))]
            @attribute [RaviaPreview(Group = nameof(BadArgsPage))]
            @attribute [RaviaPreview(Viewports = GetVps())]
            @attribute [RaviaPreview(Themes = GetThemes())]
            @attribute [RaviaPreview(name: nameof(BadArgsPage))]
            @attribute [RaviaPreview(nameof(BadArgsPage))]
            <Text>Bad args</Text>
            @code {
                public BadArgsPage(int required) { _ = required; }
                [RaviaPreview("Inst")] public RaviaComponent NotStatic() => this;
                [RaviaPreview("Gen")] public static RaviaComponent Generic<T>() => null!;
                [RaviaPreview("Params")] public static RaviaComponent HasParam(int x) => null!;
                [RaviaPreview("BadRet")] public static void ReturnsVoid() { }
            }
            """;

        var (_, diags, _) = RunGenerator([("/app/Views/BadArgsPage.ravia", badRazor)]);
        int rav030Count = diags.Count(static d => d.Id == "RAV030");
        Assert.True(rav030Count >= 10, $"Expected >= 10 RAV030 diagnostics, got {rav030Count}");

        // Verify incremental pipeline cache hit by running the same driver twice with a comment-only edit.
        const string okRazor = """
            @namespace App.Views
            @attribute [RaviaPreview("CachedCard", Group = "Cache", Viewports = ["phone"], Themes = ["dark"])]
            <Box Class="p-2"><Text>Cached</Text></Box>
            """;
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithPreprocessorSymbols("DEBUG");
        CSharpCompilation comp1 = RazorParserTests.CreateBaseCompilation([]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("/app/Views/CachedCard.ravia", okRazor)],
            parseOptions: parseOpts,
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider("App.Views", "/app"));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out _, out ImmutableArray<Diagnostic> d1);
        Assert.Empty(d1);

        // Second run with an unrelated C# comment exercises incremental model equality & GetHashCode paths.
        CSharpCompilation comp2 = comp1.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// comment\n", parseOpts));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out _, out ImmutableArray<Diagnostic> d2);
        Assert.Empty(d2);
        Assert.Contains(driver.GetRunResult().GeneratedTrees, static t => t.FilePath.EndsWith("RaviaPreviewRegistry.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void PreviewDiscovery_ReportsRav030_ForDuplicateAttributesOnSameSymbolAndHandlesCrossPartialConstructors()
    {
        const string dupRazor = """
            @namespace App.Views
            @attribute [RaviaPreview]
            @attribute [RaviaPreview]
            <Box Class="p-2"><Text>Dup</Text></Box>
            """;

        const string dupCs = """
            using Ravia;
            namespace App.Views;

            [RaviaPreview("SameName")]
            [RaviaPreview("SameName")]
            public sealed class DupCSharpCard : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        var (_, dupDiags, _) = RunGenerator([("/app/Views/DupRazor.ravia", dupRazor)], dupCs);
        Diagnostic[] dupRav030 = dupDiags.Where(static d => d.Id == "RAV030").ToArray();
        Assert.Equal(2, dupRav030.Length);
        Assert.All(dupRav030, static d => Assert.Contains("Duplicate preview name", d.GetMessage(), StringComparison.Ordinal));

        // Cross-partial constructors:
        // 1) .ravia.cs has paramless ctor + @code has parameterized ctor -> VALID (0 RAV030).
        // 2) .ravia.cs has parameterized ctor + @code has paramless ctor -> VALID (0 RAV030).
        // 3) .ravia.cs has parameterized ctor + @code has parameterized ctor -> INVALID (RAV030).
        const string cbParamlessRazor = """
            @namespace App.Views
            @attribute [RaviaPreview("CbParamless")]
            <Text>A</Text>
            @code {
                public CbParamlessPage(int x) { _ = x; }
            }
            """;
        const string codeParamlessRazor = """
            @namespace App.Views
            @attribute [RaviaPreview("CodeParamless")]
            <Text>B</Text>
            @code {
                public CodeParamlessPage() { }
            }
            """;
        const string bothParamRazor = """
            @namespace App.Views
            @attribute [RaviaPreview("BothParam")]
            <Text>C</Text>
            @code {
                public BothParamPage(string y) { _ = y; }
            }
            """;
        const string crossPartialCs = """
            using Ravia;
            namespace App.Views;

            public partial class CbParamlessPage
            {
                public CbParamlessPage() { }
            }

            public partial class CodeParamlessPage
            {
                public CodeParamlessPage(int x) { _ = x; }
            }

            public partial class BothParamPage
            {
                public BothParamPage(int x) { _ = x; }
            }
            """;

        var (_, crossDiags, _) = RunGenerator(
            [
                ("/app/Views/CbParamlessPage.ravia", cbParamlessRazor),
                ("/app/Views/CodeParamlessPage.ravia", codeParamlessRazor),
                ("/app/Views/BothParamPage.ravia", bothParamRazor),
            ],
            crossPartialCs);
        Diagnostic[] crossRav030 = crossDiags.Where(static d => d.Id == "RAV030").ToArray();
        Assert.Single(crossRav030);
        Assert.Contains("BothParamPage", crossRav030[0].GetMessage(), StringComparison.Ordinal);
    }
}
