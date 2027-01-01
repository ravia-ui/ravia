using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.Maps;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M5c2ViewportExternalTests
{
    private sealed class UploadRgba8Viewport : IGpuViewport
    {
        public byte R = 220;
        public byte G = 40;
        public byte B = 60;
        public GpuViewportFlags UploadFlags = GpuViewportFlags.PremultipliedAlpha;
        public bool ClearOnNextRender;
        public bool LastUploadSucceeded;
        public int RenderCount;

        public GpuViewportOptions Options => new(
            GpuViewportDepthFormat.None,
            sampleCount: 1,
            flags: GpuViewportFlags.ExternalBacking | GpuViewportFlags.PremultipliedAlpha);

        public void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            if (ClearOnNextRender)
            {
                context.ClearExternalBacking();
                context.PollExternalRetirements();
                return;
            }

            uint w = Math.Max(1u, context.PhysicalWidth);
            uint h = Math.Max(1u, context.PhysicalHeight);
            uint stride = (w * 4u) + 8u; // Deliberately strided to exercise padded upload_rgba8
            byte[] buf = new byte[stride * h];
            for (uint y = 0; y < h; y++)
            {
                for (uint x = 0; x < w; x++)
                {
                    int idx = (int)((y * stride) + (x * 4u));
                    buf[idx] = R;
                    buf[idx + 1] = G;
                    buf[idx + 2] = B;
                    buf[idx + 3] = 255;
                }
            }

            LastUploadSucceeded = context.TryUploadRgba8(buf, w, h, stride, UploadFlags);
            context.PollExternalRetirements();
        }
    }

    [Fact]
    public void ExternalBacking_ZeroPreAlloc_StridedUploadRgba8_CachedRedraw_Budget_AndClear()
    {
        using var headless = new RaviaHeadlessRenderer(32, 32);
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var manager = new GpuViewportManager(headless);
        var host = new ComponentHost();
        host.AttachPlatformServices(ctx, clipboard: null, images: null);
        host.AttachViewportManager(manager);

        var vp = new UploadRgba8Viewport { R = 210, G = 45, B = 70 };
        GpuViewportOptions opts = vp.Options;
        GpuViewportHandle handle = headless.CreateViewport(in opts);

        // ExternalBacking resize must allocate 0 bytes.
        Assert.True(headless.TryResizeViewport(handle, 32, 32));
        GpuViewportStats statsAfterResize = headless.GetViewportStats();
        Assert.Equal(0UL, statsAfterResize.ResidentBytes);
        Assert.Equal(0u, statsAfterResize.AllocatedTextureCount);

        // Invalid / null guards on headless backend return false cleanly.
        Assert.False(headless.TryImportAppleIoSurface(handle, 0, 4, 4, GpuViewportFlags.None));
        Assert.False(headless.TryUploadViewportRgba8(handle, ReadOnlySpan<byte>.Empty, 4, 4, 16, GpuViewportFlags.None));
        headless.DestroyViewport(handle);

        // Render via GpuViewportManager + FrameArena.
        InteractionSnapshot interaction = default;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(32f, 32f, 1f, in interaction, host);
        Style vpStyle = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) };
        _ = fb.OpenGpuViewport(in vpStyle, vp, componentId: 1, stableKey: 10);
        fb.CloseGpuViewport();

        ctx.ComputeLayout(arena);
        manager.PrepareViewports(arena, host.ViewportSlots);
        Assert.True(vp.LastUploadSucceeded);

        ThemePalette light = ThemePalettes.Light;
        byte[] rgba1 = new byte[headless.RequiredBufferLength];
        _ = headless.RenderFrame(ctx, arena, in light, rgba1);
        Assert.InRange(rgba1[0], 205, 215);
        Assert.InRange(rgba1[1], 40, 50);
        Assert.InRange(rgba1[2], 65, 75);

        // Steady-state swap with same flags preserves CachedViewportRedraw (0 relayouts).
        vp.R = 30;
        vp.G = 200;
        vp.B = 90;
        manager.RequestRedraw();
        manager.PrepareViewports(arena, host.ViewportSlots);

        byte[] rgba2 = new byte[headless.RequiredBufferLength];
        _ = headless.SetThemeAndRedraw(in light, rgba2);
        Assert.InRange(rgba2[0], 25, 35);
        Assert.InRange(rgba2[1], 195, 205);
        Assert.InRange(rgba2[2], 85, 95);

        // Budget exceeded returns false leaving existing backing intact.
        headless.SetViewportBudget(256);
        vp.R = 250;
        vp.G = 250;
        vp.B = 250;
        // Force a new size so allocation checks budget.
        GpuViewportHandle overHandle = headless.CreateViewport(in opts);
        byte[] big = new byte[32 * 32 * 4];
        Assert.False(headless.TryUploadViewportRgba8(overHandle, big, 32, 32, 32 * 4, GpuViewportFlags.PremultipliedAlpha));
        headless.DestroyViewport(overHandle);
        headless.SetViewportBudget(64UL * 1024UL * 1024UL);

        // Clear external backing + poll + RequestWake (must NOT set HasPendingRedraws).
        int wakes = 0;
        manager.SetWakeup(() => wakes++);
        manager.RequestWake();
        Assert.Equal(1, wakes);
        Assert.False(manager.HasPendingRedraws);
        manager.PollExternalRetirements();

        vp.ClearOnNextRender = true;
        manager.RequestRedraw();
        manager.PrepareViewports(arena, host.ViewportSlots);
        Assert.Equal(0UL, headless.GetViewportStats().ResidentBytes);

        host.ViewportSlots.Clear();
    }

    [Fact]
    public void RaviaOffscreenRenderer_RendersGpuViewport_AndMapLibreViewWithMarkers_ToPng()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mock);

        var scene = new OffscreenMapScene(ctrl);

        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(320, 240, dpiScale: 1f, theme: ThemePalettes.Dark));

        // 1. RenderComponentToPng exercises GpuViewportManager inside RaviaOffscreenRenderer.
        using RaviaEncodedImage png = offscreen.RenderComponentToPng(scene);
        Assert.True(png.ByteLength > 100);
        Assert.Equal((byte)0x89, png.AsSpan()[0]);
        Assert.Equal((byte)'P', png.AsSpan()[1]);
        Assert.True(mock.PresentedFrameCount >= 1);

        // 2. RenderToRgba8 with direct FrameBuilder <GpuViewport> also exercises ViewportSlots cleanup.
        var directVp = new UploadRgba8Viewport { R = 10, G = 180, B = 240 };
        byte[] directRgba = new byte[offscreen.RequiredRgba8ByteLength];
        _ = offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenGpuViewport(in s, directVp, componentId: 1, stableKey: 7);
            b.CloseGpuViewport();
        }, directRgba);

        Assert.True(directVp.LastUploadSucceeded);
        int centerPx = ((120 * 320) + 160) * 4;
        Assert.InRange(directRgba[centerPx], 5, 15);
        Assert.InRange(directRgba[centerPx + 1], 175, 185);
        Assert.InRange(directRgba[centerPx + 2], 235, 245);
    }

    [Fact]
    public void HeadlessExternalViewport_SteadyStateUpload_ZeroGc()
    {
        using var headless = new RaviaHeadlessRenderer(64, 64);
        var opts = new GpuViewportOptions(GpuViewportDepthFormat.None, 1, GpuViewportFlags.ExternalBacking);
        GpuViewportHandle handle = headless.CreateViewport(in opts);
        Assert.True(headless.TryResizeViewport(handle, 64, 64));

        byte[] pixels = new byte[64 * 64 * 4];
        pixels.AsSpan().Fill(128);

        // Warmup
        for (int i = 0; i < 4; i++)
        {
            Assert.True(headless.TryUploadViewportRgba8(handle, pixels, 64, 64, 64 * 4, GpuViewportFlags.PremultipliedAlpha));
            headless.PollExternalViewportRetirements();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            Assert.True(headless.TryUploadViewportRgba8(handle, pixels, 64, 64, 64 * 4, GpuViewportFlags.PremultipliedAlpha));
            headless.PollExternalViewportRetirements();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);

        headless.ClearExternalViewportBacking(handle);
        headless.DestroyViewport(handle);
    }

    [Fact]
    public void GpuViewportManagerExternal_SharedPeersCapacitySignal_AndGuardPaths()
    {
        using var headless = new RaviaHeadlessRenderer(32, 32);
        using var ctx1 = new RaviaGpuContext();
        using var ctx2 = new RaviaGpuContext();
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        using var mgr1 = new GpuViewportManager(headless);
        using var mgr2 = new GpuViewportManager(headless);

        var host1 = new ComponentHost();
        host1.AttachPlatformServices(ctx1, clipboard: null, images: null);
        host1.AttachViewportManager(mgr1);
        var host2 = new ComponentHost();
        host2.AttachPlatformServices(ctx2, clipboard: null, images: null);
        host2.AttachViewportManager(mgr2);

        // Tight budget so mgr1's external backing fills it and mgr2 awaits capacity.
        headless.SetViewportBudget(32 * 32 * 4);
        var vp1 = new UploadRgba8Viewport { R = 100, G = 150, B = 200 };
        var vp2 = new UploadRgba8Viewport { R = 50, G = 200, B = 100 };

        InteractionSnapshot interaction = default;
        host1.BeginRenderFrame();
        FrameBuilder fb1 = arena1.BeginFrame(32f, 32f, 1f, in interaction, host1);
        Style s = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) };
        _ = fb1.OpenGpuViewport(in s, vp1, componentId: 1, stableKey: 1);
        fb1.CloseGpuViewport();
        ctx1.ComputeLayout(arena1);
        mgr1.PrepareViewports(arena1, host1.ViewportSlots);
        Assert.True(vp1.LastUploadSucceeded);

        int mgr2Wakes = 0;
        mgr2.SetWakeup(() => mgr2Wakes++);
        host2.BeginRenderFrame();
        FrameBuilder fb2 = arena2.BeginFrame(32f, 32f, 1f, in interaction, host2);
        _ = fb2.OpenGpuViewport(in s, vp2, componentId: 2, stableKey: 2);
        fb2.CloseGpuViewport();
        ctx2.ComputeLayout(arena2);
        mgr2.PrepareViewports(arena2, host2.ViewportSlots);
        Assert.False(vp2.LastUploadSucceeded);

        // Clearing mgr1's external backing frees VRAM and wakes peer mgr2 awaiting capacity!
        vp1.ClearOnNextRender = true;
        mgr1.RequestRedraw();
        mgr1.PrepareViewports(arena1, host1.ViewportSlots);
        Assert.True(mgr2Wakes >= 1);

        // Guard paths: invalid handles & disposed manager no-ops.
        mgr1.ClearExternalBacking(GpuViewportHandle.None);
        host1.ViewportSlots.Clear();
        host2.ViewportSlots.Clear();
        mgr1.Dispose();
        mgr1.PollExternalRetirements();
        mgr1.ClearExternalBacking(new GpuViewportHandle(1, 1));
    }

    [Fact]
    public void RaviaGpuSurface_ExternalViewport_UploadRgba8_Budget_Clear_AndPoll()
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return;
        }

        nint caMetalLayer = VideoAndNativeHostTests.AppleMp4TestDecoder.CreateCaMetalLayer();
        Assert.NotEqual(0, caMetalLayer);
        try
        {
            var desc = new RaviaSurfaceDesc
            {
                NativeHandlePrimary = caMetalLayer,
                NativeHandleSecondary = 0,
                Kind = RaviaSurfaceKind.CoreAnimationLayer,
                PresentMode = RaviaPresentMode.FifoVsync,
                PhysicalWidth = 64,
                PhysicalHeight = 64,
                DpiScale = 1f,
                Flags = RaviaSurfaceFlags.None,
            };

            using var surface = new RaviaGpuSurface(in desc);
            var opts = new GpuViewportOptions(GpuViewportDepthFormat.None, 1, GpuViewportFlags.ExternalBacking | GpuViewportFlags.PremultipliedAlpha);
            GpuViewportHandle handle = surface.CreateViewport(in opts);
            Assert.True(handle.IsValid);
            Assert.True(surface.TryResizeViewport(handle, 32, 32));

            // Null/empty guards return false cleanly without throwing.
            Assert.False(surface.TryImportAppleIoSurface(GpuViewportHandle.None, 0, 4, 4, GpuViewportFlags.None));
            Assert.False(surface.TryImportAppleIoSurface(handle, 0, 4, 4, GpuViewportFlags.None));
            Assert.False(surface.TryUploadViewportRgba8(GpuViewportHandle.None, ReadOnlySpan<byte>.Empty, 4, 4, 16, GpuViewportFlags.None));
            Assert.False(surface.TryUploadViewportRgba8(handle, ReadOnlySpan<byte>.Empty, 4, 4, 16, GpuViewportFlags.None));

            // Valid upload + over-budget rejection + poll + clear + invalid handle no-op.
            byte[] rgba = new byte[16 * 16 * 4];
            rgba.AsSpan().Fill(200);
            Assert.True(surface.TryUploadViewportRgba8(handle, rgba, 16, 16, 16 * 4, GpuViewportFlags.PremultipliedAlpha));
            surface.PollExternalViewportRetirements();

            surface.SetViewportBudget(4096);
            byte[] big = new byte[64 * 64 * 4];
            Assert.False(surface.TryUploadViewportRgba8(handle, big, 64, 64, 64 * 4, GpuViewportFlags.PremultipliedAlpha));
            surface.SetViewportBudget(32UL * 1024UL * 1024UL);

            surface.ClearExternalViewportBacking(handle);
            surface.ClearExternalViewportBacking(GpuViewportHandle.None);
            surface.DestroyViewport(handle);
            // Clearing an already-destroyed handle ignores InvalidHandle cleanly.
            surface.ClearExternalViewportBacking(handle);

            // After Dispose(), Clear and Poll are safe no-ops.
            surface.Dispose();
            surface.ClearExternalViewportBacking(handle);
            surface.PollExternalViewportRetirements();
        }
        finally
        {
            VideoAndNativeHostTests.AppleMp4TestDecoder.ReleaseObjC(caMetalLayer);
        }
    }

    private sealed class OffscreenMapScene(MapLibreController ctrl) : RaviaComponent
    {
        private static readonly RenderFragmentDelegate RenderMarkersDelegate =
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                ((OffscreenMapScene)owner).RenderMarker(ref fb, ownerId);

        private static readonly RenderFragmentDelegate RenderPinBoxDelegate =
            static (object _, scoped ref FrameBuilder mb, ComponentId _, uint _) =>
            {
                Style pin = Style.Default with
                {
                    Width = Dimension.Px(36f),
                    Height = Dimension.Px(36f),
                    Background = ColorToken.FromHexRgba(0xEF44_44FFu),
                    BorderRadius = Corners.All(18f),
                };
                _ = mb.OpenBox(in pin);
                mb.CloseBox();
            };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            MapLibreView view = GetOrMount(ref b, selfId, 1u, 1u, static () => new MapLibreView(), out ComponentId vId);
            view.Controller = ctrl;
            view.StyleUrl = MapLibreStylePresets.SpotgideStyleUrl;
            view.ShowScaleBar = true;
            view.ShowHeadingPuck = true;
            view.UserLocation = new MapLocationFix(new GeoPoint(50.0647, 19.9450), HeadingDegrees: 45.0, AccuracyMeters: 25.0);
            view.ChildContent = new RenderFragment(this, selfId, RenderMarkersDelegate);
            b.RenderChild(view, vId, paramsChanged: false, forceRender: true);
        }

        private void RenderMarker(scoped ref FrameBuilder fb, ComponentId ownerId)
        {
            MapMarker marker = GetOrMount(ref fb, ownerId, 2u, 1u, static () => new MapMarker(), out ComponentId mId);
            marker.Latitude = 50.0647;
            marker.Longitude = 19.9450;
            marker.Width = 36f;
            marker.Height = 36f;
            marker.ChildContent = new RenderFragment(this, ownerId, RenderPinBoxDelegate);
            fb.RenderChild(marker, mId, paramsChanged: false, forceRender: true);
        }

        private static TChild GetOrMount<TChild>(
            ref FrameBuilder b,
            ComponentId parentId,
            uint callSiteId,
            uint stableKey,
            Func<TChild> factory,
            out ComponentId childId)
            where TChild : RaviaComponent
        {
            if (!b.TryGetChild(parentId, callSiteId, stableKey, out TChild? child, out childId))
            {
                child = factory();
                childId = b.MountChild(parentId, callSiteId, stableKey, child);
            }

            return child;
        }
    }
}
