namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM16CompositePartsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneCM16CompositePartsTestsSupport
{
    // -------------------------------------------------------------------------
    // Helpers & Test Scenes
    // -------------------------------------------------------------------------

    internal static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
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

        throw new Xunit.Sdk.XunitException($"Node not found: ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
    }
}
