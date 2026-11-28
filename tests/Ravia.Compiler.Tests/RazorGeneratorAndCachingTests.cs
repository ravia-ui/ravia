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
        Assert.Contains("b.Text(Style_N1_Text(in __s1), $$\"\"\"{\"fps\": {{_fps}}}\"\"\"", src);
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

        // Mixed bare text + child element inside <Button> must emit exactly ONE RAV003 (not duplicated).
        GeneratorDriverRunResult mixedBtn = RazorParserTests.RunGenerator("MixedButton.razor", """
            <Button>Label <Box /></Button>
            """);
        Assert.Single(mixedBtn.Diagnostics, d => d.Id == "RAV003");

        // Verify buildTransitive/Ravia.Compiler.props guards $(BaseOutputPath) and $(BaseIntermediateOutputPath)
        // so empty values during NuGet import never expand to '**' in Exclude.
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string propsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        string propsText = File.ReadAllText(propsPath);
        Assert.DoesNotContain("Exclude=\"bin\\**;obj\\**;$(BaseOutputPath)**", propsText);
        Assert.Contains("Condition=\"'$(BaseOutputPath)' != ''\"", propsText);
        Assert.Contains("Condition=\"'$(BaseIntermediateOutputPath)' != ''\"", propsText);
        Assert.Contains("Exclude=\"$(_RaviaRazorExcludes)\"", propsText);
    }
}
