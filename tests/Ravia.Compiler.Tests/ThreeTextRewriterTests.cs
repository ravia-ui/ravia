using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary><c>&lt;Text&gt;</c> means 3D text inside a <c>&lt;ThreeCanvas&gt;</c> and UI text everywhere else (plan m10d F3b-5, D3 and D4).</summary>
public sealed class ThreeTextRewriterTests
{
    private const string Canvas = """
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
            public sealed class Mesh : Object3DElement { }
        }
        """;

    private const string Addons = """
        using Ravia;
        namespace Ravia.Three.Addons.Components
        {
            public sealed class Html : Ravia.Three.Components.Object3DElement { }
            public sealed class Text : Ravia.Three.Components.Object3DElement
            {
                [Parameter] public string? Value { get; set; }
                [Parameter] public float FontSize { get; set; }
            }
        }
        """;

    private const string Usings = """
        @using Ravia
        @using Ravia.Three.Components
        @using Ravia.Three.Addons.Components

        """;

    private const string Text3D = "TryGetChild<global::Ravia.Three.Addons.Components.Text>";

    [Theory]
    [InlineData("canvas", """<ThreeCanvas><Text Value="a" /></ThreeCanvas>""", 1, 0)]
    [InlineData("Html in canvas", "<ThreeCanvas><Html><Text>a</Text></Html></ThreeCanvas>", 0, 1)]
    [InlineData("after Html", """<ThreeCanvas><Html><Text>a</Text></Html><Text Value="b" /></ThreeCanvas>""", 1, 1)]
    [InlineData("canvas in Html", """<ThreeCanvas><Html><Col><ThreeCanvas><Text Value="a" /></ThreeCanvas><Text>b</Text></Col></Html></ThreeCanvas>""", 1, 1)]
    [InlineData("outside", """<Col><Text>a</Text><ThreeCanvas><Text Value="b" /></ThreeCanvas><Text>c</Text></Col>""", 1, 2)]
    [InlineData("two canvases", """<Row><ThreeCanvas><Text Value="a" /></ThreeCanvas><ThreeCanvas><Text Value="b" /></ThreeCanvas></Row>""", 2, 0)]
    [InlineData("named slot", """<ThreeCanvas><ChildContent><Text Value="a" /></ChildContent></ThreeCanvas>""", 1, 0)]
    [InlineData("qualified tags", """<Ravia.Three.Components.ThreeCanvas><Ravia.Three.Addons.Components.Html><Text>a</Text></Ravia.Three.Addons.Components.Html><Text Value="b" /></Ravia.Three.Components.ThreeCanvas>""", 1, 1)]
    [InlineData("already qualified", """<ThreeCanvas><Ravia.Three.Addons.Components.Text Value="a" /></ThreeCanvas>""", 1, 0)]
    [InlineData("nested text", """<ThreeCanvas><Text Value="a"> <Mesh><Text Value="b" /></Mesh> </Text></ThreeCanvas>""", 2, 0)]
    public void TheSurroundingsDecide(string name, string markup, int inScene, int inInterface)
    {
        (string source, Diagnostic[] errors) = Generate(Usings + markup);
        Assert.True(errors.Length == 0, name + ": " + string.Join("\n", errors.Select(e => e.ToString())));
        Assert.Equal((inScene, inInterface), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void ControlFlowKeepsTheMeaning()
    {
        const string markup = """
            <ThreeCanvas>
                <Mesh>
                    @if (_on) { <Text Value="if" /> } else if (_n > 2) { <Text Value="else if" /> } else { <Text Value="else" /> }
                    @for (int i = 0; i < 2; i++) { <Text Value="for" /> }
                    @foreach (string s in _names) { <Text Value="@s" OnClick="Pick" /> }
                    @switch (_n)
                    {
                        case 1:
                            <Text Value="one" />
                            break;
                        default:
                            <Html><Text>other</Text></Html>
                            break;
                    }
                </Mesh>
            </ThreeCanvas>
            @code {
                private bool _on;
                private int _n;
                private string[] _names = ["a"];
                private void Pick(Ravia.Three.ThreePointerEvent e) { }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(Usings + markup);
        Assert.Empty(errors);
        Assert.Equal((6, 1), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void ControlFlowWithoutTextKeepsTheSameNodes()
    {
        const string markup = """
            <ThreeCanvas>
                @if (true) { <Mesh /> } else { <Mesh /> }
                @for (int i = 0; i < 2; i++) { <Mesh /> }
                @foreach (int i in new[] { 1 }) { <Mesh /> }
                @switch (1) { case 1: <Mesh /> break; }
            </ThreeCanvas>
            """;
        RazorDocumentModel doc = Parse(Usings + markup);
        var diagnostics = new List<RazorDiagnosticInfo>();
        Assert.Same(doc, ThreeTextRewriter.Rewrite(doc, Table(doc, Canvas, Addons), diagnostics));
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("<Col><Text>a</Text></Col>")]
    [InlineData("<ThreeCanvas><Html><Col><Text Class=\"font-bold\">a @(1 + 1)</Text></Col></Html></ThreeCanvas>")]
    public void InterfaceTextGeneratesTheSameCodeAsWithoutThe3DText(string markup)
    {
        // The other project has everything but the 3D text, so nothing can be rewritten there.
        string withoutText = Addons.Replace("class Text", "class OtherText", StringComparison.Ordinal);
        (string with, Diagnostic[] errors) = Generate(Usings + markup);
        (string without, _) = Generate(Usings + markup, Canvas, withoutText);
        Assert.Empty(errors);
        Assert.Contains("b.Text(", with, StringComparison.Ordinal);
        Assert.Equal(without, with);
    }

    [Fact]
    public void WithoutTheAddonsTextStaysInterfaceText()
    {
        (string source, Diagnostic[] errors) = Generate("@using Ravia\n@using Ravia.Three.Components\n<ThreeCanvas><Text>a</Text></ThreeCanvas>", Canvas);
        Assert.Empty(errors);
        Assert.Equal((0, 1), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void OwnComponentsWithTheSameNamesDoNotCount()
    {
        const string own = """
            using Ravia;
            namespace M5b1Demo
            {
                public sealed class ThreeCanvas : RaviaComponent
                {
                    [Parameter] public RenderFragment ChildContent { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(Usings + "<ThreeCanvas><Text>a</Text></ThreeCanvas>", Canvas, Addons, own);
        Assert.Empty(errors);
        Assert.Equal((0, 1), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void AnOwnHtmlDoesNotLeaveTheScene()
    {
        const string own = """
            using Ravia;
            namespace M5b1Demo
            {
                public sealed class Html : Ravia.Three.Components.Object3DElement { }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(Usings + """<ThreeCanvas><Html><Text Value="a" /></Html></ThreeCanvas>""", Canvas, Addons, own);
        Assert.Empty(errors);
        Assert.Equal((1, 0), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void ASlotNamedTextStaysASlot()
    {
        const string own = """
            using Ravia;
            namespace M5b1Demo
            {
                public sealed class Sign : Ravia.Three.Components.Object3DElement
                {
                    [Parameter] public RenderFragment Text { get; set; }
                }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(
            Usings + """<ThreeCanvas><Sign><Text><Mesh /><Text Value="a" /></Text></Sign></ThreeCanvas>""", Canvas, Addons, own);
        Assert.Empty(errors);
        Assert.Equal((1, 0), (Count(source, Text3D), Count(source, "b.Text(")));
        Assert.Contains(".Text = ", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSlotIsLookedUpOnTheComponentThatTheAttributesChoose()
    {
        const string own = """
            using Ravia;
            namespace M5b1Demo
            {
                public sealed class Board : Ravia.Three.Components.Object3DElement { }
                public sealed class Board<TItem> : Ravia.Three.Components.Object3DElement
                {
                    [Parameter] public RenderFragment Text { get; set; }
                }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(
            Usings + """<ThreeCanvas><Board TItem="int"><Text><Mesh /></Text></Board><Board><Text Value="a" /></Board></ThreeCanvas>""", Canvas, Addons, own);
        Assert.Empty(errors);
        Assert.Equal((1, 0), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Theory]
    [InlineData("<ThreeCanvas><Html><Text>a</Text></Html></ThreeCanvas>", "Html", "@using Ravia.Three.Components\n")]
    [InlineData("<ThreeCanvas><Text>a</Text></ThreeCanvas>", "ThreeCanvas", "")]
    public void AMissingUsingIsTheOnlyError(string markup, string tag, string usings)
    {
        RazorDocumentModel doc = Parse(usings + markup);
        RazorDiagnosticInfo only = Assert.Single(RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons)).Diagnostics.AsImmutableArray());
        Assert.Equal(("RAV024", tag), (only.Id, only.Arg0));
    }

    [Fact]
    public void UsingsFromTheImportsFileCount()
    {
        var (trees, diagnostics, output) = M5b1CompilerTests.RunGenerator(
            [("/proj/_Imports.ravia", Usings), ("/proj/Scene.ravia", """<ThreeCanvas><Text Value="a" /><Html><Text>b</Text></Html></ThreeCanvas>""")],
            [Canvas, Addons]);
        Assert.DoesNotContain(diagnostics.Concat(output.GetDiagnostics()), d => d.Severity == DiagnosticSeverity.Error);
        string source = string.Join("\n", trees);
        Assert.Equal((1, 1), (Count(source, Text3D), Count(source, "b.Text(")));
    }

    [Fact]
    public void TheEmitterAloneGivesTheSameMeaningAlsoForTheWeb()
    {
        RazorDocumentModel doc = Parse(Usings + """<ThreeCanvas><Text Value="a" /><Html><Text>b</Text></Html></ThreeCanvas>""");
        ComponentMetadataTable table = Table(doc, Canvas, Addons);
        foreach (bool web in (bool[])[false, true])
        {
            GeneratedRazorResult result = RazorCodeEmitter.Emit(doc, components: table, emitWeb: web);
            Assert.Empty(result.Diagnostics.AsImmutableArray());
            Assert.Equal(web ? 2 : 1, Count(result.SourceText!, "GetChild<global::Ravia.Three.Addons.Components.Text>"));
        }
    }

    [Theory]
    [InlineData("""<Ravia.Three.Addons.Components.Text FontSize="2" />""", "<Ravia.Three.Addons.Components.Text", "needs a Value")]
    [InlineData("""<Ravia.Three.Addons.Components.Text Value="a">Pump</Ravia.Three.Addons.Components.Text>""", "Pump", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a"><ChildContent>Pump</ChildContent></Text>""", "Pump", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@foreach (int i in new[] { 1 }) { @i }</Text>""", "@i", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@for (int i = 0; i < 1; i++) { @i }</Text>""", "@i }", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@if (true) { <Mesh /> } else { @(1 + 2) }</Text>""", "@(1 + 2)", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@switch (1) { case 1: <Mesh /> break; default: @(1 + 2) break; }</Text>""", "@(1 + 2)", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text FontSize="2" />""", """<Text FontSize="2" />""", "needs a Value")]
    [InlineData("<Text>Pump</Text>", "<Text>", "needs a Value")]
    [InlineData("""<Text Value="a">Pump</Text>""", "Pump", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@(1 + 1)</Text>""", "@(1 + 1)", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a">@if (true) { @(1 + 2) }</Text>""", "@(1 + 2)", "Put the words of a 3D <Text> in Value")]
    [InlineData("""<Text Value="a" Class="p-2" />""", "Class=\"p-2\"", "RAV026")]
    public void MistakesAreReportedWhereTheyAre(string text, string where, string message)
    {
        string markup = Usings + "<ThreeCanvas>\n    " + text + "\n</ThreeCanvas>";
        RazorDocumentModel doc = Parse(markup);
        GeneratedRazorResult result = RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons));
        Assert.Null(result.SourceText);
        RazorDiagnosticInfo found = result.Diagnostics.AsImmutableArray().First(d => (d.Id + d.Arg0).Contains(message, StringComparison.Ordinal));
        Assert.Equal(markup.IndexOf(where, StringComparison.Ordinal), found.Span.StartOffset);
        Assert.InRange(found.Span.Length, 1, text.Length);
        Assert.Equal(message.StartsWith("RAV", StringComparison.Ordinal) ? message : "RAV004", found.Id);

        (string source, Diagnostic[] errors) = Generate(markup);
        Assert.Empty(source);
        Assert.Contains(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal));
    }

    [Fact]
    public void WordsOnlyGiveOneMessageThatNamesBothWaysOut()
    {
        RazorDocumentModel doc = Parse(Usings + "<ThreeCanvas><Text>Pump</Text></ThreeCanvas>");
        RazorDiagnosticInfo only = Assert.Single(RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons)).Diagnostics.AsImmutableArray());
        Assert.Equal("RAV004", only.Id);
        Assert.Contains("inside <Html> or in a component of its own", only.Arg0, StringComparison.Ordinal);
    }

    [Fact]
    public void AFullNameInsideAShortTextKeepsItsNameInItsOwnMessages()
    {
        RazorDocumentModel doc = Parse(Usings + """<ThreeCanvas><Text Value="a"><Ravia.Three.Addons.Components.Text Value="b" @foo="1" /></Text></ThreeCanvas>""");
        RazorDiagnosticInfo only = Assert.Single(RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons)).Diagnostics.AsImmutableArray());
        Assert.Contains("<Ravia.Three.Addons.Components.Text>", only.Arg0, StringComparison.Ordinal);
    }

    [Fact]
    public void AFullNameOutsideACanvasGetsNoAdviceAboutTheCanvas()
    {
        RazorDocumentModel doc = Parse(Usings + """<Ravia.Three.Addons.Components.Text FontSize="2" />""");
        RazorDiagnosticInfo only = Assert.Single(RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons)).Diagnostics.AsImmutableArray());
        Assert.Equal(("RAV004", "A 3D <Text> needs a Value, for example Value=\"Pump\"."), (only.Id, only.Arg0));
    }

    [Fact]
    public void AWrongCallbackIsACompileErrorAtTheAttribute()
    {
        string markup = Usings + """
            <ThreeCanvas>
                <Text Value="a"
                      OnClick="Pick" />
            </ThreeCanvas>
            @code { private void Pick(string s) { } }
            """;
        (_, Diagnostic[] errors) = Generate(markup);
        int line = markup[..markup.IndexOf("OnClick", StringComparison.Ordinal)].Count(c => c == '\n');
        Assert.Contains(errors, e => e.Id.StartsWith("CS", StringComparison.Ordinal) &&
            e.Location.GetMappedLineSpan() is { Path: "/proj/Scene.ravia" } span && span.StartLinePosition.Line == line);
    }

    [Fact]
    public void ReferencesAndCallbacksWorkInTheShortForm()
    {
        const string markup = """
            <ThreeCanvas><Text @ref="_label" Value="a" FontSize="0.5" OnClick="Pick" /></ThreeCanvas>
            @code {
                private Ravia.Three.Addons.Components.Text? _label;
                private void Pick(Ravia.Three.ThreePointerEvent e) { }
            }
            """;
        (string source, Diagnostic[] errors) = Generate(Usings + markup);
        Assert.Empty(errors);
        Assert.Contains("_label = ", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<Text Value="a" FontSize="2" />""")]
    [InlineData("""<Ravia.Three.Addons.Components.Text Value="a" />""")]
    [InlineData("<Ravia.Three.Components.Mesh />")]
    public void AProjectNamespaceWithAPartNamedRaviaCompiles(string text)
    {
        const string usings = """
            @namespace Acme.Ravia.Viewer
            @using global::Ravia
            @using global::Ravia.Three.Components

            """;
        (string source, Diagnostic[] errors) = Generate(usings + "<ThreeCanvas>" + text + "</ThreeCanvas>");
        Assert.Empty(errors);
        Assert.Contains("TryGetChild<global::Ravia.Three.", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<Text Value="a" @foo="1" />""", "'<Text>'")]
    [InlineData("""<Text Value="a" Class="p-2" />""", "Text")]
    [InlineData("""<Text Value="a" @bind-Value="_words" />""", "|Text")]
    [InlineData("""<Text Value="a"><ChildContent><Mesh /></ChildContent><Mesh /></Text>""", "Text")]
    [InlineData("""<Text Value="a"><ChildContent><Mesh /></ChildContent>@if (true) { <Mesh /> }</Text>""", "Text")]
    [InlineData("""<Text Value="a"><ChildContent><Mesh /></ChildContent><Ravia.Three.Addons.Components.Text Value="b" /></Text>""", "Text")]
    [InlineData("""<Text Value="a"><ChildContent Foo="1"><Mesh /></ChildContent></Text>""", "'<Text>'")]
    [InlineData("""<Ravia.Three.Addons.Components.Text Value="a" @foo="1" />""", "'<Ravia.Three.Addons.Components.Text>'")]
    public void MessagesNameTheTagAsItIsWritten(string text, string expected)
    {
        RazorDocumentModel doc = Parse(Usings + "<ThreeCanvas>" + text + "</ThreeCanvas>");
        RazorDiagnosticInfo only = Assert.Single(RazorCodeEmitter.Emit(doc, components: Table(doc, Canvas, Addons)).Diagnostics.AsImmutableArray());
        string message = only.Arg0 + "|" + only.Arg1;
        Assert.Contains(expected, message, StringComparison.Ordinal);
        Assert.Equal(text.StartsWith("<Ravia", StringComparison.Ordinal), message.Contains("Ravia.Three", StringComparison.Ordinal));

        (_, Diagnostic[] errors) = Generate(Usings + "<ThreeCanvas>" + text + "</ThreeCanvas>");
        string built = Assert.Single(errors, e => e.Id.StartsWith("RAV", StringComparison.Ordinal)).GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(text.StartsWith("<Ravia", StringComparison.Ordinal), built.Contains("Ravia.Three", StringComparison.Ordinal));
    }

    private static int Count(string source, string what) => source.Split(what, StringSplitOptions.None).Length - 1;

    private static RazorDocumentModel Parse(string markup) => RazorParser.Parse("/proj/Scene.ravia", markup, "M5b1Demo", "/proj");

    private static ComponentMetadataTable Table(RazorDocumentModel doc, params string[] helpers) => ComponentMetadataTable.Build(
        RazorParserTests.CreateBaseCompilation(helpers.Select(h => CSharpSyntaxTree.ParseText(h, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))).ToArray()),
        [doc],
        CancellationToken.None);

    private static (string Source, Diagnostic[] Errors) Generate(string markup, params string[] helpers)
    {
        var (trees, diagnostics, output) = M5b1CompilerTests.RunGenerator([("/proj/Scene.ravia", markup)], helpers.Length == 0 ? [Canvas, Addons] : helpers);
        string source = string.Join("\n", trees.Select(t => t.ToString()).Where(t => t.Contains("partial class Scene", StringComparison.Ordinal)));
        return (source, [.. diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error)]);
    }
}
