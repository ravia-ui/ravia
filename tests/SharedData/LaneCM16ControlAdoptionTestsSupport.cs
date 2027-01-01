namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM16ControlAdoptionTests</c> cases, used by more than one suite.</summary>
internal static class LaneCM16ControlAdoptionTestsSupport
{
    internal const uint NumericRootKey = 0x4E55_4D52u;
    internal const uint NumericInputKey = 0x4E55_4D49u;
    internal const uint ChipBodyKey = 0x4348_5042u;
    internal const uint SearchInputKey = 0x5342_494Eu;
    internal const uint TagInputKey = 0x5447_494Eu;

    internal static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float w,
        float h,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(w, h, 1f, in snap, host, modality);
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

        throw new Xunit.Sdk.XunitException($"Node not found for ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
    }

    internal static int FindParentIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint c = nodes[i].FirstChildIndex;
            while (c != ElementNode.NoneIndex)
            {
                if (c == childIndex)
                {
                    return i;
                }

                c = nodes[(int)c].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent node not found for childIndex={childIndex}.");
    }

    internal static int FindFirstNodeOfComponent(FrameArena arena, uint componentId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"No nodes found for ComponentId={componentId}.");
    }
}
