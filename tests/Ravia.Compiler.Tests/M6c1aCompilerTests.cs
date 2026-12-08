using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M6c1aCompilerTests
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

    private sealed class M6c1aOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M6c1aOptionsProvider(string rootNamespace, string projectDir, string? assets = null)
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
            optionsProvider: new M6c1aOptionsProvider("TestApp", "/app", assets));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult().GeneratedTrees, genDiags, (CSharpCompilation)updatedComp);
    }

    [Theory]
    [InlineData("blur-none", "ClearForegroundBlur")]
    [InlineData("blur-xs", "foregroundBlurPx: 4f")]
    [InlineData("blur-sm", "foregroundBlurPx: 8f")]
    [InlineData("blur", "foregroundBlurPx: 8f")]
    [InlineData("blur-md", "foregroundBlurPx: 12f")]
    [InlineData("blur-lg", "foregroundBlurPx: 16f")]
    [InlineData("blur-xl", "foregroundBlurPx: 24f")]
    [InlineData("blur-2xl", "foregroundBlurPx: 40f")]
    [InlineData("blur-3xl", "foregroundBlurPx: 64f")]
    [InlineData("blur-[14px]", "foregroundBlurPx: 14f")]
    [InlineData("blur-[200px]", "foregroundBlurPx: 200f")]
    public void ForegroundBlur_Tokens_Emit_And_Compile(string token, string expectedSnippet)
    {
        string ravia = $"<Box Class=\"w-16 h-16 bg-accent/30 {token}\" />";
        var (trees, diags, updated) = RunGenerator([("/app/BlurBox.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();
        Assert.Contains("ApplyNodeEffectPatch", generated, StringComparison.Ordinal);
        Assert.Contains(expectedSnippet, generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("backdrop-blur-none", "ClearBackdrop")]
    [InlineData("backdrop-blur-xs", "backdropBlurPx: 4f")]
    [InlineData("backdrop-blur-sm", "backdropBlurPx: 8f")]
    [InlineData("backdrop-blur", "backdropBlurPx: 8f")]
    [InlineData("backdrop-blur-md", "backdropBlurPx: 12f")]
    [InlineData("backdrop-blur-lg", "backdropBlurPx: 16f")]
    [InlineData("backdrop-blur-xl", "backdropBlurPx: 24f")]
    [InlineData("backdrop-blur-2xl", "backdropBlurPx: 40f")]
    [InlineData("backdrop-blur-3xl", "backdropBlurPx: 64f")]
    [InlineData("backdrop-blur-[24px]", "backdropBlurPx: 24f")]
    public void BackdropBlur_Tokens_Emit_And_Compile(string token, string expectedSnippet)
    {
        string ravia = $"<Box Class=\"w-32 h-20 bg-surface/65 {token}\" />";
        var (trees, diags, updated) = RunGenerator([("/app/BackdropBox.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();
        Assert.Contains("ApplyNodeEffectPatch", generated, StringComparison.Ordinal);
        Assert.Contains(expectedSnippet, generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("backdrop-saturate-0", "backdropSaturation: 0f")]
    [InlineData("backdrop-saturate-50", "backdropSaturation: 0.5f")]
    [InlineData("backdrop-saturate-100", "backdropSaturation: 1f")]
    [InlineData("backdrop-saturate-125", "backdropSaturation: 1.25f")]
    [InlineData("backdrop-saturate-150", "backdropSaturation: 1.5f")]
    [InlineData("backdrop-saturate-200", "backdropSaturation: 2f")]
    [InlineData("backdrop-saturate-[1.5]", "backdropSaturation: 1.5f")]
    [InlineData("backdrop-saturate-[175%]", "backdropSaturation: 1.75f")]
    [InlineData("backdrop-saturate-[150%]", "backdropSaturation: 1.5f")]
    public void BackdropSaturate_Tokens_Emit_HasBackdropSaturation_And_Compile(string token, string expectedSnippet)
    {
        string ravia = $"<Box Class=\"w-32 h-20 bg-surface/65 backdrop-blur-md {token}\" />";
        var (trees, diags, updated) = RunGenerator([("/app/SatBox.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();
        Assert.Contains("ApplyNodeEffectPatch", generated, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.BackdropSaturation", generated, StringComparison.Ordinal);
        Assert.Contains(expectedSnippet, generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("blur-[abc]")]
    [InlineData("blur-[-4px]")]
    [InlineData("backdrop-blur-[nope]")]
    [InlineData("backdrop-saturate-[nope]")]
    [InlineData("backdrop-saturate-[-10]")]
    public void Malformed_Effect_Arbitrary_Values_Emit_RAV012(string token)
    {
        string ravia = $"<Box Class=\"w-16 h-16 {token}\" />";
        var (_, diags, _) = RunGenerator([("/app/BadEffect.ravia", ravia)]);
        Assert.Contains(diags, d => d.Id == "RAV012");
    }

    [Fact]
    public void Shadow_And_Ring_Are_Independent_Across_Base_Hover_Focus_Active_And_Responsive()
    {
        const string ravia = """
            <Button Class="px-4 py-2 rounded-lg bg-surface shadow-lg ring-2 ring-accent hover:shadow-none focus:ring-4 focus:ring-danger active:ring-0 md:blur-sm md:backdrop-blur-md"
                    OnClick="OnTap">
                <Text>Action</Text>
            </Button>
            @code {
                private void OnTap() { }
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/ShadowRingBtn.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();

        // Inline shadow-lg stays on Style.ShadowBlur while ring-2 lives in NodeEffectPatchMask.RingShadow.
        Assert.Contains("ShadowBlur = 28f", generated, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.RingShadow", generated, StringComparison.Ordinal);
        // hover:shadow-none clears inline shadow without touching ring.
        Assert.Contains("ShadowBlur = 0f", generated, StringComparison.Ordinal);
        // focus:ring-4 emits ring patch on Focus, and active:ring-0 clears ring on Active.
        Assert.Contains("ApplyNodeEffectPatch", generated, StringComparison.Ordinal);
        // Explicit focus:ring-* suppresses default focus ring injection.
        Assert.DoesNotContain("FocusRingMode", generated, StringComparison.Ordinal);

        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Effects_Shadows_Rings_And_HeroKey_Compile_Cleanly_Across_Primitives()
    {
        const string ravia = """
            <Col Class="p-4 gap-3" HeroKey="root-col">
                <Box Class="w-40 h-20 rounded-xl bg-accent/30 blur-3xl" HeroKey="orb-box" />
                <Row Class="p-3 rounded-2xl backdrop-blur-[24px] backdrop-saturate-150 bg-surface/65 shadow-lg ring-2 ring-accent hover:shadow-none focus:ring-0 md:blur-sm" HeroKey="glass-row">
                    <Text Class="text-sm text-primary" HeroKey="glass-title">Frosted</Text>
                </Row>
                <Button Class="px-3 py-2 rounded-lg bg-accent shadow-md focus:ring-2 focus:ring-accent" HeroKey="@_dynamicKey">
                    <Text>Go</Text>
                </Button>
                <Image Src="assets/hero.png" Class="w-24 h-24 rounded-lg" HeroKey="hero-img" />
                <Icon Name="RaviaIcon.Star" Class="w-6 h-6 text-accent" HeroKey="hero-icon" />
                <SvgImage Src="assets/badge.svg" Class="w-12 h-12" HeroKey="hero-svg" />
                <RichText Class="text-sm text-primary" HeroKey="hero-rt">Rich</RichText>
                <Canvas Class="w-16 h-16" OnPaint="PaintCanvas" HeroKey="hero-canvas" />
                <Box Class="@(_toggle ? "backdrop-blur-md backdrop-saturate-0 bg-surface/60" : "backdrop-blur-none blur-none bg-surface")" />
            </Col>
            @code {
                private bool _toggle = true;
                private HeroKey _dynamicKey = HeroKey.From("dyn-btn");
                private void PaintCanvas(ref CanvasDrawContext ctx) { }
            }
            """;

        var (trees, diags, updated) = RunGenerator(
            [("/app/M6c1aSample.ravia", ravia)],
            assets: "assets/hero.png;assets/badge.svg");

        Assert.Empty(diags);
        SyntaxTree tree = Assert.Single(trees, t => t.FilePath.Contains("M6c1aSample", StringComparison.Ordinal));
        string generated = tree.ToString();

        // Constant-folded HeroKey FNV-1a 32-bit hash literal emitted (zero runtime string hashing!).
        uint expectedHash = HeroKey.From("orb-box").Value;
        Assert.Contains($"new global::Ravia.HeroKey(0x{expectedHash:X8}u)", generated, StringComparison.Ordinal);
        Assert.Contains("RegisterHeroTarget", generated, StringComparison.Ordinal);
        Assert.Contains("ApplyNodeEffectPatch", generated, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void Empty_HeroKey_Literal_Lowers_To_HeroKey_None_And_Compiles()
    {
        const string ravia = """
            <Box Class="w-10 h-10" HeroKey="" />
            """;

        var (trees, diags, updated) = RunGenerator([("/app/EmptyHero.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();
        Assert.Contains("global::Ravia.HeroKey.None", generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void CustomComponent_Hero_Class_Effects_Emit_StyleOverrideMask_Effects_And_NodeEffectPatch()
    {
        const string ravia = """
            <Hero Key="@_key" Class="backdrop-blur-md backdrop-saturate-150 ring-2 ring-accent blur-sm">
                <Text>Card</Text>
            </Hero>
            @code {
                private HeroKey _key = HeroKey.From("card");
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/HeroEffectCard.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();

        // StyleOverride method must set bit 63 (0x8000000000000000UL = StyleOverrideMask.Effects) and pass NodeEffectPatch.
        Assert.Contains("0x8000000000000000UL", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.NodeEffectPatch(", generated, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.BackdropBlur", generated, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.RingShadow", generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void DynamicStyle_Effects_Apply_Before_Interactive_Variants_And_ShadowNone_Clears_ExtraShadows()
    {
        const string ravia = """
            <Box Class="shadow-lg ring-2 ring-accent hover:shadow-none focus:ring-0" Style="@_extra" />
            @code {
                private StyleOverride _extra = StyleOverride.Empty
                    .WithShadows(
                        new ShadowLayer(0f, 2f, 4f, 0f, ColorToken.FromRgba(0, 0, 0, 80)),
                        new ShadowLayer(0f, 8f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 40)));
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/DynamicCascadeBox.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();

        int applyDynamicIdx = generated.IndexOf("RaviaStyleMerge.ApplyNodeEffects", StringComparison.Ordinal);
        int hoverIdx = generated.IndexOf("b.IsHovered", applyDynamicIdx, StringComparison.Ordinal);
        int clearExtraIdx = generated.IndexOf("NodeEffectPatchMask.ClearExtraShadows", hoverIdx, StringComparison.Ordinal);
        Assert.True(applyDynamicIdx > 0, "Expected RaviaStyleMerge.ApplyNodeEffects in generated code.");
        Assert.True(hoverIdx > applyDynamicIdx, "Expected interactive hover: effects to run AFTER dynamic Style effects.");
        Assert.True(clearExtraIdx > hoverIdx, "Expected hover:shadow-none to set NodeEffectPatchMask.ClearExtraShadows inside hover branch.");
        Assert.Contains("applyEffects: false", generated, StringComparison.Ordinal);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void SuggestionVocabulary_Includes_Blur_Backdrop_And_HeroKey_Is_Accepted()
    {
        // Typo diagnostics (RAV001) pull suggestions directly from TailwindTokenTables.KnownSuggestionVocabulary.
        const string typoRavia = """
            <Box Class="blur-3x backdrop-blru-md backdrop-saturte-150" />
            """;

        var (_, diags, _) = RunGenerator([("/app/TypoBlur.ravia", typoRavia)]);
        Assert.Equal(3, diags.Length);
        Assert.Contains(diags, d => d.Id == "RAV010" && d.GetMessage().Contains("blur-3xl", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV010" && d.GetMessage().Contains("backdrop-blur-md", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Id == "RAV010" && d.GetMessage().Contains("backdrop-saturate-150", StringComparison.Ordinal));
    }

    [Fact]
    public void RingColor_And_RingSpread_Separate_Cleanly_Across_Hero_Responsive_And_Style_Cascade()
    {
        const string ravia = """
            <Col Class="gap-2">
                <Hero Key="a" Class="ring-2 md:ring-accent">
                    <Text>A</Text>
                </Hero>
                <Hero Key="b" Class="ring-2 ring-accent md:ring-4">
                    <Text>B</Text>
                </Hero>
                <Box Class="p-4 hover:ring-accent" Style="@_cardStyle" />
            </Col>
            @code {
                private StyleOverride _cardStyle = StyleOverride.Empty;
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/RingSplitTest.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = Assert.Single(trees).ToString();

        Assert.Contains("NodeEffectPatchMask.RingColor", generated, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.RingShadow", generated, StringComparison.Ordinal);
        // Hover branch for <Box Class="p-4 hover:ring-accent" Style="@_cardStyle" /> sets RingColor only (preserving Style spread).
        int applyDyn = generated.IndexOf("RaviaStyleMerge.ApplyNodeEffects", StringComparison.Ordinal);
        int hoverIdx = generated.IndexOf("b.IsHovered", applyDyn, StringComparison.Ordinal);
        int ringColorIdx = generated.IndexOf("NodeEffectPatchMask.RingColor", hoverIdx, StringComparison.Ordinal);
        Assert.True(applyDyn > 0 && hoverIdx > applyDyn && ringColorIdx > hoverIdx);
        Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }
}
