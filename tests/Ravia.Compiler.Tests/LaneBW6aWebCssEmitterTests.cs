using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Ravia.Compiler.WebCss;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW6aWebCssEmitterTests
{
    internal const string FullRaviaWebStubCs = """
        namespace Ravia.Web
        {
            public interface IRaviaWebRenderable
            {
                void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId);
            }

            public static class RaviaWebCssRegistry
            {
                public static void RegisterProvider(string assemblyKey, System.Func<string> stylesheetProvider) { }
            }

            public static class RaviaWebAssetRegistry
            {
                public static void SetDefaultPackageId(string packageId) { }
                public static void RegisterPackage(string packageId, System.Reflection.Assembly assembly, params string[] logicalPaths) { }
            }

            public delegate void WebRenderFragmentDelegate(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey);
            public delegate void WebRenderFragmentDelegate<TContext>(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey, in TContext context);

            public enum WebNodeKind : byte
            {
                Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5, TextInput = 6, TextArea = 7,
                ScrollView = 8, Popover = 9, Tooltip = 10, Image = 11, Icon = 12, Video = 13, MapView = 14,
                Canvas = 15, RichText = 16, GpuViewport = 17, NativeHost = 18, Anchor = 19,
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
                public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                public void SetNextChildClassHint([System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass) { }
                public void SetNextChildClassHint(string? cssClass) { }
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
                public void Icon(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.RaviaIcon icon, ushort eventSlotId = 0, string? ariaLabel = null, string? testId = null) { }
                public void IconSrc(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> iconUrlUtf8, ushort eventSlotId = 0, string? ariaLabel = null, string? testId = null) { }
                public void IconAsset(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.RaviaIconAsset? asset, ushort eventSlotId = 0, string? ariaLabel = null, string? testId = null) { }
                public void IconPath(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? pathData, float viewBox = 24f, float strokeWidth = 2f, ushort eventSlotId = 0, string? ariaLabel = null, string? testId = null) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, in global::Ravia.ImageSource src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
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

    internal sealed class InMemoryAdditionalText : AdditionalText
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

    internal sealed class DictOptionsProvider : AnalyzerConfigOptionsProvider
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

    internal static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunWebGenerator(
        IEnumerable<(string Path, string Content)> additionalFiles,
        bool referenceRaviaWeb,
        Dictionary<string, string>? extraOptions = null,
        IEnumerable<string>? extraCSharpSources = null,
        IEnumerable<MetadataReference>? extraReferences = null)
    {
        var trees = new List<SyntaxTree>();
        if (referenceRaviaWeb)
        {
            trees.Add(CSharpSyntaxTree.ParseText(FullRaviaWebStubCs));
        }

        if (extraCSharpSources is not null)
        {
            foreach (string src in extraCSharpSources)
            {
                trees.Add(CSharpSyntaxTree.ParseText(src));
            }
        }

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees.ToArray());
        if (extraReferences is not null)
        {
            compilation = compilation.AddReferences(extraReferences);
        }

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestWebApp",
            ["build_property._RaviaPackageId"] = "TestWebApp",
        };
        if (extraOptions is not null)
        {
            foreach (KeyValuePair<string, string> kv in extraOptions)
            {
                opts[kv.Key] = kv.Value;
            }
        }

        ImmutableArray<AdditionalText> texts = additionalFiles
            .Select(static f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content))
            .ToImmutableArray();

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: texts,
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    internal static string ExtractStylesheetText(SyntaxTree cssTree)
    {
        Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax prop = cssTree
            .GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax>()
            .Single(static p => p.Identifier.ValueText == "Stylesheet");

        Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax literal = prop
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax>()
            .First();

        return literal.Token.ValueText;
    }

    // Must-Fail Matrix Row #1
    [Fact]
    public void DesktopBuild_WithoutRaviaWeb_EmitsZeroWebCssAndAssetBootstrap()
    {
        const string markup = """
            <Col Class="p-4 gap-3 bg-surface sm:flex-row">
                <Text Class="text-lg font-bold">Desktop Only</Text>
            </Col>
            """;

        const string themeJson = """
            {
              "colors": {
                "brand": { "dark": "#22D3EE", "light": "#0284C7" }
              }
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaAssetManifest"] = "assets/logo.svg",
            ["build_property._RaviaFontManifest"] = "Inter=assets/fonts/Inter.ttf",
        };

        (GeneratorDriverRunResult res, Compilation comp) = RunWebGenerator(
            [("DesktopPage.ravia", markup), ("ravia.theme.json", themeJson)],
            referenceRaviaWeb: false,
            extraOptions: opts);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.DoesNotContain(res.GeneratedTrees, static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal));
        Assert.DoesNotContain(res.GeneratedTrees, static t => t.FilePath.Contains("RaviaWebAssetsBootstrap", StringComparison.Ordinal));
    }

    // Must-Fail Matrix Row #2
    [Fact]
    public void WebCssEmitter_TreeShakesOrdersResetsAndScalesAllTokenFamilies()
    {
        const string navStubCs = """
            namespace Ravia.Navigation
            {
                public sealed class NavLink : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public string To { get; set; } = "";
                    [global::Ravia.Parameter] public string? ActiveClass { get; set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b) { }
                }
            }
            """;

        const string themeJson = """
            {
              "colors": {
                "app": { "dark": "#05070B", "light": "#F8FAFC" },
                "brand": { "dark": "#22D3EE", "light": "#0891B2" }
              }
            }
            """;

        const string markup = """
            @using Ravia.Navigation
            <Col Class="p-4 px-3 pl-2 bg-app bg-brand/20 bg-[#1E293B]/80 border border-b-2 border-accent">
                <Box Class="grid grid-cols-2 grid-auto-fit-sm gap-4 ps-4 pe-3 ms-2 me-1 start-2 end-4 rounded-s-lg text-start text-end dir-auto">
                    <Box Class="bg-gradient-to-r from-accent via-surface to-brand scale-105 translate-x-2 blur-sm shadow-md shadow-accent ring-2 ring-focus-ring">
                        <Button Class="transition duration-200 ease-out sm:hover:-rotate-1 animate-pulse">
                            Action
                        </Button>
                    </Box>
                </Box>
                <NavLink To="/docs" ActiveClass="@(_flag ? "bg-surface-elevated" : "bg-surface")" />
            </Col>
            @code {
                private bool _flag;
            }
            """;

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaFontManifest"] = "Inter=assets/fonts/Inter.ttf",
        };

        (GeneratorDriverRunResult res1, Compilation comp1) = RunWebGenerator(
            [("KitchenSink.ravia", markup), ("ravia.theme.json", themeJson)],
            referenceRaviaWeb: true,
            extraOptions: opts,
            extraCSharpSources: [navStubCs]);

        Assert.Empty(res1.Diagnostics);
        Assert.Empty(comp1.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree cssTree1 = res1.GeneratedTrees.Single(static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal));
        string genCs1 = cssTree1.ToString();

        // Deterministic byte-identical emission across runs.
        (GeneratorDriverRunResult res2, _) = RunWebGenerator(
            [("KitchenSink.ravia", markup), ("ravia.theme.json", themeJson)],
            referenceRaviaWeb: true,
            extraOptions: opts,
            extraCSharpSources: [navStubCs]);
        string genCs2 = res2.GeneratedTrees.Single(static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal)).ToString();
        Assert.Equal(genCs1, genCs2);

        // Namespace isolation + Hot Reload getter + ModuleInitializer registration.
        Assert.Contains("namespace TestWebApp", genCs1, StringComparison.Ordinal);
        Assert.Contains("public static string Stylesheet =>", genCs1, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.RaviaWebCssRegistry.RegisterProvider(", genCs1, StringComparison.Ordinal);

        string css = ExtractStylesheetText(cssTree1);

        // 0. Explicit unified state-outer/breakpoint-inner @layer precedence header for multi-assembly order independence.
        Assert.Contains(WebCssStylesheetEmitter.M16LayerOrderDeclaration, css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-reset {", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-r0 {", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-r1 {", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-r2 {", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-r3 {", css, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-hover {", css, StringComparison.Ordinal);
        Assert.Contains("@layer none, sm, md, lg, xl;", css, StringComparison.Ordinal);
        Assert.Contains("@layer orig-default, orig-global, orig-scope, orig-variant, orig-class, r0, r1, r2, r3, orig-local;", css, StringComparison.Ordinal);

        // 1. @font-face rule
        Assert.Contains("font-family: \"Inter\";", css, StringComparison.Ordinal);
        Assert.Contains("url(\"_content/TestWebApp/assets/fonts/Inter.ttf\")", css, StringComparison.Ordinal);

        // 2. BuiltInEnumMember alias override (--ravia-app-background, NOT --ravia-app) + custom --ravia-custom-brand
        Assert.Contains("--ravia-app-background: #05070bff;", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-app-background: #f8fafcff;", css, StringComparison.Ordinal);
        Assert.DoesNotContain("--ravia-app:", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-custom-brand: #22d3eeff;", css, StringComparison.Ordinal);

        // 3. Per-element composition reset (prevents parent-to-child inheritance bleed)
        Assert.Contains("*, ::before, ::after {", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-tx: 0px;", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-ring-val: 0 0 #0000;", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-shadow-color: var(--ravia-shadow);", css, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--ravia-border-subtle);", css, StringComparison.Ordinal);

        // 4. Tree-shaken @keyframes: animate-pulse present, unused spin/bounce absent.
        Assert.Contains("@keyframes ravia-pulse {", css, StringComparison.Ordinal);
        Assert.DoesNotContain("@keyframes ravia-spin", css, StringComparison.Ordinal);
        Assert.DoesNotContain("@keyframes ravia-bounce", css, StringComparison.Ordinal);

        // 5. Tree-shaken utilities: unused p-9 / bg-danger omitted.
        Assert.DoesNotContain(".p-9 {", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".bg-danger {", css, StringComparison.Ordinal);

        // 6. Opacity & hex: color-mix on theme var + hex alpha fold (with unconditional --ravia-bg-current/--ravia-bg-solid).
        Assert.Contains("color-mix(in srgb, var(--ravia-custom-brand) 20%, transparent)", css, StringComparison.Ordinal);
        Assert.Contains(".bg-\\[\\#1E293B\\]\\/80 { background-color: #1e293bcc; --ravia-bg-current: #1e293bcc; --ravia-bg-solid: initial; }", css, StringComparison.Ordinal);

        // 7. RTL logical properties + dir-auto
        Assert.Contains(".ps-4 { padding-inline-start: 16px; }", css, StringComparison.Ordinal);
        Assert.Contains(".pe-3 { padding-inline-end: 12px; }", css, StringComparison.Ordinal);
        Assert.Contains(".ms-2 { margin-inline-start: 8px; }", css, StringComparison.Ordinal);
        Assert.Contains(".me-1 { margin-inline-end: 4px; }", css, StringComparison.Ordinal);
        Assert.Contains(".start-2 { inset-inline-start: 8px; }", css, StringComparison.Ordinal);
        Assert.Contains(".end-4 { inset-inline-end: 16px; }", css, StringComparison.Ordinal);
        Assert.Contains(".rounded-s-lg { border-start-start-radius: 12px; border-end-start-radius: 12px; }", css, StringComparison.Ordinal);
        Assert.Contains(".text-start { text-align: start; }", css, StringComparison.Ordinal);
        Assert.Contains(".text-end { text-align: end; }", css, StringComparison.Ordinal);
        Assert.Contains(".dir-auto { unicode-bidi: plaintext; text-align: start; }", css, StringComparison.Ordinal);

        // 8. Borders: .border emits width+style without color shorthand reset; border-b-2 emits per-side.
        Assert.Contains(".border { border-width: 1px; border-style: solid; }", css, StringComparison.Ordinal);
        Assert.Contains(".border-b-2 { border-bottom-width: 2px; border-bottom-style: solid; }", css, StringComparison.Ordinal);

        // 9. Grid, gradients, transforms, blur, explicit-gated shadow/ring
        Assert.Contains(".grid-cols-2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); }", css, StringComparison.Ordinal);
        Assert.Contains(".grid-auto-fit-sm { display: grid; grid-template-columns: repeat(auto-fit, minmax(", css, StringComparison.Ordinal);
        Assert.Contains(".bg-gradient-to-r { --ravia-bg-grad: linear-gradient(90deg, var(--ravia-grad-stops,", css, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", css, StringComparison.Ordinal);
        Assert.Contains(".scale-105 { --ravia-sx: 1.05; --ravia-sy: 1.05;", css, StringComparison.Ordinal);
        Assert.Contains(".blur-sm { filter: blur(8px); }", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".shadow-md { --ravia-shadow-color:", css, StringComparison.Ordinal);
        Assert.Contains(".shadow-accent { --ravia-shadow-color: var(--ravia-accent); }", css, StringComparison.Ordinal);
        Assert.Contains(".ring-focus-ring { --ravia-ring-color: var(--ravia-focus-ring); }", css, StringComparison.Ordinal);

        // 10. Transition default 150ms + duration-200 ordered after .transition
        Assert.Contains(".transition { transition-property:", css, StringComparison.Ordinal);
        Assert.Contains("transition-duration: 150ms; transition-timing-function: cubic-bezier(0.4, 0, 0.2, 1);", css, StringComparison.Ordinal);
        int transitionIdx = css.IndexOf(".transition {", StringComparison.Ordinal);
        int durationIdx = css.IndexOf(".duration-200 {", StringComparison.Ordinal);
        Assert.True(transitionIdx >= 0 && durationIdx > transitionIdx, ".duration-200 must appear after .transition.");

        // 11. Combined responsive + interactive variant sm:hover:-rotate-1
        Assert.Contains("@media (min-width: 640px) {", css, StringComparison.Ordinal);
        Assert.Contains(".sm\\:hover\\:-rotate-1:hover { --ravia-rot: -1deg;", css, StringComparison.Ordinal);

        // 12. ActiveClass Expression ternary extraction
        Assert.Contains(".bg-surface-elevated { background-color: var(--ravia-surface-elevated); --ravia-bg-current: var(--ravia-surface-elevated); --ravia-bg-solid: var(--ravia-surface-elevated); }", css, StringComparison.Ordinal);
        Assert.Contains(".bg-surface { background-color: var(--ravia-surface); --ravia-bg-current: var(--ravia-surface); --ravia-bg-solid: var(--ravia-surface); }", css, StringComparison.Ordinal);

        // 13. Cascade rank order: p-4 (rank 0) < px-3 (rank 1) < pl-2 (rank 2)
        int p4Idx = css.IndexOf(".p-4 {", StringComparison.Ordinal);
        int px3Idx = css.IndexOf(".px-3 {", StringComparison.Ordinal);
        int pl2Idx = css.IndexOf(".pl-2 {", StringComparison.Ordinal);
        Assert.True(p4Idx >= 0 && px3Idx > p4Idx && pl2Idx > px3Idx, "Cascade rank must order p-4 < px-3 < pl-2.");
    }

    // Must-Fail Matrix Row #7 (Compiler half)
    [Fact]
    public void CssAndXssSanitization_EscapesTokensBlocksStyleBreakout()
    {
        const string markup = """
            <Col Class="w-[50%] bg-[#1E293B]/80 font-[Bad</style><script>alert(1)</script>] text-primary">
                <Text>Safe</Text>
            </Col>
            """;

        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property._RaviaFontManifest"] = "Evil</style><script>=assets/fonts/evil</style>.ttf|CleanSans=assets/fonts/Clean.ttf",
        };

        (GeneratorDriverRunResult res, Compilation comp) = RunWebGenerator(
            [("SanitizePage.ravia", markup)],
            referenceRaviaWeb: true,
            extraOptions: opts);

        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree cssTree = res.GeneratedTrees.Single(static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal));
        string css = ExtractStylesheetText(cssTree);

        Assert.DoesNotContain("</style", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", css, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".w-\\[50\\%\\] { width: 50%; }", css, StringComparison.Ordinal);
        Assert.Contains(".bg-\\[\\#1E293B\\]\\/80 { background-color: #1e293bcc; --ravia-bg-current: #1e293bcc; --ravia-bg-solid: initial; }", css, StringComparison.Ordinal);
        Assert.Contains("font-family: \"CleanSans\";", css, StringComparison.Ordinal);
    }

    // Round 1 Regression (Fix #8): exact prefix boundaries prevent rounded-lg / border-yellow / border-emerald rank misclassification.
    [Fact]
    public void WebCssEmitter_CascadeRank_PrefixBoundariesAndPerSideBorderGating()
    {
        const string themeJson = """
            {
              "colors": {
                "yellow": { "dark": "#EAB308", "light": "#CA8A04" },
                "emerald": { "dark": "#10B981", "light": "#059669" }
              }
            }
            """;

        const string markup = """
            <Col Class="rounded-lg rounded-sm rounded-l-md rounded-s-md border border-y-2 border-yellow border-emerald border-subtle border-s-2">
                <Text>Ranks</Text>
            </Col>
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunWebGenerator(
            [("RankCheck.ravia", markup), ("ravia.theme.json", themeJson)],
            referenceRaviaWeb: true);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree cssTree = res.GeneratedTrees.Single(static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal));
        string css = ExtractStylesheetText(cssTree);

        int r0Idx = css.IndexOf("@layer ravia-r0 {", StringComparison.Ordinal);
        int r1Idx = css.IndexOf("@layer ravia-r1 {", StringComparison.Ordinal);
        int r2Idx = css.IndexOf("@layer ravia-r2 {", StringComparison.Ordinal);
        Assert.True(r0Idx >= 0 && r1Idx > r0Idx && r2Idx > r1Idx);

        string r0Block = css.Substring(r0Idx, r1Idx - r0Idx);
        string r1Block = css.Substring(r1Idx, r2Idx - r1Idx);
        string r2Block = css.Substring(r2Idx);

        // Uniform radii & uniform border belong in r0 (NOT misclassified as rounded-l / rounded-s!).
        Assert.Contains(".rounded-lg { border-radius: 12px; }", r0Block, StringComparison.Ordinal);
        Assert.Contains(".rounded-sm { border-radius: 4px; }", r0Block, StringComparison.Ordinal);
        Assert.Contains(".border { border-width: 1px; border-style: solid; }", r0Block, StringComparison.Ordinal);

        // Axis/side-pair radii and axis borders belong in r1.
        Assert.Contains(".rounded-l-md {", r1Block, StringComparison.Ordinal);
        Assert.Contains(".rounded-s-md { border-start-start-radius: 8px; border-end-start-radius: 8px; }", r1Block, StringComparison.Ordinal);
        Assert.Contains(".border-y-2 {", r1Block, StringComparison.Ordinal);

        // border-yellow, border-emerald, border-subtle (colors) and border-s-2 (single logical side) belong in r2.
        Assert.Contains(".border-yellow { border-color: var(--ravia-custom-yellow); }", r2Block, StringComparison.Ordinal);
        Assert.Contains(".border-emerald { border-color: var(--ravia-custom-emerald); }", r2Block, StringComparison.Ordinal);
        Assert.Contains(".border-subtle { border-color: var(--ravia-border-subtle); }", r2Block, StringComparison.Ordinal);
        Assert.Contains(".border-s-2 { border-inline-start-width: 2px; border-inline-start-style: solid; }", r2Block, StringComparison.Ordinal);
    }

    [Fact]
    public void WebCssEmitter_AllLayoutVisualMotionLogicalAndCursorTokens_EmitDeterministicCss()
    {
        const string markup = """
            <Col Class="flex-row-reverse flex-col-reverse justify-start justify-end justify-center justify-between justify-around justify-evenly items-stretch items-start items-end items-center flex-wrap flex-wrap-reverse flex-nowrap flex-1 flex-auto flex-none grow shrink basis-1/2 relative absolute overflow-x-hidden overflow-y-scroll overflow-hidden object-cover object-contain object-none object-fill aspect-square aspect-video cursor-default cursor-pointer cursor-text cursor-grab cursor-grabbing cursor-move cursor-crosshair cursor-not-allowed cursor-ew-resize cursor-ns-resize cursor-nwse-resize cursor-nesw-resize ps-4 pe-4 ms-2 me-2 start-2 end-2 rounded-ss-md rounded-se-md rounded-es-md rounded-ee-md shadow-sm shadow-md shadow-lg shadow-none shadow-accent ring-2 ring-accent ring-0 blur-sm backdrop-blur-md backdrop-blur-none backdrop-saturate-150 transition-all transition-colors transition-opacity transition-transform transition-none duration-300 ease-in-out ease-linear ease-in ease-out animate-spin animate-pulse animate-bounce animate-ping bg-radial bg-none opacity-75">
                <Text Class="text-left text-center text-right underline line-through italic tabular-nums tracking-wide leading-6 truncate">Full matrix</Text>
            </Col>
            """;

        (GeneratorDriverRunResult res, Compilation comp) = RunWebGenerator(
            [("FullMatrix.ravia", markup)],
            referenceRaviaWeb: true);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree cssTree = res.GeneratedTrees.Single(static t => t.FilePath.Contains("RaviaWebGeneratedCss", StringComparison.Ordinal));
        string css = ExtractStylesheetText(cssTree);

        Assert.Contains("flex-direction: row-reverse;", css, StringComparison.Ordinal);
        Assert.Contains("justify-content: space-evenly;", css, StringComparison.Ordinal);
        Assert.Contains("flex-wrap: wrap-reverse;", css, StringComparison.Ordinal);
        Assert.Contains("object-fit: cover;", css, StringComparison.Ordinal);
        Assert.Contains("cursor: nwse-resize;", css, StringComparison.Ordinal);
        Assert.Contains("padding-inline-start:", css, StringComparison.Ordinal);
        Assert.Contains("margin-inline-end:", css, StringComparison.Ordinal);
        Assert.Contains("inset-inline-start:", css, StringComparison.Ordinal);
        Assert.Contains("@keyframes ravia-spin", css, StringComparison.Ordinal);
        Assert.Contains("@keyframes ravia-pulse", css, StringComparison.Ordinal);
        Assert.Contains("@keyframes ravia-bounce", css, StringComparison.Ordinal);
        Assert.Contains("@keyframes ravia-ping", css, StringComparison.Ordinal);
    }
}
