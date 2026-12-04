using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4d2AttributeDirectiveLspTests
{
    private sealed class EmptyWorkspace : IRoslynWorkspace
    {
        public Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default) =>
            Task.FromResult<SemanticSnapshot?>(null);

        public void InvalidateFile(string filePath) { }

        public void Dispose() { }
    }

    [Fact]
    public void Projector_MapsAttributeDirectiveAndCompilesCleanly()
    {
        const string source = """
            @namespace M4d2Lsp
            @using Ravia
            @attribute [RaviaPreview(Name = "SampleCard", Viewports = new[] { "phone", "desktop" })]

            <Col Class="p-4">
                <Text>Hello</Text>
            </Col>
            """;

        string root = Path.Combine(Path.GetTempPath(), "ravia_m4d2_lsp_tests");
        string filePath = Path.Combine(root, "SampleCard.ravia");
        RazorDocumentModel parsed = RazorParser.Parse(filePath, source, "M4d2Lsp", root);

        Assert.Equal(1, parsed.Attributes.Length);
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);
        Assert.Contains("[RaviaPreview(Name = \"SampleCard\"", projected.ProjectedCode, StringComparison.Ordinal);

        int raviaOffset = source.IndexOf("RaviaPreview", StringComparison.Ordinal);
        Assert.True(raviaOffset > 0);
        Assert.True(projected.SpanMap.TryMapRaviaToProjected(raviaOffset, out int mapped));
        Assert.True(mapped >= 0);

        CSharpCompilation comp = CSharpCompilation.Create(
            "M4d2LspTest",
            [CSharpSyntaxTree.ParseText(projected.ProjectedCode)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Diagnostic[] errors = comp.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS0534")
            .ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void IncompleteCursorScanner_DetectsDirectiveAndGenericAttributeContext()
    {
        const string directiveSource = "@att";
        CursorContext dirCtx = IncompleteCursorScanner.Detect(directiveSource, directiveSource.Length);
        Assert.Equal(CursorContextKind.Directive, dirCtx.Kind);
        Assert.Equal("att", dirCtx.Prefix);

        // Generic attribute inside `@attribute [MyAttr<int>]` must NOT trigger open `<int>` markup tag detection.
        const string genericAttrSource = "@attribute [MyAttr<int";
        CursorContext genericCtx = IncompleteCursorScanner.Detect(genericAttrSource, genericAttrSource.Length);
        Assert.NotEqual(CursorContextKind.TagName, genericCtx.Kind);
    }

    [Fact]
    public async Task CompletionHandler_SuggestsAttributeAndOtherDirectives()
    {
        const string source = "@att";
        var store = new DocumentStore();
        OpenDocument doc = store.Upsert("file:///tmp/Demo.ravia", 1, source);
        LspCompletionList list = await CompletionHandler.HandleAsync(
            doc,
            new LspPosition(0, 4),
            new EmptyWorkspace(),
            CancellationToken.None);

        Assert.NotNull(list.Items);
        Assert.Contains(list.Items!, static item => item.Label == "attribute");
    }
}
