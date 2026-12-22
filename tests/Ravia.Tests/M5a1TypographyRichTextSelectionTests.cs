using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using Ravia.Bridge;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[CollectionDefinition("GlobalRegistryAndZeroGc", DisableParallelization = true)]
public sealed class GlobalRegistryAndZeroGcCollection;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5a1TypographyRichTextSelectionTests
{
    private sealed class InMemoryClipboard : IClipboard
    {
        public string Text { get; private set; } = string.Empty;

        public void WriteUtf8(ReadOnlySpan<byte> utf8)
        {
            Text = Encoding.UTF8.GetString(utf8);
        }

        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Text);
            if (bytes.Length > destination.Length)
            {
                bytesWritten = 0;
                return false;
            }

            bytes.CopyTo(destination);
            bytesWritten = bytes.Length;
            return true;
        }
    }

    private sealed class MemoizedChildParagraph : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            NodeExt ext = new() { IsItalic = true, LetterSpacingPx = 0.5f };
            _ = b.Text(in s, in ext, "Memoized second paragraph."u8, selfId.Value, 501u);
        }
    }

    private sealed class RichTextAndSelectionScene : RaviaComponent
    {
        private const uint AreaKey = 100u;
        private const uint HeadingKey = 101u;
        private const uint RichKey = 102u;
        private const uint OptOutBtnKey = 103u;
        private const uint OptOutBoxKey = 104u;
        private const uint InputKey = 105u;
        private const ushort MethodLinkSlot = 1;
        private const ushort KeyedLinkSlot = 2;

        private static readonly string[] Tags = ["kyoto", "autumn"];
        private static readonly KeyedEventThunk<string> TagThunk = static (owner, tag, in _) =>
        {
            var self = (RichTextAndSelectionScene)owner;
            self.LastClickedTag = tag;
        };

        public int PhotoCount { get; set; } = 42;
        public int MethodLinkClicks { get; private set; }
        public string LastClickedTag { get; private set; } = string.Empty;
        public MemoizedChildParagraph? ChildInstance { get; private set; }
        public bool IncludeTextInput { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = Edges.All(12f),
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
            };
            _ = b.BeginSelectionArea(in root, selfId.Value, AreaKey);

            Style hStyle = Style.Default with { FontSize = 18f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            NodeExt hExt = new()
            {
                FontFamilyId = RaviaFontRegistry.GetOrRegisterId("TestFont"),
                TextAlign = TextAlign.Start,
                IgnoreTextScale = true,
            };
            _ = b.Text(in hStyle, in hExt, "Heading Title"u8, selfId.Value, HeadingKey);

            Style rStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
            b.BeginRichText(in rStyle, default, selfId.Value, RichKey);
            _ = b.AddRichTextSpan("Count "u8);
            RichTextSpan numSpan = new() { FontWeight = 700, LetterSpacingPx = float.NaN };
            numSpan.SetTabularNums(true);
            _ = b.AddRichTextSpan($"{PhotoCount:D4}", in numSpan);
            _ = b.AddRichTextSpan(" · "u8);
            RichTextSpan methodSpan = new() { Color = ColorToken.FromTheme(ThemeColorId.Accent), LetterSpacingPx = float.NaN, LinkId = MethodLinkSlot };
            methodSpan.SetUnderline(true);
            _ = b.AddRichTextSpan("Help"u8, in methodSpan);
            _ = b.AddRichTextSpan(" "u8);
            for (int i = 0; i < Tags.Length; i++)
            {
                string tag = Tags[i];
                RichTextSpan tagSpan = new() { Color = ColorToken.FromTheme(ThemeColorId.Accent), LetterSpacingPx = float.NaN, LinkId = KeyedLinkSlot };
                tagSpan.SetUnderline(true);
                _ = b.AddRichTextSpan($"#{tag}", in tagSpan, tag, TagThunk);
                _ = b.AddRichTextSpan(" "u8);
            }

            _ = b.EndRichText();

            // Memoized child component inside <SelectionArea>
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out MemoizedChildParagraph? child, out ComponentId childId))
            {
                child = new MemoizedChildParagraph();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, child);
            }

            ChildInstance = child;
            b.RenderChild(child, childId, paramsChanged: false);

            // Opted-out button via Selectable="false"
            Style btnStyle = Style.Default with { MinHeight = Dimension.Px(32f), Padding = Edges.All(6f) };
            uint btnNode = b.OpenButton(in btnStyle, selfId.Value, OptOutBtnKey, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.PushSelectionOptOut(btnNode, selfId.Value);
            Style small = Style.Default with { FontSize = 12f };
            _ = b.Text(in small, "DoNotCopyButton"u8, selfId.Value, 601u);
            b.CloseButton();

            // Opted-out subtree via <SelectionOptOut>
            _ = b.BeginSelectionOptOut(Style.Default, selfId.Value, OptOutBoxKey);
            _ = b.Text(in small, "DoNotCopyOptOut"u8, selfId.Value, 602u);
            b.EndSelectionOptOut();

            if (IncludeTextInput)
            {
                Style inp = Style.Default with { MinHeight = Dimension.Px(32f), Width = Dimension.Px(200f) };
                _ = b.TextInput(in inp, "InputValue", hasControlledValue: true, componentId: selfId.Value, stableKey: InputKey);
            }

            b.EndSelectionArea();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == MethodLinkSlot && e.Kind == UiEventKind.Click)
            {
                MethodLinkClicks++;
            }
            else if (slotId == KeyedLinkSlot && e.Kind == UiEventKind.Click)
            {
                _ = InvokeKeyedEvent(slotId, in e);
            }
        }
    }

    private sealed class RootRichTextComponent : RaviaComponent
    {
        public int A { get; set; } = 12;
        public int B { get; set; } = 34;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { FontSize = 16f };
            b.BeginRichText(in s, default, selfId.Value, 1u);
            _ = b.AddRichTextSpan($"First={A}");
            _ = b.AddRichTextSpan(" / "u8);
            _ = b.AddRichTextSpan($"Second={B}");
            _ = b.EndRichText();
        }
    }

    private sealed class CollectibleDummyAlc() : AssemblyLoadContext("M5a1CollectibleTestAlc", isCollectible: true);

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
    public void GpuContext_FontSyncFastPath_IsZeroGc_AndTestHostExposesOsTextScaleAndSelectedText()
    {
        using var ctx = new RaviaGpuContext();
        ctx.SyncRegisteredFontsIfNeeded(); // warmup initial epoch

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            ctx.SyncRegisteredFontsIfNeeded();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        using RaviaTestHost<RichTextAndSelectionScene> testHost = RaviaTestHost.Create(new RichTextAndSelectionScene());
        testHost.OsTextScale = 1.5f;
        Assert.Equal(1.5f, testHost.OsTextScale);
        Assert.Equal(string.Empty, testHost.GetSelectedText());
    }

    [Fact]
    public void RaviaFontRegistry_FileEmbeddedPackageAndLookupEdgeCases_WorkCleanly()
    {
        Assert.Equal(RaviaFontRegistry.InheritFamilyId, RaviaFontRegistry.GetOrRegisterId(string.Empty));
        Assert.Equal(RaviaFontRegistry.DefaultSansFamilyId, RaviaFontRegistry.GetOrRegisterId("sans"));
        Assert.False(RaviaFontRegistry.RegisterBytes("", [1, 2, 3]));
        Assert.False(RaviaFontRegistry.RegisterBytes("BadEmpty", ReadOnlySpan<byte>.Empty));
        Assert.False(RaviaFontRegistry.RegisterFile("", "/nonexistent.ttf"));
        Assert.False(RaviaFontRegistry.RegisterFile("sans", "/nonexistent.ttf"));
        Assert.False(RaviaFontRegistry.RegisterEmbedded("", typeof(RaviaFontRegistry).Assembly, "x"));
        Assert.False(RaviaFontRegistry.RegisterFromAsset("MissingFam", typeof(RaviaFontRegistry).Assembly, "missing.ttf"));
        Assert.Equal(0, RaviaFontRegistry.RegisterPackage(typeof(RaviaFontRegistry).Assembly, ["", "bad-entry", "Fam|missing.ttf"]));

        string fallbackFontPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "ravia_native", "assets", "RaviaFallback-Regular.ttf"));
        Assert.True(File.Exists(fallbackFontPath), $"Expected fallback font at {fallbackFontPath}");

        string familyName = "FileMappedFallback_" + Guid.NewGuid().ToString("N");
        Assert.True(RaviaFontRegistry.RegisterFile(familyName, fallbackFontPath));
        Assert.True(RaviaFontRegistry.RegisterFile(familyName, fallbackFontPath)); // deduplicated no-op
        ushort fid = RaviaFontRegistry.TryGetId(familyName);
        Assert.NotEqual(0, fid);
        Assert.Equal(RaviaFontRegistry.InheritFamilyId, RaviaFontRegistry.TryGetId(string.Empty));
        Assert.Equal(RaviaFontRegistry.DefaultSansFamilyId, RaviaFontRegistry.TryGetId("sans-serif"));

        using var gpu = new RaviaGpuContext();
        gpu.SyncRegisteredFontsIfNeeded();

        // Exercise native HitTestTextExt and MeasureSelectionExt end-to-end
        ReadOnlySpan<byte> utf8 = "Hello Rich World"u8;
        NodeExt ext = new() { FontFamilyId = fid, LetterSpacingPx = 0.5f, IsTabularNums = true };
        RichTextSpan[] spans =
        [
            new RichTextSpan { ByteStart = 0, ByteLength = 6, LetterSpacingPx = float.NaN },
            new RichTextSpan { ByteStart = 6, ByteLength = 4, FontWeight = 700, LinkId = 7, LetterSpacingPx = float.NaN },
            new RichTextSpan { ByteStart = 10, ByteLength = 6, LetterSpacingPx = float.NaN },
        ];
        TextHitTestExtResult hit = gpu.HitTestTextExt(utf8, in ext, hasExt: true, spans, 50f, 8f, 300f, 16f, 0f, 400, noWrap: false, dpiScale: 1f, osTextScale: 1f);
        Assert.InRange(hit.ByteIndex, 0, utf8.Length);

        Span<SelectionRect> rects = stackalloc SelectionRect[8];
        int rectCount = gpu.MeasureSelectionExt(utf8, in ext, hasExt: true, spans, 0, 10, 300f, 16f, 0f, 400, noWrap: false, dpiScale: 1f, osTextScale: 1f, rects);
        Assert.True(rectCount >= 1);
        Assert.True(rects[0].Width > 0f);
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

    private sealed class MemoizedChildArea : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style areaStyle = Style.Default with { Direction = FlexDirection.Column };
            _ = b.BeginSelectionArea(in areaStyle, selfId.Value, 10u);
            Style t = Style.Default with { FontSize = 14f };
            _ = b.Text(in t, "ChildAreaText"u8, selfId.Value, 11u);
            _ = b.BeginSelectionOptOut(Style.Default, selfId.Value, 12u);
            _ = b.Text(in t, "ChildOptOutText"u8, selfId.Value, 13u);
            b.EndSelectionOptOut();
            b.EndSelectionArea();
        }
    }

    private sealed class MultiAreaMemoizedScene : RaviaComponent
    {
        public bool ShowChildArea { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style area1 = Style.Default with { Direction = FlexDirection.Column };
            _ = b.BeginSelectionArea(in area1, selfId.Value, 2u);
            Style t = Style.Default with { FontSize = 14f };
            _ = b.Text(in t, "PrimaryAreaText"u8, selfId.Value, 3u);
            b.EndSelectionArea();

            if (ShowChildArea)
            {
                if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out MemoizedChildArea? child, out ComponentId childId))
                {
                    child = new MemoizedChildArea();
                    childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, child);
                }

                b.RenderChild(child, childId, paramsChanged: false);
            }

            b.CloseCol();
        }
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

    [Fact]
    public void ExternalReviewRegressions_FontSyncFailureObservability_CollectibleAlcNativePurge_AndUnicodeWordRange()
    {
        // 1. RegisterFile rejects missing files immediately without poisoning RaviaFontRegistry,
        //    so callers can retry once a valid font file is present.
        string missingPath = Path.Combine(Path.GetTempPath(), $"ravia_missing_retry_{Guid.NewGuid():N}.ttf");
        string retryFam = "RetryFileFont_" + Guid.NewGuid().ToString("N");
        Assert.False(RaviaFontRegistry.RegisterFile(retryFam, missingPath));

        string fallbackSrc = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "ravia_native", "assets", "RaviaFallback-Regular.ttf"));
        Assert.True(File.Exists(fallbackSrc), $"Expected fallback font at {fallbackSrc}");
        Assert.True(RaviaFontRegistry.RegisterFile(retryFam, fallbackSrc));

        // 2. Native font sync surfaces invalid-font failures without crashing or spinning at 120 Hz,
        //    and collectible-ALC unload triggers native `ravia_font_clear_custom` + replay of surviving fonts.
        using var gpuCtx = new RaviaGpuContext();
        gpuCtx.SyncRegisteredFontsIfNeeded();

        long removalBefore = RaviaFontRegistry.RemovalEpoch;
        byte[] validFallbackBytes = File.ReadAllBytes(fallbackSrc);
        WeakReference badAlcWeak = RegisterCollectibleFontForTest(
            "BadFont_" + Guid.NewGuid().ToString("N"),
            [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01],
            gpuCtx,
            out RaviaStatus statusDuringBad,
            out int failedDuringBad,
            out long steadyGcBytesDuringBad);

        Assert.Equal(RaviaStatus.InvalidArgument, statusDuringBad);
        Assert.True(failedDuringBad >= 1);
        Assert.Equal(0L, steadyGcBytesDuringBad);

        for (int i = 0; i < 8 && badAlcWeak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(badAlcWeak.IsAlive);
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBefore);

        // Syncing after collectible-ALC unload purges native custom fonts and replays only surviving valid entries!
        gpuCtx.SyncRegisteredFontsIfNeeded();
        Assert.Equal(RaviaStatus.Ok, gpuCtx.LastFontSyncStatus);
        Assert.Equal(0, gpuCtx.FailedFontSyncCount);

        // Also verify valid collectible-ALC font registers cleanly and then purges on unload.
        long removalBeforeValid = RaviaFontRegistry.RemovalEpoch;
        WeakReference validAlcWeak = RegisterCollectibleFontForTest(
            "ValidCollectible_" + Guid.NewGuid().ToString("N"),
            validFallbackBytes,
            gpuCtx,
            out RaviaStatus statusDuringValid,
            out int failedDuringValid,
            out long steadyGcBytesDuringValid);
        Assert.Equal(RaviaStatus.Ok, statusDuringValid);
        Assert.Equal(0, failedDuringValid);
        Assert.Equal(0L, steadyGcBytesDuringValid);

        for (int i = 0; i < 8 && validAlcWeak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(validAlcWeak.IsAlive);
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBeforeValid);
        gpuCtx.SyncRegisteredFontsIfNeeded();
        Assert.Equal(RaviaStatus.Ok, gpuCtx.LastFontSyncStatus);
        Assert.Equal(0, gpuCtx.FailedFontSyncCount);

        long gcBeforeSteady = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            gpuCtx.SyncRegisteredFontsIfNeeded();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBeforeSteady);

        // 3. Unicode-aware double-click FindWordRange: accented Latin, em-dash, NBSP, emoji, CJK + fullwidth comma (0 B GC).
        ReadOnlySpan<byte> dashUtf8 = "héllo—wörld"u8;
        SelectionAreaStateTable.FindWordRange(dashUtf8, 0, out int s, out int e);
        Assert.Equal("héllo", Encoding.UTF8.GetString(dashUtf8[s..e]));
        int emDashOffset = Encoding.UTF8.GetByteCount("héllo");
        SelectionAreaStateTable.FindWordRange(dashUtf8, emDashOffset, out s, out e);
        Assert.Equal("—", Encoding.UTF8.GetString(dashUtf8[s..e]));
        int worldOffset = emDashOffset + Encoding.UTF8.GetByteCount("—");
        SelectionAreaStateTable.FindWordRange(dashUtf8, worldOffset, out s, out e);
        Assert.Equal("wörld", Encoding.UTF8.GetString(dashUtf8[s..e]));

        ReadOnlySpan<byte> nbspUtf8 = "foo\u00A0bar"u8;
        SelectionAreaStateTable.FindWordRange(nbspUtf8, 1, out s, out e);
        Assert.Equal("foo", Encoding.UTF8.GetString(nbspUtf8[s..e]));
        SelectionAreaStateTable.FindWordRange(nbspUtf8, 3, out s, out e);
        Assert.Equal("\u00A0", Encoding.UTF8.GetString(nbspUtf8[s..e]));

        ReadOnlySpan<byte> emojiUtf8 = "photos📸"u8;
        SelectionAreaStateTable.FindWordRange(emojiUtf8, 2, out s, out e);
        Assert.Equal("photos", Encoding.UTF8.GetString(emojiUtf8[s..e]));
        SelectionAreaStateTable.FindWordRange(emojiUtf8, 6, out s, out e);
        Assert.Equal("📸", Encoding.UTF8.GetString(emojiUtf8[s..e]));

        ReadOnlySpan<byte> cjkUtf8 = "hello你好，世界"u8;
        SelectionAreaStateTable.FindWordRange(cjkUtf8, 0, out s, out e);
        Assert.Equal("hello", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int cjkStart = Encoding.UTF8.GetByteCount("hello");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, cjkStart, out s, out e);
        Assert.Equal("你好", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int commaStart = cjkStart + Encoding.UTF8.GetByteCount("你好");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, commaStart, out s, out e);
        Assert.Equal("，", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int worldCjkStart = commaStart + Encoding.UTF8.GetByteCount("，");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, worldCjkStart, out s, out e);
        Assert.Equal("世界", Encoding.UTF8.GetString(cjkUtf8[s..e]));

        // Zero-GC steady-state guarantee for Unicode FindWordRange
        long gcBeforeWord = GC.GetAllocatedBytesForCurrentThread();
        int acc = 0;
        for (int i = 0; i < 64; i++)
        {
            SelectionAreaStateTable.FindWordRange(cjkUtf8, cjkStart, out int ws, out int we);
            SelectionAreaStateTable.FindWordRange(dashUtf8, emDashOffset, out int ds, out int de);
            acc += (we - ws) + (de - ds);
        }

        long gcDeltaWord = GC.GetAllocatedBytesForCurrentThread() - gcBeforeWord;
        Assert.True(acc > 0);
        Assert.Equal(0L, gcDeltaWord);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterCollectibleFontForTest(
        string familyName,
        byte[] fontBytes,
        RaviaGpuContext gpuCtx,
        out RaviaStatus statusAfterSync,
        out int failedCountAfterSync,
        out long steadyGcDelta)
    {
        var alc = new CollectibleDummyAlc();
        var weak = new WeakReference(alc, trackResurrection: true);
        Assert.True(RaviaFontRegistry.RegisterBytes(familyName, fontBytes, alc));
        gpuCtx.SyncRegisteredFontsIfNeeded();
        statusAfterSync = gpuCtx.LastFontSyncStatus;
        failedCountAfterSync = gpuCtx.FailedFontSyncCount;

        // Second sync without epoch change must allocate 0 B (no 120 Hz retry storm even on invalid bytes)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 16; i++)
        {
            gpuCtx.SyncRegisteredFontsIfNeeded();
        }

        steadyGcDelta = GC.GetAllocatedBytesForCurrentThread() - before;
        alc.Unload();
        return weak;
    }
}
