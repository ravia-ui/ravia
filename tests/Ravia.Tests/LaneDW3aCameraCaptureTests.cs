using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW3aCameraCaptureTestsSupport;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3a Pass 2 — Must-Fail #5 (camera capture API, binary compatibility, device table, stream plan, result
/// rows, lens switching without recreate) and the camera half of Must-Fail #7 (microphone arbitration).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aCameraCaptureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ravia-lanedw3a-camera-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- MF #5: <CameraView> wiring ----

    [Fact]
    public void CameraView_DoesNotSubscribeRecordingCompleted_WithoutVideoCapability()
    {
        var legacyService = new LegacyService(CameraCapabilities.None);
        var root = new CaptureHostRoot();
        using (RaviaTestHost host = CreateHost(legacyService, root))
        {
            Assert.NotNull(legacyService.Latest);
            Assert.Equal(0, legacyService.Latest.RecordingAdds);
        }

        var videoService = new LegacyService(CameraCapabilities.Video);
        var root2 = new CaptureHostRoot { Modes = CameraCaptureModes.Video };
        using (RaviaTestHost host2 = CreateHost(videoService, root2))
        {
            Assert.NotNull(videoService.Latest);
            Assert.Equal(1, videoService.Latest.RecordingAdds);
        }

        Assert.Equal(1, videoService.Latest.RecordingRemoves);
    }

    [Fact]
    public async Task CameraView_DeviceIdChange_SwitchesLensWithoutRecreate_ModesChangeRecreates_DeliversRecording()
    {
        var service = new InMemoryCameraService { Arbiter = new MicrophoneArbiter(), OutputDirectory = _dir };
        var root = new CaptureHostRoot { Modes = CameraCaptureModes.Photo | CameraCaptureModes.Video, DeviceId = "back-0" };
        using RaviaTestHost host = CreateHost(service, root);

        InMemoryCameraSession? session = service.LatestSession;
        Assert.NotNull(session);
        Assert.Equal("back-0", session.ActiveDeviceId);
        Assert.Equal(CameraCaptureModes.Photo | CameraCaptureModes.Video, session.Options.CaptureModes);

        root.DeviceId = "front-0";
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.Single(service.Sessions);
        Assert.Equal(1, session.SwitchCount);
        Assert.Equal("front-0", session.ActiveDeviceId);

        CameraView camera = root.Camera!;
        Assert.Same(session, camera.Session);
        CameraPhotoResult photo = await camera.CapturePhotoAsync();
        Assert.Equal(CameraCaptureStatus.Succeeded, photo.Status);
        Assert.True(File.Exists(photo.FilePath));

        Assert.Equal(CameraCaptureStatus.Succeeded, await camera.StartRecordingAsync(
            new CameraRecordingOptions(IncludeAudio: false, MaxDuration: TimeSpan.FromSeconds(30))));
        Assert.True(camera.IsRecording);
        Assert.True(session.SimulateRecordingElapsed(TimeSpan.FromSeconds(31)));
        _ = host.Pump();
        CameraRecordingResult delivered = Assert.Single(root.Recordings);
        Assert.Equal(CameraRecordingStopReason.MaxDurationReached, delivered.StopReason);

        // A faulted session is recreated on the requested device instead of switching in place.
        session.SimulateFault();
        _ = host.Pump();
        Assert.Equal(CameraState.Faulted, session.State);
        root.DeviceId = "back-0";
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.Equal(2, service.Sessions.Count);
        Assert.True(session.IsDisposed);
        session = service.LatestSession!;
        Assert.Equal("back-0", session.ActiveDeviceId);
        Assert.Equal(0, session.SwitchCount);

        // Unknown device: the switch fails, so the view recreates the session on the next render.
        root.DeviceId = "missing";
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        _ = host.Pump();
        Assert.Equal(3, service.Sessions.Count);
        Assert.True(session.IsDisposed);

        root.DeviceId = "back-0";
        root.Modes = CameraCaptureModes.Photo;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.Equal(4, service.Sessions.Count);
        Assert.Equal(CameraCaptureModes.Photo, service.LatestSession!.Options.CaptureModes);
        Assert.Equal(CameraCaptureStatus.Unsupported, await camera.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        Assert.Equal(CameraCaptureStatus.NotRunning, (await camera.StopRecordingAsync()).Status);
    }

    [Fact]
    public void ZeroGc_CameraViewWithActiveCaptureSession_120Frames()
    {
        var service = new InMemoryCameraService { Arbiter = new MicrophoneArbiter(), OutputDirectory = _dir };
        var root = new CaptureHostRoot { Modes = CameraCaptureModes.Photo | CameraCaptureModes.Video, DeviceId = "back-0" };
        using RaviaTestHost host = CreateHost(service, root);
        InMemoryCameraSession? session = service.LatestSession;
        Assert.NotNull(session);
        Assert.Equal(CameraState.Running, session.State);

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
                _ = host.Pump();
            },
            warmupIterations: 8,
            measuredIterations: 120,
            label: "LaneDW3aCameraViewCaptureSession");
        Assert.Single(service.Sessions);
        Assert.Equal(0, session.SwitchCount);
    }

    internal static RaviaTestHost CreateHost(ICameraService service, RaviaComponent root) =>
        RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseInitialSize(160f, 160f).UseCamera(service).UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 160f, LogicalHeight = 160f, EnableGpuRendering = true });

    /// <summary>Root hosting one <see cref="CameraView"/> with capture parameters.</summary>
    internal sealed class CaptureHostRoot : RaviaComponent
    {
        public CameraCaptureModes Modes { get; set; }

        public string? DeviceId { get; set; }

        public CameraView? Camera { get; private set; }

        public List<CameraRecordingResult> Recordings { get; } = [];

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
            if (!b.TryGetChild(selfId, 1u, 0u, out CameraView? cam, out ComponentId camId))
            {
                cam = new CameraView
                {
                    OnRecordingCompleted = new RaviaCallback<CameraRecordingResult>(
                        this,
                        static (owner, r) => ((CaptureHostRoot)owner).Recordings.Add(r)),
                };
                camId = b.MountChild(selfId, 1u, 0u, cam);
            }

            cam.Style = StyleOverride.Empty.WithWidth(Dimension.Px(120f)).WithHeight(Dimension.Px(120f));
            cam.CaptureModes = Modes;
            cam.DeviceId = DeviceId;
            Camera = cam;
            b.RenderChild(cam, camId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    private sealed class LegacyService(CameraCapabilities capabilities) : ICameraService
    {
        public LegacySession? Latest { get; private set; }

        public bool IsSupported => true;

        public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() => [];

        public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null) =>
            Latest = new LegacySession(capabilities);
    }
}
