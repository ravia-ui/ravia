using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW3WebCodegenTests
{
    private const string FakeRaviaWebStubCs = """
        namespace Ravia.Web
        {
            public interface IRaviaWebRenderable
            {
                void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId);
            }

            public delegate void WebRenderFragmentDelegate(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey);
            public delegate void WebRenderFragmentDelegate<TContext>(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey, in TContext context);

            public enum WebNodeKind : byte
            {
                Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5, TextInput = 6, TextArea = 7,
                ScrollView = 8, Popover = 9, Tooltip = 10, Image = 11, Icon = 12, Video = 13, MapView = 14,
                Canvas = 15, RichText = 16, GpuViewport = 17, NativeHost = 18,
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            public ref struct WebInterpolatedStringHandler
            {
                public WebInterpolatedStringHandler(int literalLength, int formattedCount, WebTreeBuilder builder) { }
                public void AppendLiteral(string value) { }
                public void AppendFormatted<T>(T value, string? format = null) { }
                public void AppendFormatted(System.ReadOnlySpan<byte> value) { }
            }

            public ref struct WebTreeBuilder
            {
                private static readonly global::Ravia.SafeAreaInsets s_zeroSafeArea;
                public global::Ravia.LayoutBox ViewportBox => default;
                public bool IsRtl => false;
                public ref readonly global::Ravia.SafeAreaInsets SafeAreaInsets => ref s_zeroSafeArea;
                public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, string? cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public void CloseElement() { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void Text(uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, System.ReadOnlySpan<byte> text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void Text(uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void TextSpan(uint compId, uint key, System.ReadOnlySpan<byte> text) { }
                public void TextSpan(uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text) { }
                public void TextInput(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? val, string? ph, bool multi, bool pwd, bool ro, ushort slot, global::Ravia.InteractionFlags flags, string? aria = null, string? testId = null) { }
                public void Icon(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.RaviaIcon icon) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.ImageSource src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void VideoSurface(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? source, bool showControls = true, bool autoPlay = false, bool muted = false, bool loop = false, ushort eventSlotId = 0) { }
                public void GpuViewport(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? viewportId, ushort eventSlotId = 0) { }
                public void NativeHost(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? viewKind, ushort eventSlotId = 0) { }
                public void OpenOverlay(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.OverlayPlacement placement, short offset, bool isOpen, bool isTooltip, ushort eventSlotId = 0) { }
                public void CloseOverlay() { }
                public void BindKeyedEvent<TArg>(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, TArg arg, global::Ravia.KeyedEventThunk<TArg> thunk) { }
                public void BindContextCommand(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, global::Ravia.UiCommand command) { }
                public global::Ravia.CascadingValueScope<T> PushCascadingValue<T>(global::Ravia.ComponentId ownerId, uint callSiteId, uint stableKey, in T value, string? name = null, bool isFixed = false) => default;
                public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                public global::Ravia.RaviaServiceScopeHandle BeginComponentScope(global::Ravia.ComponentId ownerId) => default;
                public void PushActiveScope(in global::Ravia.RaviaServiceScopeHandle scope) { }
                public void PopActiveScope() { }
                public global::Ravia.ComponentId MountScopedChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst, global::Ravia.RaviaServiceScopeHandle scope) => default;
                public TService GetRequiredService<TService>(System.Type consumerType) where TService : notnull => default!;
                public TService? GetOptionalService<TService>() where TService : class => null;
                public TService? GetOptionalValueService<TService>() where TService : struct => null;
                public bool TryGetService<TService>(out TService service) where TService : notnull { service = default!; return false; }
                public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                public void RegisterWebFragment(in global::Ravia.RenderFragment f, WebRenderFragmentDelegate thunk) { }
                public void RegisterWebFragment<TContext>(in global::Ravia.RenderFragment<TContext> f, WebRenderFragmentDelegate<TContext> thunk) { }
                public void InvokeFragment(in global::Ravia.RenderFragment f, uint itemKey = 0u) { }
                public void InvokeFragment<TContext>(in global::Ravia.RenderFragment<TContext> f, in TContext ctx, uint itemKey = 0u) { }
            }
        }
        """;

    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        }

        public override string Path { get; }

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly DictOptions _global;

        public DictOptionsProvider(Dictionary<string, string> values) => _global = new DictOptions(values);

        public override AnalyzerConfigOptions GlobalOptions => _global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => DictOptions.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => DictOptions.Empty;

        private sealed class DictOptions : AnalyzerConfigOptions
        {
            public static readonly DictOptions Empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            private readonly Dictionary<string, string> _values;

            public DictOptions(Dictionary<string, string> values) => _values = values;

            public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
        }
    }

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunGenerator(
        string fileName,
        string content,
        bool referenceRaviaWeb,
        string? explicitRaviaEmitWeb = null)
    {
        SyntaxTree[] trees = referenceRaviaWeb
            ? [CSharpSyntaxTree.ParseText(FakeRaviaWebStubCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB3",
        };
        if (explicitRaviaEmitWeb is not null)
        {
            opts["build_property.RaviaEmitWeb"] = explicitRaviaEmitWeb;
        }

        AdditionalText text = new InMemoryAdditionalText(fileName, content);
        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(text),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    [Fact]
    public void Compiler_RaviaEmitWeb_AutoDetects_And_PreservesNativeDefault()
    {
        const string markup = """
            <Col Class="p-4 gap-3 bg-surface">
                <Box Class="relative">
                    <Button Class="px-4 py-2 rounded-lg bg-accent" OnClick="@Increment">Clicks: @_count</Button>
                    <Tooltip Placement="@OverlayPlacement.BottomStart">
                        <Text>Pure CSS hover/focus tooltip</Text>
                    </Tooltip>
                </Box>
                <TextInput @bind-Value="_note" Placeholder="Type..." Class="p-2 border" />
                @for (int i = 0; i < 3; i++)
                {
                    <Button @key="i" OnClick="@(() => SelectItem(i))">Item @i</Button>
                }
            </Col>
            @code {
                private int _count;
                private string _note = "";
                private int _selected;
                private void Increment() { _count++; StateHasChanged(); }
                private void SelectItem(int idx) { _selected = idx; StateHasChanged(); }
            }
            """;

        // 1. Without Ravia.Web referenced: native-only emission (no IRaviaWebRenderable / RenderWeb).
        (GeneratorDriverRunResult nativeRes, Compilation nativeComp) = RunGenerator("CounterPanel.ravia", markup, referenceRaviaWeb: false);
        Assert.Empty(nativeRes.Diagnostics);
        Assert.Empty(nativeComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string nativeSrc = nativeRes.GeneratedTrees.Single(t => t.FilePath.Contains("CounterPanel", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("IRaviaWebRenderable", nativeSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("RenderWeb(", nativeSrc, StringComparison.Ordinal);

        // 2. With Ravia.Web referenced AND RaviaEmitWeb=false: byte-identical to native-only output!
        (GeneratorDriverRunResult disabledRes, Compilation disabledComp) = RunGenerator("CounterPanel.ravia", markup, referenceRaviaWeb: true, explicitRaviaEmitWeb: "false");
        Assert.Empty(disabledRes.Diagnostics);
        Assert.Empty(disabledComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string disabledSrc = disabledRes.GeneratedTrees.Single(t => t.FilePath.Contains("CounterPanel", StringComparison.Ordinal)).ToString();
        Assert.Equal(nativeSrc, disabledSrc);

        // 3. With Ravia.Web referenced (auto-detected): emits IRaviaWebRenderable + RenderWeb with zero duplicate cases or diagnostics!
        (GeneratorDriverRunResult webRes, Compilation webComp) = RunGenerator("CounterPanel.ravia", markup, referenceRaviaWeb: true);
        Assert.Empty(webRes.Diagnostics);
        Assert.Empty(webComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string webSrc = webRes.GeneratedTrees.Single(t => t.FilePath.Contains("CounterPanel", StringComparison.Ordinal)).ToString();

        Assert.Contains("global::Ravia.Web.IRaviaWebRenderable", webSrc, StringComparison.Ordinal);
        Assert.Contains("public void RenderWeb(scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId)", webSrc, StringComparison.Ordinal);
        Assert.Contains("b.BindKeyedEvent(", webSrc, StringComparison.Ordinal);
        Assert.Contains("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Tooltip", webSrc, StringComparison.Ordinal);

        // Tooltip in RenderWeb must NOT gate on b.IsHovered!
        int renderWebIdx = webSrc.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        int dispatchIdx = webSrc.IndexOf("public override void DispatchEvent(", StringComparison.Ordinal);
        string renderWebBody = webSrc.Substring(renderWebIdx, dispatchIdx - renderWebIdx);
        Assert.DoesNotContain("b.IsHovered", renderWebBody, StringComparison.Ordinal);

        // Verify zero duplicate `case N when ...:` labels in DispatchEvent.
        string dispatchBody = webSrc.Substring(dispatchIdx);
        MatchCollection matches = Regex.Matches(dispatchBody, @"case \d+ when [^:]+:");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in matches)
        {
            Assert.True(seen.Add(m.Value), $"Duplicate DispatchEvent case emitted: {m.Value}");
        }

        // 4. RAV001 (raw HTML) and RAV002 (IJSRuntime) remain strictly enforced with zero doubled diagnostics.
        (GeneratorDriverRunResult rawHtmlRes, _) = RunGenerator("BadHtml.ravia", "<div>Nope</div>", referenceRaviaWeb: true);
        Assert.Single(rawHtmlRes.Diagnostics, static d => d.Id == "RAV001");

        (GeneratorDriverRunResult jsRuntimeRes, _) = RunGenerator("BadJs.ravia", "@inject IJSRuntime Js\n<Text>Hi</Text>", referenceRaviaWeb: true);
        Assert.Single(jsRuntimeRes.Diagnostics, static d => d.Id == "RAV002");
    }

    [Fact]
    public void Compiler_WebEmission_SupportsControlFlow_And_CascadingValue()
    {
        const string markup = """
            <CascadingValue Value="@_theme">
                @if (_show)
                {
                    <Text>Visible: @_theme</Text>
                }
                else
                {
                    <Text>Hidden</Text>
                }
                @switch (_mode)
                {
                    case 1:
                        <Text>One</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
            </CascadingValue>
            @code {
                private string _theme = "dark";
                private bool _show = true;
                private int _mode = 1;
            }
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunGenerator("ControlFlowWeb.ravia", markup, referenceRaviaWeb: true);
        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string src = res.GeneratedTrees.Single(t => t.FilePath.Contains("ControlFlowWeb", StringComparison.Ordinal)).ToString();
        Assert.Contains("b.PushCascadingValue(", src, StringComparison.Ordinal);
        Assert.Contains("switch (_mode)", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_WebEmission_StyleOverride_GenericChild_DynamicClass_And_ConditionalRef()
    {
        const string extraTypesCs = """
            namespace TestB3
            {
                public sealed class ChildCard : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter]
                    public global::Ravia.StyleOverride Style { get; set; }

                    public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId) { }
                }

                public sealed class DataPill<TItem> : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter]
                    public TItem? Value { get; set; }

                    [global::Ravia.Parameter]
                    public global::Ravia.StyleOverride Style { get; set; }

                    public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId) { }
                }
            }
            """;

        const string markup = """
            <Col Class="@(_active ? "bg-accent" : "bg-surface")">
                <ChildCard Class="ps-4 pt-safe md:p-6" />
                <DataPill Value="@(_count + 1)" Class="md:p-4" />
                @if (_showCard)
                {
                    <ChildCard @ref="_cardRef" />
                }
                <Popover Open="@_showCard">
                    <ChildCard @ref="_popoverCardRef" />
                </Popover>
            </Col>
            @code {
                private bool _active = true;
                private bool _showCard = true;
                private int _count = 42;
                private ChildCard? _cardRef;
                private ChildCard? _popoverCardRef;
            }
            """;

        SyntaxTree[] trees =
        [
            CSharpSyntaxTree.ParseText(FakeRaviaWebStubCs),
            CSharpSyntaxTree.ParseText(extraTypesCs),
        ];
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB3",
        };
        AdditionalText text = new InMemoryAdditionalText("WebRichChildHost.ravia", markup);
        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(text),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorDriverRunResult res = driver.GetRunResult();

        Assert.Empty(res.Diagnostics);
        Diagnostic[] errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);

        string src = res.GeneratedTrees.Single(t => t.FilePath.Contains("WebRichChildHost", StringComparison.Ordinal)).ToString();
        int renderWebIdx = src.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        string webSection = src.Substring(renderWebIdx);

        // #9a: responsive/RTL/safe-area StyleOverride setup emitted into RenderWeb!
        Assert.Contains("b.IsBreakpointActive(", webSection, StringComparison.Ordinal);
        // #9b: pure-data generic child helper emitted and invoked in RenderWeb!
        Assert.Contains("__RenderWebGenericChild_0(", webSection, StringComparison.Ordinal);
        Assert.Contains("private void __RenderWebGenericChild_0<", webSection, StringComparison.Ordinal);
        // #13a: dynamic Class uses interpolated handler (zero string concat `" + "`).
        Assert.DoesNotContain("\" + \" \" +", webSection, StringComparison.Ordinal);
        // #13b: conditional @ref clears to default! on unmount in RenderWeb (both @if and <Popover>)!
        Assert.Contains("__wrefVisited_0 = false;", webSection, StringComparison.Ordinal);
        Assert.Contains("_cardRef = default!;", webSection, StringComparison.Ordinal);
        Assert.Contains("_popoverCardRef = default!;", webSection, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_WebEmission_AllPrimitives_ControlFlow_And_RaviaIconPrefixes()
    {
        const string markup = """
            <Col Class="p-4 gap-2">
                <Row Class="items-center gap-2">
                    <Box Class="p-2" TestId="box1" AriaLabel="BoxAria">
                        <Text Class="font-bold">Static</Text>
                        <Text>Val: @_val</Text>
                    </Box>
                    <Button OnClick="@Tap" Class="px-2 py-1">Go</Button>
                    <Icon Name="Check" Class="w-4 h-4" />
                    <Icon Name="RaviaIcon.Info" Class="w-4 h-4" />
                    <Icon Name="@RaviaIcon.Search" Class="w-4 h-4" />
                    <Image Src="a.png" Alt="img" Class="w-[24px] h-[24px]" />
                    <SvgImage Src="a.svg" Class="w-6 h-6" />
                </Row>
                <RichText Class="text-sm"><Span Class="font-bold">Bold</Span><Span>Plain</Span></RichText>
                <SelectionArea><SelectionOptOut><Text>NoSelect</Text></SelectionOptOut></SelectionArea>
                <ScrollView Class="h-[100px]">
                    <Virtualize Items="@_items" ItemSize="20" Context="item">
                        <Text>@item</Text>
                    </Virtualize>
                </ScrollView>
                <TextInput @bind-Value="_text" Placeholder="Input" />
                <TextArea @bind-Value="_text" Placeholder="Area" />
                <VideoSurface Source="@_video" Playing="true" Class="w-full h-[120px]" />
                <GpuViewport Viewport="@_vp" Class="w-full h-[120px]" />
                <NativeHost Host="@_nh" Class="w-full h-[80px]" />
                <Canvas Class="w-[100px] h-[60px]" OnPaint="@DrawCanvas" />
                <TextInput Value="StaticVal" Placeholder="P" />
                <TextInput Value="@_text" Placeholder="P2" />
                <Virtualize Items="@_items" Context="it">
                    <Text>I @it</Text>
                </Virtualize>
                <LayoutBox Class="p-1"><Text>LB</Text></LayoutBox>
                <ShortcutScope Bindings="@_bindings"><Text>SC</Text></ShortcutScope>
                <CascadingValue Value="@_val"><Text>CV</Text></CascadingValue>
                @for (int i = 0; i < 2; i++)
                {
                    <Text @key="@i">For @i</Text>
                }
                @foreach (string s in _items)
                {
                    <Text @key="@s">@s</Text>
                }
                @switch (_val)
                {
                    case 0:
                        <Text>Zero</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
            </Col>
            @code {
                private int _val;
                private string _text = "";
                private string[] _items = ["a", "b"];
                private string _video = "clip.mp4";
                private global::Ravia.IGpuViewport? _vp;
                private global::Ravia.INativeHostSurface? _nh;
                private global::Ravia.IShortcutHandler? _bindings;
                private void Tap() => _val++;
                private void DrawCanvas(ref CanvasDrawContext ctx, float w, float h) { }
            }
            """;

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([CSharpSyntaxTree.ParseText(FakeRaviaWebStubCs)]);
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB3",
        };
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText("AllWebPrims.ravia", markup)),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorDriverRunResult res = driver.GetRunResult();
        Assert.Empty(res.Diagnostics);
        Diagnostic[] errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);

        string src = res.GeneratedTrees.Single(t => t.FilePath.Contains("AllWebPrims", StringComparison.Ordinal)).ToString();
        Assert.Contains("global::Ravia.RaviaIcon.Info", src, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaIcon.RaviaIcon.", src, StringComparison.Ordinal);
        Assert.Contains("public void RenderWeb(", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_WebEmission_ChildComponents_ScopedDi_Fragments_Binds_And_Generics()
    {
        const string childTypesCs = """
            namespace TestB3
            {
                public sealed class ReqSvc { }
                public sealed class OptSvc { }
                public readonly struct ValSvc { }
                public sealed class DefSvc { }

                [global::Ravia.RaviaScoped]
                public sealed class ScopedChild : global::Ravia.RaviaComponent
                {
                    public ScopedChild(ReqSvc req, OptSvc? opt, ValSvc? val, DefSvc? def = null) { }

                    [global::Ravia.Parameter] public string? Title { get; set; }
                    [global::Ravia.Parameter] public string Value { get; set; } = "";
                    [global::Ravia.Parameter] public global::Ravia.RaviaCallback<string> ValueChanged { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.RenderFragment ChildContent { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.RenderFragment<string> RowTemplate { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }

                    public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId) { }
                }

                public sealed class GenericCard<TItem> : global::Ravia.RaviaComponent
                    where TItem : class
                {
                    [global::Ravia.Parameter] public TItem? Item { get; set; }
                    [global::Ravia.Parameter] public string Value { get; set; } = "";
                    [global::Ravia.Parameter] public global::Ravia.RaviaCallback<string> ValueChanged { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.RenderFragment ChildContent { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.RenderFragment<TItem> ItemTemplate { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }

                    public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId) { }
                }
            }
            """;

        const string markup = """
            <Col Class="p-2">
                <ScopedChild Title="Hello" Class="p-3" @bind-Value="_val">
                    <ChildContent>
                        <Text>Body @_val</Text>
                    </ChildContent>
                    <RowTemplate Context="row">
                        <Text>Row: @row</Text>
                    </RowTemplate>
                </ScopedChild>
                <GenericCard Item="@_val" @bind-Value="_val" Class="p-2">
                    <ChildContent>
                        <Text>GenericBody</Text>
                    </ChildContent>
                    <ItemTemplate Context="it">
                        <Text>Item: @it</Text>
                    </ItemTemplate>
                </GenericCard>
                @if (_show)
                {
                    <ScopedChild Title="Cond" @bind-Value="_val" />
                }
                <Col>
                    @ChildContent
                    @ItemTemplate("top")
                    @for (int fi = 0; fi < 2; fi++)
                    {
                        @ChildContent
                        @ItemTemplate($"row-{fi}")
                    }
                    <Text></Text>
                    <Text>@($"raw-interp-{_val}")</Text>
                </Col>
            </Col>
            @code {
                [global::Ravia.Parameter] public global::Ravia.RenderFragment ChildContent { get; set; }
                [global::Ravia.Parameter] public global::Ravia.RenderFragment<string> ItemTemplate { get; set; }
                private string _val = "alpha";
                private bool _show = true;
            }
            """;

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([
            CSharpSyntaxTree.ParseText(FakeRaviaWebStubCs),
            CSharpSyntaxTree.ParseText(childTypesCs),
        ]);
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB3",
        };
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText("HostComp.ravia", markup)),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorDriverRunResult res = driver.GetRunResult();
        Assert.Empty(res.Diagnostics);
        Diagnostic[] errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);

        string src = res.GeneratedTrees.Single(t => t.FilePath.Contains("HostComp", StringComparison.Ordinal)).ToString();
        Assert.Contains("BeginComponentScope", src, StringComparison.Ordinal);
        Assert.Contains("MountScopedChild", src, StringComparison.Ordinal);
        Assert.Contains("GetRequiredService", src, StringComparison.Ordinal);
        Assert.Contains("GetOptionalService", src, StringComparison.Ordinal);
        Assert.Contains("GetOptionalValueService", src, StringComparison.Ordinal);
        Assert.Contains("TryGetService", src, StringComparison.Ordinal);
        Assert.Contains("RegisterWebFragment", src, StringComparison.Ordinal);
        Assert.Contains("__RenderWebFragThunk_", src, StringComparison.Ordinal);
    }
}
