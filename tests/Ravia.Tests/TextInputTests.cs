using System.Text;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed class TextInputTests
{
    [Fact]
    public void TextInputBuffer_Utf8ScalarEditing_WordNav_Sanitize_SyncExternal_AndPasswordMask()
    {
        var buf = new TextInputBuffer();

        // Insert multi-byte UTF-8 with CR/LF sanitized out; invalid UTF-8 rejected.
        Assert.False(buf.InsertUtf8([0xFF, 0xFE]));
        Assert.False(buf.InsertUtf8("\r\n"u8));
        Assert.True(buf.InsertUtf8("café\r\n 🚀"u8));
        Assert.Equal("café 🚀", buf.GetString());
        Assert.True(buf.IsDirtySinceFocus);

        // Password mask: 6 scalars ('c','a','f','é',' ','🚀') -> 6 × '·' (2 bytes each = 12 bytes).
        Assert.Equal(6, buf.CountScalarsUpTo(buf.LengthBytes));
        Assert.Equal(12, buf.GetPasswordMaskByteLength());
        Span<byte> mask = stackalloc byte[16];
        int maskBytes = buf.WritePasswordMaskUtf8(mask);
        Assert.Equal("······", Encoding.UTF8.GetString(mask[..maskBytes]));
        Assert.Equal(0, buf.ScalarIndexToByteOffset(0));
        Assert.Equal(Encoding.UTF8.GetByteCount("café "), buf.ScalarIndexToByteOffset(5));

        // Scalar navigation left across 4-byte emoji, space, and 2-byte 'é'.
        Assert.True(buf.MoveLeft(extendSelection: false));
        Assert.Equal(Encoding.UTF8.GetByteCount("café "), buf.CaretByteIndex);
        Assert.True(buf.MoveLeft(extendSelection: true, word: true));
        Assert.Equal("café ", Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        // Delete selection and insert replacement.
        Assert.True(buf.InsertUtf8("Hi "u8));
        Assert.Equal("Hi 🚀", buf.GetString());

        // Word-forward, DeleteBackward, DeleteForward, Home, End, SelectAll.
        Assert.True(buf.MoveHome(extendSelection: false));
        Assert.True(buf.MoveRight(extendSelection: false, word: true));
        Assert.Equal(3, buf.CaretByteIndex);
        Assert.True(buf.DeleteForward()); // removes 🚀
        Assert.Equal("Hi ", buf.GetString());
        Assert.True(buf.DeleteBackward(word: true)); // removes "Hi "
        Assert.Equal(string.Empty, buf.GetString());
        Assert.False(buf.DeleteBackward());
        Assert.False(buf.DeleteForward());

        // Controlled SyncExternalValue echo-back vs override + SetUtf8 + Clear.
        buf.SyncExternalValue("one\ntwo");
        Assert.Equal("onetwo", buf.GetString());
        buf.SyncExternalValue("onetwo"); // identical value -> no-op
        Assert.Equal("onetwo", buf.GetString());
        buf.SetUtf8("alpha beta"u8);
        Assert.True(buf.SelectAll());
        Assert.Equal("alpha beta", Encoding.UTF8.GetString(buf.SelectedUtf8Span));
        Assert.True(buf.DeleteSelection());
        Assert.Equal(string.Empty, buf.GetString());
        buf.Clear();
        Assert.Equal(0, buf.LengthBytes);
    }

    [Fact]
    public void NativeCaretFfi_DpiScale1xAnd2x_TextNoWrap_PasswordMask_AndHorizontalPan()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 180);

        // Verify DPI 1x & 2x caret parity and hit-test round-trip on multi-byte UTF-8.
        ReadOnlySpan<byte> sample = "Hello café 🚀"u8;
        float prev1x = -1f;
        float prev2x = -1f;
        int pos = 0;
        while (pos <= sample.Length)
        {
            float x1 = gpu.MeasureCaretX(sample, pos, 14f, 20f, 400, 1.0f);
            float x2 = gpu.MeasureCaretX(sample, pos, 14f, 20f, 400, 2.0f);
            Assert.True(x1 >= prev1x);
            Assert.True(x2 >= prev2x);
            // Logical X at 1x and 2x DPI should stay within sub-pixel glyph hinting tolerance.
            Assert.InRange(MathF.Abs(x1 - x2), 0f, 3.0f);

            int hit1 = gpu.HitTestX(sample, x1, 14f, 20f, 400, 1.0f);
            Assert.True(hit1 >= 0 && hit1 <= sample.Length);
            if (hit1 > 0 && hit1 < sample.Length)
            {
                Assert.NotEqual(0x80, sample[hit1] & 0xC0); // strict UTF-8 scalar boundary
            }

            prev1x = x1;
            prev2x = x2;
            if (pos == sample.Length)
            {
                break;
            }

            pos++;
            while (pos < sample.Length && (sample[pos] & 0xC0) == 0x80)
            {
                pos++;
            }
        }

        // Render narrow TextInput + PasswordInput and verify TextNoWrap + HorizontalScrollX panning + masked password.
        var clipboard = new InMemoryClipboard();
        var root = new TextInputHarnessComponent();
        var scene = new ComponentScene<TextInputHarnessComponent>(root);
        scene.AttachPlatformServices(gpu, clipboard);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 180f, 2f));

        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch inputMatch));
        LayoutBox inputBox = arena.ActiveLayoutBoxes[(int)inputMatch.NodeIndex];

        // Focus uncontrolled input and type a long string that overflows 110px width.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 10f, inputBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 10f, inputBox.Y + 12f, PointerButton.Primary));
        Assert.True(controller.HandleTextInput("A very long single line string that overflows horizontally"u8));
        FrameStepResult step = controller.StepIfDirty();
        Assert.Equal(1u, step.Stats.DrawCalls);

        // Verify TextNoWrap flag on inner text leaf and horizontal scroll > 0 on inner clipped box.
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch inputAfter));
        uint innerClipIdx = arena.ActiveNodes[(int)inputAfter.NodeIndex].FirstChildIndex;
        Assert.True(arena.ActiveNodes[(int)innerClipIdx].ScrollOffsetX > 0f);
        uint textLeafIdx = FindFirstTextChild(arena.ActiveNodes, innerClipIdx);
        Assert.True((arena.ActiveNodes[(int)textLeafIdx].Style.Flags & StyleFlags.TextNoWrap) != 0);

        // MoveHome pans HorizontalScrollX back to 0.
        Assert.True(controller.HandleKeyDown(KeyCode.Home));
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch inputHome));
        uint innerHomeIdx = arena.ActiveNodes[(int)inputHome.NodeIndex].FirstChildIndex;
        Assert.Equal(0f, arena.ActiveNodes[(int)innerHomeIdx].ScrollOffsetX, precision: 2);

        // Password input renders '·' mask and suppresses Cmd+C clipboard copy.
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 30u, out HitTestMatch pwMatch));
        LayoutBox pwBox = arena.ActiveLayoutBoxes[(int)pwMatch.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, pwBox.X + 10f, pwBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, pwBox.X + 10f, pwBox.Y + 12f, PointerButton.Primary));
        Assert.True(controller.HandleTextInput("s3cr€t"u8));
        _ = controller.StepIfDirty();

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 30u, out HitTestMatch pwAfter));
        uint pwTextIdx = FindFirstTextChild(arena.ActiveNodes, arena.ActiveNodes[(int)pwAfter.NodeIndex].FirstChildIndex);
        Assert.Equal("······", Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in arena.ActiveNodes[(int)pwTextIdx])));
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal(string.Empty, clipboard.Text); // Password MUST NOT leak to clipboard!
    }

    [Fact]
    public void InteractiveTextInput_Clipboard_DragSelection_BlurChangeGuard_ReadOnly_AndKeyRouting()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 260);

        var clipboard = new InMemoryClipboard();
        var root = new TextInputHarnessComponent();
        var scene = new ComponentScene<TextInputHarnessComponent>(root);
        scene.AttachPlatformServices(gpu, clipboard);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 260f, 1f));

        _ = controller.StepIfDirty();

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch inputMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 40u, out HitTestMatch roMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 50u, out HitTestMatch btnMatch));
        LayoutBox inputBox = arena.ActiveLayoutBoxes[(int)inputMatch.NodeIndex];
        LayoutBox roBox = arena.ActiveLayoutBoxes[(int)roMatch.NodeIndex];
        LayoutBox btnBox = arena.ActiveLayoutBoxes[(int)btnMatch.NodeIndex];

        // Focus uncontrolled TextInput, blur WITHOUT editing -> Change MUST NOT fire!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        controller.HandleWindowResignKey();
        Assert.Equal(0, root.ChangeCount);

        // Re-focus uncontrolled TextInput.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        // Printable keys (T, A, C, V, X, Z, Space) without Meta/Control MUST return false from HandleKeyDown
        // (no theme swap on T, no button click on Space!) so macOS text routing reaches HandleTextInput.
        int cachedRedrawsBefore = controller.CachedRedrawCount;
        Assert.False(controller.HandleKeyDown(KeyCode.T));
        Assert.False(controller.HandleKeyDown(KeyCode.A));
        Assert.False(controller.HandleKeyDown(KeyCode.C));
        Assert.False(controller.HandleKeyDown(KeyCode.V));
        Assert.False(controller.HandleKeyDown(KeyCode.X));
        Assert.False(controller.HandleKeyDown(KeyCode.Z));
        Assert.False(controller.HandleKeyDown(KeyCode.Space));
        Assert.Equal(cachedRedrawsBefore, controller.CachedRedrawCount);
        Assert.Equal(0, root.ButtonClicks);

        // Type UTF-8 text via HandleTextInput and verify zero-GC TryGetInputUtf8 & Input event.
        Assert.True(controller.HandleTextInput("tax viz "u8));
        Assert.Equal(1, root.InputCount);
        Assert.Equal("tax viz ", root.ReadUncontrolledText());
        _ = controller.StepIfDirty();

        // Cmd+A, Cmd+C, Cmd+X, Cmd+V clipboard round-trip.
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("tax viz ", clipboard.Text);
        Assert.True(controller.HandleKeyDown(KeyCode.X, KeyModifiers.Meta));
        Assert.Equal(string.Empty, root.ReadUncontrolledText());
        clipboard.SetText("hello\nworld");
        Assert.True(controller.HandleKeyDown(KeyCode.V, KeyModifiers.Meta));
        Assert.Equal("helloworld", root.ReadUncontrolledText());
        _ = controller.StepIfDirty();

        // Outside-bounds drag-selection: press near middle, drag past right edge, copy selected tail, then drag past left edge and copy selected head.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 35f, inputBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, inputBox.X + inputBox.Width + 40f, inputBox.Y + 12f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + inputBox.Width + 40f, inputBox.Y + 12f, PointerButton.Primary));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.EndsWith("world", clipboard.Text, StringComparison.Ordinal);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 35f, inputBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, inputBox.X - 30f, inputBox.Y + 12f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X - 30f, inputBox.Y + 12f, PointerButton.Primary));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.StartsWith("he", clipboard.Text, StringComparison.Ordinal);

        // Enter dispatches Change (dirty) + Submit; subsequent Enter without edit dispatches Submit only.
        Assert.True(controller.HandleKeyDown(KeyCode.Enter));
        Assert.Equal(1, root.ChangeCount);
        Assert.Equal(1, root.SubmitCount);
        Assert.True(controller.HandleKeyDown(KeyCode.Enter));
        Assert.Equal(1, root.ChangeCount);
        Assert.Equal(2, root.SubmitCount);

        // Edit again then blur by clicking button -> fires Change exactly once and clicks button.
        Assert.True(controller.HandleTextInput("!"u8));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, btnBox.X + 10f, btnBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, btnBox.X + 10f, btnBox.Y + 10f, PointerButton.Primary));
        Assert.Equal(2, root.ChangeCount);
        Assert.Equal(1, root.ButtonClicks);

        // Programmatic SetInputUtf8 & ClearInput on RaviaComponent.
        root.SetUncontrolled("reset-ok"u8);
        Assert.Equal("reset-ok", root.ReadUncontrolledText());
        root.ClearUncontrolled();
        Assert.Equal(string.Empty, root.ReadUncontrolledText());

        // ReadOnly input rejects edits/paste/backspace/cut but permits SelectAll + Copy.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, roBox.X + 10f, roBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, roBox.X + 10f, roBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.False(controller.HandleTextInput("nope"u8));
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("read-only", clipboard.Text);
        Assert.True(controller.HandleKeyDown(KeyCode.Backspace));
        Assert.True(controller.HandleKeyDown(KeyCode.V, KeyModifiers.Meta));
        Assert.Equal("read-only", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 40u));
    }

    [Fact]
    public void Round1Regressions_ControlledRejection_NullValue_KeyDownUpDownEscape_AndCompiledRazorUserKey()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(480, 320);

        // 1. Controlled rejection + null controlled value + horizontal scroll reset on programmatic shrink.
        var buf = new TextInputBuffer();
        buf.SyncExternalValue(null);
        Assert.Equal(string.Empty, buf.GetString());
        buf.SyncExternalValue(null); // idempotent no-op
        buf.SyncExternalValue("1234");
        Assert.True(buf.MoveEnd(extendSelection: false));
        Assert.True(buf.InsertUtf8("5"u8)); // simulates user typing '5' before controlled OnInput rejects it
        Assert.Equal("12345", buf.GetString());
        buf.SyncExternalValue("1234"); // controlled Value unchanged -> MUST revert rejected edit!
        Assert.Equal("1234", buf.GetString());
        buf.HorizontalScrollX = 75f;
        buf.SetUtf8("hi"u8);
        Assert.Equal(0f, buf.HorizontalScrollX);

        // 2. Compiled TestM2aControls.razor (<TextInput @key="_searchKey">) userKey lookup & Up/Down/Escape KeyDown.
        var compiled = new Ravia.Tests.Components.TestM2aControls();
        var scene = new ComponentScene<Ravia.Tests.Components.TestM2aControls>(compiled);
        scene.AttachPlatformServices(gpu, new InMemoryClipboard());
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 1f));

        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            scene.RootId.Value,
            RaviaKeys.Combine(3u, 101u),
            out HitTestMatch searchMatch));
        LayoutBox searchBox = arena.ActiveLayoutBoxes[(int)searchMatch.NodeIndex];

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, searchBox.X + 8f, searchBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, searchBox.X + 8f, searchBox.Y + 8f, PointerButton.Primary));
        Assert.True(controller.HandleTextInput("gpu"u8));
        Assert.Equal("gpu", compiled.CurrentSearchText); // userKey resolves <TextInput @key="_searchKey">!

        // Up/Down/Escape on focused TextInput with eventSlotId != 0 are consumed and dispatched.
        Assert.True(controller.HandleKeyDown(KeyCode.Down));
        Assert.True(controller.HandleKeyDown(KeyCode.Up));
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));

        // Regression (neon-r2 & carbon-r2): Contains/TryGetSlot match StableKey ONLY (never hijacking a sibling
        // element whose StableKey equals a TextInput's UserKey), while GetTextString resolves UserKey cleanly,
        // and ToUserKey(0u) stays 0u without colliding with @key="1".
        Assert.Equal(0u, RaviaKeys.ToUserKey(0u));
        Assert.Equal(0u, RaviaKeys.ToUserKey(0));
        Assert.False(scene.Host.TextInputStates.Contains(scene.RootId.Value, 101u));
        Assert.True(scene.Host.TextInputStates.Contains(scene.RootId.Value, RaviaKeys.Combine(3u, 101u)));
        Assert.Equal("gpu", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 101u));

        // Double-click selects word; triple-click selects entire text (even with minor drag jitter before mouse-up).
        var clip = new InMemoryClipboard();
        scene.AttachPlatformServices(gpu, clip);
        Assert.True(controller.HandleTextInput(" fast scroll"u8)); // "gpu fast scroll"
        _ = controller.StepIfDirty();

        // Double-click near the first word ("gpu")
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, searchBox.X + 12f, searchBox.Y + 8f, PointerButton.Primary, clickCount: 2));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, searchBox.X + 13f, searchBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, searchBox.X + 13f, searchBox.Y + 8f, PointerButton.Primary));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("gpu", clip.Text);

        // Triple-click selects entire line ("gpu fast scroll")
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, searchBox.X + 12f, searchBox.Y + 8f, PointerButton.Primary, clickCount: 3));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, searchBox.X + 14f, searchBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, searchBox.X + 14f, searchBox.Y + 8f, PointerButton.Primary));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("gpu fast scroll", clip.Text);
    }

    private static uint FindFirstTextChild(ReadOnlySpan<ElementNode> nodes, uint parentIdx)
    {
        uint child = nodes[(int)parentIdx].FirstChildIndex;
        while (child != ElementNode.NoneIndex)
        {
            if (nodes[(int)child].Kind == ElementKind.Text)
            {
                return child;
            }

            child = nodes[(int)child].NextSiblingIndex;
        }

        return ElementNode.NoneIndex;
    }

    private sealed class HeadlessTestRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;

        public HeadlessTestRenderer(RaviaGpuContext gpu, RaviaHeadlessRenderer headless)
        {
            _gpu = gpu;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) => _gpu.TryComputeLayout(arena) == RaviaStatus.Ok;
        public RaviaRenderStats RenderFrame(FrameArena arena) => _headless.RenderFrame(_gpu, arena, in _palette);
        public RaviaRenderStats RedrawCached() => _headless.SetThemeAndRedraw(in _palette);
    }

    [Fact]
    public void TextInput_ModifiedClipboardShortcutsWithShiftOrAlt_PassThroughToMenuBar()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 260);
        var clipboard = new InMemoryClipboard();
        clipboard.SetText("clip");
        var root = new TextInputHarnessComponent();
        var scene = new ComponentScene<TextInputHarnessComponent>(root);
        scene.AttachPlatformServices(gpu, clipboard);
        var controller = new FrameLoopController(
            scene,
            arena,
            new HeadlessTestRenderer(gpu, headless),
            ViewportMetrics.FromLogical(360f, 260f, 1f));

        _ = controller.StepIfDirty();
        Assert.True(controller.PerformAccessibilityFocus(scene.RootId.Value, 10u));
        Assert.True(controller.HandleTextInput("hello"u8));

        // Cmd+Shift+C / Cmd+Shift+V / Cmd+Shift+X / Cmd+Shift+A / Cmd+Alt+C must NOT be swallowed by TextInput.
        Assert.False(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.False(controller.HandleKeyDown(KeyCode.V, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.False(controller.HandleKeyDown(KeyCode.X, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.False(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.False(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta | KeyModifiers.Alt));

        // Unmodified Cmd+A + Cmd+C still works.
        Assert.True(controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        Assert.True(controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta));
        Assert.Equal("hello", clipboard.Text);
    }

    private sealed class TextInputHarnessComponent : RaviaComponent
    {
        public int InputCount { get; private set; }
        public int ChangeCount { get; private set; }
        public int SubmitCount { get; private set; }
        public int ButtonClicks { get; private set; }

        public string ReadUncontrolledText() =>
            TryGetInputUtf8(10u, out ReadOnlySpan<byte> utf8) ? Encoding.UTF8.GetString(utf8) : string.Empty;

        public void SetUncontrolled(ReadOnlySpan<byte> utf8) => _ = SetInputUtf8(10u, utf8);
        public void ClearUncontrolled() => _ = ClearInput(10u);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(260f), Padding = Edges.All(10f), GapRow = 8f }, selfId.Value, 1u);

            // 10u: uncontrolled narrow single-line TextInput
            b.TextInput(
                Style.Default with
                {
                    Width = Dimension.Px(110f),
                    Height = Dimension.Px(32f),
                    Padding = new Edges(4f, 8f, 4f, 8f),
                    BorderWidth = 1f,
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                },
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Search..."u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);

            // 30u: password input
            b.TextInput(
                Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(32f), Padding = Edges.All(6f) },
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Password"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 30u,
                eventSlotId: 2);

            // 40u: controlled read-only input
            b.TextInput(
                Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(32f), Padding = Edges.All(6f) },
                value: "read-only",
                hasControlledValue: true,
                placeholderUtf8: ReadOnlySpan<byte>.Empty,
                isPassword: false,
                isReadOnly: true,
                componentId: selfId.Value,
                stableKey: 40u,
                eventSlotId: 3);

            // 50u: action button
            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(32f) },
                selfId.Value,
                50u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 4);
            b.Text(Style.Default, "Go"u8, selfId.Value, 51u);
            b.CloseButton();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1)
            {
                if (e.Kind == UiEventKind.Input) InputCount++;
                if (e.Kind == UiEventKind.Change) ChangeCount++;
                if (e.Kind == UiEventKind.Submit) SubmitCount++;
            }
            else if (slotId == 4 && e.Kind == UiEventKind.Click)
            {
                ButtonClicks++;
            }
        }
    }

    [Fact]
    public void TextInput_ShrinksBelowLongPlaceholderAndTypedText_TruncatingPlaceholderWithoutPushingSiblings()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();

        // 1. Long placeholder inside a narrow 260px composer row alongside a fixed-width Send button.
        FrameBuilder b = arena.BeginFrame(260f, 80f, dpiScale: 1f);
        b.OpenRow(Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(44f),
            GapColumn = 8f,
        });
        uint inputIdx = b.TextInput(
            Style.Default with
            {
                FlexGrow = 1f,
                FlexShrink = 1f,
                FlexBasis = Dimension.Px(0f),
                Height = Dimension.Px(44f),
                Padding = new Edges(0f, 12f, 0f, 12f),
                BorderWidth = 1f,
            },
            value: null,
            hasControlledValue: false,
            placeholderUtf8: "Message (pooled native UITextField / EditText on mobile with very long hint text)..."u8);
        uint sendBtnIdx = b.OpenButton(FrameBuilder.ButtonDefaultStyle with
        {
            FlexShrink = 0f,
            Width = Dimension.Px(72f),
            Height = Dimension.Px(44f),
        });
        b.Text(Style.Default, "Send"u8);
        b.CloseButton();
        b.CloseRow();

        Assert.Equal(RaviaStatus.Ok, gpu.TryComputeLayout(arena));

        LayoutBox inputBox = arena.ActiveLayoutBoxes[(int)inputIdx];
        LayoutBox sendBox = arena.ActiveLayoutBoxes[(int)sendBtnIdx];
        uint innerIdx = arena.ActiveNodes[(int)inputIdx].FirstChildIndex;
        uint placeholderIdx = arena.ActiveNodes[(int)innerIdx].FirstChildIndex;
        ElementNode placeholderNode = arena.ActiveNodes[(int)placeholderIdx];
        LayoutBox placeholderBox = arena.ActiveLayoutBoxes[(int)placeholderIdx];

        // Send button stays strictly inside the 260px viewport (`188..260`) and TextInput shrinks to `180px`.
        Assert.Equal(180f, inputBox.Width, precision: 1);
        Assert.Equal(188f, sendBox.X, precision: 1);
        Assert.Equal(260f, sendBox.X + sendBox.Width, precision: 1);

        // Placeholder text automatically enables single-line ellipsis and fits inside inner content width (`180 - 24 - 2 = 154px`).
        Assert.True((placeholderNode.Style.Flags & StyleFlags.TextNoWrap) != 0);
        Assert.True((placeholderNode.Style.Flags & StyleFlags.TextEllipsis) != 0);
        Assert.True(placeholderBox.Width <= 154.5f, $"Expected truncated placeholder width <= 154px, got {placeholderBox.Width}");

        // 2. Long typed text also respects shrinking without pushing the Send button outside 260px.
        FrameBuilder b2 = arena.BeginFrame(260f, 80f, dpiScale: 1f);
        b2.OpenRow(Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(44f),
            GapColumn = 8f,
        });
        uint typedInputIdx = b2.TextInput(
            Style.Default with
            {
                FlexGrow = 1f,
                FlexShrink = 1f,
                FlexBasis = Dimension.Px(0f),
                Height = Dimension.Px(44f),
                Padding = new Edges(0f, 12f, 0f, 12f),
                BorderWidth = 1f,
            },
            value: "This is a very long typed chat message that must pan inside TextInput without pushing Send off-screen",
            hasControlledValue: true);
        uint sendBtnIdx2 = b2.OpenButton(FrameBuilder.ButtonDefaultStyle with
        {
            FlexShrink = 0f,
            Width = Dimension.Px(72f),
            Height = Dimension.Px(44f),
        });
        b2.Text(Style.Default, "Send"u8);
        b2.CloseButton();
        b2.CloseRow();

        Assert.Equal(RaviaStatus.Ok, gpu.TryComputeLayout(arena));
        Assert.Equal(180f, arena.ActiveLayoutBoxes[(int)typedInputIdx].Width, precision: 1);
        Assert.Equal(260f, arena.ActiveLayoutBoxes[(int)sendBtnIdx2].X + arena.ActiveLayoutBoxes[(int)sendBtnIdx2].Width, precision: 1);
    }
}
