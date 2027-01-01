using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b2bInputsAndFeedbackTests
{
    private sealed class LayoutMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    private sealed class InputsHarness : RaviaComponent
    {
        private static readonly SegmentOption[] s_segments =
        [
            new("a", "Alpha"),
            new("b", "Beta", IsDisabled: true),
            new("c", "Gamma"),
        ];

        private static readonly RaviaCallbackDelegate<bool> s_onSwitch = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.SwitchVal = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onCheck = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.CheckVal = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onIndet = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.IndetVal = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onSlider = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.SliderVal = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onNumeric = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.NumericVal = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<int> s_onSegIdx = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.SegmentIndex = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<string?> s_onSegVal = static (o, v) =>
        {
            var h = (InputsHarness)o;
            h.SegmentValue = v;
            h.StateHasChanged();
        };

        public bool SwitchVal { get; set; }
        public bool CheckVal { get; set; }
        public bool IndetVal { get; set; } = true;
        public double SliderVal { get; set; } = 25.0;
        public string? SliderFormat { get; set; } = "F0";
        public double NumericVal { get; set; } = 10.0;
        public int SegmentIndex { get; set; }
        public string? SegmentValue { get; set; } = "a";
        public bool ProgressIndeterminate { get; set; }
        public bool SpinnerActive { get; set; } = true;
        public bool ControlsDisabled { get; set; }
        public bool SegmentFullWidth { get; set; } = true;
        public string? NumericPrefix { get; set; }
        public string? NumericSuffix { get; set; }

        public ComponentId SwitchId { get; private set; }
        public ComponentId CheckboxId { get; private set; }
        public ComponentId SliderId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SegmentId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(420f),
                Height = Dimension.Px(520f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 1u, 0u, sw);
            }

            SwitchId = swId;
            sw.Value = SwitchVal;
            sw.ValueChanged = new RaviaCallback<bool>(this, s_onSwitch);
            sw.Label = "Airplane";
            sw.Disabled = ControlsDisabled;
            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out Checkbox? cb, out ComponentId cbId))
            {
                cb = new Checkbox();
                cbId = b.MountChild(selfId, 2u, 0u, cb);
            }

            CheckboxId = cbId;
            cb.Value = CheckVal;
            cb.ValueChanged = new RaviaCallback<bool>(this, s_onCheck);
            cb.Indeterminate = IndetVal;
            cb.IndeterminateChanged = new RaviaCallback<bool>(this, s_onIndet);
            cb.Label = "Select all";
            cb.Disabled = ControlsDisabled;
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 3u, 0u, sl);
            }

            SliderId = slId;
            sl.Value = SliderVal;
            sl.ValueChanged = new RaviaCallback<double>(this, s_onSlider);
            sl.Min = 0.0;
            sl.Max = 100.0;
            sl.Step = 5.0;
            sl.ShowValueLabel = true;
            sl.ValueFormat = SliderFormat;
            sl.Disabled = ControlsDisabled;
            sl.AriaLabel = "Volume";
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField();
                nfId = b.MountChild(selfId, 4u, 0u, nf);
            }

            NumericId = nfId;
            nf.Value = NumericVal;
            nf.ValueChanged = new RaviaCallback<double>(this, s_onNumeric);
            nf.Min = 0.0;
            nf.Max = 100.0;
            nf.Step = 1.0;
            nf.Prefix = NumericPrefix;
            nf.Suffix = NumericSuffix;
            nf.Disabled = ControlsDisabled;
            nf.AriaLabel = "Quantity";
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out SegmentedControl? seg, out ComponentId segId))
            {
                seg = new SegmentedControl();
                segId = b.MountChild(selfId, 5u, 0u, seg);
            }

            SegmentId = segId;
            seg.Options = s_segments;
            seg.SelectedIndex = SegmentIndex;
            seg.SelectedIndexChanged = new RaviaCallback<int>(this, s_onSegIdx);
            seg.SelectedValue = SegmentValue;
            seg.SelectedValueChanged = new RaviaCallback<string?>(this, s_onSegVal);
            seg.FullWidth = SegmentFullWidth;
            seg.Disabled = ControlsDisabled;
            seg.AriaLabel = "Mode";
            b.RenderChild(seg, segId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 0u, out ProgressBar? pb, out ComponentId pbId))
            {
                pb = new ProgressBar();
                pbId = b.MountChild(selfId, 6u, 0u, pb);
            }

            pb.Value = SliderVal;
            pb.Max = 100.0;
            pb.Indeterminate = ProgressIndeterminate;
            pb.AriaLabel = "Upload";
            b.RenderChild(pb, pbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 0u, out Spinner? sp, out ComponentId spId))
            {
                sp = new Spinner();
                spId = b.MountChild(selfId, 7u, 0u, sp);
            }

            sp.Active = SpinnerActive;
            sp.Size = 20f;
            sp.AriaLabel = "Busy";
            b.RenderChild(sp, spId, paramsChanged: true);

            b.CloseBox();
        }
    }

    internal static LayoutBox FindBox(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        throw new Xunit.Sdk.XunitException($"Node ({componentId}, 0x{stableKey:X8}) not found in arena.");
    }

    [Fact]
    public void Switch_And_Checkbox_ToggleViaClickAndKeyboard_WithSemanticA11y()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new InputsHarness();
        var scene = new ComponentScene<InputsHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 520f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        AccessibilityNode[] nodes0 = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        Assert.Equal("Off", Assert.Single(nodes0, n => n.Role == AccessibilityRole.Switch).Value);
        Assert.Equal("Mixed", Assert.Single(nodes0, n => n.Role == AccessibilityRole.CheckBox).Value);

        LayoutBox swBox = FindBox(arena, root.SwitchId.Value, 0x5357_5443u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, swBox.X + 10f, swBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, swBox.X + 10f, swBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.SwitchVal);

        _ = controller.HandleKeyDown(KeyCode.Space, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.False(root.SwitchVal);

        LayoutBox cbBox = FindBox(arena, root.CheckboxId.Value, 0x4348_4B42u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, cbBox.X + 10f, cbBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, cbBox.X + 10f, cbBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.CheckVal);
        Assert.False(root.IndetVal);

        AccessibilityNode[] nodes1 = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        Assert.Equal("Checked", Assert.Single(nodes1, n => n.Role == AccessibilityRole.CheckBox).Value);
    }

    [Fact]
    public void Slider_SettlesFrame1_DragsWithZeroRelayouts_HandlesKeyboardAndRuntimeFormat()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new InputsHarness { SliderVal = 25.0 };
        var scene = new ComponentScene<InputsHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 520f, 1f));

        // Frame 1 resolves layout settle synchronously inside StepIfDirty() so track + thumb render at exact coordinates immediately!
        _ = controller.StepIfDirty();
        Assert.False(scene.Host.HasDirtyComponents);

        LayoutBox trackBox = FindBox(arena, root.SliderId.Value, 0x534C_4452u);
        Assert.True(trackBox.Width > 100f);

        // Dragging updates fill/thumb via VisualEffect (trackBox dimensions stay identical; 0 layout shifts).
        float targetX = trackBox.X + trackBox.Width * 0.75f;
        float targetY = trackBox.Y + trackBox.Height * 0.5f;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, targetX, targetY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, trackBox.X + trackBox.Width * 0.50f, targetY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, trackBox.X + trackBox.Width * 0.50f, targetY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(50.0, root.SliderVal);
        LayoutBox trackBoxAfterDrag = FindBox(arena, root.SliderId.Value, 0x534C_4452u);
        Assert.Equal(trackBox.Width, trackBoxAfterDrag.Width);

        _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(55.0, root.SliderVal);
        _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(50.0, root.SliderVal);
        _ = controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0.0, root.SliderVal);
        _ = controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(50.0, root.SliderVal);
        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0.0, root.SliderVal);
        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(100.0, root.SliderVal);

        root.SliderFormat = "F999";
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        AccessibilityNode[] nodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        AccessibilityNode sliderNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Slider);
        Assert.Equal("100", sliderNode.Value);
        Assert.True((sliderNode.Actions & (AccessibilityActions.Increment | AccessibilityActions.Decrement)) == (AccessibilityActions.Increment | AccessibilityActions.Decrement));

        // Accessibility decrement/increment actions step Slider value and emit ValueChanged notification.
        AccessibilityNotificationKind? lastNotif = null;
        controller.SetAccessibilityNotificationHandler(k => lastNotif = k);
        Assert.True(controller.PerformAccessibilityAdjust(sliderNode.ComponentId, sliderNode.StableKey, sliderNode.EventSlotId, increment: false));
        Assert.Equal(AccessibilityNotificationKind.ValueChanged, lastNotif);
        _ = controller.StepIfDirty();
        Assert.Equal(95.0, root.SliderVal);

        Assert.True(controller.PerformAccessibilityAdjust(sliderNode.ComponentId, sliderNode.StableKey, sliderNode.EventSlotId, increment: true));
        _ = controller.StepIfDirty();
        Assert.Equal(100.0, root.SliderVal);
    }

    [Fact]
    public void NumericField_DisplaysInitialValueOnFrame1_StepsBothDirections_CommitsAndReverts()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new InputsHarness { NumericVal = 10.0, NumericPrefix = "$", NumericSuffix = "USD" };
        var scene = new ComponentScene<InputsHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 520f, 1f));
        _ = controller.StepIfDirty();

        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, 0x4E55_4D49u, out ReadOnlySpan<byte> frame1Utf8));
        Assert.Equal("10", System.Text.Encoding.UTF8.GetString(frame1Utf8));

        // Click '+' then '-' stepper buttons.
        LayoutBox incBox = FindBox(arena, root.NumericId.Value, 0x4E55_4D50u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, incBox.X + 8f, incBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, incBox.X + 8f, incBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(11.0, root.NumericVal);

        LayoutBox decBox = FindBox(arena, root.NumericId.Value, 0x4E55_4D44u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, decBox.X + 8f, decBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, decBox.X + 8f, decBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(10.0, root.NumericVal);

        // Focus input, Shift+Up (+10 -> 20), Down (-1 -> 19), then select-all/type valid "42" + Enter -> 42.
        LayoutBox inBox = FindBox(arena, root.NumericId.Value, 0x4E55_4D49u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        _ = controller.HandleKeyDown(KeyCode.Up, KeyModifiers.Shift);
        _ = controller.StepIfDirty();
        Assert.Equal(20.0, root.NumericVal);

        _ = controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(19.0, root.NumericVal);

        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("42"u8);
        _ = controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(42.0, root.NumericVal);

        // Now type garbage and blur -> reverts to 42.
        _ = controller.HandleTextInput("abc"u8);
        _ = controller.StepIfDirty();

        LayoutBox swBox = FindBox(arena, root.SwitchId.Value, 0x5357_5443u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, swBox.X + 4f, swBox.Y + 4f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, swBox.X + 4f, swBox.Y + 4f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        Assert.Equal(42.0, root.NumericVal);
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, 0x4E55_4D49u, out ReadOnlySpan<byte> revertedUtf8));
        Assert.Equal("42", System.Text.Encoding.UTF8.GetString(revertedUtf8));
    }

    [Fact]
    public void SegmentedControl_SkipsDisabledOption_UpdatesIndexAndValue_AndSupportsAutoWidth()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new InputsHarness { SegmentFullWidth = false };
        var scene = new ComponentScene<InputsHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 520f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        // FullWidth=false MUST NOT collapse segments to 0 width!
        LayoutBox seg0 = FindBox(arena, root.SegmentId.Value, 0x5345_4749u ^ 1u);
        Assert.True(seg0.Width > 20f);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, seg0.X + 8f, seg0.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, seg0.X + 8f, seg0.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(2, root.SegmentIndex);
        Assert.Equal("c", root.SegmentValue);

        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.SegmentIndex);

        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(2, root.SegmentIndex);

        _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.SegmentIndex);
        Assert.Equal("a", root.SegmentValue);
    }

    [Fact]
    public void ProgressBar_And_Spinner_PruneLoopsToZeroIdleCpu_ImmediatelyOnTransitionFrame()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new InputsHarness { ProgressIndeterminate = true, SpinnerActive = true };
        var scene = new ComponentScene<InputsHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 520f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        Assert.True(scene.Host.Animations.ActiveCount >= 2);

        // Transition frame: deactivating both loops MUST prune ActiveCount to 0 immediately (no 60-frame decay!).
        root.ProgressIndeterminate = false;
        root.SpinnerActive = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        Assert.Equal(0, scene.Host.Animations.ActiveCount);
        Assert.False(controller.HasActiveAnimations);
    }
}
