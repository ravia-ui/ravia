using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW2AccessibilityV2AndPredictiveBackTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW2AccessibilityV2AndPredictiveBackTestsSupport
{
    internal static AccessibilityNode FindByLabel(AccessibilityTree tree, string label)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Label, label, StringComparison.Ordinal))
            {
                return tree.Nodes[i];
            }
        }

        throw new InvalidOperationException($"AccessibilityNode with label '{label}' not found.");
    }

    internal sealed class TestLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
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
