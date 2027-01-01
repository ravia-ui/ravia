using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDM16LiveAppearanceTests</c> cases, used by more than one suite.</summary>
internal static class LaneDM16LiveAppearanceTestsSupport
{
    internal sealed class StatefulAppearanceTestRoot : RaviaComponent
    {
        public const uint InputKey = 10u;
        public const uint CaptureKey = 20u;
        public const uint ScrollKey = 30u;

        public int UnmountCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f) }, componentId: Id.Value, stableKey: 1u);

            Ravia.Style inputStyle = Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f) };
            _ = b.TextInput(in inputStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: InputKey);

            Ravia.Style capStyle = Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f) };
            _ = b.OpenBox(
                in capStyle,
                componentId: Id.Value,
                stableKey: CaptureKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.PointerCapture,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.CloseBox();

            Ravia.Style scrollStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(100f),
                Overflow = OverflowMode.Scroll,
            };
            _ = b.OpenScrollView(in scrollStyle, componentId: Id.Value, stableKey: ScrollKey);
            _ = b.OpenBox(Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(400f) }, stableKey: 31u);
            b.CloseBox();
            b.CloseScrollView();

            b.CloseCol();
        }

        public override void OnUnmount() => UnmountCount++;
    }

    internal sealed class TrackingFrameRenderer(bool isBuiltInCpu) : IFrameRenderer
    {
        private ThemePalette _palette;

        public int RenderCount { get; private set; }
        public int CachedRedrawCount { get; private set; }
        public RaviaRendererInfo RendererInfo { get; } = isBuiltInCpu
            ? new RaviaRendererInfo(
                RequestedMode: RaviaRendererMode.SoftwareOnly,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: true,
                WgpuInitialized: false,
                AdapterName: "cpu")
            : RaviaRendererInfo.DefaultHardware;

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            WriteLayoutBoxes(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            WriteLayoutBoxes(arena);
            return true;
        }

        private static unsafe void WriteLayoutBoxes(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                ref readonly ElementNode node = ref arena.ActiveNodes[(int)i];
                if (i == 0)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 400f, 400f, 400f, 400f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.InputKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.CaptureKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 60f, 200f, 40f, 200f, 40f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.ScrollKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 120f, 200f, 100f, 200f, 400f);
                }
                else if (node.StableKey == 31u || (i > 0 && arena.ActiveNodes[(int)i - 1].StableKey == StatefulAppearanceTestRoot.ScrollKey))
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 120f, 200f, 400f, 200f, 400f);
                }
                else
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
                }
            }
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            cachedFrameGeneration = RenderCount + 1;
            return RenderFrame(arena);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return RenderFrame(arena, out cachedFrameGeneration);
        }

        public RaviaRenderStats RedrawCached()
        {
            CachedRedrawCount++;
            _ = _palette;
            return new RaviaRenderStats(1, 1, 0, 0);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            if (isBuiltInCpu)
            {
                stats = default;
                return false;
            }

            stats = RedrawCached();
            return true;
        }
    }
}
