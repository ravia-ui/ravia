using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4b3LanguageServerTests
{
    [Fact]
    public void Projector_HandlesImplementsContextMenuAndTextInputAutofill_WithMappedSpansAndCleanDiagnostics()
    {
        const string extraCs = """
            namespace M4b3Lsp
            {
                public interface ICanDeactivate
                {
                    bool CanDeactivateNow { get; }
                }
            }
            """;

        const string source = """
            @namespace M4b3Lsp
            @using Ravia
            @implements ICanDeactivate

            <Col>
                <Row OnContextMenu="OpenRowMenu">
                    <TextInput @bind-Value="_otp" Autofill="OneTimeCode" />
                </Row>
                <Row OnContextMenu="e => OpenRowMenuAt(e)">
                    <TextInput @bind-Value="_email" Autofill="AutofillContentType.Email" />
                </Row>
            </Col>

            @code {
                private string _otp = string.Empty;
                private string _email = string.Empty;

                public bool CanDeactivateNow => true;

                private void OpenRowMenu() { }
                private void OpenRowMenuAt(in UiEvent e) { }
            }
            """;

        string root = Path.Combine(Path.GetTempPath(), "ravia_m4b3_lsp_tests");
        string filePath = Path.Combine(root, "EditView.ravia");
        RazorDocumentModel parsed = RazorParser.Parse(filePath, source, "M4b3Lsp", root);

        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains(": global::Ravia.RaviaComponent, ICanDeactivate", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.AutofillContentType.OneTimeCode", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.AutofillContentType.Email", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("OpenRowMenu", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("OpenRowMenuAt", projected.ProjectedCode, StringComparison.Ordinal);

        // Compile projected C# and verify zero compiler errors.
        CSharpCompilation comp = CSharpCompilation.Create(
            "M4b3LspTest",
            [CSharpSyntaxTree.ParseText(extraCs), CSharpSyntaxTree.ParseText(projected.ProjectedCode)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Diagnostic[] errors = comp.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS0534")
            .ToArray();
        Assert.Empty(errors);

        // Bidirectional span mapping works for @implements type name, OnContextMenu handler, and Autofill member.
        foreach (string token in new[] { "ICanDeactivate", "OpenRowMenu", "OneTimeCode", "Email" })
        {
            int idx = source.IndexOf(token, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Missing '{token}' in source.");
            Assert.True(projected.SpanMap.TryMapRaviaToProjected(idx, out int projIdx), $"Failed mapping '{token}'.");
            Assert.Equal(token, projected.ProjectedCode.Substring(projIdx, token.Length));
        }

        // Custom base class partial declaration must use ':' (not ', ') for @implements.
        const string customBaseCs = """
            namespace M4b3Lsp
            {
                public abstract class CustomViewBase : Ravia.RaviaComponent { }
                public partial class EditView : CustomViewBase { }
            }
            """;
        const string customBaseSource = """
            @namespace M4b3Lsp
            @implements ICanDeactivate

            <Box />
            """;
        RazorDocumentModel customParsed = RazorParser.Parse(filePath, customBaseSource, "M4b3Lsp", root);
        CSharpCompilation customComp = CSharpCompilation.Create(
            "M4b3LspCustomBase",
            [CSharpSyntaxTree.ParseText(extraCs), CSharpSyntaxTree.ParseText(customBaseCs)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        ComponentMetadataTable customTable = ComponentMetadataTable.Build(customComp, [customParsed], CancellationToken.None);
        ProjectedDocument customProj = VirtualCSharpProjector.Project(customParsed, customBaseSource, components: customTable);
        Assert.Contains("public partial class EditView : ICanDeactivate", customProj.ProjectedCode, StringComparison.Ordinal);
        Assert.DoesNotContain(": global::Ravia.RaviaComponent", customProj.ProjectedCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Completions_SurfaceOnContextMenuAndAutofillOnPrimitives()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_m4b3_lsp_completions");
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
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4b3Lsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4b3Lsp",
                ProjectDirectory = root,
            };
        }

        OpenDocument rowDoc = MakeDoc(1, "<Row OnC />");
        LspCompletionList rowCompletions = await CompletionHandler.HandleAsync(rowDoc, new LspPosition(0, 8), workspace, CancellationToken.None);
        Assert.Contains(rowCompletions.Items, i => i.Label == "OnContextMenu");

        OpenDocument inputDoc = MakeDoc(2, "<TextInput Aut />");
        LspCompletionList inputCompletions = await CompletionHandler.HandleAsync(inputDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(inputCompletions.Items, i => i.Label == "Autofill");
    }
}
