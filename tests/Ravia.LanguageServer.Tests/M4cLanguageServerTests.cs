using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4cLanguageServerTests
{
    [Fact]
    public async Task CompletionHandler_SurfacesTestIdAcrossPrimitivesIncludingTooltip()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_m4c_lsp_completions");
        string appPath = Path.Combine(root, "App.ravia");

        var workspace = new DirectCompilationWorkspace(
            [MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location)],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var store = new DocumentStore();
        OpenDocument MakeDoc(int version, string text)
        {
            string uri = PositionMapper.FilePathToUri(appPath);
            OpenDocument rawDoc = store.Upsert(uri, version, text);
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4cLsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4cLsp",
                ProjectDirectory = root,
            };
        }

        int ver = 1;
        foreach (string tag in new[] { "Button", "TextInput", "ScrollView", "Tooltip", "Image", "LayoutBox" })
        {
            string source = $"<{tag} Tes />";
            OpenDocument doc = MakeDoc(ver++, source);
            LspCompletionList list = await CompletionHandler.HandleAsync(doc, new LspPosition(0, tag.Length + 5), workspace, CancellationToken.None);
            Assert.Contains(list.Items, i => string.Equals(i.Label, "TestId", StringComparison.Ordinal));
        }

        OpenDocument tipA11yDoc = MakeDoc(ver++, "<Tooltip Aria />");
        LspCompletionList tipA11y = await CompletionHandler.HandleAsync(tipA11yDoc, new LspPosition(0, 13), workspace, CancellationToken.None);
        Assert.Contains(tipA11y.Items, i => string.Equals(i.Label, "AriaLabel", StringComparison.Ordinal));
    }
}
