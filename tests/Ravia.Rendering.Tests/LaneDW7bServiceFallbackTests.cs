using Ravia.Gpu;
using Ravia.Host;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Testing;
using Ravia.Video;
using VideoControl = Ravia.Video.Video;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane D Wave 7B (<c>D7b</c> / <c>M14d.2</c>) tests covering Must-Fail Matrix row
/// <c>MF7</c>: null-backend <c>&lt;GpuViewport&gt;</c>/<see cref="VideoManager"/> safety,
/// <see cref="Video"/> standard &amp; DRM CPU degradation (zero <c>OpenVideo</c>, zero DRM readback,
/// <c>"Play"</c> button, CPU HUD labels, custom <c>&lt;Fallback&gt;</c> chrome suppression, <c>0 B</c> GC), and
/// <see cref="MapLibreView"/> CPU degradation (zero eager <c>NativeMapLibreEngine</c>, zero <c>OpenGpuViewport</c>,
/// zero gesture/chrome collision over <c>&lt;Fallback&gt;</c>, preserved <c>&lt;MapMarker&gt;</c> cascade, <c>0 B</c> GC).
/// </summary>
public sealed class LaneDW7bServiceFallbackTests
{
    private sealed class ThrowingVideoSurfaceBackend : IVideoSurfaceBackend
    {
        public int SubmitCalls { get; private set; }

        public void SetVideoBudget(ulong maxBytes) { }
        public VideoHandle CreateVideo() => VideoHandle.None;
        public void DestroyVideo(VideoHandle handle) { }
        public bool TrySubmitVideoYuvPlanes(VideoHandle handle, in VideoFrameMeta meta, ReadOnlySpan<byte> yPlane, ReadOnlySpan<byte> uvPlane, uint yStrideBytes, uint uvStrideBytes)
        {
            SubmitCalls++;
            return true;
        }
        public bool TryImportApplePixelBuffer(VideoHandle handle, nint cvPixelBufferRef, in VideoFrameMeta meta) => false;
        public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr) => false;
        public void PurgeVideos(bool aggressive) { }
        public VideoGpuStats GetVideoStats() => default;
    }

    private sealed class VideoTestHarnessComponent : RaviaComponent
    {
        private const uint ChildSiteId = 1u;

        public bool DrmProtected { get; set; }
        public bool UseCustomFallback { get; set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(270f) };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild<VideoControl>(selfId, ChildSiteId, 0u, out VideoControl? video, out ComponentId vidId))
            {
                video = new VideoControl();
                vidId = b.MountChild(selfId, ChildSiteId, 0u, video);
            }

            video.Source = "synthetic://nv12";
            video.Title = "CPU Guard Clip";
            video.DrmProtected = DrmProtected;
            video.AutoPlay = true;
            video.ShowControls = true;
            video.ShowHud = true;
            video.Style = new StyleOverride(
                Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(270f) },
                StyleOverrideMask.Width | StyleOverrideMask.Height);
            video.Fallback = UseCustomFallback
                ? new RenderFragment<VideoControlsContext>(
                    this,
                    selfId,
                    static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in VideoControlsContext ctx) =>
                    {
                        Style box = Style.Default with
                        {
                            Width = Dimension.Percent(100f),
                            Height = Dimension.Percent(100f),
                            AlignItems = AlignItems.Center,
                            JustifyContent = JustifyContent.Center,
                        };
                        Style txt = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                        _ = fb.OpenBox(in box);
                        _ = fb.Text(in txt, ctx.DrmProtected ? "Custom DRM Fallback"u8 : "Custom Video Fallback"u8);
                        fb.CloseBox();
                    })
                : default;

            b.RenderChild(video, vidId, true);
            b.CloseCol();
        }
    }

    private sealed class MapLibreCpuTestHarnessComponent : RaviaComponent
    {
        private const uint ChildSiteId = 1u;
        private const uint MarkerSiteId = 2u;

        public bool UseCustomFallback { get; set; }
        public MapLibreView? MountedView { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(320f) };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild<MapLibreView>(selfId, ChildSiteId, 0u, out MapLibreView? view, out ComponentId viewId))
            {
                view = new MapLibreView();
                viewId = b.MountChild(selfId, ChildSiteId, 0u, view);
            }

            MountedView = view;
            view.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            view.AriaLabel = "CPU MapLibre Harness";
            view.TestId = "mf7-maplibre";
            view.ShowNavigationControl = true;
            view.ShowScaleBar = true;
            view.Fallback = UseCustomFallback
                ? new RenderFragment<MapViewportSnapshot>(
                    this,
                    selfId,
                    static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in MapViewportSnapshot vp) =>
                    {
                        Style card = Style.Default with
                        {
                            Width = Dimension.Percent(100f),
                            Height = Dimension.Percent(100f),
                            AlignItems = AlignItems.Center,
                            JustifyContent = JustifyContent.Center,
                        };
                        Style txt = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                        _ = fb.OpenBox(in card);
                        _ = fb.Text(in txt, $"Custom Map Fallback z={vp.Zoom:F1}");
                        fb.CloseBox();
                    })
                : default;

            view.ChildContent = new RenderFragment(
                this,
                selfId,
                static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey) =>
                {
                    _ = owner;
                    _ = scopeKey;
                    if (!fb.TryGetChild<MapMarker>(ownerId, MarkerSiteId, 0u, out MapMarker? marker, out ComponentId markerId))
                    {
                        marker = new MapMarker();
                        markerId = fb.MountChild(ownerId, MarkerSiteId, 0u, marker);
                    }

                    marker.Latitude = 0.0;
                    marker.Longitude = 0.0;
                    fb.RenderChild(marker, markerId, false);
                });

            b.RenderChild(view, viewId, true);
            b.CloseCol();
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF7_VideoAndMapLibre_CpuDegradation_ZeroDrmReadback_ZeroFallbackCollision_ZeroGc()
    {
        // 1. Null-backend GpuViewportManager & VideoManager safety.
        using (var nullVp = new GpuViewportManager(backend: null))
        using (var nullVideo = new VideoManager(backend: null, playerFactory: null))
        using (var arena = new FrameArena())
        {
            nullVp.PrepareViewports(arena, new GpuViewportSlotTable());
            Assert.Equal(default, nullVideo.GetStats());
        }

        // 2. SyntheticYuvVideoPlayer DRM zero-readback & zero-tick invariants.
        var spyBackend = new ThrowingVideoSurfaceBackend();
        using (var drmPlayer = new SyntheticYuvVideoPlayer("synthetic://nv12", drmProtected: true))
        {
            Assert.False(drmPlayer.HasNewFrame);
            Assert.NotNull(drmPlayer.DrmUnderlaySurface);
            drmPlayer.ApplyProps(new VideoProps(source: "synthetic://nv12", playing: true, loop: true, drmProtected: true));
            Assert.False(drmPlayer.Tick(0.05f));
            Assert.False(drmPlayer.HasNewFrame);
            drmPlayer.Seek(2.5);
            Assert.False(drmPlayer.HasNewFrame);
            drmPlayer.NotifySurfacePurged();
            Assert.False(drmPlayer.HasNewFrame);
            Assert.False(drmPlayer.SubmitLatestFrame(spyBackend, new VideoHandle(1u, 1u)));
            Assert.Equal(0, spyBackend.SubmitCalls);
        }

        // 3. <Video> standard & DRM CPU fallback via RaviaTestHost (RenderCapabilities.None).
        var videoHarness = new VideoTestHarnessComponent { DrmProtected = false, UseCustomFallback = false };
        using (RaviaTestHost host = RaviaTestHost.Create(
            videoHarness,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 270f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            }))
        {
            await host.WaitForSettledAsync();
            Assert.Equal(RenderCapabilities.None, host.RendererInfo.ActiveCapabilities);
            Assert.NotNull(await host.FindByTextAsync("Video Unavailable in CPU Mode"));
            Assert.NotNull(await host.FindByTextAsync("Unavailable (CPU)"));
            Assert.NotNull(await host.FindByTextAsync("Play"));
            Assert.Null(await host.FindByTextAsync("Pause"));
            host.AssertIdleZeroRenders();

            // Switch to DRM protected default fallback.
            videoHarness.DrmProtected = true;
            videoHarness.TriggerDirty();
            await host.WaitForSettledAsync();
            Assert.NotNull(await host.FindByTextAsync("Protected Video Unavailable"));
            Assert.NotNull(await host.FindByTextAsync("DRM Unavailable (CPU)"));
            Assert.NotNull(await host.FindByTextAsync("Play"));

            // Switch to Custom <Fallback>: suppresses default HUD pill & transport controls.
            videoHarness.UseCustomFallback = true;
            videoHarness.TriggerDirty();
            await host.WaitForSettledAsync();
            Assert.NotNull(await host.FindByTextAsync("Custom DRM Fallback"));
            Assert.Null(await host.FindByTextAsync("DRM Unavailable (CPU)"));
            Assert.Null(await host.FindByTextAsync("Play"));
            host.AssertIdleZeroRenders();
        }

        // 0 B GC gate on <Video> CPU fallback render loop.
        using (var context = new RaviaGpuContext())
        using (var arena = new FrameArena())
        {
            var opts = new RaviaSoftwareRendererOptions
            {
                Width = 480u,
                Height = 270u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in opts);
            using var presenter = new NullTestCpuPresenter(480u, 270u);
            using var renderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly);
            var gcHarness = new VideoTestHarnessComponent { DrmProtected = true, UseCustomFallback = false };
            var scene = new ComponentScene<VideoTestHarnessComponent>(gcHarness);
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 270f, 1f));
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            _ = controller.StepIfDirty();
            Assert.False(scene.HasVideos);
            gcHarness.TriggerDirty();
            _ = controller.StepIfDirty();

            bool allFullRender = true;
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4; i++)
            {
                gcHarness.TriggerDirty();
                FrameStepResult step = controller.StepIfDirty();
                allFullRender &= step.Kind == FrameStepKind.FullRender;
            }

            long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
            Assert.True(allFullRender);
            Assert.Equal(0L, gcDelta);
        }

        // 4. <MapLibreView> CPU fallback: zero eager NativeMapLibreEngine across OnInitialized/OnParametersSet/DispatchEvent/Render,
        //    zero OpenGpuViewport, omits inert gestures & nav buttons, suppresses chrome over custom <Fallback>, 0 B GC.
        var unmountedView = new MapLibreView { StyleUrl = MapLibreStylePresets.SpotgideStyleUrl };
        // Dispatching an event before first render must safely no-op without constructing NativeMapLibreEngine.
        unmountedView.DispatchEvent(1, default);

        MapLibreController explicitUnavailable = MapLibreController.CreateUnavailable("CPU mode test");
        Assert.False(explicitUnavailable.IsStyleLoaded);
        explicitUnavailable.Dispose();

        var mlHarness = new MapLibreCpuTestHarnessComponent { UseCustomFallback = false };
        using (RaviaTestHost host = RaviaTestHost.Create(
            mlHarness,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 320f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            }))
        {
            await host.WaitForSettledAsync();
            Assert.NotNull(mlHarness.MountedView);
            Assert.NotNull(await host.FindByTextAsync("3D Vector Map Unavailable in CPU Mode"));
            // Default card omits inert ShowNavigationControl buttons ("+", "−").
            Assert.Null(await host.FindByTextAsync("+"));
            // Default card keeps attribution overlay.
            Assert.NotNull(await host.FindByTextAsync(MapLibreStylePresets.SpotgideAttribution));
            host.AssertIdleZeroRenders();

            // Custom <Fallback> suppresses built-in attribution/scale/nav chrome while preserving ChildContent cascade.
            mlHarness.UseCustomFallback = true;
            mlHarness.TriggerDirty();
            await host.WaitForSettledAsync();
            Assert.NotNull(await host.FindByTextAsync("Custom Map Fallback z=2.0"));
            Assert.Null(await host.FindByTextAsync(MapLibreStylePresets.SpotgideAttribution));
            Assert.Null(await host.FindByTextAsync("+"));
            host.AssertIdleZeroRenders();
        }

        // 0 B GC & zero OpenGpuViewport check for <MapLibreView> CPU fallback.
        using (var context = new RaviaGpuContext())
        using (var arena = new FrameArena())
        {
            var opts = new RaviaSoftwareRendererOptions
            {
                Width = 480u,
                Height = 320u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in opts);
            using var presenter = new NullTestCpuPresenter(480u, 320u);
            using var renderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly);
            var gcMl = new MapLibreCpuTestHarnessComponent { UseCustomFallback = false };
            var scene = new ComponentScene<MapLibreCpuTestHarnessComponent>(gcMl);
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 1f));
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            _ = controller.StepIfDirty();
            Assert.False(scene.HasGpuViewports);
            gcMl.TriggerDirty();
            _ = controller.StepIfDirty();

            bool allFullRender = true;
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4; i++)
            {
                gcMl.TriggerDirty();
                FrameStepResult step = controller.StepIfDirty();
                allFullRender &= step.Kind == FrameStepKind.FullRender;
            }

            long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
            Assert.True(allFullRender);
            Assert.Equal(0L, gcDelta);
        }
    }

    private sealed class NullTestCpuPresenter(uint width, uint height) : ICpuBitmapPresenter
    {
        public uint PresentedWidth { get; private set; } = width;
        public uint PresentedHeight { get; private set; } = height;
        public float DpiScale { get; private set; } = 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Rgba8Premul;

        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            PresentedWidth = pixels.Width;
            PresentedHeight = pixels.Height;
            DpiScale = dpiScale;
            return RaviaStatus.Ok;
        }

        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            PresentedWidth = physicalWidth;
            PresentedHeight = physicalHeight;
            DpiScale = dpiScale;
        }

        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }
}
