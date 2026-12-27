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
/// Wave <c>9B</c> Slice <c>B9b</c> (<c>M16c</c> — Generated Style Providers, Library Manifests &amp;
/// Direct Razor Public Class Binding) blocking Must-Fail verification (<c>B9b-MF1</c>–<c>B9b-MF8</c>).
/// </summary>
public sealed partial class LaneBM16GeneratedProvidersTests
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

    private sealed class CollectibleAssemblyContext : AssemblyLoadContext
    {
        private readonly Dictionary<string, byte[]> _extraAssemblies;

        public CollectibleAssemblyContext(Dictionary<string, byte[]>? extraAssemblies = null)
            : base(isCollectible: true)
        {
            _extraAssemblies = extraAssemblies ?? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        }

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

    private const string FullThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --spacing-pad: var(--spacing-control);
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    [Fact]
    public void B9b_MF1_GeneratedProvidersCompileZeroWarningsAndMatchAllPropertyFamiliesRtlAndDebugMetadata()
    {
        const string defaultCss = """
            .surface {
                border-width: 1px;
                border-radius: var(--radius-control);
            }
            Button {
                @apply px-4 py-2 ps-4 pe-2;
                width: 50%;
                height: auto;
                min-width: 96px;
                max-width: 320px;
                min-height: 36px;
                max-height: 64px;
                margin: 2px 4px 6px 8px;
                gap: var(--spacing-pad);
                flex-direction: row;
                align-items: center;
                justify-content: space-between;
                font-size: var(--font-size-body);
                font-weight: 600;
                line-height: 20px;
                background: var(--color-brand);
                text-color: var(--color-content);
                border-color: #112233FF;
                border-top-width: 2px;
                @apply opacity-90 shadow-md ring-2 backdrop-glass-md shadow-inner;
            }
            Button.cleared {
                @apply backdrop-glass-none shadow-none ring-0;
                border-width: 0px;
            }
            """;

        // 1. Debug build emits providers + #if DEBUG metadata.
        (CSharpCompilation debugComp, ImmutableArray<SyntaxTree> debugTrees, ImmutableArray<Diagnostic> debugGenDiags, ImmutableArray<Diagnostic> debugCompDiags) =
            CompileWithGenerators(
                "Mf1DebugApp",
                "Mf1App",
                [],
                [
                    ("/app/ravia.theme.css", FullThemeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                ],
                isDebug: true);

        Assert.Empty(debugGenDiags);
        Assert.DoesNotContain(debugCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(debugTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
        Assert.Contains(debugTrees, t => t.FilePath.EndsWith("RaviaThemeTokens.g.cs", StringComparison.Ordinal));

        byte[] debugBytes = EmitAssemblyBytes(debugComp);
        var debugAlc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(debugBytes);
            Assembly asm = debugAlc.LoadFromStream(ms);

            Type providersType = asm.GetType("Mf1App.RaviaStyleProviders")!;
            Type designSystemsType = asm.GetType("Mf1App.DesignSystems")!;
            Type tokensType = asm.GetType("Mf1App.RaviaThemeTokens")!;
            Type styleTokensType = asm.GetType("Mf1App.RaviaStyleTokens")!;

            Assert.NotNull(providersType);
            Assert.NotNull(designSystemsType);
            Assert.NotNull(tokensType);
            Assert.NotNull(styleTokensType);

            var defaultId = (DesignSystemId)designSystemsType.GetProperty("Default")!.GetValue(null)!;
            Assert.Equal(DesignSystemId.Default, defaultId);

            // Root & per-system non-color tokens (Debug RaviaStyleTokens uses static float properties for EnC safety).
            Assert.Equal(8f, (float)tokensType.GetNestedType("Spacing")!.GetField("Control")!.GetRawConstantValue()!);
            Assert.Equal(8f, (float)tokensType.GetNestedType("Radius")!.GetField("Control")!.GetRawConstantValue()!);
            Assert.Equal(14f, (float)tokensType.GetNestedType("FontSize")!.GetField("Body")!.GetRawConstantValue()!);
            Assert.Equal(8f, (float)styleTokensType.GetNestedType("Default")!.GetNestedType("Spacing")!.GetProperty("Pad")!.GetValue(null)!);

            // LTR vs RTL provider parity.
            MethodInfo createDefault = providersType.GetMethod("CreateDefault")!;
            var ltrProvider = (ImmutableStyleProvider)createDefault.Invoke(null, [1u, false])!;
            var rtlProvider = (ImmutableStyleProvider)createDefault.Invoke(null, [1u, true])!;
            Assert.True(ltrProvider.HasDebugMetadata);

            StyleTargetId btnTarget = StyleTargetId.ForPrimitive("Button");
            var ltrCtx = new ComponentStyleContext(ltrProvider, btnTarget, StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleOverride ltrRes = ltrCtx.ResolveRoot(StyleOverride.None, StyleOverride.None);

            Assert.Equal(Dimension.Percent(50f), ltrRes.Values.Width);
            Assert.Equal(Dimension.Auto, ltrRes.Values.Height);
            Assert.Equal(Dimension.Px(96f), ltrRes.Values.MinWidth);
            Assert.Equal(Dimension.Px(320f), ltrRes.Values.MaxWidth);
            Assert.Equal(Dimension.Px(36f), ltrRes.Values.MinHeight);
            Assert.Equal(Dimension.Px(64f), ltrRes.Values.MaxHeight);
            Assert.Equal(new Edges(8f, 8f, 8f, 16f), ltrRes.Values.Padding); // ps-4 (L=16), pe-2 (R=8), py-2 (T/B=8)
            Assert.Equal(new Edges(2f, 4f, 6f, 8f), ltrRes.Values.Margin);
            Assert.Equal(8f, ltrRes.Values.GapRow);
            Assert.Equal(8f, ltrRes.Values.GapColumn);
            Assert.Equal(FlexDirection.Row, ltrRes.Values.Direction);
            Assert.Equal(AlignItems.Center, ltrRes.Values.AlignItems);
            Assert.Equal(JustifyContent.SpaceBetween, ltrRes.Values.JustifyContent);
            Assert.Equal(14f, ltrRes.Values.FontSize);
            Assert.Equal((ushort)600, ltrRes.Values.FontWeight);
            Assert.Equal(20f, ltrRes.Values.LineHeight);
            Assert.Equal(ColorToken.FromThemeSlot(24), ltrRes.Values.Background);
            Assert.Equal(ColorToken.FromThemeSlot(25), ltrRes.Values.TextColor);
            Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), ltrRes.Values.BorderColor);
            Assert.Equal(NodeLayoutExt.EncodePx16(2f), ltrRes.LayoutPatch.BorderTopPx16);
            Assert.Equal(0.9f, ltrRes.VisualEffect.Opacity, 3);
            Assert.True(ltrRes.HasFxPatch);
            Assert.Equal(GpuFxKind.LiquidGlass, ltrRes.FxPatch.BackdropFxKind);
            Assert.True((ltrRes.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
            Assert.True((ltrRes.Effects.Mask & NodeEffectPatchMask.RingShadow) != 0);

            // RTL flips ps-4 / pe-2.
            var rtlCtx = new ComponentStyleContext(rtlProvider, btnTarget, StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleOverride rtlRes = rtlCtx.ResolveRoot(StyleOverride.None, StyleOverride.None);
            Assert.Equal(new Edges(8f, 16f, 8f, 8f), rtlRes.Values.Padding);

            // Cleared variant clears glass, outer shadow, ring, and per-side borders while keeping inner shadow!
            var clearedCtx = new ComponentStyleContext(ltrProvider, btnTarget, StyleVariantId.FromName("cleared"), false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            StyleOverride clearedRes = clearedCtx.ResolveRoot(StyleOverride.None, StyleOverride.None);
            Assert.Equal(NodeFxPatchMask.None, clearedRes.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
            Assert.True((clearedRes.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
            Assert.Equal(0f, clearedRes.Values.BorderWidth);
            Assert.Equal(0, clearedRes.LayoutPatch.BorderTopPx16);

            // Debug metadata present.
            Assert.True(ltrProvider.TryGetDebugMetadata(new StyleRuleLookupKey(btnTarget), out StyleRuleDebugInfo dbg));
            Assert.Equal(StyleOrigin.GlobalBase, dbg.Origin);
            Assert.Contains("Default.ravia.css", dbg.SourceFile, StringComparison.Ordinal);
        }
        finally
        {
            debugAlc.Unload();
        }

        // 2. Release build strips debug metadata cleanly with zero warnings.
        (CSharpCompilation relComp, _, ImmutableArray<Diagnostic> relGenDiags, ImmutableArray<Diagnostic> relCompDiags) =
            CompileWithGenerators(
                "Mf1ReleaseApp",
                "Mf1App",
                [],
                [
                    ("/app/ravia.theme.css", FullThemeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                ],
                isDebug: false);

        Assert.Empty(relGenDiags);
        Assert.DoesNotContain(relCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        byte[] relBytes = EmitAssemblyBytes(relComp);
        var relAlc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(relBytes);
            Assembly asm = relAlc.LoadFromStream(ms);
            var relProvider = (ImmutableStyleProvider)asm.GetType("Mf1App.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            Assert.False(relProvider.HasDebugMetadata);
        }
        finally
        {
            relAlc.Unload();
        }
    }

    [Fact]
    public void B9b_MF2_ImplicitDefaultSuppliedPerSystemThemeOverridesAndIdentifierSanitization()
    {
        const string nonColorOnlyTheme = """
            @theme {
                --spacing-control: 10px;
                --spacing-pad: var(--spacing-control);
                --radius-control: 6px;
                --font-size-body: 15px;
            }
            """;

        const string compactCss = """
            @theme { --spacing-control: 4px; }
            Button { padding: var(--spacing-pad); }
            """;

        const string highContrast1 = "Button { border-width: 2px; }";
        const string highContrast2 = "Button { border-width: 3px; }";

        (CSharpCompilation comp, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf2App",
                "Mf2App",
                [],
                [
                    ("/app/ravia.theme.css", nonColorOnlyTheme),
                    ("/app/Styles/Compact.ravia.css", compactCss),
                    ("/app/Styles/high-contrast.ravia.css", highContrast1),
                    ("/app/Styles/high_contrast.ravia.css", highContrast2),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        // Non-color-only ravia.theme.css must NOT emit [assembly: RaviaThemeTokensAttribute].
        string themeSrc = trees.Single(t => t.FilePath.EndsWith("RaviaThemeTokens.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("RaviaThemeTokensAttribute", themeSrc, StringComparison.Ordinal);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            Type providersType = asm.GetType("Mf2App.RaviaStyleProviders")!;
            Type styleTokensType = asm.GetType("Mf2App.RaviaStyleTokens")!;

            var allProviders = (ImmutableStyleProvider[])providersType.GetMethod("CreateAll")!.Invoke(null, [1u, false])!;
            Assert.Equal(4, allProviders.Length);
            Assert.Equal(DesignSystemId.Default, allProviders[0].Id);
            Assert.Equal("Default", allProviders[0].Name);
            Assert.Equal(0, allProviders[0].RuleCount);

            // Implicit Default still gets root non-color tokens; Compact gets overridden 4px alias (Debug static properties).
            Assert.Equal(10f, (float)styleTokensType.GetNestedType("Default")!.GetNestedType("Spacing")!.GetProperty("Pad")!.GetValue(null)!);
            Assert.Equal(4f, (float)styleTokensType.GetNestedType("Compact")!.GetNestedType("Spacing")!.GetProperty("Pad")!.GetValue(null)!);

            var compactProvider = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var ctx = new ComponentStyleContext(compactProvider, StyleTargetId.ForPrimitive("Button"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Assert.Equal(Edges.All(4f), ctx.ResolveRoot(StyleOverride.None, StyleOverride.None).Values.Padding);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_MF3_LibraryManifestEmissionAndTwoIndependentMetadataOnlyConsumers()
    {
        const string libSource = """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Vendor")]
            namespace Vendor.Ui;

            [RaviaStyleTarget("Button")]
            public sealed class Button : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Vendor/Button");
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Meter")]
            [RaviaStylePart("fill")]
            public sealed class Meter : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Vendor/Meter");
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Panel")]
            public sealed class Panel : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Vendor/Panel");
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("InternalChip")]
            internal sealed class InternalChip : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Vendor/InternalChip");
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Tree")]
            [RaviaStylePart("row")]
            public sealed class Tree<TItem> : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Vendor/Tree");
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        const string dottedLibSource = """
            using Ravia;
            namespace Contoso.Controls;

            [RaviaStyleTarget("Slider")]
            [RaviaStylePart("thumb")]
            public sealed class Slider : RaviaComponent
            {
                public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Contoso.Controls/Slider");
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        (byte[] vendorBytes, MetadataReference vendorRef, ImmutableArray<SyntaxTree> vendorTrees) = BuildPrebuiltLibrary("Vendor.Ui", libSource);
        (byte[] contosoBytes, MetadataReference contosoRef, _) = BuildPrebuiltLibrary("Contoso.Controls", dottedLibSource);

        string manifestText = vendorTrees.Single(t => t.FilePath.EndsWith("RaviaStyleManifest.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("Vendor/Button", manifestText, StringComparison.Ordinal);
        Assert.Contains("Vendor/Meter", manifestText, StringComparison.Ordinal);
        Assert.Contains("Vendor/InternalChip", manifestText, StringComparison.Ordinal);
        Assert.Contains("Vendor/Tree", manifestText, StringComparison.Ordinal);

        // Two independently compiled consumers (zero InternalsVisibleTo) styling the prebuilt library differently!
        const string consumerACss = """
            Button { width: 100px; }
            Vendor/Button { width: 180px; }
            Panel { padding: 12px; }
            Vendor/Panel { border-width: 2px; }
            Vendor/Meter { width: 140px; @part fill { background: #112233FF; } }
            Vendor/InternalChip { border-radius: 6px; }
            Contoso.Controls/Slider { @part thumb { border-radius: 99px; } }
            """;

        const string consumerBCss = """
            Button { width: 90px; }
            Vendor/Button { width: 220px; }
            Panel { padding: 4px; }
            """;

        (CSharpCompilation compA, _, ImmutableArray<Diagnostic> genDiagsA, ImmutableArray<Diagnostic> compDiagsA) =
            CompileWithGenerators("ConsumerA", "ConsumerA", [], [("/app/Styles/Default.ravia.css", consumerACss)], [vendorRef, contosoRef]);
        Assert.Empty(genDiagsA);
        Assert.DoesNotContain(compDiagsA, d => d.Severity == DiagnosticSeverity.Error);

        (CSharpCompilation compB, _, ImmutableArray<Diagnostic> genDiagsB, ImmutableArray<Diagnostic> compDiagsB) =
            CompileWithGenerators("ConsumerB", "ConsumerB", [], [("/app/Styles/Default.ravia.css", consumerBCss)], [vendorRef, contosoRef]);
        Assert.Empty(genDiagsB);
        Assert.DoesNotContain(compDiagsB, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytesA = EmitAssemblyBytes(compA);
        byte[] bytesB = EmitAssemblyBytes(compB);
        var extra = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Vendor.Ui"] = vendorBytes,
            ["Contoso.Controls"] = contosoBytes,
        };

        var alcA = new CollectibleAssemblyContext(extra);
        var alcB = new CollectibleAssemblyContext(extra);
        try
        {
            using var msA = new MemoryStream(bytesA);
            using var msB = new MemoryStream(bytesB);
            Assembly asmA = alcA.LoadFromStream(msA);
            Assembly asmB = alcB.LoadFromStream(msB);

            var provA = (ImmutableStyleProvider)asmA.GetType("ConsumerA.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var provB = (ImmutableStyleProvider)asmB.GetType("ConsumerB.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;

            // ravia/Button vs Vendor/Button are distinct in both consumers.
            StyleOverride raviaBtnA = new ComponentStyleContext(provA, StyleTargetId.ForPrimitive("Button"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty).ResolveRoot(StyleOverride.None, StyleOverride.None);
            StyleOverride vendorBtnA = new ComponentStyleContext(provA, StyleTargetId.ForQualified("Vendor/Button"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty).ResolveRoot(StyleOverride.None, StyleOverride.None);
            StyleOverride vendorBtnB = new ComponentStyleContext(provB, StyleTargetId.ForQualified("Vendor/Button"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty).ResolveRoot(StyleOverride.None, StyleOverride.None);
            Assert.Equal(Dimension.Px(100f), raviaBtnA.Values.Width);
            Assert.Equal(Dimension.Px(180f), vendorBtnA.Values.Width);
            Assert.Equal(Dimension.Px(220f), vendorBtnB.Values.Width);

            // Bare Panel and qualified Vendor/Panel merged into Vendor/Panel!
            StyleOverride panelA = new ComponentStyleContext(provA, StyleTargetId.ForQualified("Vendor/Panel"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty).ResolveRoot(StyleOverride.None, StyleOverride.None);
            Assert.Equal(Edges.All(12f), panelA.Values.Padding);
            Assert.Equal(2f, panelA.Values.BorderWidth);

            // Meter @part fill, InternalChip, and dotted Contoso.Controls/Slider @part thumb.
            var meterCtx = new ComponentStyleContext(provA, StyleTargetId.ForQualified("Vendor/Meter"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), meterCtx.ResolvePart(StylePartId.FromName("fill"), StyleOverride.None, StyleOverride.None).Values.Background);
            Assert.True(provA.HasTarget(StyleTargetId.ForQualified("Vendor/InternalChip")));
            var sliderCtx = new ComponentStyleContext(provA, StyleTargetId.ForQualified("Contoso.Controls/Slider"), StyleVariantId.None, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Assert.Equal(Corners.All(99f), sliderCtx.ResolvePart(StylePartId.FromName("thumb"), StyleOverride.None, StyleOverride.None).Values.BorderRadius);
        }
        finally
        {
            alcA.Unload();
            alcB.Unload();
        }
    }

    [Fact]
    public void B9b_MF4_UnknownAmbiguousTargetsUnpublishedPartsAndHashCollisionsDiagnoseAndSuppressCodegen()
    {
        (_, MetadataReference lib1Ref, _) = BuildPrebuiltLibrary("LibOne", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("LibOne")]
            namespace LibOne;
            [RaviaStyleTarget("Card")]
            [RaviaStylePart("header")]
            public sealed class Card : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
            """);

        (_, MetadataReference lib2Ref, _) = BuildPrebuiltLibrary("LibTwo", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("LibTwo")]
            namespace LibTwo;
            [RaviaStyleTarget("Card")]
            public sealed class Card : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
            """);

        // 1. Unknown target, ambiguous bare Card, unknown qualified alias, unpublished @part -> RAV094 & RAV095 + 0 provider trees!
        const string badCss = """
            GhostControl { width: 50px; }
            Card { width: 100px; }
            LibOne/Card { @part nonexistent { width: 10px; } }
            MissingLib/Card { width: 10px; }
            """;

        (_, ImmutableArray<SyntaxTree> badTrees, ImmutableArray<Diagnostic> badDiags, _) =
            CompileWithGenerators("Mf4BadApp", "Mf4BadApp", [], [("/app/Styles/Default.ravia.css", badCss)], [lib1Ref, lib2Ref]);

        Assert.Contains(badDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("GhostControl", StringComparison.Ordinal));
        Assert.Contains(badDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("ambiguous", StringComparison.OrdinalIgnoreCase) && d.GetMessage().Contains("LibOne/Card", StringComparison.Ordinal) && d.GetMessage().Contains("LibTwo/Card", StringComparison.Ordinal));
        Assert.Contains(badDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("MissingLib/Card", StringComparison.Ordinal));
        Assert.Contains(badDiags, d => d.Id == "RAV095" && d.GetMessage().Contains("nonexistent", StringComparison.Ordinal));
        Assert.DoesNotContain(badTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));

        // 2. Deterministic 64-bit hash collision via injectable StyleHashFunc -> RAV099 + 0 provider trees!
        static ulong CollidingHash(string domain, string name, bool lower) =>
            string.Equals(domain, "target:", StringComparison.Ordinal) &&
            (string.Equals(name, "LibOne/Card", StringComparison.Ordinal) || string.Equals(name, "LibTwo/Card", StringComparison.Ordinal))
                ? 0xDEADBEEFCAFEBABEUL
                : Ravia.Compiler.Styling.StyleIdentityHash.Compute(domain, name, lower);

        const string validCss = """
            LibOne/Card { width: 100px; }
            LibTwo/Card { width: 200px; }
            """;

        (_, ImmutableArray<SyntaxTree> colTrees, ImmutableArray<Diagnostic> colDiags, _) =
            CompileWithGenerators("Mf4ColApp", "Mf4ColApp", [], [("/app/Styles/Default.ravia.css", validCss)], [lib1Ref, lib2Ref], hashFunc: CollidingHash);

        Assert.Contains(colDiags, d => d.Id == "RAV099");
        Assert.DoesNotContain(colTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));

        // 3. Forbidden "ravia" library alias diagnoses RAV094.
        (_, _, ImmutableArray<Diagnostic> reservedAliasDiags, _) =
            CompileWithGenerators("BadAliasLib", "BadAliasLib", ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("ravia")]
                namespace BadAliasLib;
                [RaviaStyleTarget("Widget")]
                public sealed class Widget : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """], []);
        Assert.Contains(reservedAliasDiags, d => d.Id == "RAV094");
    }

    [Fact]
    public void B9b_MF5_DirectRazorPublicClassValidationMissingSystemImplicitDefaultCaseSensitivityAndWebSafety()
    {
        const string defaultCss = ".surface { border-width: 1px; }";
        const string glassCss = """
            .glass { @apply backdrop-glass-md shadow-inner; background: #FFFFFF20; }
            .surface { @apply glass; }
            """;
        const string compactCss = ".surface { border-width: 0px; }";

        // 1. Referencing private helper .glass directly from Razor diagnoses RAV096 naming missing systems (Compact, Default).
        (_, _, ImmutableArray<Diagnostic> privateDiags, _) = CompileWithGenerators(
            "Mf5PrivateApp",
            "Mf5App",
            [],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/View.ravia", "<Box Class=\"glass rounded-xl\" />"),
            ]);
        Diagnostic rav096 = Assert.Single(privateDiags, d => d.Id == "RAV096");
        Assert.Contains("Compact", rav096.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Default", rav096.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("/app/View.ravia", rav096.Location.GetLineSpan().Path);
        Assert.DoesNotContain(privateDiags, d => d.Id == "RAV010");

        // 2. Omitting Styles/Default.ravia.css makes implicit Default missing .surface -> RAV096 naming Default.
        (_, _, ImmutableArray<Diagnostic> implicitDiags, _) = CompileWithGenerators(
            "Mf5ImplicitApp",
            "Mf5App",
            [],
            [
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/View.ravia", "<Box Class=\"surface rounded-xl\" />"),
            ]);
        Diagnostic implicitRav096 = Assert.Single(implicitDiags, d => d.Id == "RAV096");
        Assert.Contains("Default", implicitRav096.GetMessage(), StringComparison.Ordinal);

        // 3. Case-sensitivity preserved: Class="Surface" does NOT match .surface -> RAV010.
        (_, _, ImmutableArray<Diagnostic> caseDiags, _) = CompileWithGenerators(
            "Mf5CaseApp",
            "Mf5App",
            [],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/View.ravia", "<Box Class=\"Surface rounded-xl\" />"),
            ]);
        Assert.Contains(caseDiags, d => d.Id == "RAV010");
        Assert.DoesNotContain(caseDiags, d => d.Id == "RAV096");

        // 4. Prefixed public class -> RAV098; <RichText><Span Class="surface"> -> RAV036.
        (_, _, ImmutableArray<Diagnostic> prefixAndSpanDiags, _) = CompileWithGenerators(
            "Mf5PrefApp",
            "Mf5App",
            [],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/View.ravia", "<Col><Box Class=\"hover:surface\" /><RichText><Span Class=\"surface\">hi</Span></RichText></Col>"),
            ]);
        Assert.Contains(prefixAndSpanDiags, d => d.Id == "RAV098");
        Assert.Contains(prefixAndSpanDiags, d => d.Id == "RAV036");

        // 5. T3 stylesheet error causes ZERO cascading CS0103 in .ravia.g.cs because StyleClassId is emitted inline.
        (_, _, ImmutableArray<Diagnostic> cascadeGenDiags, ImmutableArray<Diagnostic> cascadeCompDiags) = CompileWithGenerators(
            "Mf5NoCascadeApp",
            "Mf5App",
            [],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss + "\nUnknownTarget { width: 10px; }"),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/View.ravia", "<Box Class=\"surface rounded-xl\" />"),
            ]);
        Assert.Contains(cascadeGenDiags, d => d.Id == "RAV094");
        Assert.DoesNotContain(cascadeCompDiags, d => d.Id == "CS0103");
    }

    [Fact]
    public void B9b_MF6_GlassToCompactSwitchClearsGlassEffectsAndPreservesLocalRadiusOnCompiledRazorView()
    {
        const string defaultCss = ".surface { border-width: 1px; border-radius: 8px; }";
        const string glassCss = """
            .glass {
                @apply backdrop-glass-md shadow-inner;
                background: #FFFFFF20;
                border-width: 1px;
                border-color: #FFFFFF40;
            }
            .surface {
                @apply glass;
                @apply hover:bg-[#112233FF];
            }
            """;
        const string compactCss = ".surface { border-width: 0px; }";

        const string customPanelSource = """
            using Ravia;
            namespace Mf6App;
            public sealed class StyledPanel : RaviaComponent
            {
                [Parameter] public StyleClassId PublicClass { get; set; }
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentStyleContext ctx = b.GetComponentStyle();
                    StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, Style, PublicClass);
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, in resolved);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, in resolved);
                }
            }
            """;

        const string razorView = """
            <Col>
                <Box Class="surface rounded-xl" />
                <StyledPanel Class="surface rounded-xl" />
            </Col>
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf6App",
                "Mf6App",
                [customPanelSource],
                [
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                    ("/app/Styles/Compact.ravia.css", compactCss),
                    ("/app/CardView.ravia", razorView),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            Type providersType = asm.GetType("Mf6App.RaviaStyleProviders")!;
            var glass = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf6App.CardView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;

            // Frame 1: Glass active -> Box & StyledPanel get LiquidGlass + InnerShadow + 1px border + local rounded-xl (14f).
            host.AttachStyleProvider(glass);
            host.BeginRenderFrame();
            FrameBuilder fbGlass = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fbGlass, rootId);
            host.PruneUnvisitedChildren();

            ReadOnlySpan<ElementNode> glassNodes = arena.ActiveNodes;
            // Node 0 = Col, Node 1 = Box, Node 2 = StyledPanel's Box
            Assert.True(glassNodes.Length >= 3);
            Assert.Equal(14f, glassNodes[1].Style.BorderRadius.TopLeft);
            Assert.Equal(1f, glassNodes[1].Style.BorderWidth);
            Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), glassNodes[1].Style.Background);
            Assert.True(arena.TryGetNodeEffect(1u, out NodeEffectExt glassBoxFx));
            Assert.Equal(1, glassBoxFx.FxDescriptorCount);
            Assert.Equal(1, glassBoxFx.InnerShadowCount);
            Assert.Equal(14f, glassNodes[2].Style.BorderRadius.TopLeft);
            Assert.True(arena.TryGetNodeEffect(2u, out NodeEffectExt glassPanelFx));
            Assert.Equal(1, glassPanelFx.FxDescriptorCount);

            // Frame 2: Switch Glass -> Compact without remounting!
            host.AttachStyleProvider(compact);
            host.BeginRenderFrame();
            FrameBuilder fbCompact = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fbCompact, rootId);
            host.PruneUnvisitedChildren();

            ReadOnlySpan<ElementNode> compactNodes = arena.ActiveNodes;
            Assert.True(compactNodes.Length >= 3);
            // Local rounded-xl (14f) preserved, border-width becomes 0f, Glass background & FX completely cleared!
            Assert.Equal(14f, compactNodes[1].Style.BorderRadius.TopLeft);
            Assert.Equal(0f, compactNodes[1].Style.BorderWidth);
            Assert.Equal(ColorToken.Transparent, compactNodes[1].Style.Background);
            Assert.False(arena.TryGetNodeEffect(1u, out _));
            Assert.Equal(14f, compactNodes[2].Style.BorderRadius.TopLeft);
            Assert.False(arena.TryGetNodeEffect(2u, out _));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_MF7_ZeroStyleFastPathIncrementalCachingAndHotReloadStaticFactories()
    {
        // 1. Zero-style app emits 0 provider/manifest trees and identical .ravia.g.cs compared to running ONLY RaviaRazorGenerator (R14).
        const string noStyleMarkup = """
            <Row Class="text-center md:text-left cursor-grab p-4 rounded-xl">
                <Button OnClick="@OnTap" Class="bg-accent hover:bg-danger"><Text>Go</Text></Button>
            </Row>
            @code { private void OnTap() { } }
            """;
        (_, ImmutableArray<SyntaxTree> noStyleTrees, ImmutableArray<Diagnostic> noStyleDiags, ImmutableArray<Diagnostic> noStyleCompDiags) =
            CompileWithGenerators("NoStyleApp", "NoStyleApp", [], [("/app/Home.ravia", noStyleMarkup)]);
        Assert.Empty(noStyleDiags);
        Assert.DoesNotContain(noStyleCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(noStyleTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(noStyleTrees, t => t.FilePath.EndsWith("RaviaStyleManifest.g.cs", StringComparison.Ordinal));

        // Compare byte-for-byte against RaviaRazorGenerator run alone AND against the checked-in golden snapshot (R5).
        CSharpCompilation baseComp = CreateStrictCompilation("NoStyleApp", []);
        GeneratorDriver soloDriver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("/app/Home.ravia", noStyleMarkup)],
            parseOptions: CreateParseOptions(),
            optionsProvider: new ProjectOptionsProvider("NoStyleApp", "/app"));
        soloDriver = soloDriver.RunGeneratorsAndUpdateCompilation(baseComp, out _, out ImmutableArray<Diagnostic> soloDiags);
        Assert.Empty(soloDiags);
        string soloHomeSrc = soloDriver.GetRunResult().GeneratedTrees
            .Single(t => t.FilePath.EndsWith("Home.ravia.g.cs", StringComparison.Ordinal)).ToString();
        string combinedHomeSrc = noStyleTrees
            .Single(t => t.FilePath.EndsWith("Home.ravia.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Equal(soloHomeSrc, combinedHomeSrc);
        Assert.DoesNotContain("ActiveStyleProvider", combinedHomeSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("__pcResolved", combinedHomeSrc, StringComparison.Ordinal);

        string goldenPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..",
            "Golden",
            "B9b_MF7_ZeroStyleHome.expected.txt"));
        string normalizedActual = combinedHomeSrc.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.True(File.Exists(goldenPath), $"Missing checked-in MF7 golden file: {goldenPath}");
        string normalizedExpected = File.ReadAllText(goldenPath).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(normalizedExpected, normalizedActual);

        // 2. Generated provider code has zero `static readonly` style/patch fields and zero anonymous closures.
        (_, ImmutableArray<SyntaxTree> styledTrees, ImmutableArray<Diagnostic> styledDiags, _) =
            CompileWithGenerators("HotReloadApp", "HotReloadApp", [], [("/app/Styles/Default.ravia.css", "Button { @apply px-4 py-2; }")]);
        Assert.Empty(styledDiags);
        string providerSrc = styledTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("static readonly global::Ravia.Style", providerSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly global::Ravia.StyleOverride", providerSrc, StringComparison.Ordinal);
        Assert.Contains("ResetCache()", providerSrc, StringComparison.Ordinal);

        // 3. Incremental caching: unrelated C# edit leaves RaviaStylesheet.ResolvedCatalog Cached/Unchanged.
        CSharpParseOptions parseOpts = CreateParseOptions(isDebug: true);
        CSharpCompilation comp1 = CreateStrictCompilation("CacheApp", ["namespace CacheApp; public sealed class Foo { public int X => 1; }"]);
        var styleText = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", "Button { width: 100px; }");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaStylesheetGenerator().AsSourceGenerator()],
            additionalTexts: [styleText],
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider("CacheApp", "/app"),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(comp1);
        SyntaxTree updatedTree = CSharpSyntaxTree.ParseText("namespace CacheApp; public sealed class Foo { public int X => 2; }", parseOpts, path: "/app/Src0.cs");
        CSharpCompilation comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees[0], updatedTree);
        driver = driver.RunGenerators(comp2);

        GeneratorRunResult genResult = driver.GetRunResult().Results[0];
        Assert.True(genResult.TrackedSteps.TryGetValue("RaviaStylesheet.ResolvedCatalog", out ImmutableArray<IncrementalGeneratorRunStep> steps));
        Assert.All(steps, s => Assert.All(s.Outputs, o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected Cached/Unchanged on unrelated C# edit, got {o.Reason}.")));
    }

    [Fact]
    public void B9b_MF8_SteadyStateZeroGcExecutionOnGeneratedProvidersAndCompiledPublicClassView()
    {
        const string defaultCss = ".surface { border-width: 1px; } .elevated { border-radius: 10px; } Button { padding: 8px 16px; }";
        const string glassCss = ".glass { @apply backdrop-glass-md shadow-inner; background: #FFFFFF20; } .surface { @apply glass hover:bg-[#112233FF] md:p-6; } .elevated { border-radius: 12px; } Button { @apply glass px-4 py-2; }";
        const string compactCss = ".surface { border-width: 0px; } .elevated { border-radius: 4px; } Button { padding: 4px 8px; width: 120px; }";

        // R14: Exercise hover:, md:, multi-class, and dynamic Style="@_ov" inside the 0 B steady-state GC loop.
        const string mf8View = """
            <Col>
                <Box Class="surface rounded-xl" />
                <Button Class="surface elevated bg-accent md:bg-success hover:bg-danger" Style="@_ov" @key="@("btn")">Action</Button>
                <Text>Zero GC</Text>
            </Col>
            @code {
                private readonly Ravia.StyleOverride _ov = Ravia.StyleOverride.Empty.WithWidth(Ravia.Dimension.Px(160f));
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "Mf8GcApp",
                "Mf8GcApp",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                    ("/app/Styles/Compact.ravia.css", compactCss),
                    ("/app/ZeroGcView.ravia", mf8View),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            Type providersType = asm.GetType("Mf8GcApp.RaviaStyleProviders")!;
            var glass = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("Mf8GcApp.ZeroGcView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snapIdle = default;

            // Warm up both providers, viewport width >= md, hover state, and switching path.
            for (int i = 0; i < 4; i++)
            {
                host.AttachStyleProvider((i & 1) == 0 ? glass : compact);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(900f, 600f, 1f, in snapIdle, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            uint btnKey = arena.ActiveNodes[2].StableKey;
            var snapHovered = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: btnKey);
            for (int i = 0; i < 4; i++)
            {
                host.AttachStyleProvider((i & 1) == 0 ? glass : compact);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(900f, 600f, 1f, in snapHovered, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
            {
                host.AttachStyleProvider((i & 1) == 0 ? glass : compact);
                host.BeginRenderFrame();
                InteractionSnapshot activeSnap = (i & 1) == 0 ? snapHovered : snapIdle;
                FrameBuilder fb = arena.BeginFrame((i & 2) == 0 ? 900f : 500f, 600f, 1f, in activeSnap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_MatrixAudit_CustomComponentEdgeCasesLocalBucketsDynamicStyleManifestErrorsAndWebSafeEmit()
    {
        const string themeWithReservedColor = """
            @theme {
                --color-spacing: #112233;
                --color-radius: #223344;
                --color-font-size: #334455;
                --spacing-control: 8px;
                --radius-control: 6px;
                --font-size-body: 14px;
            }
            """;

        const string defaultCss = ".surface { border-width: 1px; } .panel { border-width: 1px; } .elevated { border-radius: 10px; }";
        const string glassCss = """
            .glass { @apply backdrop-glass-md shadow-inner; background: #FFFFFF20; border-width: 1px; }
            .surface { @apply glass hover:bg-[#112233FF]; }
            .panel { @apply glass; }
            .elevated { border-radius: 12px; }
            """;
        const string compactCss = ".surface { border-width: 0px; } .panel { border-width: 0px; } .elevated { border-radius: 4px; }";

        const string componentsSource = """
            using Ravia;
            namespace MatrixApp;

            public sealed class StyleOnlyCard : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, Style);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, Style);
                }
            }

            public sealed class PublicClassOnlyBadge : RaviaComponent
            {
                [Parameter] public StyleClassId PublicClass { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentStyleContext ctx = b.GetComponentStyle();
                    StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, PublicClass);
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, in resolved);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, in resolved);
                }
            }
            """;

        const string matrixView = """
            <Col>
                <Box Class="surface hover:border-2 md:p-6 rounded-xl" Style="@_dynOverride" />
                <Box Class="@(_flag ? "surface rounded-xl" : "elevated")" Style="@_dynStyle" />
                <StyleOnlyCard Class="panel rounded-xl" />
                <PublicClassOnlyBadge Class="surface" />
            </Col>
            @code {
                private bool _flag = true;
                private Ravia.Style _dynStyle = Ravia.Style.Default with { Width = Ravia.Dimension.Px(180f) };
                private Ravia.StyleOverride _dynOverride = Ravia.StyleOverride.Empty.WithWidth(Ravia.Dimension.Px(200f));
            }
            """;

        // 1. Compiles cleanly with reserved color names (--color-spacing/--color-radius/--color-font-size),
        //    local ILocalStyleBuckets, conditional public class, both Style/StyleOverride dynamic exprs,
        //    StyleOnlyCard, and PublicClassOnlyBadge!
        (CSharpCompilation comp, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "MatrixApp",
                "MatrixApp",
                [componentsSource],
                [
                    ("/app/ravia.theme.css", themeWithReservedColor),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                    ("/app/Styles/Compact.ravia.css", compactCss),
                    ("/app/MatrixView.ravia", matrixView),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        // Execute ResetCache / TryCreate / TryGet / CreateAllIds + StyleOnlyCard Glass -> Compact switch!
        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            Type providersType = asm.GetType("MatrixApp.RaviaStyleProviders")!;
            Type designSystemsType = asm.GetType("MatrixApp.DesignSystems")!;

            var ids = (DesignSystemId[])designSystemsType.GetMethod("CreateAllIds")!.Invoke(null, null)!;
            Assert.Equal(3, ids.Length);

            var glass1 = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            providersType.GetMethod("ResetCache")!.Invoke(null, null);
            var glass2 = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            Assert.NotSame(glass1, glass2);

            object?[] tryGetArgs = [ids[1], null];
            Assert.True((bool)providersType.GetMethod("TryGet")!.Invoke(null, tryGetArgs)!);
            Assert.NotNull(tryGetArgs[1]);

            var compact = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("MatrixApp.MatrixView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;

            host.AttachStyleProvider(glass2);
            host.BeginRenderFrame();
            FrameBuilder fb1 = arena.BeginFrame(900f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb1, rootId);
            host.PruneUnvisitedChildren();
            // Node 0=Col, 1=Box1 (md:p-6 -> 24px, StyleOverride.Width=200px, Glass FX), 2=Box2 (conditional surface + full Style replacement), 3=StyleOnlyCard, 4=PublicClassOnlyBadge
            Assert.Equal(Dimension.Px(200f), arena.ActiveNodes[1].Style.Width);
            Assert.Equal(Edges.All(24f), arena.ActiveNodes[1].Style.Padding);
            Assert.Equal(Dimension.Px(180f), arena.ActiveNodes[2].Style.Width);
            Assert.True(arena.TryGetNodeEffect(1u, out _));
            Assert.True(arena.TryGetNodeEffect(2u, out _));
            Assert.True(arena.TryGetNodeEffect(3u, out _));
            Assert.True(arena.TryGetNodeEffect(4u, out _));

            host.AttachStyleProvider(compact);
            host.BeginRenderFrame();
            FrameBuilder fb2 = arena.BeginFrame(900f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb2, rootId);
            host.PruneUnvisitedChildren();
            Assert.False(arena.TryGetNodeEffect(1u, out _));
            Assert.Equal(14f, arena.ActiveNodes[1].Style.BorderRadius.TopLeft);
            Assert.False(arena.TryGetNodeEffect(3u, out _));
            Assert.Equal(14f, arena.ActiveNodes[3].Style.BorderRadius.TopLeft);
            Assert.False(arena.TryGetNodeEffect(4u, out _));
        }
        finally
        {
            alc.Unload();
        }

        // 2. Custom component error matrix: duplicate PublicClass -> RAV098, PublicClass-only + local utility -> RAV026.
        (_, _, ImmutableArray<Diagnostic> dupPcDiags, _) = CompileWithGenerators(
            "DupPcApp",
            "MatrixApp",
            [componentsSource],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/BadView.ravia", "<Col><PublicClassOnlyBadge Class=\"surface\" PublicClass=\"@global::Ravia.StyleClassId.None\" /><PublicClassOnlyBadge Class=\"surface rounded-xl\" /></Col>"),
            ]);
        Assert.Contains(dupPcDiags, d => d.Id == "RAV098");
        Assert.Contains(dupPcDiags, d => d.Id == "RAV026");

        // 3. Manifest attribute validation errors: non-RaviaComponent [RaviaStyleTarget] -> RAV094, orphan [RaviaStylePart] -> RAV095, duplicate target -> RAV094.
        (_, _, ImmutableArray<Diagnostic> manifestErrDiags, _) = CompileWithGenerators(
            "BadManifestLib",
            "BadManifestLib",
            ["""
                using Ravia;
                namespace BadManifestLib;
                [RaviaStyleTarget("NotAComponent")]
                public sealed class NotAComponent { }

                [RaviaStylePart("orphan")]
                public sealed class OrphanPart : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }

                [RaviaStyleTarget("Dup")]
                public sealed class DupA : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }

                [RaviaStyleTarget("Dup")]
                public sealed class DupB : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            []);
        Assert.Contains(manifestErrDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("NotAComponent", StringComparison.Ordinal));
        Assert.Contains(manifestErrDiags, d => d.Id == "RAV095" && d.GetMessage().Contains("orphan", StringComparison.Ordinal));
        Assert.Contains(manifestErrDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("duplicate", StringComparison.OrdinalIgnoreCase));

        // 4. RaviaEmitWeb=true safety: StyleSetupCode for StyleOnlyCard/PublicClassOnlyBadge must NOT emit FrameBuilder.ActiveStyleProvider inside RenderWeb!
        const string webStubs = """
            namespace Ravia.Web
            {
                public interface IRaviaWebRenderable { void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId); }
                public enum WebNodeKind : byte { Root = 0, Row = 1, Col = 2, Box = 3, Text = 4 }
                public ref struct WebTreeBuilder
                {
                    public bool IsBreakpointActive(global::Ravia.ResponsiveBreakpoints bp) => false;
                    public int OpenElement(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                    public void CloseElement() { }
                    public bool TryGetChild<T>(global::Ravia.ComponentId owner, uint site, uint key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? child, out global::Ravia.ComponentId childId) where T : class { child = null; childId = default; return false; }
                    public global::Ravia.ComponentId MountChild(global::Ravia.ComponentId owner, uint site, uint key, global::Ravia.RaviaComponent child) => default;
                    public void RenderChild(global::Ravia.RaviaComponent child, global::Ravia.ComponentId id, bool changed, bool forceRender = false) { }
                    public global::Ravia.ComponentId OwnerId => default;
                }
            }
            """;
        (_, ImmutableArray<SyntaxTree> webTrees, ImmutableArray<Diagnostic> webGenDiags, ImmutableArray<Diagnostic> webCompDiags) = CompileWithGenerators(
            "WebSafeApp",
            "MatrixApp",
            [componentsSource, webStubs],
            [
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
                ("/app/Styles/Compact.ravia.css", compactCss),
                ("/app/WebView.ravia", "<Col><StyleOnlyCard Class=\"panel rounded-xl\" /><StyleOnlyCard Class=\"@(ConstFlag ? \"panel\" : \"elevated\")\" /><PublicClassOnlyBadge Class=\"@(_flag ? \"surface\" : \"elevated\")\" /></Col>@code { private const bool ConstFlag = true; private bool _flag = true; }"),
            ],
            emitWeb: true);
        Assert.Empty(webGenDiags);
        Assert.DoesNotContain(webCompDiags, d => d.Id == "CS1061");
        Assert.DoesNotContain(webCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string webViewSrc = webTrees.Single(t => t.FilePath.EndsWith("WebView.ravia.g.cs", StringComparison.Ordinal)).ToString();
        int renderWebIdx = webViewSrc.IndexOf("RenderWeb(", StringComparison.Ordinal);
        Assert.True(renderWebIdx >= 0, "Expected RenderWeb method to be emitted.");
        string renderWebBody = webViewSrc.Substring(renderWebIdx);
        Assert.DoesNotContain("ActiveStyleProvider", renderWebBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ComponentStyleContext", renderWebBody, StringComparison.Ordinal);
    }
}
