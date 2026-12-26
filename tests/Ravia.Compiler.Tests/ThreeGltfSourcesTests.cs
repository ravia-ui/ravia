using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>A <c>&lt;Gltf Src&gt;</c> gets the project's resolver, and a literal source is checked (plan m10c F3a-4, D15 and D16).</summary>
public sealed class ThreeGltfSourcesTests
{
    private const string Canvas = """
        using Ravia;
        namespace Ravia.Three
        {
            public delegate System.IO.Stream? ModelAssetOpen(string packageId, string path);
        }
        namespace Ravia.Three.Components
        {
            public abstract class Object3DElement : RaviaComponent
            {
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            public sealed class ThreeCanvas : RaviaComponent
            {
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            public sealed class Mesh : Object3DElement { }
        }
        """;

    private const string Addons = """
        using Ravia;
        namespace Ravia.Three.Addons.Loaders
        {
            public sealed class GLTFLoader { }
        }
        namespace Ravia.Three.Addons.Components
        {
            public sealed class Text : Ravia.Three.Components.Object3DElement
            {
                [Parameter] public string? Value { get; set; }
            }
            public sealed class Gltf : Ravia.Three.Components.Object3DElement
            {
                [Parameter] public string? Src { get; set; }
                [Parameter] public Ravia.Three.Addons.Loaders.GLTFLoader? Loader { get; set; }
                [Parameter] public Ravia.Three.ModelAssetOpen? Assets { get; set; }
                [Parameter] public RenderFragment Fallback { get; set; }
            }
        }
        """;

    private const string Usings = """
        @using Ravia
        @using Ravia.Three.Components
        @using Ravia.Three.Addons.Components

        """;

    private const string Manifest = "models/pump.glb|models/big pump.glb|models/ü.glb|models/pump#2.glb";
    private const string Resolver = "global::Ravia.GeneratedAssets.ModelAssets.Open";

    [Theory]
    [InlineData("asset://Demo/models/pump.glb", "asset://Demo/models/pump.glb")]
    [InlineData("asset://demo/models/pump.glb", "asset://Demo/models/pump.glb")]
    [InlineData("models/pump.glb", "asset://Demo/models/pump.glb")]
    [InlineData("./models/pump.glb", "asset://Demo/models/pump.glb")]
    [InlineData("asset://models/pump.glb", "asset://Demo/models/pump.glb")]
    [InlineData("models/big pump.glb", "asset://Demo/models/big%20pump.glb")]
    [InlineData("asset://Demo/models/big%20pump.glb", "asset://Demo/models/big%20pump.glb")]
    [InlineData("models/ü.glb", "asset://Demo/models/%C3%BC.glb")]
    [InlineData("https://example.com/pump.glb", "https://example.com/pump.glb")]
    [InlineData("file:///pump.glb", "file:///pump.glb")]
    public void ALiteralBecomesTheFormTheRuntimeReads(string written, string generated)
    {
        (string source, Diagnostic[] errors) = Generate(Scene($"""<Gltf Src="{written}" />"""));
        Assert.Empty(errors);
        Assert.Contains($"\"{generated}\"", source, StringComparison.Ordinal);
        Assert.Contains(Resolver, source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<Gltf Src="@_src" />""")]
    [InlineData("""<Ravia.Three.Addons.Components.Gltf Src="@_src" />""")]
    [InlineData("""<Mesh>@if (_src.Length > 0) { <Gltf Src="@_src"><Fallback><Mesh /></Fallback></Gltf> }</Mesh>""")]
    [InlineData("""<Gltf Src="" />""")]
    public void AnExpressionGetsTheResolverAndIsNotChecked(string element)
    {
        (string source, Diagnostic[] errors) = Generate(Scene(element));
        Assert.Empty(errors);
        Assert.Contains(Resolver, source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""Src="models/pmp.glb" """, "models/pmp.glb", "models/pump.glb")]
    [InlineData("""Src="asset://Demo/models/pmp.glb" """, "Demo/models/pmp.glb", "Demo/models/pump.glb")]
    [InlineData("""Src="asset://Other/models/pump.glb" """, "Other/models/pump.glb", "")]
    public void AMissingAssetIsReportedAtTheSource(string attribute, string path, string suggestion)
    {
        string markup = Scene($"<Gltf {attribute}/>");
        (string source, Diagnostic[] errors) = Generate(markup);
        Assert.Empty(source);
        Diagnostic only = Assert.Single(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal));
        Assert.Equal("RAV021", only.Id);
        string message = only.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"'{path}'", message, StringComparison.Ordinal);
        Assert.Contains(suggestion, message, StringComparison.Ordinal);
        Assert.Equal(markup.IndexOf("Src=", StringComparison.Ordinal), only.Location.SourceSpan.Start);
    }

    [Fact]
    public void AProjectWithoutTheResolverIsToldHowToGetIt()
    {
        string markup = Scene("""<Gltf Src="models/none.glb" />""");
        (_, Diagnostic[] errors) = Generate(markup, resolver: false);
        Diagnostic only = Assert.Single(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal));
        Assert.Equal("RAV004", only.Id);
        Assert.Contains("<RaviaModelResolver>true</RaviaModelResolver>", only.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal(markup.IndexOf("Src=", StringComparison.Ordinal), only.Location.SourceSpan.Start);
    }

    [Theory]
    [InlineData("""<Gltf Src="asset://Unknown/a.glb" Loader="@_loader" />""", true)]
    [InlineData("""<Gltf Src="asset://Unknown/a.glb" Assets="@Open" />""", true)]
    [InlineData("""<Gltf Src="asset://Unknown/a.glb" Loader="@_loader" />""", false)]
    [InlineData("""<Gltf Src="asset://Unknown/a.glb" Assets="@Open" />""", false)]
    [InlineData("<Gltf />", false)]
    public void AnOwnLoaderOrResolverIsLeftAlone(string element, bool resolver)
    {
        (string source, Diagnostic[] errors) = Generate(Scene(element), resolver);
        Assert.Empty(errors);
        Assert.DoesNotContain(Resolver, source, StringComparison.Ordinal);
        Assert.Equal(element.Contains("Unknown", StringComparison.Ordinal), source.Contains("\"asset://Unknown/a.glb\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ALoaderTogetherWithAssetsIsAMistake()
    {
        string markup = Scene("""<Gltf Src="@_src" Loader="@_loader" Assets="@Open" />""");
        (_, Diagnostic[] errors) = Generate(markup);
        Diagnostic only = Assert.Single(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal));
        Assert.Equal("RAV004", only.Id);
        Assert.Contains("either Loader or Assets", only.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal(markup.IndexOf("Assets=", StringComparison.Ordinal), only.Location.SourceSpan.Start);
    }

    [Fact]
    public void OwnComponentsWithTheNameAndSlotsWithTheNameDoNotCount()
    {
        const string own = """
            using Ravia;
            namespace GltfDemo
            {
                public sealed class Gltf : Ravia.Three.Components.Object3DElement
                {
                    [Parameter] public string? Src { get; set; }
                }
                public sealed class Stand : Ravia.Three.Components.Object3DElement
                {
                    [Parameter] public RenderFragment Gltf { get; set; }
                }
            }
            """;
        const string markup = """
            @using Ravia
            @using Ravia.Three.Components
            <ThreeCanvas><Gltf Src="nowhere.glb" /><Stand><Gltf><Mesh /></Gltf></Stand></ThreeCanvas>
            """;
        (string source, Diagnostic[] errors) = Generate(markup, resolver: false, own);
        Assert.Empty(errors);
        Assert.Contains("\"nowhere.glb\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain(Resolver, source, StringComparison.Ordinal);
    }

    [Fact]
    public void ANameThatTheRuntimeRefusesIsReported()
    {
        string markup = Scene("""<Gltf Src="models/pump#2.glb" />""");
        (_, Diagnostic[] errors) = Generate(markup);
        Diagnostic only = Assert.Single(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal));
        Assert.Equal("RAV004", only.Id);
        Assert.Contains("'models/pump#2.glb'", only.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal(markup.IndexOf("Src=", StringComparison.Ordinal), only.Location.SourceSpan.Start);
    }

    /// <summary>A project without the addons, here with an element of its own that has the same name.</summary>
    [Fact]
    public void WithoutTheAddonsNothingChanges()
    {
        const string own = "namespace Mine { public sealed class Gltf : global::Ravia.RaviaComponent { [global::Ravia.Parameter] public string? Src { get; set; } } }";
        RazorDocumentModel doc = RazorParser.Parse("/proj/Scene.ravia", "@using Mine\n<Gltf Src=\"models/pump.glb\" />", "GltfDemo", "/proj");
        ComponentMetadataTable table = ComponentMetadataTable.Build(RazorParserTests.CreateBaseCompilation([Tree(own)]), [doc], CancellationToken.None);
        var diagnostics = new List<RazorDiagnosticInfo>();
        var assets = AssetPackageTable.FromLocalOnly(EquatableArray<string>.FromList(["models/pump.glb"]), "Demo") with { ModelResolverMissing = true };
        Assert.Same(doc, ThreeTextRewriter.Rewrite(doc, table, assets: assets, diagnostics: diagnostics));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void WithoutAModelTheResolverOptionChangesNothing()
    {
        string markup = Scene("""<Text Value="a" /><Mesh />""");
        Assert.Equal(Generate(markup, resolver: true).Source, Generate(markup, resolver: false).Source);
    }

    [Fact]
    public void WithoutAnAssetTableModelsAreLeftAlone()
    {
        RazorDocumentModel doc = RazorParser.Parse("/proj/Scene.ravia", Scene("""<Gltf Src="nowhere.glb" />"""), "GltfDemo", "/proj");
        ComponentMetadataTable table = ComponentMetadataTable.Build(
            RazorParserTests.CreateBaseCompilation([Tree(Canvas), Tree(Addons)]), [doc], CancellationToken.None);
        var diagnostics = new List<RazorDiagnosticInfo>();
        Assert.Same(doc, ThreeTextRewriter.Rewrite(doc, table, diagnostics));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void TheResolverFlagIsPartOfTheTablesValue()
    {
        var table = AssetPackageTable.FromLocalOnly(EquatableArray<string>.FromList(["a.glb"]), "Demo");
        AssetPackageTable missing = table with { ModelResolverMissing = true };
        Assert.False(table.ModelResolverMissing);
        Assert.NotEqual(table, missing);
        Assert.NotEqual(table.GetHashCode(), missing.GetHashCode());
        Assert.Equal(missing, table with { ModelResolverMissing = true });
    }

    private static string Scene(string element) => Usings + "<ThreeCanvas>" + element + "</ThreeCanvas>" + """

        @code {
            private string _src = "";
            private Ravia.Three.Addons.Loaders.GLTFLoader? _loader;
            private static System.IO.Stream? Open(string package, string path) => null;
        }
        """;

    private static SyntaxTree Tree(string source) => CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));

    private static (string Source, Diagnostic[] Errors) Generate(string markup, bool resolver = true, params string[] helpers)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new Markup(markup)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new Provider(new Options(resolver)));
        _ = driver.RunGeneratorsAndUpdateCompilation(
            RazorParserTests.CreateBaseCompilation([Tree(Canvas), Tree(Addons), .. helpers.Select(Tree)]), out Compilation output, out var diagnostics);
        string source = string.Join("\n", output.SyntaxTrees.Select(t => t.ToString()).Where(t => t.Contains("partial class Scene", StringComparison.Ordinal)));
        return (source, [.. diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error)]);
    }

    private sealed class Markup(string text) : AdditionalText
    {
        public override string Path => "/proj/Scene.ravia";
        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) =>
            Microsoft.CodeAnalysis.Text.SourceText.From(text);
    }

    private sealed class Options(bool resolver) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = key switch
            {
                "build_property.RootNamespace" => "GltfDemo",
                "build_property.ProjectDir" => "/proj",
                "build_property.RaviaModelResolver" => resolver ? "true" : string.Empty,
                "build_property._RaviaAssetManifest" => Manifest,
                "build_property._RaviaPackageId" => "Demo",
                _ => string.Empty,
            };
            return value.Length > 0;
        }
    }

    private sealed class Provider(Options options) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => options;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => options;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => options;
    }
}
