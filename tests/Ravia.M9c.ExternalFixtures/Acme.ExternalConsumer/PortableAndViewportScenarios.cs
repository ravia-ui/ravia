using Acme.Charts;
using Acme.Viewport;
using Ravia;
using Ravia.Bridge;
using Ravia.Host;

namespace Acme.ExternalConsumer;

internal static class PortableAndViewportScenarios
{
    private sealed class ChartsAndProbeRoot : RaviaComponent
    {
        public float[]? Series { get; set; }
        public float ChartWidth { get; set; } = 240f;
        public int FrameSeed { get; set; } = 1;
        public bool ShowProbe { get; set; } = true;
        public SparklineChart? Chart { get; private set; }
        public ViewportProbe? Probe { get; private set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(320f) });

            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out SparklineChart? chart, out ComponentId chartId))
            {
                chart = new SparklineChart();
                chartId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, chart);
            }

            Chart = chart;
            chart.Values = Series;
            chart.Width = ChartWidth;
            chart.Height = 64f;
            b.RenderChild(chart, chartId, paramsChanged: true);

            if (ShowProbe)
            {
                if (!b.TryGetChild(selfId, callSiteId: 2u, stableKey: 2u, out ViewportProbe? probe, out ComponentId probeId))
                {
                    probe = new ViewportProbe();
                    probeId = b.MountChild(selfId, callSiteId: 2u, stableKey: 2u, probe);
                }

                Probe = probe;
                probe.FrameSeed = FrameSeed;
                probe.Width = 160f;
                probe.Height = 96f;
                b.RenderChild(probe, probeId, paramsChanged: true);
            }

            b.CloseCol();
        }
    }

    public static void RunAll()
    {
        RunSparklineAndViewportGpuToCpuScenario();
        RunViewportMissingTextureHostFallback();
    }

    private static void RunSparklineAndViewportGpuToCpuScenario()
    {
        ChartsAndProbeRoot? root = null;
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseWindowTitle("PortableCharts + ViewportProbe")
            .UseRoot(_ =>
            {
                root = new ChartsAndProbeRoot();
                return root;
            })
            .BuildConfiguration();

        using var hostCtx = new ConsumerHostContext(601, osContext: null);
        using var extTex = new ExternalTextureHost(hostCtx.TryPostMainThreadAction);
        hostCtx.AttachExternalTextures(extTex);
        using var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

        IRaviaScene scene = ComponentSceneFactory.CreateDeferred(cfg);
        scene.AttachBridge(bridge);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        AssertEx.NotNull(root, "Portable/Viewport root mounted");

        using var arena = new FrameArena();
        var renderer = new StubFrameRenderer(RaviaRendererInfo.DefaultHardware);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = loop.SetRenderCapabilities(RenderCapabilities.AllGpu);

        // 1. SparklineChart handles null, empty, all-NaN, single-point, and large series without crashing (MF4).
        root.Series = null;
        _ = loop.StepIfDirty();
        AssertEx.NotNull(root.Chart, "SparklineChart mounted");
        AssertEx.True(root.Chart.LastEmittedCommandCount >= 2u, "Null series still draws card + baseline");

        root.Series = Array.Empty<float>();
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.True(root.Chart.LastEmittedCommandCount >= 2u, "Empty series draws safely");

        root.Series = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.Equal(0, root.Chart.LastPlottedSampleCount, "All-NaN series sanitizes to 0 samples");
        AssertEx.True(root.Chart.LastEmittedCommandCount >= 2u, "All-NaN series draws safely");

        root.Series = [42.5f];
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.Equal(1, root.Chart.LastPlottedSampleCount, "Single-point series plotted");

        float[] largeSeries = new float[128];
        for (int i = 0; i < largeSeries.Length; i++)
        {
            largeSeries[i] = MathF.Sin(i * 0.25f) * 50f + 50f;
        }

        root.Series = largeSeries;
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.True(root.Chart.LastPlottedSampleCount > 1, "128-point series strided & plotted");
        AssertEx.True(root.Chart.LastEmittedCommandCount > 10u, "SparklineChart emits canvas commands");

        // Narrow-width regression (Width = 9f and settled scope.Width = 6f must never throw from Math.Clamp).
        root.ChartWidth = 9f;
        renderer.SetLayoutWidth(9f);
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.True(root.Chart.LastEmittedCommandCount >= 3u, "Narrow 9pt SparklineChart renders cleanly");

        renderer.SetLayoutWidth(6f);
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.True(root.Chart.LastEmittedCommandCount >= 3u, "Sub-padding 6pt SparklineChart renders cleanly");

        root.ChartWidth = 240f;
        renderer.SetLayoutWidth(480f);
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        // Step one follow-up frame so <Canvas> settles its restored 480pt LayoutBox width.
        _ = loop.StepIfDirty();

        // 2. ViewportProbe under AllGpu: publishes strictly on FrameSeed change, 0 idle wakeups, 0 B GC (MF4 + MF5).
        AssertEx.NotNull(root.Probe, "ViewportProbe mounted");
        AssertEx.Equal(ViewportProbeRenderMode.GpuTexture, root.Probe.ActiveMode, "ViewportProbe active in GpuTexture mode");
        AssertEx.Equal(1, root.Probe.RegisterCount, "Registered 1 external texture");
        AssertEx.Equal(1, root.Probe.PublishCount, "Published exactly once for FrameSeed=1");
        AssertEx.True(root.Probe.ActiveTextureId.IsValid, "Active ExternalTextureId is valid");
        AssertEx.True(!loop.IsDirty, "Idle loop must NOT self-invalidate when FrameSeed is unchanged");

        // Warm, then 1,000 forced re-renders with unchanged FrameSeed -> PublishCount unchanged & 0 B GC.
        for (int i = 0; i < 4; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcBeforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcDeltaGpu = GC.GetAllocatedBytesForCurrentThread() - gcBeforeGpu;
        AssertEx.Equal(1, root.Probe.PublishCount, "No duplicate PublishRgba8 while FrameSeed is unchanged");
        AssertEx.Equal(0L, gcDeltaGpu, "SparklineChart + ViewportProbe (GPU mode) steady-state GC must be 0 B");
        AssertEx.True(!loop.IsDirty, "0 idle wakeups after GPU frames");

        // Updating FrameSeed publishes once, then settles back to idle.
        root.FrameSeed = 2;
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.Equal(2, root.Probe.PublishCount, "Incrementing FrameSeed publishes once");
        AssertEx.True(!loop.IsDirty, "Idle again after FrameSeed=2 publish");

        // 3. AllGpu -> RenderCapabilities.None (BuiltInCpu): unregisters texture, switches to CpuFallback, 0 idle wakeups, 0 B GC (MF4 + MF5).
        renderer.SetInfo(RaviaRendererInfo.DefaultBuiltInCpu);
        _ = loop.SetRenderCapabilities(RenderCapabilities.None);
        _ = loop.StepIfDirty();
        AssertEx.Equal(ViewportProbeRenderMode.CpuFallback, root.Probe.ActiveMode, "Degraded cleanly to CpuFallback");
        AssertEx.Equal(1, root.Probe.UnregisterCount, "Unregistered ExternalTextureId on AllGpu -> None transition");
        AssertEx.True(!root.Probe.ActiveTextureId.IsValid, "ActiveTextureId cleared on BuiltInCpu fallback");
        AssertEx.Equal(0UL, extTex.AllocatedStagingBytes, "Zero retained staging bytes after unregister");
        AssertEx.True(!loop.IsDirty, "0 idle wakeups in BuiltInCpu fallback");

        for (int i = 0; i < 4; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcBeforeCpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcDeltaCpu = GC.GetAllocatedBytesForCurrentThread() - gcBeforeCpu;
        AssertEx.Equal(0L, gcDeltaCpu, "SparklineChart + ViewportProbe (BuiltInCpu mode) steady-state GC must be 0 B");
        AssertEx.Equal(2, root.Probe.PublishCount, "Zero PublishRgba8 calls during BuiltInCpu fallback");

        // 4. Transition back to AllGpu and unmount -> OnUnmount unregisters texture cleanly (D-EXT-5).
        renderer.SetInfo(RaviaRendererInfo.DefaultHardware);
        _ = loop.SetRenderCapabilities(RenderCapabilities.AllGpu);
        _ = loop.StepIfDirty();
        AssertEx.Equal(ViewportProbeRenderMode.GpuTexture, root.Probe.ActiveMode, "Restored GpuTexture mode");
        AssertEx.Equal(2, root.Probe.RegisterCount, "Re-registered texture on GPU restore");

        root.ShowProbe = false;
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.Equal(2, root.Probe.UnregisterCount, "OnUnmount unregistered active texture");
        AssertEx.Equal(0UL, extTex.AllocatedStagingBytes, "Zero retained staging bytes after unmount");

        scene.UnmountScene();
        RaviaApp.DisposePluginsReverse(disposables);
    }

    private static void RunViewportMissingTextureHostFallback()
    {
        ChartsAndProbeRoot? root = null;
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseRoot(_ =>
            {
                root = new ChartsAndProbeRoot { Series = [1f, 3f, 2f, 5f] };
                return root;
            })
            .BuildConfiguration();

        using var bridge = new RaviaBridgeServices();
        // Intentionally leave IExternalTextureHost unregistered on bridge to verify graceful CpuFallback.
        IRaviaScene scene = ComponentSceneFactory.CreateDeferred(cfg);
        scene.AttachBridge(bridge);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        using var arena = new FrameArena();
        var loop = new FrameLoopController(scene, arena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = loop.SetRenderCapabilities(RenderCapabilities.AllGpu);
        _ = loop.StepIfDirty();

        AssertEx.NotNull(root!.Probe, "Probe mounted without IExternalTextureHost");
        AssertEx.Equal(ViewportProbeRenderMode.CpuFallback, root.Probe.ActiveMode, "Missing IExternalTextureHost falls back to CpuFallback");
        AssertEx.Equal(0, root.Probe.RegisterCount, "Zero texture registrations without IExternalTextureHost");
        AssertEx.True(!loop.IsDirty, "0 idle wakeups without IExternalTextureHost");

        scene.UnmountScene();
    }
}
