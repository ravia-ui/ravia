using System.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneCM15ControlPilotsTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C Wave 8B (<c>M15c.2 / C8b</c>) blocking verification suite for ported <see cref="Slider"/>
/// and <see cref="NumericField"/> pilots (<c>C8b-MF1</c>–<c>C8b-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15ControlPilotsTests
{
    private sealed class LayoutMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public int ComputeLayoutOnlyCount { get; private set; }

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
            ComputeLayoutOnlyCount++;
            return true;
        }
    }

    [Fact]
    public void C8b_MF1_Slider_Preset_SimpleSlot_UnownedFailFast_Settle_DragCommitCancel_And_MidDragDisable()
    {
        // 1. Enabled Slider outside owned scope throws InvalidOperationException; Disabled skips GetInteraction cleanly.
        {
            using var rawArena = new FrameArena();
            var rawHost = new ComponentHost();
            var enabledSlider = new Slider { Value = 50.0, Disabled = false };
            _ = rawHost.MountRoot(enabledSlider);
            InteractionSnapshot empty = default;

            FrameBuilder fb = rawArena.BeginFrame(320f, 120f, 1f, in empty, rawHost);
            bool threwUnowned = false;
            try { enabledSlider.Render(ref fb); }
            catch (InvalidOperationException) { threwUnowned = true; }
            Assert.True(threwUnowned);

            var disabledHost = new ComponentHost();
            var disabledSlider = new Slider { Value = 50.0, Disabled = true };
            ComponentId disabledId = disabledHost.MountRoot(disabledSlider);
            FrameBuilder fbDisabled = rawArena.BeginFrame(320f, 120f, 1f, in empty, disabledHost);
            disabledSlider.Render(ref fbDisabled);
            int hitIdxDisUnowned = FindNodeIndex(rawArena, ComponentId.None.Value, SliderTrackKey);
            ElementNode hitNodeDisUnowned = rawArena.ActiveNodes[hitIdxDisUnowned];
            Assert.Equal(InteractionPresets.None, hitNodeDisUnowned.InteractionFlags);
            Assert.Equal(ElementNode.NoEventSlot, hitNodeDisUnowned.EventSlotId);

            FrameBuilder fbDisabledOwned = rawArena.BeginFrame(320f, 120f, 1f, in empty, disabledHost);
            fbDisabledOwned.RenderOwned(disabledSlider, disabledId);
            int hitIdxDis = FindNodeIndex(rawArena, disabledId.Value, SliderTrackKey);
            ElementNode hitNodeDis = rawArena.ActiveNodes[hitIdxDis];
            Assert.Equal(InteractionPresets.None, hitNodeDis.InteractionFlags);
            Assert.Equal(ElementNode.NoEventSlot, hitNodeDis.EventSlotId);
        }

        // 2. Mounted Frame 1 settle, InteractionPresets.Drag + SimpleEventSlot, drag with 0 layout shifts, commit/cancel, and mid-drag disable.
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PilotHarnessScene { SliderValue = 25.0, RenderNumeric = false };
        var scene = new ComponentScene<PilotHarnessScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(440f, 360f, 1f));

        // Frame 1 resolves settle synchronously inside StepIfDirty.
        _ = controller.StepIfDirty();
        Assert.False(scene.Host.HasDirtyComponents);

        int hitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        ElementNode hitNode = arena.ActiveNodes[hitIdx];
        Assert.Equal(InteractionPresets.Drag, hitNode.InteractionFlags);
        Assert.Equal(ElementNode.SimpleEventSlot, hitNode.EventSlotId);

        LayoutBox trackBox = arena.ActiveLayoutBoxes[hitIdx];
        Assert.True(trackBox.Width > 100f);
        float midY = trackBox.Y + (trackBox.Height * 0.5f);

        // Drag: PointerDown -> PointerMove -> PointerUp fires ValueChanged on move, ValueCommitted once on PointerUp.
        int thumbIdxBefore = FindSliderThumbNodeIndex(arena, hitIdx);
        VisualEffect thumbFxBefore = arena.ActiveVisualEffects[(int)(arena.ActiveNodes[thumbIdxBefore].Style.VisualEffectIndex - 1)];

        int settlePassesBeforeDrag = renderer.ComputeLayoutOnlyCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, trackBox.X + (trackBox.Width * 0.40f), midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.SliderChangeCount >= 1);
        Assert.Equal(0, root.SliderCommitCount);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, trackBox.X + (trackBox.Width * 0.75f), midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.SliderCommitCount);
        Assert.Equal(settlePassesBeforeDrag, renderer.ComputeLayoutOnlyCount);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, trackBox.X + (trackBox.Width * 0.75f), midY, PointerButton.Primary));
        Assert.Equal(1, root.SliderCommitCount);
        Assert.Equal(root.SliderValue, root.SliderLastCommitted, precision: 6);
        Assert.True(root.SliderLastCommitted >= 70.0);

        _ = controller.StepIfDirty();
        int hitIdxAfter = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        LayoutBox trackBoxAfter = arena.ActiveLayoutBoxes[hitIdxAfter];
        Assert.Equal(trackBox.Width, trackBoxAfter.Width);
        Assert.Equal(trackBox.Height, trackBoxAfter.Height);

        int thumbIdxAfter = FindSliderThumbNodeIndex(arena, hitIdxAfter);
        VisualEffect thumbFxAfter = arena.ActiveVisualEffects[(int)(arena.ActiveNodes[thumbIdxAfter].Style.VisualEffectIndex - 1)];
        Assert.True(thumbFxAfter.TranslateX > thumbFxBefore.TranslateX);

        // PointerCancel drops drag silently without firing ValueCommitted.
        int commitsBeforeCancel = root.SliderCommitCount;
        Slider slider = root.MountedSlider!;
        slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerDown, pointerX: trackBox.X + (trackBox.Width * 0.15f), pointerY: midY, stableKey: SliderTrackKey));
        slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerMove, pointerX: trackBox.X + (trackBox.Width * 0.20f), pointerY: midY, stableKey: SliderTrackKey));
        slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerCancel, pointerX: trackBox.X + (trackBox.Width * 0.20f), pointerY: midY, stableKey: SliderTrackKey));
        Assert.Equal(commitsBeforeCancel, root.SliderCommitCount);

        // KeyDown commits immediately.
        _ = controller.StepIfDirty();
        int commitsBeforeKey = root.SliderCommitCount;
        _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(commitsBeforeKey + 1, root.SliderCommitCount);

        // Mid-drag Disable across a REAL rendered frame clears _dragging/_dragChanged so ReconcileAfterRender
        // capture drop + re-enable + unpressed hover PointerMove does NOT phantom-drag or commit stale drag!
        int commitsBeforeMidDisable = root.SliderCommitCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, trackBox.X + (trackBox.Width * 0.60f), midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        root.SliderDisabled = true;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, trackBox.X + (trackBox.Width * 0.60f), midY, PointerButton.Primary));
        root.SliderDisabled = false;
        root.MarkDirty();
        _ = controller.StepIfDirty();

        double valueAfterReenable = root.SliderValue;
        int changesAfterReenable = root.SliderChangeCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, trackBox.X + (trackBox.Width * 0.90f), midY, PointerButton.None));
        _ = controller.StepIfDirty();
        Assert.Equal(valueAfterReenable, root.SliderValue, precision: 6);
        Assert.Equal(changesAfterReenable, root.SliderChangeCount);
        Assert.Equal(commitsBeforeMidDisable, root.SliderCommitCount);

        // Same check under PushSuppressInteraction mid-drag: clears _dragging/_dragChanged on suppressed render.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, trackBox.X + (trackBox.Width * 0.30f), midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        root.SuppressInteraction = true;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, trackBox.X + (trackBox.Width * 0.30f), midY, PointerButton.Primary));
        root.SuppressInteraction = false;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        double valueAfterUnsuppress = root.SliderValue;
        int changesAfterUnsuppress = root.SliderChangeCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, trackBox.X + (trackBox.Width * 0.85f), midY, PointerButton.None));
        _ = controller.StepIfDirty();
        Assert.Equal(valueAfterUnsuppress, root.SliderValue, precision: 6);
        Assert.Equal(changesAfterUnsuppress, root.SliderChangeCount);
        Assert.Equal(commitsBeforeMidDisable, root.SliderCommitCount);
    }

    [Fact]
    public void C8b_MF2_Slider_GetInteraction_Suppression_Keyboard_A11y_TestId_And_LegacySlotCompatibility()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PilotHarnessScene { SliderValue = 50.0, SliderStep = 5.0, RenderNumeric = false };
        var scene = new ComponentScene<PilotHarnessScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(440f, 360f, 1f));
        scene.Host.FocusRingMode = FocusRingMode.KeyboardOnly;

        _ = controller.StepIfDirty();
        int hitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);

        // 1. TestId attached strictly to hit node.
        Assert.True(scene.Host.AccessibilityMetadata.TryGetTestIdForNode((uint)hitIdx, out string? foundTestId));
        Assert.Equal("pilot-slider", foundTestId);

        // 2. Focus-ring & hover visuals via GetInteraction, and suppression returning default.
        var focusHoverSnap = new InteractionSnapshot(
            hoveredComponentId: root.SliderId.Value,
            hoveredStableKey: SliderTrackKey,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: root.SliderId.Value,
            focusedStableKey: SliderTrackKey,
            isKeyboardFocus: true);

        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in focusHoverSnap);
        int focusedHitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        int focusedThumbIdx = FindSliderThumbNodeIndex(arena, focusedHitIdx);
        ElementNode focusedThumb = arena.ActiveNodes[focusedThumbIdx];
        Assert.Equal(2.5f, focusedThumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedThumb.Style.BorderColor);

        // Under PushSuppressInteraction, GetInteraction returns default -> focus ring & flags stripped.
        root.SuppressInteraction = true;
        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in focusHoverSnap);
        int supHitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        ElementNode supHit = arena.ActiveNodes[supHitIdx];
        Assert.Equal(InteractionFlags.None, supHit.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, supHit.EventSlotId);
        int supThumbIdx = FindSliderThumbNodeIndex(arena, supHitIdx);
        ElementNode supThumb = arena.ActiveNodes[supThumbIdx];
        Assert.Equal(2f, supThumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), supThumb.Style.BorderColor);

        root.SuppressInteraction = false;
        root.MarkDirty();
        _ = controller.StepIfDirty();

        // 3. Full keyboard navigation (Right/Left/Up/Down/PageUp/PageDown/Home/End).
        int activeHitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        LayoutBox trackBox = arena.ActiveLayoutBoxes[activeHitIdx];
        float midX = trackBox.X + (trackBox.Width * 0.5f);
        float midY = trackBox.Y + (trackBox.Height * 0.5f);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, midX, midY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, midX, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        double startVal = root.SliderValue;

        _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(startVal + 5.0, root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(startVal + 10.0, root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(startVal + 5.0, root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(startVal, root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(Math.Min(100.0, startVal + 50.0), root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(Math.Max(0.0, Math.Min(100.0, startVal + 50.0) - 50.0), root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0.0, root.SliderValue);

        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(100.0, root.SliderValue);

        // 4. AccessibilityRole.Slider + Value + Increment/Decrement adjust.
        AccessibilityNode[] a11yNodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        AccessibilityNode sliderA11y = Assert.Single(a11yNodes, n => n.Role == AccessibilityRole.Slider);
        Assert.Equal("100", sliderA11y.Value);
        Assert.Equal(ElementNode.SimpleEventSlot, sliderA11y.EventSlotId);
        Assert.True(controller.PerformAccessibilityAdjust(sliderA11y.ComponentId, sliderA11y.StableKey, sliderA11y.EventSlotId, increment: false));
        _ = controller.StepIfDirty();
        Assert.Equal(95.0, root.SliderValue);
        Assert.True(controller.PerformAccessibilityAdjust(sliderA11y.ComponentId, sliderA11y.StableKey, sliderA11y.EventSlotId, increment: true));
        _ = controller.StepIfDirty();
        Assert.Equal(100.0, root.SliderValue);

        // 5. Legacy DispatchEvent(1, ...) with StableKey == 0 works; unrelated non-zero StableKey is rejected on both slots.
        Slider slider = root.MountedSlider!;
        slider.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Left, stableKey: 0u));
        _ = controller.StepIfDirty();
        Assert.Equal(95.0, root.SliderValue);

        int changesBeforeUnrelated = root.SliderChangeCount;
        slider.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Home, stableKey: 0xDEAD_BEEFu));
        slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Home, stableKey: 0xDEAD_BEEFu));
        Assert.Equal(changesBeforeUnrelated, root.SliderChangeCount);
        Assert.Equal(95.0, root.SliderValue);
    }

    [Fact]
    public void C8b_MF3_NumericField_HybridSimpleSlotSteppers_LegacyDirectSlots_SpecializedInput_Ime_And_UnownedFailFast()
    {
        // 1. Enabled NumericField steppers outside owned scope throw InvalidOperationException; Disabled/NoSteppers skip cleanly.
        {
            using var rawArena = new FrameArena();
            var rawHost = new ComponentHost();
            var enabledNf = new NumericField { Value = 10.0, Min = 0.0, Max = 100.0, ShowSteppers = true };
            _ = rawHost.MountRoot(enabledNf);
            InteractionSnapshot empty = default;

            FrameBuilder fb = rawArena.BeginFrame(320f, 120f, 1f, in empty, rawHost);
            bool threwUnowned = false;
            try { enabledNf.Render(ref fb); }
            catch (InvalidOperationException) { threwUnowned = true; }
            Assert.True(threwUnowned);

            var disabledHost = new ComponentHost();
            var disabledNf = new NumericField { Value = 10.0, Min = 0.0, Max = 100.0, Disabled = true, ShowSteppers = true };
            ComponentId disabledId = disabledHost.MountRoot(disabledNf);
            FrameBuilder fbDis = rawArena.BeginFrame(320f, 120f, 1f, in empty, disabledHost);
            disabledNf.Render(ref fbDis);
            Assert.Equal(ElementNode.NoEventSlot, rawArena.ActiveNodes[FindNodeIndex(rawArena, ComponentId.None.Value, NumericDecBtnKey)].EventSlotId);

            FrameBuilder fbDisOwned = rawArena.BeginFrame(320f, 120f, 1f, in empty, disabledHost);
            fbDisOwned.RenderOwned(disabledNf, disabledId);
            Assert.Equal(ElementNode.NoEventSlot, rawArena.ActiveNodes[FindNodeIndex(rawArena, disabledId.Value, NumericDecBtnKey)].EventSlotId);
        }

        // 2. Mounted hybrid SimpleEventSlot steppers + specialized InputSlotId + IME + legacy direct slots.
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PilotHarnessScene
        {
            RenderSlider = false,
            NumericValue = 10.0,
            NumericMin = 0.0,
            NumericMax = 100.0,
            NumericStep = 1.0,
            NumericPrefix = "$",
            NumericSuffix = "USD",
        };
        var scene = new ComponentScene<PilotHarnessScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(440f, 360f, 1f));
        _ = controller.StepIfDirty();

        int decIdx = FindNodeIndex(arena, root.NumericId.Value, NumericDecBtnKey);
        int incIdx = FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey);
        int inputIdx = FindNodeIndex(arena, root.NumericId.Value, NumericInputKey);

        Assert.Equal(InteractionPresets.Button | InteractionFlags.Ripple, arena.ActiveNodes[decIdx].InteractionFlags);
        Assert.Equal(ElementNode.SimpleEventSlot, arena.ActiveNodes[decIdx].EventSlotId);
        Assert.Equal(InteractionPresets.Button | InteractionFlags.Ripple, arena.ActiveNodes[incIdx].InteractionFlags);
        Assert.Equal(ElementNode.SimpleEventSlot, arena.ActiveNodes[incIdx].EventSlotId);
        Assert.Equal((ushort)1, arena.ActiveNodes[inputIdx].EventSlotId);

        // Normal & Shift 10x stepper clicks via pointer (SimpleEventSlot -> OnEvent).
        LayoutBox incBox = arena.ActiveLayoutBoxes[incIdx];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, incBox.X + 8f, incBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, incBox.X + 8f, incBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(11.0, root.NumericValue);

        NumericField nf = root.MountedNumeric!;
        nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, modifiers: (byte)KeyModifiers.Shift, stableKey: NumericIncBtnKey));
        _ = controller.StepIfDirty();
        Assert.Equal(21.0, root.NumericValue);

        nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, modifiers: (byte)KeyModifiers.Shift, stableKey: NumericDecBtnKey));
        _ = controller.StepIfDirty();
        Assert.Equal(11.0, root.NumericValue);

        // Unrelated key / non-Click on SimpleEventSlot ignored cleanly.
        int changesBeforeIgnored = root.NumericChangeCount;
        nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: 0xBEEFu));
        nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerDown, stableKey: NumericIncBtnKey));
        Assert.Equal(changesBeforeIgnored, root.NumericChangeCount);

        // Legacy unkeyed DecSlotId (2) / IncSlotId (3) direct DispatchEvent compatibility.
        nf.DispatchEvent(3, new UiEvent(UiEventKind.Click, stableKey: 0u));
        _ = controller.StepIfDirty();
        Assert.Equal(12.0, root.NumericValue);

        nf.DispatchEvent(2, new UiEvent(UiEventKind.Click, modifiers: (byte)KeyModifiers.Shift, stableKey: 0u));
        _ = controller.StepIfDirty();
        Assert.Equal(2.0, root.NumericValue);

        // Focus input, edit buffer while _userEditing=true, then click '+' stepper -> steps from edited buffer (30 + 1 = 31).
        LayoutBox inBox = arena.ActiveLayoutBoxes[inputIdx];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("30"u8);
        _ = controller.StepIfDirty();
        Assert.Equal(2.0, root.NumericValue); // Not yet committed while editing.

        nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey));
        _ = controller.StepIfDirty();
        Assert.Equal(31.0, root.NumericValue);

        // Keyboard Up/Down (+ Shift 10x) on focused input.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        _ = controller.HandleKeyDown(KeyCode.Up, KeyModifiers.Shift);
        _ = controller.StepIfDirty();
        Assert.Equal(41.0, root.NumericValue);

        _ = controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(40.0, root.NumericValue);

        // IME preedit composition + commit sequence -> Enter commits parsed numeric value.
        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        Assert.True(controller.HandleImeSetMarkedText("7"u8, 1, 0, -1, 0));
        Assert.True(controller.GetImeFocusState().HasMarkedText);
        Assert.Equal(40.0, root.NumericValue); // Uncommitted during preedit.

        Assert.True(controller.HandleImeSetMarkedText("75"u8, 2, 0, -1, 0));
        Assert.True(controller.GetImeFocusState().HasMarkedText);
        Assert.True(controller.HandleImeCommitText("75"u8, -1, 0));
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        _ = controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(75.0, root.NumericValue);

        // IME preedit cancel via Escape discards uncommitted preedit cleanly.
        Assert.True(controller.HandleImeSetMarkedText("99"u8, 2, 0, -1, 0));
        Assert.True(controller.GetImeFocusState().HasMarkedText);
        _ = controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        Assert.False(controller.GetImeFocusState().HasMarkedText);
        _ = controller.StepIfDirty();
        Assert.Equal(75.0, root.NumericValue);
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, NumericInputKey, out ReadOnlySpan<byte> afterCancelUtf8));
        Assert.Equal("75", Encoding.UTF8.GetString(afterCancelUtf8));

        // Invalid text + Blur reverts buffer cleanly to 75.
        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("xyz"u8);
        _ = controller.StepIfDirty();

        LayoutBox blurBox = arena.ActiveLayoutBoxes[(int)root.BlurTargetNodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, blurBox.X + 6f, blurBox.Y + 6f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, blurBox.X + 6f, blurBox.Y + 6f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        Assert.Equal(75.0, root.NumericValue);
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, NumericInputKey, out ReadOnlySpan<byte> revertedUtf8));
        Assert.Equal("75", Encoding.UTF8.GetString(revertedUtf8));
    }

    [Fact]
    public void C8b_MF4_NumericField_ReadOnly_Disabled_SpinButtonA11y_TestId_And_FocusRingSuppression()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PilotHarnessScene
        {
            RenderSlider = false,
            NumericValue = 25.0,
            NumericMin = 0.0,
            NumericMax = 100.0,
        };
        var scene = new ComponentScene<PilotHarnessScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(440f, 360f, 1f));
        scene.Host.FocusRingMode = FocusRingMode.KeyboardOnly;

        _ = controller.StepIfDirty();

        // 1. SpinButton root a11y + TestId attached strictly to editable input (not root or steppers).
        int rootIdx = FindNodeIndex(arena, root.NumericId.Value, NumericRootKey);
        int inputIdx = FindNodeIndex(arena, root.NumericId.Value, NumericInputKey);
        int decIdx = FindNodeIndex(arena, root.NumericId.Value, NumericDecBtnKey);
        int incIdx = FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey);

        Assert.True(scene.Host.AccessibilityMetadata.TryGetTestIdForNode((uint)inputIdx, out string? inputTestId));
        Assert.Equal("pilot-numeric", inputTestId);
        Assert.False(scene.Host.AccessibilityMetadata.TryGetTestIdForNode((uint)rootIdx, out string? rootTestId));
        Assert.Null(rootTestId);
        Assert.False(scene.Host.AccessibilityMetadata.TryGetTestIdForNode((uint)decIdx, out string? decTestId));
        Assert.Null(decTestId);
        Assert.False(scene.Host.AccessibilityMetadata.TryGetTestIdForNode((uint)incIdx, out string? incTestId));
        Assert.Null(incTestId);

        AccessibilityNode[] a11yNodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        AccessibilityNode spinNode = Assert.Single(a11yNodes, n => n.Role == AccessibilityRole.SpinButton);
        Assert.Equal("25", spinNode.Value);
        Assert.Equal("Pilot numeric", spinNode.Label);

        // 2. Focus-ring suppression under PushSuppressInteraction for BOTH TextInputUtf8Sync and steppers.
        var inputFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, root.NumericId.Value, NumericInputKey, isKeyboardFocus: true);
        var incFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, root.NumericId.Value, NumericIncBtnKey, isKeyboardFocus: true);

        // Baseline unsuppressed: both input and stepper display focus rings.
        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in inputFocusSnap);
        ElementNode focusedInput = arena.ActiveNodes[FindNodeIndex(arena, root.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedInput.Style.ShadowColor);
        Assert.Equal(2f, focusedInput.Style.ShadowSpread);

        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in incFocusSnap);
        ElementNode focusedStepper = arena.ActiveNodes[FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(2f, focusedStepper.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedStepper.Style.BorderColor);

        // Suppressed: BOTH TextInputUtf8Sync and stepper hide focus rings!
        root.SuppressInteraction = true;
        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in inputFocusSnap);
        ElementNode supInput = arena.ActiveNodes[FindNodeIndex(arena, root.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.Transparent, supInput.Style.ShadowColor);
        Assert.Equal(0f, supInput.Style.ShadowSpread);

        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in incFocusSnap);
        ElementNode supStepper = arena.ActiveNodes[FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(0f, supStepper.Style.BorderWidth);
        Assert.Equal(ColorToken.Transparent, supStepper.Style.BorderColor);
        Assert.Equal(InteractionFlags.None, supStepper.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, supStepper.EventSlotId);

        root.SuppressInteraction = false;

        // 3. ReadOnly: focusable/readable input, blocks edits & steppers.
        root.NumericReadOnly = true;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        int roDecIdx = FindNodeIndex(arena, root.NumericId.Value, NumericDecBtnKey);
        int roIncIdx = FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey);
        int roInIdx = FindNodeIndex(arena, root.NumericId.Value, NumericInputKey);
        Assert.Equal(InteractionPresets.None, arena.ActiveNodes[roDecIdx].InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, arena.ActiveNodes[roDecIdx].EventSlotId);
        Assert.Equal(InteractionPresets.None, arena.ActiveNodes[roIncIdx].InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, arena.ActiveNodes[roIncIdx].EventSlotId);
        Assert.True((arena.ActiveNodes[roInIdx].InteractionFlags & InteractionFlags.Focusable) != 0);

        LayoutBox roInBox = arena.ActiveLayoutBoxes[roInIdx];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, roInBox.X + 8f, roInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, roInBox.X + 8f, roInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandleTextInput("99"u8);
        _ = controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        root.MountedNumeric!.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey));
        root.MountedNumeric.DispatchEvent(3, new UiEvent(UiEventKind.Click, stableKey: 0u));
        Assert.Equal(25.0, root.NumericValue);
        Assert.Equal(0, root.NumericChangeCount);

        // 4. Disabled: non-interactive, dimmed opacity 0.55, NoEventSlot, and suppresses focus rings on BOTH input and steppers!
        root.NumericReadOnly = false;
        root.NumericDisabled = true;
        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in inputFocusSnap);
        int disRootIdx = FindNodeIndex(arena, root.NumericId.Value, NumericRootKey);
        int disInIdx = FindNodeIndex(arena, root.NumericId.Value, NumericInputKey);
        int disIncIdx = FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey);

        ElementNode disRoot = arena.ActiveNodes[disRootIdx];
        Assert.NotEqual(0u, disRoot.Style.VisualEffectIndex);
        Assert.InRange(arena.ActiveVisualEffects[(int)(disRoot.Style.VisualEffectIndex - 1)].Opacity, 0.54f, 0.56f);

        ElementNode disIn = arena.ActiveNodes[disInIdx];
        Assert.Equal(ElementNode.NoEventSlot, disIn.EventSlotId);
        Assert.Equal(ColorToken.Transparent, disIn.Style.ShadowColor);
        Assert.Equal(0f, disIn.Style.ShadowSpread);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextMuted), disIn.Style.TextColor);

        // Disabled NumericField blocks all Direct/SimpleEventSlot/Input edits.
        root.MountedNumeric.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey));
        root.MountedNumeric.DispatchEvent(3, new UiEvent(UiEventKind.Click, stableKey: 0u));
        root.MountedNumeric.DispatchEvent(1, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Up));
        Assert.Equal(25.0, root.NumericValue);
        Assert.Equal(0, root.NumericChangeCount);

        ElementNode disInc = arena.ActiveNodes[disIncIdx];
        Assert.Equal(InteractionPresets.None, disInc.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, disInc.EventSlotId);

        root.MarkDirty();
        RenderHostFrame(arena, scene.Host, scene.RootId, 440f, 360f, in incFocusSnap);
        ElementNode disIncFocused = arena.ActiveNodes[FindNodeIndex(arena, root.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(0f, disIncFocused.Style.BorderWidth);
        Assert.Equal(ColorToken.Transparent, disIncFocused.Style.BorderColor);

        AccessibilityNode[] disA11y = AccessibilityTreeBuilder.Build(arena, scene.Host, default).Nodes.ToArray();
        AccessibilityNode disSpin = Assert.Single(disA11y, n => n.Role == AccessibilityRole.SpinButton);
        Assert.True((disSpin.States & AccessibilityStates.Disabled) != 0);

        // 5. Mid-edit Disabled / ReadOnly / PushSuppressInteraction clears stale _userEditing so canonical Value resyncs!
        root.NumericDisabled = false;
        root.NumericReadOnly = false;
        root.NumericValue = 25.0;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        LayoutBox activeInBox = arena.ActiveLayoutBoxes[FindNodeIndex(arena, root.NumericId.Value, NumericInputKey)];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, activeInBox.X + 8f, activeInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, activeInBox.X + 8f, activeInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("999"u8); // _userEditing = true, uncommitted!
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, NumericInputKey, out ReadOnlySpan<byte> editingUtf8));
        Assert.Equal("999", Encoding.UTF8.GetString(editingUtf8));

        // Toggle ReadOnly + update canonical Value -> clears _userEditing and syncs canonical "42".
        root.NumericReadOnly = true;
        root.NumericValue = 42.0;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, NumericInputKey, out ReadOnlySpan<byte> resyncRoUtf8));
        Assert.Equal("42", Encoding.UTF8.GetString(resyncRoUtf8));

        // Repeat with Disabled and PushSuppressInteraction mid-edit.
        root.NumericReadOnly = false;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, activeInBox.X + 8f, activeInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, activeInBox.X + 8f, activeInBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("777"u8);
        root.SuppressInteraction = true;
        root.NumericValue = 58.0;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(root.NumericId.Value, NumericInputKey, out ReadOnlySpan<byte> resyncSupUtf8));
        Assert.Equal("58", Encoding.UTF8.GetString(resyncSupUtf8));
    }
}
