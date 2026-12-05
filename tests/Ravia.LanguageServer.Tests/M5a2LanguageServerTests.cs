using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M5a2LanguageServerTests
{
    [Fact]
    public async Task M5a2Primitives_ZeroDiagnostics_AndSvgImageGradientRotateCompletionsAndHoverWork()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m5a2_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M5a2LspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "VisualsPage.ravia");
            const string pageText = """
                <Col Class="p-4 gap-3">
                    <Box Class="w-[210px] aspect-[21/9] bg-gradient-to-r from-accent to-transparent rotate-12 -scale-x-100" />
                    <SvgImage Svg="<svg viewBox='0 0 16 16'/>" Class="w-16 h-16" FocalX="0.5" Zoom="1.5" />
                </Col>
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);

            // Hover over bg-gradient-to-r, rotate-12, aspect-[21/9].
            int gradIdx = pageText.IndexOf("bg-gradient-to-r", StringComparison.Ordinal);
            LspHover? gradHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(gradIdx + 4), workspace, CancellationToken.None);
            Assert.NotNull(gradHover);
            Assert.Contains("gradient", gradHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int rotIdx = pageText.IndexOf("rotate-12", StringComparison.Ordinal);
            LspHover? rotHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(rotIdx + 2), workspace, CancellationToken.None);
            Assert.NotNull(rotHover);
            Assert.Contains("rotation", rotHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            int arIdx = pageText.IndexOf("aspect-[21/9]", StringComparison.Ordinal);
            LspHover? arHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(arIdx + 3), workspace, CancellationToken.None);
            Assert.NotNull(arHover);
            Assert.Contains("aspect", arHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            // Tag completion for "<Svg" surfaces SvgImage.
            OpenDocument tagDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "TagProbe.ravia")), 1, "<Svg");
            LspCompletionList svgTagCompletions = await CompletionHandler.HandleAsync(tagDoc, new LspPosition(0, 4), workspace, CancellationToken.None);
            Assert.Contains(svgTagCompletions.Items!, static i => i.Label == "SvgImage");

            // Attribute completion inside <SvgImage  /> surfaces Svg, CacheKey, FocalX, Zoom, Crop.
            OpenDocument attrDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "AttrProbe.ravia")), 1, "<SvgImage  />");
            LspCompletionList svgAttrCompletions = await CompletionHandler.HandleAsync(attrDoc, new LspPosition(0, 10), workspace, CancellationToken.None);
            Assert.Contains(svgAttrCompletions.Items!, static i => i.Label == "Svg");
            Assert.Contains(svgAttrCompletions.Items!, static i => i.Label == "CacheKey");
            Assert.Contains(svgAttrCompletions.Items!, static i => i.Label == "FocalX");
            Assert.Contains(svgAttrCompletions.Items!, static i => i.Label == "Crop");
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
}
