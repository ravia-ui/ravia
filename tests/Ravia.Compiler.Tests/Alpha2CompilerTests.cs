using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class Alpha2CompilerTests
{
    [Fact]
    public void VirtualizeOrientationAndTypeQualifiedEnumLiterals_CompileAndDiagnoseInvalid()
    {
        const string validMarkup = """
@code {
    private readonly int[] _items = [1, 2, 3];
}
<ScrollView Direction="ScrollDirection.Horizontal" Class="w-full h-32">
    <Row Class="h-full gap-2">
        <Virtualize Items="@_items" Orientation="Orientation.Horizontal" ItemSize="88" Overscan="4" Context="n">
            <Box Class="w-20 h-28" />
        </Virtualize>
    </Row>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> diags, string generated) = RunRazorGenerator("FilmstripTest.ravia", validMarkup);
        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("global::Ravia.ScrollDirection.Horizontal", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Orientation.Horizontal", generated, StringComparison.Ordinal);
        Assert.Contains(".Orientation);", generated, StringComparison.Ordinal);

        const string invalidMarkup = """
@code {
    private readonly int[] _items = [1];
}
<Virtualize Items="@_items" Orientation="Diagonal" Context="n">
    <Box Class="w-10 h-10" />
</Virtualize>
""";
        (ImmutableArray<Diagnostic> badDiags, _) = RunRazorGenerator("BadVirt.ravia", invalidMarkup);
        Assert.Contains(badDiags, d => d.Id == "RAV004");
    }

    [Fact]
    public void ImageAndSvgImage_DecodeConstraintAttributes_CompileAndDiagnoseInvalid()
    {
        const string markup = """
@code {
    private readonly ImageSource _photo = ImageSource.FromBytes("ravia://test/a", Array.Empty<byte>());
    private readonly int _edge = 512;
}
<Col Class="w-full h-full">
    <Image Src="@_photo" Class="w-20 h-28" DecodeWidth="164" DecodeHeight="232" MaxDecodeEdge="@_edge" />
    <SvgImage Svg="<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 50'><rect width='100' height='50'/></svg>" Class="w-20 h-10" DecodeWidth="80" DecodeHeight="40" />
</Col>
""";
        (ImmutableArray<Diagnostic> diags, string generated) = RunRazorGenerator("DecodeImageTest.ravia", markup);
        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("new global::Ravia.ImageDecodeConstraint(164, 232, (int)(_edge))", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.ImageDecodeConstraint(80, 40, 0)", generated, StringComparison.Ordinal);

        const string badMarkup = """
@code {
    private readonly ImageSource _photo = ImageSource.FromBytes("ravia://test/a", Array.Empty<byte>());
}
<Image Src="@_photo" Class="w-20 h-20" DecodeWidth="0" DecodeHeight="99999" />
""";
        (ImmutableArray<Diagnostic> badDiags, _) = RunRazorGenerator("BadDecodeImage.ravia", badMarkup);
        Assert.Equal(2, badDiags.Count(d => d.Id == "RAV004"));
    }

    [Fact]
    public void CustomThemeModel_EmitsAssemblyRaviaThemeTokensAttributeAboveNamespace()
    {
        const string themeJson = """
{
  "colors": {
    "brand-ground": { "light": "#F5F3EF", "dark": "#181715" }
  }
}
""";
        (ImmutableArray<Diagnostic> diags, string generated) = RunRazorGenerator("ravia.theme.json", themeJson);
        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        int attrIdx = generated.IndexOf("[assembly: global::Ravia.RaviaThemeTokensAttribute(", StringComparison.Ordinal);
        int nsIdx = generated.IndexOf("namespace ", StringComparison.Ordinal);
        Assert.True(attrIdx >= 0, "Expected [assembly: RaviaThemeTokensAttribute] in RaviaThemeTokens.g.cs");
        Assert.True(nsIdx > attrIdx, "Expected [assembly: RaviaThemeTokensAttribute] above namespace declaration.");
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string GeneratedSource) RunRazorGenerator(string fileName, string content)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Alpha2CompilerTest",
            syntaxTrees: [],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(typeof(FrameBuilder).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText(fileName, content)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));
        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string source = string.Join("\n", result.GeneratedTrees.Select(static t => t.GetText().ToString()));
        return (result.Diagnostics, source);
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }
}
