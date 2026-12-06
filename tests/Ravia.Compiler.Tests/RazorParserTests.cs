using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class RazorParserTests
{
    [Fact]
    public void ForbiddenHtmlAndJsRuntime_AndSyntaxErrors_ProduceExactDiagnostics()
    {
        // 1. RAV001: Raw HTML tags
        GeneratorDriverRunResult htmlRun = RunGenerator("HtmlView.razor", """
            <Col>
                <div><Text>Bad</Text></div>
                <span>Also bad</span>
            </Col>
            """);
        Assert.Contains(htmlRun.Diagnostics, d => d.Id == "RAV001" && d.GetMessage().Contains("div"));
        Assert.Contains(htmlRun.Diagnostics, d => d.Id == "RAV001" && d.GetMessage().Contains("span"));

        // 2. RAV002: IJSRuntime in @code and @inject / @using
        GeneratorDriverRunResult jsRun = RunGenerator("JsView.razor", """
            @using Microsoft.JSInterop
            @inject IJSRuntime Js
            <Box />
            @code {
                private IJSRuntime? _js;
            }
            """);
        Assert.True(jsRun.Diagnostics.Count(d => d.Id == "RAV002") >= 2);

        // 3. RAV003: Syntax errors (mismatched close tag, unclosed tag)
        GeneratorDriverRunResult mismatchRun = RunGenerator("Mismatch.razor", """
            <Row>
                <Text>Hi</Text>
            </Col>
            """);
        Diagnostic mismatchDiag = Assert.Single(mismatchRun.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("Mismatched"));
        Assert.Equal(3, mismatchDiag.Location.GetLineSpan().StartLinePosition.Line + 1);

        // 4. RAV004: Dynamic non-ternary Class expression & unquoted attribute
        GeneratorDriverRunResult dynClassRun = RunGenerator("DynClass.razor", """
            <Box Class="@_dynamicCss" />
            """);
        Assert.Contains(dynClassRun.Diagnostics, d => d.Id == "RAV004");

        // 5. <MapView> & <MapMarker> unlocked in M5c.1 (compile as standard components with zero RAV005)
        GeneratorDriverRunResult mapsRun = RunGenerator("MapsUnlocked.razor", """
            <Col>
                <MapMarker />
                <MapView />
            </Col>
            """);
        Assert.DoesNotContain(mapsRun.Diagnostics, d => d.Id == "RAV005");

        // 5b. OnWheel emits InteractionFlags.Scrollable, UiEventKind.Wheel dispatch, and AcceptsWheel override
        GeneratorDriverRunResult wheelRun = RunGenerator("WheelView.ravia", """
            @namespace TestApp
            @using Ravia
            <Canvas OnPaint="Paint" OnWheel="HandleWheel" Class="w-full h-64" />
            @code {
                private void Paint(ref CanvasDrawContext ctx, float w, float h) { }
                private void HandleWheel(in UiEvent e) { }
            }
            """);
        Assert.Empty(wheelRun.Diagnostics);
        string wheelSrc = wheelRun.GeneratedTrees.Single(t => t.FilePath.EndsWith("WheelView.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("InteractionFlags.Scrollable", wheelSrc, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.Wheel", wheelSrc, StringComparison.Ordinal);
        Assert.Contains("AcceptsWheel(int slotId)", wheelSrc, StringComparison.Ordinal);

        // 6. RAV028: Unsupported event lambda form; RAV020: invalid non-lambda event handler
        GeneratorDriverRunResult lambdaRun = RunGenerator("LambdaEvent.razor", """
            <Col>
                <Button OnClick="() => _count++">+1</Button>
                <Button OnClick="bad + expr">Bad</Button>
            </Col>
            @code { private int _count; }
            """);
        Assert.Contains(lambdaRun.Diagnostics, d => d.Id == "RAV028");
        Assert.Contains(lambdaRun.Diagnostics, d => d.Id == "RAV020");
    }

    [Fact]
    public void CodeBlockScanner_HandlesBracesInsideStringsCharsRawStringsAndComments()
    {
        GeneratorDriverRunResult run = RunGenerator("ComplexCode.razor", """"
            @namespace TestApp
            <Col>
                @* Razor comment with <div> ignored *@
                <Text>Literal @@ and {braces}: @_label</Text>
            </Col>
            @code {
                private string _label = "} not closing";
                private char _brace = '}';
                private string _verbatim = @"} ""}";
                private string _raw = """
                    { } }
                    """;
                // comment with }
                /* block comment with } and IJSRuntime ignored */
            }
            """");

        Assert.Empty(run.Diagnostics);
        string generated = Assert.Single(run.GeneratedTrees).ToString();
        Assert.Contains("\"Literal @ and {{braces}}: {(_label)}\"", generated);
        Assert.Contains("_raw =", generated);
    }

    [Fact]
    public void ControlFlow_IfElseForForEachSwitch_AndEscapedStrings_ParseAndCompile()
    {
        GeneratorDriverRunResult run = RunGenerator("FlowView.razor", """
            @namespace TestApp
            <Col Class="p-2">
                @if (_mode == 0)
                {
                    <Text>Zero</Text>
                }
                else if (_mode == 1)
                {
                    <Text>One</Text>
                }
                else
                {
                    <Text>Other</Text>
                }

                @for (int i = 0; i < 2; i++)
                {
                    <Text>Loop @i</Text>
                }

                @switch (_mode)
                {
                    case 0:
                        <Box Class="w-4 h-4" />
                        break;
                    default:
                        <Box Class="w-2 h-2" />
                        break;
                }
            </Col>
            @code {
                private int _mode;
            }
            """);

        Assert.Empty(run.Diagnostics);
        string generated = Assert.Single(run.GeneratedTrees).ToString();
        Assert.Contains("if (_mode == 0)", generated);
        Assert.Contains("else if (_mode == 1)", generated);
        Assert.Contains("else", generated);
        Assert.Contains("for (int i = 0; i < 2; i++)", generated);
        Assert.Contains("switch (_mode)", generated);
    }

    [Fact]
    public void ParserAndLexer_EdgeCasesAndErrorRecovery_ProduceAccurateDiagnostics()
    {
        // Unterminated Razor comment, unexpected closing tag, empty @(), unterminated @(, bare @, invalid directives
        GeneratorDriverRunResult errRun1 = RunGenerator("Errors1.razor", """
            @namespace
            @using
            @inject SomeService Svc
            </Row>
            <Box>
                @()
                @(unterminated
            """);
        Assert.True(errRun1.Diagnostics.Count(d => d.Id == "RAV003") >= 4);

        GeneratorDriverRunResult errRun2 = RunGenerator("Errors2.razor", """
            <Col>
                @* unterminated comment
            """);
        Assert.Contains(errRun2.Diagnostics, d => d.Id == "RAV003");

        // Bare inline expressions & @@ directly inside container compile as implicit <Text> (HTML-like)
        GeneratorDriverRunResult bareExprRun = RunGenerator("BareExprs.razor", """
            @namespace TestApp
            <Col Class="text-sm text-secondary">
                @@
                @_value
                @(_value + 1)
            </Col>
            @code { private int _value = 5; }
            """);
        Assert.Empty(bareExprRun.Diagnostics);
        string bareExprSrc = Assert.Single(bareExprRun.GeneratedTrees).ToString();
        Assert.Contains("Style_N0_Text()", bareExprSrc);
        Assert.Contains("b.Text(Style_N0_Text(),", bareExprSrc);

        // Malformed control flow blocks (@if, @foreach, @for, @switch) & unclosed tag
        GeneratorDriverRunResult errRun4 = RunGenerator("Errors4.razor", """
            <Col>
                @if bad { <Box /> }
                @if (true) <Box />
                @foreach bad { <Box /> }
                @for bad { <Box /> }
                @switch bad { }
                @switch (x) <Box />
                @switch (x) { invalid }
                @code invalid
                <Row>
                    <Text>Unclosed
            """);
        Assert.True(errRun4.Diagnostics.Count(d => d.Id == "RAV003") >= 6);

        // Attribute syntax errors (missing =, unquoted, empty @key, unsupported directive on child)
        GeneratorDriverRunResult errRun5 = RunGenerator("Errors5.razor", """
            <Col Disabled Class=p-2 @key="">
                <Box Foo="bar" />
                <ChildComp @unknown="1" />
            </Col>
            """);
        Assert.True(errRun5.Diagnostics.Count(d => d.Id == "RAV004") >= 4);

        // Multiple @code blocks, null-conditional/indexer/call implicit expressions, escaped @@ in attr,
        // verbatim/interpolated strings in @code, and sanitized filename starting with digit
        GeneratorDriverRunResult okRun = RunGenerator(
            "sub/123-view.razor",
            """"
            @using System
            <Col>
                <Text>@_obj?.Name · @_arr[0] · @Format(1)</Text>
                <ChildComp Label="@@literal" />
            </Col>
            @code {
                private sealed class Item { public string Name => "ok"; }
                private Item? _obj = new();
                private string[] _arr = ["a"];
                private string _v1 = $@"{{}} {_arr[0]} ""q""";
                private string _v2 = @$"{{}} {_arr[0]}";
                private string _v3 = $"{{}} {_arr[0]} \"q\"";
            }
            @code {
                private string Format(int n) => n.ToString();
            }
            """",
            rootNamespace: "MyApp",
            projectDir: "/root");
        Assert.Empty(okRun.Diagnostics);
        string generated = Assert.Single(okRun.GeneratedTrees).ToString();
        Assert.Contains("public partial class _123_view", generated);
        Assert.Contains("\"@literal\"", generated);
        Assert.Contains("Format(1)", generated);
        // Two @code blocks must emit two separate #line ... "123-view.razor" / #line default sections.
        Assert.Equal(3, generated.Split("#line default", StringSplitOptions.None).Length - 1);
        Assert.Contains("#line hidden", generated);

        // Regression tests: switch missing '}', duplicate attribute, non-text inside <Text>
        GeneratorDriverRunResult regRun = RunGenerator("Regressions.razor", """
            <Col Class="p-2" Class="p-4">
                <Text><Box /></Text>
                @switch (_x) {
                    @* comment inside switch *@
                    case "a":
                        <Text>A</Text>
                        break;
            """);
        Assert.Contains(regRun.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Duplicate attribute"));
        Assert.Contains(regRun.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("<Text>"));
        Assert.Contains(regRun.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("Missing closing '}'"));

        // Regression tests (neon-r1): child content inside custom component and empty @ attribute expressions.
        GeneratorDriverRunResult neonReg = RunGenerator("NeonReg.razor", """
            <Col>
                <MetricCard Label="CPU" Value="@" Extra="@()">
                    <Text>Unsupported child</Text>
                </MetricCard>
            </Col>
            """);
        Assert.Contains(neonReg.Diagnostics, d => d.Id == "RAV024");
        Assert.True(neonReg.Diagnostics.Count(d => d.Id == "RAV004" && d.GetMessage().Contains("non-empty C# expression")) >= 2);

        // Regression tests (carbon-r1):
        // 1. @expr attributes with inner string literals & escaped @@( literal
        // 2. Implicit @expr ?[...] and !. chains vs trailing punctuation !
        // 3. @switch stacked fallthrough across @* and // comments, :: and guarded case labels, missing ':'
        // 4. Hyphenated component/param diagnostics vs dotted <Widgets.MetricCard />
        // 5. RAV002 on control-flow headers, @key, @expr attrs, and conditional Class
        GeneratorDriverRunResult carbonValid = RunGenerator("CarbonValid.razor", """
            @namespace TestApp
            @using Ravia
            <Col>
                <Text>@_name!.Trim() · @_text?[0] · Hi @_name!</Text>
                <Widgets.MetricCard @key="GetKey("a")"
                                    Label="@@(1"
                                    Value="@Format("0.0")"
                                    Detail="@_map["cpu"]"
                                    Extra="@$"N={_n}"" />
                @switch (_kind)
                {
                    // C# comment inside switch
                    case global::Ravia.UiEventKind.Click:
                    @* fallthrough comment *@
                    case global::Ravia.UiEventKind.PointerDown:
                        <Text>Pointer</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
                @switch (_n)
                {
                    case int x when (_flag ? 1 : 2) == x:
                        <Text>Guarded</Text>
                        break;
                }
            </Col>
            @code {
                private string? _name = "Alice";
                private string? _text = "Z";
                private int _n = 1;
                private bool _flag = true;
                private UiEventKind _kind = UiEventKind.Click;
                private Dictionary<string, string> _map = new() { ["cpu"] = "4%" };
                private string Format(string f) => _n.ToString(f);
                private string GetKey(string k) => k;
            }
            """);
        Assert.Empty(carbonValid.Diagnostics);
        string carbonSrc = Assert.Single(carbonValid.GeneratedTrees).ToString();
        Assert.Contains("{(_name!.Trim())}", carbonSrc);
        Assert.Contains("{(_text?[0])}", carbonSrc);
        Assert.Contains("{(_name)}!", carbonSrc);
        Assert.Contains("\"@(1\"", carbonSrc);
        Assert.Contains("new Widgets.MetricCard()", carbonSrc);
        // Stacked case 0 + case 1 across @* comment must share ONE section (no empty break between them)!
        int clickCase = carbonSrc.IndexOf("case global::Ravia.UiEventKind.Click:", StringComparison.Ordinal);
        int downCase = carbonSrc.IndexOf("case global::Ravia.UiEventKind.PointerDown:", StringComparison.Ordinal);
        Assert.True(clickCase > 0 && downCase > clickCase);
        Assert.DoesNotContain("break;", carbonSrc.Substring(clickCase, downCase - clickCase));

        GeneratorDriverRunResult carbonErrs = RunGenerator("CarbonErrs.razor", """
            <Col>
                <My-Card />
                <MetricCard data-id="1" />
                @switch (_n) { case 0 }
                @if (IJSRuntime is not null) { <Box /> }
                <Box @key="IJSRuntime" Class="@(IJSRuntime != null ? "p-2" : "p-4")" />
                <MetricCard Label="@IJSRuntime" />
            </Col>
            """);
        Assert.Contains(carbonErrs.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("My-Card"));
        Assert.Contains(carbonErrs.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("data-id"));
        Assert.Contains(carbonErrs.Diagnostics, d => d.Id == "RAV003" && d.GetMessage().Contains("Missing ':'"));
        Assert.True(carbonErrs.Diagnostics.Count(d => d.Id == "RAV002") >= 4);
    }

    internal static GeneratorDriverRunResult RunGenerator(
        string filePath,
        string razorContent,
        string? rootNamespace = "TestApp",
        string? projectDir = null)
    {
        return RunGenerator(
            [(filePath, razorContent)],
            rootNamespace,
            projectDir);
    }

    internal static GeneratorDriverRunResult RunGenerator(
        (string Path, string Content)[] files,
        string? rootNamespace = "TestApp",
        string? projectDir = null)
    {
        CSharpCompilation compilation = CreateBaseCompilation();
        var additionalTexts = files
            .Select(f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content))
            .ToImmutableArray();
        var optionsProvider = new TestAnalyzerConfigOptionsProvider(rootNamespace, projectDir);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts,
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: optionsProvider);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        return driver.GetRunResult();
    }

    internal static CSharpCompilation CreateBaseCompilation(params SyntaxTree[] extraTrees)
    {
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FrameArena).Assembly.Location),
        };

        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        string sysCollections = Path.Combine(runtimeDir, "System.Collections.dll");
        if (File.Exists(sysCollections))
        {
            refs.Add(MetadataReference.CreateFromFile(sysCollections));
        }

        string sysComponentModel = Path.Combine(runtimeDir, "System.ComponentModel.dll");
        if (File.Exists(sysComponentModel))
        {
            refs.Add(MetadataReference.CreateFromFile(sysComponentModel));
        }

        string sysObjectModel = Path.Combine(runtimeDir, "System.ObjectModel.dll");
        if (File.Exists(sysObjectModel))
        {
            refs.Add(MetadataReference.CreateFromFile(sysObjectModel));
        }

        return CSharpCompilation.Create(
            assemblyName: "TestRazorAssembly",
            syntaxTrees: extraTrees,
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
    }

    internal sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }

        public override string Path { get; }
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    internal sealed class TestAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly TestAnalyzerConfigOptions _global;

        public TestAnalyzerConfigOptionsProvider(string? rootNamespace, string? projectDir)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (rootNamespace is not null)
            {
                dict["build_property.RootNamespace"] = rootNamespace;
            }

            if (projectDir is not null)
            {
                dict["build_property.ProjectDir"] = projectDir;
            }

            _global = new TestAnalyzerConfigOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => TestAnalyzerConfigOptions.Empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => TestAnalyzerConfigOptions.Empty;
    }

    private sealed class TestAnalyzerConfigOptions : AnalyzerConfigOptions
    {
        public static readonly TestAnalyzerConfigOptions Empty = new(new Dictionary<string, string>());
        private readonly Dictionary<string, string> _values;

        public TestAnalyzerConfigOptions(Dictionary<string, string> values) => _values = values;

        public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
    }
}
