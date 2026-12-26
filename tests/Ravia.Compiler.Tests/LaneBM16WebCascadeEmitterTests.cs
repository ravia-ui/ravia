using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Ravia.Compiler.WebCss;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave <c>9D</c> Slice <c>B9d</c> (<c>M16g.1</c> — Web Cascade) compiler verification covering
/// <c>B9d-MF1</c>, <c>B9d-MF2</c>, <c>B9d-MF3</c>, <c>B9d-MF4</c>, and <c>B9d-MF6</c>.
/// </summary>
public sealed class LaneBM16WebCascadeEmitterTests
{
    private const string M16WebStubCs = """
        namespace Ravia.Web
        {
            public interface IRaviaWebRenderable
            {
                void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId);
            }

            public static class RaviaWebCssRegistry
            {
                public static void RegisterProvider(string assemblyKey, System.Func<string> stylesheetProvider) { }
                public static void RegisterCustomColorSlot(byte slotIndex, string cssVarName) { }
                public static void RegisterStyleScopeName(global::Ravia.StyleScopeId scopeId, string name) { }
                public static void RegisterStyleVariantName(global::Ravia.StyleVariantId variantId, string name) { }
            }

            public static class RaviaWebAssetRegistry
            {
                public static void SetDefaultPackageId(string packageId) { }
                public static void RegisterPackage(string packageId, System.Reflection.Assembly assembly, params string[] logicalPaths) { }
            }

            public enum WebNodeKind : byte
            {
                Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5, TextInput = 6, TextArea = 7,
                ScrollView = 8, Popover = 9, Tooltip = 10, Image = 11, Icon = 12, Video = 13, MapView = 14,
                Canvas = 15, RichText = 16, GpuViewport = 17, NativeHost = 18, Anchor = 19,
            }

            [System.Flags]
            public enum WebEventMask : ushort { None = 0, Click = 1 }

            public sealed class WebNodeTree
            {
                public int NodeCount => 1;
            }

            public ref struct WebStyleScopeHandle
            {
                public void Dispose() { }
            }

            public ref struct WebDirectionScope
            {
                public void Dispose() { }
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
                public WebNodeTree Tree => new WebNodeTree();
                public global::Ravia.LayoutBox ViewportBox => default;
                public bool IsRtl => false;
                public ref readonly global::Ravia.SafeAreaInsets SafeAreaInsets => ref s_zeroSafeArea;
                public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                public bool HasActiveStyleContext => true;
                public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> nameUtf8, global::Ravia.StyleScopeId id) => default;
                public WebStyleScopeHandle PushStyleScope(string? name) => default;
                public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                public void SetNodeStyleMetadata(int nodeIndex, System.ReadOnlySpan<byte> targetUtf8, System.ReadOnlySpan<byte> variantUtf8 = default, bool unstyled = false) { }
                public void SetNodeStyleMetadata(int nodeIndex, System.ReadOnlySpan<byte> targetUtf8, string? variant, bool unstyled = false) { }
                public void SetNodeStyleMetadata(int nodeIndex, System.ReadOnlySpan<byte> targetUtf8, global::Ravia.StyleVariantId variantId, bool unstyled = false) { }
                public void SetNodeDirection(int nodeIndex, global::Ravia.TextDirection direction) { }
                public WebDirectionScope PushDirection(global::Ravia.TextDirection direction) => default;
                public void SetNodeEventMask(int nodeIndex, WebEventMask mask) { }
                public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                public void SetNextChildClassHint(string? cssClass) { }
                public int OpenElement(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, string? cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public void CloseElement() { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void TextSpan(uint compId, uint key, System.ReadOnlySpan<byte> text) { }
                public void TextInput(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? val, string? ph, bool multi, bool pwd, bool ro, ushort slot, global::Ravia.InteractionFlags flags, string? aria = null, string? testId = null) { }
                public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
            }
        }
        """;

    private const string ThemeCss = """
        @theme {
            --color-brand: #6366F1;
            --color-content: #18181B;
            --color-translucent: #FFFFFF20;
            --spacing-control: 8px;
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #818CF8;
            --color-content: #F4F4F5;
            --color-translucent: #00000040;
        }
        """;

    private const string DefaultStyleCss = """
        .surface {
            border-width: 1px;
            border-radius: 8px;
        }
        Button {
            padding: 8px 16px;
            text-color: var(--color-content);
        }
        Button.primary {
            background: var(--color-brand);
        }
        @scope editor {
            Button { padding: 6px 12px; }
        }
        """;

    private const string GlassStyleCss = """
        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }
        .surface { @apply glass; }
        Button {
            @apply glass px-4 py-2 rounded-xl hover:bg-brand/80 md:px-6;
            min-width: 96px;
            text-color: var(--color-content);
        }
        Button.primary { background: var(--color-brand); }
        @scope editor {
            Button { padding: 4px 8px; }
            Button.primary { border-width: 2px; }
            Ravia.Controls/Slider {
                @part thumb { background: var(--color-brand); width: 22px; }
            }
        }
        Acme/Button { @apply px-5 py-2 rounded-lg disabled:opacity-50 md:disabled:opacity-75; }
        Acme/Meter {
            width: 120px;
            @part fill { background: var(--color-brand); }
        }
        Ravia.Controls/Slider {
            @part track { height: 6px; }
            @part fill { background: var(--color-brand); }
            @part thumb { @apply rounded-full bg-brand; width: 18px; }
        }
        Box { @apply ps-4 pr-2; }
        """;

    private const string CompactStyleCss = """
        .surface {
            background: var(--color-surface);
            border-width: 0px;
        }
        Button {
            width: 120px;
            padding: 2px 8px;
            border-width: 0px;
        }
        Button.primary {
            background: var(--color-brand);
        }
        @scope editor {
            Button { padding: 2px 6px; }
        }
        """;

    private const string LibraryManifestCs = """
        using Ravia;
        namespace Acme.Controls
        {
            [RaviaStyleTarget("Acme/Button")]
            public sealed class Button : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Acme/Panel")]
            public sealed class Panel : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Acme/Meter")]
            [RaviaStylePart("fill")]
            public sealed class Meter : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
        }
        namespace Ravia.Controls
        {
            [RaviaStyleTarget("Ravia.Controls/Slider")]
            [RaviaStylePart("track")]
            [RaviaStylePart("fill")]
            [RaviaStylePart("thumb")]
            public sealed class Slider : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
        }
        """;

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class OptionsProvider(string rootNamespace, string projectDir, bool emitWeb) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.RaviaEmitWeb"] = emitWeb ? "true" : "false",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (GeneratorDriverRunResult Result, Compilation UpdatedCompilation) RunBothGenerators(
        (string Path, string Content)[] additionalFiles,
        bool emitWeb = true,
        bool includeM16WebStub = true,
        bool useMinimalLegacyStub = false,
        string? extraCSharp = null)
    {
        var trees = new List<SyntaxTree>();
        if (includeM16WebStub)
        {
            trees.Add(CSharpSyntaxTree.ParseText(useMinimalLegacyStub ? LaneBW6aWebCssEmitterTests.FullRaviaWebStubCs : M16WebStubCs));
        }

        if (!string.IsNullOrEmpty(extraCSharp))
        {
            trees.Add(CSharpSyntaxTree.ParseText(extraCSharp));
        }

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.AssemblyTargetedPatchBandAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.Bridge.IRaviaBridge).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        CSharpCompilation comp = CSharpCompilation.Create(
            "WebCascadeTestApp",
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        ImmutableArray<AdditionalText> addTexts = additionalFiles
            .Select(static f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content))
            .ToImmutableArray();

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator(), new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: addTexts,
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptionsProvider("WebCascadeTestApp", "/proj/", emitWeb));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        return (driver.GetRunResult(), updated);
    }

    private static string ExtractCssFromGeneratedTree(SyntaxTree tree)
    {
        string src = tree.ToString();
        const string marker = "public static string Stylesheet => \"";
        int start = src.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "Generated Stylesheet getter not found.");
        start += marker.Length;
        int end = src.IndexOf("\";", start, StringComparison.Ordinal);
        Assert.True(end > start, "Generated Stylesheet terminator not found.");
        string raw = src.Substring(start, end - start);
        return raw.Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);
    }

    // B9d-MF1: Unified state-outer/breakpoint-inner layer order, structural defaults in orig-default, & unconditional --ravia-bg-solid.
    [Fact]
    public void B9d_MF1_UnifiedStateOuterBreakpointInnerLayerOrderStructuralDefaultsAndBgSolid()
    {
        const string pageRavia = """
            <Col Class="p-2 md:p-4 hover:p-6 md:hover:p-8 focus:p-10 active:p-12">
                <Row Class="bg-accent bg-white/12 bg-accent-muted bg-translucent backdrop-glass">
                    <Button Class="px-3">Go</Button>
                </Row>
            </Col>
            """;

        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Page.ravia", pageRavia),
        ]);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree webCssTree = res.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal));
        string genSrc = webCssTree.ToString();
        string css = ExtractCssFromGeneratedTree(webCssTree);

        // 1. Unified locked state-outer/breakpoint-inner header.
        Assert.Equal(WebCssStylesheetEmitter.M16LayerOrderDeclaration, WebCssStylesheetEmitter.LayerOrderDeclaration);
        Assert.Contains(WebCssStylesheetEmitter.M16LayerOrderDeclaration, css, StringComparison.Ordinal);

        // 2. Structural primitive defaults live inside @layer ravia-orig-default.r0 (NOT ravia-r0).
        int origDefIdx = css.IndexOf("@layer ravia-orig-default {", StringComparison.Ordinal);
        int r0Idx = css.IndexOf("@layer ravia-r0 {", StringComparison.Ordinal);
        Assert.True(origDefIdx >= 0 && r0Idx > origDefIdx);
        string origDefBlock = css.Substring(origDefIdx, r0Idx - origDefIdx);
        Assert.Contains(".ravia-row { display: flex; flex-direction: row; }", origDefBlock, StringComparison.Ordinal);
        Assert.Contains(".ravia-col { display: flex; flex-direction: column; }", origDefBlock, StringComparison.Ordinal);
        Assert.Contains(".ravia-btn { display: inline-flex; align-items: center; justify-content: center; }", origDefBlock, StringComparison.Ordinal);

        // 3. State-outer, breakpoint-inner nested sub-layers for hover, focus, active.
        int hoverIdx = css.IndexOf("@layer ravia-hover {", StringComparison.Ordinal);
        int focusIdx = css.IndexOf("@layer ravia-focus {", StringComparison.Ordinal);
        int activeIdx = css.IndexOf("@layer ravia-active {", StringComparison.Ordinal);
        Assert.True(hoverIdx > r0Idx && focusIdx > hoverIdx && activeIdx > focusIdx);
        string hoverBlock = css.Substring(hoverIdx, focusIdx - hoverIdx);
        Assert.Contains("@layer none, sm, md, lg, xl;", hoverBlock, StringComparison.Ordinal);
        int hoverNoneIdx = hoverBlock.IndexOf("@layer none {", StringComparison.Ordinal);
        int hoverMdIdx = hoverBlock.IndexOf("@layer md {", StringComparison.Ordinal);
        Assert.True(hoverNoneIdx >= 0 && hoverMdIdx > hoverNoneIdx);
        Assert.Contains(".hover\\:p-6:hover", hoverBlock.Substring(hoverNoneIdx, hoverMdIdx - hoverNoneIdx), StringComparison.Ordinal);
        Assert.Contains(".md\\:hover\\:p-8:hover", hoverBlock.Substring(hoverMdIdx), StringComparison.Ordinal);

        // 4. Unconditional --ravia-bg-current & IsGuaranteedOpaqueColor-backed --ravia-bg-solid.
        Assert.Contains(".bg-accent { background-color: var(--ravia-accent); --ravia-bg-current: var(--ravia-accent); --ravia-bg-solid: var(--ravia-accent); }", css, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-current: #ffffff1f; --ravia-bg-solid: initial;", css, StringComparison.Ordinal);
        Assert.Contains(".bg-accent-muted { background-color: var(--ravia-accent-muted); --ravia-bg-current: var(--ravia-accent-muted); --ravia-bg-solid: initial; }", css, StringComparison.Ordinal);
        Assert.Contains(".bg-translucent { background-color: var(--ravia-custom-translucent); --ravia-bg-current: var(--ravia-custom-translucent); --ravia-bg-solid: initial; }", css, StringComparison.Ordinal);

        // 5. Custom @theme color slot registration emitted when API is present.
        Assert.Contains("RaviaWebCssRegistry.RegisterCustomColorSlot(", genSrc, StringComparison.Ordinal);
        Assert.Contains("\"--ravia-custom-brand\"", genSrc, StringComparison.Ordinal);

        // 6. Minimal stub without RegisterCustomColorSlot skips registration cleanly and compiles with 0 errors.
        (GeneratorDriverRunResult stubRes, Compilation stubUpdated) = RunBothGenerators(
            [("/proj/ravia.theme.css", ThemeCss), ("/proj/Page.ravia", pageRavia)],
            useMinimalLegacyStub: true);
        Assert.Empty(stubRes.Diagnostics);
        Assert.Empty(stubUpdated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string stubSrc = stubRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("RegisterCustomColorSlot", stubSrc, StringComparison.Ordinal);
    }

    // B9d-MF2: All registered design systems + library targets + @part + @scope + .variant + strict public .class + RTL + T3/zero-style guardrails.
    [Fact]
    public void B9d_MF2_DesignSystemCssAllSystemsTargetsPartsScopesVariantsPublicClassesAndGuardrails()
    {
        const string viewRavia = """
            @using Acme.Controls
            <Col>
                <StyleScope Name="editor">
                    <Button Variant="primary" Class="px-5" TestId="apply">Apply</Button>
                </StyleScope>
                <Panel Class="surface" />
                <TextInput Unstyled="true" TestId="raw-input" />
            </Col>
            """;

        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
            [
                ("/proj/ravia.theme.css", ThemeCss),
                ("/proj/Styles/Default.ravia.css", DefaultStyleCss),
                ("/proj/Styles/Glass.ravia.css", GlassStyleCss),
                ("/proj/Styles/Compact.ravia.css", CompactStyleCss),
                ("/proj/View.ravia", viewRavia),
            ],
            extraCSharp: LibraryManifestCs);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree dsTree = res.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));
        string dsGenSrc = dsTree.ToString();
        string dsCss = ExtractCssFromGeneratedTree(dsTree);

        // 1. Unified header & all 3 design systems reachable (never pruned).
        Assert.Contains(WebCssStylesheetEmitter.M16LayerOrderDeclaration, dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-system=\"default\"]", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-system=\"glass\"]", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-system=\"compact\"]", dsCss, StringComparison.Ordinal);

        // 2. Non-color @theme custom properties emitted.
        Assert.Contains("--ravia-spacing-control: 8px;", dsCss, StringComparison.Ordinal);
        Assert.Contains("--ravia-radius-control: 8px;", dsCss, StringComparison.Ordinal);
        Assert.Contains("--ravia-font-size-body: 14px;", dsCss, StringComparison.Ordinal);

        // 3. Strict public class encapsulation: .surface emitted, private helper .glass NEVER emitted as standalone class rule.
        Assert.Contains("[data-ravia-system=\"glass\"] .surface", dsCss, StringComparison.Ordinal);
        Assert.DoesNotContain("[data-ravia-system=\"glass\"] .glass", dsCss, StringComparison.Ordinal);

        // 4. Library targets + opt-in @part selectors (never matching data-ravia-target on parts).
        Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-target=\"Acme/Button\"]:not([data-ravia-unstyled=\"1\"])", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Acme/Meter\"][data-ravia-part=\"fill\"]:not([data-ravia-unstyled=\"1\"])", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"thumb\"]:not([data-ravia-unstyled=\"1\"])", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"thumb\"][data-ravia-s0=\"editor\"]", dsCss, StringComparison.Ordinal);

        // 5. Depth-layered @scope (d0..d7) + variant (base + d0..d7) + @layer r0 leaf placement + nested @layer ravia-disabled.
        Assert.Contains("@layer d0, d1, d2, d3, d4, d5, d6, d7;", dsCss, StringComparison.Ordinal);
        Assert.Contains("@layer base, d0, d1, d2, d3, d4, d5, d6, d7;", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-s7=\"editor\"]", dsCss, StringComparison.Ordinal);
        Assert.Contains("@layer r0, r1, r2, r3;", dsCss, StringComparison.Ordinal);
        int dsDisabledIdx = dsCss.IndexOf("@layer ravia-disabled {", StringComparison.Ordinal);
        Assert.True(dsDisabledIdx > 0, "Expected nested @layer ravia-disabled block for disabled: rules.");
        string dsDisabledBlock = dsCss.Substring(dsDisabledIdx);
        Assert.Contains("@layer none, sm, md, lg, xl;", dsDisabledBlock, StringComparison.Ordinal);
        Assert.Contains(":disabled", dsDisabledBlock, StringComparison.Ordinal);
        Assert.Contains("[aria-disabled=\"true\"]", dsDisabledBlock, StringComparison.Ordinal);

        // 6. RTL mixed physical+logical axis (`Box { @apply ps-4 pr-2; }`) emits :where(:dir(ltr)) and :where(:dir(rtl)) with zero specificity inflation.
        Assert.Contains(":where(:dir(ltr))", dsCss, StringComparison.Ordinal);
        Assert.Contains(":where(:dir(rtl))", dsCss, StringComparison.Ordinal);

        // 7. Reduced-transparency fallback inside @layer ravia-a11y (zero !important) + opaque Button.primary preserves --ravia-bg-solid.
        Assert.Contains("@layer ravia-a11y {", dsCss, StringComparison.Ordinal);
        Assert.DoesNotContain("!important", dsCss, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-solid: var(--ravia-custom-brand);", dsCss, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-solid: initial;", dsCss, StringComparison.Ordinal);

        // 8. Scope & variant name bootstrap registration.
        Assert.Contains("RaviaWebCssRegistry.RegisterStyleScopeName(", dsGenSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaWebCssRegistry.RegisterStyleVariantName(", dsGenSrc, StringComparison.Ordinal);

        // 9. Razor Web emission: zero-node StyleScope handle, Option A metadata hook, Case 2 Web Panel Class="surface" resolution.
        string viewCs = res.GeneratedTrees.Single(static t => t.FilePath.Contains("View.ravia", StringComparison.Ordinal)).ToString();
        Assert.Contains("using global::Ravia.Web.WebStyleScopeHandle", viewCs, StringComparison.Ordinal);
        Assert.Contains("b.SetNodeStyleMetadata(", viewCs, StringComparison.Ordinal);
        Assert.Contains("if (b.HasActiveStyleContext) b.SetNodeStyleMetadata(", viewCs, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.ComponentStyleContext(b.ActiveStyleProvider", viewCs, StringComparison.Ordinal);

        // 10. Implicit Default synthesized when Default.ravia.css is absent.
        (GeneratorDriverRunResult implicitRes, _) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Glass.ravia.css", GlassStyleCss),
        ],
        extraCSharp: LibraryManifestCs);
        string implicitCss = ExtractCssFromGeneratedTree(
            implicitRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        Assert.Contains("[data-ravia-system=\"default\"]", implicitCss, StringComparison.Ordinal);

        // 11. T3 error gating: invalid stylesheet MUST NOT emit RaviaWebDesignSystemCss.g.cs.
        (GeneratorDriverRunResult errRes, _) = RunBothGenerators(
        [
            ("/proj/Styles/Broken.ravia.css", "Button { unknown-prop: 10px; }"),
        ]);
        Assert.NotEmpty(errRes.Diagnostics);
        Assert.DoesNotContain(errRes.GeneratedTrees, static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));

        // 12. Desktop-only & zero-stylesheet fast path MUST emit zero RaviaWebDesignSystemCss.g.cs.
        (GeneratorDriverRunResult desktopRes, _) = RunBothGenerators(
            [("/proj/Styles/Glass.ravia.css", GlassStyleCss)],
            emitWeb: false,
            includeM16WebStub: false,
            extraCSharp: LibraryManifestCs);
        Assert.DoesNotContain(desktopRes.GeneratedTrees, static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));

        (GeneratorDriverRunResult noStyleRes, _) = RunBothGenerators([("/proj/Page.ravia", "<Box><Text>Hi</Text></Box>")]);
        Assert.DoesNotContain(noStyleRes.GeneratedTrees, static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));
    }

    // Round 1 Regressions:
    // 1. EmitWebTooltip under HasM16StyleApi && !HasDomParityApi compiles with 0 errors (no undeclared tipNodeVar).
    // 2. Pure-M16 @layer ravia-reset emitted inside WebCssDesignSystemEmitter.
    // 3. DisplayNone un-hide (`hidden md:flex` -> `display: flex;`), backdrop-blur RT degradation, and all 6 *ResetPrior clears.
    [Fact]
    public void B9d_Round1Regressions_TooltipPartialStub_PureM16Reset_DisplayFlex_BackdropBlurRt_AndResetPriorClears()
    {
        // 1. Partial stub with HasM16StyleApi == true and HasDomParityApi == false (no OpenOverlay 12-arg overload).
        string noDomParityM16Stub = M16WebStubCs.Replace(
            "public void CloseElement() { }",
            """
            public void CloseElement() { }
            public void OpenOverlay(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.OverlayPlacement placement, short offset, bool isOpen, bool isTooltip, ushort eventSlotId = 0) { }
            public void CloseOverlay() { }
            """,
            StringComparison.Ordinal);

        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(noDomParityM16Stub) };
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.AssemblyTargetedPatchBandAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.Bridge.IRaviaBridge).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime)) refs.Add(MetadataReference.CreateFromFile(sysRuntime));

        CSharpCompilation stubComp = CSharpCompilation.Create("PartialTooltipStubApp", trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver stubDriver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("/proj/TipPage.ravia", "<Box><Tooltip><Text>Help</Text></Tooltip></Box>")],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptionsProvider("PartialTooltipStubApp", "/proj/", emitWeb: true));
        stubDriver.RunGeneratorsAndUpdateCompilation(stubComp, out Compilation updatedStub, out _);
        Assert.Empty(updatedStub.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        // 2 & 3. Pure-M16 reset, hidden + DisplayNone=false un-hide, backdrop-blur RT fallback, and all 6 *ResetPrior clears.
        const string fxStyles = """
            Box {
                @apply hidden backdrop-blur-md shadow-md shadow-accent ring-2 ring-danger shadow-inner-md shadow-inner-accent animate-shimmer shimmer-accent ring-glow ring-glow-danger;
            }
            @scope reset {
                Box {
                    @apply backdrop-blur-none backdrop-blur-sm shadow-none shadow-sm ring-0 ring-1 shadow-inner-none shadow-inner-sm animate-shimmer-none animate-shimmer ring-glow-none ring-glow;
                }
            }
            """;

        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", fxStyles),
        ]);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree dsTree = res.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));
        string dsCss = ExtractCssFromGeneratedTree(dsTree);

        // Pure-M16 self-contained @layer ravia-reset composition variable block.
        Assert.Contains("@layer ravia-reset {", dsCss, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-shimmer: linear-gradient(transparent, transparent);", dsCss, StringComparison.Ordinal);
        Assert.Contains("border-color: var(--ravia-border-subtle);", dsCss, StringComparison.Ordinal);

        // hidden emits display: none; and explicit DisplayNone=false patch emits display: flex; (un-hide).
        Assert.Contains("display: none;", dsCss, StringComparison.Ordinal);
        var unhidePatch = new ResolvedStylePatch { StyleOverrideMaskBits = 1UL << 50, DisplayNone = false };
        var unhideRule = new ResolvedStyleRule(
            ParsedStyleRuleKind.Target,
            "Box",
            LibraryAlias: null,
            LocalTargetName: "Box",
            PartName: null,
            ScopeName: null,
            VariantName: null,
            IdentityHash: Ravia.Compiler.Styling.StyleIdentityHash.ForPrimitiveTarget("Box"),
            PartHash: 0UL,
            ScopeHash: 0UL,
            VariantHash: 0UL,
            Buckets: Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleBucket>.FromList([new ResolvedStyleBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.Md, unhidePatch, RtlPeer: null)]),
            Span: default);
        var unhideSystem = new ResolvedStyleSystem(
            "Default",
            "default",
            Ravia.Compiler.Styling.StyleIdentityHash.ForDesignSystem("Default"),
            "Default.ravia.css",
            Ravia.Compiler.Parsing.EquatableArray<CustomThemeTokenEntry>.Empty,
            Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleRule>.Empty,
            Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleRule>.FromList([unhideRule]),
            Ravia.Compiler.Parsing.EquatableArray<string>.Empty);
        var unhideCatalog = new ResolvedStylesheetCatalog(
            Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleSystem>.FromList([unhideSystem]),
            HasImplicitDefault: false,
            Ravia.Compiler.Parsing.EquatableArray<StylesheetDiagnostic>.Empty);
        string unhideCss = WebCssDesignSystemEmitter.BuildStylesheet(unhideCatalog, CustomThemeModel.Empty);
        Assert.Contains("display: flex;", unhideCss, StringComparison.Ordinal);

        // M16 backdrop-blur-* emits --ravia-glass-fallback-bg & @layer ravia-a11y RT fallback.
        Assert.Contains("--ravia-glass-fallback-bg: var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)));", dsCss, StringComparison.Ordinal);
        Assert.Contains("@layer ravia-a11y {", dsCss, StringComparison.Ordinal);

        // Verify all 6 *ResetPrior clears in @scope reset (which re-sets shadow/ring/inner-shadow/shimmer/ring-glow/backdrop-blur without explicit colors).
        int scopeIdx = dsCss.IndexOf("@layer ravia-orig-scope {", StringComparison.Ordinal);
        Assert.True(scopeIdx >= 0);
        string scopeBlock = dsCss.Substring(scopeIdx);
        Assert.Contains("--ravia-shadow-color: var(--ravia-shadow);", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-ring-color: var(--ravia-focus-ring);", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-inner-shadow-color: var(--ravia-shadow);", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-shimmer-color: rgba(255, 255, 255, 0.27);", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-ring-glow-color: var(--ravia-focus-ring);", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-bd-sat: 1;", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-bd-contrast: 1;", scopeBlock, StringComparison.Ordinal);
        Assert.Contains("--ravia-glass-rim-val: 0 0 #0000;", scopeBlock, StringComparison.Ordinal);
    }

    // Round 2 Regressions:
    // 1. `@apply backdrop-blur-none backdrop-saturate-150;` emits `--ravia-bd-blur: 0px;` and `--ravia-bd-sat: 1.5;`.
    // 2. `@apply backdrop-glass-none backdrop-blur-sm;` emits `--ravia-bd-blur: 4px;`, `--ravia-glass-rim-val: 0 0 #0000;`,
    //    and `--ravia-glass-fallback-bg: var(--ravia-bg-solid, ...)` WITHOUT `--ravia-bd-blur: 0px;` or `backdrop-filter: none;`.
    // 3. `LiquidGlass` rule over `FlutedGlass` emits `--ravia-bg-fluted: linear-gradient(transparent, transparent);` and composed `background-image`.
    [Fact]
    public void B9d_Round2Regressions_BackdropBlurResetPrior_ClearBackdropGlassWithBlur_AndLiquidGlassFlutedReset()
    {
        const string backdropStyles = """
            Box { @apply backdrop-fluted-md; }
            @scope satOnly {
                Box { @apply backdrop-blur-none backdrop-saturate-150; }
            }
            @scope glassToBlur {
                Box { @apply backdrop-glass-none backdrop-blur-sm; }
            }
            @scope liquidOverFluted {
                Box { @apply backdrop-glass-md; }
            }
            """;

        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", backdropStyles),
        ]);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        SyntaxTree dsTree = res.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal));
        string dsCss = ExtractCssFromGeneratedTree(dsTree);

        // Helper to extract the rule body for a specific scope selector at d0.
        static string ExtractRuleBody(string css, string selectorNeedle)
        {
            int idx = css.IndexOf(selectorNeedle, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Selector '{selectorNeedle}' not found in generated CSS.");
            int open = css.IndexOf('{', idx);
            int close = css.IndexOf('}', open + 1);
            Assert.True(open > idx && close > open);
            return css.Substring(open + 1, close - open - 1);
        }

        // 1. `@apply backdrop-blur-none backdrop-saturate-150;`
        string satOnlyBody = ExtractRuleBody(dsCss, "[data-ravia-s0=\"satOnly\"]");
        Assert.Contains("--ravia-bd-blur: 0px;", satOnlyBody, StringComparison.Ordinal);
        Assert.Contains("--ravia-bd-sat: 1.5;", satOnlyBody, StringComparison.Ordinal);
        Assert.Contains("backdrop-filter: " + WebCssRuleEmitter.ComposedBackdropExpr, satOnlyBody, StringComparison.Ordinal);

        // 2. `@apply backdrop-glass-none backdrop-blur-sm;` (Ravia's backdrop-blur-sm preset is 8px)
        string glassToBlurBody = ExtractRuleBody(dsCss, "[data-ravia-s0=\"glassToBlur\"]");
        Assert.Contains("--ravia-bd-blur: 8px;", glassToBlurBody, StringComparison.Ordinal);
        Assert.Contains("--ravia-glass-rim-val: 0 0 #0000;", glassToBlurBody, StringComparison.Ordinal);
        Assert.Contains("--ravia-glass-fallback-bg: var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)));", glassToBlurBody, StringComparison.Ordinal);
        Assert.DoesNotContain("--ravia-bd-blur: 0px;", glassToBlurBody, StringComparison.Ordinal);
        Assert.DoesNotContain("backdrop-filter: none;", glassToBlurBody, StringComparison.Ordinal);
        Assert.Contains("backdrop-filter: " + WebCssRuleEmitter.ComposedBackdropExpr, glassToBlurBody, StringComparison.Ordinal);

        // 3. `LiquidGlass` in a stylesheet containing `FlutedGlass` resets `--ravia-bg-fluted` and composes `background-image`.
        string liquidBody = ExtractRuleBody(dsCss, "[data-ravia-s0=\"liquidOverFluted\"]");
        Assert.Contains("--ravia-bg-fluted: linear-gradient(transparent, transparent);", liquidBody, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", liquidBody, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_Tier1WebCodegenEmitsSetNodeDirectionForDirRtlTokens()
    {
        const string rtlRavia = """
            <Col Class="dir-rtl">
                <Box Class="@(_ltr ? "dir-ltr" : "dir-rtl")" />
                <Box Class="md:dir-rtl" />
            </Col>
            @code {
                private bool _ltr;
            }
            """;
        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", "Button { padding: 8px 16px; }\n"),
            ("/proj/RtlView.ravia", rtlRavia),
        ]);
        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string viewCs = res.GeneratedTrees
            .Single(static t => t.FilePath.EndsWith("RtlView.ravia.g.cs", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.Contains("b.SetNodeDirection(", viewCs, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.TextDirection.Rtl", viewCs, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.TextDirection.Ltr", viewCs, StringComparison.Ordinal);
    }

    [Fact]
    public void M4_CrossEmitterBackgroundLayeringComposesBothDirections()
    {
        static string ExtractRuleBody(string css, string selectorNeedle)
        {
            int idx = css.IndexOf(selectorNeedle, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Selector '{selectorNeedle}' not found in generated CSS.");
            int open = css.IndexOf('{', idx);
            int close = css.IndexOf('}', open + 1);
            Assert.True(open > idx && close > open);
            return css.Substring(open + 1, close - open - 1);
        }

        // Direction (a): Stylesheet ONLY defines animate-shimmer; Razor ONLY has local bg-gradient-to-r and bg-none.
        const string shimmerCss = ".skeleton { @apply animate-shimmer; }\n";
        const string shimmerRavia = """
            <Col>
                <Box Class="skeleton bg-gradient-to-r from-accent to-surface" />
                <Box Class="skeleton bg-none" />
            </Col>
            """;
        (GeneratorDriverRunResult resA, Compilation updatedA) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", shimmerCss),
            ("/proj/Styles/Glass.ravia.css", shimmerCss),
            ("/proj/ShimmerView.ravia", shimmerRavia),
        ]);
        Assert.Empty(resA.Diagnostics);
        Assert.Empty(updatedA.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string utilCssA = ExtractCssFromGeneratedTree(resA.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal)));
        string dsCssA = ExtractCssFromGeneratedTree(resA.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        Assert.Contains(".bg-gradient-to-r { --ravia-bg-grad: linear-gradient(90deg,", utilCssA, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", utilCssA, StringComparison.Ordinal);
        Assert.Contains(".bg-none { --ravia-bg-grad: linear-gradient(transparent, transparent); background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", utilCssA, StringComparison.Ordinal);
        Assert.Contains("--ravia-bg-shimmer: linear-gradient(110deg,", dsCssA, StringComparison.Ordinal);

        // Direction (b): Stylesheet ONLY defines hover:bg-none (zero shimmer/grain/fluted anywhere!); Razor ONLY has local bg-gradient-to-r.
        const string hoverClearCss = "Button { @apply hover:bg-none; }\n";
        const string hoverClearRavia = """
            <Button Class="bg-gradient-to-r from-accent to-surface">Go</Button>
            """;
        (GeneratorDriverRunResult resB, Compilation updatedB) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", hoverClearCss),
            ("/proj/Styles/Glass.ravia.css", hoverClearCss),
            ("/proj/HoverClearView.ravia", hoverClearRavia),
        ]);
        Assert.Empty(resB.Diagnostics);
        Assert.Empty(updatedB.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string utilCssB = ExtractCssFromGeneratedTree(resB.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal)));
        string dsCssB = ExtractCssFromGeneratedTree(resB.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        Assert.Contains(".bg-gradient-to-r { --ravia-bg-grad: linear-gradient(90deg,", utilCssB, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", utilCssB, StringComparison.Ordinal);
        string hoverRuleBody = ExtractRuleBody(dsCssB, "[data-ravia-system=\"glass\"] [data-ravia-target=\"ravia/Button\"]:not([data-ravia-unstyled=\"1\"]):hover");
        Assert.Contains("--ravia-bg-grad: linear-gradient(transparent, transparent);", hoverRuleBody, StringComparison.Ordinal);
        Assert.Contains("background-image: var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad);", hoverRuleBody, StringComparison.Ordinal);
    }

    [Fact]
    public void M5_DirAutoNeverEmitsHtmlDirAttributeOnWeb()
    {
        const string staticAutoRavia = """
            <Row Class="dir-auto">
                <Text>Hello</Text>
            </Row>
            """;
        (GeneratorDriverRunResult resStatic, Compilation compStatic) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", "Row { @apply p-2; }\n"),
            ("/proj/StaticAutoView.ravia", staticAutoRavia),
        ]);
        Assert.Empty(resStatic.Diagnostics);
        Assert.Empty(compStatic.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string staticCs = resStatic.GeneratedTrees
            .Single(static t => t.FilePath.EndsWith("StaticAutoView.ravia.g.cs", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.DoesNotContain("SetNodeDirection", staticCs, StringComparison.Ordinal);

        const string condAutoRavia = """
            <Box Class="@(IsRtl ? "dir-rtl" : "dir-auto")" />

            @code {
                public bool IsRtl { get; set; }
            }
            """;
        (GeneratorDriverRunResult resCond, Compilation compCond) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", "Box { @apply p-2; }\n"),
            ("/proj/CondAutoView.ravia", condAutoRavia),
        ]);
        Assert.Empty(resCond.Diagnostics);
        Assert.Empty(compCond.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string condCs = resCond.GeneratedTrees
            .Single(static t => t.FilePath.EndsWith("CondAutoView.ravia.g.cs", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.Contains("is global::Ravia.TextDirection.Ltr or global::Ravia.TextDirection.Rtl", condCs, StringComparison.Ordinal);
    }

    [Fact]
    public void L5_L6_L11_L12_WebCssAndParityLowFixesRegression()
    {
        const string css = """
            Button { @apply backdrop-blur-md; }
            Box { @apply dir-auto; }
            """;
        const string ravia = """
            <Col>
                <SelectionArea Class="dir-rtl"><Text>Sel</Text></SelectionArea>
                <Draggable Class="dir-rtl" Payload="1"><Box Class="backdrop-glass" /></Draggable>
                <DropTarget TPayload="int" Class="dir-rtl"><Box /></DropTarget>
            </Col>
            """;
        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", css),
            ("/proj/LowFixView.ravia", ravia),
        ]);
        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string dsCss = ExtractCssFromGeneratedTree(res.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        string utilCss = ExtractCssFromGeneratedTree(res.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal)));
        string viewCs = res.GeneratedTrees.Single(static t => t.FilePath.EndsWith("LowFixView.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();

        // L6: Both design-system and utility CSS a11y glass fallbacks include [data-ravia-invert-colors="1"].
        Assert.Contains("[data-ravia-invert-colors=\"1\"]", dsCss, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-invert-colors=\"1\"]", utilCss, StringComparison.Ordinal);

        // L11: SelectionArea, Draggable, and DropTarget emit b.SetNodeDirection(..., TextDirection.Rtl).
        int dirCalls = viewCs.Split("b.SetNodeDirection(", StringSplitOptions.None).Length - 1;
        Assert.True(dirCalls >= 3, $"Expected >= 3 SetNodeDirection calls for SelectionArea/Draggable/DropTarget, got {dirCalls}.");

        // L12: Stylesheet `@apply dir-auto` emits `unicode-bidi: plaintext; text-align: start;` (never `direction: ltr;`).
        Assert.Contains("unicode-bidi: plaintext; text-align: start;", dsCss, StringComparison.Ordinal);
        Assert.DoesNotContain("direction: ltr;", dsCss, StringComparison.Ordinal);

        // L5: DisplayNone=false emits target-specific display (`inline-flex` for Button, `inline` for Text, `flex` for Box).
        var unhidePatch = new ResolvedStylePatch { StyleOverrideMaskBits = 1UL << 50, DisplayNone = false };
        var unhideBuckets = new Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleBucket>([new ResolvedStyleBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, unhidePatch, RtlPeer: null)]);
        var l5Rules = new Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleRule>([
            new ResolvedStyleRule(ParsedStyleRuleKind.Target, "Button", null, "Button", null, null, null, 1UL, 0UL, 0UL, 0UL, unhideBuckets, default),
            new ResolvedStyleRule(ParsedStyleRuleKind.Target, "Text", null, "Text", null, null, null, 2UL, 0UL, 0UL, 0UL, unhideBuckets, default),
            new ResolvedStyleRule(ParsedStyleRuleKind.Target, "Box", null, "Box", null, null, null, 3UL, 0UL, 0UL, 0UL, unhideBuckets, default),
        ]);
        var l5Sys = new ResolvedStyleSystem(
            "Default",
            "default",
            1UL,
            "/proj/Styles/Default.ravia.css",
            Ravia.Compiler.Parsing.EquatableArray<CustomThemeTokenEntry>.Empty,
            Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleRule>.Empty,
            l5Rules);
        var l5Catalog = new ResolvedStylesheetCatalog(
            new Ravia.Compiler.Parsing.EquatableArray<ResolvedStyleSystem>([l5Sys]),
            HasImplicitDefault: false,
            Ravia.Compiler.Parsing.EquatableArray<StylesheetDiagnostic>.Empty);
        string l5Css = WebCssDesignSystemEmitter.BuildStylesheet(l5Catalog, CustomThemeModel.Empty);
        Assert.Contains("[data-ravia-target=\"ravia/Button\"]:not([data-ravia-unstyled=\"1\"]) { display: inline-flex; }", l5Css, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-target=\"ravia/Text\"]:not([data-ravia-unstyled=\"1\"]) { display: inline; }", l5Css, StringComparison.Ordinal);
        Assert.Contains("[data-ravia-target=\"ravia/Box\"]:not([data-ravia-unstyled=\"1\"]) { display: flex; }", l5Css, StringComparison.Ordinal);
    }

    [Fact]
    public void M10_ComponentClassDirRtlAndResponsiveEmitPushDirectionOnNativeAndWeb()
    {
        const string css = ".chip { @apply ps-5; }\n";
        const string hostCs = """
            namespace WebCascadeTestApp
            {
                public sealed class RtlProbeChild : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleClassId PublicClass { get; set; }
                    public bool ObservedIsRtl { get; private set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b)
                    {
                        ObservedIsRtl = b.IsRtl;
                        global::Ravia.Style s = Style.Apply(global::Ravia.Style.Default);
                        _ = b.OpenBox(in s);
                        b.CloseBox();
                    }
                }

                public sealed class RtlProbeGeneric<TItem> : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public TItem? Value { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }
                    public bool ObservedIsRtl { get; private set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b)
                    {
                        ObservedIsRtl = b.IsRtl;
                        global::Ravia.Style s = Style.Apply(global::Ravia.Style.Default);
                        _ = b.OpenBox(in s);
                        b.CloseBox();
                    }
                }
            }
            """;
        const string viewRavia = """
            <Col>
                <RtlProbeChild Class="dir-rtl ps-4" />
                <RtlProbeChild Class="chip dir-rtl ps-4" />
                <RtlProbeChild Class="md:dir-rtl ps-4" />
                <RtlProbeChild Class="@(IsRtl ? "dir-rtl ps-4" : "dir-ltr ps-4")" />
                <RtlProbeGeneric TItem="int" Value="@(1)" Class="dir-rtl ps-4" />
            </Col>

            @code {
                public bool IsRtl { get; set; }
            }
            """;

        (GeneratorDriverRunResult res, Compilation updated) = RunBothGenerators(
        [
            ("/proj/ravia.theme.css", ThemeCss),
            ("/proj/Styles/Default.ravia.css", css),
            ("/proj/M10View.ravia", viewRavia),
        ],
        extraCSharp: hostCs);
        Assert.Empty(res.Diagnostics);
        Assert.Empty(updated.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string viewCs = res.GeneratedTrees
            .Single(static t => t.FilePath.EndsWith("M10View.ravia.g.cs", StringComparison.Ordinal))
            .GetText().ToString();

        int renderWebIdx = viewCs.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        Assert.True(renderWebIdx > 0);
        string nativeBody = viewCs.Substring(0, renderWebIdx);
        string webBody = viewCs.Substring(renderWebIdx);

        // Both Native Render and Web RenderWeb emit b.PushDirection(...) for all 5 component call sites!
        int nativePushCount = nativeBody.Split("b.PushDirection(", StringSplitOptions.None).Length - 1;
        int webPushCount = webBody.Split("b.PushDirection(", StringSplitOptions.None).Length - 1;
        Assert.True(nativePushCount >= 5, $"Expected >= 5 native b.PushDirection calls, got {nativePushCount}.");
        Assert.True(webPushCount >= 5, $"Expected >= 5 web b.PushDirection calls, got {webPushCount}.");

        // Responsive md:dir-rtl checks IsBreakpointActive before PushDirection on both Native and Web.
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Md)", nativeBody, StringComparison.Ordinal);
        Assert.Contains("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Md)", webBody, StringComparison.Ordinal);

        // Direction scope is emitted BEFORE StyleOverride evaluation so ps-4 resolves under RTL on both Native and Web.
        int nativeFirstPush = nativeBody.IndexOf("b.PushDirection(global::Ravia.TextDirection.Rtl)", StringComparison.Ordinal);
        int nativeFirstStyle = nativeBody.IndexOf("StyleOverride_N", StringComparison.Ordinal);
        Assert.True(nativeFirstPush > 0 && nativeFirstStyle > nativeFirstPush);

        int webFirstPush = webBody.IndexOf("b.PushDirection(global::Ravia.TextDirection.Rtl)", StringComparison.Ordinal);
        int webFirstStyle = webBody.IndexOf("StyleOverride_N", StringComparison.Ordinal);
        Assert.True(webFirstPush > 0 && webFirstStyle > webFirstPush);
    }
}
