using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6a2CameraTests
{
    private sealed class CameraHostRoot : RaviaComponent
    {
        public CameraFacing Facing { get; set; } = CameraFacing.Back;
        public CameraPreviewMode PreviewMode { get; set; } = CameraPreviewMode.GpuViewport;
        public BarcodeFormat BarcodeFormats { get; set; } = BarcodeFormat.None;
        public StyleOverride CameraStyle { get; set; }
        public bool Active { get; set; } = true;
        public bool Torch { get; set; }
        public bool MountCamera { get; set; } = true;
        public CameraView? MountedCamera { get; private set; }
        public List<BarcodeDetection> Barcodes { get; } = [];
        public List<CameraState> States { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenCol(in root, selfId.Value);
            if (MountCamera)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out CameraView? cam, out ComponentId camId))
                {
                    cam = new CameraView
                    {
                        OnBarcodeDetected = new RaviaCallback<BarcodeDetection>(
                            this,
                            static (owner, d) => ((CameraHostRoot)owner).Barcodes.Add(d)),
                        OnStateChanged = new RaviaCallback<CameraState>(
                            this,
                            static (owner, s) => ((CameraHostRoot)owner).States.Add(s)),
                    };
                    camId = b.MountChild(selfId, 1u, 0u, cam);
                }

                cam.Facing = Facing;
                cam.PreviewMode = PreviewMode;
                cam.BarcodeFormats = BarcodeFormats;
                cam.Style = CameraStyle;
                cam.Active = Active;
                cam.Torch = Torch;
                MountedCamera = cam;
                b.RenderChild(cam, camId, paramsChanged: false, forceRender: true);
            }
            else
            {
                MountedCamera = null;
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void UseCamera_RegistersICameraService_AndUnsupportedFallbackIsSafe()
    {
        var custom = new InMemoryCameraService();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseCamera(custom)
            .UseRoot(_ => new CameraHostRoot())
            .BuildConfiguration();

        using var hostContext = new HeadlessBridgeHostContext("CamTest", 200f, 200f);
        using var externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction);
        hostContext.AttachExternalTextureHost(externalTextures);
        var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostContext, bridge, externalTextures, disposables);

        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? svc));
        Assert.Same(custom, svc);
        Assert.True(svc.IsSupported);
        Assert.NotEmpty(svc.GetAvailableDevices());

        // Default unsupported fallback degrades safely.
        ICameraService unsupported = UnsupportedCameraService.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.Empty(unsupported.GetAvailableDevices());
        using ICameraSession sess = unsupported.CreateSession(new CameraOptions(), externalTextures);
        Assert.Equal(CameraState.Unavailable, sess.State);
        Assert.False(sess.TrySetTorch(true));
        Assert.True(sess.StartAsync().IsCompletedSuccessfully);
        Assert.True(sess.StopAsync().IsCompletedSuccessfully);

        bridge.Dispose();
    }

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
