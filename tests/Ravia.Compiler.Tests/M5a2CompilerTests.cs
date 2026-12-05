using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M5a2CompilerTests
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

    private sealed class M5a2OptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M5a2OptionsProvider(string rootNamespace, string projectDir, string? assets = null)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.ProjectDir"] = projectDir,
            };
            if (assets is not null) dict["build_property._RaviaAssetManifest"] = assets;
            _global = new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string? assets = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([]);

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
            optionsProvider: new M5a2OptionsProvider("TestApp", "/app", assets));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult().GeneratedTrees, genDiags, (CSharpCompilation)updatedComp);
    }

    [Fact]
    public void AspectRatio_Rotate_NegativeScale_Gradients_ImageCrop_And_SvgImage_Compile_Cleanly()
    {
        const string ravia = """
            <Col Class="p-4 gap-3">
                <Box Class="w-[210px] aspect-[21/9] bg-gradient-to-r from-accent via-[#8B5CF6] to-transparent hover:to-danger rotate-12 -scale-x-100" />
                <Box Class="w-[100px] aspect-[1.618] bg-radial from-10% from-[#FF0000] to-90% to-[#0000FF] -rotate-6 scale-x-[-1]" />
                <Box Class="@(_flag ? "bg-gradient-[135deg] from-accent to-surface rotate-[0.25turn]" : "bg-none aspect-square")" />
                <Image Src="assets/hero.png" Class="w-32 h-32" Fit="Cover" FocalX="0.7" FocalY="0.25" Zoom="2" />
                <Image Src="assets/hero.png" Class="w-32 h-32" Crop="@_crop" />
                <SvgImage Src="assets/badge.svg" Class="w-16 h-16" Alt="Embedded SVG" />
                <SvgImage Svg="<svg viewBox='0 0 16 16'><circle cx='8' cy='8' r='6' fill='#F00'/></svg>" Class="w-12 h-12" />
                <SvgImage Svg="@_dynSvg" CacheKey="@_dynKey" Class="w-12 h-12" FocalX="0.2" Zoom="1.5" />
            </Col>
            @code {
                private bool _flag = true;
                private ImageCrop _crop = ImageCrop.FromAlignment(0.5f, -0.5f, 1.5f);
                private string _dynSvg = "<svg viewBox='0 0 8 8'/>";
                private string _dynKey = "k1";
            }
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/VisualsCard.ravia", ravia)],
            assets: "assets/hero.png;assets/badge.svg");

        Assert.Empty(diags);
        SyntaxTree cardTree = Assert.Single(trees, t => t.FilePath.Contains("VisualsCard", StringComparison.Ordinal));
        string generated = cardTree.ToString();
        Assert.Contains("AttachNodeVisuals", generated, StringComparison.Ordinal);
        Assert.Contains("TryAttachImageCrop", generated, StringComparison.Ordinal);
        Assert.Contains("private static readonly global::Ravia.ImageSource SvgSrc_", generated, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void Dynamic_SvgImage_Without_CacheKey_Emits_RAV004()
    {
        const string ravia = """
            <SvgImage Svg="@_svg" Class="w-12 h-12" />
            @code { private string _svg = "<svg/>"; }
            """;

        var (_, diags, _) = RunGenerator([("/app/BadSvg.ravia", ravia)]);
        Assert.Contains(diags, d => d.Id == "RAV004" && d.GetMessage().Contains("CacheKey", StringComparison.Ordinal));
    }

    [Fact]
    public void SvgImage_Missing_Or_Conflicting_Source_Or_Children_Emits_Diagnostics()
    {
        var (_, bothDiags, _) = RunGenerator([("/app/Both.ravia", """<SvgImage Src="a.svg" Svg="<svg/>" />""")]);
        Assert.Contains(bothDiags, d => d.Id == "RAV004");

        var (_, noneDiags, _) = RunGenerator([("/app/None.ravia", """<SvgImage Class="w-8 h-8" />""")]);
        Assert.Contains(noneDiags, d => d.Id == "RAV004");

        var (_, childDiags, _) = RunGenerator([("/app/Child.ravia", """<SvgImage Svg="<svg/>"><Text>Hi</Text></SvgImage>""")]);
        Assert.Contains(childDiags, d => d.Id == "RAV003");

        var (_, missingAssetDiags, _) = RunGenerator(
            [("/app/MissingAsset.ravia", """<SvgImage Src="assets/missing.svg" />""")],
            assets: "assets/other.svg");
        Assert.Contains(missingAssetDiags, d => d.Id == "RAV021");
    }

    [Fact]
    public void Image_Conflicting_Crop_And_FocalOrZoom_Emits_RAV004()
    {
        const string ravia = """
            <Image Src="assets/a.png" Crop="@_c" Zoom="2" />
            @code { private ImageCrop _c = ImageCrop.Default; }
            """;

        var (_, diags, _) = RunGenerator([("/app/BadCrop.ravia", ravia)], assets: "assets/a.png");
        Assert.Contains(diags, d => d.Id == "RAV004" && d.GetMessage().Contains("Crop", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("aspect-[0/1]")]
    [InlineData("aspect-[-2]")]
    [InlineData("rotate-[45px]")]
    [InlineData("--rotate-12")]
    [InlineData("--scale-100")]
    [InlineData("from-150%")]
    [InlineData("bg-gradient-[12px]")]
    public void Malformed_M5a2_Tokens_Emit_RAV012(string badToken)
    {
        string ravia = $"<Box Class=\"{badToken}\" />";
        var (_, diags, _) = RunGenerator([("/app/BadToken.ravia", ravia)]);
        Assert.Contains(diags, d => d.Id == "RAV012");
    }

    [Fact]
    public void Dynamic_StyleOverride_With_M5a2_Gradient_And_AspectRatio_Compiles_Cleanly()
    {
        const string ravia = """
            <Box Class="w-[200px]" Style="@_override" />
            @code {
                private StyleOverride _override = StyleOverride.Empty
                    .WithAspectRatio(21f / 9f)
                    .WithRotationDegrees(15f)
                    .WithGradient(GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.Transparent));
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/DynVisuals.ravia", ravia)]);
        Assert.Empty(diags);
        Assert.Single(trees);
        Assert.Contains("RaviaStyleMerge.ApplyNodeVisuals", trees[0].ToString(), StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void CustomComponent_Class_AspectRatio_Sets_HasCustomAspectRatio_Flag()
    {
        const string card = """
            <Box Style="@Style" />
            @code { [Parameter] public StyleOverride Style { get; set; } }
            """;
        const string host = """
            <Card Class="aspect-[3/2] bg-gradient-to-r from-accent to-danger" />
            """;

        var (trees, diags, updated) = RunGenerator([("/app/Card.ravia", card), ("/app/Host.ravia", host)]);
        Assert.Empty(diags);
        SyntaxTree hostTree = Assert.Single(trees, t => t.FilePath.Contains("Host", StringComparison.Ordinal));
        string gen = hostTree.ToString();
        // NodeExtPatchMask.CustomAspectRatio == 0x200 and NodeExtFlags.HasCustomAspectRatio == 0x200!
        Assert.Contains("(global::Ravia.NodeExtPatchMask)0x200u", gen, StringComparison.Ordinal);
        Assert.Contains("(global::Ravia.NodeExtFlags)0x200u", gen, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Container_AspectRatio_Does_Not_Leak_Into_Child_Text_NodeExtScope()
    {
        const string ravia = """
            <Col Class="@(_flag ? "italic aspect-[3/2]" : "aspect-[4/3]")" Style="@_ov">
                <Text>Child text</Text>
            </Col>
            @code {
                private bool _flag = true;
                private StyleOverride _ov = StyleOverride.Empty.WithAspectRatio(2f);
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/ScopeLeak.ravia", ravia)]);
        Assert.Empty(diags);
        string gen = Assert.Single(trees).ToString();
        Assert.Contains(".SetCustomAspectRatio(null);", gen, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Uniform_Primitive_Visuals_Attach_On_ScrollView_Overlays_Viewport_Video_Icon_TextArea()
    {
        const string ravia = """
            <ScrollView Class="aspect-[16/9] bg-gradient-to-r from-accent to-danger">
                <TextInput Class="bg-gradient-to-r from-surface to-app" />
                <TextArea Class="bg-gradient-to-b from-surface to-app" />
                <Icon Name="Search" Class="aspect-[1/1] bg-radial from-accent to-transparent" />
                <Popover Open="@_open" Class="bg-gradient-to-r from-surface to-surface-elevated">
                    <Text>Pop</Text>
                </Popover>
                <Box Class="w-10 h-10">
                    <Tooltip Class="bg-gradient-to-r from-accent to-danger"><Text>Tip</Text></Tooltip>
                </Box>
                <GpuViewport Viewport="@_vp" Class="aspect-[21/9]" />
                <VideoSurface Source="demo.mp4" Class="aspect-[16/9]" />
            </ScrollView>
            @code {
                private bool _open = true;
                private IGpuViewport? _vp;
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/UniformPrimitives.ravia", ravia)]);
        Assert.Empty(diags);
        string gen = Assert.Single(trees).ToString();
        int attachCount = gen.Split("b.AttachNodeVisuals(").Length - 1;
        Assert.True(attachCount >= 8, $"Expected >= 8 AttachNodeVisuals calls across primitives, got {attachCount}");
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void M5a2_All_Gradient_Directions_Angles_Rotations_Responsive_Interactive_And_SvgImage_Attributes()
    {
        const string ravia = """
            <Col Class="p-2 gap-2">
                <Box Class="bg-gradient-to-t from-accent to-danger rotate-0 -scale-50" />
                <Box Class="bg-gradient-to-tr from-accent to-danger rotate-1 -scale-y-100" />
                <Box Class="bg-gradient-to-br from-accent via-surface to-danger rotate-2 scale-y-[-0.5]" />
                <Box Class="bg-gradient-to-b from-accent to-danger rotate-3 rotate-[1.5rad]" />
                <Box Class="bg-gradient-to-bl from-accent to-danger rotate-6 -rotate-45" />
                <Box Class="bg-gradient-to-l from-accent to-danger rotate-45 aspect-auto" />
                <Box Class="bg-gradient-to-tl from-accent to-danger rotate-90 rotate-180" />
                <Box Class="bg-gradient-[1.5rad] from-10% from-accent via-50% via-surface to-90% to-danger" />
                <Box Class="bg-gradient-[0.5turn] from-accent to-danger" />
                <Box Class="bg-gradient-[45deg] from-accent to-danger" />
                <Box Class="@(_flag ? "sm:aspect-[4/3] md:bg-gradient-to-br from-accent hover:from-danger focus:via-surface active:to-app md:hover:bg-radial" : "hover:bg-none lg:aspect-auto")" />
                <Box Class="bg-gradient-to-r @(_flag ? "from-10% from-accent via-50% via-surface" : "from-danger") @(_flag ? "to-90% to-app sm:aspect-[16/9]" : "to-transparent hover:bg-none")" />
                <SvgImage Src="assets/badge.svg" Class="w-12 h-12" Fit="Cover" Placeholder="bg-surface" AriaLabel="Logo" TestId="svg-logo" OnClick="OnTap" Style="@_ov" />
                <SvgImage @key="42" Src="@_srcExpr" Class="w-10 h-10" FocalX="@_fx" />
                <Box Class="bg-gradient-to-r from-accent to-danger" Style="@_ov" />
                <Box Class="sm:hover:bg-gradient-to-r from-accent to-danger" />
                <Box Class="rotate-[45deg] -rotate-[30deg]" />
                <SvgImage Svg="@_dyn" CacheKey="static-key" Class="w-8 h-8" Crop="@_crop" />
            </Col>
            @code {
                private bool _flag = true;
                private string _dyn = "<svg viewBox='0 0 8 8'/>";
                private ImageSource _srcExpr = ImageSource.None;
                private float _fx = 0.5f;
                private ImageCrop _crop = ImageCrop.Default;
                private StyleOverride _ov = StyleOverride.Empty;
                private void OnTap() { }
            }
            """;

        var (_, diags, updated) = RunGenerator(
            [("/app/FullMatrix.ravia", ravia)],
            assets: "assets/badge.svg");
        Assert.Empty(diags);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // Invalid SvgImage / Image crop attributes and malformed M5a.2 tokens emit diagnostics cleanly.
        const string badAttrs = """
            <Col Class="aspect-[1/2/3] aspect-[abc] rotate-999 via-150% to-150% bg-gradient-[abc] from-notacolor via-notacolor to-notacolor">
                <SvgImage Svg="<svg/>" FocalX="notanumber" Crop="literal" UnknownAttr="1" />
                <SvgImage Svg="<svg/>" CacheKey="@_k" />
            </Col>
            @code { private string _k = "k"; }
            """;
        var (_, badDiags, _) = RunGenerator([("/app/BadSvgAttrs.ravia", badAttrs)]);
        Assert.Contains(badDiags, d => d.Id == "RAV004");
        Assert.Contains(badDiags, d => d.Id == "RAV012");
    }
}
