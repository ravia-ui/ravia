using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M5b2LanguageServerTests
{
    [Fact]
    public async Task TransitionLayout_CompletionHoverAndRav037DiagnosticsWork()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m5b2_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M5b2LspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "FlipPage.ravia");
            const string pageText = """
                <Col Class="gap-2">
                    @foreach (int id in _ids)
                    {
                        <Box @key="id" Class="transition-layout duration-200 ease-out p-2">
                            <Text>@id</Text>
                        </Box>
                    }
                </Col>

                @code {
                    private readonly int[] _ids = [1, 2, 3];
                }
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);
            Assert.DoesNotContain(diags, static d => d.Code == "RAV037");

            int tokIdx = pageText.IndexOf("transition-layout", StringComparison.Ordinal);
            LspHover? hover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(tokIdx + 4), workspace, CancellationToken.None);
            Assert.NotNull(hover);
            Assert.Contains("FLIP", hover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            OpenDocument compDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "CompProbe.ravia")),
                1,
                "<Box Class=\"transition-l\" />");
            LspCompletionList list = await CompletionHandler.HandleAsync(compDoc, new LspPosition(0, 24), workspace, CancellationToken.None);
            Assert.Contains(list.Items!, static i => i.Label == "transition-layout");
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
