using System.Reflection;
using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneDW3aCameraCaptureTestsSupport;

namespace Ravia.Camera.Tests;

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

    // ---- MF #5: DIM defaults + binary compatibility ----

    [Fact]
    public async Task LegacySession_DefaultInterfaceMembers_ReportUnsupported()
    {
        ICameraSession legacy = new LegacySession();
        Assert.Equal(CameraCapabilities.None, legacy.Capabilities);
        Assert.Null(legacy.ActiveDeviceId);
        Assert.False(legacy.IsRecording);
        Assert.Equal(CameraCaptureStatus.Unsupported, (await legacy.CapturePhotoAsync()).Status);
        Assert.Equal(CameraCaptureStatus.Unsupported, await legacy.StartRecordingAsync(new CameraRecordingOptions()));
        CameraRecordingResult stop = await legacy.StopRecordingAsync();
        Assert.Equal(CameraCaptureStatus.Unsupported, stop.Status);
        Assert.False(await legacy.SwitchDeviceAsync("back-0"));

        // The default event accessors are no-ops (subscribing must not throw).
        legacy.RecordingCompleted += static _ => { };
        legacy.RecordingCompleted -= static _ => { };
    }

    [Fact]
    public void CameraOptionsAndDeviceInfo_OriginalPositionalShapeFrozen_NewMembersInitOnly()
    {
        ConstructorInfo? ctor = typeof(CameraOptions).GetConstructor(
        [
            typeof(CameraFacing),
            typeof(CameraPreviewMode),
            typeof(BarcodeFormat),
            typeof(uint),
            typeof(uint),
            typeof(bool),
        ]);
        Assert.NotNull(ctor);
        MethodInfo? deconstruct = typeof(CameraOptions).GetMethod("Deconstruct");
        Assert.NotNull(deconstruct);
        Assert.Equal(6, deconstruct.GetParameters().Length);
        AssertInitOnly(typeof(CameraOptions), nameof(CameraOptions.DeviceId));
        AssertInitOnly(typeof(CameraOptions), nameof(CameraOptions.CaptureModes));

        ConstructorInfo? infoCtor = typeof(CameraDeviceInfo).GetConstructor(
            [typeof(string), typeof(string), typeof(CameraFacing), typeof(bool)]);
        Assert.NotNull(infoCtor);
        AssertInitOnly(typeof(CameraDeviceInfo), nameof(CameraDeviceInfo.Lens));
        AssertInitOnly(typeof(CameraDeviceInfo), nameof(CameraDeviceInfo.Equivalent35mmFocalLength));
        AssertInitOnly(typeof(CameraDeviceInfo), nameof(CameraDeviceInfo.IsVirtual));

        var defaults = new CameraOptions();
        Assert.Null(defaults.DeviceId);
        Assert.Equal(CameraCaptureModes.Preview, defaults.CaptureModes);
        Assert.Equal(defaults, defaults with { });
        Assert.Equal(1280u, new CameraOptions(CameraFacing.Back).TargetWidth);
        Assert.NotEqual(defaults, defaults with { CaptureModes = CameraCaptureModes.Photo });
    }

    // ---- MF #5: InMemory capture behaviour ----

    [Fact]
    public async Task InMemory_PhotoWritesFileToOutputPath_AndModesGateCapabilities()
    {
        var service = new InMemoryCameraService { Arbiter = new MicrophoneArbiter(), OutputDirectory = _dir };
        using var preview = (InMemoryCameraSession)service.CreateSession(new CameraOptions(CameraFacing.Back));
        await preview.StartAsync();
        Assert.Equal(CameraCapabilities.LensSwitching, preview.Capabilities);
        Assert.Equal(CameraCaptureStatus.Unsupported, (await preview.CapturePhotoAsync()).Status);

        using var session = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Photo });
        Assert.Equal(CameraCaptureStatus.NotRunning, (await session.CapturePhotoAsync()).Status);
        await session.StartAsync();
        Assert.True((session.Capabilities & CameraCapabilities.Photo) != 0);
        Assert.True((session.Capabilities & CameraCapabilities.Video) == 0);

        string target = Path.Combine(_dir, "explicit", "shot.jpg");
        CameraPhotoResult explicitShot = await session.CapturePhotoAsync(new CameraPhotoOptions(OutputPath: target));
        Assert.Equal(CameraCaptureStatus.Succeeded, explicitShot.Status);
        Assert.Equal(target, explicitShot.FilePath);
        Assert.True(File.Exists(target));
        Assert.Equal(1280, explicitShot.Width);

        CameraPhotoResult defaultShot = await session.CapturePhotoAsync(new CameraPhotoOptions(CameraPhotoFormat.Heif));
        Assert.NotNull(defaultShot.FilePath);
        Assert.StartsWith(Path.Combine(_dir, CameraCapturePaths.FolderName), defaultShot.FilePath, StringComparison.Ordinal);
        Assert.EndsWith(".heic", defaultShot.FilePath, StringComparison.Ordinal);
        Assert.Equal(2, session.PhotoCount);
        Assert.Equal(CameraCaptureStatus.Unsupported, await session.StartRecordingAsync(new CameraRecordingOptions()));
    }

    [Fact]
    public async Task InMemory_RecordingAutoStopsAtMaxDurationAndMaxSize_RaisesRecordingCompleted()
    {
        var service = new InMemoryCameraService { Arbiter = new MicrophoneArbiter(), OutputDirectory = _dir };
        using var session = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video });
        Assert.Equal(CameraCaptureStatus.NotRunning, await session.StartRecordingAsync(new CameraRecordingOptions()));
        await session.StartAsync();

        var completed = new List<CameraRecordingResult>();
        session.RecordingCompleted += completed.Add;

        var options = new CameraRecordingOptions(IncludeAudio: false, MaxDuration: TimeSpan.FromSeconds(30));
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(options));
        Assert.True(session.IsRecording);
        Assert.Equal(CameraCaptureStatus.Busy, await session.StartRecordingAsync(options));
        Assert.False(session.SimulateRecordingElapsed(TimeSpan.FromSeconds(10)));
        Assert.True(session.SimulateRecordingElapsed(TimeSpan.FromSeconds(25)));
        Assert.False(session.IsRecording);
        CameraRecordingResult first = Assert.Single(completed);
        Assert.Equal(CameraRecordingStopReason.MaxDurationReached, first.StopReason);
        Assert.Equal(TimeSpan.FromSeconds(30), first.Duration);
        Assert.True(File.Exists(first.FilePath));
        Assert.EndsWith(CameraCapturePaths.VideoExtension, first.FilePath, StringComparison.Ordinal);

        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(
            new CameraRecordingOptions(IncludeAudio: false, MaxFileSizeBytes: 1_000)));
        Assert.True(session.SimulateRecordingElapsed(TimeSpan.FromSeconds(1), writtenBytes: 2_000));
        Assert.Equal(CameraRecordingStopReason.MaxFileSizeReached, completed[^1].StopReason);

        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        CameraRecordingResult stopped = await session.StopRecordingAsync();
        Assert.Equal(CameraRecordingStopReason.Requested, stopped.StopReason);
        Assert.Equal(CameraCaptureStatus.NotRunning, (await session.StopRecordingAsync()).Status);

        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        await session.StopAsync();
        Assert.Equal(CameraRecordingStopReason.Interrupted, completed[^1].StopReason);
        Assert.Equal(4, completed.Count);
    }

    [Fact]
    public async Task InMemory_SwitchDevice_RejectsUnknownAndWhileRecording()
    {
        var service = new InMemoryCameraService { Arbiter = new MicrophoneArbiter(), OutputDirectory = _dir };
        using var session = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Front) with { CaptureModes = CameraCaptureModes.Video });
        Assert.Equal("front-0", session.ActiveDeviceId);
        await session.StartAsync();
        Assert.False(await session.SwitchDeviceAsync("nope"));
        Assert.True(await session.SwitchDeviceAsync("back-0"));
        Assert.Equal("back-0", session.ActiveDeviceId);
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        Assert.False(await session.SwitchDeviceAsync("front-0"));
        Assert.Equal(1, session.SwitchCount);

        service.Capabilities = CameraCapabilities.Photo;
        using var noVideo = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video, DeviceId = "front-0" });
        Assert.Equal("front-0", noVideo.ActiveDeviceId);
        await noVideo.StartAsync();
        Assert.Equal(CameraCapabilities.Photo, noVideo.Capabilities);
        Assert.False(await noVideo.SwitchDeviceAsync("back-0"));
    }

    // ---- MF #7 (camera half): microphone arbitration ----

    [Fact]
    public async Task MicrophoneArbiter_CameraRecordingWithAudioBlocksAudioCapture_UntilRelease()
    {
        var arbiter = new MicrophoneArbiter();
        Assert.False(arbiter.TryAcquire(MicrophoneClient.None));
        var service = new InMemoryCameraService { Arbiter = arbiter, OutputDirectory = _dir };
        using var session = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video });
        await session.StartAsync();

        // Without audio the microphone is never touched.
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        _ = await session.StopRecordingAsync();

        // With audio the camera owns the microphone; AudioCapture is refused (first owner wins).
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.Equal(MicrophoneClient.CameraRecording, arbiter.Owner);
        Assert.False(arbiter.TryAcquire(MicrophoneClient.AudioCapture));
        Assert.False(arbiter.Release(MicrophoneClient.AudioCapture));
        Assert.False(arbiter.TryAcquire(MicrophoneClient.CameraRecording)); // exclusive: never re-entrant (L1)
        _ = await session.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        Assert.True(arbiter.TryAcquire(MicrophoneClient.AudioCapture));

        // Audio capture holds the mic → camera recording with audio reports MicrophoneBusy, without audio still works.
        Assert.Equal(CameraCaptureStatus.MicrophoneBusy, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.False(session.IsRecording);
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: false)));
        _ = await session.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);
        Assert.True(arbiter.Release(MicrophoneClient.AudioCapture));

        // Disposing mid-recording releases the microphone.
        Assert.Equal(CameraCaptureStatus.Succeeded, await session.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        session.Dispose();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
    }

    // ---- MF #5: wire formats ----

    [Fact]
    public void CameraDeviceTable_ParsesLensClassesFromFocalLengths_SkipsMalformedRows()
    {
        const string table =
            "0\tBack camera 0\t0\t0\t26.00\t1\t1\n" +
            "2\tBack camera 2\t0\t0\t13.00\t0\t0\n" +
            "3\tBack camera 3\t0\t0\t77.00\t0\t0\n" +
            "1\tFront camera 1\t1\t0\t0\t0\t0\n" +
            "9\tUSB\t2\t0\t0\t0\t0\n" +
            "td\tTrueDepth\t1\t4\t0\t0\t0\n" +
            "bad\ttoo\tfew\n" +
            "x\tBad facing\t7\t0\t0\t0\t0\n" +
            "y\tBad focal\t0\t0\tNaN\t0\t0\n" +
            "\tNo id\t0\t0\t0\t0\t0\n" +
            "z\tBad bit\t0\t0\t0\t2\t0\n";

        CameraDeviceInfo[] devices = CameraDeviceTable.Parse(table);
        Assert.Equal(6, devices.Length);
        Assert.Equal(CameraLensKind.Wide, devices[0].Lens);
        Assert.True(devices[0].IsVirtual);
        Assert.True(devices[0].HasTorch);
        Assert.Equal(26f, devices[0].Equivalent35mmFocalLength);
        Assert.Equal(CameraLensKind.UltraWide, devices[1].Lens);
        Assert.Equal(CameraLensKind.Telephoto, devices[2].Lens);
        Assert.Equal(CameraLensKind.Unknown, devices[3].Lens);
        Assert.Equal(CameraFacing.Front, devices[3].Facing);
        Assert.Equal(CameraLensKind.External, devices[4].Lens);
        Assert.Equal(CameraLensKind.TrueDepth, devices[5].Lens);

        Assert.Empty(CameraDeviceTable.Parse((string?)null));
        Assert.Equal(devices, CameraDeviceTable.Parse(System.Text.Encoding.UTF8.GetBytes(table)));

        string row = CameraDeviceTable.FormatRow(in devices[2]);
        Assert.True(CameraDeviceTable.TryParseRow(row, out CameraDeviceInfo roundTrip));
        Assert.Equal(devices[2], roundTrip);

        // Android: f × 43.27 / diagonal (4.25 mm on a 6.17 × 4.55 mm sensor ≈ 24 mm).
        float f35 = CameraDeviceTable.Equivalent35mm(4.25f, 6.17f, 4.55f);
        Assert.InRange(f35, 23.5f, 24.5f);
        Assert.Equal(0f, CameraDeviceTable.Equivalent35mm(4.25f, 0f, 0f));
        Assert.Equal(CameraLensKind.Wide, CameraDeviceTable.ClassifyLens(f35));
    }

    [Fact]
    public void CameraStreamPlan_CountsPreviewSurface_DropsBarcodeWithCapture()
    {
        CameraStreamPlan previewBarcode = CameraStreamPlan.Compute(CameraCaptureModes.Preview, barcodeRequested: true);
        Assert.Equal(2, previewBarcode.OutputCount);
        Assert.True(previewBarcode.BarcodeKept);
        Assert.Equal(CameraStreamOutputs.Preview | CameraStreamOutputs.Barcode, previewBarcode.Outputs);

        CameraStreamPlan both = CameraStreamPlan.Compute(CameraCaptureModes.Photo | CameraCaptureModes.Video, barcodeRequested: true);
        Assert.Equal(3, both.OutputCount);
        Assert.False(both.BarcodeKept);
        Assert.True(both.StillSizedToRecord);
        Assert.Equal(CameraStreamOutputs.Preview | CameraStreamOutputs.Recorder | CameraStreamOutputs.StillJpeg, both.Outputs);

        CameraStreamPlan photo = CameraStreamPlan.Compute(CameraCaptureModes.Photo, barcodeRequested: false);
        Assert.Equal(2, photo.OutputCount);
        Assert.False(photo.StillSizedToRecord);
        Assert.Equal(1, CameraStreamPlan.Compute(CameraCaptureModes.Preview, barcodeRequested: false).OutputCount);
        Assert.Equal(2, CameraStreamPlan.Compute(CameraCaptureModes.Video, barcodeRequested: true).OutputCount);
    }

    [Fact]
    public void CameraCaptureMessages_RoundTripRows_IncludingDroppedFramesAndErrors()
    {
        Assert.True(CameraCaptureMessages.TryParseRecording("0\t/tmp/a.mp4\t0\t0\t30000\t2\t7", out CameraRecordingResult rec));
        Assert.Equal(CameraCaptureStatus.Succeeded, rec.Status);
        Assert.Equal("/tmp/a.mp4", rec.FilePath);
        Assert.Equal(TimeSpan.FromSeconds(30), rec.Duration);
        Assert.Equal(CameraRecordingStopReason.MaxDurationReached, rec.StopReason);
        Assert.Equal(7, rec.DroppedFrames);
        Assert.Null(rec.ErrorMessage);

        Assert.True(CameraCaptureMessages.TryParseRecording("6\t\t0\t0\t0\t99\t0\tNo video frames", out CameraRecordingResult failed));
        Assert.Equal(CameraCaptureStatus.Failed, failed.Status);
        Assert.Null(failed.FilePath);
        Assert.Equal(CameraRecordingStopReason.Error, failed.StopReason);
        Assert.Equal("No video frames", failed.ErrorMessage);

        Assert.True(CameraCaptureMessages.TryParsePhoto("0\t/tmp/p.jpg\t4032\t3024\t0\t90\t0", out CameraPhotoResult photo));
        Assert.Equal(CameraFrameOrientation.Rotate90, photo.Orientation);
        Assert.Equal(4032, photo.Width);

        Assert.False(CameraCaptureMessages.TryParsePhoto("garbage", out CameraPhotoResult badPhoto));
        Assert.Equal(CameraCaptureStatus.Failed, badPhoto.Status);
        Assert.False(CameraCaptureMessages.TryParseRecording((string?)null, out CameraRecordingResult badRec));
        Assert.Equal(CameraCaptureStatus.Failed, badRec.Status);

        var original = new CameraRecordingResult(CameraCaptureStatus.Succeeded, "/x.mp4", TimeSpan.FromMilliseconds(1500), CameraRecordingStopReason.Requested, 3);
        Assert.True(CameraCaptureMessages.TryParseRecording(CameraCaptureMessages.FormatRecording(original), out CameraRecordingResult parsed));
        Assert.Equal(original, parsed);
        var shot = new CameraPhotoResult(CameraCaptureStatus.Succeeded, "/x.jpg", 10, 20, CameraFrameOrientation.Rotate270);
        Assert.True(CameraCaptureMessages.TryParsePhoto(CameraCaptureMessages.FormatPhoto(shot), out CameraPhotoResult shotParsed));
        Assert.Equal(shot, shotParsed);
        Assert.True(CameraCaptureMessages.TryParseRecording(System.Text.Encoding.UTF8.GetBytes("0\t/y.mp4\t0\t0\t10\t1\t0"), out _));

        Assert.Equal(CameraCaptureStatus.MicrophoneBusy, CameraCaptureMessages.MapStatus(5));
        Assert.Equal(CameraCaptureStatus.Failed, CameraCaptureMessages.MapStatus(100));
        Assert.Equal(CameraCaptureStatus.Failed, CameraCaptureMessages.MapStatus(-1));
    }

    [Fact]
    public async Task CameraView_WithoutSession_CaptureCallsReportNotRunning()
    {
        var view = new CameraView();
        Assert.Null(view.Session);
        Assert.False(view.IsRecording);
        Assert.Equal(CameraCaptureStatus.NotRunning, (await view.CapturePhotoAsync()).Status);
        Assert.Equal(CameraCaptureStatus.NotRunning, await view.StartRecordingAsync(new CameraRecordingOptions()));
        Assert.Equal(CameraCaptureStatus.NotRunning, (await view.StopRecordingAsync()).Status);
    }

    [Fact]
    public void CameraCapturePaths_ResolveCreatesFolder_AndKeepsExplicitPaths()
    {
        string video = CameraCapturePaths.Resolve(null, _dir, CameraCapturePaths.VideoExtension);
        Assert.StartsWith(Path.Combine(_dir, CameraCapturePaths.FolderName, "VID_"), video, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.GetDirectoryName(video)));
        string img = CameraCapturePaths.Resolve(" ", _dir, ".jpg");
        Assert.Contains("IMG_", img, StringComparison.Ordinal);
        Assert.NotEqual(img, CameraCapturePaths.Resolve(null, _dir, ".jpg"));
        string explicitPath = Path.Combine(_dir, "nested", "deeper", "clip.mp4");
        Assert.Equal(explicitPath, CameraCapturePaths.Resolve(explicitPath, null, ".mp4"));
        Assert.True(Directory.Exists(Path.Combine(_dir, "nested", "deeper")));
        Assert.StartsWith(Path.GetTempPath(), CameraCapturePaths.Resolve(null, null, ".jpg"), StringComparison.Ordinal);
        _ = Assert.Throws<ArgumentException>(() => CameraCapturePaths.Resolve(null, _dir, ""));
    }

    private static void AssertInitOnly(Type type, string property)
    {
        PropertyInfo? p = type.GetProperty(property);
        Assert.NotNull(p);
        MethodInfo? setter = p.SetMethod;
        Assert.NotNull(setter);
        Assert.Contains(
            setter.ReturnParameter.GetRequiredCustomModifiers(),
            static m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
    }
}
