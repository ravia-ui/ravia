using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW2RtlAndPerSideBorderTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunRtl(
        (string FileName, string Content)[] files,
        string? extraCs = null,
        string? themeJson = null)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new List<AdditionalText>(files.Length + 1);
        for (int i = 0; i < files.Length; i++)
        {
            texts.Add(new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content));
        }

        if (themeJson is not null)
        {
            texts.Add(new RazorParserTests.InMemoryAdditionalText("/proj/ravia.theme.json", themeJson));
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestRtl", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.CreateRange(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        using var peStream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(peStream);
        if (!emit.Success)
        {
            string errs = string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            Assert.Fail("Compilation failed:" + Environment.NewLine + errs);
        }

        peStream.Position = 0;
        var alc = new AssemblyLoadContext("LaneBW2Rtl_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        return alc.LoadFromStream(peStream);
    }

    [Fact]
    public void LogicalRtlTokens_DualStaticMethodsAndExactCascadeOrder()
    {
        const string memoChildMarkup = """
            @namespace TestRtl
            @using Ravia

            <Box Class="ps-4">
                <Text>@RenderCount</Text>
            </Box>

            @code {
                public int RenderCount;
            }
            """;

        const string viewMarkup = """
            @namespace TestRtl
            @using Ravia

            <Directionality Direction="@Dir">
                <Col Class="p-2">
                    <Box Class="pl-1 ps-4" />
                    <Box Class="ps-4 pl-1" />
                    <Box Class="border-l-2 border-s-4" />
                    <Box Class="border-s-4 border-l-2" />
                    <Box Class="rounded-s-lg rounded-ee-md" />
                    <Box Class="ms-auto me-2 start-auto end-4" />
                    <Box Class="pl-4" />
                    <MemoRtlChild @ref="_memoChild" />
                </Col>
            </Directionality>

            @code {
                public MemoRtlChild? _memoChild;
                public TextDirection Dir = TextDirection.Ltr;

                public void SetDir(TextDirection dir)
                {
                    Dir = dir;
                    StateHasChanged();
                }
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunRtl([
            ("MemoRtlChild.ravia", memoChildMarkup),
            ("RtlCascadeView.ravia", viewMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        string gen = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("RtlCascadeView.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();

        // Logical boxes emit dual private static LTR / _Rtl methods; pure physical `pl-4` does NOT emit _Rtl!
        Assert.Contains("_Rtl()", gen, StringComparison.Ordinal);
        // Count actual `_Rtl` method declarations: pure physical `<Col Class="p-2">` and `<Box Class="pl-4">` must NOT get _Rtl peers!
        int totalStyleMethods = System.Text.RegularExpressions.Regex.Matches(gen, @"private static global::Ravia\.Style Style_N\d+\(").Count;
        int rtlStyleMethods = System.Text.RegularExpressions.Regex.Matches(gen, @"private static global::Ravia\.Style Style_N\d+_Rtl\(").Count;
        int rtlPatchMethods = System.Text.RegularExpressions.Regex.Matches(gen, @"private static global::Ravia\.NodeLayoutPatch LayoutPatch_N\d+_Rtl\(").Count;
        Assert.Equal(8, totalStyleMethods); // 1 Col + 7 Boxes
        Assert.True(rtlStyleMethods < totalStyleMethods, "Pure physical styles (p-2, pl-4) must not emit _Rtl peers.");
        Assert.Equal(2, rtlPatchMethods); // border-l-2 border-s-4, border-s-4 border-l-2

        Assembly asm = EmitAssembly(output);
        Type viewType = asm.GetType("TestRtl.RtlCascadeView")!;
        var comp = (RaviaComponent)Activator.CreateInstance(viewType)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // 1. Render LTR
        RenderOnce();
        // Nodes: [0]=Col, [1]=pl-1 ps-4, [2]=ps-4 pl-1, [3]=border-l-2 border-s-4, [4]=border-s-4 border-l-2,
        //        [5]=rounded-s-lg rounded-ee-md, [6]=ms-auto me-2 start-auto end-4, [7]=pl-4, [8]=MemoRtlChild Box, [9]=Text
        ReadOnlySpan<ElementNode> ltrNodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> ltrExts = arena.ActiveNodeLayoutExts;

        // pl-1 (4px) then ps-4 (16px): in LTR ps overrides pl -> Left=16, Right=0
        Assert.Equal(16f, ltrNodes[1].Style.Padding.Left);
        Assert.Equal(0f, ltrNodes[1].Style.Padding.Right);
        // ps-4 (16px) then pl-1 (4px): in LTR pl overrides ps -> Left=4, Right=0
        Assert.Equal(4f, ltrNodes[2].Style.Padding.Left);
        Assert.Equal(0f, ltrNodes[2].Style.Padding.Right);

        // border-l-2 border-s-4: in LTR border-s overrides border-l -> Left=4px (64), Right=0
        Assert.True(ltrExts[3].HasPerSideBorders);
        Assert.Equal((ushort)(4 * 16), ltrExts[3].BorderLeftPx16);
        Assert.Equal((ushort)0, ltrExts[3].BorderRightPx16);
        // border-s-4 border-l-2: in LTR border-l overrides border-s -> Left=2px (32), Right=0
        Assert.True(ltrExts[4].HasPerSideBorders);
        Assert.Equal((ushort)(2 * 16), ltrExts[4].BorderLeftPx16);
        Assert.Equal((ushort)0, ltrExts[4].BorderRightPx16);

        // rounded-s-lg (12px) + rounded-ee-md (8px): in LTR s=TL+BL(12), ee=BR(8), TR=0
        Assert.Equal(12f, ltrNodes[5].Style.BorderRadius.TopLeft);
        Assert.Equal(0f, ltrNodes[5].Style.BorderRadius.TopRight);
        Assert.Equal(8f, ltrNodes[5].Style.BorderRadius.BottomRight);
        Assert.Equal(12f, ltrNodes[5].Style.BorderRadius.BottomLeft);

        // ms-auto me-2 start-auto end-4: in LTR Left=NaN(auto), Right=8px; Inset.Left=NaN(auto), Inset.Right=16px
        Assert.True(float.IsNaN(ltrNodes[6].Style.Margin.Left));
        Assert.Equal(8f, ltrNodes[6].Style.Margin.Right);
        Assert.True(float.IsNaN(ltrNodes[6].Style.Inset.Left));
        Assert.Equal(16f, ltrNodes[6].Style.Inset.Right);

        // MemoRtlChild in LTR: ps-4 -> Left=16, Right=0
        Assert.Equal(16f, ltrNodes[8].Style.Padding.Left);
        Assert.Equal(0f, ltrNodes[8].Style.Padding.Right);

        // 2. Flip <Directionality> to RTL -> MemoRtlChild MUST invalidate memoization and re-render with Right=16!
        viewType.GetMethod("SetDir")!.Invoke(comp, [TextDirection.Rtl]);
        RenderOnce();
        ReadOnlySpan<ElementNode> rtlNodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> rtlExts = arena.ActiveNodeLayoutExts;

        // pl-1 ps-4 in RTL: Left=4, Right=16
        Assert.Equal(4f, rtlNodes[1].Style.Padding.Left);
        Assert.Equal(16f, rtlNodes[1].Style.Padding.Right);
        // ps-4 pl-1 in RTL: Left=4, Right=16
        Assert.Equal(4f, rtlNodes[2].Style.Padding.Left);
        Assert.Equal(16f, rtlNodes[2].Style.Padding.Right);

        // border-l-2 border-s-4 in RTL: Left=2px (32), Right=4px (64)
        Assert.Equal((ushort)(2 * 16), rtlExts[3].BorderLeftPx16);
        Assert.Equal((ushort)(4 * 16), rtlExts[3].BorderRightPx16);
        // border-s-4 border-l-2 in RTL: Left=2px (32), Right=4px (64)
        Assert.Equal((ushort)(2 * 16), rtlExts[4].BorderLeftPx16);
        Assert.Equal((ushort)(4 * 16), rtlExts[4].BorderRightPx16);

        // rounded-s-lg (12px) + rounded-ee-md (8px) in RTL: s=TR+BR(12), ee=BL(8), TL=0
        Assert.Equal(0f, rtlNodes[5].Style.BorderRadius.TopLeft);
        Assert.Equal(12f, rtlNodes[5].Style.BorderRadius.TopRight);
        Assert.Equal(12f, rtlNodes[5].Style.BorderRadius.BottomRight);
        Assert.Equal(8f, rtlNodes[5].Style.BorderRadius.BottomLeft);

        // ms-auto me-2 start-auto end-4 in RTL: Right=NaN(auto), Left=8px; Inset.Right=NaN(auto), Inset.Left=16px
        Assert.Equal(8f, rtlNodes[6].Style.Margin.Left);
        Assert.True(float.IsNaN(rtlNodes[6].Style.Margin.Right));
        Assert.Equal(16f, rtlNodes[6].Style.Inset.Left);
        Assert.True(float.IsNaN(rtlNodes[6].Style.Inset.Right));

        // MemoRtlChild re-rendered on direction flip!
        Assert.Equal(0f, rtlNodes[8].Style.Padding.Left);
        Assert.Equal(16f, rtlNodes[8].Style.Padding.Right);

        // Reject `-ms-auto`, `-start-auto`, and `-ms-[-4px]` with RAV012.
        (GeneratorDriverRunResult badAuto, _) = RunRtl([("BadAuto.ravia", """
            @namespace TestRtl
            <Col>
                <Box Class="-ms-auto" />
                <Box Class="-start-auto" />
                <Box Class="-ms-[-4px]" />
            </Col>
            """)]);
        Assert.Equal(3, badAuto.Diagnostics.Count(d => d.Id == "RAV012"));
    }

    [Fact]
    public void PerSideBorders_TextAlignPhysical_AndDirSubtreeCascade()
    {
        const string cardMarkup = """
            @namespace TestRtl
            @using Ravia

            <Box Style="@Style" Class="p-2">
                <Text>Card</Text>
            </Box>

            @code {
                [Parameter] public StyleOverride Style { get; set; }
            }
            """;

        const string viewMarkup = """
            @namespace TestRtl
            @using Ravia

            <Col Class="gap-1">
                <Box Class="border-t-2 border-r-4 border-b-8 border-l-[3px]" />
                <Box Class="border-x-2 border-y-4" />
                <Box Class="border-b-4 md:border-2" />
                <Box Class="border-2 hover:border-b-4" />
                <Box Class="border" />
                <Box Class="border-8" />
                <Box Style="@_dynBorder" />
                <StyleCard Class="border-b-4" />
                <Col Class="text-left">
                    <Text>InheritedLeft</Text>
                    <RichText><Span>RichLeft</Span></RichText>
                    BareLeft
                </Col>
                <Col Style="@_dynTextLeft">
                    <Text>DynContainerLeft</Text>
                </Col>
                <Text Class="text-start">LogicalStart</Text>
                <Row Class="dir-rtl ps-4">
                    <Text>RowRtlChild</Text>
                </Row>
                <ScrollView Direction="Horizontal" Class="dir-rtl ps-4">
                    <Text>ScrollRtlChild</Text>
                </ScrollView>
                <TextInput Class="dir-rtl ps-4" Placeholder="rtl-input" />
            </Col>

            @code {
                private StyleOverride _dynBorder = StyleOverride.Empty.WithBorderBottom(6f);
                private StyleOverride _dynTextLeft = StyleOverride.Empty.WithTextAlignPhysical(true);
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunRtl([
            ("StyleCard.ravia", cardMarkup),
            ("BordersAndDirView.ravia", viewMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        string gen = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("BordersAndDirView.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        // Cross-delta `border-b-4 md:border-2` emits ClearNodePerSideBorders, but plain `Class="border"` does not bloat!
        Assert.Contains("ClearNodePerSideBorders", gen, StringComparison.Ordinal);
        // Custom component `<StyleCard Class="border-b-4" />` emits StyleOverride with layoutPatch even when StyleOverrideMask == 0UL!
        Assert.Contains("layoutPatch:", gen, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestRtl.BordersAndDirView")!)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);

        void RenderAt(float width, uint hoveredKey = 0)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(width, 600f, 1f);
            InteractionSnapshot snap = hoveredKey != 0
                ? new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: hoveredKey)
                : default;
            b.AttachContext(snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Render at narrow width (500px < md 768px): border-b-4 active, md:border-2 inactive.
        RenderAt(500f);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> exts = arena.ActiveNodeLayoutExts;

        // [1] border-t-2 border-r-4 border-b-8 border-l-[3px]
        Assert.True(exts[1].HasPerSideBorders);
        Assert.Equal((ushort)(2 * 16), exts[1].BorderTopPx16);
        Assert.Equal((ushort)(4 * 16), exts[1].BorderRightPx16);
        Assert.Equal((ushort)(8 * 16), exts[1].BorderBottomPx16);
        Assert.Equal((ushort)(3 * 16), exts[1].BorderLeftPx16);

        // [2] border-x-2 border-y-4
        Assert.True(exts[2].HasPerSideBorders);
        Assert.Equal((ushort)(4 * 16), exts[2].BorderTopPx16);
        Assert.Equal((ushort)(2 * 16), exts[2].BorderRightPx16);
        Assert.Equal((ushort)(4 * 16), exts[2].BorderBottomPx16);
        Assert.Equal((ushort)(2 * 16), exts[2].BorderLeftPx16);

        // [3] border-b-4 md:border-2 at 500px -> per-side bottom = 4px
        Assert.True(exts[3].HasPerSideBorders);
        Assert.Equal((ushort)(4 * 16), exts[3].BorderBottomPx16);

        // [4] border-2 hover:border-b-4 unhovered -> uniform 2px, no per-side
        Assert.Equal(2f, nodes[4].Style.BorderWidth);
        Assert.False(exts[4].HasPerSideBorders);
        uint hoverBoxKey = nodes[4].StableKey;

        // [5] plain `border` -> uniform 1px, no per-side
        Assert.Equal(1f, nodes[5].Style.BorderWidth);
        Assert.False(exts[5].HasPerSideBorders);

        // [6] `border-8` -> uniform 8px
        Assert.Equal(8f, nodes[6].Style.BorderWidth);

        // [7] dynamic Style="@_dynBorder" -> per-side bottom 6px
        Assert.True(exts[7].HasPerSideBorders);
        Assert.Equal((ushort)(6 * 16), exts[7].BorderBottomPx16);

        // [8] StyleCard Box -> received Class="border-b-4" via StyleOverride layoutPatch!
        Assert.True(exts[8].HasPerSideBorders);
        Assert.Equal((ushort)(4 * 16), exts[8].BorderBottomPx16);

        // Verify TextAlignPhysical inheritance on <Text>, <RichText>, bare text, and dynamic container!
        bool sawInheritedLeft = false;
        bool sawRichLeft = false;
        bool sawBareLeft = false;
        bool sawDynContainerLeft = false;
        bool sawLogicalStart = false;
        bool sawRowRtl = false;
        bool sawScrollRtl = false;
        bool sawTextInputRtl = false;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                string txt = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length));
                if (txt == "InheritedLeft") { sawInheritedLeft = true; Assert.True(exts[i].IsTextAlignPhysical); }
                else if (txt == "BareLeft") { sawBareLeft = true; Assert.True(exts[i].IsTextAlignPhysical); }
                else if (txt == "DynContainerLeft") { sawDynContainerLeft = true; Assert.True(exts[i].IsTextAlignPhysical); }
                else if (txt == "LogicalStart") { sawLogicalStart = true; Assert.False(exts[i].IsTextAlignPhysical); }
            }
            else if (nodes[i].Kind == ElementKind.RichText)
            {
                sawRichLeft = true;
                Assert.True(exts[i].IsTextAlignPhysical);
            }
            else if (nodes[i].Kind == ElementKind.Container && (nodes[i].InteractionFlags & InteractionFlags.KeyInput) != 0 && exts[i].TextDirection == TextDirection.Rtl)
            {
                sawTextInputRtl = true;
                Assert.Equal(16f, nodes[i].Style.Padding.Right);
            }
            else if (nodes[i].Kind == ElementKind.Container && nodes[i].Style.Overflow == OverflowMode.Scroll && exts[i].TextDirection == TextDirection.Rtl)
            {
                sawScrollRtl = true;
                // ScrollView moves Padding from the outer clip viewport onto its inner content child node (i + 1).
                Assert.Equal(16f, nodes[i + 1].Style.Padding.Right);
            }
            else if (nodes[i].Kind == ElementKind.Container && nodes[i].Style.Direction == FlexDirection.Row && exts[i].TextDirection == TextDirection.Rtl && !sawRowRtl)
            {
                sawRowRtl = true;
                // dir-rtl ps-4 -> ps-4 resolves as Right=16 because PushDirection(Rtl) ran before resolving style!
                Assert.Equal(16f, nodes[i].Style.Padding.Right);
                Assert.Equal(0f, nodes[i].Style.Padding.Left);
            }
        }

        Assert.True(sawInheritedLeft);
        Assert.True(sawRichLeft);
        Assert.True(sawBareLeft);
        Assert.True(sawDynContainerLeft);
        Assert.True(sawLogicalStart);
        Assert.True(sawRowRtl);
        Assert.True(sawScrollRtl);
        Assert.True(sawTextInputRtl);

        // Render at md width (900px) with hover on [4]:
        // [3] md:border-2 MUST clear per-side border and leave uniform BorderWidth=2!
        // [4] hover:border-b-4 MUST seed Top=2, Right=2, Left=2, Bottom=4!
        host.MarkComponentDirty(rootId);
        RenderAt(900f, hoveredKey: hoverBoxKey);
        ReadOnlySpan<ElementNode> mdNodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> mdExts = arena.ActiveNodeLayoutExts;

        Assert.Equal(2f, mdNodes[3].Style.BorderWidth);
        Assert.False(mdExts[3].HasPerSideBorders);

        Assert.True(mdExts[4].HasPerSideBorders);
        Assert.Equal((ushort)(2 * 16), mdExts[4].BorderTopPx16);
        Assert.Equal((ushort)(2 * 16), mdExts[4].BorderRightPx16);
        Assert.Equal((ushort)(4 * 16), mdExts[4].BorderBottomPx16);
        Assert.Equal((ushort)(2 * 16), mdExts[4].BorderLeftPx16);

        // Interactive dir-* rejected with RAV012; responsive md:dir-rtl accepted!
        (GeneratorDriverRunResult dirDiag, _) = RunRtl([("DirDiag.ravia", """
            @namespace TestRtl
            <Col>
                <Box Class="md:dir-rtl" />
                <Box Class="hover:dir-rtl" />
                <Box Class="md:hover:dir-rtl" />
            </Col>
            """)]);
        Assert.Equal(2, dirDiag.Diagnostics.Count(d => d.Id == "RAV012"));
    }

    [Fact]
    public void CustomThemeColorNamedSBrand_AndRichTextRtlBorder_CoexistCleanly()
    {
        const string themeJson = """
            {
              "colors": {
                "s-brand": "#FF3366"
              }
            }
            """;

        const string markup = """
            @namespace TestRtl
            @using Ravia

            <Col Class="gap-2">
                <Box Class="border-s-4 border-s-brand" />
                <RichText Class="dir-rtl text-right border-s-2">
                    <Span>Hello</Span>
                </RichText>
            </Col>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunRtl([("Coexist.ravia", markup)], themeJson: themeJson);
        Assert.Empty(result.Diagnostics);

        Assembly asm = EmitAssembly(output);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestRtl.Coexist")!)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> exts = arena.ActiveNodeLayoutExts;

        // [1] border-s-4 (width 4px left in LTR) + border-s-brand (custom color token)
        Assert.True(exts[1].HasPerSideBorders);
        Assert.Equal((ushort)(4 * 16), exts[1].BorderLeftPx16);
        Assert.False(nodes[1].Style.BorderColor.IsLiteral);

        // [2] RichText dir-rtl text-right border-s-2 -> RTL direction, IsTextAlignPhysical=true, Right border = 2px!
        Assert.Equal(ElementKind.RichText, nodes[2].Kind);
        Assert.Equal(TextDirection.Rtl, exts[2].TextDirection);
        Assert.True(exts[2].IsTextAlignPhysical);
        Assert.True(exts[2].HasPerSideBorders);
        Assert.Equal((ushort)(2 * 16), exts[2].BorderRightPx16);
    }

    [Fact]
    public void FlushTrimmedTextSegment_PreservesInheritedNodeExtTextAlignAndPhysicalFlag()
    {
        const string wrapperMarkup = """
            @namespace TestRtl
            @using Ravia

            <Col Class="text-right">
                Prefix @ChildContent
            </Col>

            @code {
                [Parameter] public RenderFragment ChildContent { get; set; }
            }
            """;

        const string hostMarkup = """
            @namespace TestRtl
            @using Ravia

            <RightWrapper>
                <Text>Child</Text>
            </RightWrapper>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunRtl([
            ("RightWrapper.ravia", wrapperMarkup),
            ("RightHost.ravia", hostMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        Assembly asm = EmitAssembly(output);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestRtl.RightHost")!)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<NodeLayoutExt> layoutExts = arena.ActiveNodeLayoutExts;

        bool sawPrefix = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                string txt = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length));
                if (txt == "Prefix")
                {
                    sawPrefix = true;
                    Assert.True(arena.TryGetNodeExt((uint)i, out NodeExt ne));
                    Assert.Equal(TextAlign.End, ne.TextAlign);
                    Assert.True(layoutExts[i].IsTextAlignPhysical);
                }
            }
        }

        Assert.True(sawPrefix, "Bare text segment 'Prefix' before @ChildContent must preserve both TextAlign.End and IsTextAlignPhysical.");
    }
}
