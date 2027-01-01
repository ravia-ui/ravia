using Ravia.Bridge;

namespace Ravia.Rendering.Tests;

/// <summary>Interactive-overlay surface used by the seam tests.</summary>
internal sealed class TestOverlaySurface : INativeHostSurface, INativeHostLayerSurface
{
    public nint NativeLayerHandle => 0;
    public NativeHostLayer Layer => NativeHostLayer.InteractiveOverlay;
    public nint NativeViewHandle => 0x5150;
    public ulong NodeKey { get; set; }
    public NativeHostPlacement LastPlacement { get; private set; }
    public int PlacementCount { get; private set; }

    public void OnAttached(nint parentContainerHandle)
    {
    }

    public void OnPlacementUpdated(in NativeHostPlacement placement)
    {
        LastPlacement = placement;
        PlacementCount++;
    }

    public void OnDetached()
    {
    }
}
