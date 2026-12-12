using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M5b1CompilerTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class M5b1OptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public M5b1OptionsProvider(string rootNamespace, string projectDir)
        {
            _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.ProjectDir"] = projectDir,
            });
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    internal static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string[]? csharpSources = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] syntaxTrees = csharpSources is null
            ? []
            : csharpSources.Select(s => CSharpSyntaxTree.ParseText(s, parseOpts)).ToArray();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);

        var additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: new M5b1OptionsProvider("M5b1Demo", "/proj"));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diags);
        return (driver.GetRunResult().GeneratedTrees, diags, (CSharpCompilation)updated);
    }

    [Fact]
    public void M5b1Primitives_CanvasDraggableDropTargetShortcutScopeAndCursors_CompileCleanlyWithZeroErrors()
    {
        const string markup = """
            <ShortcutScope Bindings="@_shortcuts" Active="true" Class="flex-1 flex-col cursor-default">
                <Canvas OnPaint="PaintScene"
                        GestureEager="true"
                        OnPinchUpdate="HandlePinch"
                        OnPanUpdate="HandlePan"
                        OnDoubleTap="HandleDoubleTap"
                        OnLongPress="HandleLongPress"
                        OnKeyUp="HandleKeyUp"
                        Class="w-64 h-48 cursor-crosshair">
                    <Box Class="w-8 h-8 cursor-pointer" />
                </Canvas>
                <Canvas OnPaint="PaintContextOnly" Class="w-16 h-16" />
                <Canvas OnPaint="PaintCodeBehindOneArg" Class="w-16 h-16" />
                <Draggable Payload="@_card" Trigger="PointerMove" OnDragStart="HandleDragStart" OnDragEnd="HandleDragEnd" Class="p-2 cursor-grab">
                    <Text>Drag me</Text>
                    <Feedback>
                        <Box Class="p-2 cursor-grabbing"><Text>Ghost</Text></Box>
                    </Feedback>
                </Draggable>
                <Draggable Payload="@_card" Class="p-2 cursor-grab">
                    <Text>Auto translucent ghost</Text>
                </Draggable>
                <DropTarget TPayload="string" CanAccept="CanAcceptCard" OnDrop="HandleDrop" OnDragEnter="HandleEnter" OnDragLeave="HandleLeave" Class="p-4 cursor-ew-resize">
                    <Text>Drop here</Text>
                </DropTarget>
            </ShortcutScope>

            @code {
                private readonly ShortcutMap _shortcuts = new();
                private string _card = "hello";
                private void PaintScene(ref CanvasDrawContext ctx, float w, float h) { ctx.DrawCircle(w * 0.5f, h * 0.5f, 10f, ColorToken.FromHexRgba(0xFFFFFFFFu)); }
                private void PaintContextOnly(ref CanvasDrawContext ctx) { ctx.DrawCircle(8f, 8f, 4f, ColorToken.FromHexRgba(0xFFFFFFFFu)); }
                private void HandlePinch(in UiEvent e) { }
                private void HandlePan(in UiEvent e) { }
                private void HandleDoubleTap() { }
                private void HandleLongPress(in UiEvent e) { }
                private void HandleKeyUp(in UiEvent e) { }
                private void HandleDragStart() { }
                private void HandleDragEnd(in UiEvent e) { }
                private bool CanAcceptCard(string payload) => payload.Length > 0;
                private void HandleDrop(string payload, in DropEventArgs args) { _ = payload; _ = args.LocalX; }
                private void HandleEnter(string payload) { _ = payload; }
                private void HandleLeave() { }
            }
            """;

        const string codeBehind = """
            namespace M5b1Demo;
            public partial class Studio
            {
                private void PaintCodeBehindOneArg(ref global::Ravia.CanvasDrawContext ctx)
                {
                    ctx.DrawRect(0f, 0f, 10f, 10f, fill: global::Ravia.ColorToken.FromHexRgba(0xFFFFFFFFu));
                }
            }
            """;

        (ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, CSharpCompilation updated) =
            RunGenerator([("/proj/Studio.ravia", markup)], [codeBehind]);

        Assert.DoesNotContain(genDiags, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotEmpty(trees);
        string generatedSource = string.Join("\n", trees.Select(static t => t.ToString()));
        Assert.Contains("GestureCapabilities.PanEager", generatedSource, StringComparison.Ordinal);
        int regCount = generatedSource.Split("RegisterGestureTarget(", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, regCount);

        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void M5b1Primitives_InvalidAttributesAndLambdas_ReportRav004Diagnostics()
    {
        const string invalidMarkup = """
            <Col>
                <Canvas OnPaint="(ctx, w, h) => { }" />
                <Draggable />
                <DropTarget CanAccept="p => true" OnDrop="p => { }" />
                <Feedback><Box /></Feedback>
                <ShortcutScope />
            </Col>
            """;

        (_, ImmutableArray<Diagnostic> diags, _) = RunGenerator([("/proj/Bad.ravia", invalidMarkup)]);

        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("OnPaint", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("Payload", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("TPayload", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("CanAccept", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("Feedback", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("Bindings", StringComparison.Ordinal));
    }

    [Fact]
    public void M5b1Primitives_AllDropOverloadsTriggersCursorsAndExtraDiagnostics_CompileAndValidateCleanly()
    {
        const string validMarkup = """
            <ShortcutScope Bindings="@_shortcuts" Active="@_active" OnDoubleTap="OnPinch" Class="flex-1 flex-col cursor-move">
                <Canvas OnPaint="Paint"
                        GestureEager="@_eager"
                        OnPinchStart="OnPinch"
                        OnPinchUpdate="OnPinch"
                        OnPinchEnd="OnPinch"
                        OnPanStart="OnPan"
                        OnPanUpdate="OnPan"
                        OnPanEnd="OnPan"
                        Class="w-32 h-32 cursor-ns-resize" />
                <Draggable Payload="@_item" Trigger="LongPress" Class="p-2 cursor-nesw-resize">
                    <Text>Item</Text>
                </Draggable>
                <Draggable Payload="@_item" Trigger="@_trigger" Class="p-2 cursor-nwse-resize">
                    <Text>DynTrigger</Text>
                </Draggable>
                <DropTarget TPayload="int" OnDrop="OnDropPayloadOnly" OnDragOver="OnDragOverByVal" Class="p-2 cursor-auto">
                    <Text>Drop1</Text>
                </DropTarget>
                <DropTarget TPayload="int" OnDrop="OnDropByVal" OnDragEnter="OnEnterNoArgs" OnDragOver="OnOverNoArgs" Class="p-2 cursor-not-allowed">
                    <Text>Drop2</Text>
                </DropTarget>
                <Box Class="w-4 h-4 cursor-text" />
            </ShortcutScope>

            @code {
                private readonly ShortcutMap _shortcuts = new();
                private bool _active = true;
                private bool _eager = true;
                private int _item = 7;
                private DragTrigger _trigger = DragTrigger.PointerMove;
                private void Paint(ref CanvasDrawContext ctx, float w, float h) { ctx.DrawRect(0f, 0f, w, h); }
                private void OnPinch() { }
                private void OnPan() { }
                private void OnDropPayloadOnly(int payload) { _ = payload; }
                private void OnDropByVal(int payload, DropEventArgs args) { _ = payload; _ = args.GlobalX; }
                private void OnDragOverByVal(int payload, DropEventArgs args) { _ = payload; _ = args.LocalY; }
                private void OnEnterNoArgs() { }
                private void OnOverNoArgs() { }
            }
            """;

        (_, ImmutableArray<Diagnostic> genDiags, CSharpCompilation updated) =
            RunGenerator([("/proj/Overloads.ravia", validMarkup)]);
        Assert.DoesNotContain(genDiags, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        // Additional diagnostic branches: missing OnPaint, invalid Trigger, duplicate <Feedback>, gesture attrs on Draggable/DropTarget, unknown attrs.
        const string extraBad = """
            <Col>
                <Canvas GestureEager="notabool" UnknownCanvasAttr="1" OnPinchStart="() => { }" OnPanStart="() => { }" OnDoubleTap="() => { }" OnLongPress="() => { }" OnKeyUp="() => { }" />
                <Draggable Payload="@_x" Trigger="BogusTrigger" OnPinchStart="() => { }" OnDragStart="() => { }" OnDragEnd="() => { }" UnknownDragAttr="1">
                    <Feedback><Box /></Feedback>
                    <Feedback><Box /></Feedback>
                </Draggable>
                <DropTarget TPayload="int" OnPanStart="() => { }" OnDragEnter="x => { }" OnDragOver="(x, a) => { }" OnDragLeave="() => { }" OnDrop="(x, a) => { }" UnknownDropAttr="1" />
                <ShortcutScope Bindings="notAnExpr" Active="notabool" UnknownScopeAttr="1" />
            </Col>
            @code { private int _x = 1; }
            """;

        (_, ImmutableArray<Diagnostic> badDiags, _) = RunGenerator([("/proj/ExtraBad.ravia", extraBad)]);
        Assert.Contains(badDiags, static d => d.Id == "RAV004" && d.GetMessage().Contains("OnPaint", StringComparison.Ordinal));
        Assert.Contains(badDiags, static d => d.Id == "RAV004" && d.GetMessage().Contains("Trigger", StringComparison.Ordinal));
        Assert.Contains(badDiags, static d => d.Id == "RAV004" && d.GetMessage().Contains("Feedback", StringComparison.Ordinal));
        Assert.True(badDiags.Length >= 8);
    }
}
