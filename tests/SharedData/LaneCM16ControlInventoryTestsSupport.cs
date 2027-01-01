namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM16ControlInventoryTests</c> cases, used by more than one suite.</summary>
internal static class LaneCM16ControlInventoryTestsSupport
{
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

    internal static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex)
    {
        return host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;
    }
}
