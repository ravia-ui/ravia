using System.Text;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Ime;

public sealed class ImeCompositionTests
{
    [Fact]
    public void Utf8_Utf16_Conversion_HandlesAsciiCjkAndEmojiSurrogatePairsZeroGc()
    {
        // "Aé你🚀Z" -> UTF-8 bytes: A(1) + é(2) + 你(3) + 🚀(4) + Z(1) = 11 bytes
        //            UTF-16 units: A(1) + é(1) + 你(1) + 🚀(2) + Z(1) = 6 code units
        ReadOnlySpan<byte> utf8 = "A\u00E9\u4F60\U0001F680Z"u8;
        Assert.Equal(11, utf8.Length);

        Assert.Equal(0, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 0));
        Assert.Equal(1, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 1));  // after 'A'
        Assert.Equal(2, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 3));  // after 'é'
        Assert.Equal(3, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 6));  // after '你'
        Assert.Equal(5, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 10)); // after '🚀' (2 UTF-16 units!)
        Assert.Equal(6, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 11)); // after 'Z'

        Assert.Equal(0, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 0));
        Assert.Equal(1, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 1));
        Assert.Equal(3, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 2));
        Assert.Equal(6, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 3));
        // Mid-surrogate index 4 snaps cleanly to start of 🚀 (byte 6).
        Assert.Equal(6, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 4));
        Assert.Equal(10, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 5));
        Assert.Equal(11, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 6));
    }

    [Fact]
    public void ImeComposition_DeadKeys_PressAndHoldAccents_Cjk_EscapeCancel_And_BlurCommit()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        var root = new ImeTestComponent();
        var scene = new ComponentScene<ImeTestComponent>(root);
        scene.AttachPlatformServices(ctx, new InMemoryClipboard());

        int discardCalls = 0;
        scene.SetDiscardImeHandler(() => discardCalls++);

        RenderAndLayout(arena, ctx, scene);

        // Focus the normal TextInput by clicking inside (20, 20).
        SceneInvalidation inv = default;
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 20f, PointerButton.Primary), arena, ref inv));
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Up, 20f, 20f, PointerButton.Primary), arena, ref inv));
        RenderAndLayout(arena, ctx, scene);

        ImeFocusState state = scene.GetImeFocusState();
        Assert.True(state.IsFocused);
        Assert.False(state.IsPassword);
        Assert.False(state.HasMarkedText);

        // 1. Dead key: Option+E sets marked "´" -> OnInput MUST NOT fire yet!
        Assert.True(scene.OnImeSetMarkedText("\u00B4"u8, 0, 1, -1, 0, ref inv));
        Assert.True(scene.GetImeFocusState().HasMarkedText);
        Assert.Equal(0, root.InputCount);

        // Unrelated re-render with unchanged controlled Value MUST preserve uncommitted marked text!
        RenderAndLayout(arena, ctx, scene);
        Assert.True(scene.GetImeFocusState().HasMarkedText);
        Assert.Equal("\u00B4", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));

        // Commit dead key -> "é", clears marked text, fires OnInput once!
        Assert.True(scene.OnImeCommitText("\u00E9"u8, -1, 0, ref inv));
        Assert.False(scene.GetImeFocusState().HasMarkedText);
        Assert.Equal("\u00E9", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));
        Assert.Equal(1, root.InputCount);

        // 2. macOS press-and-hold accent: insert 'e', then commit 'ê' with replacementRange {1, 1} -> "éê" (NEVER "éeê"!).
        Assert.True(scene.OnImeCommitText("e"u8, -1, 0, ref inv));
        Assert.Equal("\u00E9e", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));
        Assert.True(scene.OnImeCommitText("\u00EA"u8, replaceLocationUtf16: 1, replaceLengthUtf16: 1, ref inv));
        Assert.Equal("\u00E9\u00EA", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));

        // 3. CJK preedit + sub-clause underline + queries + empty setMarkedText cancel.
        Assert.True(scene.OnImeSetMarkedText("nihao"u8, selectedLocationUtf16: 2, selectedLengthUtf16: 3, -1, 0, ref inv));
        Assert.True(scene.TryGetImeMarkedRangeUtf16(out int markLoc, out int markLen));
        Assert.Equal((2, 5), (markLoc, markLen));
        Assert.True(scene.TryGetImeSelectionUtf16(out int selLoc, out int selLen));
        Assert.Equal((4, 3), (selLoc, selLen));

        Span<byte> subBuf = stackalloc byte[64];
        Assert.True(scene.TryCopyImeSubstringUtf8(2, 5, subBuf, out int written, out int actLoc, out int actLen));
        Assert.Equal("nihao", Encoding.UTF8.GetString(subBuf[..written]));
        Assert.Equal((2, 5), (actLoc, actLen));

        // Caret rect is non-empty and inside the input bounds.
        Assert.True(scene.TryGetImeCaretRect(out float rx, out float ry, out float rw, out float rh));
        Assert.True(rx >= 8f && ry >= 0f && rw >= 1.5f && rh > 0f);

        // Steady-state render with IME preedit + sub-clause underline allocates 0 B GC!
        RenderAndLayout(arena, ctx, scene);
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            RenderAndLayout(arena, ctx, scene);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);

        // Escape cancels active IME composition (does NOT bubble) and invokes discard handler!
        int discardsBeforeEsc = discardCalls;
        Assert.True(scene.OnKeyDown(KeyCode.Escape, KeyModifiers.None, ref inv, arena));
        Assert.False(scene.GetImeFocusState().HasMarkedText);
        Assert.Equal("\u00E9\u00EA", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));
        Assert.True(discardCalls > discardsBeforeEsc);

        // Empty setMarkedText("") cancels marked text cleanly.
        Assert.True(scene.OnImeSetMarkedText("abc"u8, 0, 3, -1, 0, ref inv));
        Assert.True(scene.GetImeFocusState().HasMarkedText);
        Assert.True(scene.OnImeSetMarkedText(ReadOnlySpan<byte>.Empty, 0, 0, -1, 0, ref inv));
        Assert.False(scene.GetImeFocusState().HasMarkedText);
        Assert.Equal("\u00E9\u00EA", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));

        // Blur commits active marked text via UnmarkText() and invokes discard handler.
        int inputsBeforeBlur = root.InputCount;
        Assert.True(scene.OnImeSetMarkedText("\u4F60\u597D"u8, 0, 2, -1, 0, ref inv));
        Assert.True(scene.GetImeFocusState().HasMarkedText);
        scene.OnWindowResignKey(ref inv);
        Assert.Equal("\u00E9\u00EA\u4F60\u597D", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));
        Assert.Equal(inputsBeforeBlur + 1, root.InputCount);

        // Focus password field -> GetImeFocusState().IsPassword == true & SetMarkedText rejected!
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 80f, PointerButton.Primary), arena, ref inv));
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Up, 20f, 80f, PointerButton.Primary), arena, ref inv));
        Assert.True(scene.GetImeFocusState().IsPassword);
        Assert.False(scene.OnImeSetMarkedText("abc"u8, 0, 3, -1, 0, ref inv));
        Assert.False(scene.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(scene.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(scene.TryCopyImeSubstringUtf8(0, 1, stackalloc byte[8], out _, out _, out _));
    }

    [Fact]
    public void FrameLoopController_ImeForwarding_ProgrammaticReset_And_ShortcutsWorkCleanly()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 200);
        var root = new ImeTestComponent();
        var scene = new ComponentScene<ImeTestComponent>(root);
        scene.AttachPlatformServices(ctx, new InMemoryClipboard());
        var controller = new FrameLoopController(
            scene,
            arena,
            new SimpleHeadlessRenderer(ctx, headless),
            ViewportMetrics.FromLogical(400f, 200f, 1f));

        int discardCount = 0;
        controller.SetDiscardImeHandler(() => discardCount++);
        _ = controller.StepIfDirty();

        // Unfocused IME queries return false/default cleanly.
        Assert.False(controller.GetImeFocusState().IsFocused);
        Assert.False(controller.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(controller.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(controller.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(controller.HandleImeCommitText("x"u8, -1, 0));
        Assert.False(controller.HandleImeUnmarkText());

        // Click to focus normal text input.
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 20f, PointerButton.Primary)));
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20f, 20f, PointerButton.Primary)));
        _ = controller.StepIfDirty();

        // SetMarkedText with explicit replacement range + query caret rect, selection, marked range, substring.
        Assert.True(controller.HandleImeCommitText("Hi \U0001F600"u8, -1, 0));
        Assert.True(controller.HandleImeSetMarkedText("nihao"u8, 0, 2, replaceLocationUtf16: 3, replaceLengthUtf16: 2));
        Assert.True(controller.GetImeFocusState().HasMarkedText);
        Assert.True(controller.TryGetImeCaretRect(out _, out _, out float w, out float h));
        Assert.True(w > 0f && h > 0f);
        Assert.True(controller.TryGetImeSelectionUtf16(out int selLoc, out int selLen));
        Assert.Equal((3, 2), (selLoc, selLen));
        Assert.True(controller.TryGetImeMarkedRangeUtf16(out int mkLoc, out int mkLen));
        Assert.Equal((3, 5), (mkLoc, mkLen));

        Span<byte> sub = stackalloc byte[32];
        Assert.True(controller.TryCopyImeSubstringUtf8(0, 8, sub, out int written, out int actLoc, out int actLen));
        Assert.Equal("Hi nihao", Encoding.UTF8.GetString(sub[..written]));
        Assert.Equal((0, 8), (actLoc, actLen));
        Assert.False(controller.TryCopyImeSubstringUtf8(99, 2, sub, out _, out _, out _));
        Assert.False(controller.TryCopyImeSubstringUtf8(0, 8, Span<byte>.Empty, out _, out _, out _));
        Span<byte> twoBytes = stackalloc byte[2];
        Assert.True(controller.TryCopyImeSubstringUtf8(0, 8, twoBytes, out int twoWritten, out _, out int twoLen));
        Assert.Equal("Hi", Encoding.UTF8.GetString(twoBytes[..twoWritten]));
        Assert.Equal(2, twoLen);

        // Unmark commits in place.
        Assert.True(controller.HandleImeUnmarkText());
        Assert.False(controller.GetImeFocusState().HasMarkedText);

        // Empty SetMarkedText cancels an active preedit cleanly.
        Assert.True(controller.HandleImeSetMarkedText("temp"u8, 4, 0, -1, 0));
        Assert.True(controller.GetImeFocusState().HasMarkedText);
        Assert.True(controller.HandleImeSetMarkedText(ReadOnlySpan<byte>.Empty, 0, 0, -1, 0));
        Assert.False(controller.GetImeFocusState().HasMarkedText);

        // Cmd+A commits active marked text before selecting all, and programmatic Value overwrite fires discard handler.
        Assert.True(controller.HandleImeSetMarkedText("abc"u8, 3, 0, -1, 0));
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        Assert.True(discardCount >= 1);

        Assert.True(controller.HandleImeSetMarkedText("wip"u8, 3, 0, -1, 0));
        int discardsBeforeOverwrite = discardCount;
        root.ForceValue("programmatic");
        _ = controller.StepIfDirty();
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        Assert.Equal(discardsBeforeOverwrite + 1, discardCount);

        // Minimal IRaviaScene default interface IME methods all return safe no-op defaults.
        IRaviaScene minimalScene = new MinimalNoImeScene();
        SceneInvalidation minInv = default;
        Assert.False(minimalScene.GetImeFocusState().IsFocused);
        Assert.False(minimalScene.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(minimalScene.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(minimalScene.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(minimalScene.TryCopyImeSubstringUtf8(0, 1, stackalloc byte[8], out _, out _, out _));
        Assert.False(minimalScene.OnImeSetMarkedText("a"u8, 0, 1, -1, 0, ref minInv));
        Assert.False(minimalScene.OnImeCommitText("a"u8, -1, 0, ref minInv));
        Assert.False(minimalScene.OnImeUnmarkText(ref minInv));
        minimalScene.SetDiscardImeHandler(null);

        // Direct TextInputBuffer IME edge cases: invalid UTF-8, newline-only preedit, empty explicit replace, inactive unmark/cancel.
        var buf = new TextInputBuffer();
        Assert.False(buf.UnmarkText());
        Assert.False(buf.CancelMarkedText());
        Assert.False(buf.SetMarkedTextUtf8([0xFF, 0xFE], 0, 0));
        Assert.False(buf.CommitMarkedTextUtf8([0xFF, 0xFE]));
        Assert.True(buf.CommitMarkedTextUtf8("abcdef"u8));
        Assert.True(buf.SetMarkedTextUtf8("XY"u8, 0, 2));
        Assert.Equal("XY", Encoding.UTF8.GetString(buf.MarkedUtf8Span));
        Assert.Equal(2, buf.MarkedLengthByte);
        Assert.True(buf.SetMarkedTextUtf8("\r\n"u8, 0, 0));
        Assert.False(buf.HasMarkedText);
        Assert.True(buf.SetMarkedTextUtf8(ReadOnlySpan<byte>.Empty, 0, 0, replaceStartByte: 1, replaceLengthByte: 2));
        Assert.Equal("adef", Encoding.UTF8.GetString(buf.Utf8Span));

        // Surrogate-pair mid-code-unit clamping and mid-UTF8-scalar clamping stay on valid scalar boundaries.
        ReadOnlySpan<byte> emojiBytes = "A\U0001F680B"u8;
        Assert.Equal(1, TextInputBuffer.Utf16IndexToUtf8Byte(emojiBytes, 2)); // snaps mid-surrogate to start of 🚀
        Assert.Equal(1, TextInputBuffer.Utf8ByteToUtf16Index(emojiBytes, 3)); // snaps mid-4-byte-UTF8 to start of 🚀

        // Cmd+V and Cmd+X commit active IME preedit cleanly before clipboard mutation.
        scene.Host.Clipboard!.WriteUtf8("paste"u8);
        Assert.True(controller.HandleImeSetMarkedText("pre"u8, 3, 0, -1, 0));
        Assert.True(controller.HandleKeyDown(KeyCode.V, KeyModifiers.Meta));
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.True(controller.HandleImeSetMarkedText("cut"u8, 3, 0, -1, 0));
        Assert.True(controller.HandleKeyDown(KeyCode.X, KeyModifiers.Meta));
        Assert.False(controller.GetImeFocusState().HasMarkedText);

        // Regression: empty-string controlled echo-back must NOT wipe active IME composition.
        root.ForceValue(string.Empty);
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleImeSetMarkedText("ni"u8, 2, 0, -1, 0));
        root.ForceValue(string.Empty);
        _ = controller.StepIfDirty();
        Assert.True(controller.GetImeFocusState().HasMarkedText);

        // Regression: NSRange (location: 1, length: int.MaxValue) saturates cleanly without signed int overflow,
        // and TryCopyImeSubstringUtf8 truncates cleanly to scalar boundary when destination is smaller.
        Assert.True(controller.HandleImeCommitText("AB\U0001F680Z"u8, -1, 0));
        Span<byte> smallDest = stackalloc byte[4];
        Assert.True(controller.TryCopyImeSubstringUtf8(1, int.MaxValue, smallDest, out int truncBytes, out int tLoc, out int tLen));
        Assert.Equal("B", Encoding.UTF8.GetString(smallDest[..truncBytes])); // 1 B + 4 B rocket > 4 B -> safely stops before rocket!
        Assert.Equal((1, 1), (tLoc, tLen));
        Assert.True(controller.HandleImeCommitText("!"u8, replaceLocationUtf16: 1, replaceLengthUtf16: int.MaxValue));
        Assert.Equal("A!", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10u));

        // Regression: SetTextUtf8 clears marked state + fires discard handler; no-op empty SetMarkedText returns false.
        Assert.False(controller.HandleImeSetMarkedText(ReadOnlySpan<byte>.Empty, 0, 0, -1, 0));
        Assert.True(controller.HandleImeSetMarkedText("wip"u8, 3, 0, -1, 0));
        int discardsBeforeSet = discardCount;
        Assert.True(scene.Host.TextInputStates.SetTextUtf8(scene.RootId, 10u, "reset"u8, scene.Host));
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        Assert.Equal(discardsBeforeSet + 1, discardCount);

        // Regression: unmounting/pruning/clearing a composing TextInput fires discard handler.
        Assert.True(controller.HandleImeSetMarkedText("unmount"u8, 7, 0, -1, 0));
        int discardsBeforeClearText = discardCount;
        Assert.True(scene.Host.TextInputStates.ClearText(scene.RootId, 10u, scene.Host));
        Assert.Equal(discardsBeforeClearText + 1, discardCount);

        Assert.True(controller.HandleImeSetMarkedText("prune"u8, 5, 0, -1, 0));
        int discardsBeforePrune = discardCount;
        scene.Host.TextInputStates.PruneUnvisited(scene.Host.CurrentFrame + 10u);
        Assert.Equal(discardsBeforePrune + 1, discardCount);

        _ = controller.StepIfDirty();
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 20f, PointerButton.Primary)));
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20f, 20f, PointerButton.Primary)));
        Assert.True(controller.HandleImeSetMarkedText("release"u8, 7, 0, -1, 0));
        int discardsBeforeRelease = discardCount;
        scene.Host.TextInputStates.ReleaseForComponent(scene.RootId);
        Assert.Equal(discardsBeforeRelease + 1, discardCount);

        _ = controller.StepIfDirty();
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 20f, PointerButton.Primary)));
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20f, 20f, PointerButton.Primary)));
        Assert.True(controller.HandleImeSetMarkedText("clear"u8, 5, 0, -1, 0));
        int discardsBeforeClear = discardCount;
        scene.Host.TextInputStates.Clear();
        Assert.Equal(discardsBeforeClear + 1, discardCount);
    }

    private sealed class MinimalNoImeScene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Dark;
        public void Render(ref FrameBuilder builder, ViewportMetrics metrics) { }
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
    }

    private sealed class SimpleHeadlessRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _ctx;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;

        public SimpleHeadlessRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless)
        {
            _ctx = ctx;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => _headless.RenderFrame(_ctx, arena);
        public bool ComputeLayoutOnly(FrameArena arena) { _ctx.ComputeLayout(arena); return true; }
        public RaviaRenderStats RedrawCached() => _headless.SetThemeAndRedraw(in _palette);
    }

    private static void RenderAndLayout(FrameArena arena, RaviaGpuContext ctx, ComponentScene<ImeTestComponent> scene)
    {
        ViewportMetrics vm = ViewportMetrics.FromLogical(400f, 200f, 1f);
        FrameBuilder b = arena.BeginFrame(vm.LogicalWidth, vm.LogicalHeight, vm.DpiScale);
        scene.Render(ref b, vm);
        ctx.ComputeLayout(arena);
        scene.OnAfterRender(arena);
    }

    private sealed class ImeTestComponent : RaviaComponent
    {
        private string _value = string.Empty;

        public int InputCount { get; private set; }

        public void ForceValue(string value)
        {
            _value = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(200f),
                Padding = Edges.All(8f),
                GapRow = 12f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(300f),
                Height = Dimension.Px(40f),
                Padding = new Edges(6f, 8f, 6f, 8f),
                BorderWidth = 1f,
            };
            _ = b.TextInput(
                in inputStyle,
                value: _value,
                hasControlledValue: true,
                placeholderUtf8: "Type..."u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);

            _ = b.TextInput(
                in inputStyle,
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Password"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20u,
                eventSlotId: 2);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input)
            {
                InputCount++;
                _value = GetInputText(in e);
            }
        }
    }
}
