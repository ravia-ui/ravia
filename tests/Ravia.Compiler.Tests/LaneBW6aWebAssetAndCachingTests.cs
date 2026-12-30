using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW6aWebAssetAndCachingTests
{
    // Must-Fail Matrix Row #3
    [Fact]
    public void WebCssAndAssetSteps_StayCachedOnUnrelatedCodeAndTextEdits()
    {
        const string markupV1 = """
            <Col Class="p-4 gap-3 bg-surface">
                <Text Class="text-sm">Hello v1</Text>
            </Col>
            @code {
                private int _v = 1;
            }
            """;

        const string markupV2TextAndCodeEdit = """
            <Col Class="p-4 gap-3 bg-surface">
                <Text Class="text-sm">Hello v2 changed text</Text>
            </Col>
            @code {
                private int _v = 2;
                private int Helper() => _v + 1;
            }
            """;

        const string markupV3NewClassToken = """
            <Col Class="p-4 gap-6 bg-surface">
                <Text Class="text-sm">Hello v2 changed text</Text>
            </Col>
            @code {
                private int _v = 2;
                private int Helper() => _v + 1;
            }
            """;

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(LaneBW6aWebCssEmitterTests.FullRaviaWebStubCs)]);

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "CacheTestApp",
            ["build_property._RaviaPackageId"] = "CacheTestApp",
            ["build_property._RaviaAssetManifest"] = "assets/logo.svg",
        };

        var optionsProvider = new LaneBW6aWebCssEmitterTests.DictOptionsProvider(opts);
        var generator = new RaviaRazorGenerator();
        var text1 = new LaneBW6aWebCssEmitterTests.InMemoryAdditionalText("Page.ravia", markupV1);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(text1),
            optionsProvider: optionsProvider,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

        // Run 1: initial generation.
        driver = driver.RunGenerators(compilation);
        GeneratorRunResult run1 = driver.GetRunResult().Results[0];
        Assert.Contains(run1.GeneratedSources, static s => s.HintName == "RaviaWebGeneratedCss.g.cs");
        Assert.Contains(run1.GeneratedSources, static s => s.HintName == "RaviaWebAssetsBootstrap.g.cs");

        // Run 2: edit @code and <Text> content only (no Class or Asset change) -> BOTH steps must be Cached/Unchanged!
        var text2 = new LaneBW6aWebCssEmitterTests.InMemoryAdditionalText("Page.ravia", markupV2TextAndCodeEdit);
        driver = driver.ReplaceAdditionalText(text1, text2);
        driver = driver.RunGenerators(compilation);
        GeneratorRunResult run2 = driver.GetRunResult().Results[0];

        AssertStepNotModified(run2, "RaviaWebCssEmit");
        AssertStepNotModified(run2, "RaviaWebAssetEmit");

        // Run 3: add a new Class token (gap-6) -> RaviaWebCssEmit re-runs (Modified), RaviaWebAssetEmit stays Cached/Unchanged!
        var text3 = new LaneBW6aWebCssEmitterTests.InMemoryAdditionalText("Page.ravia", markupV3NewClassToken);
        driver = driver.ReplaceAdditionalText(text2, text3);
        driver = driver.RunGenerators(compilation);
        GeneratorRunResult run3 = driver.GetRunResult().Results[0];

        AssertStepModified(run3, "RaviaWebCssEmit");
        AssertStepNotModified(run3, "RaviaWebAssetEmit");

        SyntaxTree cssTree = run3.GeneratedSources.Single(static s => s.HintName == "RaviaWebGeneratedCss.g.cs").SyntaxTree;
        string updatedCss = LaneBW6aWebCssEmitterTests.ExtractStylesheetText(cssTree);
        Assert.Contains(".gap-6 { gap: 24px; }", updatedCss, StringComparison.Ordinal);
    }

    // Must-Fail Matrix Row #4 (Compiler half)
    [Fact]
    public void AssetBootstrap_EmitsLocalAndExternalPackagesAndImageIconParity()
    {
        const string externalPkgLibCs = """
            [assembly: global::Ravia.RaviaAssetPackage("ExtPkg", typeof(global::ExtPkgAnchor), new string[] { "assets/hero.png", "assets/ic_star.svg" })]
            public sealed class ExtPkgAnchor { }
            """;

        CSharpCompilation extLibCompilation = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(externalPkgLibCs)]);
        MetadataReference extLibRef = extLibCompilation.ToMetadataReference();

        const string linkStubCs = """
            namespace Ravia.Navigation
            {
                public sealed class Link : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public string To { get; set; } = "";
                    [global::Ravia.Parameter] public string? Text { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b) { }
                }
            }
            """;

        const string markup = """
            @using Ravia.Navigation
            <Col Class="p-4 gap-3">
                <Image Src="asset://assets/local.png" Alt="Local logo" Class="w-8 h-8" />
                <Image Src="asset://ExtPkg/assets/hero.png" AriaLabel="External hero" Class="w-full" />
                <SvgImage Svg="<svg viewBox='0 0 16 16'></svg>" Alt="Inline vector" Class="w-6 h-6" />
                <Icon Src="asset://ExtPkg/assets/ic_star.svg" AriaLabel="Star icon" TestId="star-ic" Class="w-5 h-5" />
                <Icon Path="M12 2L19 21L12 17L5 21Z" AriaLabel="Arrow icon" TestId="arrow-ic" Class="w-5 h-5" />
                <Icon Src="@_dynamicIcon" AriaLabel="Dynamic icon" TestId="dyn-ic" Class="w-5 h-5" />
                <Link To="/home" Text="Home" Class="px-3 py-1 rounded-lg" />
            </Col>
            @code {
                private RaviaIconAsset? _dynamicIcon;
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaAssetManifest"] = "assets/local.png",
        };

        (GeneratorDriverRunResult res, Compilation comp) = LaneBW6aWebCssEmitterTests.RunWebGenerator(
            [("AssetShowcase.ravia", markup)],
            referenceRaviaWeb: true,
            extraOptions: opts,
            extraCSharpSources: [linkStubCs],
            extraReferences: [extLibRef]);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string bootstrapCs = res.GeneratedTrees
            .Single(static t => t.FilePath.Contains("RaviaWebAssetsBootstrap", StringComparison.Ordinal))
            .ToString();

        // Local package uses typeof(__RaviaWebAssetsBootstrap).Assembly (no CS1031 typeof().Assembly!).
        Assert.Contains("typeof(__RaviaWebAssetsBootstrap).Assembly", bootstrapCs, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof().Assembly", bootstrapCs, StringComparison.Ordinal);
        // External package uses its explicit anchor type.
        Assert.Contains("typeof(global::ExtPkgAnchor).Assembly", bootstrapCs, StringComparison.Ordinal);
        Assert.Contains("\"ExtPkg\"", bootstrapCs, StringComparison.Ordinal);
        Assert.Contains("\"TestWebApp\"", bootstrapCs, StringComparison.Ordinal);

        string compCs = res.GeneratedTrees
            .Single(static t => t.FilePath.Contains("AssetShowcase", StringComparison.Ordinal))
            .ToString();

        // Compile-time asset:// URL resolution + Icon parity + single-hop child class hint.
        Assert.Contains("\"_content/TestWebApp/assets/local.png\"", compCs, StringComparison.Ordinal);
        Assert.Contains("\"_content/ExtPkg/assets/hero.png\"", compCs, StringComparison.Ordinal);
        Assert.Contains("b.IconSrc(", compCs, StringComparison.Ordinal);
        Assert.Contains("\"_content/ExtPkg/assets/ic_star.svg\"u8", compCs, StringComparison.Ordinal);
        Assert.Contains("b.IconPath(", compCs, StringComparison.Ordinal);
        Assert.Contains("b.IconAsset(", compCs, StringComparison.Ordinal);
        Assert.Contains("\"Star icon\"", compCs, StringComparison.Ordinal);
        Assert.Contains("\"star-ic\"", compCs, StringComparison.Ordinal);
        Assert.Contains("b.SetNextChildClassHint(\"px-3 py-1 rounded-lg\"u8);", compCs, StringComparison.Ordinal);
    }

    // Round 1 Regression (Fix #7 & Fix #9): keyed event bindings on <Icon>/<Image> + unsafe literal scheme rejection.
    [Fact]
    public void WebIconAndImage_EmitKeyedEventBindings_AndRejectUnsafeLiteralSchemes()
    {
        const string markup = """
            <Col Class="p-2">
                @for (int i = 0; i < 2; i++)
                {
                    <Icon @key="i" Path="M0 0L10 10" OnClick="@(() => Pick(i))" Class="w-4 h-4" />
                    <Image @key="i" Src="javascript:alert(1)" OnClick="@(() => Pick(i))" Class="w-8 h-8" />
                }
            </Col>
            @code {
                private int _picked;
                private void Pick(int idx) => _picked = idx;
            }
            """;

        (GeneratorDriverRunResult res, Compilation comp) = LaneBW6aWebCssEmitterTests.RunWebGenerator(
            [("KeyedMedia.ravia", markup)],
            referenceRaviaWeb: true);

        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string compCs = res.GeneratedTrees
            .Single(static t => t.FilePath.Contains("KeyedMedia", StringComparison.Ordinal))
            .ToString();

        int renderWebIdx = compCs.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        Assert.True(renderWebIdx >= 0);
        string webSection = compCs.Substring(renderWebIdx);

        // Both <Icon> and <Image> emit b.BindKeyedEvent inside scoped __wk blocks.
        int firstBind = webSection.IndexOf("b.BindKeyedEvent(", StringComparison.Ordinal);
        int secondBind = firstBind >= 0 ? webSection.IndexOf("b.BindKeyedEvent(", firstBind + 1, StringComparison.Ordinal) : -1;
        Assert.True(firstBind >= 0 && secondBind > firstBind, "Expected b.BindKeyedEvent for both <Icon> and <Image>.");

        // Unsafe literal javascript: URL must be neutralized in RenderWeb.
        Assert.DoesNotContain("javascript:alert(1)", webSection, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssetBootstrap_PackageWithBothAssetsAndFonts_MergesAnchorAndEntries()
    {
        // External package declaring BOTH [assembly: RaviaAssetPackage] and [assembly: RaviaFontPackage].
        const string dualExtPkgCs = """
            [assembly: global::Ravia.RaviaAssetPackage("DualExtPkg", typeof(global::DualExtAnchor), new string[] { "assets/banner.png" })]
            [assembly: global::Ravia.RaviaFontPackage("DualExtPkg", typeof(global::DualExtAnchor), new string[] { "BrandSans|fonts/BrandSans.ttf" })]
            public sealed class DualExtAnchor { }
            """;

        CSharpCompilation dualExtComp = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(dualExtPkgCs)]);
        MetadataReference dualExtRef = dualExtComp.ToMetadataReference();

        const string markup = """
            <Col Class="p-4">
                <Image Src="asset://assets/local.png" Alt="Local" Class="w-8 h-8" />
                <Image Src="asset://DualExtPkg/assets/banner.png" Alt="Banner" Class="w-full" />
            </Col>
            """;

        // Current project carries BOTH _RaviaAssetManifest (empty AnchorTypeName) and _RaviaFontManifest (non-empty AnchorTypeName),
        // exercising the merge path in WebAssetBootstrapEmitter.Emit where a FontPackageEntry populates an existing slot's AnchorTypeName.
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaAssetManifest"] = "assets/local.png",
            ["build_property._RaviaFontManifest"] = "Inter=fonts/Inter-Regular.ttf",
        };

        (GeneratorDriverRunResult res, Compilation comp) = LaneBW6aWebCssEmitterTests.RunWebGenerator(
            [("DualAssetFontPage.ravia", markup)],
            referenceRaviaWeb: true,
            extraOptions: opts,
            extraReferences: [dualExtRef]);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string bootstrapCs = res.GeneratedTrees
            .Single(static t => t.FilePath.Contains("RaviaWebAssetsBootstrap", StringComparison.Ordinal))
            .ToString();

        // Current project merges its local asset and local font into one registration.
        Assert.Contains(
            "RegisterPackage(\"TestWebApp\", typeof(__RaviaWebAssetsBootstrap).Assembly, \"assets/local.png\", \"fonts/Inter-Regular.ttf\");",
            bootstrapCs,
            StringComparison.Ordinal);

        // External package merges both its asset and its font under its explicit anchor type.
        Assert.Contains(
            "RegisterPackage(\"DualExtPkg\", typeof(global::DualExtAnchor).Assembly, \"assets/banner.png\", \"fonts/BrandSans.ttf\");",
            bootstrapCs,
            StringComparison.Ordinal);

        // Direct unit check for an external AssetPackageEntry with empty AnchorTypeName merged with a FontPackageEntry supplying an anchor type.
        var assetEntry = new Ravia.Compiler.Assets.AssetPackageEntry(
            "MergedExt",
            string.Empty,
            isCurrentProject: false,
            Ravia.Compiler.Parsing.EquatableArray<string>.FromList(["assets/icon.svg"]));
        var fontEntry = new Ravia.Compiler.Assets.FontPackageEntry(
            "MergedExt",
            "global::MergedFontAnchor",
            isCurrentProject: false,
            Ravia.Compiler.Parsing.EquatableArray<Ravia.Compiler.Assets.FontManifestEntry>.FromList(
                [new Ravia.Compiler.Assets.FontManifestEntry("Mono", "fonts/Mono.ttf")]));

        string? directBootstrap = Ravia.Compiler.WebCss.WebAssetBootstrapEmitter.Emit(
            "MyApp",
            new Ravia.Compiler.Assets.AssetPackageTable(
                Ravia.Compiler.Parsing.EquatableArray<string>.Empty,
                Ravia.Compiler.Parsing.EquatableArray<Ravia.Compiler.Assets.AssetPackageEntry>.FromList([assetEntry])),
            new Ravia.Compiler.Assets.FontPackageTable(
                Ravia.Compiler.Parsing.EquatableArray<Ravia.Compiler.Assets.FontPackageEntry>.FromList([fontEntry])));

        Assert.NotNull(directBootstrap);
        Assert.Contains(
            "RegisterPackage(\"MergedExt\", typeof(global::MergedFontAnchor).Assembly, \"assets/icon.svg\", \"fonts/Mono.ttf\");",
            directBootstrap!,
            StringComparison.Ordinal);
    }

    private static void AssertStepNotModified(GeneratorRunResult runResult, string stepName)
    {
        Assert.True(runResult.TrackedSteps.TryGetValue(stepName, out ImmutableArray<IncrementalGeneratorRunStep> steps), $"Tracked step '{stepName}' missing.");
        Assert.NotEmpty(steps);
        foreach (IncrementalGeneratorRunStep step in steps)
        {
            foreach ((_, IncrementalStepRunReason reason) in step.Outputs)
            {
                Assert.True(
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                    $"Expected '{stepName}' to be Cached/Unchanged, got {reason}.");
            }
        }
    }

    private static void AssertStepModified(GeneratorRunResult runResult, string stepName)
    {
        Assert.True(runResult.TrackedSteps.TryGetValue(stepName, out ImmutableArray<IncrementalGeneratorRunStep> steps), $"Tracked step '{stepName}' missing.");
        Assert.NotEmpty(steps);
        bool sawModified = steps.SelectMany(static s => s.Outputs).Any(static o => o.Reason is IncrementalStepRunReason.Modified or IncrementalStepRunReason.New);
        Assert.True(sawModified, $"Expected '{stepName}' to re-run with Modified/New.");
    }
}
