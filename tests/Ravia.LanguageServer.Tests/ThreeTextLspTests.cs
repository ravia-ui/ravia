using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

/// <summary>The editor's errors and symbols treat <c>&lt;Text&gt;</c> in a <c>&lt;ThreeCanvas&gt;</c> as the compiler does (plan m10d F3b-5, G4).</summary>
public sealed class ThreeTextLspTests
{
    private const string Three = """
        using Ravia;
        namespace Ravia.Three
        {
            public readonly struct ThreePointerEvent { }
        }
        namespace Ravia.Three.Components
        {
            public abstract class Object3DElement : RaviaComponent
            {
                [Parameter] public RenderFragment ChildContent { get; set; }
                [Parameter] public RaviaCallback<Ravia.Three.ThreePointerEvent> OnClick { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            public sealed class ThreeCanvas : RaviaComponent
            {
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
        }
        namespace Ravia.Three.Addons.Components
        {
            public sealed class Html : Ravia.Three.Components.Object3DElement { }
            /// <summary>Words in a 3D scene.</summary>
            public sealed class Text : Ravia.Three.Components.Object3DElement
            {
                /// <summary>The words to draw.</summary>
                [Parameter] public string? Value { get; set; }
                [Parameter] public float FontSize { get; set; }
            }
        }
        """;

    private const string Scene = """
        @namespace ThreeLsp
        @using Ravia
        @using Ravia.Three.Components
        @using Ravia.Three.Addons.Components
        <Col>
            <Text OnClick="Plain">UI</Text>
            <ThreeCanvas>
                <Text Value="@_name" FontSize="@_size" OnClick="Pick">
                </Text>
                <Html><Text OnClick="Plain">UI</Text></Html>
            </ThreeCanvas>
        </Col>
        @code {
            private string _name = "a";
            private float _size = 1;
            private void Pick(Ravia.Three.ThreePointerEvent e) { }
            private void Plain() { }
        }
        """;

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ravia_three_text_lsp_tests");

    [Fact]
    public async Task CorrectTextHasNoErrors()
    {
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(Scene);
        List<LspDiagnostic> found = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        Assert.True(found.Count == 0, string.Join("\n", found.Select(d => d.Code + " " + d.Range.Start.Line + ": " + d.Message)));
    }

    [Fact]
    public async Task AWrongValueIsReportedAtTheAttribute()
    {
        string scene = Scene.Replace("private float _size = 1;", "private string _size = \"\";", StringComparison.Ordinal);
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(scene);
        List<LspDiagnostic> found = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        LspDiagnostic error = Assert.Single(found, d => d.Severity == 1);
        Assert.Equal("CS0029", error.Code);
        Assert.Equal(scene.IndexOf("_size\"", StringComparison.Ordinal), doc.Positions.GetOffset(error.Range.Start));
    }

    [Fact]
    public async Task AMissingValueIsReportedAtTheTag()
    {
        string scene = Scene.Replace("Value=\"@_name\" ", string.Empty, StringComparison.Ordinal);
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(scene);
        List<LspDiagnostic> found = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        LspDiagnostic error = Assert.Single(found);
        Assert.Equal("RAV004", error.Code);
        Assert.Equal(scene.IndexOf("<Text FontSize", StringComparison.Ordinal), doc.Positions.GetOffset(error.Range.Start));
    }

    [Fact]
    public async Task TheTagAndItsAttributesLeadToTheComponent()
    {
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(Scene);
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(doc, ct: CancellationToken.None);
        Assert.NotNull(snapshot);
        string code = snapshot.Projected.ProjectedCode;

        int tag = Scene.IndexOf("Text Value", StringComparison.Ordinal);
        for (int i = 0; i < "Text".Length; i++)
        {
            Assert.True(snapshot.Projected.SpanMap.TryMapRaviaToProjected(tag + i, out int at));
            Assert.Equal(Scene[tag + i], code[at]);
            Assert.True(snapshot.Projected.SpanMap.TryMapProjectedToRavia(at, out int back));
            Assert.Equal(tag + i, back);
        }

        Assert.True(snapshot.Projected.SpanMap.TryMapRaviaToProjected(tag, out int start));
        SyntaxNode name = (await snapshot.ProjectedTree.GetRootAsync()).FindToken(start).Parent!;
        Assert.Equal("Ravia.Three.Addons.Components.Text", snapshot.SemanticModel.GetSymbolInfo(name).Symbol?.ToDisplayString());

        Assert.True(snapshot.Projected.SpanMap.TryMapRaviaToProjected(Scene.IndexOf("FontSize", StringComparison.Ordinal), out int size));
        SyntaxNode property = (await snapshot.ProjectedTree.GetRootAsync()).FindToken(size).Parent!;
        Assert.Equal("Ravia.Three.Addons.Components.Text.FontSize", snapshot.SemanticModel.GetSymbolInfo(property).Symbol?.ToDisplayString());
    }

    [Fact]
    public async Task ACursorInsideATextStaysInsideIt()
    {
        const string scene = """
            @namespace ThreeLsp
            @using Ravia
            @using Ravia.Three.Components
            @using Ravia.Three.Addons.Components
            <ThreeCanvas>
                @foreach (string part in new[] { "a" })
                {
                    <Text Value="@part">

                    </Text>
                    <Html />
                }
            </ThreeCanvas>
            """;
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(scene);
        int cursor = scene.IndexOf("@part\">", StringComparison.Ordinal) + "@part\">".Length + 1;
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(doc, cursor, "part", CancellationToken.None);
        Assert.NotNull(snapshot);
        int next = snapshot.Projected.ProjectedCode.IndexOf("typeof(Html)", StringComparison.Ordinal);
        Assert.InRange(snapshot.Projected.CursorProbeProjectedOffset, 1, next);
        Assert.DoesNotContain(snapshot.SemanticModel.GetDiagnostics(), d => d.Id == "CS0103");
    }

    [Theory]
    [InlineData("<ThreeCanvas><Text |", true)]
    [InlineData("<ThreeCanvas><Text | /></ThreeCanvas>", true)]
    [InlineData("<ThreeCanvas><Text Value=\"a\" |></Text></ThreeCanvas>", true)]
    [InlineData("<ThreeCanvas>@foreach (int i in new[] { 1 }) { <Text | } </ThreeCanvas>", true)]
    [InlineData("<ThreeCanvas><Text FontSize=\"@(Find<TextBox>())\" |", true)]
    [InlineData("<ThreeCanvas><Html><Text | /></Html></ThreeCanvas>", false)]
    [InlineData("<ThreeCanvas><Html /></ThreeCanvas><Text | />", false)]
    [InlineData("<Col><Text | /></Col>", false)]
    public async Task AttributesOfferedAreThoseOfTheTextAtTheCursor(string markup, bool is3D)
    {
        (OpenDocument doc, DirectCompilationWorkspace workspace, LspPosition at) = OpenAtCursor(markup);
        LspCompletionList found = await CompletionHandler.HandleAsync(doc, at, workspace, CancellationToken.None);
        string[] labels = [.. found.Items.Select(i => i.Label)];
        Assert.Equal((is3D, is3D, !is3D), (labels.Contains("Value"), labels.Contains("OnClick") && labels.Contains("FontSize"), labels.Contains("Class")));
    }

    [Theory]
    [InlineData("<ThreeCanvas><Te|xt Value=\"a\" /></ThreeCanvas>", true)]
    [InlineData("<ThreeCanvas><Html><Te|xt>a</Text></Html></ThreeCanvas>", false)]
    [InlineData("<Te|xt>a</Text>", false)]
    public async Task HoverDescribesTheTextAtTheCursor(string markup, bool is3D)
    {
        (OpenDocument doc, DirectCompilationWorkspace workspace, LspPosition at) = OpenAtCursor(markup);
        LspHover? hover = await NavigationAndHoverHandler.HandleHoverAsync(doc, at, workspace, CancellationToken.None);
        Assert.NotNull(hover);
        Assert.Equal(!is3D, hover.Contents.Value.StartsWith("**`<Text>`**", StringComparison.Ordinal));
        Assert.Equal(is3D, hover.Contents.Value.Contains("Words in a 3D scene.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProjectNamespaceWithAPartNamedRaviaHasNoErrors()
    {
        string scene = Scene
            .Replace("@namespace ThreeLsp", "@namespace Acme.Ravia.Viewer", StringComparison.Ordinal)
            .Replace("@using Ravia", "@using global::Ravia", StringComparison.Ordinal)
            .Replace("Pick(Ravia.", "Pick(global::Ravia.", StringComparison.Ordinal);
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(scene);
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(doc, ct: CancellationToken.None);
        Assert.NotNull(snapshot);
        Assert.Empty(snapshot.SemanticModel.GetDiagnostics().Where(d => d.Id is "CS0234" or "CS0246").Select(d => d.GetMessage())); // the list below hides these
        Assert.Empty(await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None));
    }

    private static (OpenDocument Document, DirectCompilationWorkspace Workspace, LspPosition Cursor) OpenAtCursor(string markup)
    {
        const string head = "@namespace ThreeLsp\n@using Ravia\n@using Ravia.Three.Components\n@using Ravia.Three.Addons.Components\n";
        int cursor = head.Length + markup.IndexOf('|', StringComparison.Ordinal);
        (OpenDocument doc, DirectCompilationWorkspace workspace) = Open(head + markup.Replace("|", string.Empty, StringComparison.Ordinal));
        return (doc, workspace, doc.Positions.GetPosition(cursor));
    }

    private static (OpenDocument Document, DirectCompilationWorkspace Workspace) Open(string text)
    {
        string path = Path.Combine(Root, "Scene.ravia");
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var workspace = new DirectCompilationWorkspace(
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(runtime, "System.Runtime.dll")),
                MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            ],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Path.Combine(Root, "Three.cs")] = Three },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        RazorDocumentModel parsed = RazorParser.Parse(path, text, "ThreeLsp", Root);
        OpenDocument raw = new DocumentStore().Upsert(PositionMapper.FilePathToUri(path), 1, text);
        return (new OpenDocument
        {
            Uri = raw.Uri,
            FilePath = raw.FilePath,
            Version = 1,
            Text = text,
            Positions = raw.Positions,
            Parsed = parsed,
            Projected = VirtualCSharpProjector.Project(parsed, text),
            RootNamespace = "ThreeLsp",
            ProjectDirectory = Root,
        }, workspace);
    }
}
