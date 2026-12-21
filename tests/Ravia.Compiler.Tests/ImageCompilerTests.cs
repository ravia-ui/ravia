using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class ImageCompilerTests
{
    [Fact]
    public void ImagePrimitive_And_ObjectFitTokens_EmitZeroLambdaHotReloadSafeCode()
    {
        const string razor = """
            @namespace Demo.Images
            @using Ravia

            <Col Class="w-full h-full gap-2">
                <Image Src="assets/logo.png"
                       Fit="Cover"
                       Alt="App Logo"
                       Placeholder="bg-surface-elevated"
                       OnLoad="@HandleLoaded"
                       OnError="@HandleError"
                       Class="w-12 h-12 rounded-full object-contain hover:object-cover hover:border-accent" />
                <Image Src="@_heroSrc" Class="w-full h-40 object-cover rounded-xl border border-subtle" />
            </Col>

            @code {
                private ImageSource _heroSrc = ImageSource.FromUri("https://example.com/hero.jpg");
                private void HandleLoaded() { }
                private void HandleError() { }
            }
            """;

        (string? generated, Diagnostic[] diagnostics) = RunGenerator("Gallery.razor", razor);
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("b.Image(", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ImageFit.Cover", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ImageFit.Contain", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ThemeColorId.SurfaceElevated", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.ImageLoad", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.ImageError", generated, StringComparison.Ordinal);
        Assert.Contains("StyleFlags.ImageFitMask", generated, StringComparison.Ordinal);
        string dispatchSection = generated.Split("public override void DispatchEvent(")[1].Split("private static global::Ravia.Style")[0];
        Assert.DoesNotContain("=>", dispatchSection, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagePrimitive_ReportsDiagnostics_ForMissingSrc_Children_BadFit_And_BadObjectToken()
    {
        const string badRazor = """
            @namespace Demo.Images
            @using Ravia

            <Col>
                <Image Class="w-12 h-12 object-covr" Placeholder="bg-not-a-color" />
                <Image Src="a.png" Fit="Stretch" />
                <Image Src="b.png"><Text>Forbidden Child</Text></Image>
            </Col>
            """;

        (_, Diagnostic[] diagnostics) = RunGenerator("BadGallery.razor", badRazor);
        Assert.Contains(diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Src", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Id == "RAV010" && d.GetMessage().Contains("object-cover", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Id == "RAV010" && d.GetMessage().Contains("bg-not-a-color", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Stretch", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("<Image>", StringComparison.Ordinal));
    }

    [Fact]
    public void ImagePrimitive_HandlesExpressionAttributes_AllFits_HexPlaceholder_And_JsInteropDiagnostics()
    {
        const string razor = """
            @namespace Demo.Images
            @using Ravia

            <Col>
                <Image @key="@_id" Src="@_src" Fit="@_fit" Placeholder="@_bg" Alt="@_alt" Class="w-10 h-10 object-fill" />
                <Image Src="a.png" Fit="ImageFit.Fill" Placeholder="bg-[#112233]" Class="w-10 h-10 object-none" />
                <Image Src="b.png" Fit="ImageFit.Contain" Class="w-10 h-10" />
                <Image Src="c.png" Fit="ImageFit.None" Class="w-10 h-10" />
            </Col>

            @code {
                private int _id = 7;
                private ImageSource _src = ImageSource.FromFile("x.png");
                private ImageFit _fit = ImageFit.Cover;
                private ColorToken _bg = ColorToken.FromTheme(ThemeColorId.Surface);
                private string _alt = "Alt";
            }
            """;

        (string? generated, Diagnostic[] diagnostics) = RunGenerator("ExprGallery.razor", razor);
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("global::Ravia.ImageFit.Fill", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ImageFit.Contain", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ImageFit.None", generated, StringComparison.Ordinal);
        Assert.Contains("ColorToken.FromHexRgba(0x112233FFu)", generated, StringComparison.Ordinal);

        const string badExprRazor = """
            @namespace Demo.Images
            @using Ravia

            <Col>
                <Image Src="@JSRuntime.InvokeAsync()" Fit="@IJSRuntime" Alt="@IJSRuntime" Placeholder="@IJSRuntime" UnknownAttr="1" />
                <Image Src="x.png" Placeholder="bg-[#ZZZZZZ]" />
            </Col>
            """;

        (_, Diagnostic[] badDiags) = RunGenerator("BadExprGallery.razor", badExprRazor);
        Assert.Contains(badDiags, d => d.Id == "RAV002");
        Assert.Contains(badDiags, d => d.Id == "RAV004" && d.GetMessage().Contains("UnknownAttr", StringComparison.Ordinal));
        Assert.Contains(badDiags, d => d.Id == "RAV012");
    }

    [Fact]
    public void ImagePrimitive_ValidatesRaviaAssets_EmitsFromEmbedded_And_ReportsRav021WithSuggestion()
    {
        const string validRazor = """
            @namespace Demo.Assets
            @using Ravia

            <Col>
                <Image Src="assets/images/testimg.jpg" Class="w-16 h-16 object-cover" />
                <Image Src="assets\images\testimg.jpg" Class="w-16 h-16 object-cover" />
                <Image Src="asset://assets/images/testimg.jpg" Class="w-16 h-16 object-cover" />
                <Image Src="file://assets/external.jpg" Class="w-16 h-16" />
                <Image Src="file:///C:/photos/hero.jpg" Class="w-16 h-16" />
                <Image Src="/tmp/abs.png" Class="w-16 h-16" />
                <Image Src="https://example.com/remote.jpg" Class="w-16 h-16" />
                <Image Src="" Class="w-16 h-16" />
            </Col>
            """;

        const string manifest = "assets/images/testimg.jpg;assets/icons/logo.png";
        (string? generated, Diagnostic[] diagnostics) = RunGenerator("AssetGallery.razor", validRazor, manifest);
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains(
            "global::Ravia.ImageSource.FromEmbedded(typeof(AssetGallery).Assembly, \"assets/images/testimg.jpg\")",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Ravia.ImageSource.FromFile(\"assets/external.jpg\")",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Ravia.ImageSource.FromFile(\"C:/photos/hero.jpg\")",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Ravia.ImageSource.FromFile(\"/tmp/abs.png\")",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Ravia.ImageSource.FromUri(\"https://example.com/remote.jpg\")",
            generated,
            StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ImageSource.None", generated, StringComparison.Ordinal);

        // Typo against non-empty <RaviaAsset> manifest reports RAV021 with did-you-mean suggestion.
        const string typoRazor = """
            @namespace Demo.Assets
            @using Ravia

            <Col>
                <Image Src="assets/images/testimg.jpgg" Class="w-16 h-16" />
                <Image Src="asset://assets/images/missing.png" Class="w-16 h-16" />
            </Col>
            """;

        (_, Diagnostic[] typoDiags) = RunGenerator("TypoGallery.razor", typoRazor, manifest);
        Assert.Contains(
            typoDiags,
            d => d.Id == "RAV021" &&
                 d.GetMessage().Contains("assets/images/testimg.jpgg", StringComparison.Ordinal) &&
                 d.GetMessage().Contains("did you mean 'assets/images/testimg.jpg'?", StringComparison.Ordinal));
        Assert.Contains(
            typoDiags,
            d => d.Id == "RAV021" &&
                 d.GetMessage().Contains("assets/images/missing.png", StringComparison.Ordinal));

        // Explicit asset:// reports RAV021 even when the project has zero <RaviaAsset> items.
        (_, Diagnostic[] emptyManifestDiags) = RunGenerator(
            "NoAssetsGallery.razor",
            "<Image Src=\"asset://assets/images/testimg.jpg\" Class=\"w-10 h-10\" />",
            assetManifest: null);
        Assert.Contains(emptyManifestDiags, d => d.Id == "RAV021");
    }

    private static (string? Generated, Diagnostic[] Diagnostics) RunGenerator(
        string fileName,
        string razorContent,
        string? assetManifest = null)
    {
        var compilation = CSharpCompilation.Create(
            "ImageCompilerTestAssembly",
            syntaxTrees: [],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator();
        var additional = new InMemoryAdditionalText($"/proj/{fileName}", razorContent);
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider? optionsProvider =
            assetManifest is null ? null : new TestAnalyzerConfigOptionsProvider(assetManifest);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [additional],
            optionsProvider: optionsProvider);
        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        SyntaxTree? compTree = result.GeneratedTrees
            .FirstOrDefault(static t => !t.FilePath.EndsWith("RaviaAssetPackage.g.cs", StringComparison.Ordinal));
        string? text = compTree?.GetText().ToString();
        return (text, result.Diagnostics.ToArray());
    }

    private sealed class TestAnalyzerConfigOptionsProvider(string assetManifest)
        : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private readonly TestAnalyzerConfigOptions _global = new(assetManifest);

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions => _global;

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            TestAnalyzerConfigOptions.Empty;

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            TestAnalyzerConfigOptions.Empty;
    }

    private sealed class TestAnalyzerConfigOptions(string? assetManifest)
        : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
    {
        public static readonly TestAnalyzerConfigOptions Empty = new(null);

        public override bool TryGetValue(string key, out string value)
        {
            if (assetManifest is not null && string.Equals(key, "build_property._RaviaAssetManifest", StringComparison.Ordinal))
            {
                value = assetManifest;
                return true;
            }

            value = string.Empty;
            return false;
        }
    }

    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        }

        public override string Path { get; }

        public override Microsoft.CodeAnalysis.Text.SourceText? GetText(CancellationToken cancellationToken = default) => _text;
    }
}
