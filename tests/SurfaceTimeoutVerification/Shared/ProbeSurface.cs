using Ravia.Bridge;

namespace Ravia.Verification.Timeout;

internal sealed partial class ProbeSurface : INativeHostSurface, INativeHostLayerSurface,
    INativeOverlayOcclusionListener, IDisposable
{
    private readonly ProbeState _state;
    private bool _attached, _disposed;
    internal bool Pending { get; set; }
    internal bool Occluded { get; private set; }
    internal NativeHostPlacement Placement { get; private set; }
    public bool IsOcclusionSnapshotPending => Pending && Occluded;
    public NativeHostLayer Layer { get; }
    public ulong NodeKey { get; set; }

    internal ProbeSurface(ProbeState state, NativeHostLayer layer)
    {
        _state = state;
        Layer = layer;
        CreateMarker();
    }

    private void Hit() => _state.NativeHits++;
    public void OnOcclusionChanged(bool occluded) => Occluded = occluded;
    public void OnAttached(nint parentContainerHandle) => _attached = true;
    public void OnPlacementUpdated(in NativeHostPlacement placement) => Placement = placement;

    public void OnDetached()
    {
        _attached = false;
        Placement = default;
        if (_disposed) ReleaseMarker();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_attached) ReleaseMarker();
    }
}
