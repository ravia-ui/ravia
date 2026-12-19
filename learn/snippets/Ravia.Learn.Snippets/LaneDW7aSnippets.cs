using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Testing;

namespace Ravia.Learn.Snippets.LaneDW7a;

public static class MacOsCpuPresentationExamples
{
    // #region m14-startup-selection-policy
    public static RaviaRendererSelectionResult SelectStartupBackendWithFallback(
        IRendererStartupProbe probe,
        RaviaRendererMode appRequestedMode)
    {
        RaviaRendererSelectionRequest request = RaviaRendererSelectionRequest.FromEnvironment(
            appRequestedMode,
            physicalWidth: 1920u,
            physicalHeight: 1240u,
            dpiScale: 2f);

        Span<RaviaRendererAttemptRecord> attempts =
            stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        RaviaRendererSelectionResult primary = RaviaRendererSelector.Select(
            probe,
            in request,
            attempts,
            out _);

        primary.ThrowIfFailed();

        // Secondary windows inherit the primary window's resolved backend without re-probing wgpu.
        RaviaRendererSelectionRequest secondaryRequest =
            RaviaRendererSelectionRequest.CreateForSecondaryWindow(in primary, 800u, 600u, dpiScale: 2f);
        return RaviaRendererSelector.Select(probe, in secondaryRequest, attempts, out _);
    }
    // #endregion m14-startup-selection-policy

    // #region m14-cpu-frame-renderer-loop
    public static FrameStepResult RenderDemandDrivenCpuFrame(
        IRaviaScene scene,
        ICpuPixelProducer producer,
        ICpuBitmapPresenter presenter,
        RaviaRendererInfo rendererInfo)
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var renderer = new CpuFrameRenderer(
            context,
            producer,
            presenter,
            rendererInfo,
            initialDpiScale: 2f);

        var controller = new FrameLoopController(
            scene,
            arena,
            renderer,
            ViewportMetrics.FromLogical(480f, 310f, 2f));
        controller.SetRenderCapabilities(RenderCapabilities.None);

        // Renders once on demand; subsequent clean StepIfDirty() calls return FrameStepKind.Idle.
        return controller.StepIfDirty();
    }
    // #endregion m14-cpu-frame-renderer-loop

    // #region m14-macos-cpu-bitmap-presenter
    public static int PresentSyntheticFrameOnDetachedMacOsLayer(uint width, uint height, float dpiScale)
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var producer = new SyntheticCpuPixelProducer(width, height, RaviaCpuPixelFormat.Bgra8Premul);
        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(width, height, dpiScale);

        FrameBuilder builder = arena.BeginFrame(width / dpiScale, height / dpiScale, dpiScale);
        _ = builder.OpenBox(Style.Default with { Width = Dimension.Px(width / dpiScale), Height = Dimension.Px(height / dpiScale) }, 1u, 1u);
        builder.CloseBox();

        ThemePalette dark = ThemePalettes.Dark;
        RaviaNativeException.ThrowIfFailed("RenderFrame", producer.RenderFrame(context, arena, in dark, out _));
        RaviaStatus leaseStatus = producer.AcquireFrameLease(out RaviaCpuPixelLease lease);
        using (lease)
        {
            RaviaNativeException.ThrowIfFailed("AcquireFrameLease", leaseStatus);
            RaviaCpuPixelBufferView view = lease.View;
            RaviaNativeException.ThrowIfFailed("Present", presenter.Present(in view, dpiScale));
        }

        return presenter.PresentCount;
    }
    // #endregion m14-macos-cpu-bitmap-presenter
}
