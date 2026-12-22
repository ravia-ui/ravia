using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

public sealed class M4b1TextAreaTests
{
    [Fact]
    public void TextInputBuffer_MultilineNormalizationAndLineNavigation()
    {
        var buf = new TextInputBuffer { IsMultiline = true };
        buf.SetUtf8("Line 1\r\nLine 2\rLine 3"u8);
        Assert.Equal("Line 1\nLine 2\nLine 3", buf.GetString());

        Assert.True(buf.MoveLineStart(extendSelection: false));
        Assert.Equal("Line 1\nLine 2\n".Length, buf.CaretByteIndex);

        Assert.True(buf.MoveLineEnd(extendSelection: true));
        Assert.Equal("Line 3", System.Text.Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        Assert.True(buf.InsertUtf8("Updated\r\nNext"u8));
        Assert.Equal("Line 1\nLine 2\nUpdated\nNext", buf.GetString());

        // IME preedit preserves newlines in multiline mode.
        Assert.True(buf.SetMarkedTextUtf8("a\nb"u8, 0, 3));
        Assert.True(buf.CommitMarkedTextUtf8("c\nd"u8));
        Assert.EndsWith("c\nd", buf.GetString(), StringComparison.Ordinal);

        // Native overlay UTF-8 sync preserves newlines.
        Assert.True(buf.ApplyNativeOverlayUtf8("One\r\nTwo"u8, 4, 3));
        Assert.Equal("One\nTwo", buf.GetString());
        Assert.Equal("Two", System.Text.Encoding.UTF8.GetString(buf.SelectedUtf8Span));
    }

    [Fact]
    public void TextArea_KeyboardEditingStickyColumnScrollChainingImeAndZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 260);
        host.AttachPlatformServices(gpuCtx, clipboard: null);
        host.TextInputStates.UseNativeTextInputOverlay = true;

        var root = new TextAreaScrollHostComponent();
        ComponentId rootId = host.MountRoot(root);
        var controller = new InteractionController();
        ThemePalette palette = ThemePalettes.Dark;

        void RenderAndLayout()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(360f, 260f, 1f);
            b.AttachContext(controller.Snapshot, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            _ = headless.RenderFrame(gpuCtx, arena, in palette);
            host.SyncPostLayoutMetrics(arena);
        }

        // Render & compute real Taffy layout + sync slots.
        RenderAndLayout();

        // Focus TextArea via pointer down inside it.
        Assert.True(controller.HandlePointerDown(arena, host, 40f, 30f));
        Assert.True(controller.HandlePointerUp(arena, host, 40f, 30f));

        // NativeTextInputOverlaySpec exposes IsMultiline == true.
        Assert.True(host.TextInputStates.TryGetNativeOverlaySpec(rootId.Value, 2u, in palette, out NativeTextInputOverlaySpec spec));
        Assert.True(spec.IsMultiline);

        // Disable mobile overlay suppression so desktop caret/selection quads render.
        host.TextInputStates.UseNativeTextInputOverlay = false;

        // Enter inserts '\n' (does NOT submit).
        Assert.True(controller.HandleTextInput(arena, host, "First line text"u8));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None));
        Assert.True(controller.HandleTextInput(arena, host, "Mid"u8));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None));
        Assert.True(controller.HandleTextInput(arena, host, "Third line longer text"u8));
        Assert.Equal(0, root.SubmitCount);
        Assert.Equal("First line text\nMid\nThird line longer text", host.TextInputStates.GetTextString(rootId.Value, 2u));

        // Cmd/Ctrl+Enter emits Change + Submit.
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.Control));
        Assert.Equal(1, root.SubmitCount);
        Assert.Equal(1, root.ChangeCount);

        // Sticky PreferredCaretX across Up/Down through shorter middle line!
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.End, KeyModifiers.None));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Up, KeyModifiers.None));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Up, KeyModifiers.None));
        var slot = host.TextInputStates.TryGetSlot(rootId.Value, 2u)!;
        Assert.True(slot.Buffer.CaretByteIndex >= 10, $"Expected sticky caret X on line 0, got byte {slot.Buffer.CaretByteIndex}");

        // PageDown intercepted by focused TextArea (not stolen by outer ScrollView).
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.PageDown, KeyModifiers.None));
        Assert.Equal(slot.Buffer.LengthBytes, slot.Buffer.CaretByteIndex);

        // IME caret rect works for multiline and reports single-line height (strictly less than box height).
        Assert.True(controller.TryGetImeCaretRect(host, out float imeX, out float imeY, out float imeW, out float imeH));
        Assert.True(imeW >= 1f && imeH >= 14f && imeH < slot.InnerHeight && imeX >= 0f && imeY >= 0f);

        // Wrapped IME marked preedit renders underline quads cleanly across lines.
        Assert.True(controller.HandleImeSetMarkedText(host, "preedit line one\npreedit line two"u8, 0, 10));
        RenderAndLayout();
        Assert.True(controller.HandleImeCommitText(host, "committed"u8));

        // Scroll wheel inside TextArea when content overflows scrolls TextArea first, then chains to outer ScrollView at boundary.
        for (int i = 0; i < 8; i++)
        {
            _ = controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None);
            _ = controller.HandleTextInput(arena, host, "Extra overflow line"u8);
        }

        RenderAndLayout();
        Assert.True(slot.Buffer.VerticalScrollY > 0f, "Caret near bottom must scroll TextArea vertically");

        // Scroll up inside TextArea -> consumed by TextArea.
        float beforeScrollY = slot.Buffer.VerticalScrollY;
        Assert.True(controller.HandleScroll(arena, host, 40f, 30f, 0f, 40f));
        Assert.True(slot.Buffer.VerticalScrollY < beforeScrollY);

        // Scroll down past bottom boundary of TextArea -> chains outward to enclosing ScrollView (2-node inner content at index 1)!
        slot.Buffer.VerticalScrollY = MathF.Max(0f, slot.MultilineContentHeight - slot.InnerHeight);
        Assert.True(controller.HandleScroll(arena, host, 40f, 30f, 0f, -60f));
        RenderAndLayout();
        Assert.True(arena.ActiveNodes[1].ScrollOffsetY > 0f, "Wheel scroll at bottom of TextArea must chain to outer ScrollView.");

        // Scroll up past top boundary (0) -> chains cleanly without error.
        slot.Buffer.VerticalScrollY = 0f;
        _ = controller.HandleScroll(arena, host, 40f, 30f, 0f, 40f);
        Assert.Equal(0f, slot.Buffer.VerticalScrollY);

        // Select multi-line range & render with GPU metrics -> 0 B steady-state GC!
        slot.Buffer.SetSelectionBytes(0, 28);
        for (int w = 0; w < 5; w++)
        {
            root.TriggerDirty();
            RenderAndLayout();
        }

        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            root.TriggerDirty();
            RenderAndLayout();
        }

        long afterGc = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterGc - beforeGc);
    }

    [Fact]
    public void TextArea_PureCSharpFallbackNavigationSelectionPlaceholdersAndZeroGcUncontrolledLongString()
    {
        // Value equality for MultilineCaretMetrics & SelectionRect.
        var m1 = new MultilineCaretMetrics(10f, 20f, 18f, 1u, 3u, 54f);
        var m2 = new MultilineCaretMetrics(10f, 20f, 18f, 1u, 3u, 54f);
        var m3 = new MultilineCaretMetrics(12f, 20f, 18f, 1u, 3u, 54f);
        Assert.True(m1 == m2);
        Assert.True(m1 != m3);
        Assert.True(m1.Equals((object)m2));
        Assert.False(m1.Equals((object)"x"));
        Assert.Equal(m1.GetHashCode(), m2.GetHashCode());

        var sr1 = new SelectionRect(1f, 2f, 30f, 18f);
        var sr2 = new SelectionRect(1f, 2f, 30f, 18f);
        var sr3 = new SelectionRect(1f, 22f, 30f, 18f);
        Assert.True(sr1 == sr2);
        Assert.True(sr1 != sr3);
        Assert.True(sr1.Equals((object)sr2));
        Assert.False(sr1.Equals((object)"x"));
        Assert.Equal(sr1.GetHashCode(), sr2.GetHashCode());

        // Exercise pure C# fallback (metrics == null) for multiline caret, hit-test, selection rects, keyboard nav, and pointer drag.
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var host = new ComponentHost(); // Intentionally no TextMetrics attached -> exercises pure C# fallback!
        var root = new TextAreaScrollHostComponent();
        ComponentId rootId = host.MountRoot(root);
        var controller = new InteractionController();

        void RenderAndSync()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(360f, 260f, 1f);
            b.AttachContext(controller.Snapshot, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            gpuCtx.ComputeLayout(arena);
            host.SyncPostLayoutMetrics(arena);
        }

        RenderAndSync();
        Assert.True(controller.HandlePointerDown(arena, host, 40f, 30f));
        Assert.True(controller.HandlePointerUp(arena, host, 40f, 30f));

        // Insert multi-line text with soft wrap and blank line.
        string text = "First wrapped line with plenty of characters to wrap cleanly across columns\n\nThird line here\nFourth line end";
        Assert.True(controller.HandleTextInput(arena, host, System.Text.Encoding.UTF8.GetBytes(text)));
        RenderAndSync();

        var slot = host.TextInputStates.TryGetSlot(rootId.Value, 2u)!;
        // Home / End / Up / Down / PageUp / PageDown / Cmd+Up / Cmd+Down / Shift+Down.
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Home, KeyModifiers.None));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Up, KeyModifiers.None));
        int beforePageUp = slot.Buffer.CaretByteIndex;
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.PageUp, KeyModifiers.None));
        Assert.True(slot.Buffer.CaretByteIndex < beforePageUp);
        _ = controller.HandleKeyDown(arena, host, KeyCode.PageUp, KeyModifiers.None);
        Assert.Equal(0, slot.Buffer.CaretByteIndex);
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Down, KeyModifiers.Shift));
        Assert.True(slot.Buffer.HasSelection);
        RenderAndSync(); // Renders pure-C# fallback selection highlight rects.

        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Down, KeyModifiers.Meta));
        Assert.Equal(slot.Buffer.LengthBytes, slot.Buffer.CaretByteIndex);
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Up, KeyModifiers.Meta));
        Assert.Equal(0, slot.Buffer.CaretByteIndex);

        // Pointer drag from top into bottom & outside inner bounds exercises HitTestMultiline + auto-scroll clamp.
        Assert.True(controller.HandlePointerDown(arena, host, 30f, 18f));
        Assert.True(controller.HandlePointerMove(arena, host, 120f, 220f));
        Assert.True(controller.HandlePointerMove(arena, host, 15f, -10f));
        Assert.True(controller.HandlePointerUp(arena, host, 15f, -10f));
        RenderAndSync();

        // Direct FrameBuilder.TextAreaWithPlaceholder (empty, short, long) + applyDefaultFocusRing: false + >512B managed value at 0 B GC!
        string longValue = new('A', 700);
        string longPlaceholder = new('P', 600);
        FrameBuilder bPh = arena.BeginFrame(360f, 260f, 1f);
        _ = bPh.OpenCol(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(260f) });
        _ = bPh.TextAreaWithPlaceholder(Style.Default with { Width = Dimension.Px(200f) }, value: null, hasControlledValue: false, placeholder: null, applyDefaultFocusRing: false);
        _ = bPh.TextAreaWithPlaceholder(Style.Default with { Width = Dimension.Px(200f) }, value: null, hasControlledValue: false, placeholder: "Short hint", applyDefaultFocusRing: false);
        _ = bPh.TextAreaWithPlaceholder(Style.Default with { Width = Dimension.Px(200f) }, value: null, hasControlledValue: false, placeholder: longPlaceholder, applyDefaultFocusRing: false);
        bPh.CloseCol();

        // >512B managed string with slot == null writes directly into FrameArena UTF-8 slab with 0 B GC!
        for (int w = 0; w < 3; w++)
        {
            FrameBuilder bw = arena.BeginFrame(360f, 260f, 1f);
            _ = bw.TextArea(Style.Default with { Width = Dimension.Px(200f) }, value: longValue, hasControlledValue: true);
        }

        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            FrameBuilder bg = arena.BeginFrame(360f, 260f, 1f);
            _ = bg.TextArea(Style.Default with { Width = Dimension.Px(200f) }, value: longValue, hasControlledValue: true);
        }

        long afterGc = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterGc - beforeGc);
    }

    private sealed class TextAreaScrollHostComponent : RaviaComponent
    {
        public int SubmitCount { get; private set; }
        public int ChangeCount { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(260f) },
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: selfId.Value,
                stableKey: 1u);

            _ = b.TextArea(
                Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Padding = Edges.All(8f),
                    BorderWidth = 1f,
                    FontSize = 14f,
                    LineHeight = 20f,
                },
                placeholderUtf8: "Write notes..."u8,
                rows: 3,
                componentId: selfId.Value,
                stableKey: 2u,
                eventSlotId: 1);

            _ = b.Box(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(400f) }, selfId.Value, 3u);
            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1)
            {
                if (e.Kind == UiEventKind.Submit) SubmitCount++;
                if (e.Kind == UiEventKind.Change) ChangeCount++;
            }
        }
    }
}
