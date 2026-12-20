namespace Ravia.Host;

internal static class MetalLayerPolicy
{
    // HideAll drops placement requests during isolation without reconfiguring the swapchain.
    // Keep the Metal layer in its configured alpha mode through presentation and input release.
    internal static bool ResolveAlpha(bool surfaceHidden, bool transparentSwapchain, bool placementRequestsAlpha) =>
        surfaceHidden ? transparentSwapchain : placementRequestsAlpha;
}
