using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class VideoZeroGcTests
{
    [Fact]
    public void SteadyState_VideoPlaybackTick_CachedRedraw_And_NativeHostSync_AllocateZeroGcBytes()
    {
        const uint W = 320;
        const uint H = 180;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        headless.SetVideoBudget(32UL * 1024 * 1024);

        var underlayBackend = new NoOpUnderlayBackend();
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());
        using var nativeHostManager = new NativeHostManager(underlayBackend);

        var controller = new VideoController();
        var comp = new ZeroGcVideoAndHostComponent(controller);
        var scene = new ComponentScene<ZeroGcVideoAndHostComponent>(comp);
        scene.AttachVideoManager(videoManager);
        scene.AttachNativeHostManager(nativeHostManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));

        // Warmup initial render + playback/full frames past tiered-JIT promotion so JIT and native buffers are steady-state.
        _ = loop.StepIfDirty();
        for (int i = 0; i < 32; i++)
        {
            _ = loop.TickAnimations(1f / 30f);
            _ = loop.StepIfDirty();
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        // Gate 1: 60 steady-state playing ticks + zero-relayout CachedVideoRedraw must allocate 0 B GC!
        long gcBeforeCached = GC.GetAllocatedBytesForCurrentThread();
        int cachedRedraws = 0;
        for (int i = 0; i < 60; i++)
        {
            _ = loop.TickAnimations(1f / 30f);
            FrameStepResult res = loop.StepIfDirty();
            if (res.Kind == FrameStepKind.CachedVideoRedraw)
            {
                cachedRedraws++;
            }
        }

        long gcDeltaCached = GC.GetAllocatedBytesForCurrentThread() - gcBeforeCached;
        Assert.Equal(0L, gcDeltaCached);
        Assert.True(cachedRedraws > 0, "Expected CachedVideoRedraw frames during steady-state playback.");

        // Gate 2: 30 full renders with <Video> + <NativeHost> reconciliation + SyncNativeHosts must allocate 0 B GC!
        long gcBeforeFull = GC.GetAllocatedBytesForCurrentThread();
        int fullCount = 0;
        for (int i = 0; i < 30; i++)
        {
            loop.MarkDirty();
            FrameStepResult res = loop.StepIfDirty();
            if (res.Kind == FrameStepKind.FullRender)
            {
                fullCount++;
            }
        }

        long gcDeltaFull = GC.GetAllocatedBytesForCurrentThread() - gcBeforeFull;
        Assert.Equal(30, fullCount);
        Assert.Equal(0L, gcDeltaFull);

        // Gate 3: 30 imperative VideoController.Seek calls + CachedVideoRedraw (scrubber drag hot path) allocate 0 B GC!
        long gcBeforeSeek = GC.GetAllocatedBytesForCurrentThread();
        int seekRedraws = 0;
        for (int i = 0; i < 30; i++)
        {
            controller.Seek((i + 1) * 0.25);
            FrameStepResult res = loop.StepIfDirty();
            if (res.Kind == FrameStepKind.CachedVideoRedraw)
            {
                seekRedraws++;
            }
        }

        long gcDeltaSeek = GC.GetAllocatedBytesForCurrentThread() - gcBeforeSeek;
        Assert.Equal(30, seekRedraws);
        Assert.Equal(0L, gcDeltaSeek);

        scene.AttachNativeHostManager(null);
        scene.AttachVideoManager(null);
    }

    private sealed class ZeroGcVideoAndHostComponent(VideoController controller) : RaviaComponent
    {
        private readonly ZeroGcSurface _surface = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
            };
            Style half = Style.Default with
            {
                Width = Dimension.Percent(50f),
                Height = Dimension.Percent(100f),
                ImageFit = ImageFit.Contain,
            };

            _ = b.OpenRow(in root);
            var props = new VideoProps(
                source: "synthetic://nv12",
                controller: controller,
                playing: true,
                muted: true,
                loop: true);
            _ = b.OpenVideo(in half, in props, selfId.Value, 1u);
            b.CloseVideo();
            _ = b.OpenNativeHost(in half, _surface, selfId.Value, 2u);
            b.CloseNativeHost();
            b.CloseRow();
        }

        private sealed class ZeroGcSurface : INativeHostSurface
        {
            public nint NativeLayerHandle => 0x7777;
        }
    }

    private sealed class NoOpUnderlayBackend : INativeHostBackend
    {
        public void SetUnderlayModeActive(bool active) { }
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) { }
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) { }
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) { }
    }
}
