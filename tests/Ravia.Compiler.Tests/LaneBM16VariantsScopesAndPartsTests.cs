using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave <c>9C</c> Slice <c>B9c</c> (<c>M16e.1</c> — Variants, Scopes, <c>Unstyled</c>, &amp;
/// Declared Parts) blocking Must-Fail verification (<c>B9c-MF1</c>–<c>B9c-MF8</c>).
/// </summary>
public sealed partial class LaneBM16VariantsScopesAndPartsTests
{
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

    private sealed class ProjectOptionsProvider(
        string rootNamespace,
        string? projectDir,
        bool emitWeb = false) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = BuildOptions(rootNamespace, projectDir, emitWeb);

        private static AnalyzerConfigOptions BuildOptions(string rootNamespace, string? projectDir, bool emitWeb)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
                ["build_property.RaviaEmitWeb"] = emitWeb ? "true" : "false",
            };
            if (projectDir is not null)
            {
                dict["build_property.ProjectDir"] = projectDir;
            }

            return new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private sealed class CollectibleAssemblyContext(Dictionary<string, byte[]>? extraAssemblies = null)
        : AssemblyLoadContext(isCollectible: true)
    {
        private readonly Dictionary<string, byte[]> _extraAssemblies =
            extraAssemblies ?? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is not null && _extraAssemblies.TryGetValue(assemblyName.Name, out byte[]? bytes))
            {
                using var ms = new MemoryStream(bytes);
                return LoadFromStream(ms);
            }

            return null;
        }
    }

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
        .surface { border-width: 1px; border-radius: var(--radius-control); }
        Button { @apply px-4 py-2; text-color: var(--color-content); }
        Button.primary { background: var(--color-brand); }
        Text { font-size: var(--font-size-body); }
        Acme/Button { @apply px-4 py-2; background: #F4F4F5FF; }
        Acme/Button.primary { background: var(--color-brand); }
        Acme/Meter { width: 120px; @part fill { background: var(--color-brand); } }
        @scope editor {
            Button { padding: 6px 12px; }
            Acme/Button { padding: 6px 12px; }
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
            @apply glass px-4 py-2 rounded-xl;
            min-width: 96px;
            text-color: var(--color-content);
            @apply hover:bg-brand/80;
        }
        Button.primary { background: var(--color-brand); }
        Text { font-size: var(--font-size-body); }
        Acme/Button { @apply glass px-4 py-2; }
        Acme/Button.primary { background: var(--color-brand); }
        Acme/Meter { width: 120px; @part fill { background: var(--color-brand); } }
        @scope editor {
            Button { padding: 4px 8px; }
            Button.primary { @apply focus:bg-accent; }
            Acme/Button { padding: 4px 8px; }
        }
        """;

    private const string OracleCompactCss = """
        @theme { --spacing-control: 4px; }
        .surface { border-width: 0px; }
        Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }
        Button.primary { background: var(--color-brand); }
        Text { font-size: 13px; }
        Acme/Button { padding: 4px 8px; }
        Acme/Button.primary { background: var(--color-brand); }
        Acme/Meter { width: 100px; @part fill { background: var(--color-brand); } }
        @scope editor {
            Button { padding: 2px 6px; }
            Acme/Button { padding: 2px 6px; }
        }
        """;

    private const string PrebuiltAcmeLibrarySource = """
        using Ravia;

        [assembly: RaviaStyleLibraryAlias("Acme")]

        namespace Acme.Controls;

        [RaviaStyleTarget("Button")]
        public sealed class Button : RaviaComponent
        {
            public static readonly StyleTargetId TargetId = StyleTargetId.ForQualified("Acme/Button");
            public override StyleTargetId StyleTarget => TargetId;

            [Parameter] public string Label { get; set; } = "Acme";
            [Parameter] public StyleVariantId StyleVariant { get; set; }
            [Parameter] public StyleClassId PublicClass { get; set; }
            [Parameter] public bool Unstyled { get; set; }
            [Parameter] public StyleOverride Style { get; set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(variant: StyleVariant, unstyled: Unstyled);
                StyleOverride defaults = StyleOverride.Empty
                    .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
                    .WithBorderWidth(1f);
                StyleOverride local = Style;
                StyleOverride resolved = ctx.ResolveRoot(in defaults, in local, PublicClass);
                Ravia.Style structural = Ravia.Style.Default with
                {
                    Direction = FlexDirection.Row,
                    Padding = Edges.Symmetric(6f, 12f),
                };
                Ravia.Style finalStyle = b.BuildStyle(in structural, in resolved);
                uint idx = b.OpenButton(in finalStyle, b.OwnerId.Value, 1u);
                b.ApplyStyleChannels(idx, in resolved);
                _ = b.Text(Ravia.Style.Default, $"{Label}", stableKey: 2u);
                b.CloseButton();
            }
        }

        [RaviaStyleTarget("Meter")]
        [RaviaStylePart("fill")]
        public sealed class Meter : RaviaComponent
        {
            public static readonly StyleTargetId TargetId = StyleTargetId.ForQualified("Acme/Meter");
            public static readonly StylePartId FillPart = StylePartId.FromName("fill");
            public override StyleTargetId StyleTarget => TargetId;

            [Parameter] public float Value { get; set; } = 0.5f;
            [Parameter] public bool Unstyled { get; set; }
            [Parameter] public StyleOverride Style { get; set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(unstyled: Unstyled);
                StyleOverride rootDefaults = StyleOverride.Empty.WithWidth(Dimension.Px(120f));
                StyleOverride local = Style;
                StyleOverride rootRes = ctx.ResolveRoot(in rootDefaults, in local);
                Ravia.Style rootStyle = b.BuildStyle(Ravia.Style.Default with { Direction = FlexDirection.Row }, in rootRes);
                uint rootIdx = b.OpenRow(in rootStyle, b.OwnerId.Value, 1u);
                b.ApplyStyleChannels(rootIdx, in rootRes);

                StyleOverride fillDefaults = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentMuted));
                StyleOverride fillRes = ctx.ResolvePart(FillPart, in fillDefaults, StyleOverride.None);
                Ravia.Style fillStyle = b.BuildStyle(Ravia.Style.Default with { Width = Dimension.Percent(Value * 100f) }, in fillRes);
                uint fillIdx = b.OpenBox(in fillStyle, b.OwnerId.Value, 2u);
                b.ApplyStyleChannels(fillIdx, in fillRes);
                b.CloseBox();
                b.CloseRow();
            }
        }
        """;

    private static CSharpParseOptions CreateParseOptions(bool isDebug = true) =>
        CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithPreprocessorSymbols(isDebug ? new[] { "DEBUG" } : Array.Empty<string>());

    private static CSharpCompilation CreateStrictCompilation(
        string assemblyName,
        string[] csharpSources,
        IEnumerable<MetadataReference>? extraRefs = null,
        bool isDebug = true)
    {
        CSharpParseOptions parseOpts = CreateParseOptions(isDebug);
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation([]);
        var trees = new List<SyntaxTree>(csharpSources.Length);
        for (int i = 0; i < csharpSources.Length; i++)
        {
            trees.Add(CSharpSyntaxTree.ParseText(csharpSources[i], parseOpts, path: $"/app/Src{i}.cs"));
        }

        IEnumerable<MetadataReference> refs = extraRefs is null
            ? baseComp.References
            : baseComp.References.Concat(extraRefs);

        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            generalDiagnosticOption: ReportDiagnostic.Error,
            specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
            {
                ["CS1591"] = ReportDiagnostic.Suppress,
                ["CS1701"] = ReportDiagnostic.Suppress,
                ["CS1702"] = ReportDiagnostic.Suppress,
            });

        return CSharpCompilation.Create(assemblyName, trees, refs, options);
    }

    private static (CSharpCompilation Updated, ImmutableArray<SyntaxTree> GeneratedTrees, ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompileDiagnostics) CompileWithGenerators(
        string assemblyName,
        string rootNamespace,
        string[] csharpSources,
        (string Path, string Content)[] additionalFiles,
        IEnumerable<MetadataReference>? extraRefs = null,
        bool isDebug = true,
        bool emitWeb = false,
        StyleHashFunc? hashFunc = null)
    {
        CSharpParseOptions parseOpts = CreateParseOptions(isDebug);
        CSharpCompilation comp = CreateStrictCompilation(assemblyName, csharpSources, extraRefs, isDebug);
        ISourceGenerator[] generators =
        [
            new RaviaRazorGenerator().AsSourceGenerator(),
            new RaviaStylesheetGenerator(hashFunc).AsSourceGenerator(),
        ];

        AdditionalText[] additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: generators,
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider(rootNamespace, "/app", emitWeb),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        var updated = (CSharpCompilation)updatedComp;
        ImmutableArray<Diagnostic> compDiags = updated.GetDiagnostics();
        return (updated, driver.GetRunResult().GeneratedTrees, genDiags, compDiags);
    }

    private static byte[] EmitAssemblyBytes(CSharpCompilation compilation)
    {
        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        return ms.ToArray();
    }

    private static (byte[] DllBytes, MetadataReference Reference, ImmutableArray<SyntaxTree> Trees) BuildPrebuiltLibrary(
        string assemblyName,
        string source)
    {
        (CSharpCompilation updated, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(assemblyName, assemblyName, [source], []);
        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);
        byte[] bytes = EmitAssemblyBytes(updated);
        return (bytes, MetadataReference.CreateFromImage(bytes), trees);
    }

    private static int FindNodeByTestId(ComponentHost host, FrameArena arena, string testId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (host.AccessibilityMetadata.TryGetTestIdForNode((uint)i, out string? found) &&
                string.Equals(found, testId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool HasBackdropGlass(FrameArena arena, int nodeIdx) =>
        arena.TryGetNodeEffect((uint)nodeIdx, out NodeEffectExt fx) && fx.FxDescriptorCount > 0;

    private static bool HasInnerShadow(FrameArena arena, int nodeIdx) =>
        arena.TryGetNodeEffect((uint)nodeIdx, out NodeEffectExt fx) && fx.InnerShadowCount > 0;

    [Fact]
    public void B9c_MF1_OracleEndToEndVariantsScopesResetsHoverFocusAndSystemSwitch()
    {
        (byte[] acmeBytes, MetadataReference acmeRef, _) = BuildPrebuiltLibrary("AcmeLibMf1", PrebuiltAcmeLibrarySource);

        const string viewSrc = """
            <Col Class="text-danger">
                <Button TestId="cancel">Cancel</Button>
                <Button TestId="explicit-text-btn"><Text TestId="inner-text">Inner</Text></Button>
                <Button Variant="primary" TestId="save">Save</Button>
                <Button Class="px-5" TestId="settings">Settings</Button>
                <Button Class="backdrop-glass-none border-0" TestId="noglass">NoGlass</Button>
                <Button Class="backdrop-glass-none border-0 shadow-inner-none" TestId="noinner">NoInner</Button>
                <StyleScope Name="editor">
                    <Button Variant="primary" Class="px-5" TestId="apply">Apply</Button>
                    <Button Style="@DynamicPad" TestId="dynscoped">Dyn</Button>
                </StyleScope>
                <Text TestId="bodytext">Body</Text>
            </Col>
            @code {
                public StyleOverride DynamicPad { get; set; } = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x112233FFu));
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf1OracleApp",
                "Mf1App",
                [],
                [
                    ("/app/ravia.theme.css", OracleThemeCss),
                    ("/app/Styles/Default.ravia.css", OracleDefaultCss),
                    ("/app/Styles/Glass.ravia.css", OracleGlassCss),
                    ("/app/Styles/Compact.ravia.css", OracleCompactCss),
                    ("/app/OracleView.ravia", viewSrc),
                ],
                extraRefs: [acmeRef]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] appBytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext(new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { ["AcmeLibMf1"] = acmeBytes });
        try
        {
            using var ms = new MemoryStream(appBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type providersType = asm.GetType("Mf1App.RaviaStyleProviders")!;
            Type tokensType = asm.GetType("Mf1App.RaviaThemeTokens")!;
            var glassProvider = (IStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compactProvider = (IStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var brandColor = (ColorToken)tokensType.GetProperty("Brand")!.GetValue(null)!;
            var contentColor = (ColorToken)tokensType.GetProperty("Content")!.GetValue(null)!;

            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf1App.OracleView")!)!;
            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;

            // 1. Glass at rest
            host.AttachStyleProvider(glassProvider);
            host.BeginRenderFrame();
            FrameBuilder fbGlass = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fbGlass, rootId);
            host.PruneUnvisitedChildren();

            int cancelIdx = FindNodeByTestId(host, arena, "cancel");
            int innerTextIdx = FindNodeByTestId(host, arena, "inner-text");
            int saveIdx = FindNodeByTestId(host, arena, "save");
            int settingsIdx = FindNodeByTestId(host, arena, "settings");
            int applyIdx = FindNodeByTestId(host, arena, "apply");
            int noGlassIdx = FindNodeByTestId(host, arena, "noglass");
            int noInnerIdx = FindNodeByTestId(host, arena, "noinner");
            int dynScopedIdx = FindNodeByTestId(host, arena, "dynscoped");
            int bodyTextIdx = FindNodeByTestId(host, arena, "bodytext");

            Assert.True(cancelIdx >= 0 && innerTextIdx >= 0 && saveIdx >= 0 && settingsIdx >= 0 && applyIdx >= 0);

            // Cancel: Glass px-4 (16) / py-2 (8), translucent bg, content text-color (NOT ancestor text-danger!), min-width 96, glass+innerShadow ON.
            ElementNode cancelNode = arena.ActiveNodes[cancelIdx];
            Assert.Equal(new Edges(8f, 16f, 8f, 16f), cancelNode.Style.Padding);
            Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), cancelNode.Style.Background);
            Assert.Equal(contentColor, cancelNode.Style.TextColor);
            Assert.Equal(Dimension.Px(96f), cancelNode.Style.MinWidth);
            Assert.True(HasBackdropGlass(arena, cancelIdx));
            Assert.True(HasInnerShadow(arena, cancelIdx));

            // Bare text child inside <Button>Cancel</Button> inherits Button's resolved text-color;
            // explicit <Text> inside <Button> resolves Text { font-size: 14px; } on top of inherited Button typography!
            uint bareCancelChildIdx = cancelNode.FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, bareCancelChildIdx);
            Assert.Equal(ElementKind.Text, arena.ActiveNodes[(int)bareCancelChildIdx].Kind);
            Assert.Equal(contentColor, arena.ActiveNodes[(int)bareCancelChildIdx].Style.TextColor);
            Assert.Equal(14f, arena.ActiveNodes[innerTextIdx].Style.FontSize);
            Assert.Equal(contentColor, arena.ActiveNodes[innerTextIdx].Style.TextColor);

            // Save: Glass px-4/py-2, brand bg.
            Assert.Equal(new Edges(8f, 16f, 8f, 16f), arena.ActiveNodes[saveIdx].Style.Padding);
            Assert.Equal(brandColor, arena.ActiveNodes[saveIdx].Style.Background);

            // Settings: local px-5 (20) overrides H only; V stays 8!
            Assert.Equal(new Edges(8f, 20f, 8f, 20f), arena.ActiveNodes[settingsIdx].Style.Padding);
            Assert.True(HasBackdropGlass(arena, settingsIdx));

            // Apply: @scope editor (4/8) + Variant="primary" (brand) + Class="px-5" (H=20, V=4!).
            Assert.Equal(new Edges(4f, 20f, 4f, 20f), arena.ActiveNodes[applyIdx].Style.Padding);
            Assert.Equal(brandColor, arena.ActiveNodes[applyIdx].Style.Background);
            Assert.True(HasBackdropGlass(arena, applyIdx));

            // NoGlass: backdrop-glass-none border-0 clears glass & border, KEEPS inner shadow.
            Assert.Equal(0f, arena.ActiveNodes[noGlassIdx].Style.BorderWidth);
            Assert.False(HasBackdropGlass(arena, noGlassIdx));
            Assert.True(HasInnerShadow(arena, noGlassIdx));

            // NoInner: shadow-inner-none clears inner shadow too.
            Assert.False(HasBackdropGlass(arena, noInnerIdx));
            Assert.False(HasInnerShadow(arena, noInnerIdx));

            // Dynamic Style="@DynamicPad" inside @scope editor: keeps editor padding (4/8) + applies dynamic bg.
            Assert.Equal(new Edges(4f, 8f, 4f, 8f), arena.ActiveNodes[dynScopedIdx].Style.Padding);
            Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), arena.ActiveNodes[dynScopedIdx].Style.Background);

            // Text target: font-size 14px in Glass.
            Assert.Equal(14f, arena.ActiveNodes[bodyTextIdx].Style.FontSize);

            // 2. Hover Cancel & Focus Apply under Glass (scoped variant focus: suppresses default focus ring!).
            uint cancelKey = cancelNode.StableKey;
            uint applyKey = arena.ActiveNodes[applyIdx].StableKey;
            var interactiveSnap = new InteractionSnapshot(
                hoveredComponentId: rootId.Value,
                hoveredStableKey: cancelKey,
                focusedComponentId: rootId.Value,
                focusedStableKey: applyKey,
                isKeyboardFocus: true);
            host.BeginRenderFrame();
            FrameBuilder fbInter = arena.BeginFrame(800f, 600f, 1f, in interactiveSnap, host);
            host.RenderRoot(ref fbInter, rootId);
            host.PruneUnvisitedChildren();

            int hoverCancelIdx = FindNodeByTestId(host, arena, "cancel");
            int focusApplyIdx = FindNodeByTestId(host, arena, "apply");
            Assert.NotEqual(ColorToken.FromHexRgba(0xFFFFFF20u), arena.ActiveNodes[hoverCancelIdx].Style.Background);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[focusApplyIdx].Style.Background);
            // Scoped variant Button.primary has focus:bg-accent -> default focus ring (ShadowColor) must be suppressed!
            Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[focusApplyIdx].Style.ShadowColor);

            // 2b. Hover dynscoped (Style="@DynamicPad"): active hover:bg-brand/80 MUST beat pre-state DynamicPad.Background!
            uint dynKey = arena.ActiveNodes[FindNodeByTestId(host, arena, "dynscoped")].StableKey;
            var hoverDynSnap = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: dynKey);
            host.BeginRenderFrame();
            FrameBuilder fbHoverDyn = arena.BeginFrame(800f, 600f, 1f, in hoverDynSnap, host);
            host.RenderRoot(ref fbHoverDyn, rootId);
            host.PruneUnvisitedChildren();
            int hoverDynIdx = FindNodeByTestId(host, arena, "dynscoped");
            Assert.Equal(new Edges(4f, 8f, 4f, 8f), arena.ActiveNodes[hoverDynIdx].Style.Padding);
            Assert.NotEqual(ColorToken.FromHexRgba(0x112233FFu), arena.ActiveNodes[hoverDynIdx].Style.Background);

            // 3. Switch Glass -> Compact without remounting!
            host.AttachStyleProvider(compactProvider);
            host.BeginRenderFrame();
            FrameBuilder fbCompact = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fbCompact, rootId);
            host.PruneUnvisitedChildren();

            int cCancel = FindNodeByTestId(host, arena, "cancel");
            int cSettings = FindNodeByTestId(host, arena, "settings");
            int cApply = FindNodeByTestId(host, arena, "apply");
            int cBodyText = FindNodeByTestId(host, arena, "bodytext");

            Assert.Equal(new Edges(4f, 8f, 4f, 8f), arena.ActiveNodes[cCancel].Style.Padding);
            Assert.Equal(Dimension.Px(120f), arena.ActiveNodes[cCancel].Style.Width);
            Assert.Equal(Dimension.Auto, arena.ActiveNodes[cCancel].Style.MinWidth);
            Assert.False(HasBackdropGlass(arena, cCancel));
            Assert.Equal(new Edges(4f, 20f, 4f, 20f), arena.ActiveNodes[cSettings].Style.Padding);
            Assert.Equal(new Edges(2f, 20f, 2f, 20f), arena.ActiveNodes[cApply].Style.Padding);
            Assert.Equal(brandColor, arena.ActiveNodes[cApply].Style.Background);
            Assert.Equal(13f, arena.ActiveNodes[cBodyText].Style.FontSize);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9c_MF2_NestedStyleScopeExceptionRollbackFragmentsOverlaysAndStylesheetLessScope()
    {
        const string defCss = """
            Button { padding: 10px 10px; }
            @scope outer { Button { padding: 6px 12px; } }
            @scope inner { Button { padding: 2px 4px; } }
            """;

        const string helperCs = """
            using System;
            using Ravia;

            namespace Mf2App;

            public sealed class SlotCard : RaviaComponent
            {
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b) => ChildContent.Invoke(ref b);
            }

            public sealed class ThrowBoundary : RaviaComponent
            {
                public bool Caught { get; private set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    try
                    {
                        ChildContent.Invoke(ref b);
                    }
                    catch (InvalidOperationException)
                    {
                        Caught = true;
                    }
                }
            }

            public sealed class Bomb : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b)
                {
                    throw new InvalidOperationException("boom");
                }
            }
            """;

        const string viewSrc = """
            <Col>
                <StyleScope Name="outer">
                    <Button TestId="outer-btn" OnClick="OnParentClick">Outer</Button>
                    <StyleScope Name="inner">
                        <Button TestId="inner-btn">Inner</Button>
                    </StyleScope>
                    <SlotCard>
                        <Button TestId="frag-btn">Frag</Button>
                    </SlotCard>
                    <Popover Open="true">
                        <Button TestId="pop-btn">Pop</Button>
                    </Popover>
                    <ThrowBoundary>
                        <StyleScope Name="inner">
                            <Bomb />
                        </StyleScope>
                    </ThrowBoundary>
                    <Button TestId="after-throw-outer">AfterThrowOuter</Button>
                </StyleScope>
                <Ravia.StyleScope Name="inner">
                    <ChildContent>
                        <Button TestId="qualified-inner">Qual</Button>
                    </ChildContent>
                </Ravia.StyleScope>
                <Button TestId="outside-btn">Outside</Button>
            </Col>
            @code {
                public int ClickCount { get; private set; }
                private void OnParentClick() => ClickCount++;
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf2ScopeApp",
                "Mf2App",
                [helperCs],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/ScopeView.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] appBytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(appBytes);
            Assembly asm = alc.LoadFromStream(ms);
            var defProvider = (IStyleProvider)asm.GetType("Mf2App.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf2App.ScopeView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(defProvider);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;

            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            Assert.Equal(new Edges(6f, 12f, 6f, 12f), arena.ActiveNodes[FindNodeByTestId(host, arena, "outer-btn")].Style.Padding);
            Assert.Equal(new Edges(2f, 4f, 2f, 4f), arena.ActiveNodes[FindNodeByTestId(host, arena, "inner-btn")].Style.Padding);
            Assert.Equal(new Edges(6f, 12f, 6f, 12f), arena.ActiveNodes[FindNodeByTestId(host, arena, "frag-btn")].Style.Padding);
            Assert.Equal(new Edges(6f, 12f, 6f, 12f), arena.ActiveNodes[FindNodeByTestId(host, arena, "pop-btn")].Style.Padding);
            // After throwing inside inner scope, outer scope is cleanly restored!
            Assert.Equal(new Edges(6f, 12f, 6f, 12f), arena.ActiveNodes[FindNodeByTestId(host, arena, "after-throw-outer")].Style.Padding);
            // Qualified <Ravia.StyleScope> with <ChildContent> unwraps lexically!
            Assert.Equal(new Edges(2f, 4f, 2f, 4f), arena.ActiveNodes[FindNodeByTestId(host, arena, "qualified-inner")].Style.Padding);
            // Outside sibling gets unscoped base padding (10/10)!
            Assert.Equal(new Edges(10f, 10f, 10f, 10f), arena.ActiveNodes[FindNodeByTestId(host, arena, "outside-btn")].Style.Padding);

            // OwnerId callback dispatch preserved inside <StyleScope>!
            ElementNode outerBtn = arena.ActiveNodes[FindNodeByTestId(host, arena, "outer-btn")];
            Assert.Equal(rootId.Value, outerBtn.ComponentId);
            host.DispatchEvent(new ComponentId(outerBtn.ComponentId), outerBtn.EventSlotId, new UiEvent(UiEventKind.Click, outerBtn.ComponentId, outerBtn.StableKey));
            Assert.Equal(1, (int)view.GetType().GetProperty("ClickCount")!.GetValue(view)!);
        }
        finally
        {
            alc.Unload();
        }

        // Also verify stylesheet-less .ravia view with <StyleScope Name="editor"><Button>Apply</Button></StyleScope>
        // wired to a runtime IStyleProvider (Critical #1 fix).
        const string libViewSrc = """
            <StyleScope Name="editor">
                <Button TestId="lib-btn">Apply</Button>
            </StyleScope>
            """;

        (CSharpCompilation libComp, _, ImmutableArray<Diagnostic> libGenDiags, ImmutableArray<Diagnostic> libCompDiags) =
            CompileWithGenerators("Mf2NoCssScopeApp", "Mf2NoCss", [], [("/app/LibView.ravia", libViewSrc)]);
        Assert.Empty(libGenDiags);
        Assert.DoesNotContain(libCompDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] libBytes = EmitAssemblyBytes(libComp);
        var libAlc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(libBytes);
            Assembly asm = libAlc.LoadFromStream(ms);
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf2NoCss.LibView")!)!;

            var runtimeProvider = ImmutableStyleProvider.Create(
                DesignSystemId.FromName("Runtime"),
                "Runtime",
                rules:
                [
                    new StyleRuleEntry(
                        new StyleRuleLookupKey(StyleTargetId.ForPrimitive("Button"), Scope: StyleScopeId.FromName("editor")),
                        StyleOverride.Empty.WithPadding(Edges.Symmetric(3f, 7f))),
                ]);

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(runtimeProvider);
            ComponentId id = host.MountRoot(view);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, id);
            host.PruneUnvisitedChildren();

            int btnIdx = FindNodeByTestId(host, arena, "lib-btn");
            // Zero wrapper visual nodes emitted for <StyleScope>: root node 0 is directly the <Button>, plus 1 bare text child!
            Assert.Equal(0, btnIdx);
            Assert.Equal(2, arena.ActiveNodes.Length);
            Assert.Equal(new Edges(3f, 7f, 3f, 7f), arena.ActiveNodes[btnIdx].Style.Padding);
        }
        finally
        {
            libAlc.Unload();
        }
    }

    [Fact]
    public void B9c_MF3_UnstyledOptOutAndRav098ConflictDiagnostics()
    {
        (byte[] acmeBytes, MetadataReference acmeRef, _) = BuildPrebuiltLibrary("AcmeLibMf3", PrebuiltAcmeLibrarySource);

        // 1. Positive runtime Unstyled checks (primitive + Unstyled with public class + Acme/Button Unstyled).
        const string okView = """
            @using Acme.Controls
            <Col>
                <StyleScope Name="editor">
                    <Button Unstyled="true" Class="px-5" TestId="raw-btn">Raw</Button>
                    <Button Unstyled="true" Class="surface px-5" TestId="raw-surf">RawSurf</Button>
                    <Acme.Controls.Button Unstyled="true" Class="px-5" Label="RawAcme" />
                </StyleScope>
            </Col>
            """;

        const string glassWithBaseFocusCss = OracleGlassCss + "\nButton { @apply focus:bg-brand; }\n";
        (CSharpCompilation okComp, _, ImmutableArray<Diagnostic> okGenDiags, ImmutableArray<Diagnostic> okCompDiags) =
            CompileWithGenerators(
                "Mf3OkApp",
                "Mf3Ok",
                [],
                [
                    ("/app/ravia.theme.css", OracleThemeCss),
                    ("/app/Styles/Default.ravia.css", OracleDefaultCss),
                    ("/app/Styles/Glass.ravia.css", glassWithBaseFocusCss),
                    ("/app/OkView.ravia", okView),
                ],
                extraRefs: [acmeRef]);

        Assert.Empty(okGenDiags);
        Assert.DoesNotContain(okCompDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] okBytes = EmitAssemblyBytes(okComp);
        var alc = new CollectibleAssemblyContext(new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { ["AcmeLibMf3"] = acmeBytes });
        try
        {
            using var ms = new MemoryStream(okBytes);
            Assembly asm = alc.LoadFromStream(ms);
            var glassProvider = (IStyleProvider)asm.GetType("Mf3Ok.RaviaStyleProviders")!.GetProperty("Glass")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf3Ok.OkView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(glassProvider);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;

            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            int rawIdx = FindNodeByTestId(host, arena, "raw-btn");
            ElementNode rawNode = arena.ActiveNodes[rawIdx];
            Assert.Equal(FlexDirection.Row, rawNode.Style.Direction);
            Assert.Equal(AlignItems.Center, rawNode.Style.AlignItems);
            Assert.Equal(JustifyContent.Center, rawNode.Style.JustifyContent);
            Assert.Equal(new Edges(0f, 20f, 0f, 20f), rawNode.Style.Padding);
            Assert.Equal(Dimension.Auto, rawNode.Style.MinWidth);
            Assert.False(HasBackdropGlass(arena, rawIdx));
            const InteractionFlags ExpectedBtnFlags = InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable;
            Assert.Equal(ExpectedBtnFlags, rawNode.InteractionFlags & ExpectedBtnFlags);

            // Focus raw-btn with keyboard focus: even though Glass defines Button { @apply focus:bg-brand; },
            // Unstyled="true" skips target focus rules so default FocusRing MUST remain preserved!
            var focusRawSnap = new InteractionSnapshot(
                focusedComponentId: rootId.Value,
                focusedStableKey: rawNode.StableKey,
                isKeyboardFocus: true);
            host.BeginRenderFrame();
            FrameBuilder fbFocusRaw = arena.BeginFrame(800f, 600f, 1f, in focusRawSnap, host);
            host.RenderRoot(ref fbFocusRaw, rootId);
            host.PruneUnvisitedChildren();
            int focusedRawIdx = FindNodeByTestId(host, arena, "raw-btn");
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[focusedRawIdx].Style.ShadowColor);
            Assert.Equal(2f, arena.ActiveNodes[focusedRawIdx].Style.ShadowSpread);

            // Restore idle frame for remaining assertions.
            host.BeginRenderFrame();
            FrameBuilder fbIdle = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fbIdle, rootId);
            host.PruneUnvisitedChildren();

            // Unstyled="true" Class="surface px-5" strips target Button rules (min-width=Auto, V=0) while keeping local .surface (glass) + px-5!
            int rawSurfIdx = FindNodeByTestId(host, arena, "raw-surf");
            Assert.Equal(new Edges(0f, 20f, 0f, 20f), arena.ActiveNodes[rawSurfIdx].Style.Padding);
            Assert.Equal(Dimension.Auto, arena.ActiveNodes[rawSurfIdx].Style.MinWidth);
            Assert.True(HasBackdropGlass(arena, rawSurfIdx));

            // Acme.Controls.Button with Unstyled="true" Class="px-5": strips visual defaults (border-width=0, bg=Transparent) & keeps structural V=6 + local H=20!
            bool foundRawAcme = false;
            ReadOnlySpan<ElementNode> allNodes = arena.ActiveNodes;
            for (int i = 0; i < allNodes.Length; i++)
            {
                if (allNodes[i].ComponentId != rootId.Value &&
                    allNodes[i].Style.Padding == new Edges(6f, 20f, 6f, 20f) &&
                    allNodes[i].Style.BorderWidth == 0f)
                {
                    foundRawAcme = true;
                    break;
                }
            }

            Assert.True(foundRawAcme, "Expected Unstyled Acme.Controls.Button to strip visual defaults & global rules while retaining px-5.");
        }
        finally
        {
            alc.Unload();
        }

        // 2. Negative RAV098 diagnostics (plus unresolved tag must NOT emit spurious RAV098).
        const string badView = """
            @using Acme.Controls
            <Col>
                <Button Unstyled="true" Variant="primary">A</Button>
                <Button StyleVariant="primary">B</Button>
                <Acme.Controls.Button Variant="primary" StyleVariant="primary" />
                <Acme.Controls.Button Unstyled="true" StyleVariant="primary" />
                <StyleScope Name="editor" ScopeId="@(StyleScopeId.None)"><Button>C</Button></StyleScope>
                <StyleScope><Button>D</Button></StyleScope>
                <StyleScope Name="editor" Class="p-2"><Button>E</Button></StyleScope>
                <StyleScope Name="editor"><ChildContent><Button>F</Button></ChildContent><Button>G</Button></StyleScope>
                <MissingComponent Variant="primary" />
            </Col>
            """;

        (_, _, ImmutableArray<Diagnostic> badGenDiags, _) = CompileWithGenerators(
            "Mf3BadApp",
            "Mf3Bad",
            [],
            [
                ("/app/ravia.theme.css", OracleThemeCss),
                ("/app/Styles/Default.ravia.css", OracleDefaultCss),
                ("/app/Styles/Glass.ravia.css", OracleGlassCss),
                ("/app/BadView.ravia", badView),
            ],
            extraRefs: [acmeRef]);

        // Assert every distinct RAV098 case individually (8 cases) + zero spurious RAV098 on unresolved <MissingComponent>.
        Diagnostic[] rav098 = badGenDiags.Where(d => d.Id == "RAV098").ToArray();
        Assert.Equal(8, rav098.Length);
        Assert.Contains(rav098, d => d.GetMessage().Contains("Button", StringComparison.Ordinal) && d.GetMessage().Contains("Unstyled=\"true\"", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("reserves 'Variant'", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("both 'Variant' and 'StyleVariant'", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("Acme.Controls.Button", StringComparison.Ordinal) && d.GetMessage().Contains("Unstyled=\"true\"", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("both 'Name' and 'ScopeId'", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("requires either a 'Name' or 'ScopeId'", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("unsupported attribute 'Class' on '<StyleScope>'", StringComparison.Ordinal));
        Assert.Contains(rav098, d => d.GetMessage().Contains("cannot mix '<ChildContent>'", StringComparison.Ordinal));
        Assert.DoesNotContain(rav098, d => d.GetMessage().Contains("MissingComponent", StringComparison.Ordinal));
    }

    [Fact]
    public void B9c_MF4_CrossProviderVariantAndScopeValidationWithFuzzySuggestionsAndImplicitDefault()
    {
        // (a) Typo in Variant & StyleScope (including <Ravia.StyleScope>) -> RAV096 + fuzzy suggestion.
        const string typoView = """
            <Col>
                <Button Variant="primry">Typo</Button>
                <StyleScope Name="editr"><Button>ScopeTypo</Button></StyleScope>
                <Ravia.StyleScope Name="editr"><Button>QualScopeTypo</Button></Ravia.StyleScope>
            </Col>
            """;

        (_, _, ImmutableArray<Diagnostic> typoDiags, _) = CompileWithGenerators(
            "Mf4TypoApp",
            "Mf4Typo",
            [],
            [
                ("/app/ravia.theme.css", OracleThemeCss),
                ("/app/Styles/Default.ravia.css", OracleDefaultCss),
                ("/app/Styles/Glass.ravia.css", OracleGlassCss),
                ("/app/Styles/Compact.ravia.css", OracleCompactCss),
                ("/app/TypoView.ravia", typoView),
            ]);

        Assert.Contains(typoDiags, d => d.Id == "RAV096" && d.GetMessage().Contains("primry", StringComparison.Ordinal) && d.GetMessage().Contains("did you mean 'primary'", StringComparison.Ordinal));
        Assert.Contains(typoDiags, d => d.Id == "RAV096" && d.GetMessage().Contains("editr", StringComparison.Ordinal) && d.GetMessage().Contains("did you mean 'editor'", StringComparison.Ordinal));
        Assert.True(typoDiags.Count(d => d.Id == "RAV096" && d.GetMessage().Contains("editr", StringComparison.Ordinal)) == 2);

        // (b) Variant missing in Compact only -> RAV096 names Compact.
        const string incompleteCompact = """
            Button { padding: 4px 8px; }
            @scope editor { Button { padding: 2px 6px; } }
            """;
        (_, _, ImmutableArray<Diagnostic> partialDiags, _) = CompileWithGenerators(
            "Mf4PartialApp",
            "Mf4Partial",
            [],
            [
                ("/app/ravia.theme.css", OracleThemeCss),
                ("/app/Styles/Default.ravia.css", OracleDefaultCss),
                ("/app/Styles/Glass.ravia.css", OracleGlassCss),
                ("/app/Styles/Compact.ravia.css", incompleteCompact),
                ("/app/View.ravia", "<Button Variant=\"primary\">Save</Button>"),
            ]);

        Assert.Contains(partialDiags, d => d.Id == "RAV096" && d.GetMessage().Contains("Compact", StringComparison.Ordinal) && !d.GetMessage().Contains("Glass", StringComparison.Ordinal));

        // (c) Implicit Default (Styles/Default.ravia.css omitted) -> RAV096 names Default for both variant & scope!
        (_, _, ImmutableArray<Diagnostic> implicitDiags, _) = CompileWithGenerators(
            "Mf4ImplicitApp",
            "Mf4Implicit",
            [],
            [
                ("/app/ravia.theme.css", OracleThemeCss),
                ("/app/Styles/Glass.ravia.css", OracleGlassCss),
                ("/app/View.ravia", "<StyleScope Name=\"editor\"><Button Variant=\"primary\">Save</Button></StyleScope>"),
            ]);

        Assert.Contains(implicitDiags, d => d.Id == "RAV096" && d.GetMessage().Contains("primary", StringComparison.Ordinal) && d.GetMessage().Contains("Default", StringComparison.Ordinal));
        Assert.Contains(implicitDiags, d => d.Id == "RAV096" && d.GetMessage().Contains("editor", StringComparison.Ordinal) && d.GetMessage().Contains("Default", StringComparison.Ordinal));

        // (d) Empty @scope hash collision -> RAV099 + T3 suppresses provider & selector files!
        (_, ImmutableArray<SyntaxTree> collTrees, ImmutableArray<Diagnostic> collDiags, _) = CompileWithGenerators(
            "Mf4CollApp",
            "Mf4Coll",
            [],
            [
                ("/app/Styles/Default.ravia.css", "@scope alpha { }\n@scope beta { }\n"),
            ],
            hashFunc: static (prefix, name, lower) =>
                prefix == "scope:" ? 0xCAFE_BABE_0000_0001UL : StyleIdentityHash.Compute(prefix, name, lower));

        Assert.Contains(collDiags, d => d.Id == "RAV099" && d.GetMessage().Contains("beta", StringComparison.Ordinal));
        Assert.DoesNotContain(collTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(collTrees, t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void B9c_MF5_DeclaredPartsAndGeneratedTypedSelectorsAndObjectCollisionSafety()
    {
        (byte[] acmeBytes, MetadataReference acmeRef, _) = BuildPrebuiltLibrary("AcmeLibMf5", PrebuiltAcmeLibrarySource);

        // 1. Standalone zero-stylesheet control library using generated RaviaStyleTargets & RaviaStyleParts!
        const string knobLibSrc = """
            using Ravia;

            [assembly: RaviaStyleLibraryAlias("Studio")]

            namespace Studio.Controls;

            [RaviaStyleTarget("Knob")]
            [RaviaStylePart("dial")]
            [RaviaStylePart("to-string")]
            public sealed class Knob : RaviaComponent
            {
                public override StyleTargetId StyleTarget => RaviaStyleTargets.Knob;
                public static StylePartId DialPart => RaviaStyleParts.Dial;
                public static StylePartId SafePart => RaviaStyleParts.ToString2;

                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentStyleContext ctx = b.GetComponentStyle();
                    StyleOverride dial = ctx.ResolvePart(RaviaStyleParts.Dial, StyleOverride.Empty.WithBorderWidth(1f), StyleOverride.None);
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, in dial);
                    _ = b.OpenBox(in s, b.OwnerId.Value, 1u);
                    // Private internal Button child must NOT inherit app global Button rules!
                    uint privIdx = b.OpenButton(FrameBuilder.ButtonDefaultStyle, b.OwnerId.Value, 2u);
                    b.SetTestId(privIdx, b.OwnerId.Value, 2u, "knob-private-btn");
                    b.CloseButton();
                    b.CloseBox();
                }
            }
            """;

        (byte[] studioBytes, MetadataReference studioRef, ImmutableArray<SyntaxTree> studioTrees) = BuildPrebuiltLibrary("Studio.Controls", knobLibSrc);
        Assert.Contains(studioTrees, t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal));
        string studioSelectorsSrc = studioTrees.Single(t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("static readonly", studioSelectorsSrc, StringComparison.Ordinal);

        // 2. App with stylesheets referencing Button, Acme/Button, Acme/Meter (@part fill), Studio/Knob (@part dial),
        //    plus local [RaviaStyleTarget("AcmeButton")] proving 3-pass deterministic naming, object-colliding scope 'equals',
        //    and cross-target split variant (Button.split in Default, Acme/Button.split in Glass -> must NOT enter RaviaStyleVariants!).
        const string localCardSrc = """
            using Ravia;
            namespace Mf5App;
            [RaviaStyleTarget("AcmeButton")]
            public sealed class LocalAcmeButton : RaviaComponent
            {
                public override StyleTargetId StyleTarget => RaviaStyleTargets.AcmeButton;
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        const string appDefCss = """
            Button { padding: 4px 8px; }
            Button.primary { background: #2563EBFF; }
            Button.split { border-width: 1px; }
            Acme/Button { padding: 6px 12px; }
            Acme/Meter { @part fill { background: #10B981FF; } }
            Studio/Knob { @part dial { border-width: 3px; } }
            @scope editor { Button { padding: 2px 4px; } }
            @scope equals { }
            """;

        const string appGlassCss = """
            Button { padding: 8px 16px; }
            Button.primary { background: #60A5FAFF; }
            Acme/Button { padding: 8px 16px; }
            Acme/Button.split { border-width: 2px; }
            Acme/Button.glassOnly { border-width: 2px; }
            Acme/Meter { @part fill { background: #2563EBFF; } }
            Studio/Knob { @part dial { border-width: 4px; } }
            @scope editor { Button { padding: 4px 8px; } }
            @scope equals { }
            """;

        const string appView = """
            @using Acme.Controls
            @using Studio.Controls
            <Col>
                <Knob />
                <Acme.Controls.Meter Value="0.7" />
                <Button Variant="@RaviaStyleVariants.Primary">Go</Button>
                <StyleScope ScopeId="@RaviaStyleScopes.Editor">
                    <Button>InEditor</Button>
                </StyleScope>
            </Col>
            """;

        (CSharpCompilation appComp, ImmutableArray<SyntaxTree> appTrees, ImmutableArray<Diagnostic> appGenDiags, ImmutableArray<Diagnostic> appCompDiags) =
            CompileWithGenerators(
                "Mf5AppAsm",
                "Mf5App",
                [localCardSrc],
                [
                    ("/app/Styles/Default.ravia.css", appDefCss),
                    ("/app/Styles/Glass.ravia.css", appGlassCss),
                    ("/app/AppView.ravia", appView),
                ],
                extraRefs: [acmeRef, studioRef]);

        Assert.Empty(appGenDiags);
        Assert.DoesNotContain(appCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string appSelectors = appTrees.Single(t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("RaviaStyleTargets", appSelectors, StringComparison.Ordinal);
        Assert.Contains("StyleTargetId Button =>", appSelectors, StringComparison.Ordinal);
        Assert.Contains("StyleTargetId AcmeButton =>", appSelectors, StringComparison.Ordinal);
        Assert.Contains("StyleTargetId AcmeButton2 =>", appSelectors, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleParts", appSelectors, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleVariants", appSelectors, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleScopes", appSelectors, StringComparison.Ordinal);
        Assert.Contains("Primary", appSelectors, StringComparison.Ordinal);
        Assert.DoesNotContain("GlassOnly", appSelectors, StringComparison.Ordinal); // NOT complete across all systems!
        Assert.DoesNotContain("Split", appSelectors, StringComparison.Ordinal); // Split across different targets (Button vs Acme/Button)!
        Assert.Contains("Equals2", appSelectors, StringComparison.Ordinal); // Object.Equals reserved!
        Assert.DoesNotContain("static readonly", appSelectors, StringComparison.Ordinal);

        // Execute Knob & Acme.Controls.Meter to verify @part dial, @part fill, RaviaStyleTargets.Button hash, and private-child isolation!
        byte[] appBytes = EmitAssemblyBytes(appComp);
        var alc = new CollectibleAssemblyContext(new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["AcmeLibMf5"] = acmeBytes,
            ["Studio.Controls"] = studioBytes,
        });
        try
        {
            using var ms = new MemoryStream(appBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type targetsType = asm.GetType("Mf5App.RaviaStyleTargets")!;
            Assert.Equal(StyleTargetId.ForPrimitive("Button"), (StyleTargetId)targetsType.GetProperty("Button")!.GetValue(null)!);

            var glassProv = (IStyleProvider)asm.GetType("Mf5App.RaviaStyleProviders")!.GetProperty("Glass")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf5App.AppView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(glassProv);
            ComponentId id = host.MountRoot(view);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, id);
            host.PruneUnvisitedChildren();

            bool foundDialBorder = false;
            bool foundMeterFill = false;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.BorderWidth == 4f)
                {
                    foundDialBorder = true;
                }

                if (nodes[i].Style.Background == ColorToken.FromHexRgba(0x2563EBFFu))
                {
                    foundMeterFill = true;
                }
            }

            Assert.True(foundDialBorder, "Expected Studio/Knob @part dial to resolve border-width: 4px under Glass.");
            Assert.True(foundMeterFill, "Expected Acme/Meter @part fill to resolve #2563EBFF under Glass.");

            // Private internal Button inside Knob must NOT inherit global Button { padding: 8px 16px; }!
            int privBtnIdx = FindNodeByTestId(host, arena, "knob-private-btn");
            Assert.True(privBtnIdx >= 0);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[privBtnIdx].Style.Padding);
        }
        finally
        {
            alc.Unload();
        }

        // 2b. Primitive-only stylesheet (zero local targets) MUST emit RaviaStyleSelectors.g.cs with RaviaStyleTargets.Button!
        (_, ImmutableArray<SyntaxTree> primOnlyTrees, ImmutableArray<Diagnostic> primOnlyGenDiags, ImmutableArray<Diagnostic> primOnlyCompDiags) =
            CompileWithGenerators(
                "Mf5PrimOnlyApp",
                "Mf5PrimOnly",
                [],
                [
                    ("/app/Styles/Default.ravia.css", "Button { padding: 4px 8px; }"),
                ]);
        Assert.Empty(primOnlyGenDiags);
        Assert.DoesNotContain(primOnlyCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string primOnlySelectors = primOnlyTrees.Single(t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("StyleTargetId Button =>", primOnlySelectors, StringComparison.Ordinal);

        // 3. Unknown @part typo -> RAV095 naming target, published parts, & fuzzy suggestion!
        (_, _, ImmutableArray<Diagnostic> badPartDiags, _) = CompileWithGenerators(
            "Mf5BadPartApp",
            "Mf5BadPart",
            [],
            [
                ("/app/Styles/Default.ravia.css", "Acme/Meter { @part flil { background: #112233FF; } }"),
            ],
            extraRefs: [acmeRef]);

        Assert.Contains(badPartDiags, d =>
            d.Id == "RAV095" &&
            d.GetMessage().Contains("Acme/Meter", StringComparison.Ordinal) &&
            d.GetMessage().Contains("fill", StringComparison.Ordinal) &&
            d.GetMessage().Contains("did you mean 'fill'", StringComparison.Ordinal));

        // 4. Class-only stylesheet with no local targets -> RaviaStyleSelectors.g.cs is NOT emitted (empty-file suppression).
        (_, ImmutableArray<SyntaxTree> clsOnlyTrees, ImmutableArray<Diagnostic> clsOnlyDiags, _) = CompileWithGenerators(
            "Mf5ClassOnlyApp",
            "Mf5ClassOnly",
            [],
            [
                ("/app/Styles/Default.ravia.css", ".surface { border-width: 1px; }"),
            ]);

        Assert.Empty(clsOnlyDiags);
        Assert.DoesNotContain(clsOnlyTrees, t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void B9c_MF6_CrossAssemblyAcmeButtonLocalClassAndChipVariantPreservation()
    {
        (byte[] acmeBytes, MetadataReference acmeRef, _) = BuildPrebuiltLibrary("AcmeLibMf6", PrebuiltAcmeLibrarySource);

        // Prebuilt control library mirroring real Ravia.Controls.Chip (non-style ChipVariant Variant, no StyleVariant yet)
        // plus a post-C9b dual-parameter ChipWithStyleVariant (ChipVariant Variant + StyleVariantId StyleVariant + bool Unstyled).
        const string controlsLibSrc = """
            using Ravia;

            [assembly: RaviaStyleLibraryAlias("Controls")]

            namespace Controls.Inputs;

            public enum ChipVariant : byte { Filled = 0, Outlined = 1, Tonal = 2 }

            public sealed class Chip : RaviaComponent
            {
                [Parameter] public string Label { get; set; } = string.Empty;
                [Parameter] public ChipVariant Variant { get; set; } = ChipVariant.Tonal;
                [Parameter] public StyleOverride Style { get; set; }

                public override void Render(scoped ref FrameBuilder b)
                {
                    Ravia.Style s = Ravia.Style.Default with { BorderWidth = Variant == ChipVariant.Outlined ? 1f : 0f };
                    Style.ApplyTo(ref s);
                    _ = b.Box(in s, b.OwnerId.Value, 1u);
                }
            }

            [RaviaStyleTarget("StyledChip")]
            public sealed class StyledChip : RaviaComponent
            {
                public static readonly StyleTargetId TargetId = StyleTargetId.ForQualified("Controls/StyledChip");
                public override StyleTargetId StyleTarget => TargetId;

                [Parameter] public ChipVariant Variant { get; set; } = ChipVariant.Tonal;
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                [Parameter] public bool Unstyled { get; set; }
                [Parameter] public StyleOverride Style { get; set; }

                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentStyleContext ctx = b.GetComponentStyle(variant: StyleVariant, unstyled: Unstyled);
                    StyleOverride defaults = StyleOverride.Empty.WithBorderWidth(Variant == ChipVariant.Outlined ? 1f : 0f);
                    StyleOverride local = Style;
                    StyleOverride resolved = ctx.ResolveRoot(in defaults, in local);
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, in resolved);
                    _ = b.Box(in s, b.OwnerId.Value, 1u);
                }
            }
            """;

        (byte[] ctrlBytes, MetadataReference ctrlRef, _) = BuildPrebuiltLibrary("ControlsLibMf6", controlsLibSrc);

        const string defCss = """
            Acme/Button { @apply px-4 py-2; }
            Acme/Button.primary { background: #2563EBFF; }
            Controls/StyledChip { padding: 4px 8px; }
            Controls/StyledChip.primary { background: #10B981FF; }
            @scope editor { Acme/Button { padding: 4px 8px; } }
            """;

        const string viewSrc = """
            @using Acme.Controls
            @using Controls.Inputs
            <Col>
                <StyleScope Name="editor">
                    <Acme.Controls.Button Variant="primary" Class="px-5" Label="Acme Save" />
                </StyleScope>
                <Chip Label="Tag" Variant="Outlined" Class="px-5" />
                <StyledChip Variant="Outlined" StyleVariant="primary" Class="px-5" />
                <StyledChip Variant="Outlined" Unstyled="true" />
            </Col>
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf6AppAsm",
                "Mf6App",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/F3View.ravia", viewSrc),
                ],
                extraRefs: [acmeRef, ctrlRef]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] appBytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext(new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["AcmeLibMf6"] = acmeBytes,
            ["ControlsLibMf6"] = ctrlBytes,
        });
        try
        {
            using var ms = new MemoryStream(appBytes);
            Assembly asm = alc.LoadFromStream(ms);
            var defProv = (IStyleProvider)asm.GetType("Mf6App.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf6App.F3View")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(defProv);
            ComponentId id = host.MountRoot(view);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, id);
            host.PruneUnvisitedChildren();

            bool foundAcmeBtn = false;
            bool foundChip = false;
            bool foundStyledChip = false;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.Padding == new Edges(4f, 20f, 4f, 20f) &&
                    nodes[i].Style.Background == ColorToken.FromHexRgba(0x2563EBFFu))
                {
                    foundAcmeBtn = true;
                }

                if (nodes[i].Style.Padding == new Edges(0f, 20f, 0f, 20f) &&
                    nodes[i].Style.BorderWidth == 1f)
                {
                    foundChip = true;
                }

                if (nodes[i].Style.Padding == new Edges(4f, 20f, 4f, 20f) &&
                    nodes[i].Style.Background == ColorToken.FromHexRgba(0x10B981FFu) &&
                    nodes[i].Style.BorderWidth == 1f)
                {
                    foundStyledChip = true;
                }
            }

            Assert.True(foundAcmeBtn, "Expected cross-assembly Acme/Button to keep scoped V=4, Variant='primary', and local px-5 (H=20).");
            Assert.True(foundChip, "Expected Chip.Variant='Outlined' (border=1) + local px-5 (H=20) preserved verbatim.");
            Assert.True(foundStyledChip, "Expected StyledChip to combine domain Variant='Outlined', StyleVariant='primary', and local px-5.");
        }
        finally
        {
            alc.Unload();
        }

        // Negative: Chip without StyleVariant rejects StyleVariant="primary" with RAV098; StyledChip rejects Unstyled="true" + StyleVariant="primary" with RAV098.
        const string badChipView = """
            @using Controls.Inputs
            <Col>
                <Chip Label="Bad" StyleVariant="primary" />
                <StyledChip Variant="Outlined" StyleVariant="primary" Unstyled="true" />
            </Col>
            """;
        (_, _, ImmutableArray<Diagnostic> badDiags, _) = CompileWithGenerators(
            "Mf6BadApp",
            "Mf6Bad",
            [],
            [
                ("/app/Styles/Default.ravia.css", defCss),
                ("/app/BadChipView.ravia", badChipView),
            ],
            extraRefs: [acmeRef, ctrlRef]);

        Assert.Contains(badDiags, d => d.Id == "RAV098" && d.GetMessage().Contains("Chip", StringComparison.Ordinal));
        Assert.Contains(badDiags, d => d.Id == "RAV098" && d.GetMessage().Contains("StyledChip", StringComparison.Ordinal));
    }

    [Fact]
    public void B9c_MF7_ZeroGcSteadyStateAndByteIdenticalZeroStyleGolden()
    {
        // 1. Byte-identical Golden/B9b_MF7_ZeroStyleHome.expected.txt + 0 provider/manifest/selector files.
        const string noStyleHome = """
            <Row Class="text-center md:text-left cursor-grab p-4 rounded-xl">
                <Button OnClick="@OnTap" Class="bg-accent hover:bg-danger"><Text>Go</Text></Button>
            </Row>
            @code { private void OnTap() { } }
            """;

        (_, ImmutableArray<SyntaxTree> noStyleTrees, ImmutableArray<Diagnostic> noStyleGenDiags, ImmutableArray<Diagnostic> noStyleCompDiags) =
            CompileWithGenerators("NoStyleApp", "NoStyleApp", [], [("/app/Home.ravia", noStyleHome)]);

        Assert.Empty(noStyleGenDiags);
        Assert.DoesNotContain(noStyleCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(noStyleTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(noStyleTrees, t => t.FilePath.EndsWith("RaviaStyleManifest.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(noStyleTrees, t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal));

        string actual = noStyleTrees.Single(t => t.FilePath.EndsWith("Home.ravia.g.cs", StringComparison.Ordinal)).ToString().Replace("\r\n", "\n");
        string goldenPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Golden", "B9b_MF7_ZeroStyleHome.expected.txt");
        string expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n");
        Assert.Equal(expected, actual);

        // 2. 0 B steady-state GC across variants, nested scopes, Unstyled, dynamic expressions, null string variant, and hover/focus transitions.
        const string defCss = """
            Button { padding: 8px 16px; @apply hover:bg-accent focus:border-accent; }
            Button.primary { background: #2563EBFF; }
            @scope editor { Button { padding: 4px 8px; } }
            """;

        const string zeroGcView = """
            <Col>
                <Button Variant="primary">A</Button>
                <Button Variant="@RaviaStyleVariants.Primary">B</Button>
                <Button Variant="@NullName">C</Button>
                <Button Unstyled="true" Class="px-5">D</Button>
                <StyleScope Name="editor">
                    <Button Variant="primary" Class="px-5">E</Button>
                    <StyleScope ScopeId="@RaviaStyleScopes.Editor">
                        <Button>F</Button>
                    </StyleScope>
                </StyleScope>
            </Col>
            @code {
                public string? NullName { get; set; } = null;
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf7GcApp",
                "Mf7Gc",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/ZeroGcView.ravia", zeroGcView),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] appBytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(appBytes);
            Assembly asm = alc.LoadFromStream(ms);
            var provider = (IStyleProvider)asm.GetType("Mf7Gc.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf7Gc.ZeroGcView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot idle = default;
            var hovered = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: 2u, focusedComponentId: rootId.Value, focusedStableKey: 2u, isKeyboardFocus: true);

            for (int i = 0; i < 4; i++)
            {
                host.BeginRenderFrame();
                ref readonly InteractionSnapshot cur = ref (i % 2 == 0 ? ref idle : ref hovered);
                FrameBuilder fbWarm = arena.BeginFrame(800f, 600f, 1f, in cur, host);
                host.RenderRoot(ref fbWarm, rootId);
                host.PruneUnvisitedChildren();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                host.BeginRenderFrame();
                ref readonly InteractionSnapshot cur = ref (i % 2 == 0 ? ref idle : ref hovered);
                FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in cur, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, alloc);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9c_MF8_IncrementalCachingWithLocalTargetAndWebEmitParity()
    {
        CSharpParseOptions parseOpts = CreateParseOptions();

        // 1. Incremental caching with BOTH Styles/*.ravia.css AND a local [RaviaStyleTarget] class when editing an unrelated C# file.
        CSharpCompilation comp = CreateStrictCompilation(
            "Mf8CacheApp",
            [
                "using Ravia; namespace Mf8Cache; [RaviaStyleTarget(\"Card\")] public sealed class Card : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }",
                "namespace Mf8Cache; public sealed class Unrelated { public int X => 1; }",
            ]);

        ISourceGenerator[] gens =
        [
            new RaviaRazorGenerator().AsSourceGenerator(),
            new RaviaStylesheetGenerator().AsSourceGenerator(),
        ];

        AdditionalText[] files =
        [
            new InMemoryAdditionalText("/app/Styles/Default.ravia.css", "Button { padding: 4px 8px; } Button.primary { background: #2563EBFF; } @scope editor { Button { padding: 2px 4px; } }"),
            new InMemoryAdditionalText("/app/View.ravia", "<StyleScope Name=\"editor\"><Button Variant=\"primary\">Go</Button></StyleScope>"),
        ];

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: gens,
            additionalTexts: files,
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider("Mf8Cache", "/app"),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(comp);

        SyntaxTree editedUnrelated = CSharpSyntaxTree.ParseText("namespace Mf8Cache; public sealed class Unrelated { public int X => 2; }", parseOpts, path: "/app/Src1.cs");
        CSharpCompilation comp2 = comp.ReplaceSyntaxTree(comp.SyntaxTrees[1], editedUnrelated);
        driver = driver.RunGenerators(comp2);

        GeneratorRunResult razorRun = driver.GetRunResult().Results.Single(r => r.Generator.GetGeneratorType() == typeof(RaviaRazorGenerator));
        Assert.True(razorRun.TrackedSteps.TryGetValue("RaviaRazor.StylesheetPublicClasses", out ImmutableArray<IncrementalGeneratorRunStep> steps));
        Assert.All(steps.SelectMany(s => s.Outputs), o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected RaviaRazor.StylesheetPublicClasses Cached/Unchanged, got {o.Reason}"));

        GeneratorRunResult styleRun = driver.GetRunResult().Results.Single(r => r.Generator.GetGeneratorType() == typeof(RaviaStylesheetGenerator));
        Assert.True(styleRun.TrackedSteps.TryGetValue("RaviaStylesheet.EmissionInput", out ImmutableArray<IncrementalGeneratorRunStep> emissionSteps));
        Assert.All(emissionSteps.SelectMany(s => s.Outputs), o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected RaviaStylesheet.EmissionInput Cached/Unchanged, got {o.Reason}"));

        // 1b. Zero-style project incremental caching check: unrelated C# edit also keeps RaviaRazor.StylesheetPublicClasses Cached/Unchanged.
        CSharpCompilation zeroComp = CreateStrictCompilation(
            "Mf8ZeroCacheApp",
            ["namespace Mf8ZeroCache; public sealed class Foo { public int X => 1; }"]);
        GeneratorDriver zeroDriver = CSharpGeneratorDriver.Create(
            generators: gens,
            additionalTexts: [new InMemoryAdditionalText("/app/Home.ravia", "<Box><Text>Hello</Text></Box>")],
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider("Mf8ZeroCache", "/app"),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        zeroDriver = zeroDriver.RunGenerators(zeroComp);
        SyntaxTree editedZero = CSharpSyntaxTree.ParseText("namespace Mf8ZeroCache; public sealed class Foo { public int X => 2; }", parseOpts, path: "/app/Src0.cs");
        zeroDriver = zeroDriver.RunGenerators(zeroComp.ReplaceSyntaxTree(zeroComp.SyntaxTrees[0], editedZero));
        GeneratorRunResult zeroRazorRun = zeroDriver.GetRunResult().Results.Single(r => r.Generator.GetGeneratorType() == typeof(RaviaRazorGenerator));
        Assert.True(zeroRazorRun.TrackedSteps.TryGetValue("RaviaRazor.StylesheetPublicClasses", out ImmutableArray<IncrementalGeneratorRunStep> zeroSteps));
        Assert.All(zeroSteps.SelectMany(s => s.Outputs), o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected zero-style RaviaRazor.StylesheetPublicClasses Cached/Unchanged, got {o.Reason}"));

        // 2. RaviaEmitWeb=true parity: <StyleScope @key="...">, Variant, StyleVariant, Unstyled, and generic child compile cleanly!
        const string webStubs = """
            using System;
            using Ravia;
            namespace Ravia.Web
            {
                public enum WebNodeKind { Box, Row, Col, Button, Text }
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId); }
                public ref struct WebTreeBuilder
                {
                    public int OpenElement(WebNodeKind kind, uint cid, uint key, ReadOnlySpan<byte> cls, ushort slot = 0, InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                    public void CloseElement() { }
                    public void Text(uint cid, uint key, ReadOnlySpan<byte> cls, ReadOnlySpan<byte> text, ushort slot = 0, InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                    public void TextSpan(uint cid, uint key, ReadOnlySpan<byte> text) { }
                    public bool TryGetChild<T>(ComponentId parent, uint callSite, uint key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? child, out ComponentId childId) where T : RaviaComponent { child = null; childId = default; return false; }
                    public ComponentId MountChild(ComponentId parent, uint callSite, uint key, RaviaComponent child) => default;
                    public void RenderChild(RaviaComponent child, ComponentId id, bool changed, bool forceRender = false) { }
                    public void RegisterWebFragment(in RenderFragment frag, Action<object, WebTreeBuilder, ComponentId, uint> thunk) { }
                }
            }
            namespace Mf8Web
            {
                public sealed class GenericCard<T> : RaviaComponent
                {
                    [Parameter] public T? Item { get; set; }
                    [Parameter] public StyleVariantId StyleVariant { get; set; }
                    [Parameter] public bool Unstyled { get; set; }
                    [Parameter] public StyleOverride Style { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
            }
            """;

        const string webView = """
            <Col>
                <StyleScope Name="editor" @key="@("sc1")">
                    <Button Variant="primary">WebBtn</Button>
                    <GenericCard Item="@(42)" Variant="primary" Class="px-5" />
                    <GenericCard Item="@(7)" Unstyled="true" />
                </StyleScope>
            </Col>
            """;

        (_, ImmutableArray<SyntaxTree> webTrees, ImmutableArray<Diagnostic> webGenDiags, ImmutableArray<Diagnostic> webCompDiags) =
            CompileWithGenerators(
                "Mf8WebApp",
                "Mf8Web",
                [webStubs],
                [
                    ("/app/Styles/Default.ravia.css", "Button { padding: 4px 8px; } Button.primary { background: #2563EBFF; } @scope editor { Button { padding: 2px 4px; } }"),
                    ("/app/WebView.ravia", webView),
                ],
                emitWeb: true);

        Assert.Empty(webGenDiags);
        Assert.DoesNotContain(webCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string webGenSrc = webTrees.Single(t => t.FilePath.EndsWith("WebView.ravia.g.cs", StringComparison.Ordinal)).ToString();
        int renderWebIdx = webGenSrc.IndexOf("RenderWeb(", StringComparison.Ordinal);
        Assert.True(renderWebIdx > 0, "Expected RenderWeb method to be emitted.");
        string nativeBody = webGenSrc.Substring(0, renderWebIdx);
        string webBody = webGenSrc.Substring(renderWebIdx);
        // Verify @key on <StyleScope> emits matching key combining in BOTH Render and RenderWeb!
        Assert.Contains("\"sc1\"", nativeBody, StringComparison.Ordinal);
        Assert.Contains("\"sc1\"", webBody, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.RaviaKeys.Combine(2u, \"sc1\")", nativeBody, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.RaviaKeys.Combine(2u, \"sc1\")", webBody, StringComparison.Ordinal);
    }
}
