using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class RazorGeneratorAndCachingTests
{
    [Fact]
    public void UnrelatedEdit_PreservesIncrementalGeneratorCache()
    {
        const string razorA = """
            <Col Class="p-4 bg-app">
                <Text Class="text-primary">Hello A</Text>
            </Col>
            """;
        const string razorB = """
            <Col Class="p-2 bg-surface">
                <Text Class="text-secondary">Hello B</Text>
            </Col>
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp1 = RazorParserTests.CreateBaseCompilation(
            CSharpSyntaxTree.ParseText("namespace TestApp; public static class Helper { public static int V => 1; }", parseOpts));

        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/Components/Card.razor", razorA),
            new RazorParserTests.InMemoryAdditionalText("/proj/Pages/Card.razor", razorB));

        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts,
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        // Run 1: Both same-named .razor files in different folders generate distinct HintNames and compile with 0 errors.
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out Compilation outComp1, out ImmutableArray<Diagnostic> genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        GeneratorRunResult run1 = driver.GetRunResult().Results.Single();
        Assert.Equal(2, run1.GeneratedSources.Length);
        Assert.NotEqual(run1.GeneratedSources[0].HintName, run1.GeneratedSources[1].HintName);

        // Run 2: Edit an unrelated C# syntax tree -> all generator outputs must be Cached/Unchanged!
        SyntaxTree updatedCs = CSharpSyntaxTree.ParseText("namespace TestApp; public static class Helper { public static int V => 2; }", parseOpts);
        CSharpCompilation comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees.Single(), updatedCs);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out Compilation outComp2, out ImmutableArray<Diagnostic> genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        GeneratorRunResult run2 = driver.GetRunResult().Results.Single();
        var outputReasons = run2.TrackedOutputSteps
            .SelectMany(kvp => kvp.Value)
            .SelectMany(step => step.Outputs)
            .Select(o => o.Reason)
            .ToList();
        Assert.NotEmpty(outputReasons);
        Assert.All(outputReasons, r => Assert.True(
            r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged,
            $"Expected Cached/Unchanged, got {r}"));
    }

    [Fact]
    public void GeneratedCode_EnforcesHotReloadRules_NoStaticFieldsOrClosures()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Col Class="p-4 gap-y-2 bg-surface">
                <Text Class="text-primary font-bold">Static Title</Text>
                <Text Class="text-accent">@($"Count: {_count}")</Text>
                <Button Class="px-3 py-1 bg-accent hover:bg-accent-hover rounded-md" OnClick="Increment">+1</Button>
                <Button Class="px-3 py-1 bg-surface-elevated rounded-md" OnClick="Select(e)">Pick</Button>
            </Col>
            @code {
                private int _count;
                private void Increment() { _count++; StateHasChanged(); }
                private void Select(in UiEvent e) { _ = e.StableKey; }
            }
            """;

        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/Counter.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        // Generated C# must compile cleanly against real Ravia metadata with 0 errors and 0 warnings!
        ImmutableArray<Diagnostic> compileDiags = outComp.GetDiagnostics();
        Assert.Empty(compileDiags.Where(d => d.Severity >= DiagnosticSeverity.Warning));

        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();

        // Mandatory Hot Reload Rule #1: pure static Style methods, NEVER static readonly Style fields
        Assert.Contains("private static global::Ravia.Style Style_", generated);
        Assert.DoesNotContain("static readonly", generated);

        // Mandatory Hot Reload Rule #2: explicit DispatchEvent(int, in UiEvent) switch, ZERO event lambdas
        Assert.Contains("public override void DispatchEvent(int slotId, in global::Ravia.UiEvent e)", generated);
        Assert.Contains("switch (slotId)", generated);
        Assert.Contains("Increment();", generated);
        Assert.Contains("Select(in e);", generated);
        int dispatchIdx = generated.IndexOf("public override void DispatchEvent", StringComparison.Ordinal);
        int styleIdx = generated.IndexOf("private static global::Ravia.Style Style_", StringComparison.Ordinal);
        string renderAndDispatch = generated.Substring(0, styleIdx);
        Assert.True(dispatchIdx > 0 && styleIdx > dispatchIdx);
        Assert.DoesNotContain("=>", renderAndDispatch);

        // Zero-GC text paths: UTF-8 literal + unwrapped @($"...")
        Assert.Contains("\"Static Title\"u8", generated);
        Assert.Contains("b.Text(Style_N2(), $\"Count: {_count}\"", generated);
        Assert.DoesNotContain("$\"{$\"", generated);

        // #line directive & XML doc hygiene
        Assert.Contains("#line 10 \"/proj/Counter.razor\"", generated);
        Assert.Contains("/// <inheritdoc />", generated);
    }

    [Fact]
    public void AllEventKinds_ButtonElementChildren_NestedLoops_AndInvalidHandlers_EmitCorrectly()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Col Class="p-2">
                <Box Class="p-2"
                     OnPointerEnter="Enter"
                     OnPointerLeave="Leave"
                     OnPointerDown="Down(e)"
                     OnPointerUp="Up(e)"
                     OnFocus="Focused"
                     OnBlur="Blurred"
                     OnKeyDown="Keyed(e)"
                     OnScroll="Scrolled(e)">
                    <Text />
                </Box>
                <Button Class="px-2 py-1 bg-accent" OnClick="this.Submit">
                    <Box Class="w-2 h-2 bg-success rounded-full" />
                    <Text Class="text-primary">Save \"now\"\n</Text>
                </Button>
                @foreach (int row in _rows)
                {
                    @foreach (int col in _cols)
                    {
                        <Text>Cell @row:@col</Text>
                    }
                }
            </Col>
            @code {
                private static readonly int[] _rows = [1, 2];
                private static readonly int[] _cols = [3, 4];
                private void Enter() { }
                private void Leave() { }
                private void Down(in UiEvent e) { _ = e; }
                private void Up(in UiEvent e) { _ = e; }
                private void Focused() { }
                private void Blurred() { }
                private void Keyed(in UiEvent e) { _ = e; }
                private void Scrolled(in UiEvent e) { _ = e; }
                private void Submit() { }
            }
            """;

        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/Events.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.Contains("InteractionFlags.Scrollable", generated);
        Assert.Contains("InteractionFlags.KeyInput", generated);
        Assert.Contains("this.Submit();", generated);
        Assert.Contains("Down(in e);", generated);
        Assert.Contains("Scrolled(in e);", generated);
        Assert.Contains("__ravia_iter_0", generated);
        Assert.Contains("__ravia_iter_1", generated);

        // Invalid event handlers -> RAV020
        GeneratorDriverRunResult badEvents = RazorParserTests.RunGenerator("BadEvents.razor", """
            <Col>
                <Button OnClick="Call(1)">A</Button>
                <Button OnClick="">B</Button>
                <Button OnClick="123Bad">C</Button>
            </Col>
            """);
        Assert.Equal(3, badEvents.Diagnostics.Count(d => d.Id == "RAV020"));
    }

    [Fact]
    public void SwitchStringCharLabels_TernaryTextInterpolation_AndTargetTypedParameters_CompileCleanly()
    {
        const string childRazor = """
            @namespace TestApp
            @using Ravia
            <Col>
                <Text>@Subtitle</Text>
                <Text>@Count</Text>
            </Col>
            @code {
                [Parameter] public string? Subtitle { get; set; }
                [Parameter] public int Count { get; set; }
                [Parameter] public int[] Items { get; set; } = [];
                [Parameter] public System.Text.StringBuilder Config { get; set; } = new();
            }
            """;

        const string parentRazor = """
            @namespace TestApp
            @using Ravia
            <Col>
                <Text>Status: @(_active ? "On" : "Off")</Text>
                @switch (_route)
                {
                    @* route switch *@
                    case "home":
                        <Text>Home</Text>
                        break;
                    case "settings":
                        <Text>Settings</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
                @switch (_letter)
                {
                    case 'a':
                        <Text>Letter A</Text>
                        break;
                }
                <TargetChild Subtitle="@null" Count="@default" Items="@([1, 2, 3])" Config="@(new())" />
            </Col>
            @code {
                private bool _active = true;
                private string _route = "home";
                private char _letter = 'a';
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/TargetChild.razor", childRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/ParentView.razor", parentRazor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
    }

    [Fact]
    public void CommentSplitInterpolation_VerbatimInterpolation_AndReversedRowCol_EmitZeroGcAndPreserveDirection()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Col Class="flex-col-reverse">
                <Row Class="flex-row-reverse">
                    <Text>@* counter *@ @($"Frame #{_n}")</Text>
                    <Text>@($@"Raw {_n}")</Text>
                    <Text>@(@$"Alt {_n}")</Text>
                </Row>
            </Col>
            @code {
                private int _n = 7;
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/ReverseAndComments.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        string src = driver.GetRunResult().GeneratedTrees.Single().ToString();
        // Comment-split whitespace coalesced -> top-level @($"...") unwrapped with zero extra space or string alloc!
        Assert.Contains("b.Text(Style_N2(), $\"Frame #{_n}\"", src);
        Assert.Contains("b.Text(Style_N3(), $@\"Raw {_n}\"", src);
        Assert.Contains("b.Text(Style_N4(), @$\"Alt {_n}\"", src);
        Assert.DoesNotContain("$\" {($\"", src);
        // Reversed Row/Col emit OpenBox/CloseBox instead of OpenRow/OpenCol so Direction isn't clobbered!
        Assert.Contains("b.OpenBox(Style_N0()", src);
        Assert.Contains("b.OpenBox(Style_N1()", src);
        Assert.Contains("Direction = global::Ravia.FlexDirection.ColumnReverse", src);
        Assert.Contains("Direction = global::Ravia.FlexDirection.RowReverse", src);
    }

    [Fact]
    public void SwitchRelationalAndPropertyPatterns_DirectiveComments_AndNullableKeys_CompileCleanly()
    {
        const string razor = """
            @namespace TestApp // trailing namespace comment
            @using Ravia // trailing using comment
            <Col>
                @switch (_score)
                {
                    case < 0:
                        <Text>Neg</Text>
                        break;
                    case > 0 and < 10:
                        <Text>Low</Text>
                        break;
                    case int n when n < 100:
                        <Text>Mid</Text>
                        break;
                    default:
                        <Text>High</Text>
                        break;
                }
                @switch (_label)
                {
                    case { Length: > 0 }:
                        <Box @key="_nullableId" />
                        break;
                    default:
                        <Box @key="_nullableGuid" />
                        break;
                }
            </Col>
            @code {
                private int _score = 5;
                private string _label = "ok";
                private int? _nullableId = 42;
                private global::System.Guid? _nullableGuid = null;
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/SwitchPatternsAndKeys.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        string src = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.Contains("namespace TestApp;", src);
        Assert.Contains("using Ravia;", src);
        Assert.Contains("case < 0:", src);
        Assert.Contains("case > 0 and < 10:", src);
        Assert.Contains("case { Length: > 0 }:", src);

        // Forbidden static/alias JS interop using must emit RAV002.
        GeneratorDriverRunResult jsUsing = RazorParserTests.RunGenerator("BadUsing.razor", """
            @using static Foo.IJSRuntime
            <Box />
            """);
        Assert.Contains(jsUsing.Diagnostics, d => d.Id == "RAV002");
    }

    [Fact]
    public void ChainedAtParenAttributes_AtEscapeUnescaping_RawStringHoles_SwitchWhenTernary_AndJsInteropInInterpolations()
    {
        const string razor = """"
            @namespace TestApp
            @using Ravia
            @using System.Collections.Generic
            <Col>
                <LabelCard Title="@(_ratio * 100).ToString("F1")" Subtitle="@((IDictionary<string, string>)_map)["cpu"]" />
                <LabelCard Title="user@@ravia.dev" Subtitle="@@a @@b support@ravia.dev" />
                @switch (_val)
                {
                    case int x when _flag ? x > 0 : x < 0:
                        <Text>TernaryGuard</Text>
                        break;
                    case object o when o as int? is not null:
                        <Text>Nullable</Text>
                        break;
                    default:
                        <Text>@_raw</Text>
                        break;
                }
            </Col>
            @code {
                private double _ratio = 0.5;
                private Dictionary<string, string> _map = new() { ["cpu"] = "12%" };
                private object _val = 5;
                private bool _flag = true;
                private string _raw = $"""outer { """inner""" }""";
            }
            """";

        const string childRazor = """
            @namespace TestApp
            <Row>
                <Text>@Title</Text>
                <Text>@Subtitle</Text>
            </Row>
            @code {
                [Parameter] public string Title { get; set; } = "";
                [Parameter] public string Subtitle { get; set; } = "";
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/LabelCard.razor", childRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/CarbonR2Page.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        string src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.Contains("CarbonR2Page", StringComparison.Ordinal)).ToString();
        Assert.Contains("(_ratio * 100).ToString(\"F1\")", src);
        Assert.Contains("((IDictionary<string, string>)_map)[\"cpu\"]", src);
        Assert.Contains("\"user@ravia.dev\"", src);
        Assert.Contains("\"@a @b support@ravia.dev\"", src);
        Assert.Contains("case int x when _flag ? x > 0 : x < 0:", src);

        // Inline @expr / @(...) inside literal non-Class attributes must diagnose RAV004 (and RAV002 for IJSRuntime).
        GeneratorDriverRunResult inlineAttr = RazorParserTests.RunGenerator("InlineAttr.razor", """
            <LabelCard Title="Count: @_count" Subtitle="Item @(IJSRuntime)" />
            """);
        Assert.Equal(2, inlineAttr.Diagnostics.Count(d => d.Id == "RAV004"));
        Assert.Contains(inlineAttr.Diagnostics, d => d.Id == "RAV002");

        // Forbidden JS interop inside C# interpolated string holes (regular, verbatim, raw) must emit RAV002,
        // while plain literal text "IJSRuntime" inside $"IJSRuntime" must NOT emit RAV002.
        GeneratorDriverRunResult interpJs = RazorParserTests.RunGenerator("InterpJs.razor", """"
            <Col>
                <Text>@($"{(_svc as IJSRuntime)}")</Text>
                <Text>@($@"{IJSObjectReference}")</Text>
                <Text>@($"IJSRuntime is literal text")</Text>
            </Col>
            @code {
                private object? _svc = null;
                private string _rawBad = $"""bad { IJSInProcessRuntime }""";
            }
            """");
        Assert.Equal(3, interpJs.Diagnostics.Count(d => d.Id == "RAV002"));
    }

    [Fact]
    public void RazorCommentsInControlFlowAndTags_MultiDollarRawInterpolation_SwitchTypePatterns_AndLiteralEventJsInterop()
    {
        const string razor = """"
            @namespace TestApp
            @using Ravia
            @using System.Collections.Generic
            <Col Class="@(_obj as int? is not null ? "bg-accent" : "bg-surface")">
                @if (_ok) @* branch header *@ {
                    <Button
                        Class="px-3"
                        @* click handler *@
                        OnClick="OnSave">
                        @($$"""{"fps": {{_fps}}}""")
                    </Button>
                } @* else-if comment *@ else if (_alt) {
                    <Text>Alt</Text>
                } @* fallback *@ else {
                    <Text>Off</Text>
                }
                @foreach (var n in _nums) @* loop body *@ {
                    <Box @key="n" Class="@(_obj as int? is not null && global::System.Environment.TickCount >= 0 ? "p-2" : "p-4")" />
                }
                @switch (_obj) @* switch body *@ {
                    case int i when (_grid?[0, 0] == 1 && _grid?[row: i, col: 0] == 1):
                        <Text>Grid</Text>
                        break;
                    case object o when o is List<int?>:
                        <Text>GenericElem</Text>
                        break;
                    case object o when o as KeyValuePair<int, int>? is not null:
                        <Text>NullableGeneric</Text>
                        break;
                    case object o when o as (int, int)? is not null:
                        <Text>NullableTuple</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
            </Col>
            @code @* code block *@ {
                private bool _ok = true;
                private bool _alt = false;
                private int _fps = 120;
                private int[] _nums = [1];
                private object? _obj = 1;
                private GridBox? _grid = new();
                private void OnSave() { }
                private sealed class GridBox { public int this[int row, int col] => row + col; }
            }
            """";

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/CarbonR3Page.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        string src = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n--- GENERATED ---\n" + src);

        // Multi-dollar raw interpolated string must unwrap directly to ArenaInterpolatedStringHandler (no outer $"...")!
        Assert.Contains("b.Text(global::Ravia.Style.Default, $$\"\"\"{\"fps\": {{_fps}}}\"\"\"", src);
        Assert.DoesNotContain("$\"{($$\"\"\"", src);

        // Literal (non-@) event handler referencing IJSRuntime must still emit RAV002.
        GeneratorDriverRunResult jsEvent = RazorParserTests.RunGenerator("JsEvent.razor", """
            <Button OnClick="IJSRuntime.Invoke">Bad</Button>
            """);
        Assert.Contains(jsEvent.Diagnostics, d => d.Id == "RAV002");
    }

    [Fact]
    public void TupleKeysAndParams_SwitchNullableArrayPatterns_FormatSpecifierPunctuation_AndUnicodeLineSeparators()
    {
        const string childRazor = """
            @namespace TestApp
            <Text>@($"{Label}:{Pair.Item1}:{Pair.Item2}")</Text>
            @code {
                [Parameter] public (int, int) Pair { get; set; }
                [Parameter] public string Label { get; set; } = "";
            }
            """;

        string razor = """
            @namespace TestApp
            @using Ravia
            @using System.Collections.Generic
            <Col>
                <Row @key="(_groupId, _itemId)">
                    <PairBadge @key="@(_groupId, _itemId)" Pair="@(1, 2)" Label="Sep:__LINE_SEP__End" />
                </Row>
                <Text>@($"Cost: {_cost:'$'0.00}")</Text>
                <Text>@($"Date: {_cost:0//0}")</Text>
                @switch (_obj)
                {
                    case object o when o is List<int[]?>:
                        <Text>Array1</Text>
                        break;
                    case object o when o is List<int[,]?>:
                        <Text>Array2</Text>
                        break;
                    case object o when o is int?[] arr && arr.Length > 0:
                        <Text>NullableElemArray</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
            </Col>
            @code {
                private int _groupId = 3;
                private int _itemId = 9;
                private double _cost = 12.5;
                private object? _obj = null;
            }
            """.Replace("__LINE_SEP__", "\u2028\u2029\u0085");

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/PairBadge.razor", childRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/NeonR4Page.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        string src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.Contains("NeonR4Page", StringComparison.Ordinal)).ToString();
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n--- GENERATED ---\n" + src);
        Assert.Contains("global::Ravia.RaviaKeys.Combine(2u, (_groupId, _itemId))", src);
        Assert.Contains("For(__child1.Pair).HasChanged((1, 2),", src);
        Assert.Contains("\\u2028\\u2029\\u0085", src);

        // Verify ReadSwitchLabel also parses top-level T[]?, T[,]?, T[][]? patterns without spurious RAV003.
        GeneratorDriverRunResult topLevelArrayPatterns = RazorParserTests.RunGenerator("ArrayPatterns.razor", """
            <Col>
                @switch (_obj)
                {
                    case object o when o is string[]?:
                        <Text>A</Text>
                        break;
                    case object o when o is int[,]?:
                        <Text>B</Text>
                        break;
                    case object o when o is int[][]?:
                        <Text>C</Text>
                        break;
                }
            </Col>
            """);
        Assert.Empty(topLevelArrayPatterns.Diagnostics);
    }

    [Fact]
    public void TrailingLineCommentsInExpressions_RawStringFormatSpecifiers_AndSwitchOrGenericWhenGuards_CompileCleanly()
    {
        const string childRazor = """
            @namespace TestApp
            <Text>@Label</Text>
            @code {
                [Parameter] public string Label { get; set; } = "";
            }
            """;

        const string razor = """"
            @namespace TestApp
            @using Ravia
            @using System.Collections.Generic
            <Col Class="@(_on // state
                ? "bg-accent" : "bg-surface")">
                @if (
                    _on && // ok
                    _ready // ready
                )
                {
                    <Text>@(_on ? "A" : "B" // label
                    )</Text>
                    <LabelTag Label="@(_on ? "Yes" : "No" // param
                    )" />
                    <Text>@($"""Date: {_cost:0//0}""")</Text>
                    <Text>@($"""Val: {_cost:IJSRuntime}""")</Text>
                    <Text>@($$"""{"v": {{_cost:'$'0.00}}}""")</Text>
                }
                @switch (_obj)
                {
                    case int x when EqualityComparer<int?>.Default.Equals(x, _target):
                        <Text>GenericCall</Text>
                        break;
                    case object o when o is int or long:
                        <Text>PatternOr</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
            </Col>
            @code {
                private bool _on = true;
                private bool _ready = true;
                private double _cost = 9.5;
                private object? _obj = 5;
                private int? _target = 5;
                private string FormatRaw() => $"""{_cost:0//0}""";
            }
            """";

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/LabelTag.razor", childRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/CarbonR4Page.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        string src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.Contains("CarbonR4Page", StringComparison.Ordinal)).ToString();
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n--- GENERATED ---\n" + src);

        // Also verify `when o is int? or long?:` does not swallow the case colon with RAV003.
        GeneratorDriverRunResult orNullable = RazorParserTests.RunGenerator("OrNullable.razor", """
            <Col>
                @switch (_obj)
                {
                    case object o when o is int? or long?:
                        <Text>OrNull</Text>
                        break;
                }
            </Col>
            """);
        Assert.Empty(orNullable.Diagnostics);
    }

    [Fact]
    public void ParameterSlotTargetTyping_DeduplicatedUsings_DistinctHintNames_SingleMixedButtonDiag_AndPropsExcludeGuard()
    {
        const string badgeRazor = """
            @namespace TestApp
            @using global::Ravia
            @using global::Ravia
            <Text>@($"{Weight}:{Count}:{Small}:{Tag.Value}")</Text>
            @code {
                [Parameter] public ushort Weight { get; set; }
                [Parameter] public uint Count { get; set; }
                [Parameter] public byte Small { get; set; }
                [Parameter] public TagToken Tag { get; set; }
            }
            """;

        const string hostRazor = """
            @namespace TestApp
            @using Ravia
            @using Ravia
            <Col>
                <NumericBadge Weight="@700" Count="@0" Small="@12" Tag="@("ok")" />
            </Col>
            """;

        const string tagTypeSrc = """
            namespace TestApp;
            public readonly record struct TagToken(string Value)
            {
                public static implicit operator TagToken(string value) => new(value);
            }
            """;

        // Two distinct relative paths that collapse to identical underscore names must produce distinct HintNames!
        const string cardA = """
            @namespace TestApp.A
            <Box />
            """;
        const string cardB = """
            @namespace TestApp.B
            <Box />
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation(CSharpSyntaxTree.ParseText(tagTypeSrc, parseOpts));
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/NumericBadge.razor", badgeRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/HostPage.razor", hostRazor),
            new RazorParserTests.InMemoryAdditionalText("/proj/Components/My_Card.razor", cardA),
            new RazorParserTests.InMemoryAdditionalText("/proj/Components_My/Card.razor", cardB));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Equal(4, driver.GetRunResult().GeneratedTrees.Length);
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())));

        // Mixed bare text + child element inside <Button> now compiles cleanly (HTML-like implicit <Text>).
        GeneratorDriverRunResult mixedBtn = RazorParserTests.RunGenerator("MixedButton.razor", """
            <Button Class="text-primary font-semibold"><Box Class="w-2 h-2" /> Label</Button>
            """);
        Assert.Empty(mixedBtn.Diagnostics);
        string mixedBtnSrc = Assert.Single(mixedBtn.GeneratedTrees).ToString();
        Assert.Contains("b.Box(", mixedBtnSrc);
        Assert.Contains("b.Text(Style_N0_Text(), \"Label\"u8", mixedBtnSrc);

        // Verify buildTransitive/Ravia.Compiler.props guards $(BaseOutputPath) and $(BaseIntermediateOutputPath)
        // so empty values during NuGet import never expand to '**' in Exclude.
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string propsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        string propsText = File.ReadAllText(propsPath);
        Assert.DoesNotContain("Exclude=\"bin\\**;obj\\**;$(BaseOutputPath)**", propsText);
        Assert.Contains("Condition=\"'$(BaseOutputPath)' != ''\"", propsText);
        Assert.Contains("Condition=\"'$(BaseIntermediateOutputPath)' != ''\"", propsText);
        Assert.Contains("Exclude=\"$(_RaviaRazorExcludes)\"", propsText);
        Assert.Contains("<DependentUpon>%(Filename)</DependentUpon>", propsText);
    }

    [Fact]
    public void CodeBehindPartialClass_CompilesCleanlyWithNoInlineCodeBlock()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Col Class="p-3 bg-surface">
                <Text Class="text-primary">@Title</Text>
                <Button Class="px-2 py-1 bg-accent focus:ring-2" OnClick="HandleClick">Go</Button>
            </Col>
            """;

        const string codeBehind = """
            namespace TestApp;
            using Ravia;

            public partial class Panel
            {
                [Parameter] public string Title { get; set; } = "CodeBehind";
                private int _clicks;
                protected override void OnInitialized() => _clicks = 0;
                private void HandleClick() { _clicks++; StateHasChanged(); }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation(
            CSharpSyntaxTree.ParseText(codeBehind, parseOpts));
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/Panel.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())));
    }

    [Fact]
    public void GeneratedHintNames_AvoidRoslynDesignTimeOnlySuffixes_ForEditAndContinue()
    {
        const string razor = """
            <Col Class="p-2 bg-surface">
                <Text Class="text-primary">Hello</Text>
            </Col>
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/CounterCard.razor", razor),
            new RazorParserTests.InMemoryAdditionalText("/proj/Components/NestedCard.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out _, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        ImmutableArray<GeneratedSourceResult> sources = driver.GetRunResult().Results.Single().GeneratedSources;
        Assert.Equal(2, sources.Length);
        foreach (GeneratedSourceResult src in sources)
        {
            // Roslyn's Edit-and-Continue analyzer hardcodes IsRazorDesignTimeOnlyDocument() on
            // ".razor.g.cs" / ".cshtml.g.cs" and IsWpfDesignTimeOnlyDocument() on ".g.i.cs".
            Assert.EndsWith(".ravia.g.cs", src.HintName, StringComparison.Ordinal);
            Assert.False(src.HintName.EndsWith(".razor.g.cs", StringComparison.OrdinalIgnoreCase), src.HintName);
            Assert.False(src.HintName.EndsWith(".cshtml.g.cs", StringComparison.OrdinalIgnoreCase), src.HintName);
            Assert.False(src.HintName.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase), src.HintName);
        }
    }

    [Fact]
    public void BareText_AndCompileTimeTextInheritance_StaticAndDynamic_CompileCleanly()
    {
        // 1. Root-level bare text with zero wrapper tags
        const string rootBare = """
            @namespace TestApp
            @using Ravia
            Hello @_who!
            @code { private string _who = "Ravia"; }
            """;

        // 2. Multi-level static + dynamic text inheritance, mixed elements, @if/@foreach/@for, empty whitespace Box
        const string richBare = """
            @namespace TestApp
            @using Ravia
            <Col Class="p-4 text-sm leading-6 text-secondary">
                Header: @_title
                <Box Class="w-2 h-2">
                </Box>
                <Box Class="p-1">
                    Inside box
                </Box>
                <Row Class="font-bold gap-x-2">
                    Nested bold
                    <Text Class="text-accent">Explicit child</Text>
                </Row>
                <Button Class="px-3 py-1 bg-accent text-primary hover:text-accent font-semibold" OnClick="Save">
                    @if (_saving) { Saving... } else { Save }
                </Button>
                <Row Class="hover:text-accent hover:font-bold hover:leading-5">
                    Hover inherited
                </Row>
                <Row Class="@(_flag ? "text-xl font-bold leading-5 text-accent" : "bg-surface")">
                    Conditional true-only text
                </Row>
                <Row Class="hover:text-secondary hover:text-lg hover:font-medium hover:leading-7">
                    <Col Class="@(_flag ? "text-accent text-2xl font-bold leading-5" : "bg-surface")">
                        Dynamic outer + cond true-only
                    </Col>
                    <Col Class="@(_flag ? "bg-surface" : "text-accent text-2xl font-bold leading-5")">
                        Dynamic outer + cond false-only
                    </Col>
                    <Col Class="@(_flag ? "bg-surface" : "bg-app")">
                        Dynamic outer + cond neither
                    </Col>
                    <Col Class="hover:text-accent hover:text-3xl hover:font-bold hover:leading-6">
                        Dynamic outer + dynamic inner hover
                    </Col>
                </Row>
                @foreach (int n in _items)
                {
                    Item #@n
                }
                @for (int i = 0; i < 2; i++)
                {
                    Index @i
                }
            </Col>
            @code {
                private string _title = "Demo";
                private bool _saving = false;
                private bool _flag = true;
                private int[] _items = [1, 2];
                private void Save() { }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/RootBare.razor", rootBare),
            new RazorParserTests.InMemoryAdditionalText("/proj/RichBare.razor", richBare));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        string allGenerated = string.Join("\n// ---\n", driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()));
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n" + allGenerated);

        string rootSrc = driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "RootBare.razor.ravia.g.cs").SourceText.ToString();
        Assert.Contains("b.Text(global::Ravia.Style.Default, $\"Hello {(_who)}!\"", rootSrc);

        string richSrc = driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "RichBare.razor.ravia.g.cs").SourceText.ToString();
        // Whitespace-only <Box>\n</Box> must still emit leaf b.Box(...)
        Assert.Contains("b.Box(Style_N1()", richSrc);
        // Bare text inside <Col Class="p-4 text-sm text-secondary"> inherits FontSize/LineHeight/TextColor
        Assert.Contains("b.Text(Style_N0_Text(), $\"Header: {(_title)}\"", richSrc);
        // Nested <Row Class="font-bold"> merges outer text-sm text-secondary + inner font-bold
        int nestedTextIdx = richSrc.IndexOf("private static global::Ravia.Style Style_N3_Text()", StringComparison.Ordinal);
        Assert.True(nestedTextIdx > 0, richSrc);
        string nestedMethod = richSrc.Substring(nestedTextIdx, Math.Min(300, richSrc.Length - nestedTextIdx));
        Assert.Contains("FontSize = 13f", nestedMethod);
        Assert.Contains("FontWeight = 700", nestedMethod);
        Assert.Contains("ThemeColorId.TextSecondary", nestedMethod);
        // Bare text inside @if within <Button> inherits Button's dynamic text style
        Assert.Contains("\"Saving...\"u8", richSrc);
        Assert.Contains("\"Save\"u8", richSrc);
        // Bare text inside @foreach and @for
        Assert.Contains("$\"Item #{(n)}\"", richSrc);
        Assert.Contains("$\"Index {(i)}\"", richSrc);
    }

    [Fact]
    public void ColumnAlias_AndMixedInlineCodeWithCodeBehind_CompileCleanly()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Column Class="p-4 text-sm text-secondary bg-surface">
                Title: @Title · Step: @_step
                <Column Class="@(_horizontal ? "flex-row gap-x-2" : "gap-y-2")">
                    <Button Class="px-2 py-1 bg-accent text-primary" OnClick="IncrementByStep">Add</Button>
                </Column>
            </Column>
            @code {
                private int _step = 2;
                private void IncrementByStep() => AddAmount(_step);
            }
            """;

        const string codeBehind = """
            namespace TestApp;
            using Ravia;

            public partial class HybridCard
            {
                private bool _horizontal = false;
                private int _total;

                [Parameter]
                public string Title { get; set; } = "Hybrid";

                protected override void OnInitialized()
                {
                    _total = _step;
                }

                private void AddAmount(int delta)
                {
                    _total += delta;
                    _horizontal = _total > 4;
                    StateHasChanged();
                }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation(
            CSharpSyntaxTree.ParseText(codeBehind, parseOpts));
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/HybridCard.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n" + generated);

        Assert.Contains("b.OpenCol(Style_N0()", generated);
        Assert.Contains("b.CloseCol();", generated);
        Assert.Contains("b.Text(Style_N0_Text(), $\"Title: {(Title)} · Step: {(_step)}\"", generated);
        // Conditional direction override on <Column> preserves FlexDirection.Column on the false branch.
        Assert.Contains("Direction = global::Ravia.FlexDirection.Column", generated);
        Assert.Contains("Direction = global::Ravia.FlexDirection.Row", generated);
        Assert.Contains("IncrementByStep();", generated);
    }

    [Fact]
    public void LineBreakTag_BrAndLowercaseBr_CompileInTextBareTextAndStandalone()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Column Class="text-sm text-secondary">
                <Text Class="text-primary">
                    Line 1
                    <br />
                    Line 2<Br/>Line 3
                </Text>
                Hello @_name<br>
                Count: @_count<Br /><Br />Done
                <Box Class="w-2 h-2" />
                <br />
                <Box Class="w-2 h-2" />
                <Br /><br />
                <Box Class="w-2 h-2" />
            </Column>
            @code {
                private string _name = "Ravia";
                private int _count = 3;
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/BreakView.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n" + generated);

        Assert.Contains("\"Line 1\\nLine 2\\nLine 3\"u8", generated);
        Assert.Contains("$\"Hello {(_name)}\\nCount: {(_count)}\\n\\nDone\"", generated);
        Assert.Contains("b.Text(Style_N0_Text(), \" \"u8", generated);
        Assert.Contains("b.Text(Style_N0_Text(), \"\\n\"u8", generated);

        // Attributes on <br /> or <Br /> must emit RAV004.
        GeneratorDriverRunResult attrErr = RazorParserTests.RunGenerator("BadBr.razor", """
            <Column><br Class="p-2" /><Br Id="x" /></Column>
            """);
        Assert.Equal(2, attrErr.Diagnostics.Count(d => d.Id == "RAV004"));

        // Explicit <br></br> / <Br></Br> pair must parse cleanly without corrupting parent tag matching,
        // and unclosed <br at EOF must emit RAV003.
        GeneratorDriverRunResult pairedBr = RazorParserTests.RunGenerator("PairedBr.razor", """
            @namespace TestApp
            <Column>Line 1<br></br>Line 2<Br> @* c *@ </Br>Line 3</Column>
            """);
        Assert.Empty(pairedBr.Diagnostics);
        Assert.Contains("\"Line 1\\nLine 2\\nLine 3\"u8", Assert.Single(pairedBr.GeneratedTrees).ToString());

        GeneratorDriverRunResult eofBr = RazorParserTests.RunGenerator("EofBr.razor", "<Column><br");
        Assert.Contains(eofBr.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("Unclosed opening tag"));

        // CRLF inside <br>\r\n</br> must not overshoot subsequent <Text> or @expr!
        string crlfBr = "@namespace TestApp\r\n<Column>Line 1<br>\r\n</br><Text>Line 2</Text><br>\r\n@* c\r\n *@</br>@_name</Column>\r\n@code { private string _name = \"ok\"; }";
        GeneratorDriverRunResult crlfRun = RazorParserTests.RunGenerator("CrlfBr.razor", crlfBr);
        Assert.Empty(crlfRun.Diagnostics);
        string crlfSrc = Assert.Single(crlfRun.GeneratedTrees).ToString();
        Assert.Contains("\"Line 2\"u8", crlfSrc);
        Assert.Contains("$\"\\n{(_name)}\"", crlfSrc);

        // Stray closing tag inside @switch section must emit exactly ONE RAV003 (no cascade).
        GeneratorDriverRunResult straySwitchClose = RazorParserTests.RunGenerator("StraySwitchClose.razor", """
            <Column>
                @switch (_x)
                {
                    case 0:
                        <br></Br>
                        break;
                }
            </Column>
            """);
        Diagnostic strayDiag = Assert.Single(straySwitchClose.Diagnostics, d => d.Id == "RAV003");
        Assert.Contains("Unexpected closing tag", strayDiag.GetMessage());
    }

    [Fact]
    public void ExplicitText_InheritsStaticAndDynamicTypography_AndSwitchSupportsInlineExpressions()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Column Class="p-4 text-sm leading-6 text-secondary">
                <Row Class="font-bold">
                    <Text Class="text-accent">Static inherited</Text>
                </Row>
                <Button Class="text-sm font-semibold hover:text-accent" OnClick="HandleClick">
                    <Box Class="w-2 h-2" />
                    <Text>Dynamic button label</Text>
                </Button>
                <Row Class="hover:text-secondary">
                    <Text Class="@(_flag ? "text-accent" : "font-bold")">Cond text</Text>
                </Row>
                @switch (_mode)
                {
                    case 0:
                        @_label
                        break;
                    case 1:
                        @("Ready")<br />@_label
                        break;
                    default:
                        @@<br />@_label
                        break;
                }
            </Column>
            @code {
                private bool _flag = true;
                private int _mode = 0;
                private string _label = "OK";
                private void HandleClick() { }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/TextInheritSwitch.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n" + generated);

        // Explicit <Text Class="text-accent"> inside <Column text-sm leading-6><Row font-bold> inherits FontSize, LineHeight, FontWeight while keeping Accent.
        int n2Start = generated.IndexOf("private static global::Ravia.Style Style_N2()", StringComparison.Ordinal);
        Assert.True(n2Start > 0, generated);
        string n2Method = generated.Substring(n2Start, Math.Min(350, generated.Length - n2Start));
        Assert.Contains("FontWeight = 700", n2Method);
        Assert.Contains("FontSize = 13f", n2Method);
        Assert.Contains("LineHeight = 24f", n2Method);
        Assert.Contains("ThemeColorId.Accent", n2Method);

        // Explicit <Text> inside <Button hover:text-accent> copies __s3.TextColor dynamically!
        Assert.Contains("__s5.TextColor = __s3.TextColor;", generated);
        // Conditional <Text Class="@(_flag ? "text-accent" : "font-bold")"> copies outer hover:text-secondary on the false branch!
        Assert.Contains("if (!__c7) { __s7.TextColor = __s6.TextColor; }", generated);
        // @switch supports @_label, @("Ready")<br />@_label, and @@<br />@_label!
        Assert.Contains("$\"{(_label)}\"", generated);
        Assert.Contains("$\"{(\"Ready\")}\\n{(_label)}\"", generated);
        Assert.Contains("$\"@\\n{(_label)}\"", generated);
    }

    [Fact]
    public void MethodGroupEventHandlers_InferUiEventSignatures_AndPreserveIncrementalCache()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Column Class="p-2 gap-2">
                <TextInput Value="@_draft"
                           OnInput="@HandleInEvent"
                           OnSubmit="@HandleZero"
                           Class="h-10 px-3" />
                <Button OnClick="@HandleByValue" Class="h-9 px-3">ByVal</Button>
                <Button OnClick="HandleExplicit(e)" Class="h-9 px-3">Explicit</Button>
                <Button OnClick="@this.HandleInEvent" Class="h-9 px-3">ThisQualified</Button>
            </Column>
            @code {
                private void HandleByValue(UiEvent e) { _ = e.StableKey; }
            }
            """;

        const string codeBehind1 = """
            using Ravia;
            namespace TestApp;
            public partial class ChatComposer
            {
                private string _draft = string.Empty;
                private void HandleInEvent(in UiEvent e) { _draft = GetInputText(in e); }
                private void HandleZero() { _draft = string.Empty; }
                private void HandleExplicit(in UiEvent e) { _ = e.StableKey; }
            }
            """;

        const string codeBehind2 = """
            using Ravia;
            namespace TestApp;
            public partial class ChatComposer
            {
                private string _draft = "changed-body-only";
                private void HandleInEvent(in UiEvent e) { _draft = GetInputText(in e).Trim(); }
                private void HandleZero() { _draft = "cleared"; }
                private void HandleExplicit(in UiEvent e) { _ = e.Kind; }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp1 = RazorParserTests.CreateBaseCompilation(
            CSharpSyntaxTree.ParseText(codeBehind1, parseOpts));

        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/ChatComposer.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts,
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out Compilation outComp1, out ImmutableArray<Diagnostic> genDiags1);
        Assert.Empty(genDiags1);

        Diagnostic[] errors = outComp1.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(d => d.ToString())) + "\n" + generated);

        Assert.Contains("HandleInEvent(in e);", generated);
        Assert.Contains("HandleZero();", generated);
        Assert.Contains("HandleByValue(e);", generated);
        Assert.Contains("HandleExplicit(in e);", generated);
        Assert.Contains("this.HandleInEvent(in e);", generated);

        // Editing method bodies in code-behind without changing signatures keeps generator output Cached/Unchanged!
        SyntaxTree updatedTree = CSharpSyntaxTree.ParseText(codeBehind2, parseOpts);
        CSharpCompilation comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees.Single(), updatedTree);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out Compilation outComp2, out ImmutableArray<Diagnostic> genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        GeneratorRunResult run2 = driver.GetRunResult().Results.Single();
        var outputReasons = run2.TrackedOutputSteps
            .SelectMany(kvp => kvp.Value)
            .SelectMany(step => step.Outputs)
            .Select(o => o.Reason)
            .ToList();
        Assert.NotEmpty(outputReasons);
        Assert.All(outputReasons, r => Assert.True(
            r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged,
            $"Expected Cached/Unchanged on code-behind body edit, got {r}"));
    }

    [Fact]
    public void RaviaExtension_CompilesAlongsideRazor_WithEnc0080SafeHintNames_AndExactPerTokenSpans()
    {
        const string raviaSrc = """
            @namespace TestApp
            @using Ravia
            <Col Class="flex-1 bg-app p-4">
                <Text>@_title</Text>
            </Col>
            @code {
                private string _title = "Ravia";
            }
            """;
        const string razorSrc = """
            @namespace TestApp.Legacy
            <Col Class="p-2">
                <Text>Legacy Razor</Text>
            </Col>
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/App.ravia", raviaSrc),
            new RazorParserTests.InMemoryAdditionalText("/proj/Legacy/App.razor", razorSrc));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        GeneratedSourceResult[] sources = driver.GetRunResult().Results.Single().GeneratedSources.ToArray();
        Assert.Equal(2, sources.Length);
        Assert.Contains(sources, s => s.HintName == "App.ravia.g.cs");
        Assert.Contains(sources, s => s.HintName.EndsWith(".razor.ravia.g.cs", StringComparison.Ordinal));
        Assert.All(sources, s =>
        {
            Assert.EndsWith(".ravia.g.cs", s.HintName, StringComparison.Ordinal);
            Assert.False(s.HintName.EndsWith(".razor.g.cs", StringComparison.OrdinalIgnoreCase), s.HintName);
        });

        // Per-token RAV010 span: only the misspelled token `bg-acccent` is highlighted, NOT the whole Class attribute!
        const string badTokenRavia = """
            @namespace TestApp
            <Box Class="flex-1 bg-acccent p-4" />
            """;
        GeneratorDriverRunResult badRun = RazorParserTests.RunGenerator("BadToken.ravia", badTokenRavia);
        Diagnostic rav010 = Assert.Single(badRun.Diagnostics, d => d.Id == "RAV010");
        int expectedStart = badTokenRavia.IndexOf("bg-acccent", StringComparison.Ordinal);
        Assert.Equal(expectedStart, rav010.Location.SourceSpan.Start);
        Assert.Equal("bg-acccent".Length, rav010.Location.SourceSpan.Length);
    }
}
