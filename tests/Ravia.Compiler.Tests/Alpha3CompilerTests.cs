using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class Alpha3CompilerTests
{
    [Fact]
    public void ScrollViewController_And_VirtualizeEnsureVisible_CompileAndDiagnoseInvalid()
    {
        const string validMarkup = """
@code {
    private readonly RaviaScrollController _ctrl = new();
    private readonly int[] _items = [1, 2, 3];
    private int _selected = 1;
    private int _jumpEpoch = 2;
}
<ScrollView Direction="ScrollDirection.Horizontal" Controller="@_ctrl" Class="w-full h-32">
    <Row Class="h-full gap-2">
        <Virtualize Items="@_items"
                    Orientation="Orientation.Horizontal"
                    ItemSize="144"
                    Overscan="4"
                    EnsureVisibleIndex="@_selected"
                    EnsureVisibleMargin="48"
                    EnsureVisibleKey="@_jumpEpoch"
                    Context="n">
            <Box Class="w-[144px] h-[96px]" />
        </Virtualize>
    </Row>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> diags, string generated) = RunRazorGenerator("FilmstripAutoScroll.ravia", validMarkup);
        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(", _ctrl);", generated, StringComparison.Ordinal);
        Assert.Contains(", _selected, 48f, _jumpEpoch);", generated, StringComparison.Ordinal);

        const string literalDefaultsMarkup = """
@code {
    private readonly int[] _items = [1, 2, 3];
}
<ScrollView Direction="Vertical" Class="w-full h-64">
    <Virtualize Items="@_items"
                ItemSize="40"
                EnsureVisibleIndex="-1"
                EnsureVisibleMargin="0"
                EnsureVisibleKey="0"
                Context="n">
        <Box Class="w-full h-10" />
    </Virtualize>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> litDiags, string litGenerated) = RunRazorGenerator("LiteralEnsureVisible.ravia", literalDefaultsMarkup);
        Assert.DoesNotContain(litDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(", -1, 0f, 0);", litGenerated, StringComparison.Ordinal);

        const string invalidMarkup = """
@code {
    private readonly int[] _items = [1];
}
<ScrollView Controller="" Class="w-full h-32">
    <Virtualize Items="@_items"
                ItemSize="40"
                EnsureVisibleIndex="abc"
                EnsureVisibleMargin="-5"
                EnsureVisibleKey="@IJSRuntime"
                Context="n">
        <Box Class="w-full h-10" />
    </Virtualize>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> badDiags, _) = RunRazorGenerator("InvalidScrollAttrs.ravia", invalidMarkup);
        Assert.True(badDiags.Count(d => d.Id == "RAV004") >= 3, $"Expected >=3 RAV004 diagnostics, got {string.Join(", ", badDiags.Select(d => d.Id))}");
        Assert.Contains(badDiags, d => d.Id == "RAV002");

        const string jsControllerMarkup = """
<ScrollView Controller="@IJSRuntime" Class="w-full h-32" />
""";
        (ImmutableArray<Diagnostic> jsDiags, _) = RunRazorGenerator("JsController.ravia", jsControllerMarkup);
        Assert.Contains(jsDiags, d => d.Id == "RAV002");

        const string exprMarginMarkup = """
@code {
    private readonly int[] _items = [1, 2];
    private float _margin = 24f;
}
<ScrollView Class="w-full h-64">
    <Virtualize Items="@_items"
                ItemSize="40"
                EnsureVisibleIndex="1"
                EnsureVisibleMargin="@_margin"
                Context="n">
        <Box Class="w-full h-10" />
    </Virtualize>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> exprDiags, string exprGen) = RunRazorGenerator("ExprMargin.ravia", exprMarginMarkup);
        Assert.DoesNotContain(exprDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(", 1, _margin, 0);", exprGen, StringComparison.Ordinal);

        const string literalControllerMarkup = """
<ScrollView Controller="notAnExpression" Class="w-full h-32" />
""";
        (ImmutableArray<Diagnostic> litCtrlDiags, _) = RunRazorGenerator("LiteralController.ravia", literalControllerMarkup);
        Assert.Contains(litCtrlDiags, d => d.Id == "RAV004");

        const string badExprMarkup = """
@code {
    private readonly int[] _items = [1];
}
<ScrollView Controller="@_ctrl" Class="w-full h-32">
    <Virtualize Items="@_items"
                ItemSize="40"
                EnsureVisibleIndex="@( )"
                EnsureVisibleMargin="@IJSRuntime"
                Context="n">
        <Box Class="w-full h-10" />
    </Virtualize>
</ScrollView>
""";
        (ImmutableArray<Diagnostic> badExprDiags, _) = RunRazorGenerator("BadExprScroll.ravia", badExprMarkup);
        Assert.Contains(badExprDiags, d => d.Id == "RAV002");
        Assert.Contains(badExprDiags, d => d.Id == "RAV004");
    }

    [Fact]
    public void ScrollView_ScrollbarVisibility_EmitsEnumAndDiagnosesInvalidOrConflictingAttrs()
    {
        const string validMarkup = """
@code {
    private ScrollbarVisibility _mode = ScrollbarVisibility.Auto;
}
<Col Class="w-full h-full">
    <ScrollView ScrollbarVisibility="Auto" Class="w-full h-32" />
    <ScrollView ScrollbarVisibility="Always" Class="w-full h-32" />
    <ScrollView ScrollbarVisibility="ScrollbarVisibility.Never" Class="w-full h-32" />
    <ScrollView ScrollbarVisibility="@_mode" Class="w-full h-32" />
</Col>
""";
        (ImmutableArray<Diagnostic> okDiags, string gen) = RunRazorGenerator("ScrollbarVis.ravia", validMarkup);
        Assert.DoesNotContain(okDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("global::Ravia.ScrollbarVisibility.Auto", gen, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ScrollbarVisibility.Always", gen, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ScrollbarVisibility.Never", gen, StringComparison.Ordinal);
        Assert.Contains(", null, _mode);", gen, StringComparison.Ordinal);

        const string badEnumMarkup = """
<ScrollView ScrollbarVisibility="Sometimes" Class="w-full h-32" />
""";
        (ImmutableArray<Diagnostic> badEnumDiags, _) = RunRazorGenerator("BadScrollbarVis.ravia", badEnumMarkup);
        Assert.Contains(badEnumDiags, d => d.Id == "RAV004");

        const string conflictMarkup = """
<ScrollView ShowScrollbar="true" ScrollbarVisibility="Auto" Class="w-full h-32" />
""";
        (ImmutableArray<Diagnostic> conflictDiags, _) = RunRazorGenerator("ConflictScrollbarVis.ravia", conflictMarkup);
        Assert.Contains(conflictDiags, d => d.Id == "RAV004");
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string GeneratedSource) RunRazorGenerator(string fileName, string content)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "Alpha3CompilerTestAsm",
            syntaxTrees: [],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator();
        var additional = new InMemoryAdditionalText(fileName, content);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [additional]);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out ImmutableArray<Diagnostic> diags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string source = string.Join("\n", result.GeneratedTrees.Select(t => t.GetText().ToString()));
        return (diags, source);
    }

    [Fact]
    public void Image_Gapless_EmitsBoolArgAndDiagnosesInvalidLiteral()
    {
        const string valid = """
            @using Ravia
            <Col Class="w-full h-full">
                <Image Src="@_src" Gapless="true" Class="w-20 h-20" />
                <Image Src="@_src" Gapless="@_gapless" MaxDecodeEdge="512" Class="w-20 h-20" />
            </Col>
            @code {
                private ImageSource _src = ImageSource.None;
                private bool _gapless = true;
            }
            """;

        (ImmutableArray<Diagnostic> okDiags, string okCode) = RunRazorGenerator("GaplessImage.ravia", valid);
        Assert.DoesNotContain(okDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("gapless: true", okCode, StringComparison.Ordinal);
        Assert.Contains("gapless: _gapless", okCode, StringComparison.Ordinal);

        const string invalid = """
            @using Ravia
            <Image Src="@_src" Gapless="sometimes" Class="w-20 h-20" />
            @code {
                private ImageSource _src = ImageSource.None;
            }
            """;

        (ImmutableArray<Diagnostic> badDiags, _) = RunRazorGenerator("BadGaplessImage.ravia", invalid);
        Assert.Contains(badDiags, d => d.Id == "RAV004");
    }

    [Fact]
    public void G22_LiftedRenderFragment_IsolatesOuterDynamicStyleNodeExtScope()
    {
        const string hostStub = """
            namespace Ravia
            {
                public readonly struct ComponentId {}
                public readonly struct StyleOverride {}
                public struct FrameBuilder
                {
                    public ComponentId OwnerId => default;
                }
                public struct RenderFragment<TContext>
                {
                    public RenderFragment(object owner, ComponentId ownerId, object thunk, uint scopeKey) {}
                }
                [System.AttributeUsage(System.AttributeTargets.Property)]
                public sealed class ParameterAttribute : System.Attribute {}
                public abstract class RaviaComponent
                {
                    public abstract void Render(scoped ref FrameBuilder b);
                }
            }
            namespace Demo
            {
                public sealed class SlotHost : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public Ravia.RenderFragment<int> Template { get; set; }
                    public override void Render(scoped ref Ravia.FrameBuilder b) {}
                }
            }
            """;

        const string markup = """
            @using Ravia
            @using Demo
            <Box Style="@OuterStyle">
                <SlotHost>
                    <Template Context="idx">
                        <Box Style="@InnerStyle" />
                    </Template>
                </SlotHost>
            </Box>
            @code {
                private StyleOverride OuterStyle => default;
                private StyleOverride InnerStyle => default;
            }
            """;

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "Alpha3G22Asm",
            syntaxTrees: [CSharpSyntaxTree.ParseText(hostStub)],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator();
        var additional = new InMemoryAdditionalText("NestedStyleTemplate.ravia", markup);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [additional]);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out ImmutableArray<Diagnostic> diags);
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(t => t.GetText().ToString()));

        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        int fragIdx = generated.IndexOf("__FragBody_", StringComparison.Ordinal);
        Assert.True(fragIdx >= 0, "Expected lifted fragment body method.");
        string fragSection = generated.Substring(fragIdx);
        Assert.DoesNotContain("__ext0_ScopeExt", fragSection, StringComparison.Ordinal);
    }

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
