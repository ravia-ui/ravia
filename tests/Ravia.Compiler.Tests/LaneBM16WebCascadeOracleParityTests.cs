using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Ravia.Compiler.WebCss;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Real compiler-emitted Web CSS vs managed <see cref="StyleResolver"/> + <see cref="FrameArena"/>
/// oracle parity verification (<c>T1</c>, <c>T6</c>, <c>F4</c>-ready) proving zero hand-authored CSS shortcuts
/// across both combined (<c>ravia-web.css + RaviaWebDesignSystemCss + RaviaWebGeneratedCss</c>) and
/// pure-M16 (<c>ravia-web.css + RaviaWebDesignSystemCss</c> without <c>RaviaWebGeneratedCss</c>) configurations.
/// </summary>
public sealed class LaneBM16WebCascadeOracleParityTests
{
    private const string OracleThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    private const string OracleDefaultCss = """
        .surface {
            border-width: 1px;
            border-radius: 8px;
        }
        Button {
            padding: 8px 16px;
            text-color: var(--color-content);
        }
        Button.primary { background: var(--color-brand); }
        Text { font-size: 14px; }
        @scope editor {
            Button { padding: 6px 12px; }
        }
        """;

    private const string OracleGlassCss = """
        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }
        .surface { @apply glass; }
        Button {
            @apply glass px-4 py-2 rounded-xl hover:bg-brand/80 focus:px-3 active:px-2;
            min-width: 96px;
            text-color: var(--color-content);
            justify-content: flex-start;
        }
        Button.primary { background: var(--color-brand); }
        Row { flex-direction: column; }
        Text { font-size: 13px; }
        Box { @apply pl-4 md:pl-6 hover:pl-5 md:hover:pl-7; }
        Acme/RtlBox { padding-left: 10px; }
        Acme/RtlLogicalBox { @apply ps-4; }
        @scope rtlScope {
            Acme/RtlBox { @apply ps-4 pr-2; }
        }
        @scope editor {
            Button { padding: 4px 8px; }
            Ravia.Controls/Slider {
                @part thumb { width: 22px; background: var(--color-brand); }
            }
        }
        Acme/Button { @apply px-5 py-2 rounded-lg disabled:opacity-50 md:disabled:opacity-75; }
        Ravia.Controls/Slider {
            @part track { height: 6px; }
            @part fill { background: var(--color-brand); }
            @part thumb { width: 18px; border-radius: 9999px; background: var(--color-brand); }
        }
        """;

    private const string OracleCompactCss = """
        .surface {
            background: var(--color-surface);
            border-width: 0px;
        }
        Button {
            width: 120px;
            padding: 2px 8px;
            border-width: 0px;
        }
        Button.primary { background: var(--color-brand); }
        Text { font-size: 12px; }
        @scope editor {
            Button { padding: 2px 6px; }
        }
        """;

    private const string OracleManifestCs = """
        using Ravia;
        namespace Acme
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

            [RaviaStyleTarget("Acme/RtlBox")]
            public sealed class RtlBox : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Acme/RtlLogicalBox")]
            public sealed class RtlLogicalBox : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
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

    private const string OracleViewRavia = """
        @using Acme
        <Col Class="p-2 md:p-2 hover:p-2 md:hover:p-2 px-5 bg-surface bg-white/12 bg-accent-muted bg-danger ps-4 pe-2 pl-2">
            <Row>
                <StyleScope Name="editor">
                    <Button Variant="primary" Class="px-5">Apply</Button>
                </StyleScope>
                <Button Class="bg-surface">Cancel</Button>
                <Text>Body</Text>
                <Box Class="surface bg-danger" />
                <Panel Class="surface" />
                <Acme.Button Class="surface px-5" />
            </Row>
        </Col>
        """;

    private sealed class MemText(string path, string text) : AdditionalText
    {
        private readonly SourceText _st = SourceText.From(text);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken ct = default) => _st;
    }

    private sealed class DictOpts(Dictionary<string, string> map) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => map.TryGetValue(key, out value!);
    }

    private sealed class OptsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOpts(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "OracleWebApp",
            ["build_property.ProjectDir"] = "/oracle/",
            ["build_property.RaviaEmitWeb"] = "true",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private sealed class CollectibleAlc : AssemblyLoadContext
    {
        public CollectibleAlc() : base(isCollectible: true) { }
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    private static string LoadRealRaviaWebCss()
    {
        string path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "Ravia.Web", "wwwroot", "ravia-web.css"));
        Assert.True(File.Exists(path), $"Expected ravia-web.css at '{path}'.");
        return File.ReadAllText(path);
    }

    private static string ExtractGeneratedCss(SyntaxTree tree)
    {
        string src = tree.ToString();
        const string marker = "public static string Stylesheet => \"";
        int start = src.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0);
        start += marker.Length;
        int end = src.IndexOf("\";", start, StringComparison.Ordinal);
        return src.Substring(start, end - start)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);
    }

    [Fact]
    public void B9d_RealCompilerEmittedCss_MatchesManagedStyleResolverOracle_AcrossSystemsStatesRtlAndPureM16()
    {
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

        const string minimalWebStub = """
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string k, System.Func<string> p) { }
                    public static void RegisterCustomColorSlot(byte s, string v) { }
                    public static void RegisterStyleScopeName(global::Ravia.StyleScopeId id, string n) { }
                    public static void RegisterStyleVariantName(global::Ravia.StyleVariantId id, string n) { }
                }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5 }
                [System.Flags] public enum WebEventMask : ushort { None = 0, Click = 1 }
                public sealed class WebNodeTree { public int NodeCount => 1; }
                public ref struct WebStyleScopeHandle { public void Dispose() { } }
                public ref struct WebDirectionScope { public void Dispose() { } }
                public ref struct WebTreeBuilder
                {
                    public WebNodeTree Tree => new();
                    public bool HasActiveStyleContext => true;
                    public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                    public bool IsRtl => false;
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                    public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> n, global::Ravia.StyleScopeId id) => default;
                    public WebStyleScopeHandle PushStyleScope(string? n) => default;
                    public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                    public void SetNodeStyleMetadata(int i, System.ReadOnlySpan<byte> t, System.ReadOnlySpan<byte> v = default, bool u = false) { }
                    public void SetNodeDirection(int i, global::Ravia.TextDirection d) { }
                    public WebDirectionScope PushDirection(global::Ravia.TextDirection d) => default;
                    public void SetNodeEventMask(int i, WebEventMask m) { }
                    public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                    public void SetNextChildClassHint(string? cssClass) { }
                    public int OpenElement(WebNodeKind k, uint c, uint sk, System.ReadOnlySpan<byte> cls, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint c, uint sk, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> txt, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) { }
                    public void TextSpan(uint c, uint sk, System.ReadOnlySpan<byte> txt) { }
                    public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                }
            }
            """;

        CSharpCompilation comp = CSharpCompilation.Create(
            "OracleWebApp",
            [CSharpSyntaxTree.ParseText(OracleManifestCs), CSharpSyntaxTree.ParseText(minimalWebStub)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator(), new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new MemText("/oracle/ravia.theme.css", OracleThemeCss),
                new MemText("/oracle/Styles/Default.ravia.css", OracleDefaultCss),
                new MemText("/oracle/Styles/Glass.ravia.css", OracleGlassCss),
                new MemText("/oracle/Styles/Compact.ravia.css", OracleCompactCss),
                new MemText("/oracle/View.ravia", OracleViewRavia),
            ],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptsProvider());

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        GeneratorDriverRunResult runRes = driver.GetRunResult();
        Assert.Empty(runRes.Diagnostics);

        using var pe = new MemoryStream();
        var emit = updated.Emit(pe);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        pe.Position = 0;

        string raviaWebCss = LoadRealRaviaWebCss();
        string designCss = ExtractGeneratedCss(runRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        string utilityCss = ExtractGeneratedCss(runRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith("RaviaWebGeneratedCss.g.cs", StringComparison.Ordinal)));

        // Evaluate BOTH full (ravia-web.css + designCss + utilityCss) AND pure-M16 (ravia-web.css + designCss WITHOUT utilityCss)!
        MiniCssCascade fullEval = MiniCssCascade.Parse(raviaWebCss, designCss, utilityCss);
        MiniCssCascade pureM16Eval = MiniCssCascade.Parse(raviaWebCss, designCss);

        var alc = new CollectibleAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(pe);
            Type providersType = asm.GetType("OracleWebApp.RaviaStyleProviders")!;
            var allProviders = (IStyleProvider[])providersType.GetMethod("CreateAll")!.Invoke(null, [1u, false])!;
            var allRtlProviders = (IStyleProvider[])providersType.GetMethod("CreateAll")!.Invoke(null, [1u, true])!;
            IStyleProvider defProv = allProviders.Single(static p => p.Id == DesignSystemId.Default);
            IStyleProvider glassProv = allProviders.Single(static p => p.Id == DesignSystemId.FromName("Glass"));
            IStyleProvider glassRtlProv = allRtlProviders.Single(static p => p.Id == DesignSystemId.FromName("Glass"));
            IStyleProvider compactProv = allProviders.Single(static p => p.Id == DesignSystemId.FromName("Compact"));

            StyleTargetId btnTarget = StyleTargetId.ForPrimitive("Button");
            StyleTargetId textTarget = StyleTargetId.ForPrimitive("Text");
            StyleTargetId acmeBtnTarget = StyleTargetId.ForQualified("Acme/Button");
            StyleTargetId acmePanelTarget = StyleTargetId.ForQualified("Acme/Panel");
            StyleTargetId rtlBoxTarget = StyleTargetId.ForQualified("Acme/RtlBox");
            StyleTargetId rtlLogicalTarget = StyleTargetId.ForQualified("Acme/RtlLogicalBox");
            StyleTargetId sliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
            StyleScopeId editorScope = StyleScopeId.FromName("editor");
            StyleScopeId rtlScope = StyleScopeId.FromName("rtlScope");
            StyleVariantId primaryVar = StyleVariantId.FromName("primary");
            StyleClassId surfaceClass = StyleClassId.FromName("surface");
            StylePartId thumbPart = StylePartId.FromName("thumb");

            // 1. Compare Apply Button across Default/Glass/Compact x BOTH Light AND Dark against managed StyleResolver.TraceRoot + box bounds!
            StyleOverride localPx5 = new(Ravia.Style.Default with { Padding = new Edges(0f, 20f, 0f, 20f) }, StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight);
            foreach ((IStyleProvider prov, string sysName) in new[] { (defProv, "default"), (glassProv, "glass"), (compactProv, "compact") })
            {
                var ctx = new ComponentStyleContext(prov, btnTarget, primaryVar, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty.Push(editorScope));
                StyleResolutionTrace nativeTrace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, in localPx5);
                Ravia.Style nativeStyle = Ravia.FrameBuilder.ButtonDefaultStyle;
                nativeTrace.Resolved.ApplyTo(ref nativeStyle);

                foreach (bool isDark in new[] { false, true })
                {
                    var webComputed = fullEval.Evaluate(
                        "button",
                        ["ravia-btn", "px-5"],
                        new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button", ["data-ravia-variant"] = "primary", ["data-ravia-s0"] = "editor" },
                        designSystem: sysName,
                        isDark: isDark);

                    Assert.Equal(nativeStyle.Padding.Top, webComputed.GetPx("padding-top"));
                    Assert.Equal(nativeStyle.Padding.Right, webComputed.GetPx("padding-right"));
                    Assert.Equal(nativeStyle.Padding.Bottom, webComputed.GetPx("padding-bottom"));
                    Assert.Equal(nativeStyle.Padding.Left, webComputed.GetPx("padding-left"));
                    Assert.Equal(isDark ? "#60a5faff" : "#2563ebff", webComputed.Get("background-color"));
                    Assert.Equal(StyleOrigin.Variant, webComputed.GetOrigin("background-color"));

                    Assert.True(nativeTrace.TryGetOrigin("padding-top", out StylePropertyOriginRecord nativePadTop));
                    Assert.Equal(nativePadTop.Origin, webComputed.GetOrigin("padding-top"));

                    if (nativeStyle.Width.Unit == DimensionUnit.Pixels)
                    {
                        Assert.Equal(nativeStyle.Width.Value, webComputed.GetPx("width"));
                    }

                    if (nativeStyle.MinWidth.Unit == DimensionUnit.Pixels)
                    {
                        Assert.Equal(nativeStyle.MinWidth.Value, webComputed.GetPx("min-width"));
                    }

                    if (sysName == "glass")
                    {
                        Assert.Equal(nativeStyle.BorderRadius.TopLeft, webComputed.GetPx("border-top-left-radius"));
                        Assert.Equal(nativeStyle.BorderRadius.TopRight, webComputed.GetPx("border-top-right-radius"));
                        Assert.Equal(nativeStyle.BorderRadius.BottomLeft, webComputed.GetPx("border-bottom-left-radius"));
                        Assert.Equal(nativeStyle.BorderRadius.BottomRight, webComputed.GetPx("border-bottom-right-radius"));
                        Assert.Equal(14f, webComputed.GetPx("border-top-left-radius"));
                        Assert.Contains("blur(14px)", webComputed.Get("backdrop-filter"), StringComparison.Ordinal);
                        Assert.Contains("inset ", webComputed.Get("box-shadow"), StringComparison.Ordinal);
                        Assert.Equal(GpuFxKind.LiquidGlass, nativeTrace.Resolved.FxPatch.BackdropFxKind);
                        Assert.NotEqual(NodeFxPatchMask.None, nativeTrace.Resolved.FxPatch.Mask & NodeFxPatchMask.InnerShadow);
                    }

                    // Compare computed box bounds directly against managed nativeStyle!
                    (float nativeW, float nativeH) = ComputeNativeBoxBounds(in nativeStyle, intrinsicW: 40f, intrinsicH: 16f);
                    (float webW, float webH) = webComputed.ComputeBoxBounds(intrinsicW: 40f, intrinsicH: 16f);
                    Assert.Equal(nativeW, webW);
                    Assert.Equal(nativeH, webH);
                }

                // Compare Text { font-size } across Default (14px), Glass (13px), Compact (12px) vs nested <Button> text!
                var textCtx = new ComponentStyleContext(prov, textTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
                StyleResolutionTrace nativeTextTrace = StyleResolver.TraceRoot(in textCtx, StyleOverride.None, StyleOverride.None);
                Ravia.Style nativeTextStyle = Ravia.Style.Default;
                nativeTextTrace.Resolved.ApplyTo(ref nativeTextStyle);
                var webText = pureM16Eval.Evaluate("span", [], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Text" }, designSystem: sysName);
                Assert.Equal(nativeTextStyle.FontSize, webText.GetPx("font-size"));
                var webBtnNoTextRule = pureM16Eval.Evaluate("button", ["ravia-btn"], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" }, designSystem: sysName);
                Assert.Equal(0f, webBtnNoTextRule.GetPx("font-size"));
            }

            // 1b. Compare ALL active states (:hover, :focus, :active, :disabled) against StyleResolver.TraceRoot!
            var baseBtnAttrs = new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" };
            // :hover (Light & Dark color-mix bg-brand/80)
            var hoverNativeCtx = new ComponentStyleContext(glassProv, btnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleResolutionTrace hoverNative = StyleResolver.TraceRoot(in hoverNativeCtx, StyleOverride.None, StyleOverride.None);
            Assert.True(hoverNative.TryGetOrigin("background", out StylePropertyOriginRecord hoverBgOrigin));
            var hoverWebLight = fullEval.Evaluate("button", ["ravia-btn"], baseBtnAttrs, designSystem: "glass", isDark: false, isHovered: true);
            var hoverWebDark = fullEval.Evaluate("button", ["ravia-btn"], baseBtnAttrs, designSystem: "glass", isDark: true, isHovered: true);
            Assert.Contains("#2563ebff", hoverWebLight.Get("background-color"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("#60a5faff", hoverWebDark.Get("background-color"), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(hoverBgOrigin.Origin, hoverWebDark.GetOrigin("background-color"));

            // :focus (focus:px-3 -> 12px) & :active (active:px-2 -> 8px)
            var focusNativeCtx = new ComponentStyleContext(glassProv, btnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.Focus, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Ravia.Style focusNativeStyle = Ravia.FrameBuilder.ButtonDefaultStyle;
            StyleResolver.TraceRoot(in focusNativeCtx, StyleOverride.None, StyleOverride.None).Resolved.ApplyTo(ref focusNativeStyle);
            var focusWeb = pureM16Eval.Evaluate("button", ["ravia-btn"], baseBtnAttrs, designSystem: "glass", isFocused: true);
            Assert.Equal(focusNativeStyle.Padding.Left, focusWeb.GetPx("padding-left"));
            Assert.Equal(12f, focusWeb.GetPx("padding-left"));

            var activeNativeCtx = new ComponentStyleContext(glassProv, btnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.Active, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Ravia.Style activeNativeStyle = Ravia.FrameBuilder.ButtonDefaultStyle;
            StyleResolver.TraceRoot(in activeNativeCtx, StyleOverride.None, StyleOverride.None).Resolved.ApplyTo(ref activeNativeStyle);
            var activeWeb = pureM16Eval.Evaluate("button", ["ravia-btn"], baseBtnAttrs, designSystem: "glass", isActive: true);
            Assert.Equal(activeNativeStyle.Padding.Left, activeWeb.GetPx("padding-left"));
            Assert.Equal(8f, activeWeb.GetPx("padding-left"));

            // :disabled (Acme/Button disabled:opacity-50 at None, md:disabled:opacity-75 at Md)
            var acmeBtnAttrs = new Dictionary<string, string> { ["data-ravia-target"] = "Acme/Button" };
            foreach ((StyleBreakpointBucket bp, float vw, float expectedOpacity) in new[] { (StyleBreakpointBucket.None, 500f, 0.5f), (StyleBreakpointBucket.Md, 1024f, 0.75f) })
            {
                var disNativeCtx = new ComponentStyleContext(glassProv, acmeBtnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.Disabled, bp, StyleScopeChain.Empty);
                StyleResolutionTrace disNativeTrace = StyleResolver.TraceRoot(in disNativeCtx, StyleOverride.None, StyleOverride.None);
                var disWeb = pureM16Eval.Evaluate("button", [], acmeBtnAttrs, designSystem: "glass", viewportWidth: vw, isDisabled: true);
                Assert.Equal(expectedOpacity, disNativeTrace.Resolved.VisualEffect.Opacity);
                Assert.Equal(expectedOpacity, float.Parse(disWeb.Get("opacity"), CultureInfo.InvariantCulture));
            }

            // 1c. Verify compiler-emitted Case 2 (`<Panel Class="surface" />` and `<Acme.Button Class="surface px-5" />`)
            //     generates real ComponentStyleContext + public class resolution matching Web CSS `.surface` / `.surface.px-5`!
            string viewCs = runRes.GeneratedTrees.Single(static t => t.FilePath.Contains("View.ravia", StringComparison.Ordinal)).ToString();
            Assert.Contains($"new global::Ravia.StyleClassId(0x{surfaceClass.Value:X16}UL)", viewCs, StringComparison.Ordinal);
            Assert.Contains("new global::Ravia.ComponentStyleContext(b.ActiveStyleProvider", viewCs, StringComparison.Ordinal);

            var panelNativeCtx = new ComponentStyleContext(glassProv, acmePanelTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleResolutionTrace panelTrace = StyleResolver.TraceRoot(in panelNativeCtx, StyleOverride.None, StyleOverride.None, surfaceClass);
            Ravia.Style panelNativeStyle = Ravia.Style.Default;
            panelTrace.Resolved.ApplyTo(ref panelNativeStyle);
            var panelWeb = fullEval.Evaluate("div", ["surface"], new Dictionary<string, string> { ["data-ravia-target"] = "Acme/Panel" }, designSystem: "glass");
            Assert.Equal(panelNativeStyle.BorderWidth, panelWeb.GetPx("border-left-width"));
            Assert.Equal(1f, panelWeb.GetPx("border-left-width"));
            Assert.Equal(StyleOrigin.PublicClass, panelWeb.GetOrigin("border-left-width"));
            Assert.Contains("blur(14px)", panelWeb.Get("backdrop-filter"), StringComparison.Ordinal);
            Assert.Equal(GpuFxKind.LiquidGlass, panelTrace.Resolved.FxPatch.BackdropFxKind);

            var acmeSurfacePx5Ctx = new ComponentStyleContext(glassProv, acmeBtnTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleResolutionTrace acmeSurfacePx5Trace = StyleResolver.TraceRoot(in acmeSurfacePx5Ctx, StyleOverride.None, in localPx5, surfaceClass);
            Ravia.Style acmeSurfacePx5Style = Ravia.Style.Default;
            acmeSurfacePx5Trace.Resolved.ApplyTo(ref acmeSurfacePx5Style);
            var acmeSurfacePx5Web = fullEval.Evaluate("button", ["surface", "px-5"], acmeBtnAttrs, designSystem: "glass");
            Assert.Equal(acmeSurfacePx5Style.Padding.Left, acmeSurfacePx5Web.GetPx("padding-left"));
            Assert.Equal(20f, acmeSurfacePx5Web.GetPx("padding-left"));
            Assert.Equal(StyleOrigin.LocalClass, acmeSurfacePx5Web.GetOrigin("padding-left"));
            Assert.Equal(StyleOrigin.PublicClass, acmeSurfacePx5Web.GetOrigin("border-left-width"));

            // 2. Pure-M16 self-containment: WITHOUT RaviaWebGeneratedCss, Glass Button still resolves valid box-shadow,
            //    backdrop-filter, border-color (--ravia-border-subtle reset), and Reduced-Transparency opaque fallback!
            var pureGlassBtn = pureM16Eval.Evaluate(
                "button",
                ["ravia-btn"],
                new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" },
                designSystem: "glass",
                isDark: true);
            Assert.Equal("flex-start", pureGlassBtn.Get("justify-content")); // Fix #2: beats .ravia-btn default!
            Assert.DoesNotContain("var(--ravia-ring-val", pureGlassBtn.Get("box-shadow"), StringComparison.Ordinal);
            Assert.Contains("blur(14px)", pureGlassBtn.Get("backdrop-filter"), StringComparison.Ordinal);

            var pureGlassRt = pureM16Eval.Evaluate(
                "button",
                ["ravia-btn"],
                new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" },
                designSystem: "glass",
                isDark: true,
                reducedTransparency: true);
            Assert.Equal("none", pureGlassRt.Get("backdrop-filter"));
            Assert.Equal("#181c26", pureGlassRt.Get("background-color")); // var(--ravia-surface) opaque fallback!

            // 3. RTL uncontaminated mixed physical+logical (`Acme/RtlBox { padding-left: 10px; }` + `@scope rtlScope { Acme/RtlBox { @apply ps-4 pr-2; } }`)
            //    compared directly against Native StyleResolver.TraceRoot!
            var rtlNativeCtx = new ComponentStyleContext(glassProv, rtlBoxTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty.Push(rtlScope));
            StyleResolutionTrace nativeLtr = StyleResolver.TraceRoot(in rtlNativeCtx, StyleOverride.None, StyleOverride.None);
            Ravia.Style nativeLtrStyle = Ravia.Style.Default;
            nativeLtr.Resolved.ApplyTo(ref nativeLtrStyle);

            var webLtrBoxAttrs = new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlBox", ["data-ravia-s0"] = "rtlScope" };
            var webRtlBoxAttrs = new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlBox", ["data-ravia-s0"] = "rtlScope", ["dir"] = "rtl" };
            var webLtr = fullEval.Evaluate("div", [], webLtrBoxAttrs, designSystem: "glass");
            var webRtl = fullEval.Evaluate("div", [], webRtlBoxAttrs, designSystem: "glass");

            // LTR: ps-4 -> padding-left: 16px (Scope), pr-2 -> padding-right: 8px (Scope)
            Assert.Equal(nativeLtrStyle.Padding.Left, webLtr.GetPx("padding-left"));
            Assert.Equal(nativeLtrStyle.Padding.Right, webLtr.GetPx("padding-right"));
            Assert.Equal(StyleOrigin.Scope, webLtr.GetOrigin("padding-left"));
            Assert.Equal(StyleOrigin.Scope, webLtr.GetOrigin("padding-right"));

            // RTL: compare directly against REAL compiled RTL provider (isRtl: true)!
            var rtlNativeRtlCtx = new ComponentStyleContext(glassRtlProv, rtlBoxTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty.Push(rtlScope));
            StyleResolutionTrace nativeRtl = StyleResolver.TraceRoot(in rtlNativeRtlCtx, StyleOverride.None, StyleOverride.None);
            Ravia.Style nativeRtlStyle = Ravia.Style.Default;
            nativeRtl.Resolved.ApplyTo(ref nativeRtlStyle);

            // In RTL, `@apply ps-4 pr-2` evaluates ps-4 (padding-right:16px) then pr-2 (padding-right:8px) -> 8px (Scope),
            // leaving padding-left unset so lower GlobalBase 10px shines through (matching Native verbatim!).
            Assert.Equal(nativeRtlStyle.Padding.Right, webRtl.GetPx("padding-right"));
            Assert.Equal(8f, webRtl.GetPx("padding-right"));
            Assert.True(nativeRtl.TryGetOrigin("padding-right", out StylePropertyOriginRecord nativeRtlRightOrigin));
            Assert.Equal(nativeRtlRightOrigin.Origin, webRtl.GetOrigin("padding-right"));
            Assert.Equal(nativeRtlStyle.Padding.Left, webRtl.GetPx("padding-left"));
            Assert.Equal(10f, webRtl.GetPx("padding-left"));
            Assert.True(nativeRtl.TryGetOrigin("padding-left", out StylePropertyOriginRecord nativeRtlLeftOrigin));
            Assert.Equal(nativeRtlLeftOrigin.Origin, webRtl.GetOrigin("padding-left"));

            // 3b. RTL & LTR `ps-4` vs `p-2`, `ps-4` vs `pl-2`, and `ps-4` vs `pe-2` directly against Native StyleResolver in value AND winning origin!
            StyleOverride localP2 = new(Ravia.Style.Default with { Padding = Edges.All(8f) }, StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingRight | StyleOverrideMask.PaddingBottom | StyleOverrideMask.PaddingLeft);
            StyleOverride localPl2 = new(Ravia.Style.Default with { Padding = new Edges(0f, 0f, 0f, 8f) }, StyleOverrideMask.PaddingLeft);
            foreach (bool isRtl in new[] { false, true })
            {
                var rtlLogicalAttrs = isRtl
                    ? new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlLogicalBox", ["dir"] = "rtl" }
                    : new Dictionary<string, string> { ["data-ravia-target"] = "Acme/RtlLogicalBox" };
                IStyleProvider dirProv = isRtl ? glassRtlProv : glassProv;
                StyleOverride localPe2 = isRtl
                    ? new(Ravia.Style.Default with { Padding = new Edges(0f, 0f, 0f, 8f) }, StyleOverrideMask.PaddingLeft)
                    : new(Ravia.Style.Default with { Padding = new Edges(0f, 8f, 0f, 0f) }, StyleOverrideMask.PaddingRight);
                var dirCtx = new ComponentStyleContext(dirProv, rtlLogicalTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);

                foreach ((string clsName, StyleOverride localOv) in new[] { ("p-2", localP2), ("pl-2", localPl2), ("pe-2", localPe2) })
                {
                    StyleResolutionTrace nTrace = StyleResolver.TraceRoot(in dirCtx, StyleOverride.None, in localOv);
                    Ravia.Style nStyle = Ravia.Style.Default;
                    nTrace.Resolved.ApplyTo(ref nStyle);
                    var wComp = fullEval.Evaluate("div", [clsName], rtlLogicalAttrs, designSystem: "glass");

                    Assert.Equal(nStyle.Padding.Left, wComp.GetPx("padding-left"));
                    Assert.Equal(nStyle.Padding.Right, wComp.GetPx("padding-right"));
                    if (nTrace.TryGetOrigin("padding-left", out StylePropertyOriginRecord plOrigin))
                    {
                        StyleOrigin expectedPl = plOrigin.Origin == StyleOrigin.LocalStyle ? StyleOrigin.LocalClass : plOrigin.Origin;
                        Assert.Equal(expectedPl, wComp.GetOrigin("padding-left"));
                    }

                    if (nTrace.TryGetOrigin("padding-right", out StylePropertyOriginRecord prOrigin))
                    {
                        StyleOrigin expectedPr = prOrigin.Origin == StyleOrigin.LocalStyle ? StyleOrigin.LocalClass : prOrigin.Origin;
                        Assert.Equal(expectedPr, wComp.GetOrigin("padding-right"));
                    }
                }
            }

            // 4. F4-ready scoped Slider @part thumb: real compiler-emitted CSS vs StyleResolver.TracePart!
            var sliderCtx = new ComponentStyleContext(glassProv, sliderTarget, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty.Push(editorScope));
            StyleResolutionTrace nativeThumb = StyleResolver.TracePart(in sliderCtx, thumbPart, StyleOverride.None, StyleOverride.None);
            var webThumb = pureM16Eval.Evaluate(
                "div",
                [],
                new Dictionary<string, string>
                {
                    ["data-ravia-part-owner"] = "Ravia.Controls/Slider",
                    ["data-ravia-part"] = "thumb",
                    ["data-ravia-s0"] = "editor",
                },
                designSystem: "glass");
            Ravia.Style nativeThumbStyle = Ravia.Style.Default;
            nativeThumb.Resolved.ApplyTo(ref nativeThumbStyle);
            Assert.Equal(nativeThumbStyle.Width.Value, webThumb.GetPx("width"));
            Assert.True(nativeThumb.TryGetOrigin("width", out StylePropertyOriginRecord thumbWidthOrigin));
            Assert.Equal(thumbWidthOrigin.Origin, webThumb.GetOrigin("width"));

            // 5. Global pl-4 vs local p-2 across Base/Md/Hover/Md:Hover on real emitted CSS!
            var boxAttrs = new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Box" };
            var boxBase = fullEval.Evaluate("div", ["p-2", "md:p-2", "hover:p-2", "md:hover:p-2"], boxAttrs, designSystem: "glass", viewportWidth: 500f, isHovered: false);
            var boxMd = fullEval.Evaluate("div", ["p-2", "md:p-2", "hover:p-2", "md:hover:p-2"], boxAttrs, designSystem: "glass", viewportWidth: 1024f, isHovered: false);
            var boxHover = fullEval.Evaluate("div", ["p-2", "md:p-2", "hover:p-2", "md:hover:p-2"], boxAttrs, designSystem: "glass", viewportWidth: 500f, isHovered: true);
            var boxMdHover = fullEval.Evaluate("div", ["p-2", "md:p-2", "hover:p-2", "md:hover:p-2"], boxAttrs, designSystem: "glass", viewportWidth: 1024f, isHovered: true);
            Assert.Equal(8f, boxBase.GetPx("padding-left"));
            Assert.Equal(8f, boxMd.GetPx("padding-left"));
            Assert.Equal(8f, boxHover.GetPx("padding-left"));
            Assert.Equal(8f, boxMdHover.GetPx("padding-left"));
            Assert.Equal(StyleOrigin.LocalClass, boxMdHover.GetOrigin("padding-left"));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void M3_TwoConflictingPublicClassesFollowStylesheetSourceOrderOnNativeAndWeb()
    {
        // `.surface` is declared BEFORE `.accent` in the stylesheet (note `.accent` sorts alphabetically BEFORE `.surface`!).
        // Both set `background` and `border-width`. Stylesheet source order means `.accent` MUST win on BOTH Native and Web
        // regardless of whether markup writes `Class="surface accent"` or `Class="accent surface"`.
        const string conflictCss = """
            .surface {
                background: #112233FF;
                border-width: 1px;
                padding: 8px 12px;
            }
            .accent {
                background: #445566FF;
                border-width: 3px;
            }
            """;
        const string conflictView = """
            <Col>
                <Box Class="surface accent" />
                <Box Class="accent surface" />
            </Col>
            """;

        string minimalWebStub = """
            #nullable enable
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string key, System.Func<string> cssProvider) { }
                    public static void RegisterStyleTargetName(global::Ravia.StyleTargetId id, string name) { }
                    public static void RegisterStylePartName(global::Ravia.StylePartId id, string name) { }
                    public static void RegisterStyleScopeName(global::Ravia.StyleScopeId id, string name) { }
                    public static void RegisterStyleVariantName(global::Ravia.StyleVariantId id, string name) { }
                    public static void RegisterStyleClassName(global::Ravia.StyleClassId id, string name) { }
                }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5 }
                [System.Flags] public enum WebEventMask : ushort { None = 0, Click = 1 }
                public sealed class WebNodeTree { public int NodeCount => 1; }
                public ref struct WebStyleScopeHandle { public void Dispose() { } }
                public ref struct WebDirectionScope { public void Dispose() { } }
                public ref struct WebTreeBuilder
                {
                    public WebNodeTree Tree => new();
                    public bool HasActiveStyleContext => true;
                    public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                    public bool IsRtl => false;
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                    public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> n, global::Ravia.StyleScopeId id) => default;
                    public WebStyleScopeHandle PushStyleScope(string? n) => default;
                    public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                    public void SetNodeStyleMetadata(int i, System.ReadOnlySpan<byte> t, System.ReadOnlySpan<byte> v = default, bool u = false) { }
                    public void SetNodeDirection(int i, global::Ravia.TextDirection d) { }
                    public WebDirectionScope PushDirection(global::Ravia.TextDirection d) => default;
                    public void SetNodeEventMask(int i, WebEventMask m) { }
                    public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                    public void SetNextChildClassHint(string? cssClass) { }
                    public int OpenElement(WebNodeKind k, uint c, uint sk, System.ReadOnlySpan<byte> cls, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint c, uint sk, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> txt, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) { }
                    public void TextSpan(uint c, uint sk, System.ReadOnlySpan<byte> txt) { }
                    public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                }
            }
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Style).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.GCSettings).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (string dll in new[] { "System.Runtime.dll", "System.Collections.dll", "System.Memory.dll", "netstandard.dll" })
        {
            string p = Path.Combine(runtimeDir, dll);
            if (File.Exists(p)) refs.Add(MetadataReference.CreateFromFile(p));
        }

        CSharpCompilation comp = CSharpCompilation.Create(
            "OracleWebApp",
            [CSharpSyntaxTree.ParseText(minimalWebStub)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator(), new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new MemText("/oracle/Styles/Default.ravia.css", conflictCss),
                new MemText("/oracle/ConflictView.ravia", conflictView),
            ],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptsProvider());

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        GeneratorDriverRunResult runRes = driver.GetRunResult();
        Assert.Empty(runRes.Diagnostics);

        string dsCss = ExtractGeneratedCss(runRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));
        int surfacePos = dsCss.IndexOf(".surface", StringComparison.Ordinal);
        int accentPos = dsCss.IndexOf(".accent", StringComparison.Ordinal);
        Assert.True(surfacePos >= 0 && accentPos > surfacePos, "Web CSS must emit `.surface` before `.accent` in stylesheet declaration order.");

        using var pe = new MemoryStream();
        var emit = updated.Emit(pe);
        Assert.True(emit.Success, string.Join('\n', emit.Diagnostics));
        pe.Position = 0;

        var alc = new CollectibleAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(pe);
            Type providersType = asm.GetType("OracleWebApp.RaviaStyleProviders")!;
            var allProviders = (IStyleProvider[])providersType.GetMethod("CreateAll")!.Invoke(null, [1u, false])!;
            IStyleProvider defaultProv = allProviders.Single(static p => p.Id == DesignSystemId.Default);

            StyleClassId surfaceId = StyleClassId.FromName("surface");
            StyleClassId accentId = StyleClassId.FromName("accent");
            MiniCssCascade eval = MiniCssCascade.Parse(LoadRealRaviaWebCss(), dsCss);
            var attrs = new Dictionary<string, string>();

            // Test BOTH attribute orders: `Class="surface accent"` AND `Class="accent surface"`.
            foreach ((string[] webOrder, StyleClassId[] nativeOrder) in new[]
            {
                (new[] { "surface", "accent" }, new[] { surfaceId, accentId }),
                (new[] { "accent", "surface" }, new[] { accentId, surfaceId }),
            })
            {
                var ctx = new ComponentStyleContext(defaultProv, StyleTargetId.None, StyleVariantId.None, isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)nativeOrder, out _);
                Ravia.Style nativeStyle = Ravia.Style.Default;
                resolved.ApplyTo(ref nativeStyle);

                StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)nativeOrder);
                Ravia.Style tracedStyle = Ravia.Style.Default;
                trace.Resolved.ApplyTo(ref tracedStyle);

                MiniCssCascade.Computed web = eval.Evaluate("div", webOrder, attrs, designSystem: "default");

                // `.accent` (declared second in stylesheet) MUST win on background & border-width while `.surface` padding survives!
                Assert.Equal(ColorToken.FromHexRgba(0x445566FFu), nativeStyle.Background);
                Assert.Equal(ColorToken.FromHexRgba(0x445566FFu), tracedStyle.Background);
                Assert.Equal("#445566", web.Get("background-color"));
                Assert.Equal(3f, nativeStyle.BorderWidth);
                Assert.Equal(3f, tracedStyle.BorderWidth);
                Assert.Equal(3f, web.GetPx("border-left-width"));
                Assert.Equal(12f, nativeStyle.Padding.Left);
                Assert.Equal(12f, web.GetPx("padding-left"));
            }
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void M7_DefaultCompiledProviderSelectsPerSubtreeRtlMatchesWeb()
    {
        const string rtlCss = """
            Button {
                @apply ps-4;
            }
            Box {
                @apply ps-4 pr-2;
            }
            .chip {
                @apply ps-5;
            }
            """;
        const string rtlView = """
            <Col>
                <Button>LtrBtn</Button>
                <Col Class="dir-rtl">
                    <Button>RtlBtn</Button>
                    <Box />
                    <Box Class="chip" />
                    <Col Class="dir-ltr">
                        <Button>NestedLtrBtn</Button>
                    </Col>
                </Col>
            </Col>
            """;

        string minimalWebStub = """
            #nullable enable
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string key, System.Func<string> cssProvider) { }
                    public static void RegisterStyleTargetName(global::Ravia.StyleTargetId id, string name) { }
                    public static void RegisterStylePartName(global::Ravia.StylePartId id, string name) { }
                    public static void RegisterStyleScopeName(global::Ravia.StyleScopeId id, string name) { }
                    public static void RegisterStyleVariantName(global::Ravia.StyleVariantId id, string name) { }
                    public static void RegisterStyleClassName(global::Ravia.StyleClassId id, string name) { }
                }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5 }
                [System.Flags] public enum WebEventMask : ushort { None = 0, Click = 1 }
                public sealed class WebNodeTree { public int NodeCount => 1; }
                public ref struct WebStyleScopeHandle { public void Dispose() { } }
                public ref struct WebDirectionScope { public void Dispose() { } }
                public ref struct WebTreeBuilder
                {
                    public WebNodeTree Tree => new();
                    public bool HasActiveStyleContext => true;
                    public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                    public bool IsRtl => false;
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                    public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> n, global::Ravia.StyleScopeId id) => default;
                    public WebStyleScopeHandle PushStyleScope(string? n) => default;
                    public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                    public void SetNodeStyleMetadata(int i, System.ReadOnlySpan<byte> t, System.ReadOnlySpan<byte> v = default, bool u = false) { }
                    public void SetNodeDirection(int i, global::Ravia.TextDirection d) { }
                    public WebDirectionScope PushDirection(global::Ravia.TextDirection d) => default;
                    public void SetNodeEventMask(int i, WebEventMask m) { }
                    public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                    public void SetNextChildClassHint(string? cssClass) { }
                    public int OpenElement(WebNodeKind k, uint c, uint sk, System.ReadOnlySpan<byte> cls, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint c, uint sk, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> txt, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) { }
                    public void TextSpan(uint c, uint sk, System.ReadOnlySpan<byte> txt) { }
                    public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                }
            }
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Style).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.GCSettings).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (string dll in new[] { "System.Runtime.dll", "System.Collections.dll", "System.Memory.dll", "netstandard.dll" })
        {
            string p = Path.Combine(runtimeDir, dll);
            if (File.Exists(p)) refs.Add(MetadataReference.CreateFromFile(p));
        }

        CSharpCompilation comp = CSharpCompilation.Create(
            "OracleSubtreeRtlApp",
            [CSharpSyntaxTree.ParseText(minimalWebStub)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator(), new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new MemText("/oracle/Styles/Default.ravia.css", rtlCss),
                new MemText("/oracle/RtlView.ravia", rtlView),
            ],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptsProvider());

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        GeneratorDriverRunResult runRes = driver.GetRunResult();
        Assert.Empty(runRes.Diagnostics);

        string dsCss = ExtractGeneratedCss(runRes.GeneratedTrees.Single(static t => t.FilePath.EndsWith(WebCssDesignSystemEmitter.HintName, StringComparison.Ordinal)));

        using var pe = new MemoryStream();
        var emit = updated.Emit(pe);
        Assert.True(emit.Success, string.Join('\n', emit.Diagnostics));
        pe.Position = 0;

        var alc = new CollectibleAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(pe);
            Type providersType = asm.GetType("OracleWebApp.RaviaStyleProviders")!;
            // Use the DEFAULT cached LTR provider (`RaviaStyleProviders.Default`, NOT `isRtl: true`)!
            var defaultProv = (ImmutableStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
            Assert.True(defaultProv.HasDirectionalRules);

            MiniCssCascade eval = MiniCssCascade.Parse(LoadRealRaviaWebCss(), dsCss);

            // Render a single Native FrameArena containing LTR, nested dir-rtl, and nested dir-ltr subtrees!
            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(defaultProv);
            var probe = new SubtreeRtlProbeComponent(StyleClassId.FromName("chip"));
            ComponentId rootId = host.MountRoot(probe);
            InteractionSnapshot emptyInput = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in emptyInput, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            // 1. Root LTR button: ps-4 -> padding-left: 16px, padding-right: 0px
            MiniCssCascade.Computed webLtrBtn = eval.Evaluate("button", [], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button" });
            Assert.Equal(16f, probe.LtrButtonPaddingLeft);
            Assert.Equal(0f, probe.LtrButtonPaddingRight);
            Assert.Equal(16f, webLtrBtn.GetPx("padding-left"));

            // 2. Inside dir-rtl subtree:
            //    - Pure logical Button (ps-4) -> padding-right: 16px, padding-left: 0px
            //    - Mixed Box (ps-4 pr-2) -> padding-right: 8px (pr-2 wins over ps-4 in RTL!), padding-left: 0px
            //    - Public class .chip (ps-5) -> padding-right: 20px, padding-left: 0px
            MiniCssCascade.Computed webRtlBtn = eval.Evaluate("button", [], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Button", ["dir"] = "rtl" });
            MiniCssCascade.Computed webRtlBox = eval.Evaluate("div", [], new Dictionary<string, string> { ["data-ravia-target"] = "ravia/Box", ["dir"] = "rtl" });
            MiniCssCascade.Computed webRtlChip = eval.Evaluate("div", ["chip"], new Dictionary<string, string> { ["dir"] = "rtl" });

            Assert.Equal(0f, probe.RtlButtonPaddingLeft);
            Assert.Equal(16f, probe.RtlButtonPaddingRight);
            Assert.Equal(0f, webRtlBtn.GetPx("padding-left"));
            Assert.Equal(16f, webRtlBtn.GetPx("padding-right"));

            Assert.Equal(0f, probe.RtlMixedBoxPaddingLeft);
            Assert.Equal(8f, probe.RtlMixedBoxPaddingRight);
            Assert.Equal(0f, webRtlBox.GetPx("padding-left"));
            Assert.Equal(8f, webRtlBox.GetPx("padding-right"));

            Assert.Equal(0f, probe.RtlChipPaddingLeft);
            Assert.Equal(20f, probe.RtlChipPaddingRight);
            Assert.Equal(0f, webRtlChip.GetPx("padding-left"));
            Assert.Equal(20f, webRtlChip.GetPx("padding-right"));

            // 3. Nested dir-ltr inside dir-rtl reverts cleanly to LTR (padding-left: 16px, padding-right: 0px)!
            Assert.Equal(16f, probe.NestedLtrButtonPaddingLeft);
            Assert.Equal(0f, probe.NestedLtrButtonPaddingRight);

            // 4. StyleResolver.TraceRoot agrees with per-subtree RTL!
            var rtlCtx = new ComponentStyleContext(defaultProv, PrimitiveStyleTargets.Box, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty, isRtl: true);
            StyleResolutionTrace trace = StyleResolver.TraceRoot(in rtlCtx, StyleOverride.None, StyleOverride.None);
            Ravia.Style tracedStyle = Ravia.Style.Default;
            trace.Resolved.ApplyTo(ref tracedStyle);
            Assert.Equal(0f, tracedStyle.Padding.Left);
            Assert.Equal(8f, tracedStyle.Padding.Right);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void M8_GeneratedDynamicStyleAndComponentPublicClassPreserveRtlIncludingHover()
    {
        const string rtlCss = """
            Button {
                @apply ps-4 hover:ps-6;
            }
            .chip {
                @apply ps-5;
            }
            """;
        const string viewCode = """
            <Col Class="dir-rtl">
                <Button @key="1" Style="@DynOverride">DynOv</Button>
                <Button @key="2" Style="@DynStyle">DynSt</Button>
                <SimpleCard @key="3" Class="chip" />
                <SimpleCard @key="4" Class="chip md:pt-1" />
            </Col>

            @code {
                public global::Ravia.StyleOverride DynOverride { get; set; } = global::Ravia.StyleOverride.Empty.WithBorderWidth(2f);
                public global::Ravia.Style DynStyle { get; set; } = global::Ravia.Style.Default with { BorderWidth = 3f };
            }
            """;
        const string helperTypes = """
            #nullable enable
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string key, System.Func<string> cssProvider) { }
                    public static void RegisterStyleTargetName(global::Ravia.StyleTargetId id, string name) { }
                    public static void RegisterStylePartName(global::Ravia.StylePartId id, string name) { }
                    public static void RegisterStyleScopeName(global::Ravia.StyleScopeId id, string name) { }
                    public static void RegisterStyleVariantName(global::Ravia.StyleVariantId id, string name) { }
                    public static void RegisterStyleClassName(global::Ravia.StyleClassId id, string name) { }
                }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5 }
                [System.Flags] public enum WebEventMask : ushort { None = 0, Click = 1 }
                public sealed class WebNodeTree { public int NodeCount => 1; }
                public ref struct WebStyleScopeHandle { public void Dispose() { } }
                public ref struct WebDirectionScope { public void Dispose() { } }
                public ref struct WebTreeBuilder
                {
                    public WebNodeTree Tree => new();
                    public bool HasActiveStyleContext => true;
                    public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                    public bool IsRtl => false;
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                    public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> n, global::Ravia.StyleScopeId id) => default;
                    public WebStyleScopeHandle PushStyleScope(string? n) => default;
                    public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                    public void SetNodeStyleMetadata(int i, System.ReadOnlySpan<byte> t, System.ReadOnlySpan<byte> v = default, bool u = false) { }
                    public void SetNodeDirection(int i, global::Ravia.TextDirection d) { }
                    public WebDirectionScope PushDirection(global::Ravia.TextDirection d) => default;
                    public void SetNodeEventMask(int i, WebEventMask m) { }
                    public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                    public void SetNextChildClassHint(string? cssClass) { }
                    public int OpenElement(WebNodeKind k, uint c, uint sk, System.ReadOnlySpan<byte> cls, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint c, uint sk, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> txt, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) { }
                    public void TextSpan(uint c, uint sk, System.ReadOnlySpan<byte> txt) { }
                    public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                }
            }
            namespace OracleWebApp
            {
                public sealed class SimpleCard : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter]
                    public global::Ravia.StyleOverride Style { get; set; }

                    public float LastPaddingLeft { get; private set; }
                    public float LastPaddingRight { get; private set; }

                    public override void Render(scoped ref global::Ravia.FrameBuilder b)
                    {
                        global::Ravia.Style s = global::Ravia.Style.Default;
                        Style.ApplyTo(ref s);
                        LastPaddingLeft = s.Padding.Left;
                        LastPaddingRight = s.Padding.Right;
                        _ = b.OpenBox(in s, stableKey: 777u);
                        b.CloseBox();
                    }
                }
            }
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Style).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.GCSettings).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (string dll in new[] { "System.Runtime.dll", "System.Collections.dll", "System.Memory.dll", "netstandard.dll" })
        {
            string p = Path.Combine(runtimeDir, dll);
            if (File.Exists(p)) refs.Add(MetadataReference.CreateFromFile(p));
        }

        CSharpCompilation comp = CSharpCompilation.Create(
            "OracleM8App",
            [CSharpSyntaxTree.ParseText(helperTypes)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator(), new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new MemText("/oracle/Styles/Default.ravia.css", rtlCss),
                new MemText("/oracle/M8View.ravia", viewCode),
            ],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptsProvider());

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        GeneratorDriverRunResult runRes = driver.GetRunResult();
        Assert.Empty(runRes.Diagnostics);

        using var pe = new MemoryStream();
        var emit = updated.Emit(pe);
        Assert.True(emit.Success, string.Join('\n', emit.Diagnostics));
        pe.Position = 0;

        var alc = new CollectibleAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(pe);
            Type providersType = asm.GetType("OracleWebApp.RaviaStyleProviders")!;
            var defaultProv = (ImmutableStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
            Type viewType = asm.GetType("OracleWebApp.M8View")!;
            var view = (RaviaComponent)Activator.CreateInstance(viewType)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(defaultProv);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot emptyInput = default;

            // 1. Idle frame inside dir-rtl:
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in emptyInput, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            // Find the two buttons and two SimpleCard boxes in the rendered FrameArena!
            var buttons = new List<ElementNode>();
            var boxes = new List<ElementNode>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if ((nodes[i].Style.Flags & StyleFlags.RoleButton) != 0) buttons.Add(nodes[i]);
                else if (nodes[i].Kind == ElementKind.Container && nodes[i].StableKey == 777u) boxes.Add(nodes[i]);
            }

            Assert.Equal(2, buttons.Count);
            // Button 0 (Style="@DynOverride"): ps-4 in RTL -> padding-right: 16, padding-left: 0!
            Assert.Equal(0f, buttons[0].Style.Padding.Left);
            Assert.Equal(16f, buttons[0].Style.Padding.Right);
            Assert.Equal(2f, buttons[0].Style.BorderWidth);
            // Button 1 (Style="@DynStyle"): dynStyle replaces Style (border 3), no stale LTR padding-left!
            Assert.Equal(0f, buttons[1].Style.Padding.Left);
            Assert.Equal(3f, buttons[1].Style.BorderWidth);
            // Both SimpleCard components (non-responsive + responsive) received .chip ps-5 in RTL -> padding-right: 20, padding-left: 0!
            Assert.Equal(2, boxes.Count);
            Assert.Equal(0f, boxes[0].Style.Padding.Left);
            Assert.Equal(20f, boxes[0].Style.Padding.Right);
            Assert.Equal(0f, boxes[1].Style.Padding.Left);
            Assert.Equal(20f, boxes[1].Style.Padding.Right);

            // 2. Hover Button 0 (Style="@DynOverride") inside dir-rtl: MUST get ONLY padding-right: 24, padding-left: 0 (no stale LTR padding-left: 16)!
            InteractionSnapshot hoverBtn0 = new(
                hoveredComponentId: buttons[0].ComponentId,
                hoveredStableKey: buttons[0].StableKey,
                pressedComponentId: 0u,
                pressedStableKey: 0u,
                focusedComponentId: 0u,
                focusedStableKey: 0u);
            host.BeginRenderFrame();
            FrameBuilder fbHover = arena.BeginFrame(800f, 600f, 1f, in hoverBtn0, host);
            host.RenderRoot(ref fbHover, rootId);
            host.PruneUnvisitedChildren();

            ElementNode hoveredBtn = default;
            ReadOnlySpan<ElementNode> hoverNodes = arena.ActiveNodes;
            for (int i = 0; i < hoverNodes.Length; i++)
            {
                if (hoverNodes[i].ComponentId == buttons[0].ComponentId && hoverNodes[i].StableKey == buttons[0].StableKey)
                {
                    hoveredBtn = hoverNodes[i];
                    break;
                }
            }

            Assert.Equal(0f, hoveredBtn.Style.Padding.Left);
            Assert.Equal(24f, hoveredBtn.Style.Padding.Right);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void M10_CompiledComponentDirRtlAndResponsivePushDirectionBeforeStyleOnNative()
    {
        const string viewCode = """
            <Col>
                <DirProbeChild Class="dir-rtl ps-4" Marker="@(101u)" />
                <DirProbeGeneric TItem="int" Value="@(1)" Class="dir-rtl ps-4" Marker="@(102u)" />
                <DirProbeChild Class="md:dir-rtl ps-4" Marker="@(103u)" />
            </Col>
            """;

        const string helperTypes = """
            #nullable enable
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public static class RaviaWebCssRegistry
                {
                    public static void RegisterProvider(string key, System.Func<string> cssProvider) { }
                    public static void RegisterStyleTargetName(global::Ravia.StyleTargetId id, string name) { }
                    public static void RegisterStylePartName(global::Ravia.StylePartId id, string name) { }
                    public static void RegisterStyleScopeName(global::Ravia.StyleScopeId id, string name) { }
                    public static void RegisterStyleVariantName(global::Ravia.StyleVariantId id, string name) { }
                    public static void RegisterStyleClassName(global::Ravia.StyleClassId id, string name) { }
                }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5 }
                [System.Flags] public enum WebEventMask : ushort { None = 0, Click = 1 }
                public sealed class WebNodeTree { public int NodeCount => 1; }
                public ref struct WebStyleScopeHandle { public void Dispose() { } }
                public ref struct WebDirectionScope { public void Dispose() { } }
                public ref struct WebTreeBuilder
                {
                    public WebNodeTree Tree => new();
                    public bool HasActiveStyleContext => true;
                    public global::Ravia.IStyleProvider? ActiveStyleProvider => null;
                    public bool IsRtl => false;
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public global::Ravia.StyleBreakpointBucket GetActiveBreakpointBucket() => global::Ravia.StyleBreakpointBucket.None;
                    public WebStyleScopeHandle PushStyleScope(System.ReadOnlySpan<byte> n, global::Ravia.StyleScopeId id) => default;
                    public WebStyleScopeHandle PushStyleScope(string? n) => default;
                    public WebStyleScopeHandle PushStyleScope(global::Ravia.StyleScopeId id) => default;
                    public void SetNodeStyleMetadata(int i, System.ReadOnlySpan<byte> t, System.ReadOnlySpan<byte> v = default, bool u = false) { }
                    public void SetNodeDirection(int i, global::Ravia.TextDirection d) { }
                    public WebDirectionScope PushDirection(global::Ravia.TextDirection d) => default;
                    public void SetNodeEventMask(int i, WebEventMask m) { }
                    public void SetNextChildClassHint(System.ReadOnlySpan<byte> cssClass) { }
                    public void SetNextChildClassHint(string? cssClass) { }
                    public int OpenElement(WebNodeKind k, uint c, uint sk, System.ReadOnlySpan<byte> cls, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint c, uint sk, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> txt, ushort sl = 0, global::Ravia.InteractionFlags fl = default, string? a = null, string? tid = null) { }
                    public void TextSpan(uint c, uint sk, System.ReadOnlySpan<byte> txt) { }
                    public bool TryGetChild<TChild>(global::Ravia.ComponentId parentId, uint callSiteId, uint key, out TChild? child, out global::Ravia.ComponentId childId) where TChild : global::Ravia.RaviaComponent { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId parentId, uint callSiteId, uint key, global::Ravia.RaviaComponent inst) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId childId, bool paramsChanged, bool forceRender = false) { }
                }
            }
            namespace OracleWebApp
            {
                public sealed class DirProbeChild : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }
                    [global::Ravia.Parameter] public uint Marker { get; set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b)
                    {
                        global::Ravia.Style s = Style.Apply(global::Ravia.Style.Default);
                        // Encode b.IsRtl in BorderWidth (9f = RTL, 1f = LTR) so we assert both b.IsRtl AND Style.Padding!
                        s.BorderWidth = b.IsRtl ? 9f : 1f;
                        _ = b.OpenBox(in s, b.OwnerId.Value, Marker);
                        b.CloseBox();
                    }
                }

                public sealed class DirProbeGeneric<TItem> : global::Ravia.RaviaComponent
                {
                    [global::Ravia.Parameter] public TItem? Value { get; set; }
                    [global::Ravia.Parameter] public global::Ravia.StyleOverride Style { get; set; }
                    [global::Ravia.Parameter] public uint Marker { get; set; }
                    public override void Render(scoped ref global::Ravia.FrameBuilder b)
                    {
                        global::Ravia.Style s = Style.Apply(global::Ravia.Style.Default);
                        s.BorderWidth = b.IsRtl ? 9f : 1f;
                        _ = b.OpenBox(in s, b.OwnerId.Value, Marker);
                        b.CloseBox();
                    }
                }
            }
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Style).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.GCSettings).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (string dll in new[] { "System.Runtime.dll", "System.Collections.dll", "System.Memory.dll", "netstandard.dll" })
        {
            string p = Path.Combine(runtimeDir, dll);
            if (File.Exists(p)) refs.Add(MetadataReference.CreateFromFile(p));
        }

        CSharpCompilation comp = CSharpCompilation.Create(
            "OracleM10App",
            [CSharpSyntaxTree.ParseText(helperTypes)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new MemText("/oracle/M10View.ravia", viewCode)],
            parseOptions: CSharpParseOptions.Default,
            optionsProvider: new OptsProvider());

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updated, out _);
        Assert.Empty(driver.GetRunResult().Diagnostics);

        using var pe = new MemoryStream();
        var emit = updated.Emit(pe);
        Assert.True(emit.Success, string.Join('\n', emit.Diagnostics));
        pe.Position = 0;

        var alc = new CollectibleAlc();
        try
        {
            Assembly asm = alc.LoadFromStream(pe);
            Type viewType = asm.GetType("OracleWebApp.M10View") ?? asm.GetType("OracleM10App.M10View")!;
            var view = (RaviaComponent)Activator.CreateInstance(viewType)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot emptyInput = default;

            // 1. Narrow viewport (500px < md 768px): markers 101 & 102 are RTL + padding-right:16; marker 103 (md:dir-rtl) is LTR + padding-left:16!
            host.BeginRenderFrame();
            FrameBuilder fbNarrow = arena.BeginFrame(500f, 400f, 1f, in emptyInput, host);
            host.RenderRoot(ref fbNarrow, rootId);
            host.PruneUnvisitedChildren();

            ElementNode FindMarker(FrameArena a, uint marker)
            {
                ReadOnlySpan<ElementNode> ns = a.ActiveNodes;
                for (int i = 0; i < ns.Length; i++)
                {
                    if (ns[i].StableKey == marker) return ns[i];
                }

                throw new InvalidOperationException($"Marker {marker} not found.");
            }

            ElementNode n101 = FindMarker(arena, 101u);
            ElementNode n102 = FindMarker(arena, 102u);
            ElementNode n103Narrow = FindMarker(arena, 103u);
            Assert.Equal(9f, n101.Style.BorderWidth);
            Assert.Equal(16f, n101.Style.Padding.Right);
            Assert.Equal(0f, n101.Style.Padding.Left);
            Assert.Equal(9f, n102.Style.BorderWidth);
            Assert.Equal(16f, n102.Style.Padding.Right);
            Assert.Equal(0f, n102.Style.Padding.Left);
            Assert.Equal(1f, n103Narrow.Style.BorderWidth);
            Assert.Equal(16f, n103Narrow.Style.Padding.Left);
            Assert.Equal(0f, n103Narrow.Style.Padding.Right);

            // 2. Wide viewport (900px >= md 768px): marker 103 flips to RTL + padding-right:16!
            host.BeginRenderFrame();
            FrameBuilder fbWide = arena.BeginFrame(900f, 400f, 1f, in emptyInput, host);
            host.RenderRoot(ref fbWide, rootId);
            host.PruneUnvisitedChildren();

            ElementNode n103Wide = FindMarker(arena, 103u);
            Assert.Equal(9f, n103Wide.Style.BorderWidth);
            Assert.Equal(16f, n103Wide.Style.Padding.Right);
            Assert.Equal(0f, n103Wide.Style.Padding.Left);
        }
        finally
        {
            alc.Unload();
        }
    }

    private sealed class SubtreeRtlProbeComponent(StyleClassId chipClass) : RaviaComponent
    {
        public float LtrButtonPaddingLeft { get; private set; }
        public float LtrButtonPaddingRight { get; private set; }
        public float RtlButtonPaddingLeft { get; private set; }
        public float RtlButtonPaddingRight { get; private set; }
        public float RtlMixedBoxPaddingLeft { get; private set; }
        public float RtlMixedBoxPaddingRight { get; private set; }
        public float RtlChipPaddingLeft { get; private set; }
        public float RtlChipPaddingRight { get; private set; }
        public float NestedLtrButtonPaddingLeft { get; private set; }
        public float NestedLtrButtonPaddingRight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);

            Style ltrBtn = ResolveTarget(ref b, PrimitiveStyleTargets.Button);
            LtrButtonPaddingLeft = ltrBtn.Padding.Left;
            LtrButtonPaddingRight = ltrBtn.Padding.Right;

            using (b.PushDirection(TextDirection.Rtl))
            {
                Style rtlBtn = ResolveTarget(ref b, PrimitiveStyleTargets.Button);
                RtlButtonPaddingLeft = rtlBtn.Padding.Left;
                RtlButtonPaddingRight = rtlBtn.Padding.Right;

                Style rtlBox = ResolveTarget(ref b, PrimitiveStyleTargets.Box);
                RtlMixedBoxPaddingLeft = rtlBox.Padding.Left;
                RtlMixedBoxPaddingRight = rtlBox.Padding.Right;

                ComponentStyleContext chipCtx = b.GetComponentStyle(StyleTargetId.None);
                StyleOverride chipOv = chipCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
                Style chipStyle = Style.Default;
                chipOv.ApplyTo(ref chipStyle);
                RtlChipPaddingLeft = chipStyle.Padding.Left;
                RtlChipPaddingRight = chipStyle.Padding.Right;

                using (b.PushDirection(TextDirection.Ltr))
                {
                    Style nestedLtrBtn = ResolveTarget(ref b, PrimitiveStyleTargets.Button);
                    NestedLtrButtonPaddingLeft = nestedLtrBtn.Padding.Left;
                    NestedLtrButtonPaddingRight = nestedLtrBtn.Padding.Right;
                }
            }

            b.CloseCol();
        }

        private static Style ResolveTarget(ref FrameBuilder b, StyleTargetId target)
        {
            ComponentStyleContext ctx = b.GetComponentStyle(target);
            StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
            Style s = Style.Default;
            ov.ApplyTo(ref s);
            return s;
        }
    }

    private static (float Width, float Height) ComputeNativeBoxBounds(in Ravia.Style s, float intrinsicW, float intrinsicH)
    {
        float bw = s.BorderWidth;
        float w = s.Width.Unit == DimensionUnit.Pixels
            ? s.Width.Value
            : MathF.Max(s.MinWidth.Unit == DimensionUnit.Pixels ? s.MinWidth.Value : 0f, intrinsicW + s.Padding.Left + s.Padding.Right + (2f * bw));
        float h = s.Height.Unit == DimensionUnit.Pixels
            ? s.Height.Value
            : intrinsicH + s.Padding.Top + s.Padding.Bottom + (2f * bw);
        return (w, h);
    }

    private sealed class MiniCssCascade
    {
        private sealed class LayerNode(string name)
        {
            public readonly string Name = name;
            public readonly List<LayerNode> Children = [];
            public LayerNode GetOrAdd(string n)
            {
                for (int i = 0; i < Children.Count; i++) if (Children[i].Name == n) return Children[i];
                var c = new LayerNode(n);
                Children.Add(c);
                return c;
            }
        }

        private sealed record Rule(string Sel, string Layer, bool Unlayered, int Order, float? MinW, bool Rt, List<(string P, string V)> Decls);
        public sealed class Computed
        {
            public readonly Dictionary<string, (string Val, string Layer)> Props = new(StringComparer.OrdinalIgnoreCase);
            public string Get(string p) => Props.TryGetValue(p, out var r) ? r.Val : string.Empty;
            public float GetPx(string p) => Get(p).EndsWith("px", StringComparison.OrdinalIgnoreCase) && float.TryParse(Get(p)[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
            public (float Width, float Height) ComputeBoxBounds(float intrinsicW, float intrinsicH)
            {
                float padL = GetPx("padding-left"), padR = GetPx("padding-right");
                float padT = GetPx("padding-top"), padB = GetPx("padding-bottom");
                float bwL = GetPx("border-left-width"), bwR = GetPx("border-right-width");
                float bwT = GetPx("border-top-width"), bwB = GetPx("border-bottom-width");
                float w = GetPx("width");
                float minW = GetPx("min-width");
                float h = GetPx("height");
                float resolvedW = w > 0f ? w : MathF.Max(minW, intrinsicW + padL + padR + bwL + bwR);
                float resolvedH = h > 0f ? h : intrinsicH + padT + padB + bwT + bwB;
                return (resolvedW, resolvedH);
            }
            public StyleOrigin GetOrigin(string p)
            {
                if (!Props.TryGetValue(p, out var r)) return StyleOrigin.VisualDefault;
                string lp = r.Layer;
                if (lp.Contains("ravia-a11y", StringComparison.Ordinal)) return StyleOrigin.Safety;
                if (lp.Contains("ravia-r0", StringComparison.Ordinal) || lp.Contains("ravia-r1", StringComparison.Ordinal) || lp.Contains("ravia-r2", StringComparison.Ordinal) || lp.Contains("ravia-r3", StringComparison.Ordinal) || ((lp.EndsWith(".r0", StringComparison.Ordinal) || lp.EndsWith(".r1", StringComparison.Ordinal) || lp.EndsWith(".r2", StringComparison.Ordinal) || lp.EndsWith(".r3", StringComparison.Ordinal)) && !lp.Contains("orig-", StringComparison.Ordinal))) return StyleOrigin.LocalClass;
                if (lp.Contains("orig-class", StringComparison.Ordinal)) return StyleOrigin.PublicClass;
                if (lp.Contains("orig-variant", StringComparison.Ordinal)) return StyleOrigin.Variant;
                if (lp.Contains("orig-scope", StringComparison.Ordinal)) return StyleOrigin.Scope;
                if (lp.Contains("orig-global", StringComparison.Ordinal)) return StyleOrigin.GlobalBase;
                return StyleOrigin.VisualDefault;
            }
        }

        private readonly LayerNode _root = new(string.Empty);
        private readonly List<Rule> _rules = [];
        private int _order;

        public static MiniCssCascade Parse(params string[] cssList)
        {
            var c = new MiniCssCascade();
            foreach (string css in cssList)
            {
                string clean = Regex.Replace(css, @"/\*[\s\S]*?\*/", string.Empty);
                int pos = 0;
                c.ParseBlock(clean, ref pos, [], null, false);
            }

            return c;
        }

        private void ParseBlock(string css, ref int pos, List<string> stack, float? minW, bool rt)
        {
            while (pos < css.Length)
            {
                while (pos < css.Length && char.IsWhiteSpace(css[pos])) pos++;
                if (pos >= css.Length) break;
                if (css[pos] == '}') { pos++; return; }
                if (css[pos] == '@')
                {
                    int s = pos;
                    while (pos < css.Length && css[pos] != '{' && css[pos] != ';') pos++;
                    string hdr = css.Substring(s, pos - s).Trim();
                    if (pos < css.Length && css[pos] == ';')
                    {
                        pos++;
                        if (hdr.StartsWith("@layer", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (string n in hdr[6..].Split(','))
                            {
                                string t = n.Trim();
                                if (t.Length > 0) Register(stack, t);
                            }
                        }

                        continue;
                    }

                    if (pos < css.Length && css[pos] == '{')
                    {
                        pos++;
                        if (hdr.StartsWith("@layer", StringComparison.OrdinalIgnoreCase))
                        {
                            int added = Push(stack, hdr[6..].Trim());
                            ParseBlock(css, ref pos, stack, minW, rt);
                            stack.RemoveRange(stack.Count - added, added);
                        }
                        else if (hdr.StartsWith("@media", StringComparison.OrdinalIgnoreCase))
                        {
                            Match m = Regex.Match(hdr, @"min-width\s*:\s*([0-9.]+)px", RegexOptions.IgnoreCase);
                            float? nw = m.Success ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : minW;
                            bool nrt = rt || hdr.Contains("prefers-reduced-transparency: reduce", StringComparison.OrdinalIgnoreCase);
                            ParseBlock(css, ref pos, stack, nw, nrt);
                        }
                        else
                        {
                            int d = 1;
                            while (pos < css.Length && d > 0) { if (css[pos] == '{') d++; else if (css[pos] == '}') d--; pos++; }
                        }
                    }

                    continue;
                }

                int ss = pos;
                while (pos < css.Length && css[pos] != '{' && css[pos] != '}') pos++;
                if (pos >= css.Length || css[pos] == '}') { if (pos < css.Length) pos++; return; }
                string sel = css.Substring(ss, pos - ss).Trim();
                pos++;
                int bs = pos;
                int depth = 1;
                while (pos < css.Length && depth > 0) { if (css[pos] == '{') depth++; else if (css[pos] == '}') depth--; pos++; }
                string body = css.Substring(bs, Math.Max(0, pos - bs - 1));
                var decls = new List<(string, string)>();
                foreach (string st in body.Split(';'))
                {
                    int col = st.IndexOf(':');
                    if (col > 0) decls.Add((st[..col].Trim(), st[(col + 1)..].Trim()));
                }

                if (decls.Count > 0)
                {
                    if (stack.Count > 0) Ensure(stack);
                    _rules.Add(new Rule(sel, string.Join(".", stack), stack.Count == 0, _order++, minW, rt, decls));
                }
            }
        }

        private void Register(List<string> stack, string dotted) { LayerNode n = _root; foreach (string s in stack) n = n.GetOrAdd(s); foreach (string s in dotted.Split('.')) if (s.Trim().Length > 0) n = n.GetOrAdd(s.Trim()); }
        private int Push(List<string> stack, string dotted) { LayerNode n = _root; foreach (string s in stack) n = n.GetOrAdd(s); int a = 0; foreach (string s in dotted.Split('.')) { string t = s.Trim(); if (t.Length > 0) { stack.Add(t); n = n.GetOrAdd(t); a++; } } return a; }
        private void Ensure(List<string> stack) { LayerNode n = _root; foreach (string s in stack) n = n.GetOrAdd(s); }

        public Computed Evaluate(string tag, string[] classes, Dictionary<string, string> attrs, string designSystem = "default", bool isDark = true, float viewportWidth = 1024f, bool isRtl = false, bool isHovered = false, bool isFocused = false, bool isActive = false, bool isDisabled = false, bool reducedTransparency = false, bool highContrast = false)
        {
            var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
            int nr = 0;
            void Visit(LayerNode node, string pfx) { foreach (LayerNode ch in node.Children) Visit(ch, pfx.Length == 0 ? ch.Name : pfx + "." + ch.Name); if (pfx.Length > 0) ranks[pfx] = nr++; }
            Visit(_root, string.Empty);
            int unlayeredRank = ranks.Count + 1000;

            var rootVars = new Dictionary<string, (string V, int R, int S, int O)>(StringComparer.OrdinalIgnoreCase);
            var props = new Dictionary<string, (string V, int R, int S, int O, string L)>(StringComparer.OrdinalIgnoreCase);

            bool effectiveRtl = attrs.TryGetValue("dir", out string? explicitDir) &&
                string.Equals(explicitDir, "rtl", StringComparison.OrdinalIgnoreCase);

            foreach (Rule r in _rules)
            {
                if ((r.MinW.HasValue && viewportWidth < r.MinW.Value) || (r.Rt && !reducedTransparency)) continue;
                int rank = r.Unlayered ? unlayeredRank : ranks[r.Layer];
                foreach (string rawSel in r.Sel.Split(','))
                {
                    string sel = rawSel.Trim();
                    if (sel.Length == 0) continue;
                    if (!sel.Contains(' ') && (sel == ":root" || (sel.StartsWith("[", StringComparison.Ordinal) && MatchRoot(sel, designSystem, isDark, reducedTransparency, highContrast))))
                    {
                        foreach ((string p, string v) in r.Decls) if (p.StartsWith("--", StringComparison.Ordinal)) SetBest(rootVars, p, v, rank, 10, r.Order);
                    }

                    if (MatchElem(sel, tag, classes, attrs, designSystem, isDark, effectiveRtl, isHovered, isFocused, isActive, isDisabled, reducedTransparency, highContrast, out int spec))
                    {
                        foreach ((string p, string v) in r.Decls) Expand(props, p, v, rank, spec, r.Order, r.Layer, effectiveRtl);
                    }
                }
            }

            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in rootVars) vars[kv.Key] = kv.Value.V;
            foreach (var kv in props) if (kv.Key.StartsWith("--", StringComparison.Ordinal)) { if (kv.Value.V == "initial") vars.Remove(kv.Key); else vars[kv.Key] = kv.Value.V; }
            var res = new Computed();
            foreach (var kv in props) if (!kv.Key.StartsWith("--", StringComparison.Ordinal)) res.Props[kv.Key] = (ResolveVars(kv.Value.V, vars, 0), kv.Value.L);
            return res;
        }

        private static bool MatchRoot(string c, string sys, bool dark, bool rt, bool hc)
        {
            int i = 0;
            while (i < c.Length)
            {
                if (c[i] != '[') return false;
                int e = c.IndexOf(']', i);
                if (e < 0) return false;
                string ex = c.Substring(i + 1, e - i - 1);
                int eq = ex.IndexOf('=');
                if (eq <= 0) return false;
                string k = ex[..eq].Trim(), v = ex[(eq + 1)..].Trim().Trim('"');
                bool ok = k switch
                {
                    "data-ravia-system" => sys == v,
                    "data-ravia-theme" => (dark ? "dark" : "light") == v,
                    "data-ravia-reduced-transparency" => rt && v == "1",
                    "data-ravia-high-contrast" => hc && v == "1",
                    _ => false,
                };
                if (!ok) return false;
                i = e + 1;
            }

            return true;
        }

        private static bool MatchElem(string sel, string tag, string[] classes, Dictionary<string, string> attrs, string sys, bool dark, bool rtl, bool hover, bool focus, bool active, bool disabled, bool rt, bool hc, out int spec)
        {
            spec = 0;
            if (sel is "*" or "::before" or "::after") return true;
            string[] parts = sel.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                if (!MatchRoot(parts[0], sys, dark, rt, hc)) return false;
                spec += 10;
                return MatchCompound(parts[1], tag, classes, attrs, rtl, hover, focus, active, disabled, ref spec);
            }

            return parts.Length == 1 && MatchCompound(parts[0], tag, classes, attrs, rtl, hover, focus, active, disabled, ref spec);
        }

        private static bool MatchCompound(string c, string tag, string[] classes, Dictionary<string, string> attrs, bool rtl, bool hover, bool focus, bool active, bool disabled, ref int spec)
        {
            int i = 0;
            while (i < c.Length)
            {
                if (c[i] == '.')
                {
                    i++;
                    string cls = ReadIdent(c, ref i);
                    if (!classes.Contains(cls, StringComparer.Ordinal)) return false;
                    spec += 10;
                }
                else if (c[i] == '[')
                {
                    int e = c.IndexOf(']', i);
                    if (e < 0) return false;
                    string ex = c.Substring(i + 1, e - i - 1);
                    int eq = ex.IndexOf('=');
                    string k = eq > 0 ? ex[..eq].Trim() : ex.Trim();
                    string v = eq > 0 ? ex[(eq + 1)..].Trim().Trim('"') : string.Empty;
                    if (!attrs.TryGetValue(k, out string? av) || (eq > 0 && av != v)) return false;
                    spec += 10;
                    i = e + 1;
                }
                else if (c[i] == ':')
                {
                    if (c.AsSpan(i).StartsWith(":where(", StringComparison.Ordinal))
                    {
                        int cl = FindParen(c, i + 6);
                        string inner = c.Substring(i + 7, cl - (i + 7)).Trim();
                        if (inner is ":dir(ltr)" or ":dir(rtl)")
                        {
                            if ((inner == ":dir(rtl)") != rtl) return false;
                        }
                        else
                        {
                            // `:where` adds no specificity, but its content must still match.
                            int ignored = 0;
                            if (!MatchCompound(inner, tag, classes, attrs, rtl, hover, focus, active, disabled, ref ignored)) return false;
                        }

                        i = cl + 1;
                    }
                    else if (c.AsSpan(i).StartsWith(":not(", StringComparison.Ordinal))
                    {
                        int cl = FindParen(c, i + 4);
                        string inner = c.Substring(i + 5, cl - (i + 5)).Trim();
                        int tmp = 0;
                        if (MatchCompound(inner, tag, classes, attrs, rtl, hover, focus, active, disabled, ref tmp)) return false;
                        spec += tmp;
                        i = cl + 1;
                    }
                    else
                    {
                        i++;
                        string ps = ReadIdent(c, ref i);
                        bool ok = ps switch
                        {
                            "hover" => hover,
                            "focus" or "focus-visible" => focus,
                            "active" => active,
                            "disabled" => disabled,
                            _ => false,
                        };
                        if (!ok) return false;
                        spec += 10;
                    }
                }
                else if (char.IsLetter(c[i]))
                {
                    string t = ReadIdent(c, ref i);
                    if (!string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return false;
                    spec += 1;
                }
                else return false;
            }

            return true;
        }

        private static void Expand(Dictionary<string, (string V, int R, int S, int O, string L)> m, string p, string v, int r, int s, int o, string l, bool rtl)
        {
            if (p == "padding")
            {
                string[] ps = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                (string t, string ri, string b, string le) = ps.Length switch { 1 => (ps[0], ps[0], ps[0], ps[0]), 2 => (ps[0], ps[1], ps[0], ps[1]), >= 4 => (ps[0], ps[1], ps[2], ps[3]), _ => ("0px", "0px", "0px", "0px") };
                SetElem(m, "padding-top", t, r, s, o, l); SetElem(m, "padding-right", ri, r, s, o, l); SetElem(m, "padding-bottom", b, r, s, o, l); SetElem(m, "padding-left", le, r, s, o, l);
            }
            else if (p == "border-width")
            {
                string[] ps = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                (string t, string ri, string b, string le) = ps.Length switch { 1 => (ps[0], ps[0], ps[0], ps[0]), 2 => (ps[0], ps[1], ps[0], ps[1]), >= 4 => (ps[0], ps[1], ps[2], ps[3]), _ => ("0px", "0px", "0px", "0px") };
                SetElem(m, "border-top-width", t, r, s, o, l); SetElem(m, "border-right-width", ri, r, s, o, l); SetElem(m, "border-bottom-width", b, r, s, o, l); SetElem(m, "border-left-width", le, r, s, o, l);
            }
            else if (p == "border-radius")
            {
                string[] ps = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                (string tl, string tr, string br, string bl) = ps.Length switch { 1 => (ps[0], ps[0], ps[0], ps[0]), 2 => (ps[0], ps[1], ps[0], ps[1]), >= 4 => (ps[0], ps[1], ps[2], ps[3]), _ => ("0px", "0px", "0px", "0px") };
                SetElem(m, "border-top-left-radius", tl, r, s, o, l); SetElem(m, "border-top-right-radius", tr, r, s, o, l); SetElem(m, "border-bottom-right-radius", br, r, s, o, l); SetElem(m, "border-bottom-left-radius", bl, r, s, o, l);
            }
            else if (p == "padding-inline-start") SetElem(m, rtl ? "padding-right" : "padding-left", v, r, s, o, l);
            else if (p == "padding-inline-end") SetElem(m, rtl ? "padding-left" : "padding-right", v, r, s, o, l);
            else SetElem(m, p, v, r, s, o, l);
        }

        private static void SetBest(Dictionary<string, (string V, int R, int S, int O)> m, string k, string v, int r, int s, int o) { if (!m.TryGetValue(k, out var e) || r > e.R || (r == e.R && (s > e.S || (s == e.S && o >= e.O)))) m[k] = (v, r, s, o); }
        private static void SetElem(Dictionary<string, (string V, int R, int S, int O, string L)> m, string k, string v, int r, int s, int o, string l) { if (!m.TryGetValue(k, out var e) || r > e.R || (r == e.R && (s > e.S || (s == e.S && o >= e.O)))) m[k] = (v, r, s, o, l); }
        private static string ReadIdent(string s, ref int i) { var sb = new StringBuilder(); while (i < s.Length) { if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1]); i += 2; } else if (char.IsLetterOrDigit(s[i]) || s[i] == '-' || s[i] == '_') sb.Append(s[i++]); else break; } return sb.ToString(); }
        private static int FindParen(string s, int open) { int d = 1; for (int i = open + 1; i < s.Length; i++) { if (s[i] == '(') d++; else if (s[i] == ')' && --d == 0) return i; } return s.Length - 1; }
        private static string ResolveVars(string v, Dictionary<string, string> vars, int d)
        {
            if (d > 8 || !v.Contains("var(", StringComparison.Ordinal)) return v;
            var sb = new StringBuilder();
            int i = 0;
            while (i < v.Length)
            {
                int idx = v.IndexOf("var(", i, StringComparison.Ordinal);
                if (idx < 0) { sb.Append(v, i, v.Length - i); break; }
                sb.Append(v, i, idx - i);
                int cl = FindParen(v, idx + 3);
                string inner = v.Substring(idx + 4, cl - (idx + 4));
                int comma = inner.IndexOf(',');
                string vn = (comma >= 0 ? inner[..comma] : inner).Trim();
                string? fb = comma >= 0 ? inner[(comma + 1)..].Trim() : null;
                if (vars.TryGetValue(vn, out string? fv) && fv != "initial") sb.Append(ResolveVars(fv, vars, d + 1));
                else if (fb is not null) sb.Append(ResolveVars(fb, vars, d + 1));
                else sb.Append("var(").Append(vn).Append(')');
                i = cl + 1;
            }

            return sb.ToString();
        }
    }
}
