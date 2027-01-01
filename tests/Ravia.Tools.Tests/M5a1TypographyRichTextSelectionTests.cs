using System.Text;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using InMemoryClipboard = Ravia.Tests.M5a1TypographyRichTextSelectionTestsSupport.InMemoryClipboard;
using static Ravia.Tests.M5a1TypographyRichTextSelectionTestsSupport;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5a1TypographyRichTextSelectionTests
{
    [Fact]
    public void DiagnosticsStylePatchParser_AppliesTypographyNodeExtOverrides_AndAccessibilityProjectsRichText()
    {
        Assert.True(TailwindStylePatchParser.TryParseClasses(
            "font-extrabold font-[Inter] italic underline line-through tabular-nums text-center text-fade text-scale-none tracking-wider",
            out StyleOverride ov,
            out string? err));
        Assert.Null(err);
        Assert.True(ov.HasNodeExt);
        Assert.Equal((ushort)800, ov.Values.FontWeight);

        NodeExt ext = default;
        ov.ApplyNodeExtTo(ref ext);
        Assert.Equal(RaviaFontRegistry.GetOrRegisterId("Inter"), ext.FontFamilyId);
        Assert.True(ext.IsItalic);
        Assert.True(ext.IsUnderline);
        Assert.True(ext.IsStrikethrough);
        Assert.True(ext.IsTabularNums);
        Assert.True(ext.IgnoreTextScale);
        Assert.Equal(TextAlign.Center, ext.TextAlign);
        Assert.Equal(TextOverflow.Fade, ext.TextOverflow);
        Assert.Equal(0.8f, ext.LetterSpacingPx);

        // AccessibilityTreeBuilder projects ElementKind.RichText as StaticText with full text label
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new RootRichTextComponent();
        ComponentId rootId = host.MountRoot(root);
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 100f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);
        unsafe
        {
            arena.BuildPacket().LayoutBoxesOut[0] = new LayoutBox(0f, 0f, 200f, 24f, 200f, 24f);
        }

        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, default);
        bool foundRichTextA11y = false;
        ReadOnlySpan<AccessibilityNode> a11yNodes = tree.Nodes;
        for (int i = 0; i < a11yNodes.Length; i++)
        {
            if (a11yNodes[i].Role == AccessibilityRole.StaticText && a11yNodes[i].Label == "First=12 / Second=34")
            {
                foundRichTextA11y = true;
                break;
            }
        }
        Assert.True(foundRichTextA11y);
    }

    [Fact]
    public void StyleOverrideFluent_ValueEquality_DiagnosticsLivePatch_AndTestHostInspectAudit_WorkCleanly()
    {
        // Exercise all M5a.1 StyleOverride fluent helpers + TailwindStylePatchParser typography tokens
        StyleOverride ov = StyleOverride.Empty
            .WithFontFamilyId(7)
            .WithItalic(true)
            .WithTabularNums(true)
            .WithIgnoreTextScale(true)
            .WithTextAlign(TextAlign.End)
            .WithTextOverflow(TextOverflow.Ellipsis)
            .WithUnderline(true)
            .WithStrikethrough(true)
            .WithLetterSpacing(1.5f)
            .WithNodeExt(NodeExtPatch.ForLetterSpacing(2.0f));
        NodeExt applied = default;
        ov.ApplyNodeExtTo(ref applied);
        Assert.Equal((ushort)7, applied.FontFamilyId);
        Assert.Equal(2.0f, applied.LetterSpacingPx);
        Assert.Equal(TextAlign.End, applied.TextAlign);
        Assert.Equal(TextOverflow.Ellipsis, applied.TextOverflow);
        Assert.True(applied.IsItalic && applied.IsUnderline && applied.IsStrikethrough && applied.IsTabularNums && applied.IgnoreTextScale);

        string[] patchClasses =
        [
            "font-thin font-extralight font-light font-normal font-medium font-semibold font-bold font-extrabold font-black",
            "font-sans not-italic no-underline no-line-through normal-nums text-scale-none",
            "text-left text-start text-center text-right text-end truncate text-fade",
            "tracking-tighter tracking-tight tracking-normal tracking-wide tracking-wider tracking-widest tracking-[0.75px] tracking-[0.05em]",
        ];
        foreach (string cls in patchClasses)
        {
            Assert.True(TailwindStylePatchParser.TryParseClasses(cls, out StyleOverride parsed, out string? err), $"Failed to parse: {cls} ({err})");
            NodeExt tmp = default;
            parsed.ApplyNodeExtTo(ref tmp);
        }

        // Value equality & GetHashCode on NodeExt, RichTextSpan, SelectionHighlight, NodeExtPatch
        NodeExt n1 = applied.Sanitize();
        NodeExt n2 = n1;
        NodeExt n3 = n1;
        n3.LetterSpacingPx = 9.0f;
        Assert.True(n1 == n2);
        Assert.True(n1 != n3);
        Assert.True(n1.Equals((object)n2));
        Assert.Equal(n1.GetHashCode(), n2.GetHashCode());

        RichTextSpan rs1 = new() { ByteStart = 0, ByteLength = 4, FontWeight = 700, LetterSpacingPx = float.NaN };
        RichTextSpan rs2 = rs1;
        RichTextSpan rs3 = rs1;
        rs3.LinkId = 5;
        Assert.True(rs1 == rs2);
        Assert.True(rs1 != rs3);
        Assert.True(rs1.Equals((object)rs2));
        Assert.Equal(rs1.GetHashCode(), rs2.GetHashCode());

        SelectionHighlight sh1 = new(1u, 0u, 4u, ColorToken.FromTheme(ThemeColorId.Accent));
        SelectionHighlight sh2 = sh1;
        SelectionHighlight sh3 = new(2u, 0u, 4u, ColorToken.FromTheme(ThemeColorId.Accent));
        Assert.True(sh1 == sh2);
        Assert.True(sh1 != sh3);
        Assert.True(sh1.Equals((object)sh2));
        Assert.Equal(sh1.GetHashCode(), sh2.GetHashCode());

        // FrameBuilder guardrails & static UTF-8 keyed span overload + diagnostics live patch merge on RichText
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(300f, 120f, 1f, in empty, host);
        Assert.Equal(0u, b.NodeExtCount);
        Assert.Equal(0u, b.RichTextSpanCount);
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder fb = arena.BeginFrame(300f, 120f, 1f);
            _ = fb.EndRichText();
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder fb = arena.BeginFrame(300f, 120f, 1f);
            _ = fb.AddRichTextSpan("orphan"u8);
        });

        FrameBuilder b2 = arena.BeginFrame(300f, 120f, 1f, in empty, host);
        Style s = Style.Default with { FontSize = 14f };
        _ = b2.OpenCol(Style.Default);
        uint boxIdx = b2.Box(in s);
        Assert.True(b2.TryAttachNodeExt(boxIdx, in n1));
        Assert.Equal(1u, b2.NodeExtCount);
        b2.BeginRichText(in s, in n1, componentId: 1u, stableKey: 77u);
        RichTextSpan keyedSpan = new() { LinkId = 3, LetterSpacingPx = float.NaN };
        int spanIdx = b2.AddRichTextSpan("Tag"u8, in keyedSpan, "arg", static (_, _, in _) => { });
        Assert.Equal(0, spanIdx);
        _ = b2.EndRichText();
        Assert.True(b2.RichTextSpanCount >= 1u);
        b2.CloseCol();

        // Nested BeginRichText throws cleanly
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder fb = arena.BeginFrame(300f, 120f, 1f);
            fb.BeginRichText(in s);
            fb.BeginRichText(in s);
        });

        // Diagnostics live NodeExt override applied onto a <RichText> node merges cleanly
        ComponentId mountedId = host.MountRoot(new RootRichTextComponent());
        host.SetDiagnosticsStyleOverride(
            mountedId,
            88u,
            StyleOverride.Empty.WithItalic(true).WithLetterSpacing(1.2f).WithFontFamilyId(9));
        host.BeginRenderFrame();
        FrameBuilder b3 = arena.BeginFrame(300f, 120f, 1f, in empty, host);
        b3.BeginRichText(in s, new NodeExt { IsUnderline = true }, componentId: mountedId.Value, stableKey: 88u);
        _ = b3.AddRichTextSpan("Patched"u8);
        uint patchedNode = b3.EndRichText();
        Assert.True(arena.TryGetNodeExt(patchedNode, out NodeExt mergedExt));
        Assert.True(mergedExt.IsUnderline);
        Assert.True(mergedExt.IsItalic);
        Assert.Equal(1.2f, mergedExt.LetterSpacingPx);
        Assert.Equal((ushort)9, mergedExt.FontFamilyId);
        _ = host.ClearAllDiagnosticsStyleOverrides();

        // RaviaTestHost GetTree + RunVisualLint + DumpLayoutJson on RichText + SelectionArea scene
        using RaviaTestHost<RichTextAndSelectionScene> testHost = RaviaTestHost.Create(new RichTextAndSelectionScene());
        UiTreeSnapshot tree = testHost.GetTree();
        Assert.True(tree.TotalNodeCount >= 4);
        Assert.Contains("\"RichText\"", testHost.DumpLayoutJson(), StringComparison.Ordinal);
        VisualLintReport report = testHost.RunVisualLint();
        Assert.NotNull(report);

        // SelectionAreaStateTable FindWordRange edge cases (empty, punctuation, multibyte UTF-8, bounds)
        SelectionAreaStateTable.FindWordRange(ReadOnlySpan<byte>.Empty, 0, out int ws, out int we);
        Assert.Equal(0, ws);
        Assert.Equal(0, we);
        ReadOnlySpan<byte> utf8Words = "héllo, world!"u8;
        SelectionAreaStateTable.FindWordRange(utf8Words, 2, out ws, out we);
        Assert.Equal("héllo", Encoding.UTF8.GetString(utf8Words[ws..we]));
        SelectionAreaStateTable.FindWordRange(utf8Words, 6, out ws, out we);
        Assert.True(we > ws);
        SelectionAreaStateTable.FindWordRange(utf8Words, utf8Words.Length, out ws, out we);
        Assert.True(we <= utf8Words.Length);
    }

    [Fact]
    public void M5a1_OverflowRollbacks_NativeHitTestSelectionDragClamping_AndStandaloneRichLink()
    {
        // 1. FrameBuilderState.M5a span-capacity overflow rolls back cleanly without corrupting arena
        using (var arena = new FrameArena())
        {
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f);
            Style s = Style.Default with { FontSize = 14f };
            fb.BeginRichText(in s);
            for (int i = 0; i < FrameArena.MaxRichTextSpans + 2; i++)
            {
                _ = fb.AddRichTextSpan("a"u8);
            }

            uint rolledBack = fb.EndRichText();
            Assert.Equal(ElementNode.NoneIndex, rolledBack);
            Assert.True(fb.Truncated);
            Assert.Equal(0u, arena.RichTextSpanCount);
        }

        // 2. NodeExt capacity overflow rolls back gracefully
        using (var arena = new FrameArena())
        {
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f);
            Style s = Style.Default with { FontSize = 14f };
            NodeExt nonEmpty = new() { IsItalic = true };
            _ = fb.OpenCol(Style.Default);
            for (int i = 0; i < FrameArena.MaxNodeExts; i++)
            {
                _ = fb.Text(in s, in nonEmpty, "x"u8);
            }

            Assert.Equal((uint)FrameArena.MaxNodeExts, arena.NodeExtCount);
            uint extraBox = fb.Box(in s);
            Assert.False(fb.TryAttachNodeExt(extraBox, in nonEmpty));
            fb.BeginRichText(in s, in nonEmpty);
            _ = fb.AddRichTextSpan($"val={1}");
            Assert.Equal(ElementNode.NoneIndex, fb.EndRichText());
            fb.CloseCol();
        }

        // 3. Interpolated AddRichTextSpan outside BeginRichText throws
        using (var arena = new FrameArena())
        {
            Assert.Throws<InvalidOperationException>(() =>
            {
                FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
                _ = fb.AddRichTextSpan($"bad={1}");
            });
        }

        // 4. RaviaFontRegistry deduplicates identical bytes and rejects null/bad packages
        byte[] sampleBytes = [0x00, 0x01, 0x00, 0x00, 0xAA, 0xBB, 0xCC, 0xDD];
        string dedupFam = "DedupFont_" + Guid.NewGuid().ToString("N");
        Assert.True(RaviaFontRegistry.RegisterBytes(dedupFam, sampleBytes));
        int countAfterFirst = RaviaFontRegistry.ActiveEntryCount;
        Assert.True(RaviaFontRegistry.RegisterBytes(dedupFam, sampleBytes));
        Assert.Equal(countAfterFirst, RaviaFontRegistry.ActiveEntryCount);
        Assert.Equal(0, RaviaFontRegistry.RegisterPackage(null!, ["A|B"]));
        Assert.Equal(0, RaviaFontRegistry.RegisterPackage(typeof(RaviaFontRegistry).Assembly, ReadOnlySpan<string>.Empty));

        // 5. Native RaviaGpuContext HitTestNodeText + drag clamping above/below SelectionArea + IsSelectionDragging
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            var clipboard = new InMemoryClipboard();
            host.AttachPlatformServices(textMetrics: gpu, clipboard: clipboard);
            var interaction = new InteractionController();
            var scene = new RichTextAndSelectionScene();
            ComponentId rootId = host.MountRoot(scene);

            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            gpu.ComputeLayout(arena);

            // Press inside first selectable entry -> IsSelectionDragging becomes true
            LayoutBox firstBox = arena.ActiveLayoutBoxes[(int)host.SelectionAreas.Entries[0].NodeIndex];
            Assert.True(interaction.HandlePointerDown(arena, host, firstBox.X + 12f, firstBox.Y + 6f));
            Assert.True(interaction.IsSelectionDragging);

            // Drag far below all entries -> clamps to end of last entry
            _ = interaction.HandlePointerMove(arena, host, 390f, 290f);
            Assert.NotEmpty(host.GetSelectedText(arena));

            // Drag far above all entries -> clamps to start of first entry
            _ = interaction.HandlePointerMove(arena, host, 0f, 0f);
            _ = interaction.HandlePointerUp(arena, host, 0f, 0f);
            Assert.False(interaction.IsSelectionDragging);
        }

        // 6. Standalone <RichText> link outside any <SelectionArea> fires click on tap and cancels on drag > 4px
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachPlatformServices(textMetrics: gpu, clipboard: null);
            var interaction = new InteractionController();
            var standalone = new StandaloneRichLinkScene();
            ComponentId rootId = host.MountRoot(standalone);

            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(300f, 100f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            gpu.ComputeLayout(arena);

            LayoutBox lb = arena.ActiveLayoutBoxes[0];
            Assert.True(interaction.HandlePointerDown(arena, host, lb.X + 20f, lb.Y + 8f));
            _ = interaction.HandlePointerMove(arena, host, lb.X + 45f, lb.Y + 8f);
            _ = interaction.HandlePointerUp(arena, host, lb.X + 45f, lb.Y + 8f);
            Assert.Equal(0, standalone.Clicks);

            Assert.True(interaction.HandlePointerDown(arena, host, lb.X + 20f, lb.Y + 8f));
            Assert.True(interaction.HandlePointerUp(arena, host, lb.X + 21f, lb.Y + 8f));
            Assert.Equal(1, standalone.Clicks);

            // 7. FrameArena.M5a edge paths: ActiveRichTextSpans, empty GetRichTextSpans, clamped TryAddSelectionHighlight
            Assert.True(arena.ActiveRichTextSpans.Length >= 1);
            Assert.True(arena.GetRichTextSpans(default).IsEmpty);
            Assert.True(arena.TryAddSelectionHighlight(0u, 0u, 99999u, ColorToken.FromTheme(ThemeColorId.Accent)));
            Assert.False(arena.TryAddSelectionHighlight(0u, 99999u, 100000u, ColorToken.FromTheme(ThemeColorId.Accent)));
            Assert.False(arena.TryAddSelectionHighlight(0u, 5u, 5u, ColorToken.FromTheme(ThemeColorId.Accent)));
            arena.ClearSelectionHighlights();

            // 8. SelectionAreaStateTable empty/OOB guards & SelectionHighlight 64-entry cap
            Assert.False(host.SelectionAreas.TryExtractSelectedUtf8(arena, out ReadOnlySpan<byte> emptySlice));
            Assert.True(emptySlice.IsEmpty);
            Assert.False(host.SelectionAreas.SelectAll());
            Assert.Equal(string.Empty, host.SelectionAreas.GetSelectedText(arena));
            for (int h = 0; h < FrameArena.MaxSelectionHighlights; h++)
            {
                Assert.True(arena.TryAddSelectionHighlight(0u, 0u, 2u, ColorToken.FromTheme(ThemeColorId.Accent)));
            }

            Assert.False(arena.TryAddSelectionHighlight(0u, 0u, 2u, ColorToken.FromTheme(ThemeColorId.Accent)));

            // 9. TailwindStylePatchParser malformed font-[...] and tracking-[...] error paths
            Assert.False(TailwindStylePatchParser.TryParseClasses("font-[]", out _, out string? badFontErr));
            Assert.NotNull(badFontErr);
            Assert.False(TailwindStylePatchParser.TryParseClasses("font-[Bad\"Name]", out _, out string? badFontCharErr));
            Assert.NotNull(badFontCharErr);
            Assert.False(TailwindStylePatchParser.TryParseClasses("tracking-[]", out _, out string? badTrackErr));
            Assert.NotNull(badTrackErr);
            Assert.False(TailwindStylePatchParser.TryParseClasses("tracking-[xyz]", out _, out string? badTrackUnitErr));
            Assert.NotNull(badTrackUnitErr);

            // 10. RaviaStyleMerge.ApplyNodeExt helper + NodeExtPatch.Merge + value equality
            NodeExt mergedTarget = default;
            NodeExtPatch combined = NodeExtPatch.Merge(
                NodeExtPatch.ForFontFamily(3),
                NodeExtPatch.Merge(NodeExtPatch.ForItalic(true), NodeExtPatch.ForLetterSpacing(0.5f)));
            NodeExtPatch combinedCopy = combined;
            NodeExtPatch otherPatch = NodeExtPatch.ForItalic(false);
            Assert.True(combined == combinedCopy);
            Assert.True(combined != otherPatch);
            Assert.True(combined.Equals((object)combinedCopy));
            Assert.Equal(combined.GetHashCode(), combinedCopy.GetHashCode());
            StyleOverride combinedOverride = StyleOverride.Empty.WithNodeExt(in combined);
            RaviaStyleMerge.ApplyNodeExt(ref mergedTarget, in combinedOverride);
            Assert.Equal((ushort)3, mergedTarget.FontFamilyId);
            Assert.True(mergedTarget.IsItalic);
            Assert.Equal(0.5f, mergedTarget.LetterSpacingPx);

            // 10b. FrameBuilderState.M5a: TextWithExt(default ext) fast path + interpolated RichTextSpan overflow
            using (var ovArena = new FrameArena())
            {
                FrameBuilder ovb = ovArena.BeginFrame(400f, 300f, 1f);
                Style st = Style.Default with { FontSize = 14f };
                _ = ovb.OpenCol(Style.Default);
                NodeExt emptyExt = default;
                _ = ovb.Text(in st, in emptyExt, "plain"u8);
                _ = ovb.Text(in st, in emptyExt, $"interp={1}");
                ovb.BeginRichText(in st);
                for (int i = 0; i < FrameArena.MaxRichTextSpans + 2; i++)
                {
                    _ = ovb.AddRichTextSpan($"s{i}");
                }

                Assert.Equal(ElementNode.NoneIndex, ovb.EndRichText());
                ovb.CloseCol();
            }
        }

        // 11. End-to-end C# -> RaviaHeadlessRenderer single-pass render of <RichText> + <SelectionArea>
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        using (var headless = new RaviaHeadlessRenderer(400, 300))
        {
            var host = new ComponentHost();
            var scene = new RichTextAndSelectionScene();
            ComponentId rootId = host.MountRoot(scene);

            host.BeginRenderFrame();
            InteractionSnapshot snap = default;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            Assert.True(host.SelectionAreas.SelectAll());
            host.SelectionAreas.EmitHighlightsToArena(arena);

            ThemePalette palette = ThemePalettes.Dark;
            byte[] rgba = new byte[400 * 300 * 4];
            RaviaRenderStats stats1 = headless.RenderFrame(gpu, arena, in palette, rgba);
            Assert.Equal(1u, stats1.DrawCalls);
            Assert.True(stats1.GlyphCount > 10u);

            RaviaRenderStats stats2 = headless.RenderFrame(gpu, arena, out long gen2, rgba);
            Assert.Equal(1u, stats2.DrawCalls);
            Assert.True(gen2 > 0);
        }

        // 12. Switching selection across two <SelectionArea> scopes clears the previous area's selection
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var interaction = new InteractionController();
            var scene = new MultiAreaMemoizedScene();
            ComponentId rootId = host.MountRoot(scene);

            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            unsafe
            {
                LayoutBox* boxes = arena.BuildPacket().LayoutBoxesOut;
                float y = 10f;
                for (int i = 0; i < arena.NodeCount; i++)
                {
                    boxes[i] = i == 0
                        ? new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f)
                        : new LayoutBox(10f, y, 360f, 24f, 360f, 24f);
                    if (i > 0)
                    {
                        y += 30f;
                    }
                }
            }

            LayoutBox firstBox = arena.ActiveLayoutBoxes[(int)host.SelectionAreas.Entries[0].NodeIndex];
            LayoutBox lastBox = arena.ActiveLayoutBoxes[(int)host.SelectionAreas.Entries[^1].NodeIndex];
            Assert.True(interaction.HandlePointerDown(arena, host, firstBox.X + 10f, firstBox.Y + 10f, KeyModifiers.None, clickCount: 3));
            Assert.Contains("PrimaryAreaText", host.GetSelectedText(arena), StringComparison.Ordinal);

            // Selecting inside Area 1 must clear Area 0's selection
            Assert.True(interaction.HandlePointerDown(arena, host, lastBox.X + 10f, lastBox.Y + 10f, KeyModifiers.None, clickCount: 3));
            Assert.Contains("ChildAreaText", host.GetSelectedText(arena), StringComparison.Ordinal);
            Assert.DoesNotContain("PrimaryAreaText", host.GetSelectedText(arena), StringComparison.Ordinal);
        }
    }

    private sealed class StandaloneRichLinkScene : RaviaComponent
    {
        public int Clicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { FontSize = 16f, Width = Dimension.Px(260f) };
            b.BeginRichText(in s, default, selfId.Value, 1u);
            RichTextSpan link = new() { LinkId = 1, Color = ColorToken.FromTheme(ThemeColorId.Accent), LetterSpacingPx = float.NaN };
            link.SetUnderline(true);
            _ = b.AddRichTextSpan("ClickThisStandaloneLink"u8, in link);
            _ = b.EndRichText();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Clicks++;
            }
        }
    }
}
