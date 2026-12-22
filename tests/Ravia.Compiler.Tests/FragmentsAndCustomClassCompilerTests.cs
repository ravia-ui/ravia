using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class FragmentsAndCustomClassCompilerTests
{
    private const string HelperComponentsCSharp = """
        using Ravia;

        namespace TestUi
        {
            public readonly struct DemoCtx
            {
                public bool Active { get; init; }
                public UiCommand Toggle { get; init; }
                public UiCommand Secondary { get; init; }
            }

            public sealed class Card : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment Header { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
                [Parameter] public RenderFragment Footer { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    Header.Invoke(ref b);
                    ChildContent.Invoke(ref b);
                    Footer.Invoke(ref b);
                }
            }

            public sealed class TemplatedHost : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment<DemoCtx> Controls { get; set; }
                [Parameter] public RenderFragment<DemoCtx> ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentId selfId = b.OwnerId;
                    var ctx = new DemoCtx { Active = true, Toggle = new UiCommand(selfId, 1), Secondary = new UiCommand(selfId, 2) };
                    Controls.Invoke(ref b, in ctx);
                    ChildContent.Invoke(ref b, in ctx);
                }
            }

            public sealed class PlainComponent : RaviaComponent
            {
                [Parameter] public string? Title { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunWithComponents(
        (string FileName, string Content)[] raviaFiles,
        string? extraCSharp = HelperComponentsCSharp)
    {
        SyntaxTree[] trees = extraCSharp is not null
            ? [CSharpSyntaxTree.ParseText(extraCSharp)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[raviaFiles.Length];
        for (int i = 0; i < raviaFiles.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + raviaFiles[i].FileName, raviaFiles[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestUi", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out _);
        return (driver.GetRunResult(), outputCompilation);
    }

    [Fact]
    public void ImplicitChildContent_NamedSlots_And_CustomClass_CompileCleanly()
    {
        const string markup = """
            @namespace TestUi
            @using Ravia
            <Col Class="w-full h-full">
                <Card Class="flex-1 p-0 rounded-none bg-transparent w-auto">
                    <Text>Implicit Body @_count</Text>
                </Card>

                <Card Class="@(_wide ? "w-full px-2" : "w-64 px-4")">
                    <Header>
                        <Text>Header Title</Text>
                    </Header>
                    <ChildContent>
                        <Text>Explicit Body</Text>
                    </ChildContent>
                    <Footer>
                        <Button OnClick="@Increment">Action</Button>
                    </Footer>
                </Card>
            </Col>
            @code {
                private int _count;
                private bool _wide = true;
                private void Increment() => _count++;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunWithComponents([("Page.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("private static global::Ravia.StyleOverride StyleOverride_N", generated, StringComparison.Ordinal);
        Assert.Contains("private static void __FragThunk_0(", generated, StringComparison.Ordinal);
        Assert.Contains("private void __FragBody_0(", generated, StringComparison.Ordinal);
        Assert.Contains("forceRender: true", generated, StringComparison.Ordinal);
        Assert.Contains(".Header", generated, StringComparison.Ordinal);
        Assert.Contains(".Footer", generated, StringComparison.Ordinal);
        Assert.Contains(".ChildContent", generated, StringComparison.Ordinal);

        // Generated C# must compile cleanly with zero Roslyn errors.
        ImmutableArray<Diagnostic> errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void TypedFragment_DefaultAndNamedContext_UiCommandDispatch_CompilesCleanly()
    {
        const string markup = """
            @namespace TestUi
            @using Ravia
            <Col>
                <TemplatedHost Class="flex-1 w-full">
                    <Controls Context="v">
                        <Row>
                            <Button OnClick="@v.Toggle" OnPointerDown="@v.Secondary">
                                @(v.Active ? "On" : "Off")
                            </Button>
                        </Row>
                    </Controls>
                </TemplatedHost>

                <TemplatedHost>
                    <Controls>
                        <Button OnClick="@context.Toggle">Default Context</Button>
                    </Controls>
                </TemplatedHost>

                <TemplatedHost Context="item">
                    <Button OnClick="@item.Toggle">Implicit Typed ChildContent</Button>
                </TemplatedHost>
            </Col>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunWithComponents([("TypedPage.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        string generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("in global::TestUi.DemoCtx v", generated, StringComparison.Ordinal);
        Assert.Contains("in global::TestUi.DemoCtx context", generated, StringComparison.Ordinal);
        Assert.Contains("in global::TestUi.DemoCtx item", generated, StringComparison.Ordinal);
        Assert.Contains("b.BindContextCommand(selfId,", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.Click, v.Toggle", generated, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.PointerDown, v.Secondary", generated, StringComparison.Ordinal);
        Assert.Contains("_ = InvokeContextCommand(slotId, in e);", generated, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void PeerRaviaComponent_AtCodeFragments_And_StandaloneInvocation_CompileCleanly()
    {
        const string panelRavia = """
            @namespace TestUi
            @using Ravia
            <Col Class="p-4 gap-2">
                @Header
                @ChildContent
                @Body(MakeCtx("hello)"))
            </Col>
            @code {
                private static DemoCtx MakeCtx(string _) => new DemoCtx { Active = true };
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment Header { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
                [Parameter] public RenderFragment<DemoCtx> Body { get; set; }
            }
            """;

        const string consumerRavia = """
            @namespace TestUi
            @using Ravia
            <Panel Class="w-full">
                <Header><Text>From Peer Ravia</Text></Header>
                <ChildContent><Text>Peer Content</Text></ChildContent>
                <Body Context="ctx"><Text>@(ctx.Active ? "Active" : "Idle")</Text></Body>
            </Panel>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunWithComponents([
            ("Panel.ravia", panelRavia),
            ("Consumer.ravia", consumerRavia),
        ]);
        Assert.Empty(result.Diagnostics);

        string panelGen = result.GeneratedTrees.Single(t => t.FilePath.Contains("Panel", StringComparison.Ordinal)).ToString();
        Assert.Contains("Header.Invoke(ref b);", panelGen, StringComparison.Ordinal);
        Assert.Contains("ChildContent.Invoke(ref b);", panelGen, StringComparison.Ordinal);
        Assert.Contains("Body.Invoke(ref b, in __fctx", panelGen, StringComparison.Ordinal);
        // No spurious whitespace text node emitted between @Header and @ChildContent.
        Assert.DoesNotContain("\" \"u8", panelGen, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void Diagnostics_RAV024_RAV025_RAV026_ReportActionableErrors()
    {
        // RAV024: mixing named slot with bare sibling (verify full message includes tag AND reason!)
        (GeneratorDriverRunResult mixed, _) = RunWithComponents([(
            "Mixed.ravia",
            "<Card><Header><Text>H</Text></Header><Text>Bare</Text></Card>")]);
        Assert.Contains(mixed.Diagnostics, d =>
            d.Id == "RAV024" &&
            d.GetMessage().Contains("Card", StringComparison.Ordinal) &&
            d.GetMessage().Contains("mix named fragment", StringComparison.Ordinal));

        // RAV024: duplicate named slot
        (GeneratorDriverRunResult dupSlot, _) = RunWithComponents([(
            "DupSlot.ravia",
            "<Card><Header><Text>1</Text></Header><Header><Text>2</Text></Header></Card>")]);
        Assert.Contains(dupSlot.Diagnostics, d =>
            d.Id == "RAV024" &&
            d.GetMessage().Contains("Duplicate fragment slot", StringComparison.Ordinal));

        // RAV024: component without ChildContent given bare children
        (GeneratorDriverRunResult noSlot, _) = RunWithComponents([(
            "NoSlot.ravia",
            "<PlainComponent><Text>Oops</Text></PlainComponent>")]);
        Assert.Contains(noSlot.Diagnostics, d =>
            d.Id == "RAV024" &&
            d.GetMessage().Contains("ChildContent", StringComparison.Ordinal));

        // RAV025: interactive variant prefix on custom component Class
        (GeneratorDriverRunResult hoverClass, _) = RunWithComponents([(
            "HoverClass.ravia",
            "<Card Class=\"w-full hover:bg-accent\" />")]);
        Assert.Contains(hoverClass.Diagnostics, d => d.Id == "RAV025");

        // RAV026: Class on custom component without [Parameter] StyleOverride Style
        (GeneratorDriverRunResult missingStyle, _) = RunWithComponents([(
            "MissingStyle.ravia",
            "<PlainComponent Class=\"w-full\" Title=\"Hi\" />")]);
        Assert.Contains(missingStyle.Diagnostics, d => d.Id == "RAV026");

        // RAV004: Context attribute on untyped RenderFragment slot
        (GeneratorDriverRunResult badCtx, _) = RunWithComponents([(
            "BadCtx.ravia",
            "<Card><Header Context=\"h\"><Text>Hi</Text></Header></Card>")]);
        Assert.Contains(badCtx.Diagnostics, d => d.Id == "RAV004");

        // RAV004: invalid Context identifier, unknown slot attribute, directive attribute, and invalid component name
        (GeneratorDriverRunResult badSlotAttrs, _) = RunWithComponents([(
            "BadSlotAttrs.ravia",
            "<TemplatedHost @bogus=\"1\" Bad-Name=\"2\"><Controls Context=\"123bad\" Extra=\"x\"><Text>Hi</Text></Controls></TemplatedHost>")]);
        Assert.True(badSlotAttrs.Diagnostics.Count(d => d.Id == "RAV004") >= 4);

        // RAV024: duplicate assignment between fragment attribute and child slot
        (GeneratorDriverRunResult dupAttrSlot, _) = RunWithComponents([(
            "DupAttrSlot.ravia",
            "<Card Header=\"@_h\"><Header><Text>Dup</Text></Header></Card>@code { private Ravia.RenderFragment _h; }")]);
        Assert.Contains(dupAttrSlot.Diagnostics, d => d.Id == "RAV024");
    }

    [Fact]
    public void CustomClass_AllStyleOverrideChannels_And_LoopedFragmentInvocation_CompileCleanly()
    {
        const string richPanel = """
            @namespace TestUi
            @using Ravia
            <Col Class="w-full">
                @foreach (int i in _items)
                {
                    <Text>Item:</Text>
                    @ChildContent
                    <Text>End</Text>
                }
            </Col>
            @code {
                private readonly int[] _items = [1, 2];
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
            }
            """;

        const string richHost = """
            @namespace TestUi
            @using Ravia
            <Col>
                <TestUi.Card Class="flex-row flex-wrap items-center justify-between relative overflow-hidden w-64 h-32 min-w-0 min-h-0 max-w-full max-h-full p-2 pt-safe pr-safe pb-safe pl-safe m-2 inset-0 flex-1 shrink-0 gap-2 rounded-lg border-2 border-subtle bg-surface text-primary text-sm font-bold leading-5 shadow-md object-cover aspect-video truncate whitespace-nowrap" />
                <Card Class="@(_safe ? "pt-safe pb-safe" : "p-0")" />
                <RichPanel Class="w-full"><Text>Inside Loop</Text></RichPanel>
            </Col>
            @code {
                private bool _safe = true;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunWithComponents([
            ("RichPanel.ravia", richPanel),
            ("RichHost.ravia", richHost),
        ]);
        Assert.Empty(result.Diagnostics);

        string panelGen = result.GeneratedTrees.Single(t => t.FilePath.Contains("RichPanel", StringComparison.Ordinal)).ToString();
        Assert.Contains("ChildContent.Invoke(ref b,", panelGen, StringComparison.Ordinal);

        string hostGen = result.GeneratedTrees.Single(t => t.FilePath.Contains("RichHost", StringComparison.Ordinal)).ToString();
        Assert.Contains("in b.SafeAreaInsets", hostGen, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void ReferencedMetadataAssembly_ComponentSlotsAndStyleOverride_AreDiscoveredViaGlobalNamespace()
    {
        // Compile ExternalVideo into a separate PE assembly (metadata reference, NOT source in the consumer compilation).
        const string externalLibSource = """
            using Ravia;
            namespace ExternalLib
            {
                public readonly struct ExtCtx { public UiCommand Action { get; init; } }
                public sealed class ExternalPlayer : RaviaComponent
                {
                    [Parameter] public StyleOverride Style { get; set; }
                    [Parameter] public RenderFragment<ExtCtx> Controls { get; set; }
                    public override void Render(scoped ref FrameBuilder b)
                    {
                        ComponentId selfId = b.OwnerId;
                        var ctx = new ExtCtx { Action = new UiCommand(selfId, 1) };
                        Controls.Invoke(ref b, in ctx);
                    }
                }
            }
            """;

        CSharpCompilation libComp = RazorParserTests.CreateBaseCompilation(CSharpSyntaxTree.ParseText(externalLibSource));
        using var peStream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emitRes = libComp.Emit(peStream);
        Assert.True(emitRes.Success, string.Join("\n", emitRes.Diagnostics));
        MetadataReference libRef = MetadataReference.CreateFromImage(peStream.ToArray());

        CSharpCompilation consumerBase = RazorParserTests.CreateBaseCompilation().AddReferences(libRef);
        const string consumerRavia = """
            @namespace ConsumerApp
            @using Ravia
            @using ExternalLib
            <ExternalPlayer Class="flex-1 w-full">
                <Controls Context="e">
                    <Button OnClick="@e.Action">Go</Button>
                </Controls>
            </ExternalPlayer>
            """;

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(
                new RazorParserTests.InMemoryAdditionalText("/proj/App.ravia", consumerRavia)),
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider("ConsumerApp", "/proj"));

        driver = driver.RunGeneratorsAndUpdateCompilation(consumerBase, out Compilation outputComp, out _);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Empty(outputComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }
}
