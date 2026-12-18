using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LaneBW7aFxLspTests
{
    // Must-Fail Matrix Row #6: LSP completions, hover, custom @theme FX colors, and VirtualCSharpProjector for <SystemMaterial>.
    [Fact]
    public async Task M13FxTokensAndSystemMaterial_CompletionsHoverCustomThemeAndProjectionWork()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_b7a_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>B7aLspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(tempDir, "ravia.theme.css"), """
                @theme {
                    --color-brand: #6366f1;
                }
                """);

            string pagePath = Path.Combine(tempDir, "FxPage.ravia");
            const string pageText = """
                <SystemMaterial Material="Sidebar" FallbackColor="surface" Class="p-4 backdrop-glass backdrop-fluted-h shadow-inner-md shadow-inner-brand bg-dither bg-grain-sm animate-shimmer shimmer-brand ring-glow ring-glow-brand hover:animate-shimmer">
                    <Text>FX</Text>
                </SystemMaterial>
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            // 1. Class completions surface all 7 M13 FX families and custom @theme FX color tokens with accurate kinds.
            OpenDocument clsDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "ClsProbe.ravia")),
                1,
                "<Box Class=\"\" />");
            LspCompletionList clsCompletions = await CompletionHandler.HandleAsync(
                clsDoc,
                new LspPosition(0, 12),
                workspace,
                CancellationToken.None);
            Assert.NotNull(clsCompletions.Items);

            LspCompletionItem backdropGlass = Assert.Single(clsCompletions.Items!, static i => i.Label == "backdrop-glass");
            Assert.Equal(LspCompletionItemKind.Value, backdropGlass.Kind);

            Assert.Contains(clsCompletions.Items!, static i => i.Label == "backdrop-fluted");
            Assert.Contains(clsCompletions.Items!, static i => i.Label == "shadow-inner-sm");
            Assert.Contains(clsCompletions.Items!, static i => i.Label == "animate-shimmer");
            Assert.Contains(clsCompletions.Items!, static i => i.Label == "ring-glow");

            LspCompletionItem bgDither = Assert.Single(clsCompletions.Items!, static i => i.Label == "bg-dither");
            Assert.Equal(LspCompletionItemKind.Value, bgDither.Kind);

            LspCompletionItem bgGrain = Assert.Single(clsCompletions.Items!, static i => i.Label == "bg-grain");
            Assert.Equal(LspCompletionItemKind.Value, bgGrain.Kind);

            LspCompletionItem shimmerBrand = Assert.Single(clsCompletions.Items!, static i => i.Label == "shimmer-brand");
            Assert.Equal(LspCompletionItemKind.Color, shimmerBrand.Kind);

            LspCompletionItem shadowInnerBrand = Assert.Single(clsCompletions.Items!, static i => i.Label == "shadow-inner-brand");
            Assert.Equal(LspCompletionItemKind.Color, shadowInnerBrand.Kind);

            LspCompletionItem ringGlowBrand = Assert.Single(clsCompletions.Items!, static i => i.Label == "ring-glow-brand");
            Assert.Equal(LspCompletionItemKind.Color, ringGlowBrand.Kind);

            // 2. Variant prefix completion allows hover:animate-shimmer (NOT stripped by IsBaseOnlyMotionDirective).
            OpenDocument hoverVariantDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "HoverProbe.ravia")),
                1,
                "<Box Class=\"hover:animate-s\" />");
            LspCompletionList hoverCompletions = await CompletionHandler.HandleAsync(
                hoverVariantDoc,
                new LspPosition(0, 27),
                workspace,
                CancellationToken.None);
            Assert.Contains(hoverCompletions.Items!, static i => i.Label == "hover:animate-shimmer");

            // 3. Tag & attribute completion for <SystemMaterial>.
            OpenDocument tagDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "TagProbe.ravia")),
                1,
                "<SystemM");
            LspCompletionList tagCompletions = await CompletionHandler.HandleAsync(
                tagDoc,
                new LspPosition(0, 8),
                workspace,
                CancellationToken.None);
            Assert.Contains(tagCompletions.Items!, static i => i.Label == "SystemMaterial");

            OpenDocument attrDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "AttrProbe.ravia")),
                1,
                "<SystemMaterial  />");
            LspCompletionList attrCompletions = await CompletionHandler.HandleAsync(
                attrDoc,
                new LspPosition(0, 16),
                workspace,
                CancellationToken.None);
            Assert.Contains(attrCompletions.Items!, static i => i.Label == "Material");
            Assert.Contains(attrCompletions.Items!, static i => i.Label == "FallbackColor");

            // 4. Hover docs for M13 FX tokens (including custom @theme FX tokens not shadowed by generic ring-/shadow-/bg-) and <SystemMaterial>.
            int glassIdx = pageText.IndexOf("backdrop-glass", StringComparison.Ordinal);
            LspHover? glassHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc, doc.Positions.GetPosition(glassIdx + 4), workspace, CancellationToken.None);
            Assert.NotNull(glassHover);
            Assert.Contains("Liquid Glass", glassHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int ringBrandIdx = pageText.IndexOf("ring-glow-brand", StringComparison.Ordinal);
            LspHover? ringBrandHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc, doc.Positions.GetPosition(ringBrandIdx + 5), workspace, CancellationToken.None);
            Assert.NotNull(ringBrandHover);
            Assert.Contains("glow", ringBrandHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int shadowBrandIdx = pageText.IndexOf("shadow-inner-brand", StringComparison.Ordinal);
            LspHover? shadowBrandHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc, doc.Positions.GetPosition(shadowBrandIdx + 6), workspace, CancellationToken.None);
            Assert.NotNull(shadowBrandHover);
            Assert.Contains("Inner shadow", shadowBrandHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int ditherIdx = pageText.IndexOf("bg-dither", StringComparison.Ordinal);
            LspHover? ditherHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc, doc.Positions.GetPosition(ditherIdx + 3), workspace, CancellationToken.None);
            Assert.NotNull(ditherHover);
            Assert.Contains("dither", ditherHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int sysMatIdx = pageText.IndexOf("SystemMaterial", StringComparison.Ordinal);
            LspHover? sysMatHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc, doc.Positions.GetPosition(sysMatIdx + 3), workspace, CancellationToken.None);
            Assert.NotNull(sysMatHover);
            Assert.Contains("SystemMaterial", sysMatHover!.Contents.Value, StringComparison.Ordinal);
        }
        finally
        {
            ProjectDiscovery.Invalidate();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void VirtualCSharpProjector_SystemMaterial_ProjectsDynamicExpressionsOnly()
    {
        const string source = """
            <Col>
                <SystemMaterial Material="Sidebar" FallbackColor="surface" Class="p-4">
                    <Text>Literal</Text>
                </SystemMaterial>
                <SystemMaterial Material="@_mat" FallbackColor="@_fallback" Class="p-4">
                    <Text>Dynamic</Text>
                </SystemMaterial>
            </Col>

            @code {
                private Ravia.Bridge.WindowMaterial _mat = Ravia.Bridge.WindowMaterial.Sidebar;
                private Ravia.ColorToken _fallback = Ravia.ColorToken.FromTheme(Ravia.ThemeColorId.Surface);
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/tmp/B7a/Proj.ravia", source, "B7a", "/tmp/B7a");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains("global::Ravia.Bridge.WindowMaterial __sm", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("= (_mat);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ColorToken __smf", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("= (_fallback);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("= (Sidebar);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("= (surface);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(SystemMaterial)", projected.ProjectedCode, StringComparison.Ordinal);
    }
}
