using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>
/// Recording backend that, like the real macOS/iOS/Android backends, separates interactive overlays from true
/// underlays, reports <see cref="VisibleTrueUnderlayCount"/> (D10b) and runs <see cref="NativeOverlayOcclusion"/> on sync.
/// </summary>
internal sealed class RecordingOverlayBackend : INativeHostBackend, INativeOverlayFrameSink
{
    private readonly Dictionary<uint, bool> _underlayVisible = [];
    private readonly OverlayOcclusionEntry[] _entries = new OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
    private readonly OverlayRect[] _blockers = new OverlayRect[NativeOverlayOcclusion.MaxBlockers];

    public int AttachCount { get; private set; }
    public int OverlayAttachCount { get; private set; }
    public int UpdateCount { get; private set; }
    public int DetachCount { get; private set; }
    public int SyncCount { get; private set; }
    public int PresentedCount { get; private set; }
    public Action? OnPresentedCallback { get; set; }
    public bool UnderlayModeActive { get; private set; }
    public bool LastTransparentActive { get; private set; }
    public bool TrueUnderlaysHidden { get; private set; }
    public int EntryCount { get; private set; }
    public int BlockerCount { get; private set; }
    public int RelevantBlockerMask { get; private set; }
    public bool ComputeOcclusion { get; set; } = true;

    public ReadOnlySpan<OverlayOcclusionEntry> Entries => _entries.AsSpan(0, EntryCount);

    public int VisibleTrueUnderlayCount
    {
        get
        {
            int count = 0;
            foreach (bool visible in _underlayVisible.Values)
            {
                if (visible)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public void SetUnderlayModeActive(bool active) => UnderlayModeActive = active;

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        AttachCount++;
        if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })
        {
            OverlayAttachCount++;
        }
        else
        {
            _underlayVisible[hostId] = false;
        }
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
    {
        UpdateCount++;
        if (surface is not INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })
        {
            _underlayVisible[hostId] = placement.IsVisible;
        }
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        DetachCount++;
        _ = _underlayVisible.Remove(hostId);
    }

    public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
    {
        SyncCount++;
        LastTransparentActive = transparentSwapchainActive;
        TrueUnderlaysHidden = !transparentSwapchainActive && _underlayVisible.Count > 0;
        if (ComputeOcclusion)
        {
            EntryCount = NativeOverlayOcclusion.Compute(arena, _entries, _blockers, out int blockers, out int mask);
            BlockerCount = blockers;
            RelevantBlockerMask = mask;
        }
    }

    public void OnFramePresented()
    {
        PresentedCount++;
        OnPresentedCallback?.Invoke();
    }
}
