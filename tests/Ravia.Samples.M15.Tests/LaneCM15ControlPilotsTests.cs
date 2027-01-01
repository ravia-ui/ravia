using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneC;
using Ravia.Tests.Components.LaneCM15;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15ControlPilotsTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;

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

    private sealed class PilotHarnessScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onSliderChanged = static (o, v) =>
        {
            var self = (PilotHarnessScene)o;
            self.SliderValue = v;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onSliderCommitted = static (o, v) =>
        {
            var self = (PilotHarnessScene)o;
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
        public int SliderCommitCount { get; private set; }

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

        public Slider? MountedSlider { get; private set; }
        public ComponentId SliderId { get; private set; }
        public NumericField? MountedNumeric { get; private set; }
        public ComponentId NumericId { get; private set; }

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
            finally
            {
                b.CloseBox();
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

        return -1;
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
}
