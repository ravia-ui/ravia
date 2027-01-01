using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW6aSystemMaterialEdrLowPowerTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW6aSystemMaterialEdrLowPowerTestsSupport
{
    internal sealed class FakeFrameRenderer : IFrameRenderer
    {
        public bool TransparentSwapchain { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
        }

        public void SetTheme(in ThemePalette palette)
        {
        }

        public unsafe bool ComputeLayoutOnly(FrameArena arena)
        {
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            FramePacket packet = arena.BuildPacket();
            LayoutBox* boxes = packet.LayoutBoxesOut;
            for (int i = 0; i < nodes.Length; i++)
            {
                float w = nodes[i].Style.Width.Unit == DimensionUnit.Pixels ? nodes[i].Style.Width.Value : arena.LogicalWidth;
                float h = nodes[i].Style.Height.Unit == DimensionUnit.Pixels ? nodes[i].Style.Height.Value : arena.LogicalHeight;
                boxes[i] = new LayoutBox(0f, 0f, w, h, w, h);
            }

            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _ = ComputeLayoutOnly(arena);
            return new RaviaRenderStats(1, (uint)arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);

        public bool SetTransparentSwapchain(bool enabled)
        {
            TransparentSwapchain = enabled;
            return true;
        }
    }
}
