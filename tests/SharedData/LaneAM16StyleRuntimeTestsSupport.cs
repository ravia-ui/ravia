namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneAM16StyleRuntimeTests</c> cases, used by more than one suite.</summary>
internal static class LaneAM16StyleRuntimeTestsSupport
{
    internal static void RenderOnce(ComponentHost host, FrameArena arena, ComponentId rootId, in InteractionSnapshot input)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in input, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }
}
