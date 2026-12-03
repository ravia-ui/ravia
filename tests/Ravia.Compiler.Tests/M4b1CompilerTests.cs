using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4b1CompilerTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunM4b(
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
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestM4b", "/proj");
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
    public void GridRippleIconTextAreaAndAnimatedPresenceCallback_CompileAndExecuteZeroClosure()
    {
        const string markup = """
            @namespace TestM4b
            @using Ravia

            <Col Class="w-full h-full gap-2 text-accent text-xl">
                <Row Class="grid grid-cols-3 md:grid-auto-fit-[180px] gap-2">
                    <Box Class="col-span-2 row-span-2 bg-surface ripple" />
                    <Box Class="col-span-full bg-surface-elevated @(_accentRipple ? "ripple-accent" : "ripple-none")" />
                    <Box Class="grid grid-cols-2 md:flex md:flex-col" />
                </Row>
                <Icon Name="Search" Class="w-5 h-5" AriaLabel="Find" />
                <Icon Path="M 4 12 L 20 12" ViewBox="24" StrokeWidth="2" Class="w-6 h-6 text-primary ripple" />
                <TextArea @bind-Value="_notes" Rows="3" ReadOnly="false" Placeholder="Type here..." OnSubmit="HandleSubmit" Class="w-full p-2" />
                <AnimatedPresence Visible="@_visible" OnExitComplete="HandleExited">
                    <Button OnClick="HandleSubmit" Class="px-3 py-1 ripple-accent">Done</Button>
                </AnimatedPresence>
            </Col>

            @code {
                private bool _accentRipple = true;
                private bool _visible = true;
                private string _notes = "Hello\nWorld";
                public int ExitedCount;
                public int SubmitCount;

                public void HidePanel()
                {
                    _visible = false;
                    StateHasChanged();
                }

                private void HandleSubmit() => SubmitCount++;
                private void HandleExited() => ExitedCount++;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4b([("Showcase.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single().GetText().ToString();
        Assert.Contains("__Callback_", generated, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.RaviaCallback(this, __Callback_", generated, StringComparison.Ordinal);
        Assert.Contains("b.Icon(", generated, StringComparison.Ordinal);
        Assert.Contains("b.IconPath(", generated, StringComparison.Ordinal);
        Assert.Contains("b.TextArea(", generated, StringComparison.Ordinal);
        Assert.Contains("InteractionFlags.Ripple", generated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        Type compType = asm.GetType("TestM4b.Showcase")!;
        var comp = (RaviaComponent)Activator.CreateInstance(compType)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();

        // Verify <Icon Name="Search"> inherited TextColor (Accent) but NOT parent text-xl FontSize (20f -> must stay ViewBox 24f).
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        bool sawSearchIcon = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Icon && nodes[i].IconId == RaviaIcon.Search)
            {
                sawSearchIcon = true;
                Assert.Equal(24f, nodes[i].Style.FontSize);
                Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), nodes[i].Style.TextColor);
            }
        }

        Assert.True(sawSearchIcon);

        // Verify <AnimatedPresence OnExitComplete="HandleExited"> invokes static thunk after exit + prune.
        compType.GetMethod("HidePanel")!.Invoke(comp, null);
        RenderOnce();
        for (int i = 0; i < 30; i++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderOnce();
        }

        Assert.Equal(1, (int)compType.GetField("ExitedCount")!.GetValue(comp)!);
    }

    [Fact]
    public void M4b1Compiler_QualifiedIconDynamicAttributesCustomComponentFlexBasisAndTextAreaBindOnChange()
    {
        const string markup = """
            @namespace TestM4b
            @using Ravia

            <Col Class="@(_err ? "text-danger" : "text-accent")">
                <Row Class="grid-auto-fit-xs sm:grid-auto-fit-sm md:grid-auto-fit-md lg:grid-auto-fit-lg xl:grid-auto-fit-xl">
                    <Icon Name="RaviaIcon.Folder" Class="w-5 h-5" @key="_k" AriaLabel="@_lbl" OnClick="HandleClick" />
                    <Icon Name="global::Ravia.RaviaIcon.Star" Class="w-5 h-5" />
                    <Icon Name="@_dynIcon" Class="w-5 h-5" />
                    <Icon Path="@_dynPath" ViewBox="@_vb" StrokeWidth="@_sw" Class="w-6 h-6" />
                </Row>
                <Box Class="col-span-2 md:flex-1" />
                <TextArea @bind-Value="_notes" @bind-Value:event="OnChange" Placeholder="@_ph" Rows="@_rows" ReadOnly="@_ro" @key="_k" AriaLabel="@_lbl" Class="w-full focus:ring-2" />
                <TextArea Value="StaticVal" OnInput="HandleInput" OnChange="HandleChange" Class="w-full" />
                <AnimatedPresence Visible="@true" Class="flex-1 basis-64">
                    <Text>Inside</Text>
                </AnimatedPresence>
            </Col>

            @code {
                private bool _err;
                private int _k = 1;
                private string _lbl = "Label";
                private RaviaIcon _dynIcon = RaviaIcon.Check;
                private string _dynPath = "M 2 2 L 22 22";
                private float _vb = 24f;
                private float _sw = 2f;
                private string _notes = "Initial";
                private string _ph = "Write...";
                private int _rows = 5;
                private bool _ro;
                private void HandleClick() { }
                private void HandleInput(UiEvent e) { }
                private void HandleChange(UiEvent e) { }
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4b([("AdvancedM4b.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single().GetText().ToString();
        Assert.Contains("global::Ravia.RaviaIcon.Folder", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.RaviaIcon.Star", generated, StringComparison.Ordinal);
        Assert.Contains("b.TextAreaWithPlaceholder(", generated, StringComparison.Ordinal);
        Assert.Contains("applyDefaultFocusRing: false", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.Change", generated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        Type compType = asm.GetType("TestM4b.AdvancedM4b")!;
        var comp = (RaviaComponent)Activator.CreateInstance(compType)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(900f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        // At md (900pt), <Box Class="col-span-2 md:flex-1"> cleared GridItemSpan and preserved FlexBasis == 0px.
        bool foundClearedFlexBox = false;
        foreach (ElementNode n in arena.ActiveNodes)
        {
            if (n.Kind == ElementKind.Container &&
                n.Style.FlexGrow == 1f &&
                n.Style.GridColSpan == 0 &&
                n.Style.FlexBasis.Unit == DimensionUnit.Pixels &&
                n.Style.FlexBasis.Value == 0f)
            {
                foundClearedFlexBox = true;
            }
        }

        Assert.True(foundClearedFlexBox, "md:flex-1 must clear col-span-2 while preserving FlexBasis.");
    }

    [Theory]
    [InlineData("<Box Class=\"grid-cols-0\" />", "RAV012")]
    [InlineData("<Box Class=\"grid-cols-13\" />", "RAV012")]
    [InlineData("<Box Class=\"grid-auto-fit-[0px]\" />", "RAV012")]
    [InlineData("<Box Class=\"col-span-99\" />", "RAV012")]
    [InlineData("<Box Class=\"row-span-0\" />", "RAV012")]
    [InlineData("<Box Class=\"hover:ripple\" />", "RAV012")]
    [InlineData("<Box Class=\"md:ripple-accent\" />", "RAV012")]
    [InlineData("<Icon />", "RAV004")]
    [InlineData("<Icon Name=\"Search\" Path=\"M 0 0\" />", "RAV004")]
    [InlineData("<Icon Name=\"123Bad\" />", "RAV004")]
    [InlineData("<Icon Path=\"M 0 0\" ViewBox=\"abc\" />", "RAV004")]
    [InlineData("<Icon Path=\"M 0 0\" StrokeWidth=\"-1\" />", "RAV004")]
    [InlineData("<Icon Name=\"Search\" UnknownAttr=\"1\" />", "RAV004")]
    [InlineData("<Icon Name=\"Search\"><Text>No</Text></Icon>", "RAV003")]
    [InlineData("<TextArea><Text>No</Text></TextArea>", "RAV003")]
    [InlineData("<TextArea IsPassword=\"true\" />", "RAV004")]
    [InlineData("<TextArea Value=\"a\" @bind-Value=\"_notes\" />", "RAV004")]
    [InlineData("<TextArea @bind-Value=\"_notes\" @bind-Value:event=\"OnClick\" />", "RAV004")]
    [InlineData("<TextArea Rows=\"abc\" />", "RAV004")]
    [InlineData("<TextArea UnknownAttr=\"1\" />", "RAV004")]
    [InlineData("<AnimatedPresence Visible=\"@true\" OnExitComplete=\"() => Close()\" />", "RAV020")]
    [InlineData("<AnimatedPresence Visible=\"@true\" Class=\"ripple\" />", "RAV029")]
    public void InvalidM4bMarkup_EmitsExpectedDiagnostics(string snippet, string expectedDiagId)
    {
        string markup = $$"""
            @namespace TestM4b
            @using Ravia

            <Col>
                {{snippet}}
            </Col>

            @code {
                private string _notes = "";
                private void Close() { }
            }
            """;

        (GeneratorDriverRunResult result, _) = RunM4b([("Bad.ravia", markup)]);
        Assert.Contains(result.Diagnostics, d => d.Id == expectedDiagId);
    }
}
