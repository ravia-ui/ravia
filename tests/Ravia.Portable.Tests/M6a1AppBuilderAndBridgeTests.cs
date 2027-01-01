using Ravia.Bridge;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

public sealed class M6a1AppBuilderAndBridgeTests
{
    // Must-Fail #6: AndroidActivityRequestCoordinator request-code, cancellation, OnDestroy & DisplayFeatureRect safety
    [Fact]
    public async Task MustFail6_AndroidCoordinator_CodesCancellationDestroyAndDisplayFeatures()
    {
        using var coordinator = new AndroidActivityRequestCoordinator();
        coordinator.CaptureInitialIntentUri("ravia://android/launch");
        Assert.Equal(new Uri("ravia://android/launch"), coordinator.InitialUri);

        var receivedUris = new List<Uri>();
        using IDisposable uriSub = coordinator.RegisterUriObserver(e => receivedUris.Add(e.Uri));
        coordinator.DispatchNewIntentUri("ravia://android/new-intent");
        Assert.Single(receivedUris);
        Assert.Equal(new Uri("ravia://android/new-intent"), receivedUris[0]);

        // Allocate concurrent activity-result + permission requests in [0x4000..0x7FFE].
        int code1 = -1;
        int code2 = -1;
        Task<AndroidRawActivityResult> actTask = coordinator.LaunchActivityForResultAsync(c => code1 = c);
        Task<AndroidRawPermissionResult> permTask = coordinator.RequestPermissionsAsync(c => code2 = c);

        Assert.InRange(code1, AndroidActivityRequestCoordinator.MinRequestCode, AndroidActivityRequestCoordinator.MaxRequestCode);
        Assert.InRange(code2, AndroidActivityRequestCoordinator.MinRequestCode, AndroidActivityRequestCoordinator.MaxRequestCode);
        Assert.NotEqual(code1, code2);
        Assert.Equal(2, coordinator.PendingRequestCount);

        // Out-of-range (< 0x4000) and unknown codes are ignored cleanly.
        Assert.False(coordinator.TryCompleteActivityResult(100, AndroidRawActivityResult.ResultOk, "ignored"));
        Assert.False(coordinator.TryCompletePermissionResult(100, ["p"], [0]));
        Assert.False(coordinator.TryCompleteActivityResult(code1 + 99, AndroidRawActivityResult.ResultOk, null));

        // Complete matching replies; duplicate replies return false.
        Assert.True(coordinator.TryCompleteActivityResult(code1, AndroidRawActivityResult.ResultOk, "content://tree/1"));
        Assert.False(coordinator.TryCompleteActivityResult(code1, AndroidRawActivityResult.ResultOk, "dup"));
        Assert.True(coordinator.TryCompletePermissionResult(code2, ["android.permission.CAMERA"], [AndroidRawPermissionResult.PermissionGranted]));
        Assert.False(coordinator.TryCompletePermissionResult(code2, ["android.permission.CAMERA"], [0]));

        AndroidRawActivityResult actRes = await actTask;
        AndroidRawPermissionResult permRes = await permTask;
        Assert.True(actRes.Succeeded);
        Assert.Equal("content://tree/1", actRes.DataObject);
        Assert.True(permRes.AllGranted);
        Assert.Equal(0, coordinator.PendingRequestCount);

        // CancellationToken cancels cleanly and removes pending entry.
        using var cts = new CancellationTokenSource();
        Task<AndroidRawActivityResult> cancelledTask = coordinator.LaunchActivityForResultAsync(_ => { }, cts.Token);
        Assert.Equal(1, coordinator.PendingRequestCount);
        await cts.CancelAsync();
        AndroidRawActivityResult cancelledRes = await cancelledTask;
        Assert.True(cancelledRes.IsCancelled);
        Assert.False(cancelledRes.Succeeded);
        Assert.Equal(0, coordinator.PendingRequestCount);

        // CancelAllPending (OnDestroy) completes all pending tasks as cancelled with zero leaks.
        Task<AndroidRawActivityResult> destroyAct = coordinator.LaunchActivityForResultAsync(_ => { });
        Task<AndroidRawPermissionResult> destroyPerm = coordinator.RequestPermissionsAsync(_ => { });
        Assert.Equal(2, coordinator.PendingRequestCount);
        coordinator.CancelAllPending();
        Assert.True((await destroyAct).IsCancelled);
        Assert.True((await destroyPerm).IsCancelled);
        Assert.Equal(0, coordinator.PendingRequestCount);

        // DisplayFeatureRect event (DisplayFeaturesChanged) + observer notification.
        IReadOnlyList<DisplayFeatureRect>? latestFeatures = null;
        IReadOnlyList<DisplayFeatureRect>? eventFeatures = null;
        coordinator.DisplayFeaturesChanged += f => eventFeatures = f;
        using IDisposable dfSub = coordinator.RegisterDisplayFeaturesObserver(f => latestFeatures = f);
        var hinge = new DisplayFeatureRect(420f, 0f, 12f, 900f, DisplayFeatureKind.Hinge);
        Assert.True(hinge.IsValid);
        coordinator.SetDisplayFeatures([hinge]);
        Assert.NotNull(latestFeatures);
        Assert.Single(latestFeatures);
        Assert.NotNull(eventFeatures);
        Assert.Single(eventFeatures);
        Assert.Equal(hinge, eventFeatures[0]);
        Assert.Equal(hinge, coordinator.DisplayFeatures[0]);
    }

    [Fact]
    public async Task FileDialogCanSave_IosSavePathSecurityScope_And_MauiMediaKindAny_RegressionChecks()
    {
        // 1. IFileDialog.CanSave defaults to IsSupported and lets open-only adapters advertise CanSave == false
        IFileDialog unsupported = UnsupportedFileDialog.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.False(unsupported.CanSave);

        IFileDialog openOnly = new OpenOnlyFileDialogDouble();
        Assert.True(openOnly.IsSupported);
        Assert.False(openOnly.CanSave);
        Assert.True((await openOnly.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "a.txt"))).IsCancelled);

        var inMemory = new InMemoryFileDialog();
        Assert.True(inMemory.CanSave);
        inMemory.EnqueueSaveResult(FileDialogResult.Selected("/tmp/out.txt"));
        inMemory.CanSave = false;
        Assert.True((await inMemory.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "out.txt"))).IsCancelled);
        inMemory.CanSave = true;
        Assert.Equal("/tmp/out.txt", (await inMemory.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "out.txt"))).FirstPath);

        // 2. iOS SaveAsync filename sanitization prevents path traversal / absolute path escape
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName(null));
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName("   "));
        Assert.Equal("report.pdf", MobileBridgeMapping.SanitizeSaveFileName("  report.pdf  "));
        Assert.Equal("passwd", MobileBridgeMapping.SanitizeSaveFileName("/etc/passwd"));
        Assert.Equal("escape.mp4", MobileBridgeMapping.SanitizeSaveFileName("../../escape.mp4"));
        Assert.Equal("clip.mov", MobileBridgeMapping.SanitizeSaveFileName(@"nested\clip.mov"));
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName(".."));
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName("."));
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName("trailing/"));
        Assert.Equal("export", MobileBridgeMapping.SanitizeSaveFileName("bad\0name.txt"));

        // 3. Security-scoped URL cache resolves both exact paths and child paths under a picked folder
        Assert.Equal("/private/var/exports", MobileBridgeMapping.NormalizeSecurityScopedPathKey("/private/var/exports/"));
        Assert.Equal("/", MobileBridgeMapping.NormalizeSecurityScopedPathKey("/"));
        Assert.Equal(string.Empty, MobileBridgeMapping.NormalizeSecurityScopedPathKey("   "));

        var scopeCache = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [MobileBridgeMapping.NormalizeSecurityScopedPathKey("/private/var/exports/")] = "folder-token",
        };
        Assert.True(MobileBridgeMapping.TryResolveSecurityScopedCacheKey(scopeCache, "/private/var/exports", out string? exact));
        Assert.Equal("folder-token", exact);
        Assert.True(MobileBridgeMapping.TryResolveSecurityScopedCacheKey(scopeCache, "/private/var/exports/video.mp4", out string? child));
        Assert.Equal("folder-token", child);
        Assert.True(MobileBridgeMapping.TryResolveSecurityScopedCacheKey(scopeCache, "/private/var/exports/sub/video.mp4", out string? nested));
        Assert.Equal("folder-token", nested);
        Assert.False(MobileBridgeMapping.TryResolveSecurityScopedCacheKey(scopeCache, "/private/var/other/video.mp4", out string? miss));
        Assert.Null(miss);
        Assert.False(MobileBridgeMapping.TryResolveSecurityScopedCacheKey(scopeCache, "/", out string? rootMiss));
        Assert.Null(rootMiss);

        // 4. MauiEssentialsMediaPicker maps Photo/Video and explicitly rejects MediaKind.Any (no silent photo fallback)
        Assert.True(MobileBridgeMapping.TryMapMauiMediaKind(MediaKind.Photo, isCapture: false, out bool pickPhotoIsVideo, out string? pickPhotoErr));
        Assert.False(pickPhotoIsVideo);
        Assert.Null(pickPhotoErr);

        Assert.True(MobileBridgeMapping.TryMapMauiMediaKind(MediaKind.Video, isCapture: false, out bool pickVideoIsVideo, out string? pickVideoErr));
        Assert.True(pickVideoIsVideo);
        Assert.Null(pickVideoErr);

        Assert.False(MobileBridgeMapping.TryMapMauiMediaKind(MediaKind.Any, isCapture: false, out bool pickAnyIsVideo, out string? pickAnyErr));
        Assert.False(pickAnyIsVideo);
        Assert.Contains("picking", pickAnyErr!, StringComparison.OrdinalIgnoreCase);

        Assert.False(MobileBridgeMapping.TryMapMauiMediaKind(MediaKind.Any, isCapture: true, out bool capAnyIsVideo, out string? capAnyErr));
        Assert.False(capAnyIsVideo);
        Assert.Contains("capture", capAnyErr!, StringComparison.OrdinalIgnoreCase);

        Assert.False(MobileBridgeMapping.TryMapMauiMediaKind((MediaKind)99, isCapture: false, out _, out string? unknownErr));
        Assert.NotNull(unknownErr);
    }

    private sealed class OpenOnlyFileDialogDouble : IFileDialog
    {
        public bool IsSupported => true;
        public bool CanSave => false;

        public ValueTask<FileDialogResult> OpenAsync(OpenFileDialogOptions options = default, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(FileDialogResult.Selected("/tmp/opened.txt"));

        public ValueTask<FileDialogResult> SaveAsync(SaveFileDialogOptions options = default, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(FileDialogResult.Cancelled);
    }
}
