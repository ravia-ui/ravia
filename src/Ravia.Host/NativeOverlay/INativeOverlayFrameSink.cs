namespace Ravia.Host;

/// <summary>
/// Lane-D overlay seam implemented by platform <see cref="INativeHostBackend"/>s that host
/// <c>Ravia.Bridge.INativeHostLayerSurface</c> interactive overlays (e.g. <c>&lt;WebView&gt;</c>) above the GPU view.
/// </summary>
/// <remarks>
/// <para>
/// When <see cref="FrameLoopController.NativeOverlaySink"/> is set, the frame loop requests a transparent swapchain only
/// when <see cref="VisibleTrueUnderlayCount"/> is greater than zero (overlay-only pages stay opaque), always synchronizes
/// native hosts with <c>hostVisible: true</c>, and calls <see cref="OnNativeHostsSynced"/> once per full frame right after
/// the swapchain decision and before GPU submission.
/// </para>
/// <para>Both members run on the UI thread and must be allocation-free in steady state.</para>
/// </remarks>
public interface INativeOverlayFrameSink
{
    /// <summary>Number of currently visible native hosts that are <b>true underlays</b> (not interactive overlays).</summary>
    int VisibleTrueUnderlayCount { get; }

    /// <summary>
    /// Invoked after <c>NativeHostManager.SyncFromLayout</c> and the transparent-swapchain decision of the same frame.
    /// Implementations run the overlay occlusion scan over <paramref name="arena"/>, hide or show overlays accordingly,
    /// and hide every true underlay when <paramref name="transparentSwapchainActive"/> is <c>false</c>.
    /// </summary>
    /// <param name="arena">Post-layout frame arena of the current frame.</param>
    /// <param name="transparentSwapchainActive">Whether the swapchain is transparent after this frame's decision.</param>
    void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive);

    /// <summary>
    /// Invoked immediately after the GPU frame has been submitted and presented.
    /// Overlays that deferred hiding until their frozen occlusion snapshot was rendered to the GPU surface
    /// finalize hiding here so the native view is never hidden before the snapshot frame is submitted.
    /// </summary>
    void OnFramePresented()
    {
    }
}
