using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class ImportsAndAssetsTests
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

    private sealed class M4eOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M4eOptionsProvider(
            string rootNamespace,
            string projectDir,
            string? assetManifest = null,
            string? globalUsings = null,
            string? packageId = null)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.ProjectDir"] = projectDir,
            };
            if (assetManifest is not null) dict["build_property._RaviaAssetManifest"] = assetManifest;
            if (globalUsings is not null) dict["build_property._RaviaGlobalUsings"] = globalUsings;
            if (packageId is not null) dict["build_property._RaviaPackageId"] = packageId;
            _global = new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string? extraCSharp = null,
        string? assetManifest = null,
        string? globalUsings = null,
        string? packageId = null,
        MetadataReference[]? extraRefs = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] syntaxTrees = extraCSharp is null
            ? []
            : [CSharpSyntaxTree.ParseText(extraCSharp, options: parseOpts, path: "/app/Extra.cs")];

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);
        if (extraRefs is { Length: > 0 })
        {
            compilation = compilation.AddReferences(extraRefs);
        }

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new M4eOptionsProvider("MyApp", "/app", assetManifest, globalUsings, packageId);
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
    public void FolderScopedImports_AndGlobalRaviaUsing_CascadeWithNearestOverride()
    {
        const string extraCs = """
            namespace MyApp.Shared { public static class SharedHelpers { public static string Greet() => "Hi"; } }
            namespace MyApp.GlobalNs { public static class GlobalHelper { public static string Tag() => "G"; } }
            namespace MyApp.Services
            {
                public interface IOuterSvc { string Name { get; } }
                public interface IInnerSvc { string Label { get; } }
            }
            """;

        const string rootImports = """
            @using MyApp.Shared
            @using MyApp.Services
            @inject IOuterSvc Svc
            """;

        const string featureImports = """
            @inject IInnerSvc Svc
            @inject IOuterSvc? OptOuter
            """;

        const string siblingImports = """
            @using MyApp.SiblingOnly
            @inject ISiblingSvc SiblingSvc
            """;

        const string pageRavia = """
            <Col Class="p-4">
                <Text>@SharedHelpers.Greet() @GlobalHelper.Tag() @Svc.Label</Text>
            </Col>
            """;

        const string siblingPageRavia = """
            <Col Class="p-4">
                <Text>@SharedHelpers.Greet() @Svc.Name</Text>
            </Col>
            """;

        var (trees, diags, updated) = RunGenerator(
            [
                ("/app/_Imports.ravia", rootImports),
                ("/app/Features/_Imports.ravia", featureImports),
                ("/app/Features/DashboardPage.ravia", pageRavia),
                ("/app/Sibling/_Imports.ravia", siblingImports),
                ("/app/Other/OtherPage.ravia", siblingPageRavia),
            ],
            extraCSharp: extraCs,
            globalUsings: "MyApp.GlobalNs|MyApp.Shared");

        Assert.Empty(diags);
        // Must-Fail #1: _Imports.ravia never emits a component class or leaks into RaviaPreviewRegistry.
        Assert.DoesNotContain(trees, t => t.FilePath.Contains("_Imports", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(trees, t => t.FilePath.Contains("RaviaPreviewRegistry", StringComparison.Ordinal));

        SyntaxTree pageTree = Assert.Single(trees, t => t.FilePath.Contains("DashboardPage", StringComparison.Ordinal));
        string src = pageTree.GetText().ToString();
        Assert.Contains("using MyApp.Shared;", src, StringComparison.Ordinal);
        Assert.Contains("using MyApp.GlobalNs;", src, StringComparison.Ordinal);
        Assert.DoesNotContain("using MyApp.SiblingOnly;", src, StringComparison.Ordinal);
        Assert.Contains("protected IInnerSvc Svc { get; set; } = default!;", src, StringComparison.Ordinal);
        Assert.Contains("[global::Ravia.InjectAttribute(Optional = true)]", src, StringComparison.Ordinal);
        Assert.Contains("protected IOuterSvc? OptOuter { get; set; } = default!;", src, StringComparison.Ordinal);
        Assert.Contains("#line 1 \"/app/Features/_Imports.ravia\"", src, StringComparison.Ordinal);
        Assert.DoesNotContain("protected IOuterSvc Svc", src, StringComparison.Ordinal);

        // Must-Fail #1: Sibling folder _Imports.ravia does not leak into unrelated sibling directories.
        SyntaxTree otherTree = Assert.Single(trees, t => t.FilePath.Contains("OtherPage", StringComparison.Ordinal));
        string otherSrc = otherTree.GetText().ToString();
        Assert.DoesNotContain("using MyApp.SiblingOnly;", otherSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("SiblingSvc", otherSrc, StringComparison.Ordinal);
        Assert.Contains("protected IOuterSvc Svc { get; set; } = default!;", otherSrc, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void ImportsFile_RejectsMarkupAndCodeBlocksWithRAV003()
    {
        const string badImports = """
            @using Ravia
            <Text>Not allowed</Text>
            @code { int x = 1; }
            """;

        var (_, diags, _) = RunGenerator([("/app/_Imports.ravia", badImports)]);
        Assert.True(diags.Count(d => d.Id == "RAV003") >= 2);
    }

    [Fact]
    public void CrossPackageAssetPackage_ResolvesImageAndIconZeroReflection_AndFlagsMissingWithRAV021()
    {
        // Build an external library assembly carrying [assembly: RaviaAssetPackage("Acme.Kit", typeof(Anchor), ...)]
        const string libCode = """
            using Ravia;
            [assembly: RaviaAssetPackage("Acme.Kit", typeof(Acme.Kit.__Anchor), "assets/icons/spark.svg", "assets/logo.png")]
            namespace Acme.Kit
            {
                public static class __Anchor { }
            }
            """;

        CSharpCompilation libComp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(libCode, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))]);
        using var libMs = new MemoryStream();
        Assert.True(libComp.Emit(libMs).Success);
        MetadataReference libRef = MetadataReference.CreateFromImage(libMs.ToArray());

        const string validConsumer = """
            <Row Class="gap-2">
                <Icon Src="asset://Acme.Kit/assets/icons/spark.svg" Class="w-5 h-5 text-accent" />
                <Icon Src="asset://Acme.Kit/assets/icons/spark.svg" ViewBox="32" StrokeWidth="2" Class="w-6 h-6" />
                <Image Src="asset://Acme.Kit/assets/logo.png" Class="w-8 h-8" />
                <Image Src="asset://MyApp/assets/local.png" Class="w-8 h-8" />
            </Row>
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/Home.ravia", validConsumer)],
            assetManifest: "assets/local.png|assets/icons/local-mark.svg",
            packageId: "MyApp",
            extraRefs: [libRef]);

        Assert.Empty(diags);
        Assert.Contains(trees, t => t.FilePath.EndsWith("RaviaAssetPackage.g.cs", StringComparison.Ordinal));
        SyntaxTree homeTree = Assert.Single(trees, t => t.FilePath.Contains("Home", StringComparison.Ordinal));
        string homeSrc = homeTree.GetText().ToString();
        Assert.Contains("RaviaIconAsset.FromEmbedded(typeof(global::Acme.Kit.__Anchor).Assembly, \"assets/icons/spark.svg\")", homeSrc, StringComparison.Ordinal);
        Assert.Contains("ImageSource.FromEmbedded(typeof(global::Acme.Kit.__Anchor).Assembly, \"assets/logo.png\")", homeSrc, StringComparison.Ordinal);
        Assert.Contains("ImageSource.FromEmbedded(typeof(Home).Assembly, \"assets/local.png\")", homeSrc, StringComparison.Ordinal);
        // First <Icon Src> omits ViewBox/StrokeWidth -> passes null overrides; second passes explicit floats.
        Assert.Contains("b.IconAsset(Style_N1(), IconSrc_N1, null, null,", homeSrc, StringComparison.Ordinal);
        Assert.Contains("b.IconAsset(Style_N2(), IconSrc_N2, (float?)(32f), (float?)(2f),", homeSrc, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);

        // Must-Fail #1: typo in cross-package asset emits RAV021 with did-you-mean suggestion.
        const string badConsumer = """
            <Row>
                <Icon Src="asset://Acme.Kit/assets/icons/sparkk.svg" />
                <Icon Name="Search" Src="asset://Acme.Kit/assets/icons/spark.svg" />
            </Row>
            """;

        var (_, badDiags, _) = RunGenerator(
            [("/app/Bad.ravia", badConsumer)],
            extraRefs: [libRef]);

        Diagnostic rav021 = Assert.Single(badDiags, d => d.Id == "RAV021");
        Assert.Contains("Acme.Kit/assets/icons/spark.svg", rav021.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(badDiags, d => d.Id == "RAV004");
    }

    [Fact]
    public void ImportsValidation_InjectGenericTypesAndIconSrcExpressions_AreHandledCleanly()
    {
        // Reject @namespace, @implements, @attribute inside _Imports.ravia.
        const string badDirectivesImports = """
            @namespace Bad.Ns
            @implements IDisposable
            @attribute [RaviaPreview]
            @inject
            @inject BadType
            @inject IJSRuntime Js
            """;

        var (_, impDiags, _) = RunGenerator([("/app/_Imports.ravia", badDirectivesImports)]);
        Assert.Contains(impDiags, d => d.Id == "RAV002");
        Assert.True(impDiags.Count(d => d.Id == "RAV003") >= 3);
        Assert.True(impDiags.Count(d => d.Id == "RAV033") >= 2);

        // Duplicate @inject in same file -> RAV033; _Imports.razor + _Imports.ravia in same dir (.ravia wins).
        var (_, dupInjectDiags, _) = RunGenerator([("/app/Dup.ravia", "@inject ILocalization L\n@inject ILocalization L\n<Box />")]);
        Assert.Contains(dupInjectDiags, d => d.Id == "RAV033");

        const string bothImportsCs = """
            namespace MyApp.A { public interface ISvc { string V { get; } } }
            namespace MyApp.B { public interface ISvc2 { string V2 { get; } } }
            """;
        var (bothTrees, bothDiags, _) = RunGenerator(
            [
                ("/app/_Imports.razor", "@using MyApp.A\n@inject MyApp.A.ISvc S"),
                ("/app/_Imports.ravia", "@using MyApp.B\n@inject MyApp.B.ISvc2 S"),
                ("/app/UsingBoth.ravia", "<Text>@S.V2</Text>"),
            ],
            extraCSharp: bothImportsCs);
        Assert.Empty(bothDiags);
        SyntaxTree bothTree = Assert.Single(bothTrees, t => t.FilePath.Contains("UsingBoth", StringComparison.Ordinal));
        Assert.Contains("MyApp.B.ISvc2 S", bothTree.GetText().ToString(), StringComparison.Ordinal);

        // Incremental generator caching re-run exercises value equality across AssetPackageTable / RazorInjectDirective.
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([CSharpSyntaxTree.ParseText(bothImportsCs, options: parseOpts)]);
        var gen = new RaviaRazorGenerator().AsSourceGenerator();
        var opts = new M4eOptionsProvider("MyApp", "/app", "assets/icons/star.svg", "MyApp.A", "MyApp");
        AdditionalText[] inputs =
        [
            new InMemoryAdditionalText("/app/_Imports.ravia", "@using MyApp.B\n@inject MyApp.B.ISvc2 S"),
            new InMemoryAdditionalText("/app/IconPage.ravia", "<Col><Icon Src=\"asset://assets/icons/star.svg\" /><Text>@S.V2</Text></Col>"),
        ];
        GeneratorDriver driver = CSharpGeneratorDriver.Create([gen], inputs, parseOpts, opts);
        driver = driver.RunGenerators(comp);
        driver = driver.RunGenerators(comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText("// comment", options: parseOpts)));
        Assert.Empty(driver.GetRunResult().Diagnostics);

        // Generic @inject type + expression <Icon Src="@_asset" /> + empty <Icon Src="" /> + package id starting with digit.
        const string genericCs = """
            namespace MyApp;
            public interface IStore<TKey, TVal> { TVal Get(TKey key); }
            """;

        const string pageRavia = """
            @inject IStore<string, int> Store
            <Col>
                <Icon Src="@_iconAsset" Class="w-5 h-5" />
                <Text>@Store.Get("a")</Text>
            </Col>
            @code {
                private RaviaIconAsset? _iconAsset;
            }
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/GenericPage.ravia", pageRavia)],
            extraCSharp: genericCs,
            assetManifest: "assets/icons/a.svg",
            packageId: "123.Pkg-Name");

        Assert.Empty(diags);
        Assert.Contains(trees, t => t.FilePath.EndsWith("RaviaAssetPackage.g.cs", StringComparison.Ordinal));
        ImmutableArray<Diagnostic> errors = updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);

        // Empty <Icon Src="" /> and <Icon /> missing Name/Path/Src report RAV021 / RAV004.
        var (_, emptySrcDiags, _) = RunGenerator([("/app/EmptyIcon.ravia", "<Col><Icon Src=\"\" /><Icon /></Col>")]);
        Assert.Contains(emptySrcDiags, d => d.Id == "RAV021");
        Assert.Contains(emptySrcDiags, d => d.Id == "RAV004");

        // Directive edge cases: trailing semicolon + comment on @inject, CRLF + comment on @attribute, empty @attribute [], JSInterop in @attribute, blank lines in _Imports.
        const string dirEdgeRavia = "@attribute [RaviaPreview] // preview comment\r\n@inject ILocalization L; // trailing semi\r\n<Box />\r\n";
        var (_, okEdgeDiags, _) = RunGenerator([
            ("/app/_Imports.ravia", "\r\n   \r\n@using Ravia\r\n\r\n"),
            ("/app/DirEdge.ravia", dirEdgeRavia),
        ]);
        Assert.Empty(okEdgeDiags);

        var (_, badAttrDiags, _) = RunGenerator([
            ("/app/BadAttr.ravia", "@attribute []\n@attribute [IJSRuntime]\n<Box />"),
        ]);
        Assert.Contains(badAttrDiags, d => d.Id == "RAV003");
        Assert.Contains(badAttrDiags, d => d.Id == "RAV002");
    }
}
