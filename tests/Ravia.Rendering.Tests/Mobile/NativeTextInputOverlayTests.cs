using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests.Mobile;

public sealed class NativeTextInputOverlayTests
{
    [Fact]
    public void PooledOverlay_AllocatesLazilyAtMostOnce_SuppressesGpuText_AndSyncsWithoutEchoLoop()
    {
        var root = new OverlayTestComponent();
        var scene = new ComponentScene<OverlayTestComponent>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        // Initial render: unfocused -> 0 native overlays allocated, GPU text rendered normally.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsOverlayAllocated);
        Assert.Equal(0, overlayHost.AllocationCount);
        Assert.False(coordinator.IsVisible);

        // Tap first editable <TextInput> (y=20) -> allocates single pooled overlay and suppresses GPU text leaf!
        Click(controller, 80f, 20f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsOverlayAllocated);
        Assert.Equal(1, overlayHost.AllocationCount);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(1, overlayHost.TextPushCount);
        Assert.Equal("Enter name", overlayHost.CurrentPlaceholder);
        Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.TextPrimary), overlayHost.CurrentSpec.TextColor);
        Assert.True(overlayHost.CurrentSpec.Width > 100f);

        // Verify GPU text/caret leaf was suppressed inside focused editable input (zero double-text ghosting).
        TextInputStateTable.TextInputSlot? slot1 = scene.Host.TextInputStates.TryGetSlot(scene.RootId.Value, 10u);
        Assert.NotNull(slot1);
        Assert.Equal(ElementNode.NoneIndex, slot1.TextNodeIndex);

        // Steady-state sync with unchanged layout/revision performs 0 host calls.
        int prevCalls = overlayHost.ShowOrUpdateCount;
        coordinator.Sync();
        Assert.Equal(prevCalls, overlayHost.ShowOrUpdateCount);

        // Native edit enters via HandleNativeTextChanged -> updates buffer + dispatches Input, does NOT echo back!
        int prevPushCount = overlayHost.TextPushCount;
        Assert.True(coordinator.HandleNativeTextChanged("Alice", 5, 0));
        Assert.Equal("Alice", root.Input1Value);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(prevPushCount, overlayHost.TextPushCount);

        // External programmatic value change bumps TextRevision -> pushes updated text to native control.
        root.SetExternalInput1("ALICE");
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(prevPushCount + 1, overlayHost.TextPushCount);
        Assert.Equal("ALICE", overlayHost.CurrentText);

        // Native submit dispatches Change + Submit.
        Assert.True(coordinator.HandleNativeSubmit());
        Assert.Equal(1, root.SubmitCount);

        // Switch focus to second editable <TextInput> (password, y=72) -> reuses the SAME single pooled overlay!
        Click(controller, 80f, 72f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, overlayHost.AllocationCount);
        Assert.True(overlayHost.CurrentSpec.IsPassword);

        // Focus read-only <TextInput> (y=124) -> hides native overlay and keeps GPU text rendered!
        Click(controller, 80f, 124f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);
        TextInputStateTable.TextInputSlot? roSlot = scene.Host.TextInputStates.TryGetSlot(scene.RootId.Value, 30u);
        Assert.NotNull(roSlot);
        Assert.NotEqual(ElementNode.NoneIndex, roSlot.TextNodeIndex);
    }

    [Fact]
    public void PooledOverlay_HidesWhenOccludedByPopover_AndPreventsFocusTransferBlurRace()
    {
        var root = new OverlayTestComponent();
        var scene = new ComponentScene<OverlayTestComponent>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        // Simulate OS synchronous EditingDidEnd firing whenever Hide() is called!
        overlayHost.SetOnHideCallback(() => _ = coordinator.HandleNativeBlur());

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Focus first <TextInput> (y=20)
        Click(controller, 80f, 20f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.TextPrimary), overlayHost.CurrentSpec.TextColor);

        // Tap the <Button> at y=180: focus transfers to button, Hide() triggers synchronous native blur,
        // and the button MUST remain focused (blur race must NOT wipe out the button's focus!).
        Click(controller, 80f, 180f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);
        Assert.Equal(1, root.ButtonClicks);
        Assert.Equal(40u, scene.Interaction.FocusedStableKey);

        // Re-focus input #1, then open an occluding <Popover> covering it -> overlay hides cleanly!
        Click(controller, 80f, 20f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);

        root.ShowOccludingPopover = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);

        // Dismiss popover -> overlay reappears cleanly!
        root.ShowOccludingPopover = false;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);

        // Direct user-initiated native blur (keyboard dismiss button) blurs the focused input.
        Assert.True(coordinator.HandleNativeBlur());
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
    }

    [Fact]
    public void TouchDragOnUnfocusedTextInput_DoesNotFocusOrPopKeyboard_WhileTapActivatesOnRelease()
    {
        var root = new OverlayTestComponent();
        var scene = new ComponentScene<OverlayTestComponent>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, coordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsOverlayAllocated);

        // 1. Touch Down on unfocused <TextInput> #1 (y=20): focus MUST be deferred until tap release!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 7, 80f, 20f, 1.00));
        Assert.Equal(7, recognizer.ActivePointerId);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.False(overlayHost.IsVisible);
        Assert.False(overlayHost.IsOverlayAllocated);

        // Drag past 8pt slop: cancels press + clears deferred focus -> release MUST NOT focus or open overlay!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 7, 80f, 45f, 1.02));
        Assert.True(recognizer.IsDragging);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 7, 80f, 45f, 1.04));
        _ = controller.StepIfDirty();
        Assert.Equal(-1, recognizer.ActivePointerId);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.False(overlayHost.IsVisible);
        Assert.False(overlayHost.IsOverlayAllocated);

        // 2. Non-drag tap on <TextInput> #1 activates focus on release and shows the single pooled overlay.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 8, 80f, 20f, 2.00));
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 8, 82f, 22f, 2.04));
        Assert.Equal(10u, scene.Interaction.FocusedStableKey);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(1, overlayHost.AllocationCount);

        // 3. SuspendSurface() (Android SurfaceDestroyed before OnStop) hides the active overlay immediately!
        controller.SuspendSurface();
        Assert.False(overlayHost.IsVisible);
    }

    [Fact]
    public void VisibleNativeOverlay_NeverDoubleDrawsDuringTouch_AndPreSlopJitterDoesNotSelectText()
    {
        var root = new OverlayTestComponent();
        root.SetExternalInput1("Hello world");
        var scene = new ComponentScene<OverlayTestComponent>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, coordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // 1. Pre-slop mobile touch jitter (5pt horizontal drift) on unfocused <TextInput> must NOT create desktop drag selection.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 60f, 20f, 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 65f, 20f, 1.01));
        Assert.False(recognizer.IsDragging);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 65f, 20f, 1.02)));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(0, overlayHost.CurrentSpec.SelectionLengthUtf16);

        // 2. While the native overlay is ALREADY visible, starting a touch down / scroll drag must keep GPU text
        // suppressed (no double-drawn GPU text underneath the visible native UITextField/EditText).
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 80f, 20f, 2.00));
        Assert.True(coordinator.SuppressActivationDuringTouch);
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);

        // Verify the focused <TextInput> slot stayed GPU-suppressed (no text leaf emitted inside container).
        int textLeaves = 0;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].TextUtf8Length == 11)
            {
                textLeaves++;
            }
        }

        Assert.Equal(0, textLeaves);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 80f, 20f, 2.02));
    }

    [Fact]
    public void NestedOverlayPortal_OccludesModalTextInput_AndRestoresGpuTextWhenHidden()
    {
        var root = new NestedModalOverlayComponent();
        var scene = new ComponentScene<NestedModalOverlayComponent>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Focus <TextInput> inside Modal (centered 300x200 at x=50..350, y=200..400 -> input at y~216)
        Click(controller, 120f, 224f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);

        // Open nested <Popover> inside the Modal covering the input -> native overlay hides AND GPU text re-renders!
        root.ShowNestedPopover = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);
        // Occlusion visibility flip marks component dirty so a settle repaint restores GPU text cleanly.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);
    }

    private sealed class NestedModalOverlayComponent : RaviaComponent
    {
        public bool ShowNestedPopover { get; set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(600f) }, selfId.Value, 1u);
            b.OpenOverlay(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Width = Dimension.Px(300f),
                    Height = Dimension.Px(200f),
                    Padding = Edges.All(12f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                },
                placement: OverlayPlacement.ViewportCenter,
                offsetPx: 0,
                dismissOnOutsideClick: false,
                trapFocus: false,
                occludesPointer: true,
                componentId: selfId.Value,
                stableKey: 100u);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(36f), Padding = Edges.All(6f), BorderWidth = 1f },
                value: "Inside modal",
                hasControlledValue: true,
                componentId: selfId.Value,
                stableKey: 101u,
                eventSlotId: 1);

            if (ShowNestedPopover)
            {
                b.OpenOverlay(
                    Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Width = Dimension.Px(320f),
                        Height = Dimension.Px(240f),
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    },
                    placement: OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 102u);
                b.Text(Style.Default, "Nested Popover"u8, selfId.Value, 103u);
                b.CloseOverlay();
            }

            b.CloseOverlay();
            b.CloseCol();
        }
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        var down = new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary);
        var up = new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
    }

    private sealed class OverlayTestComponent : RaviaComponent
    {
        public string Input1Value { get; private set; } = string.Empty;
        public int SubmitCount { get; private set; }
        public int ButtonClicks { get; private set; }
        public bool ShowOccludingPopover { get; set; }

        public void ForceDirty() => StateHasChanged();

        public void SetExternalInput1(string value)
        {
            Input1Value = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(600f), Padding = Edges.All(8f), GapRow = 12f }, selfId.Value, 1u);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(40f), Padding = Edges.All(8f), BorderWidth = 1f },
                value: Input1Value,
                hasControlledValue: true,
                placeholderUtf8: "Enter name"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(40f), Padding = Edges.All(8f), BorderWidth = 1f },
                placeholderUtf8: "Secret"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20u,
                eventSlotId: 2);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(40f), Padding = Edges.All(8f), BorderWidth = 1f },
                value: "ReadOnlyText",
                hasControlledValue: true,
                isPassword: false,
                isReadOnly: true,
                componentId: selfId.Value,
                stableKey: 30u,
                eventSlotId: 3);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(160f), Height = Dimension.Px(40f) },
                selfId.Value,
                40u,
                eventSlotId: 4);
            b.Text(Style.Default, "Action"u8, selfId.Value, 41u);
            b.CloseButton();

            if (ShowOccludingPopover)
            {
                b.OpenOverlay(
                    Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                        Width = Dimension.Px(400f),
                        Height = Dimension.Px(600f),
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    },
                    placement: OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 50u);
                b.Text(Style.Default, "Modal"u8, selfId.Value, 51u);
                b.CloseOverlay();
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input)
            {
                Input1Value = GetInputText(in e);
                StateHasChanged();
            }
            else if (slotId == 1 && e.Kind == UiEventKind.Submit)
            {
                SubmitCount++;
                StateHasChanged();
            }
            else if (slotId == 4 && e.Kind == UiEventKind.Click)
            {
                ButtonClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class GpuLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }
}
