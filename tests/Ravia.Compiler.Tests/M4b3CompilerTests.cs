using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4b3CompilerTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunM4b3(
        (string FileName, string Content)[] files,
        string? extraCs = null)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestM4b3", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        Diagnostic[] errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(errors);

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        ms.Position = 0;
        return Assembly.Load(ms.ToArray());
    }

    [Fact]
    public void ImplementsDirective_SingleMultipleDeduplicated_AndCustomBaseClass_CompileCleanly()
    {
        const string extraCs = """
            namespace TestM4b3
            {
                public interface ITestDeactivate
                {
                    bool CanDeactivateNow { get; }
                }

                public interface IMarkerA { }
                public interface IMarkerB<T> { }
                public abstract class CustomPageBase : Ravia.RaviaComponent { }
                public partial class CustomDerivedPage : CustomPageBase { }
            }
            """;

        const string defaultBaseMarkup = """
            @namespace TestM4b3
            @using Ravia
            @implements ITestDeactivate
            @implements IMarkerA
            @implements ITestDeactivate
            @implements IMarkerB<string>

            <Box />

            @code {
                public bool CanDeactivateNow => true;
            }
            """;

        const string customBaseMarkup = """
            @namespace TestM4b3
            @using Ravia
            @implements ITestDeactivate
            @implements IMarkerA

            <Box />

            @code {
                public bool CanDeactivateNow => false;
            }
            """;

        var (result, output) = RunM4b3(
            [
                ("DirtyEditPage.ravia", defaultBaseMarkup),
                ("CustomDerivedPage.ravia", customBaseMarkup),
            ],
            extraCs);

        Assert.Empty(result.Diagnostics);

        string defaultGenerated = result.GeneratedTrees
            .Single(t => t.FilePath.Contains("DirtyEditPage", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.Contains(
            "public partial class DirtyEditPage : global::Ravia.RaviaComponent, ITestDeactivate, IMarkerA, IMarkerB<string>",
            defaultGenerated,
            StringComparison.Ordinal);

        string customGenerated = result.GeneratedTrees
            .Single(t => t.FilePath.Contains("CustomDerivedPage", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.Contains(
            "public partial class CustomDerivedPage : ITestDeactivate, IMarkerA",
            customGenerated,
            StringComparison.Ordinal);
        Assert.DoesNotContain(": global::Ravia.RaviaComponent", customGenerated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        Type ifaceType = asm.GetType("TestM4b3.ITestDeactivate")!;
        object? defaultInstance = Activator.CreateInstance(asm.GetType("TestM4b3.DirtyEditPage")!);
        Assert.True(ifaceType.IsInstanceOfType(defaultInstance));
        object? customInstance = Activator.CreateInstance(asm.GetType("TestM4b3.CustomDerivedPage")!);
        Assert.True(ifaceType.IsInstanceOfType(customInstance));
    }

    [Fact]
    public void ImplementsDirective_EmptyOrForbiddenJsInterop_EmitsDiagnostics()
    {
        const string emptyMarkup = """
            @namespace TestM4b3
            @implements

            <Box />
            """;

        var (emptyResult, _) = RunM4b3([("EmptyImplements.ravia", emptyMarkup)]);
        Assert.Contains(emptyResult.Diagnostics, d => d.Id == "RAV003");

        const string jsInteropMarkup = """
            @namespace TestM4b3
            @implements Microsoft.JSInterop.IJSRuntime

            <Box />
            """;

        var (jsResult, _) = RunM4b3([("JsImplements.ravia", jsInteropMarkup)]);
        Assert.Contains(jsResult.Diagnostics, d => d.Id == "RAV002");
    }

    [Fact]
    public void OnContextMenu_EmitsAcceptsContextMenu_WithoutClickable_AndSupportsAllHandlerForms()
    {
        const string markup = """
            @namespace TestM4b3
            @using Ravia

            <Col>
                <Row OnContextMenu="OpenNamed">
                    <Button OnClick="OnLeftClick">Click</Button>
                </Row>
                <Box OnContextMenu="OpenWithEvent" />
                @for (int i = 0; i < 2; i++)
                {
                    <Row @key="@i" OnContextMenu="e => OpenIndexed(i, e)" />
                }
            </Col>

            @code {
                public int NamedCount { get; private set; }
                public float LastX { get; private set; }
                public int LastIdx { get; private set; } = -1;

                private void OnLeftClick() { }
                private void OpenNamed() => NamedCount++;
                private void OpenWithEvent(in UiEvent e) => LastX = e.PointerX;
                private void OpenIndexed(int idx, UiEvent e) { LastIdx = idx; LastX = e.PointerX; }
            }
            """;

        var (result, output) = RunM4b3([("ContextMenuView.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees
            .Single(t => t.FilePath.Contains("ContextMenuView", StringComparison.Ordinal))
            .GetText().ToString();

        Assert.Contains("public override bool AcceptsContextMenu(int slotId)", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.ContextMenu", generated, StringComparison.Ordinal);

        // The first <Row OnContextMenu="OpenNamed"> must NOT receive InteractionFlags.Clickable.
        // Verify that OpenBox for the outer Row uses InteractionFlags.None.
        Assert.Contains("global::Ravia.InteractionFlags.None, 1", generated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestM4b3.ContextMenuView")!)!;

        // Slot 1 (Row OnContextMenu), Slot 3 (Box OnContextMenu), Slot 4 (loop Row OnContextMenu) accept context menu;
        // Slot 2 (Button OnClick) does NOT.
        Assert.True(comp.AcceptsContextMenu(1));
        Assert.False(comp.AcceptsContextMenu(2));
        Assert.True(comp.AcceptsContextMenu(3));
        Assert.True(comp.AcceptsContextMenu(4));
        Assert.False(comp.AcceptsContextMenu(99));

        comp.DispatchEvent(1, new UiEvent(UiEventKind.ContextMenu, pointerX: 10f, pointerY: 20f));
        comp.DispatchEvent(3, new UiEvent(UiEventKind.ContextMenu, pointerX: 123f, pointerY: 45f));
        Assert.Equal(1, comp.GetType().GetProperty("NamedCount")!.GetValue(comp));
        Assert.Equal(123f, comp.GetType().GetProperty("LastX")!.GetValue(comp));
    }

    [Fact]
    public void TextInput_Autofill_SupportsShorthandQualifiedDynamicAndPlaceholderOverloads_AndValidatesErrors()
    {
        const string validMarkup = """
            @namespace TestM4b3
            @using Ravia

            <Col>
                <TextInput @bind-Value="_otp" Placeholder="6-digit code" Autofill="OneTimeCode" />
                <TextInput @bind-Value="_email" Placeholder="@_dynamicPlaceholder" Autofill="AutofillContentType.Email" />
                <TextInput @bind-Value="_user" Autofill="@_dynamicAutofill" />
            </Col>

            @code {
                private string _otp = string.Empty;
                private string _email = string.Empty;
                private string _user = string.Empty;
                private string _dynamicPlaceholder = "you@example.com";
                private AutofillContentType _dynamicAutofill = AutofillContentType.Username;
            }
            """;

        var (result, output) = RunM4b3([("AutofillView.ravia", validMarkup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees
            .Single(t => t.FilePath.Contains("AutofillView", StringComparison.Ordinal))
            .GetText().ToString();

        Assert.Contains("autofill: global::Ravia.AutofillContentType.OneTimeCode", generated, StringComparison.Ordinal);
        Assert.Contains("b.TextInputWithPlaceholder(", generated, StringComparison.Ordinal);
        Assert.Contains("autofill: global::Ravia.AutofillContentType.Email", generated, StringComparison.Ordinal);
        Assert.Contains("autofill: _dynamicAutofill", generated, StringComparison.Ordinal);

        _ = EmitAssembly(output);

        const string invalidLiteral = """
            @namespace TestM4b3
            @using Ravia

            <TextInput Autofill="NotARealHint" />
            """;

        var (invalidResult, _) = RunM4b3([("InvalidAutofill.ravia", invalidLiteral)]);
        Assert.Contains(invalidResult.Diagnostics, d => d.Id == "RAV004");

        const string jsInteropAttr = """
            @namespace TestM4b3
            @using Ravia

            <TextInput Autofill="@IJSRuntime" />
            """;

        var (jsResult, _) = RunM4b3([("JsAutofill.ravia", jsInteropAttr)]);
        Assert.Contains(jsResult.Diagnostics, d => d.Id == "RAV002");
    }

    [Fact]
    public void TextRuns_DecodeStandardMarkupAndNumericEntities_WhilePreservingBareAmpersands()
    {
        const string markup = """
            @namespace TestM4b3
            @using Ravia

            <Col>
                <Text>Save &amp; Back</Text>
                <Text>Ravia &lt;Video&gt; &quot;OK&quot; &apos;s&apos;</Text>
                <Text>Dash &#8212; Hex &#x2014; Bare &amp; &amp; &amp; &amp; &amp; &amp;</Text>
                <Text>Raw &amp; Keep &amp; @_tail &amp; Raw & Back &unknown;</Text>
            </Col>

            @code {
                private string _tail = "End";
            }
            """;

        var (result, output) = RunM4b3([("EntityTextView.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees
            .Single(t => t.FilePath.Contains("EntityTextView", StringComparison.Ordinal))
            .GetText().ToString();

        Assert.Contains("\"Save & Back\"u8", generated, StringComparison.Ordinal);
        Assert.Contains("\"Ravia <Video> \\\"OK\\\" 's'\"u8", generated, StringComparison.Ordinal);
        Assert.Contains("Dash — Hex —", generated, StringComparison.Ordinal);
        Assert.Contains("Raw & Back &unknown;", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("&amp;", generated, StringComparison.Ordinal);

        _ = EmitAssembly(output);
    }
}
