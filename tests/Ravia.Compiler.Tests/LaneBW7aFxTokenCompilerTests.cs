using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW7aFxTokenCompilerTests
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

    private sealed class OptionsProvider(string rootNamespace, string projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation Updated) RunGenerator(
        (string Path, string Content)[] additionalFiles,
        string[]? extraCSharpSources = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] extraTrees = extraCSharpSources is null
            ? []
            : extraCSharpSources.Select(s => CSharpSyntaxTree.ParseText(s, parseOpts)).ToArray();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(extraTrees)
            .AddReferences(MetadataReference.CreateFromFile(typeof(Ravia.Bridge.WindowMaterial).Assembly.Location));

        var additional = new AdditionalText[additionalFiles.Length];
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(additionalFiles[i].Path, additionalFiles[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: new OptionsProvider("TestApp", "/app"));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult().GeneratedTrees, genDiags, (CSharpCompilation)updatedComp);
    }

    private static Assembly EmitAssembly(CSharpCompilation compilation)
    {
        using var ms = new MemoryStream();
        var emitResult = compilation.Emit(ms);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));
        return Assembly.Load(ms.ToArray());
    }

    // Must-Fail Matrix Row #1
    [Fact]
    public void FxTokens_AllSevenFamilies_CompileToExactNodeFxPatchAndHotReloadStaticMethods()
    {
        const string ravia = """
            <Col Class="p-2 gap-2">
                <Box Class="backdrop-glass shadow-inner-md shadow-inner-black/40 bg-dither bg-grain-md animate-shimmer-fast shimmer-accent ring-glow-lg ring-glow-danger" />
                <Box Class="backdrop-fluted-h bg-grain-[0.1] animate-shimmer-[1.5] ring-glow-[12px]" />
                <Box Class="backdrop-glass-[18px] bg-dither-none bg-grain-none animate-shimmer-none ring-glow-none shadow-inner-none" />
                <Box Class="backdrop-fluted-[32] animate-none" />
                <Box Class="backdrop-glass-none backdrop-fluted-none backdrop-glass-[0px] bg-grain-[0] animate-shimmer-[0] ring-glow-[0px]" />
            </Col>
            """;

        var (trees, diags, updated) = RunGenerator([("/app/FxAll.ravia", ravia)]);
        Assert.Empty(diags);
        string generated = trees.Single(t => t.FilePath.EndsWith("FxAll.ravia.g.cs", StringComparison.Ordinal)).ToString();

        // Hot Reload invariant: static methods only, never static readonly fields for NodeFxPatch.
        Assert.Contains("private static global::Ravia.NodeFxPatch FxPatch_N", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly global::Ravia.NodeFxPatch", generated, StringComparison.Ordinal);
        Assert.Contains("b.ApplyNodeFxPatch(", generated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(updated);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestApp.FxAll")!)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId compId = host.MountRoot(comp);
        InteractionSnapshot emptySnap = default;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in emptySnap, host);
        host.RenderRoot(ref fb, compId);
        host.PruneUnvisitedChildren();

        // Node 0 = Col, Node 1 = Box #1 (all 7 families active)
        Assert.True(arena.TryGetNodeEffect(1u, out NodeEffectExt ext1));
        Assert.True((ext1.Flags & NodeEffectFlags.BackdropActive) != 0);
        Assert.Equal((byte)1, ext1.InnerShadowCount);
        ReadOnlySpan<InnerShadow> inners1 = arena.GetNodeInnerShadows(1u);
        Assert.Equal(3f, inners1[0].OffsetY);
        Assert.Equal(10f, inners1[0].BlurPx);
        Assert.Equal(0x00000066u, inners1[0].Color.LiteralRgba8);

        ReadOnlySpan<GpuFxDescriptor> fxs1 = arena.GetNodeFxDescriptors(1u);
        Assert.Equal(4, fxs1.Length); // LiquidGlass + DitherGrain + Shimmer + RingGlow
        Assert.Equal(GpuFxKind.LiquidGlass, fxs1[0].Kind);
        Assert.Equal(14f, fxs1[0].Param0);
        Assert.Equal(0.45f, fxs1[0].Param3);

        Assert.Equal(GpuFxKind.DitherGrain, fxs1[1].Kind);
        Assert.True((fxs1[1].Flags & (GpuFxFlags.Dither | GpuFxFlags.Grain)) == (GpuFxFlags.Dither | GpuFxFlags.Grain));
        Assert.Equal(0.08f, fxs1[1].Param3);

        Assert.Equal(GpuFxKind.Shimmer, fxs1[2].Kind);
        Assert.Equal(2.0f, fxs1[2].Param2);
        Assert.Equal((ushort)ThemeColorId.Accent, fxs1[2].Color0.PaletteIndex);

        Assert.Equal(GpuFxKind.RingGlow, fxs1[3].Kind);
        Assert.Equal(14f, fxs1[3].Param0);
        Assert.Equal(1.35f, fxs1[3].Intensity);
        Assert.Equal((ushort)ThemeColorId.Danger, fxs1[3].Color0.PaletteIndex);

        // Node 2 = Box #2 (fluted-h + arbitrary grain/shimmer/ring-glow)
        ReadOnlySpan<GpuFxDescriptor> fxs2 = arena.GetNodeFxDescriptors(2u);
        Assert.Equal(4, fxs2.Length);
        Assert.Equal(GpuFxKind.FlutedGlass, fxs2[0].Kind);
        Assert.Equal(24f, fxs2[0].Param0);
        Assert.True(MathF.Abs(fxs2[0].Param2 - (MathF.PI * 0.5f)) < 0.001f);
        Assert.Equal(GpuFxKind.DitherGrain, fxs2[1].Kind);
        Assert.Equal(0.1f, fxs2[1].Param3);
        Assert.Equal(GpuFxKind.Shimmer, fxs2[2].Kind);
        Assert.Equal(1.5f, fxs2[2].Param2);
        Assert.Equal(GpuFxKind.RingGlow, fxs2[3].Kind);
        Assert.Equal(12f, fxs2[3].Param0);

        // Node 3 = Box #3 (bevel 18px + all other channels cleared)
        ReadOnlySpan<GpuFxDescriptor> fxs3 = arena.GetNodeFxDescriptors(3u);
        Assert.Equal(1, fxs3.Length);
        Assert.Equal(GpuFxKind.LiquidGlass, fxs3[0].Kind);
        Assert.Equal(18f, fxs3[0].Param0);

        // Node 4 = Box #4 (fluted-[32] + animate-none)
        ReadOnlySpan<GpuFxDescriptor> fxs4 = arena.GetNodeFxDescriptors(4u);
        Assert.Equal(1, fxs4.Length);
        Assert.Equal(GpuFxKind.FlutedGlass, fxs4[0].Kind);
        Assert.Equal(32f, fxs4[0].Param0);
    }

    // Must-Fail Matrix Row #2
    [Fact]
    public void FxTokens_VariantsColorInheritanceDynamicRvalueAndCustomComponent_PreserveCascade()
    {
        const string customCardCs = """
            using Ravia;
            namespace TestApp;
            public sealed class GlassCardHost : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentId selfId = b.OwnerId;
                    Style s = Ravia.Style.Default;
                    Style.ApplyTo(ref s);
                    uint n = b.Box(in s, selfId.Value, 1u);
                    StyleOverride ov = Style;
                    if (ov.HasEffects) b.ApplyStyleOverrideEffects(n, in ov);
                    if (ov.HasFxPatch) b.ApplyStyleOverrideFx(n, in ov);
                }
            }
            """;

        const string ravia = """
            <Col Class="p-2 gap-2">
                <Button Class="ring-glow ring-glow-accent hover:ring-glow-lg shadow-inner-sm shadow-inner-danger hover:shadow-inner-lg animate-shimmer shimmer-accent hover:animate-shimmer-fast" />
                <Box Class="backdrop-glass hover:backdrop-blur-none" />
                <Box Class="backdrop-glass" Style="@(StyleOverride.Empty.WithBackdropBlur(0f))" />
                <Box Style="@(StyleOverride.Empty.WithLiquidGlass(bevelWidthPx: 22f))" />
                <GlassCardHost Class="backdrop-glass-lg bg-dither animate-shimmer ring-glow-accent" />
                <Box Class="@(_flag ? "ring-glow ring-glow-danger hover:ring-glow-xl" : "ring-glow-none")" />
            </Col>
            @code {
                public bool _flag = true;
            }
            """;

        var (trees, diags, updated) = RunGenerator([("/app/CascadeFx.ravia", ravia)], [customCardCs]);
        Assert.Empty(diags);
        string generated = trees.Single(t => t.FilePath.EndsWith("CascadeFx.ravia.g.cs", StringComparison.Ordinal)).ToString();

        // Confirm dynamic rvalue call omits 'in' modifier at call site (no CS8156).
        Assert.Contains("__RaviaApplyDynamicFx(ref b,", generated, StringComparison.Ordinal);
        Assert.Contains("fxPatch: new global::Ravia.NodeFxPatch(", generated, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(updated);
        var host = new ComponentHost();
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestApp.CascadeFx")!)!;
        ComponentId rootId = host.MountRoot(comp);

        // Frame 1: not hovered -> verify base + dynamic rvalue + custom component fxPatch.
        using var arena = new FrameArena();
        InteractionSnapshot idle = default;
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(900f, 600f, 1f, in idle, host);
        host.RenderRoot(ref fb1, rootId);

        // Node 1 = Button (base ring-glow-accent + shadow-inner-danger + shimmer-accent)
        ReadOnlySpan<GpuFxDescriptor> btnBase = arena.GetNodeFxDescriptors(1u);
        Assert.Equal(2, btnBase.Length);
        Assert.Equal(GpuFxKind.Shimmer, btnBase[0].Kind);
        Assert.Equal(1.0f, btnBase[0].Param2);
        Assert.Equal((ushort)ThemeColorId.Accent, btnBase[0].Color0.PaletteIndex);
        Assert.Equal(GpuFxKind.RingGlow, btnBase[1].Kind);
        Assert.Equal(8f, btnBase[1].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, btnBase[1].Color0.PaletteIndex);

        // Node 2 = Box (base backdrop-glass active)
        Assert.Equal(1, arena.GetNodeFxDescriptors(2u).Length);
        Assert.Equal(GpuFxKind.LiquidGlass, arena.GetNodeFxDescriptors(2u)[0].Kind);

        // Node 3 = Box (Class="backdrop-glass" + dynamic Style="@(WithBackdropBlur(0f))" -> ClearBackdrop clears glass!)
        Assert.Equal(0, arena.GetNodeFxDescriptors(3u).Length);

        // Node 4 = Box (rvalue Style="@(WithLiquidGlass(22f))")
        Assert.Equal(1, arena.GetNodeFxDescriptors(4u).Length);
        Assert.Equal(22f, arena.GetNodeFxDescriptors(4u)[0].Param0);

        // Node 5 = GlassCardHost child box (custom component StyleOverride with fxPatch!)
        // ApplyNodeFxPatch piggybacks bg-dither onto LiquidGlass (saving a descriptor slot), leaving 3 descriptors:
        // LiquidGlass (+Dither flag) + Shimmer + RingGlow (standalone ring-glow-accent synthesized 8px).
        ReadOnlySpan<GpuFxDescriptor> cardFxs = arena.GetNodeFxDescriptors(5u);
        Assert.Equal(3, cardFxs.Length);
        Assert.Equal(GpuFxKind.LiquidGlass, cardFxs[0].Kind);
        Assert.Equal(20f, cardFxs[0].Param0);
        Assert.True((cardFxs[0].Flags & GpuFxFlags.Dither) != 0);
        Assert.Equal(GpuFxKind.Shimmer, cardFxs[1].Kind);
        Assert.Equal(GpuFxKind.RingGlow, cardFxs[2].Kind);
        Assert.Equal(8f, cardFxs[2].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, cardFxs[2].Color0.PaletteIndex);

        // Frame 2: hover Button (key 2u) and Box #2 (key 3u) -> FinalizeFxColors MUST preserve accent/danger!
        uint btnKey = arena.ActiveNodes[1].StableKey;
        uint box2Key = arena.ActiveNodes[2].StableKey;

        var hoverBtn = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: btnKey);
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(900f, 600f, 1f, in hoverBtn, host);
        host.RenderRoot(ref fb2, rootId);

        ReadOnlySpan<GpuFxDescriptor> btnHover = arena.GetNodeFxDescriptors(1u);
        Assert.Equal(2, btnHover.Length);
        Assert.Equal(2.0f, btnHover[0].Param2);
        Assert.Equal((ushort)ThemeColorId.Accent, btnHover[0].Color0.PaletteIndex); // Preserved!
        Assert.Equal(14f, btnHover[1].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, btnHover[1].Color0.PaletteIndex); // Preserved!
        ReadOnlySpan<InnerShadow> innerHover = arena.GetNodeInnerShadows(1u);
        Assert.Equal(16f, innerHover[0].BlurPx);
        Assert.Equal((ushort)ThemeColorId.Danger, innerHover[0].Color.PaletteIndex); // Preserved!

        // Frame 3: hover Box #2 -> hover:backdrop-blur-none MUST clear base backdrop-glass!
        var hoverBox2 = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: box2Key);
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder fb3 = arena.BeginFrame(900f, 600f, 1f, in hoverBox2, host);
        host.RenderRoot(ref fb3, rootId);
        Assert.Equal(0, arena.GetNodeFxDescriptors(2u).Length);

        // Round 1 Regression: custom component responsive FX preset preserves base color through StyleOverride.Merge,
        // and multi-segment conditional class preserves branch color on hover!
        const string r1Ravia = """
            <Col Class="p-2">
                <GlassCardHost Class="ring-glow ring-glow-accent md:ring-glow-lg" />
                <Box Class="p-4 @(_flag ? "ring-glow ring-glow-danger hover:ring-glow-xl" : "ring-glow-none")" />
            </Col>
            @code {
                public bool _flag = true;
            }
            """;
        var (_, r1Diags, r1Updated) = RunGenerator([("/app/R1CascadeFx.ravia", r1Ravia)], [customCardCs]);
        Assert.Empty(r1Diags);
        Assembly r1Asm = EmitAssembly(r1Updated);
        var r1Comp = (RaviaComponent)Activator.CreateInstance(r1Asm.GetType("TestApp.R1CascadeFx")!)!;
        using var r1Arena = new FrameArena();
        var r1Host = new ComponentHost();
        ComponentId r1RootId = r1Host.MountRoot(r1Comp);
        r1Host.BeginRenderFrame();
        InteractionSnapshot noneSnap = default;
        FrameBuilder r1Fb1 = r1Arena.BeginFrame(900f, 600f, 1f, in noneSnap, r1Host);
        r1Host.RenderRoot(ref r1Fb1, r1RootId);

        // Node 1 = GlassCardHost box at md (>= 768px): RingGlow radius 14px AND color Accent preserved!
        ReadOnlySpan<GpuFxDescriptor> mdCardFxs = r1Arena.GetNodeFxDescriptors(1u);
        Assert.Equal(1, mdCardFxs.Length);
        Assert.Equal(14f, mdCardFxs[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, mdCardFxs[0].Color0.PaletteIndex);

        // Node 2 = multi-segment conditional box hovered when _flag == true: RingGlow radius 20px AND color Danger preserved!
        uint condBoxKey = r1Arena.ActiveNodes[2].StableKey;
        var hoverCond = new InteractionSnapshot(hoveredComponentId: r1RootId.Value, hoveredStableKey: condBoxKey);
        r1Host.MarkComponentDirty(r1RootId);
        r1Host.BeginRenderFrame();
        FrameBuilder r1Fb2 = r1Arena.BeginFrame(900f, 600f, 1f, in hoverCond, r1Host);
        r1Host.RenderRoot(ref r1Fb2, r1RootId);
        ReadOnlySpan<GpuFxDescriptor> condHoverFxs = r1Arena.GetNodeFxDescriptors(2u);
        Assert.Equal(1, condHoverFxs.Length);
        Assert.Equal(20f, condHoverFxs[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Danger, condHoverFxs[0].Color0.PaletteIndex);

        // Round 2 Regression: true >=2-ternary Class attributes exercising FinalizeMultiSegmentFxColors!
        const string r2Ravia = """
            <Col Class="p-2">
                <Box Class="@(_a ? "ring-glow ring-glow-danger" : "ring-glow ring-glow-accent") @(_b ? "ring-glow-lg" : "p-2")" />
                <Box Class="@(_a ? "sm:ring-glow sm:ring-glow-accent" : "p-2") @(_b ? "md:ring-glow-lg" : "p-4")" />
                <Box Class="@(_a ? "ring-glow ring-glow-danger hover:ring-glow-xl" : "ring-glow-none") @(_b ? "p-2" : "p-4")" />
                <GlassCardHost Class="ring-glow ring-glow-accent @(_a ? "md:ring-glow-lg" : "p-2") @(_b ? "p-4" : "p-6")" />
            </Col>
            @code {
                public bool _a = true;
                public bool _b = true;
            }
            """;
        var (_, r2Diags, r2Updated) = RunGenerator([("/app/R2MultiSegFx.ravia", r2Ravia)], [customCardCs]);
        Assert.Empty(r2Diags);
        Assembly r2Asm = EmitAssembly(r2Updated);
        Type r2Type = r2Asm.GetType("TestApp.R2MultiSegFx")!;
        var r2Comp = (RaviaComponent)Activator.CreateInstance(r2Type)!;
        using var r2Arena = new FrameArena();
        var r2Host = new ComponentHost();
        ComponentId r2RootId = r2Host.MountRoot(r2Comp);

        // Frame A: _a = true, _b = true at 900px (>= md)
        r2Host.BeginRenderFrame();
        FrameBuilder r2Fb1 = r2Arena.BeginFrame(900f, 600f, 1f, in noneSnap, r2Host);
        r2Host.RenderRoot(ref r2Fb1, r2RootId);

        // Node 1: differing branch colors (Danger vs Accent) + ring-glow-lg -> Danger preserved when _a == true!
        ReadOnlySpan<GpuFxDescriptor> n1True = r2Arena.GetNodeFxDescriptors(1u);
        Assert.Equal(1, n1True.Length);
        Assert.Equal(14f, n1True[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Danger, n1True[0].Color0.PaletteIndex);

        // Node 2: sm:ring-glow-accent + md:ring-glow-lg across two ternaries -> Accent preserved at md!
        ReadOnlySpan<GpuFxDescriptor> n2True = r2Arena.GetNodeFxDescriptors(2u);
        Assert.Equal(1, n2True.Length);
        Assert.Equal(14f, n2True[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, n2True[0].Color0.PaletteIndex);

        // Node 4: multi-ternary custom component <GlassCardHost> -> Accent preserved at md through StyleOverride.Merge!
        ReadOnlySpan<GpuFxDescriptor> n4True = r2Arena.GetNodeFxDescriptors(4u);
        Assert.Equal(1, n4True.Length);
        Assert.Equal(14f, n4True[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, n4True[0].Color0.PaletteIndex);

        // Frame B: hover Node 3 when _a == true -> Danger preserved on hover:ring-glow-xl!
        uint n3Key = r2Arena.ActiveNodes[3].StableKey;
        var hoverN3 = new InteractionSnapshot(hoveredComponentId: r2RootId.Value, hoveredStableKey: n3Key);
        r2Host.MarkComponentDirty(r2RootId);
        r2Host.BeginRenderFrame();
        FrameBuilder r2Fb2 = r2Arena.BeginFrame(900f, 600f, 1f, in hoverN3, r2Host);
        r2Host.RenderRoot(ref r2Fb2, r2RootId);
        ReadOnlySpan<GpuFxDescriptor> n3Hover = r2Arena.GetNodeFxDescriptors(3u);
        Assert.Equal(1, n3Hover.Length);
        Assert.Equal(20f, n3Hover[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Danger, n3Hover[0].Color0.PaletteIndex);

        // Frame C: toggle _a = false -> Node 1 preserves Accent (not Danger, not FocusRing)!
        r2Type.GetField("_a")!.SetValue(r2Comp, false);
        r2Host.MarkComponentDirty(r2RootId);
        r2Host.BeginRenderFrame();
        FrameBuilder r2Fb3 = r2Arena.BeginFrame(900f, 600f, 1f, in noneSnap, r2Host);
        r2Host.RenderRoot(ref r2Fb3, r2RootId);
        ReadOnlySpan<GpuFxDescriptor> n1False = r2Arena.GetNodeFxDescriptors(1u);
        Assert.Equal(1, n1False.Length);
        Assert.Equal(14f, n1False[0].Param0);
        Assert.Equal((ushort)ThemeColorId.Accent, n1False[0].Color0.PaletteIndex);
    }

    // Must-Fail Matrix Row #3
    [Theory]
    [InlineData("<Box Class=\"backdrop-glass-[-2px]\" />", "RAV069")]
    [InlineData("<Box Class=\"backdrop-glass-[200px]\" />", "RAV069")]
    [InlineData("<Box Class=\"backdrop-fluted-[0]\" />", "RAV069")]
    [InlineData("<Box Class=\"backdrop-fluted-[300]\" />", "RAV069")]
    [InlineData("<Box Class=\"bg-grain-[1.5]\" />", "RAV069")]
    [InlineData("<Box Class=\"bg-grain-[-0.1]\" />", "RAV069")]
    [InlineData("<Box Class=\"animate-shimmer-[-1]\" />", "RAV069")]
    [InlineData("<Box Class=\"animate-shimmer-[15]\" />", "RAV069")]
    [InlineData("<Box Class=\"ring-glow-[99px]\" />", "RAV069")]
    [InlineData("<Box Class=\"ring-glow-[-4px]\" />", "RAV069")]
    [InlineData("<Box Class=\"ring-glow-[#zz]\" />", "RAV069")]
    [InlineData("<Box Class=\"shadow-inner-[#zz]\" />", "RAV069")]
    [InlineData("<Box Class=\"shimmer-[#zz]\" />", "RAV069")]
    [InlineData("<Box Class=\"backdrop-glass backdrop-fluted\" />", "RAV069")]
    [InlineData("<Box Class=\"backdrop-fluted backdrop-glass-lg\" />", "RAV069")]
    [InlineData("<SystemMaterial Material=\"Acrylic\"><Text>Bad</Text></SystemMaterial>", "RAV069")]
    [InlineData("<SystemMaterial FallbackColor=\"not-a-color\"><Text>Bad</Text></SystemMaterial>", "RAV069")]
    [InlineData("<Box Class=\"backdrop-glass-xxl\" />", "RAV010")]
    [InlineData("<Box Class=\"bg-grain-xxl\" />", "RAV010")]
    [InlineData("<Box Class=\"ring-glow-xxl\" />", "RAV010")]
    [InlineData("<RichText><Span Class=\"backdrop-glass\">No FX on span</Span></RichText>", "RAV036")]
    public void Rav069_InvalidRangeConflictAndSystemMaterialErrors_ReportedAccurately(string markup, string expectedDiagId)
    {
        var (_, diags, _) = RunGenerator([("/app/BadFx.ravia", markup)]);
        Assert.Contains(diags, d => d.Id == expectedDiagId && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void SystemMaterial_OpaqueBgAndMaterialNone_CompileWithZeroDiagnostics()
    {
        const string ravia = """
            <Col Class="gap-2">
                <SystemMaterial Material="None" Class="p-2 bg-surface">
                    <Text>None material valid</Text>
                </SystemMaterial>
                <SystemMaterial Material="Sidebar" FallbackColor="surface-elevated" Class="p-2 bg-surface">
                    <Text>Opaque idle bypass valid</Text>
                </SystemMaterial>
            </Col>
            """;

        var (_, diags, updated) = RunGenerator([("/app/ValidSm.ravia", ravia)]);
        Assert.Empty(diags);
        _ = EmitAssembly(updated);
    }
}
