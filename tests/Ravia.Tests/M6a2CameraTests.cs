using Ravia.Camera;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6a2CameraTestsSupport;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6a2CameraTests
{
    [Fact]
    public async Task CameraView_GpuViewportMode_RendersLivePixelsDeliversBarcodesPausesAndZeroGc()
    {
        var cameraService = new InMemoryCameraService();
        var root = new CameraHostRoot
        {
            Facing = CameraFacing.Back,
            PreviewMode = CameraPreviewMode.GpuViewport,
            BarcodeFormats = BarcodeFormat.QrCode,
            CameraStyle = StyleOverride.Empty.WithWidth(Dimension.Px(120f)).WithHeight(Dimension.Px(120f)),
            Active = true,
        };

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a2 Camera Test")
            .UseInitialSize(160f, 160f)
            .UseCamera(cameraService)
            .UseRoot(_ => root);

        using RaviaTestHost testHost = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 160f,
                LogicalHeight = 160f,
                EnableGpuRendering = true,
            });

        // Initial render starts session and mounts <GpuViewport>.
        InMemoryCameraSession? session = cameraService.LatestSession;
        Assert.NotNull(session);
        Assert.Equal(CameraState.Running, session.State);
        Assert.Equal(1, session.StartCount);
        Assert.Equal(CameraPreviewMode.GpuViewport, session.ActivePreviewMode);
        Assert.NotNull(session.PreviewViewport);

        // Push vivid cyan RGBA8 frame and verify non-black GPU output pixels.
        byte[] frameBytes = new byte[4 * 4 * 4];
        for (int i = 0; i < frameBytes.Length; i += 4)
        {
            frameBytes[i] = 10;
            frameBytes[i + 1] = 220;
            frameBytes[i + 2] = 240;
            frameBytes[i + 3] = 255;
        }

        Assert.True(session.PushTestRgba8Frame(frameBytes, 4, 4));
        _ = testHost.Pump();

        RgbaImage shot = await testHost.CaptureScreenshotAsync();
        bool sawCyanPixel = false;
        for (int i = 0; i < shot.Pixels.Length; i += 4)
        {
            if (shot.Pixels[i + 1] > 180 && shot.Pixels[i + 2] > 200)
            {
                sawCyanPixel = true;
                break;
            }
        }

        Assert.True(sawCyanPixel, "Expected non-black cyan camera pixels in headless GPU readback.");

        // Inject barcode and verify UI-thread callback delivery on next render.
        Assert.True(session.EmitBarcode("ravia://ok", BarcodeFormat.QrCode, 1700000000000L));
        _ = testHost.Pump();
        Assert.Single(root.Barcodes);
        Assert.Equal("ravia://ok", root.Barcodes[0].RawValue);

        // Torch toggle forwards to active session.
        root.Torch = true;
        testHost.ComponentHost.MarkComponentDirty(testHost.ComponentHost.RootId);
        _ = testHost.Pump();
        Assert.True(session.TorchEnabled);

        // Steady-state 0 B GC across 32 forced renders.
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                testHost.ComponentHost.MarkComponentDirty(testHost.ComponentHost.RootId);
                _ = testHost.Pump();
            },
            warmupIterations: 6,
            measuredIterations: 32,
            label: "M6a2CameraViewRenderLoop");

        // Setting Active = false stops capture cleanly (0.0% idle CPU).
        root.Active = false;
        testHost.ComponentHost.MarkComponentDirty(testHost.ComponentHost.RootId);
        _ = testHost.Pump();
        // Drain the single dirty frame queued by StateChanged(Paused), then verify 0 idle frames.
        _ = testHost.Pump();
        Assert.Equal(CameraState.Paused, session.State);
        Assert.Equal(1, session.StopCount);

        int framesBeforeIdle = testHost.Controller.TotalPresentedFrames;
        _ = testHost.Pump();
        _ = testHost.Pump();
        Assert.Equal(framesBeforeIdle, testHost.Controller.TotalPresentedFrames);

        // Unmounting disposes the session.
        root.MountCamera = false;
        testHost.ComponentHost.MarkComponentDirty(testHost.ComponentHost.RootId);
        _ = testHost.Pump();
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public void CameraView_NativeUnderlayMode_AttachesUnderlayOrDegradesGracefully()
    {
        // 1. With underlay surface available: mounts NativeUnderlay.
        var underlayCam = new InMemoryCameraService(supportNativeUnderlay: true);
        var root1 = new CameraHostRoot { PreviewMode = CameraPreviewMode.NativeUnderlay };
        using (RaviaTestHost host1 = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseCamera(underlayCam).UseRoot(_ => root1),
            new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 160f }))
        {
            Assert.NotNull(underlayCam.LatestSession);
            Assert.Equal(CameraPreviewMode.NativeUnderlay, underlayCam.LatestSession.ActivePreviewMode);
            Assert.NotNull(underlayCam.LatestSession.UnderlaySurface);
        }

        // 2. Without underlay surface: gracefully degrades to GpuViewport.
        var fallbackCam = new InMemoryCameraService(supportNativeUnderlay: false);
        var root2 = new CameraHostRoot { PreviewMode = CameraPreviewMode.NativeUnderlay };
        using (RaviaTestHost host2 = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseCamera(fallbackCam).UseRoot(_ => root2),
            new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 160f }))
        {
            Assert.NotNull(fallbackCam.LatestSession);
            Assert.Equal(CameraPreviewMode.GpuViewport, fallbackCam.LatestSession.ActivePreviewMode);
            Assert.NotNull(fallbackCam.LatestSession.PreviewViewport);
        }
    }

    [Fact]
    public async Task InMemoryCameraService_PermissionDeniedFrontTorchDisposedAndOptionSwap_HandledCleanly()
    {
        var cam = new InMemoryCameraService { DenyPermission = true };
        Assert.NotEmpty(cam.GetAvailableDevices());
        Assert.Contains(cam.GetAvailableDevices(), d => d.Facing == CameraFacing.Back && d.HasTorch);
        Assert.Contains(cam.GetAvailableDevices(), d => d.Facing == CameraFacing.Front && !d.HasTorch);

        using var externalTextures = new ExternalTextureHost();
        using var denied = (InMemoryCameraSession)cam.CreateSession(
            new CameraOptions(CameraFacing.Front, CameraPreviewMode.GpuViewport, BarcodeFormat.QrCode),
            externalTextures);
        await denied.StartAsync();
        Assert.Equal(CameraState.PermissionDenied, denied.State);
        Assert.False(denied.TrySetTorch(true)); // Front camera has no torch
        Assert.False(denied.EmitBarcode("blocked", BarcodeFormat.QrCode)); // Not running
        await denied.StopAsync();
        denied.Dispose();
        denied.Dispose(); // Idempotent dispose
        Assert.False(denied.TrySetTorch(true));
        Assert.False(denied.PushTestRgba8Frame(new byte[16], 2, 2));
        Assert.False(denied.EmitBarcode("after-dispose", BarcodeFormat.QrCode));
        await denied.StartAsync();
        await denied.StopAsync();

        // Option change recreates session cleanly & CurrentState tracks active session.
        cam.DenyPermission = false;
        var root = new CameraHostRoot { Facing = CameraFacing.Back, Active = true };
        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseCamera(cam).UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 160f });
        Assert.Equal(CameraState.Running, root.MountedCamera!.CurrentState);
        Assert.Equal(2, cam.Sessions.Count);

        root.Facing = CameraFacing.Front;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.Equal(3, cam.Sessions.Count);
        Assert.Equal(CameraFacing.Front, cam.LatestSession!.Options.Facing);
    }
}
