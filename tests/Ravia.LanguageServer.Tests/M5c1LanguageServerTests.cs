using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M5c1LanguageServerTests
{
    [Fact]
    public async Task OnWheelAndUnlockedMapComponents_ProjectAndDiagnoseCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m5c1_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M5c1LspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "WheelPage.ravia");
            const string pageText = """
                <Canvas OnPaint="Paint" OnWheel="HandleWheel" Class="w-full h-64" />

                @code {
                    private void Paint(ref CanvasDrawContext ctx, float w, float h) { }
                    private void HandleWheel(in UiEvent e) { }
                }
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);

            OpenDocument compDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "WheelComp.ravia")),
                1,
                "<Canvas OnWh");
            LspCompletionList list = await CompletionHandler.HandleAsync(compDoc, new LspPosition(0, 12), workspace, CancellationToken.None);
            Assert.Contains(list.Items!, static i => i.Label == "OnWheel");

            // MapView / MapMarker are no longer flagged with RAV005.
            OpenDocument mapDoc = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "MapProbe.ravia")),
                1,
                "<MapView><MapMarker /></MapView>");
            List<LspDiagnostic> mapDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(mapDoc, workspace, CancellationToken.None);
            Assert.DoesNotContain(mapDiags, static d => d.Code == "RAV005");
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
