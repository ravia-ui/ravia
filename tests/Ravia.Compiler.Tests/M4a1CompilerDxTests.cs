using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4a1CompilerDxTests
{
    private const string HelperComponentsCs = """
        using Ravia;

        namespace TestM4
        {
            public sealed class ToggleSwitch : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public bool Checked { get; set; }
                [Parameter] public RaviaCallback<bool> CheckedChanged { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                {
                    var def = global::Ravia.Style.Default;
                    b.Box(in def, selfId.Value, 1u);
                }
            }

            public sealed class NonBindableBox : RaviaComponent
            {
                [Parameter] public string? Title { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public abstract class ThemeBaseComponent : RaviaComponent
            {
                [CascadingParameter] public ViewportInfo Viewport { get; set; }

                protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
                {
                    if (b.TryReadCascadingValue<ViewportInfo>(null, out var vp) && !vp.Equals(Viewport))
                    {
                        Viewport = vp;
                        return true;
                    }
                    return false;
                }
            }

            public sealed class ItemVm
            {
                public int RemovedId;
                public void Remove(int id) => RemovedId = id;
                public void RemoveWithEvent(int id, in UiEvent e) => RemovedId = id + (int)e.StableKey;
            }
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunM4(
        (string FileName, string Content)[] files,
        string? extraCs = HelperComponentsCs)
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
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestM4", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static void AssertCompilesWithoutErrors(Compilation compilation)
    {
        Diagnostic[] errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void MultiTernaryClass_ResponsiveVariants_And_HiddenDisplayPreserveDirection()
    {
        const string markup = """
            @namespace TestM4
            @using Ravia

            <Col Class="hidden md:flex gap-2 @(_a ? "bg-accent" : "bg-surface") @(_b ? "rounded-lg" : "rounded-none") sm:p-2 md:p-4 lg:p-6 xl:p-8 md:hover:bg-surface-hover lg:focus:ring-2">
                <Button Class="@(_a ? "md:focus:ring-2" : "bg-surface")">Save</Button>
                <Box Class="block md:hidden" />
            </Col>

            @code {
                private bool _a = true;
                private bool _b;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4([("Responsive.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("StyleFlags.DisplayNone", generated, StringComparison.Ordinal);
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Sm)", generated, StringComparison.Ordinal);
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Md)", generated, StringComparison.Ordinal);
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Lg)", generated, StringComparison.Ordinal);
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Xl)", generated, StringComparison.Ordinal);
        // Multi-segment on <Col> with hidden/md:flex must preserve Column semantics via OpenCol (no direction reset to Row).
        Assert.Contains("b.OpenCol(", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidResponsivePrefixOrder_And_UnknownBreakpoints_EmitRAV011()
    {
        const string markup = """
            <Col>
                <Box Class="hover:md:p-4" />
                <Box Class="2xl:p-4" />
                <Box Class="sm:md:p-4" />
                <Box Class="md:hover:focus:p-4" />
            </Col>
            """;

        (GeneratorDriverRunResult result, _) = RunM4([("BadResp.ravia", markup)]);
        Assert.Equal(4, result.Diagnostics.Count(d => d.Id == "RAV011"));
    }

    [Fact]
    public void DynamicStyleAttr_SupportsStyleOverrideAndFullStyle_PreservesDirectionAndGrandparentTextColor()
    {
        const string markup = """
            @namespace TestM4
            @using Ravia

            <Col Class="text-accent">
                <Col Style="@_override" Class="p-2">
                    <Text>Inherits Grandparent Accent</Text>
                </Col>
                <Row Style="@_fullStyle" Class="gap-2">
                    <Button Style="@_override">Btn</Button>
                    <ScrollView Style="@_override"><Box /></ScrollView>
                    <TextInput Style="@_override" Value="@_txt" />
                    <Popover Open="true" Style="@_override"><Box /></Popover>
                    <Image Src="https://example.com/a.png" Style="@_override" />
                    <ToggleSwitch Class="p-2 md:p-4" Style="@_override" Checked="@true" />
                </Row>
            </Col>

            @code {
                private StyleOverride _override = StyleOverride.Empty.WithWidth(Dimension.Px(120f));
                private Style _fullStyle = Style.Default with { Direction = FlexDirection.Column };
                private string _txt = "hi";
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4([("DynStyle.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("global::Ravia.RaviaStyleMerge.Apply(ref ", generated, StringComparison.Ordinal);
        // Custom component Class + Style="@expr" merges via StyleOverride.Merge.
        Assert.Contains("global::Ravia.StyleOverride.Merge(", generated, StringComparison.Ordinal);
        // <Col Style="@_override"> uses OpenBox so Style can override Direction without OpenCol clobbering it.
        Assert.Contains("b.OpenBox(in __s1", generated, StringComparison.Ordinal);
        // Grandparent text-accent color seeded onto __s1 before RaviaStyleMerge.Apply so <Text> inherits Accent!
        int style1Idx = generated.IndexOf("private static global::Ravia.Style Style_N1()", StringComparison.Ordinal);
        Assert.True(style1Idx >= 0);
        int style1End = generated.IndexOf("};", style1Idx, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Accent", generated.Substring(style1Idx, style1End - style1Idx), StringComparison.Ordinal);
    }

    [Fact]
    public void CascadingValue_CascadingParameterInheritance_And_LayoutBox_CompileCleanly()
    {
        const string consumerMarkup = """
            @namespace TestM4
            @using Ravia

            <LayoutBox Context="cardBounds" Class="w-full p-2">
                <Text>@(cardBounds.IsValid ? $"{cardBounds.Width:0}" : "...")</Text>
                <Text>@Theme / @NamedVal</Text>
            </LayoutBox>

            @code {
                [CascadingParameter]
                public string Theme { get; set; } = string.Empty;

                [CascadingParameter(Name = "Primary")]
                public int NamedVal { get; set; }
            }
            """;

        const string consumerPartialCs = """
            namespace TestM4
            {
                public partial class CascadingConsumer : ThemeBaseComponent { }
            }
            """;

        const string hostMarkup = """
            @namespace TestM4
            @using Ravia

            <CascadingValue Value="@_theme" IsFixed="false">
                <CascadingValue TValue="int" Value="@_num" Name="Primary">
                    <CascadingConsumer />
                </CascadingValue>
            </CascadingValue>

            @code {
                private string _theme = "ocean";
                private int _num = 7;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4(
            [("CascadingConsumer.ravia", consumerMarkup), ("CascadingHost.ravia", hostMarkup)],
            HelperComponentsCs + "\n" + consumerPartialCs);

        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string consumerGen = result.GeneratedTrees.First(t => t.FilePath.Contains("CascadingConsumer", StringComparison.Ordinal)).ToString();
        Assert.Contains("protected override bool ApplyCascadingParameters(scoped ref global::Ravia.FrameBuilder b)", consumerGen, StringComparison.Ordinal);
        // Inherits from ThemeBaseComponent -> calls base.ApplyCascadingParameters(ref b)!
        Assert.Contains("base.ApplyCascadingParameters(ref b)", consumerGen, StringComparison.Ordinal);
        Assert.Contains("b.TryReadCascadingValue<int>(\"Primary\", out var __cv0)", consumerGen, StringComparison.Ordinal);
        Assert.Contains("b.TryReadCascadingValue<string>(null, out var __cv1)", consumerGen, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.LayoutBox cardBounds = b.BeginLayoutBox(", consumerGen, StringComparison.Ordinal);

        string hostGen = result.GeneratedTrees.First(t => t.FilePath.Contains("CascadingHost", StringComparison.Ordinal)).ToString();
        Assert.Contains("b.PushCascadingValue(selfId,", hostGen, StringComparison.Ordinal);
        Assert.Contains("name: \"Primary\"", hostGen, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoWayBind_OnTextInput_And_CustomComponent_CompileAndDiagnoseCorrectly()
    {
        const string validMarkup = """
            @namespace TestM4
            @using Ravia

            <Col>
                <TextInput @bind-Value="_query" OnInput="@OnQueryInput" />
                <TextInput @bind-Value="_committed" @bind-Value:event="OnChange" />
                <ToggleSwitch @bind-Checked="_enabled" />
            </Col>

            @code {
                private string _query = string.Empty;
                private string _committed = string.Empty;
                private bool _enabled;
                private int _inputTicks;
                private void OnQueryInput() => _inputTicks++;
            }
            """;

        (GeneratorDriverRunResult okResult, Compilation output) = RunM4([("BindOk.ravia", validMarkup)]);
        Assert.Empty(okResult.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string gen = Assert.Single(okResult.GeneratedTrees).ToString();
        // Merged switch case: @bind-Value assigns AND invokes OnQueryInput() in ONE case!
        Assert.Contains("_query = GetInputText(in e);", gen, StringComparison.Ordinal);
        Assert.Contains("OnQueryInput();", gen, StringComparison.Ordinal);
        Assert.Contains("when e.Kind == global::Ravia.UiEventKind.Change:", gen, StringComparison.Ordinal);
        Assert.Contains("private static void __RaviaBind_0(object __owner, bool __value)", gen, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.RaviaCallback<bool>(this, __RaviaBind_0)", gen, StringComparison.Ordinal);

        // Error cases: RAV004 (Value + @bind-Value, Checked + @bind-Checked), RAV027 (missing <Prop>Changed, loop local binding).
        const string invalidMarkup = """
            @namespace TestM4
            @using Ravia

            <Col>
                <TextInput Value="@_query" @bind-Value="_query" />
                <ToggleSwitch Checked="@_enabled" @bind-Checked="_enabled" />
                <NonBindableBox @bind-Title="_query" />
                @foreach (var item in _items)
                {
                    <TextInput @bind-Value="item" />
                }
            </Col>

            @code {
                private string _query = string.Empty;
                private bool _enabled;
                private string[] _items = ["a"];
            }
            """;

        (GeneratorDriverRunResult errResult, _) = RunM4([("BindErr.ravia", invalidMarkup)]);
        Assert.True(errResult.Diagnostics.Count(d => d.Id == "RAV004") >= 2);
        Assert.True(errResult.Diagnostics.Count(d => d.Id == "RAV027") >= 2);
    }

    [Fact]
    public void CapturedKeyLambdas_EmitZeroClosureStaticThunks_And_RejectUnsupportedFormsWithRAV028()
    {
        const string okMarkup = """
            @namespace TestM4
            @using Ravia

            <Col>
                @foreach (int id in _ids)
                {
                    <Row @key="id">
                        <Button OnClick="() => Select(id)">Select</Button>
                        <Button OnClick="e => SelectWithEvent(id, e)">WithEvent</Button>
                        <Button OnClick="() => _vm.Remove(id)">VmRemove</Button>
                        <Button OnClick="(ev) => _vm.RemoveWithEvent(id, ev)">VmRemoveEv</Button>
                    </Row>
                }
            </Col>

            @code {
                private readonly int[] _ids = [1, 2, 3];
                private readonly ItemVm _vm = new();
                private int _selected;

                private void Select(int id) => _selected = id;
                private void SelectWithEvent(int id, in UiEvent e) => _selected = id + (int)e.StableKey;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4([("KeyedOk.ravia", okMarkup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string gen = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("private static void __RaviaKeyed_0(object __owner, int __arg, in global::Ravia.UiEvent e)", gen, StringComparison.Ordinal);
        Assert.Contains("private static void __RaviaKeyed_1(object __owner, int __arg, in global::Ravia.UiEvent e)", gen, StringComparison.Ordinal);
        Assert.Contains("private static void __RaviaKeyed_2(object __owner, int __arg, in global::Ravia.UiEvent e)", gen, StringComparison.Ordinal);
        Assert.Contains("private static void __RaviaKeyed_3(object __owner, int __arg, in global::Ravia.UiEvent e)", gen, StringComparison.Ordinal);
        Assert.Contains("b.BindKeyedEvent(selfId,", gen, StringComparison.Ordinal);
        Assert.Contains("_ = InvokeKeyedEvent(slotId, in e);", gen, StringComparison.Ordinal);

        // Emit to PE stream and verify ZERO compiler-generated display-class closures exist!
        using var peStream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = output.Emit(peStream);
        Assert.True(emit.Success);
        INamedTypeSymbol? compType = output.GetTypeByMetadataName("TestM4.KeyedOk");
        Assert.NotNull(compType);
        Assert.DoesNotContain(compType!.GetTypeMembers(), t => t.Name.Contains("DisplayClass", StringComparison.Ordinal));

        // Unsupported forms must emit RAV028.
        const string badMarkup = """
            @namespace TestM4
            @using Ravia

            <Col>
                <Button OnClick="() => _x++">Mutate</Button>
                <Button OnClick="() => { Select(1); }">Block</Button>
                <Button OnClick="() => FourArgs(1, 2, 3, 4)">FourArgs</Button>
                <Button OnClick="() => Ambiguous(1)">Ambiguous</Button>
                <Button OnClick="() => AsyncTaskMethod(1)">AsyncTask</Button>
                <Button OnClick="() => _a.B.C(1)">DeepChain</Button>
            </Col>

            @code {
                private int _x;
                private void Select(int id) { }
                private void FourArgs(int a, int b, int c, int d) { }
                private void Ambiguous(int a) { }
                private void Ambiguous(string a) { }
                private System.Threading.Tasks.Task AsyncTaskMethod(int a) => System.Threading.Tasks.Task.CompletedTask;
            }
            """;

        (GeneratorDriverRunResult badResult, _) = RunM4([("KeyedBad.ravia", badMarkup)]);
        Assert.Equal(6, badResult.Diagnostics.Count(d => d.Id == "RAV028"));
    }

    [Fact]
    public void LineDirectives_MapCSharpErrorsInMarkupBackToRazorSourceLine()
    {
        const string markup = """
            @namespace TestM4
            @using Ravia

            <Col>
                @if (UnknownConditionSymbol)
                {
                    <Text>Broken</Text>
                }
            </Col>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunM4([("LineMap.ravia", markup)]);
        Assert.Empty(result.Diagnostics);

        Diagnostic csErr = Assert.Single(output.GetDiagnostics(), d => d.Id == "CS0103");
        FileLinePositionSpan mapped = csErr.Location.GetMappedLineSpan();
        Assert.EndsWith("LineMap.ravia", mapped.Path, StringComparison.Ordinal);
        // `@if (UnknownConditionSymbol)` is on 1-based line 5 (0-based line 4).
        Assert.Equal(4, mapped.StartLinePosition.Line);
    }

    [Fact]
    public void EdgeCases_MultiSegmentTextInheritance_CustomResponsiveClass_AndDiagnostics()
    {
        // 1. Multi-segment dynamic text inheritance + custom component responsive/multi-ternary Class + GpuViewport/VideoSurface/NativeHost/Tooltip Style="@expr" + VideoSurface keyed lambda.
        const string richMarkup = """
            @namespace TestM4
            @using Ravia

            <Col Class="text-accent @(_a ? "text-lg font-bold leading-6 truncate" : "text-sm font-normal leading-5") @(_b ? "p-2" : "p-4")">
                <Col Class="m-1 @(_a ? "gap-2" : "gap-4") @(_b ? "rounded-lg" : "rounded-none")">
                    <Text>All 6 inherited dynamic text properties</Text>
                    <Tooltip Style="@_ov">
                        <Text>Tip</Text>
                    </Tooltip>
                </Col>
                <Col Class="text-lg font-semibold leading-6 text-[#112233] whitespace-nowrap text-ellipsis">
                    <Col Class="p-1 @(_a ? "m-1" : "m-2") @(_b ? "gap-1" : "gap-2")">
                        <Text>All 6 inherited static text properties</Text>
                    </Col>
                </Col>
                <ToggleSwitch Class="p-2 @(_a ? "sm:w-full md:px-4" : "sm:w-1/2") @(_b ? "lg:m-2" : "")"
                              Style="@_ov"
                              Checked="@_a" />
                <ToggleSwitch Class="@(_a ? "w-full" : "w-64")" Checked="@_a" />
                <GpuViewport Viewport="@_vp" Style="@_ov"><Text>HUD</Text></GpuViewport>
                <VideoSurface Style="@_ov" OnEnded="() => OnVideoDone(_id)"><Text>Overlay</Text></VideoSurface>
                <NativeHost Host="@_nh" Style="@_ov"><Text>Controls</Text></NativeHost>
                <Button OnClick="() => HandleText(GetLabel(_id, 'a'))">NestedArgs</Button>
                <CascadingValue Value="literal-theme" Name="@_nameExpr" IsFixed="true" @key="_id">
                    <LayoutBox Class="p-2" Style="@_ov" AriaLabel="MeasuredPanel" @key="_id">
                        <Text>@bounds.Width</Text>
                    </LayoutBox>
                </CascadingValue>
            </Col>

            @code {
                private bool _a = true;
                private bool _b;
                private int _id = 5;
                private string _nameExpr = "DynName";
                private StyleOverride _ov = StyleOverride.Empty.WithWidth(Dimension.Px(100f));
                private IGpuViewport? _vp;
                private INativeHostSurface? _nh;
                private void OnVideoDone(int id) { }
                private void HandleText(string s) { }
                private string GetLabel(int id, char sep) => id.ToString();
            }
            """;

        (GeneratorDriverRunResult richResult, Compilation richOutput) = RunM4([("RichEdge.ravia", richMarkup)]);
        Assert.Empty(richResult.Diagnostics);
        AssertCompilesWithoutErrors(richOutput);

        // 2. Diagnostic edge cases: RAV004/RAV025/RAV027/RAV028 across CascadingValue, LayoutBox, Style, @bind-*, and custom components.
        const string diagMarkup = """
            @namespace TestM4
            @using Ravia

            <Col>
                <Box Style="not-an-expr" />
                <CascadingValue TValue="" UnknownAttr="x" />
                <LayoutBox Context="123bad" UnknownAttr="x" />
                <TextInput @bind-Value="_txt" @bind-Value:event="OnBlur" />
                <ToggleSwitch Class="hover:bg-accent" Checked="@_a" />
                <ToggleSwitch Class="p-2" Style="not-an-expr" Checked="@_a" />
                <ToggleSwitch @bind-Checked:event="OnChange" />
                <ToggleSwitch @bind-Checked="" />
                @for (int i = 0; i < 2; i++)
                {
                    <TextInput @bind-Value="i" />
                }
            </Col>

            @code {
                private bool _a;
                private string _txt = string.Empty;
            }
            """;

        (GeneratorDriverRunResult diagResult, _) = RunM4([("DiagEdge.ravia", diagMarkup)]);
        Assert.Contains(diagResult.Diagnostics, d => d.Id == "RAV004");
        Assert.Contains(diagResult.Diagnostics, d => d.Id == "RAV025");
        Assert.Contains(diagResult.Diagnostics, d => d.Id == "RAV027");

        // 3. Partial .ravia.cs metadata extraction (CascadingParameter, RaviaCallback<T>, interface Member.Method(arg), ValueTask rejection).
        const string partialPeerCs = """
            namespace TestM4
            {
                public interface IActions
                {
                    void Trigger(int id);
                    System.Threading.Tasks.ValueTask TriggerAsync(int id);
                }

                public sealed class ActionHost : IActions
                {
                    public void Trigger(int id) { }
                    public System.Threading.Tasks.ValueTask TriggerAsync(int id) => System.Threading.Tasks.ValueTask.CompletedTask;
                }

                public partial class PartialPeer
                {
                    [CascadingParameter(Name = "Ctx")]
                    public string? Ctx { get; set; }

                    [Parameter]
                    public int Count { get; set; }

                    [Parameter]
                    public RaviaCallback<int> CountChanged { get; set; }

                    private IActions _actions = new ActionHost();
                    private int _id = 1;
                }
            }
            """;

        const string partialPeerRavia = """
            @namespace TestM4
            @using Ravia

            <Col>
                <Button OnClick="() => _actions.Trigger(_id)">Go</Button>
                <Text>@Ctx</Text>
            </Col>
            """;

        const string partialHostRavia = """
            @namespace TestM4
            @using Ravia

            <PartialPeer @bind-Count="_total" />

            @code {
                private int _total = 3;
            }
            """;

        (GeneratorDriverRunResult peerResult, Compilation peerOut) = RunM4(
            [("PartialPeer.ravia", partialPeerRavia), ("PartialHost.ravia", partialHostRavia)],
            HelperComponentsCs + "\n" + partialPeerCs);
        Assert.Empty(peerResult.Diagnostics);
        AssertCompilesWithoutErrors(peerOut);
    }

    [Fact]
    public void Round1Regressions_Nullability_KeyedLambdas_BindValidation_UnprefixedEvents_AndStyles()
    {
        // 1. Nullable RaviaCallback<string?>, [CascadingParameter] IReadOnlyList<string?>, void Select(string?),
        //    nullable _vm?.Remove(id) & _vm!.Remove(id), verbatim string arg, this._enabled bind,
        //    unprefixed event with "@" / "@@", and custom component OnBoardingText="Step (1".
        const string extraCs = """
            namespace TestM4
            {
                public sealed class NullableChild : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public string? Label { get; set; }
                    [Ravia.Parameter] public Ravia.RaviaCallback<string?> LabelChanged { get; set; }
                    [Ravia.Parameter] public string OnBoardingText { get; set; } = string.Empty;
                    [Ravia.Parameter] public string OnError { get; set; } = string.Empty;
                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }

                public partial class NullableHost
                {
                    [Ravia.CascadingParameter]
                    public System.Collections.Generic.IReadOnlyList<string?>? Items { get; set; }
                }
            }
            """;

        const string okRavia = """
            @namespace TestM4
            @using Ravia
            @using System.Collections.Generic

            <Col Class="p-4 md:pt-safe @(_a ? "pt-safe" : "") @(_b ? "rounded-lg" : "")">
                <Box Class="shadow-danger @(_a ? "p-2" : "p-4") @(_b ? "shadow-md" : "")" />
                <Box Class="shadow-md shadow-danger md:ring-2 hover:shadow-lg" />
                <NullableChild @bind-Label="this._label" OnBoardingText="Step (1" OnError="Failed (step 1" />
                <ToggleSwitch @bind-Checked="_flags[_id]" />
                <Button OnClick="() => Select(_label)">NullArg</Button>
                <Button OnClick="() => _optVm?.Remove(_id)">NullCond</Button>
                <Button OnClick="() => _optVm!.Remove(_id)">NullForgive</Button>
                <Button OnClick="() => Select(@"C:\dir\")">Verbatim</Button>
                <Button OnClick="() => Select("@alice")">AtInEvent</Button>
                <Button OnClick="() => Select("a@@b")">DoubleAtInEvent</Button>
            </Col>

            @code {
                [CascadingParameter] public IReadOnlyList<string[]>? Matrix { get; set; }
                [CascadingParameter] public IReadOnlyList<(int, string)>? Pairs { get; set; }
                private bool _a = true;
                private bool _b = true;
                private int _id = 0;
                private bool[] _flags = [false];
                private string? _label;
                private ItemVm? _optVm;

                private void Select(string? key) => _label = key;
            }
            """;

        (GeneratorDriverRunResult okRes, Compilation okOut) = RunM4(
            [("NullableHost.ravia", okRavia)],
            HelperComponentsCs + "\n" + extraCs);
        Assert.Empty(okRes.Diagnostics);
        // Zero errors AND zero nullable CS86xx warnings!
        Assert.DoesNotContain(okOut.GetDiagnostics(), d =>
            d.Severity == DiagnosticSeverity.Error ||
            d.Id.StartsWith("CS86", StringComparison.Ordinal));

        string gen = Assert.Single(okRes.GeneratedTrees).ToString();
        Assert.Contains("private static void __RaviaBind_0(object __owner, string? __value)", gen, StringComparison.Ordinal);
        Assert.Contains("this._label = __value;", gen, StringComparison.Ordinal);
        Assert.DoesNotContain("__self.this.", gen, StringComparison.Ordinal);
        Assert.Contains("((NullableHost)__owner)._optVm?.Remove(__arg);", gen, StringComparison.Ordinal);
        Assert.Contains("((NullableHost)__owner)._optVm!.Remove(__arg);", gen, StringComparison.Ordinal);
        Assert.Contains("s.Padding.Right", gen, StringComparison.Ordinal);

        // 2. Malformed keyed lambdas (multi-statement, call-chain, unbalanced parens) -> RAV028;
        //    indexer local _rows[i] & tuple foreach (var (k, v) in ...) -> RAV027.
        const string badRavia = """
            @namespace TestM4
            @using Ravia

            <Col>
                <Button OnClick="() => Select(1); Select(2)">MultiStmt</Button>
                <Button OnClick="() => GetVm().Remove(1)">CallChain</Button>
                @for (int i = 0; i < _rows.Length; i++)
                {
                    <TextInput @bind-Value="_rows[i]" />
                }
                @foreach (var (k, v) in _pairs)
                {
                    <TextInput @bind-Value="_map[k]" />
                }
            </Col>

            @code {
                private string[] _rows = ["a"];
                private (int, string)[] _pairs = [(1, "a")];
                private System.Collections.Generic.Dictionary<int, string> _map = new();
                private ItemVm GetVm() => new();
                private void Select(int id) { }
            }
            """;

        (GeneratorDriverRunResult badRes, _) = RunM4([("BadRound1.ravia", badRavia)]);
        Assert.Equal(2, badRes.Diagnostics.Count(d => d.Id == "RAV028"));
        Assert.Equal(2, badRes.Diagnostics.Count(d => d.Id == "RAV027"));

        // 3. Verify emitted C# shadow & ring separation (M6c.1a D3):
        //    (a) multi-segment `shadow-danger @(_a ? "p-2" : "p-4") @(_b ? "shadow-md" : "")` does NOT overwrite Danger with ThemeColorId.Shadow;
        //    (b) `shadow-md shadow-danger md:ring-2 hover:shadow-lg` keeps Danger on Style.ShadowColor untouched while md:ring-2 emits in its dedicated NodeEffectPatch ring slot!
        Assert.DoesNotContain("ThemeColorId.Shadow", gen, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Danger", gen, StringComparison.Ordinal);
        Assert.Contains("NodeEffectPatchMask.RingShadow", gen, StringComparison.Ordinal);
        int hoverIdx = gen.LastIndexOf("_Hover(", StringComparison.Ordinal);
        Assert.True(hoverIdx >= 0);
        int hoverEnd = gen.IndexOf("};", hoverIdx, StringComparison.Ordinal);
        string hoverMethod = gen.Substring(hoverIdx, hoverEnd - hoverIdx);
        Assert.DoesNotContain("ShadowColor", hoverMethod, StringComparison.Ordinal);
    }

    [Fact]
    public void NonAssignableBindExpressions_EmitRav027()
    {
        const string markup = """
            @namespace TestM4
            @using Ravia

            <Col>
                <TextInput @bind-Value="_text + _suffix" />
                <TextInput @bind-Value="GetText()" />
                <TextInput @bind-Value="_cond ? _text : _suffix" />
                <TextInput @bind-Value="_holder?.Text" />
                <TextInput @bind-Value="(_text + _suffix)" />
                <ToggleSwitch @bind-Checked="!_cond" />
                @foreach (string key in _keys)
                {
                    <TextInput @bind-Value='_map[$"{key}"]' />
                    <TextInput @bind-Value='_map[$"p_{key.ToUpperInvariant()}"]' />
                }
            </Col>

            @code {
                private bool _cond;
                private string _text = string.Empty;
                private string _suffix = string.Empty;
                private string[] _keys = ["a"];
                private System.Collections.Generic.Dictionary<string, string> _map = new();
                private TextHolder? _holder;
                private string GetText() => _text;
                private sealed class TextHolder { public string Text { get; set; } = string.Empty; }
            }
            """;

        (GeneratorDriverRunResult result, _) = RunM4([("NonAssignableBind.ravia", markup)]);
        Assert.Equal(8, result.Diagnostics.Count(d => d.Id == "RAV027"));
    }
}
