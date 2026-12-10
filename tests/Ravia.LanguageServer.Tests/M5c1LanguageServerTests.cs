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

    [Fact]
    public async Task Alpha3ScrollControllerAndVirtualizeEnsureVisible_ProjectDiagnoseAndCompleteCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_alpha3_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Alpha3LspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "FilmstripPage.ravia");
            const string pageText = """
                @using System.Collections.Generic

                <ScrollView Direction="ScrollDirection.Horizontal" Controller="@_scroll" Class="w-full h-[108px]">
                    <Row Class="h-full items-center gap-2">
                        <Virtualize Items="@_items"
                                    Orientation="Orientation.Horizontal"
                                    ItemSize="152"
                                    Overscan="4"
                                    EnsureVisibleIndex="@_selected"
                                    EnsureVisibleMargin="48"
                                    EnsureVisibleKey="@_epoch"
                                    Context="entry">
                            <Image Src="@entry" DecodeWidth="288" DecodeHeight="192" Class="w-[144px] h-[96px] object-cover" />
                        </Virtualize>
                    </Row>
                </ScrollView>

                @code {
                    private readonly RaviaScrollController _scroll = new();
                    private readonly List<ImageSource> _items = new();
                    private int _selected;
                    private int _epoch;
                }
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);

            // Wrong type passed to <ScrollView Controller> surfaces a Roslyn type error in the IDE.
            string badPath = Path.Combine(tempDir, "BadScrollController.ravia");
            const string badText = """
                <ScrollView Controller="@_notAController" Class="w-full h-32" />

                @code {
                    private readonly string _notAController = "oops";
                }
                """;
            File.WriteAllText(badPath, badText);
            OpenDocument badDoc = store.Upsert(PositionMapper.FilePathToUri(badPath), 1, badText);
            List<LspDiagnostic> badDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badDoc, workspace, CancellationToken.None);
            Assert.Contains(badDiags, static d => d.Severity == 1 && d.Code == "CS0029");

            // Attribute completion surfaces Controller on <ScrollView> and EnsureVisibleIndex on <Virtualize>.
            OpenDocument svComp = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "SvComp.ravia")),
                1,
                "<ScrollView Cont");
            LspCompletionList svList = await CompletionHandler.HandleAsync(svComp, new LspPosition(0, 16), workspace, CancellationToken.None);
            Assert.Contains(svList.Items!, static i => i.Label == "Controller");

            OpenDocument vComp = store.Upsert(
                PositionMapper.FilePathToUri(Path.Combine(tempDir, "VComp.ravia")),
                1,
                "<Virtualize Ensure");
            LspCompletionList vList = await CompletionHandler.HandleAsync(vComp, new LspPosition(0, 18), workspace, CancellationToken.None);
            Assert.Contains(vList.Items!, static i => i.Label == "EnsureVisibleIndex");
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
