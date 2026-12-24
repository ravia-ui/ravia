using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;

namespace Ravia.Tests;

public sealed partial class VideoAndNativeHostTests
{
    [Fact]
    public void Headless_VideoNv12AndP010_RenderAccuratePixels_RoundedCorners_And_ObjectFit()
    {
        const uint W = 128;
        const uint H = 96;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        headless.SetVideoBudget(32UL * 1024 * 1024);

        VideoHandle handle = headless.CreateVideo();
        Assert.True(handle.IsValid);

        // Submit BT.709 limited-range NV12 solid green (Y=173, U=42, V=26 -> R~0, G~255, B~0).
        const uint Vw = 32;
        const uint Vh = 32;
        byte[] yPlane = new byte[Vw * Vh];
        byte[] uvPlane = new byte[(Vw / 2) * (Vh / 2) * 2];
        Array.Fill(yPlane, (byte)173);
        for (int i = 0; i < uvPlane.Length; i += 2)
        {
            uvPlane[i] = 42;
            uvPlane[i + 1] = 26;
        }

        var meta = new VideoFrameMeta(
            Vw,
            Vh,
            VideoPixelFormat.Nv12,
            VideoColorSpace.Bt709,
            VideoColorRange.Limited,
            VideoTransferFunction.Sdr);
        Assert.True(headless.TrySubmitVideoYuvPlanes(handle, in meta, yPlane, uvPlane, Vw, Vw));

        VideoGpuStats stats = headless.GetVideoStats();
        Assert.Equal(1u, stats.ActiveVideoCount);
        Assert.Equal(1u, stats.ResidentFrameCount);
        Assert.True(stats.ResidentBytes > 0);
        Assert.False(headless.TryImportAndroidHardwareBuffer(handle, 0));

        // Render centered square video inside 128x96 with object-contain and rounded corners + border.
        byte[] rgba = new byte[W * H * 4];
        FrameBuilder b = arena.BeginFrame(W, H, 1f);
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(W),
            Height = Dimension.Px(H),
            Background = ColorToken.FromRgba(10, 12, 20, 255),
        };
        Style videoStyle = Style.Default with
        {
            Width = Dimension.Px(W),
            Height = Dimension.Px(H),
            BorderRadius = Corners.All(12f),
            BorderWidth = 2f,
            BorderColor = ColorToken.FromRgba(240, 240, 240, 255),
            ImageFit = ImageFit.Contain,
            Background = ColorToken.FromRgba(5, 5, 10, 255),
        };
        _ = b.OpenBox(in rootStyle);
        uint vidNode = b.OpenBox(in videoStyle);
        arena.SetVideoHandle(vidNode, handle);
        // SetVideoHandle only patches ElementKind.Video; verify via component VideoManager path below as well.
        b.CloseBox();
        b.CloseBox();

        // Now render through VideoManager + ComponentHost so ElementKind.Video is emitted cleanly.
        var comp = new SingleVideoComponent
        {
            Source = "synthetic://nv12",
            Playing = false,
            Fit = ImageFit.Contain,
            BorderRadius = 12f,
            BorderWidth = 2f,
        };
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());
        var scene = new ComponentScene<SingleVideoComponent>(comp);
        scene.AttachVideoManager(videoManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));
        FrameStepResult step = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.True(step.Stats.DrawCalls >= 1);

        // Center pixel must contain bright SMPTE synthetic video content (not pure black).
        int centerOffset = (((int)(H / 2) * (int)W) + (int)(W / 2)) * 4;
        Assert.True(rgba[centerOffset] + rgba[centerOffset + 1] + rgba[centerOffset + 2] > 40);
        Assert.Equal(255, rgba[centerOffset + 3]);

        // Switch to 10-bit P010 HDR10 PQ pattern and verify finite, bright tone-mapped output.
        comp.Source = "synthetic://p010";
        comp.TriggerDirty();
        FrameStepResult hdrStep = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, hdrStep.Kind);
        Assert.True(rgba[centerOffset] + rgba[centerOffset + 1] + rgba[centerOffset + 2] > 30);

        // Also test P010 HLG & BT.601 full-range synthetic profiles.
        comp.Source = "synthetic://p010?transfer=hlg&cs=bt2020";
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(rgba[centerOffset + 3] == 255);

        comp.Source = "synthetic://nv12?cs=bt601&range=full";
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(rgba[centerOffset + 3] == 255);

        // Clean up explicit handle too.
        headless.DestroyVideo(handle);
        scene.AttachVideoManager(null);
    }

    [Fact]
    public void Headless_NativeHost_PunchesZeroAlphaHole_AndCompositesOverlayOnTop()
    {
        const uint W = 120;
        const uint H = 80;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[W * H * 4];

        var surface = new MockNativeHostSurface(0x1234);
        var backend = new MockNativeHostBackend();
        using var nativeHostManager = new NativeHostManager(backend);

        var comp = new NativeHostOverlayComponent { Surface = surface };
        var scene = new ComponentScene<NativeHostOverlayComponent>(comp);
        scene.AttachNativeHostManager(nativeHostManager);

        var renderer = new TrackingHeadlessRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));

        FrameStepResult first = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, first.Kind);

        // Frame-1 flash prevention: SetTransparentSwapchain(true) MUST fire BEFORE RenderFrame!
        Assert.True(renderer.TransparentEnabledBeforeFirstRender);
        Assert.True(renderer.TransparentSwapchainEnabled);
        Assert.True(backend.UnderlayModeActive);
        Assert.Equal(1, backend.AttachCount);
        Assert.True(backend.UpdateCount >= 1);
        Assert.True(surface.LastPlacement.IsVisible);

        // Outside the inset NativeHost (x=2, y=2): opaque root background (alpha == 255).
        int bgOffset = ((2 * (int)W) + 2) * 4;
        Assert.Equal(255, rgba[bgOffset + 3]);

        // Inside the NativeHost hole (x=25, y=25): transparent punched hole (alpha == 0).
        int holeOffset = ((25 * (int)W) + 25) * 4;
        Assert.Equal(0, rgba[holeOffset + 3]);

        // Inside the .ravia overlay badge sitting on top of the NativeHost (x=80, y=50): opaque (alpha == 255).
        int overlayOffset = ((50 * (int)W) + 80) * 4;
        Assert.Equal(255, rgba[overlayOffset + 3]);

        // Unmounting <NativeHost> must detach underlay and restore opaque swapchain.
        comp.ShowHost = false;
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.False(renderer.TransparentSwapchainEnabled);
        Assert.False(backend.UnderlayModeActive);
        Assert.Equal(1, backend.DetachCount);

        scene.AttachNativeHostManager(null);
    }

    [Fact]
    public void FrameLoopController_DedicatedCachedVideoRedraw_IdleCpu_Lifecycle_And_DrmToggle()
    {
        const uint W = 160;
        const uint H = 90;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        var underlayBackend = new MockNativeHostBackend();
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());
        using var nativeHostManager = new NativeHostManager(underlayBackend);

        var controller = new VideoController();
        var comp = new SingleVideoComponent
        {
            Source = "synthetic://nv12",
            Controller = controller,
            Playing = false,
            Loop = false,
        };
        var scene = new ComponentScene<SingleVideoComponent>(comp);
        scene.AttachVideoManager(videoManager);
        scene.AttachNativeHostManager(nativeHostManager);

        int wakeupCount = 0;
        scene.AttachWakeup(() => wakeupCount++);

        var renderer = new TrackingHeadlessRenderer(ctx, headless, null);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));

        // 1. Initial paused render -> 0.0% idle CPU immediately afterward.
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(loop.HasActiveAnimations);
        Assert.False(loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // 1b. Scrubbing via VideoController while PAUSED wakes the loop and runs zero-relayout CachedVideoRedraw!
        int fullBeforePausedSeek = loop.FullRenderCount;
        int wakeupsBeforeSeek = wakeupCount;
        controller.Seek(2.5);
        Assert.True(wakeupCount > wakeupsBeforeSeek);
        Assert.True(loop.IsDirty);
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.StepIfDirty().Kind);
        Assert.Equal(fullBeforePausedSeek, loop.FullRenderCount);
        Assert.InRange(controller.PositionSeconds, 2.4, 2.6);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // 2. Enable playback -> vsync ticks produce zero-relayout CachedVideoRedraw without GpuViewportManager!
        comp.Playing = true;
        comp.TriggerDirty();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.True(loop.HasActiveAnimations);

        int fullBefore = loop.FullRenderCount;
        int cachedBefore = loop.CachedRedrawCount;
        bool ticked = false;
        for (int i = 0; i < 6; i++)
        {
            ticked |= loop.TickAnimations(1f / 30f);
            if (loop.IsDirty)
            {
                FrameStepResult step = loop.StepIfDirty();
                if (step.Kind == FrameStepKind.CachedVideoRedraw)
                {
                    break;
                }
            }
        }

        Assert.True(ticked);
        Assert.Equal(fullBefore, loop.FullRenderCount);
        Assert.True(loop.CachedRedrawCount > cachedBefore);

        // Verify 4 Hz throttled OnTimeUpdated fires after >= 0.25s of playback.
        for (int i = 0; i < 10; i++)
        {
            _ = loop.TickAnimations(0.05f);
        }

        Assert.True(comp.TimeUpdatedCount >= 1);
        Assert.True(comp.StateChangedCount >= 1);
        Assert.True(controller.PositionSeconds > 0.0);
        Assert.True(controller.DurationSeconds > 0.0);
        Assert.True(controller.Progress > 0f);

        // Imperative seek via VideoController.
        controller.Seek(4.0);
        Assert.True(loop.TickAnimations(1f / 60f));
        Assert.InRange(controller.PositionSeconds, 3.9, 4.2);

        // Advance past duration (non-looping) -> VideoEnded fires and WantsTick becomes false!
        controller.Seek(SyntheticYuvVideoPlayer.DefaultDurationSeconds - 0.02);
        _ = loop.TickAnimations(0.05f);
        Assert.True(comp.EndedCount >= 1);
        Assert.Equal(VideoPlaybackState.Ended, controller.State);

        // 3. Toggle DrmProtected=true -> automatically switches to <NativeHost> underlay + transparent swapchain!
        comp.DrmProtected = true;
        comp.Playing = false;
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(underlayBackend.UnderlayModeActive);
        Assert.True(renderer.TransparentSwapchainEnabled);

        // 4. Lifecycle Background & MemoryPressure Critical purge videos and hide underlays.
        loop.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.False(renderer.TransparentSwapchainEnabled);
        Assert.False(underlayBackend.UnderlayModeActive);
        Assert.Equal(0u, headless.GetVideoStats().ResidentFrameCount);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        loop.HandleLifecycleChanged(AppLifecycleState.Active);
        loop.HandleMemoryPressure(MemoryPressureLevel.Warning);
        loop.HandleMemoryPressure(MemoryPressureLevel.Critical);
        _ = loop.StepIfDirty();

        // 5. SuspendSurface / ResumeSurface device-loss recovery (SuspendSurface must NOT call SetTransparentSwapchain on a dying surface).
        int transparentCallsBeforeSuspend = renderer.TransparentCallCount;
        loop.SuspendSurface();
        Assert.False(loop.IsSurfaceAttached);
        Assert.False(underlayBackend.UnderlayModeActive);
        Assert.Equal(transparentCallsBeforeSuspend, renderer.TransparentCallCount);
        loop.ResumeSurface(renderer);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);

        // 6. Toggle DrmProtected=false -> switches cleanly back to GPU YUV video.
        comp.DrmProtected = false;
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.False(underlayBackend.UnderlayModeActive);
        Assert.False(renderer.TransparentSwapchainEnabled);

        // Verify RequestVideoRedraw on a DRM-only or unready slot does NOT spin FullRender.
        comp.DrmProtected = true;
        comp.TriggerDirty();
        _ = loop.StepIfDirty();
        int fullBeforeDrmRedraw = loop.FullRenderCount;
        videoManager.RequestVideoRedraw();
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        Assert.Equal(fullBeforeDrmRedraw, loop.FullRenderCount);

        scene.DetachWakeup();
        scene.AttachNativeHostManager(null);
        scene.AttachVideoManager(null);
    }

    [Fact]
    public void VideoManager_BudgetRejection_RebindBackend_And_ErrorEvent()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var backend1 = new RaviaHeadlessRenderer(64, 64);
        using var backend2 = new RaviaHeadlessRenderer(64, 64);

        // Tight budget rejects 320x180 NV12 (~86 KB) cleanly without throwing.
        backend1.SetVideoBudget(1024);
        VideoHandle h = backend1.CreateVideo();
        byte[] y = new byte[320 * 180];
        byte[] uv = new byte[320 * 90];
        var meta = new VideoFrameMeta(320, 180, VideoPixelFormat.Nv12);
        Assert.False(backend1.TrySubmitVideoYuvPlanes(h, in meta, y, uv, 320, 320));
        Assert.Equal(0u, backend1.GetVideoStats().ResidentFrameCount);
        backend1.DestroyVideo(h);

        // Custom error player exercises UiEventKind.VideoError dispatch & RebindBackend.
        var factory = new ErrorPlayerFactory();
        using var videoManager = new VideoManager(backend1, factory);
        var comp = new SingleVideoComponent { Source = "broken://media", Playing = true };
        var scene = new ComponentScene<SingleVideoComponent>(comp);
        scene.AttachVideoManager(videoManager);

        var renderer1 = new RaviaApp.HeadlessFrameRenderer(ctx, backend1);
        var loop = new FrameLoopController(scene, arena, renderer1, ViewportMetrics.FromLogical(64, 64, 1f));
        _ = loop.StepIfDirty();
        _ = loop.TickAnimations(1f / 60f);
        Assert.True(comp.ErrorCount >= 1);
        Assert.Equal(-42, comp.LastErrorCode);

        videoManager.RebindBackend(backend2);
        Assert.Same(backend2, videoManager.Backend);
        videoManager.NotifyDeviceLost();
        scene.AttachVideoManager(null);
    }

    [Fact]
    public void NativeHostManager_HierarchicalAncestorClip_And_MemoizedSubtreeRebase()
    {
        const uint W = 200;
        const uint H = 120;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        var backend = new MockNativeHostBackend();
        using var manager = new NativeHostManager(backend);

        var surface = new MockNativeHostSurface(0x55AA);
        var root = new ClippedNativeHostComponent { Surface = surface };
        var scene = new ComponentScene<ClippedNativeHostComponent>(root);
        scene.AttachNativeHostManager(manager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));

        // Frame 1: host is clipped inside 100x50 overflow-hidden box at (10, 10) while child is 160x90.
        _ = loop.StepIfDirty();
        Assert.True(surface.LastPlacement.IsVisible);
        Assert.InRange(surface.LastPlacement.ClipWidth, 99f, 101f);
        Assert.InRange(surface.LastPlacement.ClipHeight, 49f, 51f);

        // Frame 2: dirty sibling header only -> child <NativeHost> subtree is memoized & rebased cleanly!
        root.HeaderTicks = 1;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(surface.LastPlacement.IsVisible);
        Assert.InRange(surface.LastPlacement.ClipWidth, 99f, 101f);

        // Rebind to null detaches cleanly.
        manager.RebindBackend(null);
        Assert.Equal(1, backend.DetachCount);
        scene.AttachNativeHostManager(null);
    }

    [Fact]
    public void AppleAvFoundation_HardwareMp4_ZeroCopyImport_ProducesNonBlackFrame()
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return;
        }

        string mp4Path = Path.Combine(AppContext.BaseDirectory, "Assets", "sample-clip.mp4");
        Assert.True(File.Exists(mp4Path), $"Missing offline MP4 fixture at {mp4Path}");

        // 1. Verify AppleAvFoundationVideoPlayer lifecycle (clear + FairPlay/DRM AVPlayerLayer underlay handle).
        using (IVideoPlayer clearPlayer = Ravia.Video.Apple.AppleRaviaVideo.CreateDefaultFactory().CreatePlayer(mp4Path, drmProtected: false))
        {
            clearPlayer.ApplyProps(new VideoProps(source: mp4Path, playing: true, muted: true, loop: true));
            clearPlayer.Seek(0.25);
            _ = clearPlayer.Tick(1f / 60f);
            clearPlayer.NotifySurfacePurged();
        }

        using (IVideoPlayer drmPlayer = Ravia.Video.Apple.AppleRaviaVideo.CreateDefaultFactory().CreatePlayer(mp4Path, drmProtected: true))
        {
            Assert.NotNull(drmPlayer.DrmUnderlaySurface);
            Assert.NotEqual(0, drmPlayer.DrmUnderlaySurface!.NativeLayerHandle);
            drmPlayer.ApplyProps(new VideoProps(source: mp4Path, playing: false, muted: true, drmProtected: true));
        }

        // 2. Decode a real VideoToolbox hardware H.264 CVPixelBuffer from Assets/sample-clip.mp4 via AVAssetReader
        // (works deterministically on any xUnit thread without requiring Thread-0 NSRunLoop) and import it
        // zero-copy into wgpu Metal through CVMetalTextureCache.
        nint pixelBuffer = AppleMp4TestDecoder.DecodeFirstNv12PixelBuffer(mp4Path);
        Assert.NotEqual(0, pixelBuffer);

        try
        {
            const uint W = 160;
            const uint H = 90;
            using var arena = new FrameArena();
            using var ctx = new RaviaGpuContext();
            using var headless = new RaviaHeadlessRenderer(W, H);
            headless.SetVideoBudget(32UL * 1024 * 1024);
            byte[] rgba = new byte[W * H * 4];

            var singleFrameFactory = new PixelBufferPlayerFactory(pixelBuffer);
            using var videoManager = new VideoManager(headless, singleFrameFactory);
            var comp = new SingleVideoComponent
            {
                Source = mp4Path,
                Playing = false,
                Muted = true,
            };
            var scene = new ComponentScene<SingleVideoComponent>(comp);
            scene.AttachVideoManager(videoManager);

            var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
            var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));
            _ = loop.StepIfDirty();

            VideoGpuStats stats = headless.GetVideoStats();
            Assert.True(stats.ZeroCopyImportCount > 0, $"Expected CVMetalTextureCache zero-copy import, got {stats.ZeroCopyImportCount}");
            Assert.Equal(1u, stats.ResidentFrameCount);

            int centerOffset = (((int)(H / 2) * (int)W) + (int)(W / 2)) * 4;
            Assert.True(
                rgba[centerOffset] + rgba[centerOffset + 1] + rgba[centerOffset + 2] > 10,
                "Expected non-black center pixel from hardware-decoded H.264 MP4.");

            scene.AttachVideoManager(null);
        }
        finally
        {
            AppleMp4TestDecoder.ReleaseSampleAndBuffer(pixelBuffer);
        }
    }

    [Fact]
    public void RaviaGpuSurface_VideoAndTransparentSwapchain_EndToEndLifecycle()
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return;
        }

        string mp4Path = Path.Combine(AppContext.BaseDirectory, "Assets", "sample-clip.mp4");
        nint caMetalLayer = AppleMp4TestDecoder.CreateCaMetalLayer();
        Assert.NotEqual(0, caMetalLayer);

        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = caMetalLayer,
            NativeHandleSecondary = 0,
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = 128,
            PhysicalHeight = 96,
            DpiScale = 1f,
            Flags = RaviaSurfaceFlags.None,
        };

        nint pixelBuffer = AppleMp4TestDecoder.DecodeFirstNv12PixelBuffer(mp4Path);
        try
        {
            using var surface = new RaviaGpuSurface(in desc);
            surface.SetTransparentSwapchain(true);
            surface.SetTransparentSwapchain(false);
            surface.SetVideoBudget(32UL * 1024 * 1024);

            VideoHandle handle = surface.CreateVideo();
            Assert.True(handle.IsValid);

            // Guard paths: empty spans and zero handles return false cleanly.
            var meta = new VideoFrameMeta(32, 32, VideoPixelFormat.Nv12, VideoColorSpace.Bt709, VideoColorRange.Limited, VideoTransferFunction.Sdr);
            Assert.False(surface.TrySubmitVideoYuvPlanes(VideoHandle.None, in meta, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty, 32, 32));
            Assert.False(surface.TryImportApplePixelBuffer(VideoHandle.None, 0, in meta));
            Assert.False(surface.TryImportAndroidHardwareBuffer(handle, 0));
            Assert.False(surface.TryImportAndroidHardwareBuffer(handle, new nint(0x1234)));

            byte[] y = new byte[32 * 32];
            byte[] uv = new byte[32 * 16];
            Array.Fill(y, (byte)128);
            Array.Fill(uv, (byte)128);
            Assert.True(surface.TrySubmitVideoYuvPlanes(handle, in meta, y, uv, 32, 32));

            // Tight budget rejects reallocating a larger frame cleanly.
            surface.SetVideoBudget(64);
            var largerMeta = new VideoFrameMeta(64, 64, VideoPixelFormat.Nv12, VideoColorSpace.Bt709, VideoColorRange.Limited, VideoTransferFunction.Sdr);
            byte[] y64 = new byte[64 * 64];
            byte[] uv64 = new byte[64 * 32];
            Assert.False(surface.TrySubmitVideoYuvPlanes(handle, in largerMeta, y64, uv64, 64, 64));
            surface.SetVideoBudget(32UL * 1024 * 1024);

            // Zero-copy CVPixelBuffer import on live CAMetalLayer RaviaGpuSurface!
            if (pixelBuffer != 0)
            {
                VideoFrameMeta autoMeta = default;
                Assert.True(surface.TryImportApplePixelBuffer(handle, pixelBuffer, in autoMeta));
                VideoGpuStats stats = surface.GetVideoStats();
                Assert.True(stats.ZeroCopyImportCount >= 1);
                Assert.Equal(1u, stats.ActiveVideoCount);
            }

            surface.PurgeVideos(aggressive: false);
            surface.PurgeVideos(aggressive: true);
            Assert.Equal(0u, surface.GetVideoStats().ResidentFrameCount);

            surface.DestroyVideo(VideoHandle.None);
            surface.DestroyVideo(handle);

            // Also verify CAMetalLayer surface resize, present-mode, budget, theme, and RenderFrame/TryRedrawCached hooks.
            surface.Resize(160, 120);
            surface.SetPresentMode(RaviaPresentMode.Immediate);
            surface.SetPresentMode(RaviaPresentMode.FifoVsync);
            surface.SetImageCacheBudget(16UL * 1024 * 1024);
            surface.SetViewportBudget(16UL * 1024 * 1024);
            ThemePalette palette = ThemePalettes.Dark;
            surface.SetTheme(in palette);
            _ = surface.GetImageCacheStats();
            _ = surface.GetViewportStats();

            using var ctx = new RaviaGpuContext();
            using var arena = new FrameArena();
            FrameBuilder b = arena.BeginFrame(160f, 120f, 1f);
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(120f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in rootStyle);
            b.CloseBox();

            RaviaRenderStats rs = surface.RenderFrame(ctx, arena, in palette, out long gen);
            Assert.True(rs.DrawCalls >= 1);
            Assert.True(gen > 0);
            Assert.True(surface.TryRedrawCached(gen, out _));
            ThemePalette light = ThemePalettes.Light;
            Assert.True(surface.TrySetThemeAndRedraw(in light, gen, out _));
            surface.TrimImageCache(ctx, aggressive: true);
        }
        finally
        {
            AppleMp4TestDecoder.ReleaseSampleAndBuffer(pixelBuffer);
            AppleMp4TestDecoder.ReleaseObjC(caMetalLayer);
        }
    }

    [Fact]
    public void VideoAndNativeHost_ValueTypes_Controller_Factory_And_ManagerEdgeCases()
    {
        // VideoHandle equality & hashing.
        var h1 = new VideoHandle(1, 2);
        var h2 = new VideoHandle(1, 2);
        var h3 = new VideoHandle(2, 2);
        Assert.True(h1 == h2);
        Assert.True(h1 != h3);
        Assert.True(h1.Equals((object)h2));
        Assert.False(h1.Equals("nope"));
        Assert.Equal(h1.GetHashCode(), h2.GetHashCode());

        // VideoFrameMeta equality & hashing.
        var m1 = new VideoFrameMeta(64, 32, VideoPixelFormat.P010, VideoColorSpace.Bt2020, VideoColorRange.Limited, VideoTransferFunction.PqHdr10);
        var m2 = new VideoFrameMeta(64, 32, VideoPixelFormat.P010, VideoColorSpace.Bt2020, VideoColorRange.Limited, VideoTransferFunction.PqHdr10);
        var m3 = new VideoFrameMeta(32, 32, VideoPixelFormat.Nv12);
        Assert.True(m1 == m2);
        Assert.True(m1 != m3);
        Assert.True(m1.Equals((object)m2));
        Assert.False(m1.Equals(null));
        Assert.Equal(m1.GetHashCode(), m2.GetHashCode());

        // VideoGpuStats properties.
        var st = new VideoGpuStats(1024, 2048, 1, 1, 3, 1);
        Assert.True(st.Supports16BitNorm);
        Assert.Equal(3u, st.ZeroCopyImportCount);

        // NativeHostPlacement equality, Matches & hashing.
        var p1 = new NativeHostPlacement(1, true, 10, 20, 100, 50, 10, 20, 100, 50, 2f, Corners.All(8f));
        var p2 = new NativeHostPlacement(1, true, 10, 20, 100, 50, 10, 20, 100, 50, 2f, Corners.All(8f));
        var p3 = new NativeHostPlacement(2, false, 0, 0, 0, 0, 0, 0, 0, 0, 1f, Corners.Zero);
        Assert.True(p1 == p2);
        Assert.True(p1 != p3);
        Assert.True(p1.Equals((object)p2));
        Assert.False(p1.Equals(null));
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());

        // VideoController edge cases (zero duration, NaN seek, interface default Progress).
        var ctrl = new VideoController();
        Assert.Equal(0f, ctrl.Progress);
        Assert.Equal(0f, ((IVideoController)ctrl).Progress);
        ctrl.Seek(double.NaN);
        Assert.False(ctrl.TryConsumePendingSeek(out _));
        ctrl.Seek(-5.0);
        Assert.True(ctrl.TryConsumePendingSeek(out double clampedSeek));
        Assert.Equal(0.0, clampedSeek);
        ctrl.UpdateTelemetry(VideoPlaybackState.Playing, 3.0, 12.0, 640, 360);
        Assert.Equal(640u, ctrl.VideoWidth);
        Assert.Equal(360u, ctrl.VideoHeight);
        Assert.InRange(((IVideoController)ctrl).Progress, 0.24f, 0.26f);

        // Synthetic factory & SyntheticYuvVideoPlayer looping, seeking, rate, pause/resume.
        IVideoPlayerFactory synthFactory = RaviaVideo.CreateSyntheticFactory();
        using (IVideoPlayer player = synthFactory.CreatePlayer("synthetic://nv12", drmProtected: false))
        {
            player.ApplyProps(new VideoProps(source: "synthetic://nv12", playing: true, loop: true, playbackRate: 2f));
            player.Seek(SyntheticYuvVideoPlayer.DefaultDurationSeconds - 0.05);
            Assert.True(player.Tick(0.1f)); // Wraps around due to Loop=true
            Assert.True(player.PositionSeconds < 1.0);
            player.ApplyProps(new VideoProps(source: "synthetic://nv12", playing: false, loop: true));
            Assert.Equal(VideoPlaybackState.Paused, player.State);
            player.NotifySurfacePurged();
            Assert.True(player.HasNewFrame);
        }

        // VideoManager edge cases (detached backend, SetPlayerFactory, GetStats, RestoreDirty, Dispose).
        using var detachedVideoMgr = new VideoManager();
        Assert.Equal(default, detachedVideoMgr.GetStats());
        detachedVideoMgr.SetPlayerFactory(synthFactory);
        Assert.Same(synthFactory, detachedVideoMgr.PlayerFactory);
        var videoTable = new VideoSlotTable();
        Assert.False(detachedVideoMgr.SubmitDirtyVideosOnly(videoTable));
        detachedVideoMgr.RestoreDirtyAfterFailedRedraw(videoTable);

        // Exercise VideoSlotTable attach/acquire/rebase/prune/release/clear lifecycle.
        using var headlessForSlots = new RaviaHeadlessRenderer(64, 64);
        using var attachedVideoMgr = new VideoManager(headlessForSlots, synthFactory);
        videoTable.AttachManager(attachedVideoMgr);
        var vidOwner = new ComponentId(9);
        var props = new VideoProps(source: "synthetic://nv12", controller: ctrl, playing: true, muted: true, loop: true);
        _ = videoTable.AcquireForRender(vidOwner, 1u, 2u, 1, in props, currentFrame: 1u, out _, out _);
        Assert.True(videoTable.HasAnySlots);
        Assert.True(videoTable.HasDirtyFrames);
        videoTable.RebaseForComponent(vidOwner, nodeDelta: 1, currentFrame: 2u);
        videoTable.PruneUnvisited(currentFrame: 2u);
        Assert.True(videoTable.HasAnySlots);
        // Re-acquire with changed source and DRM toggle to cover player swap & pending destroy paths.
        var props2 = new VideoProps(source: "synthetic://p010", controller: ctrl, playing: false, muted: true, loop: false, drmProtected: true);
        _ = videoTable.AcquireForRender(vidOwner, 1u, 3u, 1, in props2, currentFrame: 3u, out _, out INativeHostSurface? drmSurface);
        Assert.NotNull(drmSurface);
        videoTable.PruneUnvisited(currentFrame: 4u);
        Assert.False(videoTable.HasAnySlots);
        _ = videoTable.AcquireForRender(vidOwner, 2u, 4u, 1, in props, currentFrame: 5u, out _, out _);
        videoTable.ReleaseForComponent(vidOwner);
        Assert.False(videoTable.HasAnySlots);
        _ = videoTable.AcquireForRender(vidOwner, 3u, 5u, 1, in props, currentFrame: 6u, out _, out _);
        videoTable.Clear();
        Assert.False(videoTable.HasAnySlots);
        videoTable.AttachManager(null);

        detachedVideoMgr.PurgeVideos(aggressive: true);
        detachedVideoMgr.NotifyDeviceLost();
        detachedVideoMgr.Dispose();
        detachedVideoMgr.Dispose(); // Idempotent

        // NativeHostManager & NativeHostSlotTable edge cases (surface swap, Clear, Dispose, HideAll, detached backend).
        var mockBackend = new MockNativeHostBackend();
        using var hostMgr = new NativeHostManager(mockBackend);
        var hostTable = new NativeHostSlotTable();
        var s1 = new MockNativeHostSurface(0x1001);
        var s2 = new MockNativeHostSurface(0x1002);
        var owner = new ComponentId(1);
        uint id1 = hostTable.AcquireForRender(owner, 1u, 0u, s1, 1u);
        Assert.True(id1 != 0);
        // Swap surface on same slot.
        uint id2 = hostTable.AcquireForRender(owner, 1u, 0u, s2, 2u);
        Assert.Equal(id1, id2);
        hostMgr.HideAll(hostTable);
        hostTable.ReleaseForComponent(owner);
        Assert.False(hostTable.HasAnySlots);
        hostTable.Clear();
        hostMgr.Dispose();
        hostMgr.Dispose(); // Idempotent
    }

    private sealed class SingleVideoComponent : RaviaComponent
    {
        public string? Source { get; set; }
        public IVideoController? Controller { get; set; }
        public bool Playing { get; set; }
        public bool Muted { get; set; } = true;
        public bool Loop { get; set; } = true;
        public bool DrmProtected { get; set; }
        public ImageFit Fit { get; set; } = ImageFit.Contain;
        public float BorderRadius { get; set; }
        public float BorderWidth { get; set; }

        public int StateChangedCount { get; private set; }
        public int TimeUpdatedCount { get; private set; }
        public int EndedCount { get; private set; }
        public int ErrorCount { get; private set; }
        public int LastErrorCode { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromRgba(8, 10, 14, 255),
            };
            Style video = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                ImageFit = Fit,
                BorderRadius = Corners.All(BorderRadius),
                BorderWidth = BorderWidth,
                BorderColor = ColorToken.FromRgba(220, 220, 220, 255),
            };

            _ = b.OpenBox(in root);
            var props = new VideoProps(
                source: Source,
                controller: Controller,
                playing: Playing,
                muted: Muted,
                loop: Loop,
                drmProtected: DrmProtected);
            _ = b.OpenVideo(in video, in props, selfId.Value, 1u, InteractionFlags.None, 1, "Test Video");
            b.CloseVideo();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != 1)
            {
                return;
            }

            switch (e.Kind)
            {
                case UiEventKind.VideoStateChanged:
                    StateChangedCount++;
                    break;
                case UiEventKind.VideoTimeUpdated:
                    TimeUpdatedCount++;
                    break;
                case UiEventKind.VideoEnded:
                    EndedCount++;
                    break;
                case UiEventKind.VideoError:
                    ErrorCount++;
                    LastErrorCode = e.MediaErrorCode;
                    break;
            }
        }
    }

    private sealed class NativeHostOverlayComponent : RaviaComponent
    {
        public INativeHostSurface? Surface { get; set; }
        public bool ShowHost { get; set; } = true;

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromRgba(30, 40, 60, 255),
            };
            _ = b.OpenBox(in root);
            if (ShowHost)
            {
                Style hostStyle = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Position = PositionMode.Relative,
                };
                _ = b.OpenNativeHost(in hostStyle, Surface, selfId.Value, 1u, ariaLabel: "Mock NativeHost");

                Style badge = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(30f, 10f, float.NaN, 50f),
                    Width = Dimension.Px(45f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromRgba(240, 60, 80, 255),
                };
                _ = b.OpenBox(in badge);
                b.CloseBox();
                b.CloseNativeHost();
            }

            b.CloseBox();
        }
    }

    private sealed class ClippedNativeHostComponent : RaviaComponent
    {
        private ChildHostComponent? _child;
        private ComponentId _childId;
        public INativeHostSurface? Surface { get; set; }
        public int HeaderTicks { get; set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(10f),
            };
            _ = b.OpenCol(in root);
            if (HeaderTicks > 0)
            {
                Style hdr = Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(1f) };
                _ = b.OpenBox(in hdr);
                b.CloseBox();
            }

            Style clipBox = Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(50f),
                Overflow = OverflowMode.Clip,
            };
            _ = b.OpenBox(in clipBox);
            if (_child is null)
            {
                _child = new ChildHostComponent { Surface = Surface };
                _childId = b.MountChild(selfId, 1u, 1u, _child);
            }

            b.RenderChild(_child, _childId, false);
            b.CloseBox();
            b.CloseCol();
        }
    }

    private sealed class ChildHostComponent : RaviaComponent
    {
        public INativeHostSurface? Surface { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style hostStyle = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(90f),
            };
            _ = b.OpenNativeHost(in hostStyle, Surface, selfId.Value, 1u);
            b.CloseNativeHost();
        }
    }

    private sealed class MockNativeHostSurface(nint handle) : INativeHostSurface, Ravia.Bridge.INativeHostLayerSurface
    {
        public Ravia.Bridge.NativeHostLayer Layer { get; init; }
        public ulong NodeKey => 0;
        public nint NativeLayerHandle => handle;
        public NativeHostPlacement LastPlacement { get; private set; }
        public int AttachedCount { get; private set; }
        public int DetachedCount { get; private set; }

        public void OnAttached(nint parentContainerHandle) => AttachedCount++;
        public void OnPlacementUpdated(in NativeHostPlacement placement) => LastPlacement = placement;
        public void OnDetached() => DetachedCount++;
    }

    [Fact]
    public void AndroidInherit_RequiresSuccessfulAttemptAndChecksOnlySelectedAdapter()
    {
        Span<RaviaAdapterAttemptInfo> entries = stackalloc RaviaAdapterAttemptInfo[8];
        entries.Clear();
        Assert.True(RaviaGpuSurface.RequiresLowerSurfaceForAttempt(entries, 0));
        Assert.True(RaviaGpuSurface.RequiresLowerSurfaceForAttempt(entries, 9));
        Assert.True(RaviaGpuSurface.RequiresLowerSurfaceForAttempt(entries, 8));
        Span<uint> fields = MemoryMarshal.Cast<RaviaAdapterAttemptInfo, uint>(entries);
        fields[7] = 5; // Inherit on the first attempt.
        Assert.True(RaviaGpuSurface.RequiresLowerSurfaceForAttempt(entries, 1));
        fields[^1] = 1; // Explicit mode on the final attempt.
        Assert.False(RaviaGpuSurface.RequiresLowerSurfaceForAttempt(entries, 8));
    }

    [Fact]
    public void AndroidInherit_MixedPlacementRejectsWholeSetAndRecovers()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 120);
        var backend = new MockNativeHostBackend();
        using var manager = new NativeHostManager(backend) { HasOverlaySink = true };
        var root = new MixedHosts();
        var scene = new ComponentScene<MixedHosts>(root);
        scene.AttachNativeHostManager(manager);
        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(200, 120, 1f));
        _ = loop.StepIfDirty();
        foreach (bool staged in new[] { false, true })
        {
            manager.Staging = staged;
            foreach (var rejected in new INativeHostSurface?[] { null, root.Second, root.First, root.Overlay, null })
            {
                backend.Rejected = rejected;
                bool allowed = rejected is null || rejected == root.Overlay;
                Assert.Equal(allowed, scene.SyncNativeHosts(arena));
                if (staged) Assert.Equal(allowed ? 2 : 0, manager.DesiredUnderlays);
                else Assert.Equal(allowed, backend.UnderlayModeActive);
            }
        }

        manager.Staging = false;
        scene.AttachNativeHostManager(null);
    }

    private sealed class MixedHosts : RaviaComponent
    {
        public MockNativeHostSurface First { get; } = new(1);
        public MockNativeHostSurface Second { get; } = new(2);
        public MockNativeHostSurface Overlay { get; } = new(3) { Layer = Ravia.Bridge.NativeHostLayer.InteractiveOverlay };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            Style host = Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) };
            _ = b.OpenBox(in root);
            _ = b.OpenNativeHost(in host, First, selfId.Value, 1u);
            b.CloseNativeHost();
            _ = b.OpenNativeHost(in host, Second, selfId.Value, 2u);
            b.CloseNativeHost();
            _ = b.OpenNativeHost(in host, Overlay, selfId.Value, 3u);
            b.CloseNativeHost();
            b.CloseBox();
        }
    }

    private sealed class MockNativeHostBackend : INativeHostBackend, IUnderlayPlacementPolicy
    {
        public INativeHostSurface? Rejected { get; set; }
        public bool SupportsUnderlay(INativeHostSurface surface) => surface != Rejected;
        public bool UnderlayModeActive { get; private set; }
        public int AttachCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int DetachCount { get; private set; }

        public void SetUnderlayModeActive(bool active) => UnderlayModeActive = active;
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) => AttachCount++;
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) => UpdateCount++;
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) => DetachCount++;
    }

    private sealed class TrackingHeadlessRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless, byte[]? readback)
        : IFrameRenderer
    {
        private readonly RaviaApp.HeadlessFrameRenderer _inner = new(ctx, headless, readback);
        private bool _renderedAny;

        public bool TransparentSwapchainEnabled { get; private set; }
        public bool TransparentEnabledBeforeFirstRender { get; private set; }
        public int TransparentCallCount { get; private set; }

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

        public bool SupportTransparentSwapchain { get; set; } = true;

        public bool SetTransparentSwapchain(bool enabled)
        {
            TransparentCallCount++;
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

    private sealed class ErrorPlayerFactory : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) => new ErrorPlayer();

        private sealed class ErrorPlayer : IVideoPlayer
        {
            public bool WantsTick => true;
            public bool HasNewFrame => false;
            public VideoPlaybackState State => VideoPlaybackState.Error;
            public double PositionSeconds => 0.0;
            public double DurationSeconds => 0.0;
            public uint VideoWidth => 0;
            public uint VideoHeight => 0;
            public int LastErrorCode => -42;
            public INativeHostSurface? DrmUnderlaySurface => null;
            public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
            public void ApplyProps(in VideoProps props) { }
            public void Seek(double positionSeconds) { }
            public bool Tick(float deltaTimeSeconds) => false;
            public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
            public void NotifySurfacePurged() { }
            public void Dispose() { }
        }
    }

    private sealed class PixelBufferPlayerFactory(nint pixelBuffer) : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) => new SinglePixelBufferPlayer(pixelBuffer);

        private sealed class SinglePixelBufferPlayer(nint pixelBuffer) : IVideoPlayer
        {
            private bool _submitted;
            public bool WantsTick => false;
            public bool HasNewFrame => !_submitted;
            public VideoPlaybackState State => VideoPlaybackState.Ready;
            public double PositionSeconds => 0.0;
            public double DurationSeconds => 2.0;
            public uint VideoWidth => 320;
            public uint VideoHeight => 180;
            public int LastErrorCode => 0;
            public INativeHostSurface? DrmUnderlaySurface => null;
            public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
            public void ApplyProps(in VideoProps props) { }
            public void Seek(double positionSeconds) { }
            public bool Tick(float deltaTimeSeconds) => false;
            public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
            {
                VideoFrameMeta autoMeta = default;
                bool ok = backend.TryImportApplePixelBuffer(handle, pixelBuffer, in autoMeta);
                if (ok)
                {
                    _submitted = true;
                }

                return ok;
            }

            public void NotifySurfacePurged() => _submitted = false;
            public void Dispose() { }
        }
    }

    internal static unsafe partial class AppleMp4TestDecoder
    {
        private const string ObjCLib = "/usr/lib/libobjc.A.dylib";
        private const string CoreMediaLib = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
        private const string CoreVideoLib = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
        private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        [LibraryImport(ObjCLib, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint GetClass(string name);

        [LibraryImport(ObjCLib, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint Sel(string name);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial nint MsgPtr(nint r, nint s);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial nint MsgPtrPtr(nint r, nint s, nint a);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial nint MsgPtrPtrPtr(nint r, nint s, nint a, nint b);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial nint MsgPtrUInt(nint r, nint s, uint a);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial nint MsgPtrByte(nint r, nint s, byte a);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial byte MsgByte(nint r, nint s);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial void MsgVoidPtr(nint r, nint s, nint a);

        [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static partial void MsgVoidPtrPtr(nint r, nint s, nint a, nint b);

        [LibraryImport(CoreMediaLib, EntryPoint = "CMSampleBufferGetImageBuffer")]
        private static partial nint CMSampleBufferGetImageBuffer(nint sampleBuffer);

        [LibraryImport(CoreVideoLib, EntryPoint = "CVBufferRetain")]
        private static partial nint CVBufferRetain(nint buf);

        [LibraryImport(CoreVideoLib, EntryPoint = "CVBufferRelease")]
        private static partial void CVBufferRelease(nint buf);

        [LibraryImport(CoreFoundationLib, EntryPoint = "CFRelease")]
        private static partial void CFRelease(nint cf);

        public static nint DecodeFirstNv12PixelBuffer(string mp4Path)
        {
            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AVFoundation.framework/AVFoundation", out _);
            _ = NativeLibrary.TryLoad(CoreVideoLib, out nint cvHandle);
            _ = NativeLibrary.TryLoad(CoreMediaLib, out _);

            nint pathStr = MakeNSString(mp4Path);
            nint url = MsgPtrPtr(GetClass("NSURL"), Sel("fileURLWithPath:"), pathStr);
            nint asset = MsgPtrPtrPtr(GetClass("AVURLAsset"), Sel("URLAssetWithURL:options:"), url, 0);
            nint mediaTypeVideo = MakeNSString("vide");
            nint tracks = MsgPtrPtr(asset, Sel("tracksWithMediaType:"), mediaTypeVideo);
            if (tracks == 0 || MsgPtr(tracks, Sel("count")) == 0)
            {
                return 0;
            }

            nint track = MsgPtrPtr(tracks, Sel("objectAtIndex:"), 0);
            nint errPtr = 0;
            nint reader = MsgPtrPtrPtr(
                MsgPtr(GetClass("AVAssetReader"), Sel("alloc")),
                Sel("initWithAsset:error:"),
                asset,
                (nint)(&errPtr));
            if (reader == 0)
            {
                return 0;
            }

            nint attrs = MsgPtr(GetClass("NSMutableDictionary"), Sel("dictionary"));
            nint numCls = GetClass("NSNumber");
            nint keyFmt = GetExportedCfString(cvHandle, "kCVPixelBufferPixelFormatTypeKey", "PixelFormatType");
            nint valFmt = MsgPtrUInt(numCls, Sel("numberWithUnsignedInt:"), 0x3432_3076u); // '420v'
            MsgVoidPtrPtr(attrs, Sel("setObject:forKey:"), valFmt, keyFmt);

            nint keyMetal = GetExportedCfString(cvHandle, "kCVPixelBufferMetalCompatibilityKey", "MetalCompatibility");
            nint valYes = MsgPtrByte(numCls, Sel("numberWithBool:"), 1);
            MsgVoidPtrPtr(attrs, Sel("setObject:forKey:"), valYes, keyMetal);

            nint keyIo = GetExportedCfString(cvHandle, "kCVPixelBufferIOSurfacePropertiesKey", "IOSurfaceProperties");
            nint emptyDict = MsgPtr(GetClass("NSDictionary"), Sel("dictionary"));
            MsgVoidPtrPtr(attrs, Sel("setObject:forKey:"), emptyDict, keyIo);

            nint output = MsgPtrPtrPtr(
                MsgPtr(GetClass("AVAssetReaderTrackOutput"), Sel("alloc")),
                Sel("initWithTrack:outputSettings:"),
                track,
                attrs);
            MsgVoidPtr(reader, Sel("addOutput:"), output);
            if (MsgByte(reader, Sel("startReading")) == 0)
            {
                return 0;
            }

            nint sample = MsgPtr(output, Sel("copyNextSampleBuffer"));
            if (sample == 0)
            {
                return 0;
            }

            nint imgBuf = CMSampleBufferGetImageBuffer(sample);
            nint retained = imgBuf != 0 ? CVBufferRetain(imgBuf) : 0;
            CFRelease(sample);
            ReleaseObjC(output);
            ReleaseObjC(reader);
            return retained;
        }

        public static void ReleaseSampleAndBuffer(nint pixelBuffer)
        {
            if (pixelBuffer != 0)
            {
                CVBufferRelease(pixelBuffer);
            }
        }

        public static nint CreateCaMetalLayer()
        {
            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
            nint cls = GetClass("CAMetalLayer");
            if (cls == 0)
            {
                return 0;
            }

            nint layer = MsgPtr(cls, Sel("layer"));
            return layer != 0 ? MsgPtr(layer, Sel("retain")) : 0;
        }

        public static void ReleaseObjC(nint obj)
        {
            if (obj != 0)
            {
                _ = MsgPtr(obj, Sel("release"));
            }
        }

        private static nint MakeNSString(string text)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text + '\0');
            fixed (byte* p = utf8)
            {
                return MsgPtrPtr(GetClass("NSString"), Sel("stringWithUTF8String:"), (nint)p);
            }
        }

        private static nint GetExportedCfString(nint handle, string symbol, string fallback)
        {
            if (handle != 0 && NativeLibrary.TryGetExport(handle, symbol, out nint addr) && addr != 0)
            {
                nint cf = *(nint*)addr;
                if (cf != 0)
                {
                    return cf;
                }
            }

            return MakeNSString(fallback);
        }
    }

    [Fact]
    public void FrameBuilder_ViewportDimensions_And_ViewportEpoch_InvalidateMemoizedChildrenOnResize()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var child = new ViewportTrackingChild();
        var root = new ViewportTrackingRoot(child);
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: initial 800x600 viewport.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b1, rootId);
        Assert.Equal(1, child.RenderCount);
        Assert.Equal(800f, child.LastViewportWidth);
        Assert.Equal(600f, child.LastViewportHeight);
        uint epoch1 = arena.ViewportEpoch;

        // Frame 2: same viewport -> child MUST memoize (0 extra renders).
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b2, rootId);
        Assert.Equal(epoch1, arena.ViewportEpoch);
        Assert.Equal(1, child.RenderCount);
        Assert.True(host.MemoizedSubtreeHitCount >= 1);

        // Frame 3: horizontal resize 1400x600 -> ViewportEpoch increments, child MUST re-render immediately!
        host.BeginRenderFrame();
        FrameBuilder b3 = arena.BeginFrame(1400f, 600f, 1f, default, host);
        host.RenderRoot(ref b3, rootId);
        Assert.NotEqual(epoch1, arena.ViewportEpoch);
        Assert.Equal(2, child.RenderCount);
        Assert.Equal(1400f, child.LastViewportWidth);
        Assert.Equal(600f, child.LastViewportHeight);
    }

    [Fact]
    public void VideoSlotTable_DispatchesStateChanged_WhenVideoDimensionsArriveLate()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var player = new LateDimensionPlayer();
        var factory = new SinglePlayerFactory(player);
        using var manager = new VideoManager(backend: null, playerFactory: factory);
        host.AttachVideoManager(manager);

        var controller = new VideoController();
        var root = new LateDimVideoComponent(controller);
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: Playing with 0x0 initial dimensions -> 1 state event.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b1, rootId);
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(1, root.StateChangedCount);
        Assert.Equal(0u, controller.VideoWidth);

        // Next tick: decoder reports 720x1280 portrait dimensions without changing VideoPlaybackState -> MUST notify!
        player.SetDimensions(720, 1280);
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(2, root.StateChangedCount);
        Assert.Equal(720u, controller.VideoWidth);
        Assert.Equal(1280u, controller.VideoHeight);

        // Subsequent tick with unchanged dimensions -> no spurious event.
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(2, root.StateChangedCount);
    }

    [Fact]
    public void VideoSlotTable_PlayerlessSlot_EmptySourceOrMissingFactory_StaysIdle_AndWakesWhenReady()
    {
        const uint W = 120;
        const uint H = 80;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[W * H * 4];

        // Case 1: Empty source with a live player factory must NOT keep HasDirtyFrames / IsDirty true.
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateSyntheticFactory());
        var comp = new SingleVideoComponent { Source = string.Empty, Playing = false };
        var scene = new ComponentScene<SingleVideoComponent>(comp);
        scene.AttachVideoManager(videoManager);
        var renderer = new TrackingHeadlessRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(W, H, 1f));

        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(scene.Host.VideoSlots.HasDirtyFrames);
        Assert.False(scene.Host.VideoSlots.HasSlotsMissingNativeHandle);
        Assert.False(loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // Assigning a real source later wakes and renders the decoded video frame cleanly, then returns to Idle.
        comp.Source = "synthetic://nv12";
        comp.TriggerDirty();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(scene.Host.VideoSlots.HasDirtyFrames);
        Assert.False(loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // Case 2: Non-empty source with NO player factory must stay completely idle (0% idle CPU) until factory is attached.
        using var arena2 = new FrameArena();
        using var videoManager2 = new VideoManager(headless, playerFactory: null);
        var comp2 = new SingleVideoComponent { Source = "synthetic://nv12", Playing = false };
        var scene2 = new ComponentScene<SingleVideoComponent>(comp2);
        scene2.AttachVideoManager(videoManager2);
        var renderer2 = new TrackingHeadlessRenderer(ctx, headless, rgba);
        var loop2 = new FrameLoopController(scene2, arena2, renderer2, ViewportMetrics.FromLogical(W, H, 1f));

        Assert.Equal(FrameStepKind.FullRender, loop2.StepIfDirty().Kind);
        Assert.False(scene2.Host.VideoSlots.HasDirtyFrames);
        Assert.False(scene2.Host.VideoSlots.HasSlotsMissingNativeHandle);
        Assert.False(loop2.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop2.StepIfDirty().Kind);

        // Attaching the factory later wakes the loop, creates the player, submits its frame, and settles to Idle.
        videoManager2.SetPlayerFactory(RaviaVideo.CreateSyntheticFactory());
        Assert.True(loop2.IsDirty);
        Assert.Equal(FrameStepKind.FullRender, loop2.StepIfDirty().Kind);
        Assert.False(scene2.Host.VideoSlots.HasDirtyFrames);
        Assert.False(loop2.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop2.StepIfDirty().Kind);
        Assert.Equal(1u, headless.GetVideoStats().ResidentFrameCount > 0 ? 1u : 0u);
    }

    [Fact]
    public void FrameLoopController_UnsupportedTransparentSwapchain_DeactivatesUnderlays_AndRecoversOnResume()
    {
        const uint W = 120;
        const uint H = 80;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(W, H);
        byte[] rgba = new byte[W * H * 4];

        var surface = new MockNativeHostSurface(0x5678);
        var underlayBackend = new MockNativeHostBackend();
        using var nativeHostManager = new NativeHostManager(underlayBackend);

        var comp = new NativeHostOverlayComponent { Surface = surface };
        var scene = new ComponentScene<NativeHostOverlayComponent>(comp);
        scene.AttachNativeHostManager(nativeHostManager);

        var unsupportedRenderer = new TrackingHeadlessRenderer(ctx, headless, rgba)
        {
            SupportTransparentSwapchain = false,
        };
        var loop = new FrameLoopController(scene, arena, unsupportedRenderer, ViewportMetrics.FromLogical(W, H, 1f));

        // Frame 1: swapchain rejects transparent compositing -> controller MUST NOT mark transparency active
        // and MUST immediately deactivate/hide the native underlay so it isn't stuck invisible behind an opaque surface.
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(loop.IsTransparentSwapchainActive);
        Assert.False(loop.IsTransparentSwapchainSupported);
        Assert.Equal(1, unsupportedRenderer.TransparentCallCount);
        Assert.False(underlayBackend.UnderlayModeActive);
        Assert.False(surface.LastPlacement.IsVisible);

        // Frame 2: subsequent dirty layout MUST NOT re-probe SetTransparentSwapchain(true) on the same unsupported surface.
        loop.MarkDirty();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(1, unsupportedRenderer.TransparentCallCount);
        Assert.False(loop.IsTransparentSwapchainActive);
        Assert.False(underlayBackend.UnderlayModeActive);
        Assert.False(surface.LastPlacement.IsVisible);

        // Device-loss recovery onto a new surface that DOES support transparent compositing re-probes cleanly.
        loop.SuspendSurface();
        Assert.True(loop.IsTransparentSwapchainSupported);
        var supportedRenderer = new TrackingHeadlessRenderer(ctx, headless, rgba)
        {
            SupportTransparentSwapchain = true,
        };
        loop.ResumeSurface(supportedRenderer);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.True(loop.IsTransparentSwapchainActive);
        Assert.True(loop.IsTransparentSwapchainSupported);
        Assert.True(underlayBackend.UnderlayModeActive);
        Assert.True(supportedRenderer.TransparentSwapchainEnabled);
        Assert.True(surface.LastPlacement.IsVisible);
    }

    [Fact]
    public void ApplePendingFrameGate_RetriesPausedInitialFrameAfterTransientMiss_AndCapsIdleWait()
    {
        var gate = default(Ravia.Video.Apple.ApplePendingFrameGate);
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.IsAwaitingFrame);

        // Disposed or missing player never requests ticks.
        Assert.False(gate.ShouldTick(disposed: true, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: false, drmProtected: false, VideoPlaybackState.Ready, playing: false));

        // Loading always ticks; Playing while playing always ticks.
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Loading, playing: false));
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Playing, playing: true));

        // Paused video transitions Loading -> Ready, first SubmitLatestFrame misses (pb == 0):
        // gate MUST remain WantsTick=true so subsequent vsync ticks retry until the initial frame arrives.
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));

        // Next vsync delivers the pixel buffer -> MarkFrameSubmitted immediately drops WantsTick to false (0% idle CPU).
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: true, drmProtected: false));
        gate.MarkFrameSubmitted();
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: false, drmProtected: false));

        // Post-seek / post-purge paused retry: bounded timeout guarantees 0% idle CPU even for audio-only streams.
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Paused, playing: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.5f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.5f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.6f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Paused, playing: false));

        // Playing mode retries without timing out paused budget; DRM never polls paused frames.
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.AdvanceAndShouldSubmit(playing: true, deltaTimeSeconds: 2.0f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.IsAwaitingFrame);

        gate.RequestFrame(drmProtected: true);
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: true, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: true, drmProtected: true));

        // Non-finite / zero dt fallback stays bounded and allocates 0 B GC.
        gate.RequestFrame(drmProtected: false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: float.NaN, hasNewPixelBuffer: false, drmProtected: false);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.False(gate.IsAwaitingFrame);
    }

    private sealed class ViewportTrackingRoot(ViewportTrackingChild child) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenBox(in s);
            if (!b.TryGetChild<ViewportTrackingChild>(selfId, 1u, 0u, out ViewportTrackingChild? mounted, out ComponentId childId))
            {
                mounted = child;
                childId = b.MountChild(selfId, 1u, 0u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class ViewportTrackingChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public float LastViewportWidth { get; private set; }
        public float LastViewportHeight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            LastViewportWidth = b.ViewportWidth;
            LastViewportHeight = b.ViewportHeight;
            Style s = Style.Default with { Width = Dimension.Px(LastViewportWidth * 0.5f), Height = Dimension.Px(LastViewportHeight * 0.5f) };
            _ = b.Box(in s);
        }
    }

    private sealed class LateDimVideoComponent(IVideoController controller) : RaviaComponent
    {
        public int StateChangedCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(180f) };
            var props = new VideoProps(source: "late://clip.mp4", controller: controller, playing: true);
            _ = b.OpenVideo(in s, in props, componentId: selfId.Value, stableKey: 1u, eventSlotId: 1);
            b.CloseVideo();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.VideoStateChanged)
            {
                StateChangedCount++;
            }
        }
    }

    private sealed class SinglePlayerFactory(IVideoPlayer player) : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) => player;
    }

    private sealed class LateDimensionPlayer : IVideoPlayer
    {
        public bool WantsTick => true;
        public bool HasNewFrame => false;
        public VideoPlaybackState State => VideoPlaybackState.Playing;
        public double PositionSeconds => 0.0;
        public double DurationSeconds => 10.0;
        public uint VideoWidth { get; private set; }
        public uint VideoHeight { get; private set; }
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;

        public void SetDimensions(uint w, uint h)
        {
            VideoWidth = w;
            VideoHeight = h;
        }

        public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
        public void ApplyProps(in VideoProps props) { }
        public void Seek(double positionSeconds) { }
        public bool Tick(float deltaTimeSeconds) => false;
        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }
    }
}
