using System.Runtime.CompilerServices;
using System.Text;
using Xunit;
using InMemoryClipboard = Ravia.Tests.M5a1TypographyRichTextSelectionTestsSupport.InMemoryClipboard;
using static Ravia.Tests.M5a1TypographyRichTextSelectionTestsSupport;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5a1TypographyRichTextSelectionTests
{
    [Fact]
    public void AbiStructSizes_AndArenaOverlayCheckpointOnRootRichText_AreExact()
    {
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());
        Assert.Equal(212, Unsafe.SizeOf<Style>());
        Assert.Equal(32, Unsafe.SizeOf<NodeExt>());
        Assert.Equal(32, Unsafe.SizeOf<RichTextSpan>());
        Assert.Equal(24, Unsafe.SizeOf<SelectionHighlight>());
        Assert.Equal(280, Unsafe.SizeOf<FramePacket>());
        Assert.Equal(318_464, FrameArena.Utf8CapacityBytes);

        // Root <RichText> with 2+ interpolated spans + ArenaOverlayCheckpoint save/restore
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new RootRichTextComponent();
        ComponentId rootId = host.MountRoot(root);

        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 100f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);
        Assert.Equal(1u, arena.NodeCount);
        Assert.Equal(ElementKind.RichText, arena.ActiveNodes[0].Kind);
        Assert.Equal(1u, arena.NodeExtCount);
        Assert.Equal(3u, arena.RichTextSpanCount);
        Assert.Equal("First=12 / Second=34", Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in arena.ActiveNodes[0])));

        // Diagnostics overlay pass on a root <RichText> must wrap cleanly (isLeafRoot) and restore checkpoint cleanly
        arena.BeginDiagnosticsOverlayPass(out FrameBuilder overlayBuilder, out ArenaOverlayCheckpoint checkpoint);
        Assert.True(arena.NodeCount >= 2u);
        _ = overlayBuilder.Box(Style.Default);
        arena.RestoreOverlayCheckpoint(in checkpoint);
        Assert.Equal(1u, arena.NodeCount);
        Assert.Equal(1u, arena.NodeExtCount);
        Assert.Equal(3u, arena.RichTextSpanCount);
        Assert.Equal(ElementKind.RichText, arena.ActiveNodes[0].Kind);
    }

    [Fact]
    public void CollectibleAlcFontRegistration_UnloadsCleanlyWithoutPinningAlc()
    {
        WeakReference alcWeak = RegisterFontInCollectibleAlc(out int countDuring);
        Assert.True(countDuring >= 1);

        for (int i = 0; i < 8 && alcWeak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(alcWeak.IsAlive, "RaviaFontRegistry must not retain strong references to collectible AssemblyLoadContext.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterFontInCollectibleAlc(out int activeCountDuring)
    {
        var alc = new CollectibleDummyAlc();
        var weak = new WeakReference(alc, trackResurrection: true);
        byte[] fakeTtf = [0x00, 0x01, 0x00, 0x00, 0x11, 0x22, 0x33, 0x44];
        string fam = "CollectibleTemp_" + Guid.NewGuid().ToString("N");
        bool ok = RaviaFontRegistry.RegisterBytes(fam, fakeTtf, alc);
        Assert.True(ok);
        activeCountDuring = RaviaFontRegistry.ActiveEntryCount;
        alc.Unload();
        return weak;
    }

    [Fact]
    public void SelectionArea_MemoizedSubtree_OptOut_NonFocusableShortcuts_AndLargeClipboardExtract()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var clipboard = new InMemoryClipboard();
        host.AttachPlatformServices(textMetrics: null, clipboard: clipboard);
        var interaction = new InteractionController();

        var scene = new RichTextAndSelectionScene();
        ComponentId rootId = host.MountRoot(scene);

        // Render Frame 1 + Frame 2 so MemoizedChildParagraph is memoized on Frame 2!
        void RenderFrame()
        {
            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();

            // Populate deterministic synthetic LayoutBoxes for every node (matching vertical stack)
            unsafe
            {
                LayoutBox* boxes = arena.BuildPacket().LayoutBoxesOut;
                float y = 12f;
                for (int i = 0; i < arena.NodeCount; i++)
                {
                    if (i == 0)
                    {
                        boxes[i] = new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f);
                    }
                    else
                    {
                        boxes[i] = new LayoutBox(12f, y, 360f, 24f, 360f, 24f);
                        y += 30f;
                    }
                }
            }
        }

        RenderFrame();
        Assert.Equal(1, scene.ChildInstance!.RenderCount);

        // Mark only root dirty -> MemoizedChildParagraph is copied via TryCopySubtreeFromPreviousHalf!
        host.MarkComponentDirty(rootId);
        RenderFrame();
        Assert.Equal(1, scene.ChildInstance!.RenderCount);
        Assert.True(host.MemoizedSubtreeHitCount >= 1);

        // Verify memoized child paragraph is STILL captured in SelectionAreas, while OptOut nodes are excluded!
        Assert.Equal(3, host.SelectionAreas.SelectableEntryCount); // Heading, RichText, MemoizedChildParagraph

        // Non-Focusable Cmd/Ctrl+A + Cmd/Ctrl+C with FocusedComponentId == 0!
        Assert.Equal(0u, interaction.Snapshot.FocusedComponentId);
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.A, KeyModifiers.Meta));
        Assert.Equal(3u, arena.SelectionHighlightCount);
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.C, KeyModifiers.Meta));

        Assert.Contains("Heading Title", clipboard.Text, StringComparison.Ordinal);
        Assert.Contains("Count 0042", clipboard.Text, StringComparison.Ordinal);
        Assert.Contains("Memoized second paragraph.", clipboard.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("DoNotCopyButton", clipboard.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("DoNotCopyOptOut", clipboard.Text, StringComparison.Ordinal);

        // Double-click selects a single word
        uint headingNodeIdx = host.SelectionAreas.Entries[0].NodeIndex;
        LayoutBox hBox = arena.ActiveLayoutBoxes[(int)headingNodeIdx];
        Assert.True(interaction.HandlePointerDown(arena, host, hBox.X + 10f, hBox.Y + 12f, KeyModifiers.None, clickCount: 2));
        Assert.Equal("Heading", host.GetSelectedText(arena));

        // Escape clears selection
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.Escape, KeyModifiers.None));
        Assert.Equal(string.Empty, host.GetSelectedText(arena));
        Assert.Equal(0u, arena.SelectionHighlightCount);

        // Clickable <Span OnClick> inside <RichText> (both method-group & @foreach captured key) + 4px drag threshold
        uint richNodeIdx = host.SelectionAreas.Entries[1].NodeIndex;
        LayoutBox rBox = arena.ActiveLayoutBoxes[(int)richNodeIdx];
        // Text is "Count 0042 · Help #kyoto #autumn " -> fallback charAdvance = 14 * 0.6 = 8.4px
        // "Count 0042 · " is 14 bytes (· is 2 bytes), "Help" is bytes 14..18, "#kyoto" is 19..25, "#autumn" is 26..33
        float helpX = rBox.X + (15.5f * 8.4f);
        float midY = rBox.Y + 12f;
        Assert.True(interaction.HandlePointerDown(arena, host, helpX, midY));
        Assert.True(interaction.HandlePointerUp(arena, host, helpX, midY));
        Assert.Equal(1, scene.MethodLinkClicks);

        // Dragging > 4 px cancels link click and selects text instead
        float kyotoX = rBox.X + (21.0f * 8.4f);
        Assert.True(interaction.HandlePointerDown(arena, host, kyotoX, midY));
        _ = interaction.HandlePointerMove(arena, host, kyotoX + 30f, midY);
        _ = interaction.HandlePointerUp(arena, host, kyotoX + 30f, midY);
        Assert.Equal(string.Empty, scene.LastClickedTag);
        Assert.NotEmpty(host.GetSelectedText(arena));

        // Clean tap (< 4 px) on "#autumn" fires captured-key lambda with "autumn"
        float autumnX = rBox.X + (28.0f * 8.4f);
        Assert.True(interaction.HandlePointerDown(arena, host, autumnX, midY));
        Assert.True(interaction.HandlePointerUp(arena, host, autumnX + 1f, midY));
        Assert.Equal("autumn", scene.LastClickedTag);

        // Focused <TextInput> MUST win Cmd/Ctrl+A & Cmd/Ctrl+C over <SelectionArea>
        scene.IncludeTextInput = true;
        host.MarkComponentDirty(rootId);
        RenderFrame();
        // Focus the text input via InteractionController snapshot
        interaction.SetSnapshot(host, new InteractionSnapshot(0u, 0u, 0u, 0u, rootId.Value, 105u, true));
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.A, KeyModifiers.Meta));
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("InputValue", clipboard.Text);
    }

    [Fact]
    public void ZeroGcSteadyStateGate_120FramesWithFontsEmojiRichTextMemoizedSubtreeAndSelection()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var interaction = new InteractionController();
        var scene = new RichTextAndSelectionScene();
        ComponentId rootId = host.MountRoot(scene);

        void RenderOneFrame(bool dirtyRoot)
        {
            if (dirtyRoot)
            {
                host.MarkComponentDirty(rootId);
            }

            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Warmup frames + select all so SelectionHighlights are actively emitted every frame
        RenderOneFrame(dirtyRoot: true);
        RenderOneFrame(dirtyRoot: true);
        Assert.True(host.SelectionAreas.SelectAll());
        host.SelectionAreas.EmitHighlightsToArena(arena);
        RenderOneFrame(dirtyRoot: true);
        Assert.True(arena.SelectionHighlightCount > 0);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 120; f++)
        {
            scene.PhotoCount = 42 + (f & 7);
            RenderOneFrame(dirtyRoot: true);
            _ = host.SelectionAreas.TryExtractSelectedUtf8(arena, out ReadOnlySpan<byte> _);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void NodeExtPatchFactories_TriStateRichSpans_AndFrameArenaOverflowGuards_WorkCleanly()
    {
        NodeExt ext = default;
        NodeExtPatch.ForFontFamily(42).ApplyTo(ref ext);
        NodeExtPatch.ForItalic(true).ApplyTo(ref ext);
        NodeExtPatch.ForUnderline(true).ApplyTo(ref ext);
        NodeExtPatch.ForStrikethrough(true).ApplyTo(ref ext);
        NodeExtPatch.ForTabularNums(true).ApplyTo(ref ext);
        NodeExtPatch.ForIgnoreTextScale(true).ApplyTo(ref ext);
        NodeExtPatch.ForTextAlign(TextAlign.End).ApplyTo(ref ext);
        NodeExtPatch.ForTextOverflow(TextOverflow.Ellipsis).ApplyTo(ref ext);
        NodeExtPatch.ForLetterSpacing(1.25f).ApplyTo(ref ext);

        Assert.Equal((ushort)42, ext.FontFamilyId);
        Assert.True(ext.IsItalic);
        Assert.True(ext.IsUnderline);
        Assert.True(ext.IsStrikethrough);
        Assert.True(ext.IsTabularNums);
        Assert.True(ext.IgnoreTextScale);
        Assert.Equal(TextAlign.End, ext.TextAlign);
        Assert.Equal(TextOverflow.Ellipsis, ext.TextOverflow);
        Assert.Equal(1.25f, ext.LetterSpacingPx);

        // Clear booleans via patches
        NodeExtPatch.ForItalic(false).ApplyTo(ref ext);
        NodeExtPatch.ForUnderline(false).ApplyTo(ref ext);
        NodeExtPatch.ForStrikethrough(false).ApplyTo(ref ext);
        NodeExtPatch.ForTabularNums(false).ApplyTo(ref ext);
        NodeExtPatch.ForIgnoreTextScale(false).ApplyTo(ref ext);
        Assert.False(ext.IsItalic);
        Assert.False(ext.IsUnderline);
        Assert.False(ext.IsStrikethrough);
        Assert.False(ext.IsTabularNums);
        Assert.False(ext.IgnoreTextScale);

        // Tri-state RichTextSpan overrides (set true, then explicit false)
        RichTextSpan span = default;
        span.SetItalic(true);
        span.SetUnderline(true);
        span.SetStrikethrough(true);
        span.SetTabularNums(true);
        Assert.Equal(RichTextSpanFlags.Italic, span.Flags & (RichTextSpanFlags.ItalicSet | RichTextSpanFlags.ItalicValue));
        span.SetItalic(false);
        span.SetUnderline(false);
        span.SetStrikethrough(false);
        span.SetTabularNums(false);
        Assert.Equal(RichTextSpanFlags.ItalicSet, span.Flags & (RichTextSpanFlags.ItalicSet | RichTextSpanFlags.ItalicValue));

        // FrameBuilder interpolated Text(in Style, in NodeExt, ...) + PreviousNodeExtCount + TryAddSelectionHighlight bounds
        using var arena = new FrameArena();
        arena.OsTextScale = 1.25f;
        Assert.Equal(1.25f, arena.OsTextScale);
        Assert.Throws<ArgumentOutOfRangeException>(() => arena.OsTextScale = -1f);

        FrameBuilder b1 = arena.BeginFrame(300f, 100f, 1f);
        Style s = Style.Default with { FontSize = 15f };
        NodeExt e1 = new() { LetterSpacingPx = 0.5f, IsItalic = true };
        int val = 99;
        uint n0 = b1.Text(in s, in e1, $"Score={val}");
        Assert.Equal(0u, n0);
        Assert.True(arena.TryGetNodeExt(n0, out NodeExt readExt));
        Assert.Equal(0.5f, readExt.LetterSpacingPx);
        Assert.Equal(1, arena.ActiveNodeExts.Length);
        Assert.True(arena.ActiveNodeExtIndices.Length >= 1);
        Assert.True(arena.TryAddSelectionHighlight(n0, 0u, 5u, ColorToken.FromTheme(ThemeColorId.Accent)));
        Assert.False(arena.TryAddSelectionHighlight(999u, 0u, 1u, ColorToken.FromTheme(ThemeColorId.Accent)));
        Assert.Equal(1u, arena.SelectionHighlightCount);
        Assert.Equal(1, arena.ActiveSelectionHighlights.Length);
        arena.ClearSelectionHighlights();
        Assert.Equal(0u, arena.SelectionHighlightCount);

        // Next frame preserves previous half's NodeExt count for memoization
        _ = arena.BeginFrame(300f, 100f, 1f);
        Assert.Equal(1u, arena.PreviousNodeExtCount);
        Assert.Equal(0u, arena.PreviousRichTextSpanCount);
    }

    [Fact]
    public void SelectionArea_BackwardDrag_TripleClick_ShiftClick_LargePoolClipboard_AndOutsideClickClear()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var clipboard = new InMemoryClipboard();
        host.AttachPlatformServices(textMetrics: null, clipboard: clipboard);
        var interaction = new InteractionController();

        // Large paragraph (> 4096 bytes) to exercise ArrayPool<byte> fallback path in SelectionAreaStateTable.Clipboard
        var largeScene = new LargeSelectionScene();
        ComponentId rootId = host.MountRoot(largeScene);

        void Render()
        {
            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(500f, 400f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            unsafe
            {
                LayoutBox* boxes = arena.BuildPacket().LayoutBoxesOut;
                boxes[0] = new LayoutBox(0f, 0f, 500f, 400f, 500f, 400f);
                boxes[1] = new LayoutBox(10f, 10f, 480f, 30f, 480f, 30f);
                boxes[2] = new LayoutBox(10f, 50f, 480f, 30f, 480f, 30f);
                boxes[3] = new LayoutBox(10f, 90f, 480f, 30f, 480f, 30f);
            }
        }

        Render();

        // Triple-click selects entire first paragraph
        Assert.True(interaction.HandlePointerDown(arena, host, 40f, 20f, KeyModifiers.None, clickCount: 3));
        Assert.Equal("Alpha Beta Gamma", host.GetSelectedText(arena));

        // Shift+Click extends selection to second paragraph
        Assert.True(interaction.HandlePointerDown(arena, host, 80f, 60f, KeyModifiers.Shift, clickCount: 1));
        Assert.Contains("Alpha Beta Gamma", host.GetSelectedText(arena), StringComparison.Ordinal);

        // Backward drag from paragraph 2 up into paragraph 1
        Assert.True(interaction.HandlePointerDown(arena, host, 90f, 60f, KeyModifiers.None, clickCount: 1));
        _ = interaction.HandlePointerMove(arena, host, 25f, 20f, KeyModifiers.None);
        _ = interaction.HandlePointerUp(arena, host, 25f, 20f, KeyModifiers.None);
        Assert.NotEmpty(host.GetSelectedText(arena));

        // Cmd+A + Cmd+C copies > 5000 bytes cleanly via ArrayPool fallback
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.A, KeyModifiers.Control));
        Assert.True(interaction.HandleKeyDown(arena, host, KeyCode.C, KeyModifiers.Control));
        Assert.True(clipboard.Text.Length > 4500);

        // Click outside SelectionArea clears selection
        _ = interaction.HandlePointerDown(arena, host, 495f, 395f, KeyModifiers.None, clickCount: 1);
        Assert.Equal(string.Empty, host.GetSelectedText(arena));

        // Explicit ClearAllSelections and host unmount cleanup
        Assert.True(host.SelectionAreas.SelectAll());
        Assert.True(host.SelectionAreas.ClearAllSelections());
        host.SelectionAreas.EmitHighlightsToArena(arena);
        Assert.Equal(string.Empty, host.GetSelectedText(arena));
        host.Clear();
        Assert.Equal(0, host.SelectionAreas.AreaCount);
    }

    private sealed class LargeSelectionScene : RaviaComponent
    {
        private static readonly byte[] BigParagraphUtf8 = Encoding.UTF8.GetBytes(new string('X', 5000));

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(500f), Height = Dimension.Px(400f) };
            _ = b.BeginSelectionArea(in root, selfId.Value, 1u);
            Style t = Style.Default with { FontSize = 14f };
            _ = b.Text(in t, "Alpha Beta Gamma"u8, selfId.Value, 2u);
            _ = b.Text(in t, "Delta Epsilon Zeta"u8, selfId.Value, 3u);
            _ = b.Text(in t, BigParagraphUtf8, selfId.Value, 4u);
            b.EndSelectionArea();
        }
    }

    [Fact]
    public void SelectionArea_MultipleAreas_MemoizedAreaRebase_AndPruneUnvisited_WorkCleanly()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var clipboard = new InMemoryClipboard();
        host.AttachPlatformServices(textMetrics: null, clipboard: clipboard);
        var interaction = new InteractionController();
        var scene = new MultiAreaMemoizedScene();
        ComponentId rootId = host.MountRoot(scene);

        void Render()
        {
            host.BeginRenderFrame();
            InteractionSnapshot snap = interaction.Snapshot;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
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
        }

        // Frame 1 mounts child with its own SelectionArea + SelectionOptOut
        Render();
        Assert.Equal(2, host.SelectionAreas.AreaCount);

        // Frame 2: dirty root only -> child SelectionArea + OptOut is memoized & rebased via RebaseForComponent!
        host.MarkComponentDirty(rootId);
        Render();
        Assert.Equal(2, host.SelectionAreas.AreaCount);
        Assert.True(host.MemoizedSubtreeHitCount >= 1);

        // No-op Escape / Ctrl+C when nothing is selected returns false
        Assert.False(interaction.HandleKeyDown(arena, host, KeyCode.Escape, KeyModifiers.None));
        Assert.False(interaction.HandleKeyDown(arena, host, KeyCode.C, KeyModifiers.Control));
        Assert.False(host.SelectionAreas.HasAnySelection);

        // Select text in child area, then unmount child area -> PruneUnvisited cleans up cleanly
        int lastEntryIdx = host.SelectionAreas.SelectableEntryCount - 1;
        uint childTextIdx = host.SelectionAreas.Entries[lastEntryIdx].NodeIndex;
        LayoutBox childBox = arena.ActiveLayoutBoxes[(int)childTextIdx];
        Assert.True(interaction.HandlePointerDown(arena, host, childBox.X + 10f, childBox.Y + 10f, KeyModifiers.None, clickCount: 3));
        Assert.Contains("ChildAreaText", host.GetSelectedText(arena), StringComparison.Ordinal);

        scene.ShowChildArea = false;
        host.MarkComponentDirty(rootId);
        Render();
        Assert.Equal(1, host.SelectionAreas.AreaCount);
        Assert.Equal(string.Empty, host.GetSelectedText(arena));
    }

    [Fact]
    public void ReviewRegressions_AreaCompaction_ClipOverlayOcclusion_DiagnosticsClear_DefaultInherit_AndZeroGcFontId()
    {
        // 1. CR-High #1: Unmounting Area 0 while Area 1 remains mounted compacts entries and preserves Area 1 selection/drag/copy.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var interaction = new InteractionController();
            var scene = new TwoToggleableAreasScene();
            ComponentId rootId = host.MountRoot(scene);

            void RenderWithBoxes()
            {
                host.BeginRenderFrame();
                InteractionSnapshot snap = interaction.Snapshot;
                FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
                host.RenderRoot(ref b, rootId);
                host.PruneUnvisitedChildren();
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
            }

            RenderWithBoxes();
            Assert.Equal(2, host.SelectionAreas.AreaCount);
            LayoutBox area1Box = arena.ActiveLayoutBoxes[(int)host.SelectionAreas.Entries[^1].NodeIndex];
            Assert.True(interaction.HandlePointerDown(arena, host, area1Box.X + 10f, area1Box.Y + 10f, KeyModifiers.None, clickCount: 3));
            Assert.Equal("SecondAreaLine", host.GetSelectedText(arena));

            // Unmount Area 0 (index 0) -> Area 1 shifts down to index 0; entries + active selection must stay valid!
            scene.ShowFirstArea = false;
            host.MarkComponentDirty(rootId);
            RenderWithBoxes();
            Assert.Equal(1, host.SelectionAreas.AreaCount);
            Assert.Equal(0, host.SelectionAreas.Entries[0].AreaIndex);
            Assert.Equal("SecondAreaLine", host.GetSelectedText(arena));

            // Pointer drag / triple-click on surviving Area 0 (formerly Area 1) works cleanly
            LayoutBox survivedBox = arena.ActiveLayoutBoxes[(int)host.SelectionAreas.Entries[0].NodeIndex];
            Assert.True(interaction.HandlePointerDown(arena, host, survivedBox.X + 10f, survivedBox.Y + 10f, KeyModifiers.None, clickCount: 3));
            Assert.Equal("SecondAreaLine", host.GetSelectedText(arena));
        }

        // 2. CR-High #2: <ScrollView> clip and Pass-2 <OverlayPortal> modal occlusion block underlying <RichText> link & <SelectionArea>.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var interaction = new InteractionController();
            var scene = new ClippedAndOccludedRichScene();
            ComponentId rootId = host.MountRoot(scene);

            void RenderScene()
            {
                host.BeginRenderFrame();
                InteractionSnapshot snap = interaction.Snapshot;
                FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in snap, host);
                host.RenderRoot(ref b, rootId);
                unsafe
                {
                    LayoutBox* boxes = arena.BuildPacket().LayoutBoxesOut;
                    // Node 0: root Col (0,0,400,300)
                    boxes[0] = new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f);
                    // Node 1: SelectionArea / ScrollView clip container (0,0,400,80)
                    boxes[1] = new LayoutBox(0f, 0f, 400f, 80f, 400f, 80f);
                    // Node 2: visible bordered RichText inside clip (10,10,300,30)
                    boxes[2] = new LayoutBox(10f, 10f, 300f, 30f, 300f, 30f);
                    // Node 3: clipped-out RichText below clip bottom (10,120,300,30)
                    boxes[3] = new LayoutBox(10f, 120f, 300f, 30f, 300f, 30f);
                    // Node 4: SelectionOptOut box (10,45,300,25)
                    boxes[4] = new LayoutBox(10f, 45f, 300f, 25f, 300f, 25f);
                    // Node 5: text inside opt-out (12,47,200,20)
                    boxes[5] = new LayoutBox(12f, 47f, 200f, 20f, 200f, 20f);
                    if (arena.NodeCount > 6)
                    {
                        // Node 6: Pass-2 OverlayPortal modal covering everything (0,0,400,300)
                        boxes[6] = new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f);
                    }
                }
            }

            RenderScene();

            // Clicking clipped-out RichText at y=130 must NOT select or trigger link
            Assert.False(interaction.HandlePointerDown(arena, host, 40f, 130f));
            _ = interaction.HandlePointerUp(arena, host, 40f, 130f);
            Assert.Equal(0, scene.ClippedLinkClicks);
            Assert.False(host.SelectionAreas.HasAnySelection);

            // Clicking inside SelectionOptOut at y=55 must NOT start selection in enclosing area
            Assert.False(interaction.HandlePointerDown(arena, host, 40f, 55f));
            Assert.False(host.SelectionAreas.HasAnySelection);

            // Clicking visible bordered RichText at x=30, y=22 triggers link click cleanly
            Assert.True(interaction.HandlePointerDown(arena, host, 30f, 22f));
            Assert.True(interaction.HandlePointerUp(arena, host, 30f, 22f));
            Assert.Equal(1, scene.VisibleLinkClicks);

            // Now open Pass-2 modal overlay covering the whole viewport -> clicking x=30, y=22 must be occluded!
            scene.ShowModalOverlay = true;
            host.MarkComponentDirty(rootId);
            RenderScene();
            _ = interaction.HandlePointerDown(arena, host, 30f, 22f);
            _ = interaction.HandlePointerUp(arena, host, 30f, 22f);
            Assert.Equal(1, scene.VisibleLinkClicks);
            Assert.False(host.SelectionAreas.HasAnySelection);
        }

        // 3. CR-High #4: Diagnostics live override replaces text-center with text-right and clears italic/underline/tracking cleanly.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            ComponentId mountedId = host.MountRoot(new RootRichTextComponent());
            host.SetDiagnosticsStyleOverride(
                mountedId,
                501u,
                StyleOverride.Empty
                    .WithTextAlign(TextAlign.End)
                    .WithItalic(false)
                    .WithUnderline(false)
                    .WithLetterSpacing(0f));
            host.SetDiagnosticsStyleOverride(
                mountedId,
                502u,
                StyleOverride.Empty
                    .WithTextAlign(TextAlign.End)
                    .WithItalic(false)
                    .WithLetterSpacing(0f));

            host.BeginRenderFrame();
            InteractionSnapshot empty = default;
            FrameBuilder b = arena.BeginFrame(300f, 120f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            Style s = Style.Default with { FontSize = 14f };
            NodeExt authored = new()
            {
                LetterSpacingPx = 1.6f,
                TextAlign = TextAlign.Center,
                IsItalic = true,
                IsUnderline = true,
            };
            uint tNode = b.Text(in s, in authored, "Aligned"u8, mountedId.Value, 501u);
            b.BeginRichText(in s, in authored, mountedId.Value, 502u);
            _ = b.AddRichTextSpan("DefaultInheritSpan"u8);
            uint rNode = b.EndRichText();
            b.CloseCol();

            Assert.True(arena.TryGetNodeExt(tNode, out NodeExt resolvedTextExt));
            Assert.Equal(TextAlign.End, resolvedTextExt.TextAlign);
            Assert.False(resolvedTextExt.IsItalic);
            Assert.False(resolvedTextExt.IsUnderline);
            Assert.Equal(0f, resolvedTextExt.LetterSpacingPx);

            Assert.True(arena.TryGetNodeExt(rNode, out NodeExt resolvedRichExt));
            Assert.Equal(TextAlign.End, resolvedRichExt.TextAlign);
            Assert.False(resolvedRichExt.IsItalic);
            Assert.Equal(0f, resolvedRichExt.LetterSpacingPx);

            // 4. SA-Blocking #3: parameterless AddRichTextSpan(utf8) uses RichTextSpan.Inherit (LetterSpacingPx = NaN).
            ReadOnlySpan<RichTextSpan> spans = arena.GetRichTextSpans(in resolvedRichExt);
            Assert.Equal(1, spans.Length);
            Assert.True(float.IsNaN(spans[0].LetterSpacingPx));
        }

        // 5. CR-Med #9: Unnormalized family name lookup ("Playfair_Display") allocates 0 B in steady state.
        ushort firstId = RaviaFontRegistry.GetOrRegisterId("Playfair_Display");
        Assert.True(firstId >= 1);
        Assert.Equal(firstId, RaviaFontRegistry.TryGetId("Playfair_Display"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool allMatched = true;
        for (int i = 0; i < 64; i++)
        {
            if (RaviaFontRegistry.GetOrRegisterId("Playfair_Display") != firstId ||
                RaviaFontRegistry.TryGetId("Playfair_Display") != firstId)
            {
                allMatched = false;
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allMatched);
        Assert.Equal(0L, delta);
    }

    private sealed class TwoToggleableAreasScene : RaviaComponent
    {
        public bool ShowFirstArea { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenCol(in root, selfId.Value, 1u);
            if (ShowFirstArea)
            {
                _ = b.BeginSelectionArea(in root, selfId.Value, 10u);
                Style t = Style.Default with { FontSize = 14f };
                _ = b.Text(in t, "FirstAreaLine"u8, selfId.Value, 11u);
                b.EndSelectionArea();
            }

            _ = b.BeginSelectionArea(in root, selfId.Value, 20u);
            Style t2 = Style.Default with { FontSize = 14f };
            _ = b.Text(in t2, "SecondAreaLine"u8, selfId.Value, 21u);
            b.EndSelectionArea();
            b.CloseCol();
        }
    }

    private sealed class ClippedAndOccludedRichScene : RaviaComponent
    {
        public bool ShowModalOverlay { get; set; }
        public int VisibleLinkClicks { get; private set; }
        public int ClippedLinkClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style clippedArea = Style.Default with { Direction = FlexDirection.Column, Overflow = OverflowMode.Clip };
            _ = b.BeginSelectionArea(in clippedArea, selfId.Value, 2u);

            Style borderedText = Style.Default with
            {
                FontSize = 14f,
                BorderWidth = 4f,
                Padding = new Edges(2f, 2f, 2f, 2f),
            };
            b.BeginRichText(in borderedText, default, selfId.Value, 3u);
            RichTextSpan visLink = new() { LinkId = 1, LetterSpacingPx = float.NaN };
            _ = b.AddRichTextSpan("VisibleLinkText"u8, in visLink);
            _ = b.EndRichText();

            b.BeginRichText(in borderedText, default, selfId.Value, 4u);
            RichTextSpan clipLink = new() { LinkId = 2, LetterSpacingPx = float.NaN };
            _ = b.AddRichTextSpan("ClippedOutLink"u8, in clipLink);
            _ = b.EndRichText();

            _ = b.BeginSelectionOptOut(Style.Default, selfId.Value, 5u);
            _ = b.Text(in borderedText, "OptOutLabel"u8, selfId.Value, 6u);
            b.EndSelectionOptOut();

            b.EndSelectionArea();

            if (ShowModalOverlay)
            {
                Style modal = Style.Default with
                {
                    Flags = StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer | StyleFlags.OverlayFocusTrap,
                };
                _ = b.Box(in modal, selfId.Value, 7u);
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (slotId == 1)
            {
                VisibleLinkClicks++;
            }
            else if (slotId == 2)
            {
                ClippedLinkClicks++;
            }
        }
    }
}
