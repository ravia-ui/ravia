using Ravia.Bridge;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.M6a1CoverageAndEdgeCasesTestsSupport;

namespace Ravia.Portable.Tests;

public sealed class M6a1CoverageAndEdgeCasesTests
{
    [Fact]
    public async Task AndroidCoordinatorAndAppleCoordinator_CancellationLifecycleAndEdgeCases()
    {
        using (var android = new AndroidActivityRequestCoordinator())
        {
            // Invalid URIs ignored.
            android.CaptureInitialIntentUri("   ");
            android.DispatchNewIntentUri("not a valid uri");
            Assert.Null(android.InitialUri);

            // Live observer receives initial & runtime URIs, and stops after dispose.
            var uris = new List<Uri>();
            IDisposable sub = android.RegisterUriObserver(e => uris.Add(e.Uri));
            android.CaptureInitialIntentUri("ravia://cold");
            android.DispatchNewIntentUri("ravia://warm");
            sub.Dispose();
            sub.Dispose(); // idempotent
            android.DispatchNewIntentUri("ravia://ignored");
            Assert.Equal(2, uris.Count);

            // Pre-cancelled & mid-flight cancellation on activity result and permission requests.
            using var preCanceled = new CancellationTokenSource();
            await preCanceled.CancelAsync();
            AndroidRawActivityResult preAct = await android.LaunchActivityForResultAsync(_ => { }, preCanceled.Token);
            Assert.True(preAct.IsCancelled);
            Assert.False(preAct.Succeeded);
            AndroidRawPermissionResult prePerm = await android.RequestPermissionsAsync(_ => { }, preCanceled.Token);
            Assert.True(prePerm.IsCancelled);
            Assert.False(prePerm.AllGranted);

            using var midCts = new CancellationTokenSource();
            Task<AndroidRawActivityResult> midActTask = android.LaunchActivityForResultAsync(_ => { }, midCts.Token);
            Task<AndroidRawPermissionResult> midPermTask = android.RequestPermissionsAsync(_ => { }, midCts.Token);
            Assert.Equal(2, android.PendingRequestCount);
            await midCts.CancelAsync();
            Assert.True((await midActTask).IsCancelled);
            Assert.True((await midPermTask).IsCancelled);
            Assert.Equal(0, android.PendingRequestCount);

            // Launcher throw cleans up pending slot.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                android.LaunchActivityForResultAsync(_ => throw new InvalidOperationException("boom")));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                android.RequestPermissionsAsync(_ => throw new InvalidOperationException("boom")));
            Assert.Equal(0, android.PendingRequestCount);

            // Unknown / out-of-range completion returns false.
            Assert.False(android.TryCompleteActivityResult(100, -1, null));
            Assert.False(android.TryCompleteActivityResult(AndroidActivityRequestCoordinator.MinRequestCode + 99, -1, null));
            Assert.False(android.TryCompletePermissionResult(100, [], []));
            Assert.False(android.TryCompletePermissionResult(AndroidActivityRequestCoordinator.MinRequestCode + 99, [], []));

            // Denied permission sets AllGranted = false.
            int permCode = 0;
            Task<AndroidRawPermissionResult> deniedTask = android.RequestPermissionsAsync(c => permCode = c);
            Assert.True(android.TryCompletePermissionResult(permCode, ["android.permission.CAMERA"], [-1]));
            Assert.False((await deniedTask).AllGranted);

            // Targeted single-code cancellation (e.g., Android UI-thread launch failure).
            int failActCode = 0;
            int failPermCode = 0;
            Task<AndroidRawActivityResult> failActTask = android.LaunchActivityForResultAsync(c => failActCode = c);
            Task<AndroidRawPermissionResult> failPermTask = android.RequestPermissionsAsync(c => failPermCode = c);
            android.CancelPendingActivityResult(failActCode);
            android.CancelPendingPermissionResult(failPermCode);
            android.CancelPendingActivityResult(99999);
            android.CancelPendingPermissionResult(99999);
            Assert.True((await failActTask).IsCancelled);
            Assert.True((await failPermTask).IsCancelled);

            // Pending request cancelled on Dispose().
            Task<AndroidRawActivityResult> dangling = android.LaunchActivityForResultAsync(_ => { });
            android.Dispose();
            android.Dispose(); // idempotent
            Assert.True((await dangling).IsCancelled);
            Assert.True((await android.LaunchActivityForResultAsync(_ => { })).IsCancelled);
            Assert.True((await android.RequestPermissionsAsync(_ => { })).IsCancelled);
        }

        // AppleHostHooksCoordinator APNs, background URL session, failure results, and disposal.
        var apple = new AppleHostHooksCoordinator();
        var apnsHandler = new RecordingApnsHandler();
        bool bgCompleted = false;
        using IDisposable s1 = apple.RegisterRemoteNotificationHandler(apnsHandler);
        using IDisposable s3 = apple.RegisterBackgroundUrlSessionHandler((id, done) =>
        {
            if (id == "bg-1")
            {
                done();
                return true;
            }

            return false;
        });

        apple.DispatchRemoteNotificationRegistration([0xDE, 0xAD]);
        apple.DispatchRemoteNotificationRegistrationFailed("apns-err");
        apple.DispatchRemoteNotificationReceived("{\"aps\":{\"badge\":1}}");
        Assert.True(apple.DispatchBackgroundUrlSession("bg-1", () => bgCompleted = true));
        Assert.False(apple.DispatchBackgroundUrlSession("bg-other", () => { }));
        Assert.Equal(new byte[] { 0xDE, 0xAD }, apnsHandler.LastToken);
        Assert.Equal("apns-err", apnsHandler.LastError);
        Assert.Contains("badge", apnsHandler.LastPayload);
        Assert.True(bgCompleted);

        Assert.False(AppleBookmarkResult.Failure("bad").Succeeded);
        Assert.False(AppleResolvedBookmarkResult.Failure("bad").Succeeded);
        var foldRect = new DisplayFeatureRect(0f, 0f, 10f, 20f, DisplayFeatureKind.Fold);
        Assert.True(foldRect.IsValid);
        Assert.False(new DisplayFeatureRect(0f, 0f, -1f, 20f, DisplayFeatureKind.Hinge).IsValid);
    }
}
