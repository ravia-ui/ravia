namespace Ravia.Tests;

/// <summary>Classic underlay surface (DRM video / camera) used by the D10b tests.</summary>
internal sealed class TestUnderlaySurface(nint handle) : INativeHostSurface
{
    public nint NativeLayerHandle => handle;
    public NativeHostPlacement LastPlacement { get; private set; }

    public void OnAttached(nint parentContainerHandle)
    {
    }

    public void OnPlacementUpdated(in NativeHostPlacement placement) => LastPlacement = placement;

    public void OnDetached()
    {
    }
}
