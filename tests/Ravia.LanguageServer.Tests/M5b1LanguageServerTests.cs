using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M5b1LanguageServerTests
{
    [Fact]
    public async Task M5b1Primitives_ZeroDiagnostics_AndCursorCanvasDraggableDropTargetCompletionsWork()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m5b1_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M5b1LspDemo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "CanvasPage.ravia");
            const string pageText = """
                <ShortcutScope Bindings="@_shortcuts" Class="flex-1 flex-col cursor-default">
                    <Canvas OnPaint="Paint" GestureEager="true" OnPinchUpdate="OnPinch" Class="w-64 h-48 cursor-crosshair">
                        <Box Class="w-6 h-6 cursor-pointer" />
                    </Canvas>
                    <Canvas OnPaint="PaintOneArg" Class="w-16 h-16" />
                    <Draggable Payload="@_item" Trigger="PointerMove" Class="p-2 cursor-grab">
                        <Text>Item</Text>
                        <Feedback>
                            <Box Class="p-2 cursor-grabbing"><Text>Ghost</Text></Box>
                        </Feedback>
                    </Draggable>
                    <DropTarget TPayload="string" CanAccept="CanDrop" OnDrop="HandleDrop" Class="p-4 cursor-ew-resize">
                        <Text>Drop</Text>
                    </DropTarget>
                </ShortcutScope>

                @code {
                    private readonly ShortcutMap _shortcuts = new();
                    private string _item = "a";
                    private void Paint(ref CanvasDrawContext ctx, float w, float h) { }
                    private void PaintOneArg(ref CanvasDrawContext ctx) { }
                    private void OnPinch(in UiEvent e) { }
                    private bool CanDrop(string payload) => payload.Length > 0;
                    private void HandleDrop(string payload, in DropEventArgs args) { _ = payload; _ = args.LocalX; }
                }
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);

            // Hover over cursor-crosshair token.
            int curIdx = pageText.IndexOf("cursor-crosshair", StringComparison.Ordinal);
            LspHover? curHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(curIdx + 4), workspace, CancellationToken.None);
            Assert.NotNull(curHover);
            Assert.Contains("crosshair", curHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

            // Tag completions surface Canvas, Draggable, DropTarget, ShortcutScope.
            OpenDocument tagDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "TagProbe.ravia")), 1, "<Can");
            LspCompletionList canvasTags = await CompletionHandler.HandleAsync(tagDoc, new LspPosition(0, 4), workspace, CancellationToken.None);
            Assert.Contains(canvasTags.Items!, static i => i.Label == "Canvas");

            OpenDocument dndDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "DndProbe.ravia")), 1, "<Dr");
            LspCompletionList dndTags = await CompletionHandler.HandleAsync(dndDoc, new LspPosition(0, 3), workspace, CancellationToken.None);
            Assert.Contains(dndTags.Items!, static i => i.Label == "Draggable");
            Assert.Contains(dndTags.Items!, static i => i.Label == "DropTarget");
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
