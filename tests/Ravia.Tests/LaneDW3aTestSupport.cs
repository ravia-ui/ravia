using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Shared fixtures for the Lane D Wave 3a (WebView + interactive overlay seam) tests.</summary>
internal static class LaneDW3aTestSupport
{
    public static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Repository root (RaviaUi.slnx) not found.");
    }

    public static NativeHostPlacement Placement(
        float x,
        float y,
        float w,
        float h,
        float clipX = float.NaN,
        float clipY = float.NaN,
        float clipW = float.NaN,
        float clipH = float.NaN,
        bool visible = true) =>
        new(
            1u,
            visible,
            x,
            y,
            w,
            h,
            float.IsNaN(clipX) ? x : clipX,
            float.IsNaN(clipY) ? y : clipY,
            float.IsNaN(clipW) ? w : clipW,
            float.IsNaN(clipH) ? h : clipH,
            1f,
            new Corners(6f, 6f, 6f, 6f));
}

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

/// <summary>Headless renderer recording <c>SetTransparentSwapchain</c> requests (mirrors <c>VideoAndNativeHostTests</c>).</summary>
internal sealed class SwapchainTrackingRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless) : IFrameRenderer
{
    private readonly RaviaApp.HeadlessFrameRenderer _inner = new(ctx, headless, null);
    private bool _renderedAny;

    public bool TransparentSwapchainEnabled { get; private set; }
    public bool TransparentEnabledBeforeFirstRender { get; private set; }
    public int TransparentTrueRequests { get; private set; }
    public bool SupportTransparentSwapchain { get; set; } = true;

    public void Resize(uint physicalWidth, uint physicalHeight) => _inner.Resize(physicalWidth, physicalHeight);
    public void SetTheme(in ThemePalette palette) => _inner.SetTheme(in palette);
    public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        _renderedAny = true;
        return _inner.RenderFrame(arena, out cachedFrameGeneration);
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _renderedAny = true;
        return _inner.RenderFrame(arena, in palette, out cachedFrameGeneration);
    }

    public bool ComputeLayoutOnly(FrameArena arena) => _inner.ComputeLayoutOnly(arena);
    public RaviaRenderStats RedrawCached() => _inner.RedrawCached();
    public bool TryRedrawCached(out RaviaRenderStats stats) => _inner.TryRedrawCached(out stats);
    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
        _inner.TryRedrawCached(expectedFrameGeneration, out stats);
    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats) =>
        _inner.TryRedrawCached(expectedFrameGeneration, in palette, out stats);

    public bool SetTransparentSwapchain(bool enabled)
    {
        if (enabled)
        {
            TransparentTrueRequests++;
        }

        if (enabled && !SupportTransparentSwapchain)
        {
            return false;
        }

        TransparentSwapchainEnabled = enabled;
        if (enabled && !_renderedAny)
        {
            TransparentEnabledBeforeFirstRender = true;
        }

        return true;
    }
}
