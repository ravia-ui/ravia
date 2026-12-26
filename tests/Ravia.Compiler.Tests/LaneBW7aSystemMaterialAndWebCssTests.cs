using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW7aSystemMaterialAndWebCssTests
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

    private sealed class WebOptionsProvider(string rootNamespace, string projectDir, string? packageId = null) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.PackageId"] = packageId ?? rootNamespace,
            ["build_property.RaviaEmitWeb"] = "true",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static string BuildWebStubSource(bool includeSystemMaterialApi)
    {
        string smMethods = includeSystemMaterialApi
            ? """
                public int OpenSystemMaterial(global::Ravia.Bridge.WindowMaterial material, global::System.ReadOnlySpan<byte> fallbackCssColor, uint componentId, uint stableKey, global::System.ReadOnlySpan<byte> cssClass, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = global::Ravia.InteractionFlags.None, string? ariaLabel = null, string? testId = null) => 0;
                public int OpenSystemMaterial(global::Ravia.Bridge.WindowMaterial material, global::Ravia.ColorToken fallbackColor, uint componentId, uint stableKey, global::System.ReadOnlySpan<byte> cssClass, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = global::Ravia.InteractionFlags.None, string? ariaLabel = null, string? testId = null) => 0;
                public void CloseSystemMaterial() { }
            """
            : string.Empty;

        return $$"""
            namespace Ravia.Web
            {
                public enum WebNodeKind { Box = 0, Row = 1, Col = 2, Text = 3, Button = 4 }
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string packageId, global::System.Func<string> provider) { }
                }
                public ref struct WebTreeBuilder
                {
                    public int OpenElement(WebNodeKind kind, uint componentId, uint stableKey, global::System.ReadOnlySpan<byte> cssClass, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = global::Ravia.InteractionFlags.None, string? ariaLabel = null, string? testId = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint componentId, uint stableKey, global::System.ReadOnlySpan<byte> cssClass, global::System.ReadOnlySpan<byte> text, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = global::Ravia.InteractionFlags.None, string? ariaLabel = null, string? testId = null) { }
                    public void TextSpan(uint componentId, uint stableKey, global::System.ReadOnlySpan<byte> text) { }
                    {{smMethods}}
                }
            }
            """;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunWebGenerator(
        (string Path, string Content)[] additionalFiles,
        bool includeSystemMaterialApi = true)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(
            [CSharpSyntaxTree.ParseText(BuildWebStubSource(includeSystemMaterialApi), parseOpts)])
            .AddReferences(MetadataReference.CreateFromFile(typeof(Ravia.Bridge.WindowMaterial).Assembly.Location));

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
            optionsProvider: new WebOptionsProvider("TestWebApp", "/app"));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult().GeneratedTrees, genDiags, (CSharpCompilation)updatedComp);
    }

    private static string ReadGeneratedStylesheet(CSharpCompilation updated)
    {
        using var ms = new MemoryStream();
        var emit = updated.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        Assembly asm = Assembly.Load(ms.ToArray());
        Type cssType = asm.GetType("TestWebApp.RaviaWebGeneratedCss")!;
        return (string)cssType.GetProperty("Stylesheet")!.GetValue(null)!;
    }

    // Must-Fail Matrix Row #4
    [Fact]
    public void SystemMaterial_NativeAndWebLowering_MatchesRuntimeContractAndFallback()
    {
        const string themeJson = """
            {
              "colors": {
                "brand": { "light": "#0284C7", "dark": "#38BDF8" }
              }
            }
            """;

        const string ravia = """
            <SystemMaterial Material="Sidebar" FallbackColor="brand" Class="p-4 gap-4 dir-rtl hover:ring-glow-accent" TestId="sm-main">
                <Text Class="text-sm text-primary">Inside vibrancy</Text>
            </SystemMaterial>
            """;

        // 1. Full WebTreeBuilder (HasSystemMaterialApi = true)
        var (trees, diags, updated) = RunWebGenerator(
            [("/app/ravia.theme.json", themeJson), ("/app/SmPanel.ravia", ravia)],
            includeSystemMaterialApi: true);
        Assert.Empty(diags);

        string generated = trees.Single(t => t.FilePath.EndsWith("SmPanel.ravia.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("b.OpenSystemMaterial(", generated, StringComparison.Ordinal);
        Assert.Contains("b.CloseSystemMaterial();", generated, StringComparison.Ordinal);
        Assert.Contains("b.PushDirection(global::Ravia.TextDirection.Rtl)", generated, StringComparison.Ordinal);
        Assert.Contains("\"var(--ravia-custom-brand)\"u8", generated, StringComparison.Ordinal);

        using (var ms = new MemoryStream())
        {
            var emit = updated.Emit(ms);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        }

        // 2. Minimal WebTreeBuilder stub without OpenSystemMaterial -> falls back cleanly to OpenElement(WebNodeKind.Box, ...)
        var (stubTrees, stubDiags, stubUpdated) = RunWebGenerator(
            [("/app/ravia.theme.json", themeJson), ("/app/SmPanel.ravia", ravia)],
            includeSystemMaterialApi: false);
        Assert.Empty(stubDiags);

        string stubGenerated = stubTrees.Single(t => t.FilePath.EndsWith("SmPanel.ravia.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("ravia-system-material ravia-material-sidebar", stubGenerated, StringComparison.Ordinal);
        Assert.Contains("b.OpenElement(global::Ravia.Web.WebNodeKind.Box", stubGenerated, StringComparison.Ordinal);
        using (var ms = new MemoryStream())
        {
            var emit = stubUpdated.Emit(ms);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        }
    }

    // Must-Fail Matrix Row #5
    [Fact]
    public void WebCss_ComposableLayersReducedMediaQueriesAndBackdropReset_DeterministicAndCspSafe()
    {
        // 1. Non-FX component MUST NOT emit @keyframes ravia-shimmer or an @layer ravia-a11y { ... } rule block.
        var (_, plainDiags, plainUpdated) = RunWebGenerator([("/app/Plain.ravia", "<Box Class=\"p-4 bg-surface\"><Text>Plain</Text></Box>")]);
        Assert.Empty(plainDiags);
        string plainCss = ReadGeneratedStylesheet(plainUpdated);
        Assert.DoesNotContain("@keyframes ravia-shimmer", plainCss, StringComparison.Ordinal);
        Assert.DoesNotContain("@layer ravia-a11y {", plainCss, StringComparison.Ordinal);

        // 2. Full visual-FX component -> verify 4-layer background-image, 5-channel box-shadow, rank ordering, CSP safety, and @layer ravia-a11y.
        const string fxRavia = """
            <Col Class="p-4 bg-surface/60 bg-accent backdrop-glass hover:backdrop-glass-lg backdrop-blur-xl hover:backdrop-blur-none md:backdrop-glass-none md:backdrop-fluted-h shadow-inner-md shadow-inner-black/40 bg-dither bg-grain-sm bg-gradient-to-r from-accent to-surface animate-shimmer shimmer-white/40 ring-glow ring-glow-accent">
                <Box Class="backdrop-fluted-h backdrop-fluted-none animate-none animate-shimmer-none bg-grain-none" />
            </Col>
            """;

        var (_, fxDiags, fxUpdated) = RunWebGenerator([("/app/FxCss.ravia", fxRavia)]);
        Assert.Empty(fxDiags);
        string css = ReadGeneratedStylesheet(fxUpdated);

        // Strict CSP: zero data: URIs anywhere in generated CSS.
        Assert.DoesNotContain("data:", css, StringComparison.OrdinalIgnoreCase);

        // Unified state-outer/breakpoint-inner layer order declares ravia-a11y strictly last after ravia-disabled.
        int xlIdx = css.IndexOf("ravia-xl", StringComparison.Ordinal);
        int disabledIdx = css.IndexOf("ravia-disabled", StringComparison.Ordinal);
        int a11yDeclIdx = css.IndexOf(", ravia-a11y;", StringComparison.Ordinal);
        Assert.True(xlIdx >= 0 && disabledIdx > xlIdx && a11yDeclIdx > disabledIdx, "ravia-a11y must be declared strictly last after ravia-disabled.");

        // 4-layer background-image composition (strictly 4 entries; grain uses single repeating-radial-gradient).
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", css, StringComparison.Ordinal);
        Assert.Contains("background-size: var(--ravia-bg-shimmer-size, auto), auto, auto, auto;", css, StringComparison.Ordinal);
        Assert.Contains("@keyframes ravia-shimmer { 0% { background-position: 200% 0, 0 0, 0 0, 0 0; } 100% { background-position: -200% 0, 0 0, 0 0, 0 0; } }", css, StringComparison.Ordinal);

        // 5-channel box-shadow composition.
        Assert.Contains("var(--ravia-ring-val, 0 0 #0000), var(--ravia-ring-glow-val, 0 0 #0000), var(--ravia-shadow-val, 0 0 #0000), var(--ravia-inner-shadow-val, 0 0 #0000), var(--ravia-glass-rim-val, 0 0 #0000)", css, StringComparison.Ordinal);

        // backdrop-blur-xl is in ravia-r1 (overrides backdrop-glass in ravia-r0).
        int glassIdx = css.IndexOf(".backdrop-glass {", StringComparison.Ordinal);
        int blurIdx = css.IndexOf(".backdrop-blur-xl {", StringComparison.Ordinal);
        Assert.True(glassIdx >= 0 && blurIdx > glassIdx, "backdrop-blur-xl must appear in a higher cascade layer than backdrop-glass.");

        // backdrop-blur-none resets blur, sat, contrast, rim, fluted, and glass fallback bg (fixing VisualsAndLayout dead branch).
        Assert.Contains("backdrop-blur-none:hover { --ravia-bd-blur: 0px; --ravia-bd-sat: 1; --ravia-bd-contrast: 1; --ravia-glass-rim-val: 0 0 #0000; --ravia-bg-fluted: linear-gradient(transparent, transparent); --ravia-glass-fallback-bg: initial; backdrop-filter: none;", css, StringComparison.Ordinal);

        // animate-none clears --ravia-bg-shimmer alongside animation: none.
        Assert.Contains(".animate-none { --ravia-bg-shimmer: linear-gradient(transparent, transparent); --ravia-bg-shimmer-size: auto; animation: none;", css, StringComparison.Ordinal);

        // Opaque bg-accent emits --ravia-bg-solid: var(--ravia-accent); translucent bg-surface/60 emits --ravia-bg-solid: initial; (FxFallbackPolicy parity), with zero !important in @layer ravia-a11y.
        Assert.Contains(".bg-surface\\/60 { background-color: color-mix(in srgb, var(--ravia-surface) 60%, transparent); --ravia-bg-current: color-mix(in srgb, var(--ravia-surface) 60%, transparent); --ravia-bg-solid: initial; }", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-solid: var(--ravia-accent);", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-a11y {", css, StringComparison.Ordinal);
        Assert.Contains("@media (prefers-reduced-motion: reduce)", css, StringComparison.Ordinal);
        Assert.Contains("@media (prefers-reduced-transparency: reduce)", css, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-reduced-transparency=\"1\"]", css, StringComparison.Ordinal);
        Assert.Contains("background-color: var(--ravia-glass-fallback-bg, var(--ravia-bg-current));", css, StringComparison.Ordinal);
        Assert.DoesNotContain("!important", css, StringComparison.Ordinal);

        // Determinism check: second run yields byte-identical stylesheet.
        var (_, fxDiags2, fxUpdated2) = RunWebGenerator([("/app/FxCss.ravia", fxRavia)]);
        Assert.Empty(fxDiags2);
        Assert.Equal(css, ReadGeneratedStylesheet(fxUpdated2));

        // Round 1 Regression: @layer ravia-a11y preserves :hover pseudo-classes and wraps responsive breakpoints in @media (min-width: ...).
        int a11yStart = css.IndexOf("@layer ravia-a11y {", StringComparison.Ordinal);
        string a11yBlock = css.Substring(a11yStart);
        Assert.Contains(".hover\\:backdrop-glass-lg:hover", a11yBlock, StringComparison.Ordinal);
        Assert.Contains("@media (prefers-reduced-transparency: reduce) and (min-width: 768px)", a11yBlock, StringComparison.Ordinal);
        Assert.Contains(".md\\:backdrop-fluted-h", a11yBlock, StringComparison.Ordinal);
        Assert.DoesNotContain(".hover\\:backdrop-glass-lg {", a11yBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void Round1Regressions_GradientClearSafety_SystemMaterialBgSolid_DitherRank_AndGestureRegistration()
    {
        // 1. Gradient + animate-none / backdrop-blur-none / backdrop-glass-none ALWAYS use the composed 4-layer
        //    background-image contract so clear rules reset only their own layer while preserving --ravia-bg-grad
        //    (and composing cleanly with M16 stylesheets and precompiled Razor libraries).
        const string gradClearRavia = """
            <Col Class="bg-gradient-to-r from-accent to-surface animate-none backdrop-blur-none backdrop-glass-none bg-dither bg-dither-none" />
            """;
        var (_, gradDiags, gradUpdated) = RunWebGenerator([("/app/GradClear.ravia", gradClearRavia)]);
        Assert.Empty(gradDiags);
        string gradCss = ReadGeneratedStylesheet(gradUpdated);
        Assert.Contains(".bg-gradient-to-r { --ravia-bg-grad: linear-gradient(90deg,", gradCss, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", gradCss, StringComparison.Ordinal);
        Assert.Contains(".animate-none { --ravia-bg-shimmer: linear-gradient(transparent, transparent); --ravia-bg-shimmer-size: auto; animation: none; background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", gradCss, StringComparison.Ordinal);
        Assert.Contains(".backdrop-blur-none { --ravia-bd-blur: 0px; --ravia-bd-sat: 1; --ravia-bd-contrast: 1; --ravia-glass-rim-val: 0 0 #0000; --ravia-bg-fluted: linear-gradient(transparent, transparent); --ravia-glass-fallback-bg: initial; backdrop-filter: none; -webkit-backdrop-filter: none; box-shadow: var(--ravia-ring-val, 0 0 #0000), var(--ravia-ring-glow-val, 0 0 #0000), var(--ravia-shadow-val, 0 0 #0000), var(--ravia-inner-shadow-val, 0 0 #0000), var(--ravia-glass-rim-val, 0 0 #0000); background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", gradCss, StringComparison.Ordinal);

        // bg-dither-none must be in ravia-r1 (strictly after bg-dither in ravia-r0).
        int r1Idx = gradCss.IndexOf("@layer ravia-r1 {", StringComparison.Ordinal);
        int ditherIdx = gradCss.IndexOf(".bg-dither {", StringComparison.Ordinal);
        int ditherNoneIdx = gradCss.IndexOf(".bg-dither-none {", StringComparison.Ordinal);
        Assert.True(ditherIdx >= 0 && r1Idx > ditherIdx && ditherNoneIdx > r1Idx, "bg-dither-none must live in @layer ravia-r1 after bg-dither.");

        // 2. <SystemMaterial Class="bg-accent text-white" OnLongPress="@HandleLongPress"> without backdrop-glass* MUST emit --ravia-bg-solid AND register gestures!
        const string smOnlyRavia = """
            <SystemMaterial Material="Sidebar" FallbackColor="surface" Class="bg-accent text-white" OnLongPress="@HandleLongPress">
                <Text>Action</Text>
            </SystemMaterial>
            @code {
                private void HandleLongPress() { }
            }
            """;
        var (smTrees, smDiags, smUpdated) = RunWebGenerator([("/app/SmOnly.ravia", smOnlyRavia)]);
        Assert.Empty(smDiags);
        string smCss = ReadGeneratedStylesheet(smUpdated);
        Assert.Contains("--ravia-bg-solid: var(--ravia-accent);", smCss, StringComparison.Ordinal);

        string smGenCs = smTrees.Single(t => t.FilePath.EndsWith("SmOnly.ravia.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("b.RegisterGestureTarget(", smGenCs, StringComparison.Ordinal);
    }
}
