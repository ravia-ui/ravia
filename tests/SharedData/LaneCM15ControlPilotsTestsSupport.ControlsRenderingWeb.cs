using Ravia.Controls;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM15ControlPilotsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneCM15ControlPilotsTestsSupport
{
    internal const uint SliderTrackKey = 0x534C_4452u;
    internal const uint NumericRootKey = 0x4E55_4D52u;

    internal sealed class PilotHarnessScene : RaviaComponent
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

    internal static void RenderHostFrame(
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

    internal static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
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
}
