using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Camera.Web;
using Ravia.Video;
using Ravia.Video.Web;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bVideoAndCameraTests
{
    private sealed class VideoHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public string? Source = "https://cdn.example.invalid/stream.m3u8";
        public VideoController Controller = new();
        public bool? Playing { get; set; }
        public bool? Muted { get; set; }
        public bool ShowControls = true;
        public bool Mounted = true;
        public bool UseCustomControls;
        public int StateChanges;
        public UiCommand LastTogglePlayCommand;
        public UiCommand LastToggleMuteCommand;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out Ravia.Video.Video? child, out ComponentId childId))
            {
                child = new Ravia.Video.Video();
                childId = b.MountChild(id, 1u, 1u, child);
            }

            child.Source = Source;
            child.Controller = Controller;
            child.Playing = Playing;
            child.Muted = Muted;
            child.ShowControls = ShowControls;
            child.OnStateChanged = _ => StateChanges++;
            child.Controls = UseCustomControls
                ? new RenderFragment<VideoControlsContext>(
                    this,
                    id,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in VideoControlsContext ctx) =>
                    {
                        var self = (VideoHostComponent)owner;
                        self.LastTogglePlayCommand = ctx.TogglePlay;
                        self.LastToggleMuteCommand = ctx.ToggleMute;
                        _ = fb.Box(Style.Default, ownerId.Value, 100u);
                    })
                : default;
            b.RenderChild(child, childId, paramsChanged: true);
        }
    }

    private sealed class CameraHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool Mounted = true;
        public bool Active = true;
        public bool Torch { get; set; }
        public CameraFacing Facing = CameraFacing.Back;
        public string? DeviceId { get; set; }
        public BarcodeFormat BarcodeFormats = BarcodeFormat.QrCode;
        public CameraCaptureModes CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video;
        public CameraView? LastView;
        public int BarcodeCount;
        public string? LastBarcodeValue;
        public int StateChangeCount;
        public CameraRecordingResult? LastRecording;

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!Mounted)
            {
                return;
            }

            if (!b.TryGetChild(id, 1u, 1u, out CameraView? view, out ComponentId viewId))
            {
                view = new CameraView();
                viewId = b.MountChild(id, 1u, 1u, view);
            }

            LastView = view;
            view.Active = Active;
            view.Torch = Torch;
            view.Facing = Facing;
            view.DeviceId = DeviceId;
            view.BarcodeFormats = BarcodeFormats;
            view.CaptureModes = CaptureModes;
            view.OnBarcodeDetected = new RaviaCallback<BarcodeDetection>(this, static (o, d) =>
            {
                var self = (CameraHostComponent)o;
                self.BarcodeCount++;
                self.LastBarcodeValue = d.RawValue;
            });
            view.OnStateChanged = new RaviaCallback<CameraState>(this, static (o, _) => ((CameraHostComponent)o).StateChangeCount++);
            view.OnRecordingCompleted = new RaviaCallback<CameraRecordingResult>(this, static (o, r) => ((CameraHostComponent)o).LastRecording = r);
            b.RenderChild(view, viewId, paramsChanged: true);
        }
    }

    // MF-1: Web <Video> controller, HLS native vs hls.js, custom Controls suppression, null source clear,
    // PiP, MediaSession, demand-frame wakeup, and post-prune unmount teardown.
    [Fact]
    public async Task VideoAdapter_SyncsControllerHlsPipMediaSessionControlsAndPostPruneUnmount()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebVideoInterop { IsNativeHlsSupported = false };
        int wakeups = 0;

        host.UseWebVideo(
            new WebVideoOptions
            {
                EnableHls = true,
                EnablePictureInPicture = true,
                EnableMediaSession = true,
                DefaultMediaSessionArtist = "Ravia Demo",
            },
            interop,
            onAfterEvent: () => wakeups++);

        var root = new VideoHostComponent();
        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.Equal(1, interop.ActivePlayerCount);
        uint videoCompId = FindSingleVideoComponentId(interop);
        Assert.True(interop.TryGetPlayer(videoCompId, out InMemoryWebVideoInterop.PlayerRecord? rec));
        Assert.NotNull(rec);
        Assert.True(rec!.UseHlsJs); // MF-1: .m3u8 uses hls.js when !IsNativeHlsSupported
        Assert.True(rec.ShowControls);
        Assert.Equal($"video:{videoCompId}", interop.MediaSessionOwner);

        // Verify DOM <video> does NOT set raw .m3u8 src when UseHlsJs is active
        string htmlHls = backend.RenderHtmlSnapshot();
        Assert.Contains("<video", htmlHls, StringComparison.Ordinal);
        Assert.DoesNotContain("stream.m3u8", htmlHls, StringComparison.Ordinal);

        // Imperative controller Play/Pause/Seek/SetMuted + telemetry sync
        root.Controller.Play();
        root.Controller.SetMuted(false);
        root.Controller.Seek(15.5);
        host.RenderFrame();
        Assert.True(rec.Playing);
        Assert.False(rec.Muted);
        Assert.True(rec.SeekCount >= 1);

        root.Controller.Pause();
        host.RenderFrame();
        Assert.False(rec.Playing);

        root.Controller.Play();
        host.RenderFrame();
        Assert.True(rec.Playing);

        interop.SimulateTelemetry(videoCompId, new WebVideoTelemetry(VideoPlaybackState.Playing, 15.5, 120.0, 1920, 1080, false));
        Assert.Equal(VideoPlaybackState.Playing, root.Controller.State);
        Assert.Equal(15.5, root.Controller.PositionSeconds, precision: 2);
        Assert.Equal(120.0, root.Controller.DurationSeconds, precision: 2);
        Assert.Equal(1920u, root.Controller.VideoWidth);
        Assert.True(wakeups > 0);

        // Picture-in-Picture via IWebVideoControllerService
        Assert.True(bridge.TryGetService<IWebVideoControllerService>(out IWebVideoControllerService? pipService));
        Assert.True(await pipService!.TryEnterPictureInPictureAsync(root.Controller));
        Assert.True(pipService.IsInPictureInPicture(root.Controller));
        Assert.True(await pipService.TryExitPictureInPictureAsync(root.Controller));
        Assert.False(pipService.IsInPictureInPicture(root.Controller));

        // Custom Controls must suppress native browser controls AND UiCommand TogglePlay/ToggleMute must sync!
        root.UseCustomControls = true;
        root.TriggerRender();
        host.RenderFrame();
        Assert.False(rec.ShowControls);
        Assert.True(root.LastTogglePlayCommand.IsValid);
        Assert.True(root.LastToggleMuteCommand.IsValid);

        // Dispatch VideoControlsContext TogglePlay & ToggleMute UiCommands through ComponentHost!
        var clickEvent = new UiEvent(UiEventKind.Click);
        Assert.True(host.Components.DispatchEvent(root.LastTogglePlayCommand.Target, root.LastTogglePlayCommand.SlotId, in clickEvent));
        host.RenderFrame();
        Assert.False(rec.Playing);

        Assert.True(host.Components.DispatchEvent(root.LastToggleMuteCommand.Target, root.LastToggleMuteCommand.SlotId, in clickEvent));
        host.RenderFrame();
        Assert.True(rec.Muted);

        // Clearing Source to null must clear JS player source
        root.Source = null;
        root.TriggerRender();
        host.RenderFrame();
        Assert.True(string.IsNullOrEmpty(rec.SourceUrl));

        // Unmounting <Video> must deterministically detach via post-prune sweep (0 leaks)
        root.Mounted = false;
        root.TriggerRender();
        host.RenderFrame();
        Assert.Equal(0, interop.ActivePlayerCount);
        Assert.Equal(1, interop.DetachCount);
    }

    [Fact]
    public void VideoAdapter_NativeHlsSupportedUsesDirectVideoSource()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebVideoInterop { IsNativeHlsSupported = true };
        host.UseWebVideo(interop: interop);

        var root = new VideoHostComponent();
        host.MountRoot(root, "#app");
        host.RenderFrame();

        uint compId = FindSingleVideoComponentId(interop);
        Assert.True(interop.TryGetPlayer(compId, out InMemoryWebVideoInterop.PlayerRecord? rec));
        Assert.False(rec!.UseHlsJs);
        string htmlNative = backend.RenderHtmlSnapshot();
        Assert.Contains("stream.m3u8", htmlNative, StringComparison.Ordinal);
    }

    [Fact]
    public void VideoAdapter_F1_RemountWithNewKey_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebVideoInterop { IsNativeHlsSupported = true };
        var controller = new VideoController();
        host.UseWebVideo(interop: interop);

        var root = new MultiVideoHostComponent(
            new MultiVideoItem { Key = 1u, Controller = controller });
        host.MountRoot(root, "#app");
        host.RenderFrame();

        uint firstId = FindSingleVideoComponentId(interop);

        root.First.Key = 2u;
        root.TriggerRender();
        host.RenderFrame();

        Assert.Equal(1, interop.ActivePlayerCount);
        Assert.Equal(1, interop.DetachCount);
        uint secondId = FindSingleVideoComponentId(interop);
        Assert.NotEqual(firstId, secondId);
        Assert.True(interop.TryGetPlayer(secondId, out InMemoryWebVideoInterop.PlayerRecord? secondRec));
        Assert.NotNull(secondRec);

        // Paused seek must immediately reach the remounted session via its wakeup without another render.
        controller.Seek(4.5);

        Assert.Equal(1, secondRec!.SeekCount);
        Assert.Equal(4.5, secondRec.Telemetry.PositionSeconds, precision: 2);
        Assert.Equal(4.5, controller.PositionSeconds, precision: 2);
        Assert.False(controller.HasPendingSeek);
    }

    [Fact]
    public void VideoAdapter_F1_SharedController_SurvivorKeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebVideoInterop { IsNativeHlsSupported = true };
        var controller = new VideoController();
        host.UseWebVideo(interop: interop);

        var root = new MultiVideoHostComponent(
            new MultiVideoItem { Key = 1u, Controller = controller },
            new MultiVideoItem { Key = 2u, Controller = controller });
        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.Equal(2, interop.ActivePlayerCount);

        // Unmount the second (most-recently-attached) video; survivor must re-acquire seek wakeup.
        root.Second!.Mounted = false;
        root.TriggerRender();
        host.RenderFrame();

        Assert.Equal(1, interop.ActivePlayerCount);
        Assert.Equal(1, interop.DetachCount);
        uint survivorId = FindSingleVideoComponentId(interop);
        Assert.True(interop.TryGetPlayer(survivorId, out InMemoryWebVideoInterop.PlayerRecord? survivorRec));
        Assert.NotNull(survivorRec);

        controller.Seek(6.25);

        Assert.Equal(1, survivorRec!.SeekCount);
        Assert.Equal(6.25, survivorRec.Telemetry.PositionSeconds, precision: 2);
        Assert.Equal(6.25, controller.PositionSeconds, precision: 2);
        Assert.False(controller.HasPendingSeek);
    }

    [Fact]
    public void VideoAdapter_F1_ControllerMovedToEarlierVideo_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebVideoInterop { IsNativeHlsSupported = true };
        var controller = new VideoController();
        host.UseWebVideo(interop: interop);

        var firstItem = new MultiVideoItem { Key = 1u, Controller = null };
        var secondItem = new MultiVideoItem { Key = 2u, Controller = controller };
        var root = new MultiVideoHostComponent(firstItem, secondItem);
        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.Equal(2, interop.ActivePlayerCount);
        uint firstId = root.FirstId.Value;
        uint secondId = root.SecondId.Value;

        // Move controller from the later video to the earlier video in the same render pass.
        firstItem.Controller = controller;
        secondItem.Controller = null;
        root.TriggerRender();
        host.RenderFrame();

        Assert.True(interop.TryGetPlayer(firstId, out InMemoryWebVideoInterop.PlayerRecord? firstRec));
        Assert.True(interop.TryGetPlayer(secondId, out InMemoryWebVideoInterop.PlayerRecord? secondRec));
        Assert.NotNull(firstRec);
        Assert.NotNull(secondRec);

        controller.Seek(3.75);

        Assert.Equal(1, firstRec!.SeekCount);
        Assert.Equal(3.75, firstRec.Telemetry.PositionSeconds, precision: 2);
        Assert.Equal(0, secondRec!.SeekCount);
        Assert.Equal(3.75, controller.PositionSeconds, precision: 2);
        Assert.False(controller.HasPendingSeek);
    }

    private sealed class MultiVideoItem
    {
        public uint Key = 1u;
        public bool Mounted = true;
        public string? Source = "https://cdn.example.invalid/clip.mp4";
        public VideoController? Controller;
    }

    private sealed class MultiVideoHostComponent(MultiVideoItem first, MultiVideoItem? second = null)
        : RaviaComponent, IRaviaWebRenderable
    {
        public MultiVideoItem First { get; } = first;
        public MultiVideoItem? Second { get; } = second;
        public ComponentId FirstId { get; private set; }
        public ComponentId SecondId { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            FirstId = RenderItem(ref b, id, 1u, First);
            if (Second is not null)
            {
                SecondId = RenderItem(ref b, id, 2u, Second);
            }
        }

        private static ComponentId RenderItem(scoped ref WebTreeBuilder b, ComponentId id, uint callSite, MultiVideoItem item)
        {
            if (!item.Mounted)
            {
                return default;
            }

            if (!b.TryGetChild(id, callSite, item.Key, out Ravia.Video.Video? child, out ComponentId childId))
            {
                child = new Ravia.Video.Video();
                childId = b.MountChild(id, callSite, item.Key, child);
            }

            child.Source = item.Source;
            child.Controller = item.Controller;
            child.Playing = false;
            child.Muted = true;
            b.RenderChild(child, childId, paramsChanged: true);
            return childId;
        }
    }

    // MF-4: Web CameraView auto-registration, virtual capture paths (no /opfs/cache crash),
    // null <video src> (preserves srcObject), photo, MediaRecorder, BarcodeDetector fallback,
    // FIFO blob eviction, mobile track mute/end, and unmount teardown.
    [Fact]
    public async Task CameraAdapter_VirtualCapturePathsPhotoRecordingBarcodeEvictionAndUnmount()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var interop = new InMemoryWebCameraInterop();
        int wakeups = 0;

        // Auto-registers BrowserCameraService onto host.Components.Bridge without passing services explicitly!
        host.UseWebCamera(
            services: null,
            options: new WebCameraOptions { MaxRetainedBlobs = 2 },
            interop: interop,
            onAfterEvent: () => wakeups++);

        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? camService));
        Assert.True(bridge.TryGetService<IWebCameraBlobStore>(out IWebCameraBlobStore? blobStore));
        Assert.NotNull(camService);
        Assert.NotNull(blobStore);

        var browserCam = Assert.IsType<BrowserCameraService>(camService);
        IReadOnlyList<CameraDeviceInfo> devices = await browserCam.RefreshDevicesAsync();
        Assert.Equal(2, devices.Count);
        Assert.Equal(devices.Count, browserCam.GetAvailableDevices().Count);

        var root = new CameraHostComponent();
        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.NotNull(root.LastView);
        Assert.NotNull(root.LastView!.Session);
        Assert.True(root.LastView.Session!.UsesVirtualCapturePaths);
        Assert.Equal(CameraState.Running, root.LastView.CurrentState);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        // Critical: <CameraView> MUST emit <video> with empty/null src so srcObject is never clobbered
        string camHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("<video", camHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("src=\"http", camHtml, StringComparison.Ordinal);

        // Capture 3 photos with MaxRetainedBlobs == 2 -> virtual URIs, FIFO eviction revokes oldest!
        CameraPhotoResult p1 = await root.LastView.CapturePhotoAsync();
        CameraPhotoResult p2 = await root.LastView.CapturePhotoAsync();
        CameraPhotoResult p3 = await root.LastView.CapturePhotoAsync();
        Assert.Equal(CameraCaptureStatus.Succeeded, p1.Status);
        Assert.StartsWith(WebCameraBlobStore.SchemePrefix, p1.FilePath);
        Assert.Equal(2, blobStore!.RetainedCount);
        Assert.Single(interop.RevokedBlobIds);
        Assert.False(blobStore.TryGetObjectUrl(p1.FilePath!, out _));
        Assert.True(blobStore.TryGetObjectUrl(p3.FilePath!, out string? objUrl));
        Assert.StartsWith("blob:", objUrl);
        byte[]? photoBytes = await blobStore.ReadBytesAsync(p3.FilePath!);
        Assert.NotNull(photoBytes);
        Assert.True(blobStore.Download(p3.FilePath!));

        // Barcode event + demand-frame wakeup
        int sessionId = Assert.IsType<BrowserCameraSession>(root.LastView.Session).SessionId;
        interop.SimulateBarcode(sessionId, BarcodeFormat.QrCode, "https://ravia.dev/qr");
        host.RenderFrame();
        Assert.Equal(1, root.BarcodeCount);
        Assert.Equal("https://ravia.dev/qr", root.LastBarcodeValue);
        Assert.True(wakeups > 0);

        // Video recording with audio -> acquires & releases MicrophoneArbiter
        try
        {
            CameraCaptureStatus recStart = await root.LastView.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true));
            Assert.Equal(CameraCaptureStatus.Succeeded, recStart);
            Assert.True(root.LastView.IsRecording);
            Assert.Equal(MicrophoneClient.CameraRecording, MicrophoneArbiter.Shared.Owner);

            CameraRecordingResult recResult = await root.LastView.StopRecordingAsync();
            Assert.Equal(CameraCaptureStatus.Succeeded, recResult.Status);
            Assert.StartsWith(WebCameraBlobStore.SchemePrefix, recResult.FilePath);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
        }
        finally
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.CameraRecording);
        }

        // Mobile track mute/unmute/ended transitions
        interop.SimulateTrackEvent(sessionId, WebCameraEvents.TrackMuted);
        Assert.Equal(CameraState.Paused, root.LastView.CurrentState);
        interop.SimulateTrackEvent(sessionId, WebCameraEvents.TrackUnmuted);
        Assert.Equal(CameraState.Running, root.LastView.CurrentState);
        interop.SimulateTrackEvent(sessionId, WebCameraEvents.TrackEnded);
        Assert.Equal(CameraState.Faulted, root.LastView.CurrentState);

        // Unmount sweeps preview & disposes session cleanly
        root.Mounted = false;
        root.TriggerRender();
        host.RenderFrame();
        Assert.Equal(0, interop.ActiveSessionCount);
        Assert.Equal(0, interop.AttachedPreviewCount);
    }

    [Fact]
    public async Task CameraSession_MissingBarcodeDetectorDegradesGracefullyWithoutThrowing()
    {
        using var interop = new InMemoryWebCameraInterop { IsBarcodeDetectorSupported = false };
        using var service = new BrowserCameraService(interop);
        using ICameraSession session = service.CreateSession(new CameraOptions(BarcodeFormats: BarcodeFormat.All)
        {
            CaptureModes = CameraCaptureModes.Photo,
        });

        await session.StartAsync();
        Assert.Equal(CameraState.Running, session.State);
        Assert.Equal(CameraCapabilities.None, session.Capabilities & CameraCapabilities.BarcodeWithCapture);
        Assert.NotEqual(CameraCapabilities.None, session.Capabilities & CameraCapabilities.Photo);
    }

    [Fact]
    public async Task CameraHostRegistration_ReusesExistingBridgeServiceAndRevokesLateRecordingBlobOnDispose()
    {
        var bridge = new RaviaBridgeServices();
        using var interop = new InMemoryWebCameraInterop();
        bridge.UseWebCamera(interop: interop);
        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? originalService));

        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        // Calling host.UseWebCamera(bridge) with null options/interop MUST reuse originalService without disposing it!
        host.UseWebCamera(bridge);
        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? afterHostService));
        Assert.Same(originalService, afterHostService);

        // Late OnInteropRecordingStopped after session Dispose() revokes orphaned blob without throwing!
        var browserCam = Assert.IsType<BrowserCameraService>(originalService);
        var session = Assert.IsType<BrowserCameraSession>(browserCam.CreateSession(new CameraOptions
        {
            CaptureModes = CameraCaptureModes.Video,
        }));
        await session.StartAsync();
        int sid = session.SessionId;
        session.Dispose();
        // Should not throw or raise RecordingCompleted even if a late JS callback arrives, AND must revoke orphaned blob!
        bool raisedAfterDispose = false;
        session.RecordingCompleted += _ => raisedAfterDispose = true;
        interop.SimulateLateRecordingStopped(sid, "orphan.webm");
        Assert.False(raisedAfterDispose);
        Assert.Contains("orphan.webm", interop.RevokedBlobIds);

        // Cancelled StartAsync must reset session State to Idle (never stuck in Starting)
        using var cancelledSession = browserCam.CreateSession(new CameraOptions());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cancelledSession.StartAsync(cts.Token));
        Assert.Equal(CameraState.Idle, cancelledSession.State);

        // MountRoot remount regression (Clear() drops queued post-prune callbacks & allocates new RootId):
        // switching root component MUST sweep the prior camera preview and re-arm for rootB!
        var rootA = new CameraHostComponent();
        host.MountRoot(rootA, "#app");
        host.RenderFrame();
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        host.Components.Clear();
        var rootB = new CameraHostComponent();
        host.MountRoot(rootB, "#app");
        host.RenderFrame();
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        rootB.Mounted = false;
        rootB.TriggerRender();
        host.RenderFrame();
        Assert.Equal(0, interop.ActiveSessionCount);
        Assert.Equal(0, interop.AttachedPreviewCount);
    }

    // MF-5: Cross-package MicrophoneArbiter coordination (Audio <-> Camera, IncludeAudio=false skips arbiter)
    [Fact]
    public async Task MicrophoneArbiter_BlocksConcurrentAudioAndCameraWithAudio_AllowsVideoOnly()
    {
        using var camInterop = new InMemoryWebCameraInterop();
        using var camService = new BrowserCameraService(camInterop);
        using var audioInterop = new InMemoryWebAudioInterop();
        using var audioService = new BrowserAudioService(audioInterop);

        using ICameraSession camSession = camService.CreateSession(new CameraOptions
        {
            CaptureModes = CameraCaptureModes.Video,
        });
        await camSession.StartAsync();

        var sink = new CountingAudioSink();
        try
        {
            // 1. Video-only recording (IncludeAudio=false) must NOT acquire MicrophoneArbiter
            Assert.Equal(
                CameraCaptureStatus.Succeeded,
                await camSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);

            // Audio capture can start while video-only camera is recording!
            Assert.Equal(
                AudioCaptureStatus.Started,
                await audioService.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));
            Assert.Equal(MicrophoneClient.AudioCapture, MicrophoneArbiter.Shared.Owner);

            _ = await camSession.StopRecordingAsync();

            // 2. Camera recording WITH audio must fail with MicrophoneBusy while Audio owns mic
            Assert.Equal(
                CameraCaptureStatus.MicrophoneBusy,
                await camSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));

            // Release audio mic -> camera with audio now succeeds
            await audioService.Microphone.StopAsync();
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);

            Assert.Equal(
                CameraCaptureStatus.Succeeded,
                await camSession.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
            Assert.Equal(MicrophoneClient.CameraRecording, MicrophoneArbiter.Shared.Owner);

            // 3. Audio capture must fail with Busy while Camera owns mic
            Assert.Equal(
                AudioCaptureStatus.Busy,
                await audioService.Microphone.StartStreamAsync(new AudioCaptureOptions(), sink));

            // Track interruption releases mic arbiter immediately
            int sessionId = ((BrowserCameraSession)camSession).SessionId;
            camInterop.SimulateTrackEvent(sessionId, WebCameraEvents.TrackEnded);
            Assert.Equal(MicrophoneClient.None, MicrophoneArbiter.Shared.Owner);
        }
        finally
        {
            await audioService.Microphone.StopAsync();
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.CameraRecording);
        }
    }

    private sealed class CountingAudioSink : IAudioCaptureSink
    {
        public int Buffers;
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info) => Buffers++;
    }

    private static uint FindSingleVideoComponentId(InMemoryWebVideoInterop interop)
    {
        foreach (uint id in interop.ActiveComponentIds)
        {
            return id;
        }

        throw new InvalidOperationException("No mounted web video component found.");
    }
}
