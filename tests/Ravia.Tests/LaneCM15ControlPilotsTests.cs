using System.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneC;
using Ravia.Tests.Components.LaneCM15;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 8B (<c>M15c.2 / C8b</c>) blocking verification suite for ported <see cref="Slider"/>
/// and <see cref="NumericField"/> pilots (<c>C8b-MF1</c>–<c>C8b-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15ControlPilotsTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;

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

    private sealed class PilotHarnessScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onSliderChanged = static (o, v) =>
        {
            var self = (PilotHarnessScene)o;
            self.SliderValue = v;
            self.SliderChangeCount++;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onSliderCommitted = static (o, v) =>
        {
            var self = (PilotHarnessScene)o;
            self.SliderLastCommitted = v;
            self.SliderCommitCount++;
        };

        private static readonly RaviaCallbackDelegate<double> s_onNumericChanged = static (o, v) =>
        {
            var self = (PilotHarnessScene)o;
            self.NumericValue = v;
            self.NumericChangeCount++;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onSliderChanged;
        private readonly RaviaCallback<double> _onSliderCommitted;
        private readonly RaviaCallback<double> _onNumericChanged;

        public double SliderValue { get; set; } = 25.0;
        public double SliderMin { get; set; }
        public double SliderMax { get; set; } = 100.0;
        public double SliderStep { get; set; } = 5.0;
        public bool SliderDisabled { get; set; }
        public bool SliderShowValueLabel { get; set; } = true;
        public string? SliderFormat { get; set; } = "F0";
        public StyleOverride SliderStyle { get; set; } = StyleOverride.None;
        public int SliderChangeCount { get; private set; }
        public int SliderCommitCount { get; private set; }
        public double SliderLastCommitted { get; private set; }

        public double NumericValue { get; set; } = 10.0;
        public double NumericMin { get; set; }
        public double NumericMax { get; set; } = 100.0;
        public double NumericStep { get; set; } = 1.0;
        public int NumericDecimals { get; set; }
        public bool NumericDisabled { get; set; }
        public bool NumericReadOnly { get; set; }
        public bool NumericShowSteppers { get; set; } = true;
        public string? NumericPrefix { get; set; }
        public string? NumericSuffix { get; set; }
        public StyleOverride NumericStyle { get; set; } = StyleOverride.None;
        public int NumericChangeCount { get; private set; }

        public bool SuppressInteraction { get; set; }
        public bool RenderSlider { get; set; } = true;
        public bool RenderNumeric { get; set; } = true;
        public bool RenderBlurTarget { get; set; } = true;

        public Slider? MountedSlider { get; private set; }
        public ComponentId SliderId { get; private set; }
        public NumericField? MountedNumeric { get; private set; }
        public ComponentId NumericId { get; private set; }
        public uint BlurTargetNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public PilotHarnessScene()
        {
            _onSliderChanged = new RaviaCallback<double>(this, s_onSliderChanged);
            _onSliderCommitted = new RaviaCallback<double>(this, s_onSliderCommitted);
            _onNumericChanged = new RaviaCallback<double>(this, s_onNumericChanged);
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(440f),
                Height = Dimension.Px(360f),
                Direction = FlexDirection.Column,
                GapRow = 10f,
                Padding = Edges.All(12f),
            };
            _ = b.OpenBox(in root);
            try
            {
                if (SuppressInteraction)
                {
                    using var suppressScope = b.PushSuppressInteraction();
                    RenderChildren(ref b, selfId);
                }
                else
                {
                    RenderChildren(ref b, selfId);
                }

                if (RenderBlurTarget)
                {
                    Style blurStyle = Style.Default with
                    {
                        Width = Dimension.Px(80f),
                        Height = Dimension.Px(32f),
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    };
                    BlurTargetNodeIndex = b.Box(
                        in blurStyle,
                        selfId.Value,
                        9001u,
                        InteractionPresets.Button,
                        ElementNode.SimpleEventSlot);
                }
            }
            finally
            {
                b.CloseBox();
            }
        }

        private void RenderChildren(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (RenderSlider)
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out Slider? sl, out ComponentId slId))
                {
                    sl = new Slider();
                    slId = b.MountChild(selfId, 1u, 1u, sl);
                }

                MountedSlider = sl;
                SliderId = slId;
                sl.Value = SliderValue;
                sl.Min = SliderMin;
                sl.Max = SliderMax;
                sl.Step = SliderStep;
                sl.Disabled = SliderDisabled;
                sl.ShowValueLabel = SliderShowValueLabel;
                sl.ValueFormat = SliderFormat;
                sl.AriaLabel = "Pilot slider";
                sl.TestId = "pilot-slider";
                sl.ValueChanged = _onSliderChanged;
                sl.ValueCommitted = _onSliderCommitted;
                sl.Style = SliderStyle;
                b.RenderChild(sl, slId, paramsChanged: true);
            }

            if (RenderNumeric)
            {
                if (!b.TryGetChild(selfId, 2u, 1u, out NumericField? nf, out ComponentId nfId))
                {
                    nf = new NumericField();
                    nfId = b.MountChild(selfId, 2u, 1u, nf);
                }

                MountedNumeric = nf;
                NumericId = nfId;
                nf.Value = NumericValue;
                nf.Min = NumericMin;
                nf.Max = NumericMax;
                nf.Step = NumericStep;
                nf.Decimals = NumericDecimals;
                nf.Disabled = NumericDisabled;
                nf.ReadOnly = NumericReadOnly;
                nf.ShowSteppers = NumericShowSteppers;
                nf.Prefix = NumericPrefix;
                nf.Suffix = NumericSuffix;
                nf.AriaLabel = "Pilot numeric";
                nf.TestId = "pilot-numeric";
                nf.ValueChanged = _onNumericChanged;
                nf.Style = NumericStyle;
                b.RenderChild(nf, nfId, paramsChanged: true);
            }
        }
    }

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap,
        InputModality modality = InputModality.Pointer)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node ({componentId}, 0x{stableKey:X8}) not found in arena.");
    }

    private static int FindParentNodeIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cur = nodes[i].FirstChildIndex;
            while (cur != ElementNode.NoneIndex)
            {
                if (cur == childIndex)
                {
                    return i;
                }

                cur = nodes[(int)cur].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent of node {childIndex} not found.");
    }

    private static int FindSliderThumbNodeIndex(FrameArena arena, int hitNodeIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint trackIndex = nodes[hitNodeIndex].FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, trackIndex);
        uint thumbIndex = nodes[(int)trackIndex].NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, thumbIndex);
        return (int)thumbIndex;
    }

    private static StyleOverride BuildBaseNonZeroOverride()
    {
        Style values = Style.Default with
        {
            Padding = Edges.All(16f),
            BorderWidth = 1f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        return new StyleOverride(
            in values,
            StyleOverrideMask.PaddingTop |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.PaddingBottom |
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);
    }

    private static StyleOverride BuildResetPatchOverride()
    {
        Style values = Style.Default with
        {
            Padding = new Edges(0f, 20f, 0f, 20f),
            BorderWidth = 0f,
            Background = ColorToken.Transparent,
        };
        return new StyleOverride(
            in values,
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);
    }

    private static StyleOverride BuildDirectP4Px5Border0BgTransparentOverride()
    {
        Style p4Values = Style.Default with { Padding = Edges.All(16f) };
        var p4 = new StyleOverride(
            in p4Values,
            StyleOverrideMask.PaddingTop |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.PaddingBottom |
            StyleOverrideMask.PaddingLeft);
        StyleOverride reset = BuildResetPatchOverride();
        return StyleOverride.Merge(in p4, in reset);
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

    [Fact]
    public void C8b_MF5_M16Probe4_NonVacuousResets_And_RawHelperGeneratedStyleParity()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot empty = default;

        // 1. Raw FrameBuilder reference styles (explicit structural + visual + p-4 + px-5 + border-0 + bg-transparent).
        Style rawSliderOuterStyle;
        Style rawNumericRootStyle;
        {
            FrameBuilder fbRaw = arena.BeginFrame(480f, 320f, 1f, in empty, host, InputModality.Pointer);
            _ = fbRaw.OpenCol(Style.Default);

            Style s = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 10f,
                MinWidth = Dimension.Px(80f),
                Padding = new Edges(16f, 20f, 16f, 20f),
                BorderWidth = 0f,
                Background = ColorToken.Transparent,
            };
            uint rawSliderIdx = fbRaw.OpenBox(in s);
            fbRaw.CloseBox();

            Style n = Style.Default with
            {
                MinHeight = Dimension.Px(36f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                OverflowY = OverflowAxis.Clip,
                Background = ColorToken.Transparent,
                BorderWidth = 0f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                Padding = new Edges(16f, 20f, 16f, 20f),
            };
            uint rawNumericIdx = fbRaw.OpenBox(in n);
            fbRaw.CloseBox();
            fbRaw.CloseCol();

            rawSliderOuterStyle = arena.ActiveNodes[(int)rawSliderIdx].Style;
            rawNumericRootStyle = arena.ActiveNodes[(int)rawNumericIdx].Style;
        }

        // 2. Non-vacuous manual StyleOverride on Slider (base `p-4 border bg-surface` vs merged reset `px-5 border-0 bg-transparent`)
        //    and NumericField (default non-zero border/bg vs `p-4 px-5 border-0 bg-transparent`).
        StyleOverride baseSliderOverride = BuildBaseNonZeroOverride();
        StyleOverride resetPatch = BuildResetPatchOverride();
        StyleOverride mergedSliderOverride = StyleOverride.Merge(in baseSliderOverride, in resetPatch);
        StyleOverride directResetOverride = BuildDirectP4Px5Border0BgTransparentOverride();

        var harness = new PilotHarnessScene
        {
            SliderStyle = baseSliderOverride,
            NumericStyle = StyleOverride.None,
            RenderBlurTarget = false,
        };
        ComponentId harnessId = host.MountRoot(harness);

        // First render unreset bases and prove they are non-zero (non-vacuous baseline!).
        RenderHostFrame(arena, host, harnessId, 480f, 320f, in empty, InputModality.Pointer);

        int baseSliderHitIdx = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        Style manualSliderBaseStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)baseSliderHitIdx)].Style;
        Assert.Equal(Edges.All(16f), manualSliderBaseStyle.Padding);
        Assert.Equal(1f, manualSliderBaseStyle.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), manualSliderBaseStyle.Background);

        int baseNumericRootIdx = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        Style manualNumericBaseStyle = arena.ActiveNodes[baseNumericRootIdx].Style;
        Assert.Equal(1f, manualNumericBaseStyle.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), manualNumericBaseStyle.Background);
        Assert.Equal(Corners.All(8f), manualNumericBaseStyle.BorderRadius);

        // Now apply merged reset overrides and capture manual StyleOverride output.
        harness.SliderStyle = mergedSliderOverride;
        harness.NumericStyle = directResetOverride;
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 320f, in empty, InputModality.Pointer);

        int manualSliderHitIdx = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        Style manualSliderResetStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)manualSliderHitIdx)].Style;
        int manualNumericRootIdx = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        Style manualNumericResetStyle = arena.ActiveNodes[manualNumericRootIdx].Style;

        // Assert lossless explicit zero/transparent resets without flattening unrelated edges/defaults.
        Assert.Equal(rawSliderOuterStyle, manualSliderResetStyle);
        Assert.Equal(rawNumericRootStyle, manualNumericResetStyle);
        Assert.Equal(16f, manualSliderResetStyle.Padding.Top);
        Assert.Equal(16f, manualSliderResetStyle.Padding.Bottom);
        Assert.Equal(20f, manualSliderResetStyle.Padding.Left);
        Assert.Equal(20f, manualSliderResetStyle.Padding.Right);
        Assert.Equal(0f, manualSliderResetStyle.BorderWidth);
        Assert.Equal(ColorToken.Transparent, manualSliderResetStyle.Background);

        Assert.Equal(16f, manualNumericResetStyle.Padding.Top);
        Assert.Equal(16f, manualNumericResetStyle.Padding.Bottom);
        Assert.Equal(20f, manualNumericResetStyle.Padding.Left);
        Assert.Equal(20f, manualNumericResetStyle.Padding.Right);
        Assert.Equal(0f, manualNumericResetStyle.BorderWidth);
        Assert.Equal(ColorToken.Transparent, manualNumericResetStyle.Background);
        Assert.Equal(Corners.All(8f), manualNumericResetStyle.BorderRadius);
        Assert.Equal(Dimension.Px(36f), manualNumericResetStyle.MinHeight);

        // 3. Compiled `.ravia` fixture (`LaneCM15PilotStyleProbe.ravia`) matches raw & manual output identically!
        var probeHost = new ComponentHost();
        var probe = new LaneCM15PilotStyleProbe();
        ComponentId probeId = probeHost.MountRoot(probe);
        RenderHostFrame(arena, probeHost, probeId, 480f, 320f, in empty, InputModality.Pointer);

        int genSliderBaseHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-base");
        int genSliderResetHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-reset");
        int genSliderDirectHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-direct");
        int genNumericInput = FindNodeIndexByTestId(arena, probeHost, "probe-gen-numeric-reset");

        Style genSliderBaseStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderBaseHit)].Style;
        Style genSliderResetStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderResetHit)].Style;
        Style genSliderDirectStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderDirectHit)].Style;
        Style genNumericRootStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genNumericInput)].Style;

        // Generated base is non-vacuously non-zero (border=1, bg=Surface, p-4).
        Assert.Equal(manualSliderBaseStyle, genSliderBaseStyle);
        // Generated resets (both merged-in-Class and direct) match raw FrameBuilder AND manual StyleOverride field-for-field!
        Assert.Equal(rawSliderOuterStyle, genSliderResetStyle);
        Assert.Equal(manualSliderResetStyle, genSliderResetStyle);
        Assert.Equal(rawSliderOuterStyle, genSliderDirectStyle);
        Assert.Equal(rawNumericRootStyle, genNumericRootStyle);
        Assert.Equal(manualNumericResetStyle, genNumericRootStyle);
    }

    [Fact]
    public void C8b_MF6_ExactAlpha5TouchAndPointerBounds_And_FocusRings_PreservedAfterLocalStyleOverride()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost { FocusRingMode = FocusRingMode.KeyboardOnly };
        StyleOverride localReset = BuildDirectP4Px5Border0BgTransparentOverride();
        var harness = new PilotHarnessScene
        {
            SliderStyle = localReset,
            NumericStyle = localReset,
            RenderBlurTarget = false,
        };
        ComponentId harnessId = host.MountRoot(harness);
        InteractionSnapshot empty = default;

        // 1. Touch modality exact alpha.5 bounds.
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in empty, InputModality.Touch);

        int slHitTouch = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        int slOuterTouch = FindParentNodeIndex(arena, (uint)slHitTouch);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[slHitTouch].Style.Height);
        Assert.Equal(Dimension.Px(80f), arena.ActiveNodes[slOuterTouch].Style.MinWidth);

        int nfRootTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        int nfDecTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey);
        int nfIncTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey);
        int nfInTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfRootTouch].Style.MinHeight);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfDecTouch].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfDecTouch].Style.Height);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfIncTouch].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfIncTouch].Style.Height);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfInTouch].Style.Height);

        // 2. Pointer modality exact alpha.5 bounds.
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in empty, InputModality.Pointer);

        int slHitPtr = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        int slOuterPtr = FindParentNodeIndex(arena, (uint)slHitPtr);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[slHitPtr].Style.Height);
        Assert.Equal(Dimension.Px(80f), arena.ActiveNodes[slOuterPtr].Style.MinWidth);

        int nfRootPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        int nfDecPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey);
        int nfIncPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey);
        int nfInPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey);
        Assert.Equal(Dimension.Px(36f), arena.ActiveNodes[nfRootPtr].Style.MinHeight);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[nfDecPtr].Style.Width);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfDecPtr].Style.Height);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[nfIncPtr].Style.Width);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfIncPtr].Style.Height);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfInPtr].Style.Height);

        // 3. Focus rings preserved under local StyleOverride on Slider thumb, NumericField InputKey, and both steppers.
        var sliderFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.SliderId.Value, SliderTrackKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in sliderFocusSnap, InputModality.Touch);
        int thumbIdx = FindSliderThumbNodeIndex(arena, FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey));
        Assert.Equal(2.5f, arena.ActiveNodes[thumbIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[thumbIdx].Style.BorderColor);

        var nfInputFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericInputKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfInputFocusSnap, InputModality.Touch);
        ElementNode nfInFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfInFocused.Style.ShadowColor);
        Assert.Equal(2f, nfInFocused.Style.ShadowSpread);

        var nfDecFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericDecBtnKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfDecFocusSnap, InputModality.Touch);
        ElementNode nfDecFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey)];
        Assert.Equal(2f, nfDecFocused.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfDecFocused.Style.BorderColor);

        var nfIncFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericIncBtnKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfIncFocusSnap, InputModality.Touch);
        ElementNode nfIncFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(2f, nfIncFocused.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfIncFocused.Style.BorderColor);
    }

    [Fact]
    public void C8b_MF7_Pilots_And_LaneCShowcasePage_EmitZeroDuplicateTargets_And_Fit960x620()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot empty = default;

        // 1. Standalone harness with Slider + NumericField emits 0 duplicate targets.
        var harness = new PilotHarnessScene();
        ComponentId harnessId = host.MountRoot(harness);
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in empty);
        Assert.False(DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _));

        // 2. Compiled .ravia probe emits 0 duplicate targets.
        var probeHost = new ComponentHost();
        var probe = new LaneCM15PilotStyleProbe();
        ComponentId probeId = probeHost.MountRoot(probe);
        RenderHostFrame(arena, probeHost, probeId, 480f, 360f, in empty);
        Assert.False(DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _));

        // 3. Updated LaneCShowcasePage (Wave 8A + Wave 8B pilots rendered BEFORE TryFindDuplicateTarget)
        //    emits 0 duplicate targets across all toggle combinations and fits cleanly inside 960 x 620.
        var showcaseHost = new ComponentHost();
        var page = new LaneCShowcasePage();
        ComponentId pageId = showcaseHost.MountRoot(page);

        void RenderAndCheckShowcase()
        {
            RenderHostFrame(arena, showcaseHost, pageId, 960f, 620f, in empty);
            ctx.ComputeLayout(arena);
            Assert.False(page.LastHadDuplicateTarget);
            Assert.False(DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _));
            Assert.NotNull(page.MountedSlider);
            Assert.NotNull(page.MountedNumericField);

            // Verify Slider & NumericField nodes were emitted BEFORE TryFindDuplicateTarget (present in arena).
            int slIdx = FindNodeIndex(arena, page.MountedSliderId.Value, SliderTrackKey);
            int nfIdx = FindNodeIndex(arena, page.MountedNumericFieldId.Value, NumericInputKey);
            Assert.True(slIdx > 0 && nfIdx > 0);

            // Compact 2-column layout fits inside the 960 x 620 showcase viewport without descendant overflow/clipping.
            LayoutBox cardBox = arena.ActiveLayoutBoxes[0];
            Assert.True(cardBox.Width <= 960f + 0.5f, $"Card width {cardBox.Width} exceeded 960.");
            Assert.True(cardBox.Height <= 540f, $"Card height {cardBox.Height} should fit inside 620 minus shell header.");

            LayoutBox slBox = arena.ActiveLayoutBoxes[slIdx];
            LayoutBox nfBox = arena.ActiveLayoutBoxes[nfIdx];
            Assert.True(slBox.Width > 0f && slBox.Height > 0f, $"Slider box collapsed: {slBox.Width}x{slBox.Height}");
            Assert.True(nfBox.Width > 0f && nfBox.Height > 0f, $"NumericField input box collapsed: {nfBox.Width}x{nfBox.Height}");
            Assert.True(slBox.X >= cardBox.X - 0.5f && slBox.X + slBox.Width <= cardBox.X + cardBox.Width + 0.5f);
            Assert.True(nfBox.X >= cardBox.X - 0.5f && nfBox.X + nfBox.Width <= cardBox.X + cardBox.Width + 0.5f);

            ReadOnlySpan<ElementNode> activeNodes = arena.ActiveNodes;
            ReadOnlySpan<LayoutBox> activeBoxes = arena.ActiveLayoutBoxes;
            for (int i = 0; i < activeBoxes.Length; i++)
            {
                if ((activeNodes[i].Style.Flags & StyleFlags.DisplayNone) != 0)
                {
                    continue;
                }

                LayoutBox b = activeBoxes[i];
                if (b.Width <= 0f && b.Height <= 0f)
                {
                    continue;
                }

                Assert.True(b.X >= -0.5f && b.Y >= -0.5f, $"Node {i} positioned outside viewport origin ({b.X}, {b.Y}).");
                Assert.True(b.X + b.Width <= 960f + 0.5f, $"Node {i} overflowed 960px width (right={b.X + b.Width}).");
                Assert.True(b.Y + b.Height <= 620f + 0.5f, $"Node {i} overflowed 620px height (bottom={b.Y + b.Height}).");
            }
        }

        RenderAndCheckShowcase();

        // Exercise Wave 8B pilot toggles + live callbacks on LaneCShowcasePage.
        var toggleReset = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePilotStyleResetKey);
        var toggleReadOnly = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleNumericReadOnlyKey);
        var toggleDisabled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePilotsDisabledKey);

        Assert.True(showcaseHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in toggleReset));
        Assert.True(page.UsePilotStyleReset);
        RenderAndCheckShowcase();

        Assert.True(showcaseHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in toggleReadOnly));
        Assert.True(page.NumericReadOnly);
        RenderAndCheckShowcase();

        Assert.True(showcaseHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in toggleDisabled));
        Assert.True(page.PilotsDisabled);
        RenderAndCheckShowcase();

        // Re-enable pilots & verify live Slider/NumericField events update showcase telemetry.
        Assert.True(showcaseHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in toggleDisabled));
        Assert.True(showcaseHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in toggleReadOnly));
        RenderAndCheckShowcase();

        page.MountedSlider!.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right, stableKey: SliderTrackKey));
        Assert.Equal(40.0, page.SliderValue);
        Assert.Equal(40.0, page.SliderLastCommitted);
        Assert.Equal(1, page.SliderChangeCount);
        Assert.Equal(1, page.SliderCommitCount);

        page.MountedNumericField!.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey));
        Assert.Equal(25.0, page.NumericValue);
        Assert.Equal(1, page.NumericChangeCount);
    }

    [Fact]
    public void C8b_MF8_SteadyState_RenderDragCommitKeyboardStepperImeSync_ZeroManagedGcAllocations()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PilotHarnessScene
        {
            SliderValue = 30.0,
            SliderStep = 5.0,
            NumericValue = 20.0,
            NumericStep = 1.0,
            NumericPrefix = "$",
            NumericSuffix = "pt",
        };
        var scene = new ComponentScene<PilotHarnessScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(440f, 360f, 1f));

        // Initial frame + settle.
        _ = controller.StepIfDirty();
        int hitIdx = FindNodeIndex(arena, root.SliderId.Value, SliderTrackKey);
        int inputIdx = FindNodeIndex(arena, root.NumericId.Value, NumericInputKey);
        LayoutBox trackBox = arena.ActiveLayoutBoxes[hitIdx];
        LayoutBox inBox = arena.ActiveLayoutBoxes[inputIdx];
        float midY = trackBox.Y + (trackBox.Height * 0.5f);
        Slider slider = root.MountedSlider!;
        NumericField nf = root.MountedNumeric!;

        // Focus NumericField input once before warm-up so IME preedit/commit/cancel runs in the hot loop.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inBox.X + 8f, inBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        void RunOneIteration(int i)
        {
            // Slider drag + commit + keyboard step.
            float fracA = (i & 1) == 0 ? 0.25f : 0.65f;
            float fracB = fracA + 0.10f;
            slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerDown, pointerX: trackBox.X + (trackBox.Width * fracA), pointerY: midY, stableKey: SliderTrackKey));
            slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerMove, pointerX: trackBox.X + (trackBox.Width * fracB), pointerY: midY, stableKey: SliderTrackKey));
            slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerUp, pointerX: trackBox.X + (trackBox.Width * fracB), pointerY: midY, stableKey: SliderTrackKey));
            slider.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)((i & 1) == 0 ? KeyCode.Right : KeyCode.Left), stableKey: SliderTrackKey));

            // NumericField SimpleEventSlot steppers + IME preedit -> commit -> Enter sync.
            nf.DispatchEvent(ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: (i & 1) == 0 ? NumericIncBtnKey : NumericDecBtnKey));
            _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
            _ = controller.HandleImeSetMarkedText("4"u8, 1, 0, -1, 0);
            _ = controller.HandleImeCommitText((i & 1) == 0 ? "42"u8 : "44"u8, -1, 0);
            _ = controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);

            root.MarkDirty();
            _ = controller.StepIfDirty();
        }

        // Warm up JIT & reusable native/arena buffers (including bounded Undo/Redo ring pages).
        for (int i = 0; i < 64; i++)
        {
            RunOneIteration(i);
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunOneIteration(i);
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, deltaBytes);
        Assert.True(root.SliderCommitCount >= 128);
        Assert.True(root.NumericChangeCount >= 64);

        // Also verify steady-state 0 B GC on LaneCShowcasePage (Wave 8A + Wave 8B pilots together).
        using var showArena = new FrameArena();
        var showHost = new ComponentHost();
        var page = new LaneCShowcasePage();
        ComponentId pageId = showHost.MountRoot(page);
        InteractionSnapshot emptySnap = default;

        for (int i = 0; i < 6; i++)
        {
            RenderHostFrame(showArena, showHost, pageId, 960f, 620f, in emptySnap);
        }

        long showBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RenderHostFrame(showArena, showHost, pageId, 960f, 620f, in emptySnap);
        }

        long showDelta = GC.GetAllocatedBytesForCurrentThread() - showBefore;
        Assert.Equal(0L, showDelta);
    }

    private static int FindNodeIndexByTestId(FrameArena arena, ComponentHost host, string testId)
    {
        uint count = arena.NodeCount;
        for (uint i = 0; i < count; i++)
        {
            if (host.AccessibilityMetadata.TryGetTestIdForNode(i, out string? found) &&
                string.Equals(found, testId, StringComparison.Ordinal))
            {
                return (int)i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node with TestId '{testId}' not found.");
    }
}
