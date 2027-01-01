using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using Ravia.Bridge;
using Ravia.PushNotifications.Apple;
using Xunit;
using static Ravia.Tests.Wave3B3EdgeCaseCoverageTestsSupport;

namespace Ravia.PushNotifications.Tests;

/// <summary>
/// Targeted Wave 3B.3 edge-case and fallback-contract tests covering:
/// <c>AnalyzeSizeCommand</c>, <c>AnalyzeSizeAnalyzer</c>,
/// <c>OsDialogAutomator</c>, <c>AppleBillingService</c>,
/// <see cref="ApplePushNotificationService"/>, <c>PrefixedReadStream</c>,
/// <c>RaviaDiagnosticsHttpRedactor</c>, and <c>RaviaDiagnosticsHttpHandler</c>.
/// </summary>
public sealed class Wave3B3EdgeCaseCoverageTests
{
    // =========================================================================
    // 4. ApplePushNotificationService, ApplePushPluginExtensions & ApplePushNativeMethods
    // =========================================================================

    [Fact]
    public async Task ApplePush_ExtensionsNativeHelpersAuthorizationCallbacksTapsAndDispose_WorkCleanly()
    {
        // NativeMethods helpers
        ApplePushNativeMethods.EnsureResolverRegistered();
        Assert.Equal("RaviaPushNotificationsApple", ApplePushNativeMethods.LibraryName);
        Assert.Equal(8, ApplePushNativeMethods.EntryPoints.Length);

        string[] defaultProbes = ApplePushNativeMethods.GetProbeCandidates(string.Empty);
        string[] customProbes = ApplePushNativeMethods.GetProbeCandidates("/opt/push");
        Assert.Equal(4, defaultProbes.Length);
        Assert.Contains(customProbes, static c => c.Contains("/opt/push", StringComparison.Ordinal));

        Assert.Equal(PushPermissionStatus.NotDetermined, ApplePushNativeMethods.MapPermissionStatus(0));
        Assert.Equal(PushPermissionStatus.Authorized, ApplePushNativeMethods.MapPermissionStatus(1));
        Assert.Equal(PushPermissionStatus.Provisional, ApplePushNativeMethods.MapPermissionStatus(2));
        Assert.Equal(PushPermissionStatus.Denied, ApplePushNativeMethods.MapPermissionStatus(3));
        Assert.Equal(PushPermissionStatus.Unavailable, ApplePushNativeMethods.MapPermissionStatus(99));

        // ApplePushOptions in-range clamp
        Assert.Equal(TimeSpan.FromSeconds(15), ApplePushOptions.ClampRegistrationTimeout(TimeSpan.FromSeconds(15)));

        // Plugin extensions validation & registration
        Assert.Throws<ArgumentNullException>(() => ApplePushPluginExtensions.UseApplePushNotifications(null!));
        Assert.Throws<ArgumentNullException>(() => ApplePushPluginExtensions.RegisterApplePushNotifications(null!));

        using var hooksCoordinator = new AppleHostHooksCoordinator();
        hooksCoordinator.DispatchRemoteNotificationRegistration([0xDE, 0xAD, 0xBE, 0xEF]);
        hooksCoordinator.CaptureInitialRemoteNotification("""{"identifier":"hooks-cold-1","userInfo":{"aps":{"alert":"From IAppleHostHooks"}}}""");
        var hooksOnlyHost = new HooksInterfaceOnlyHostContext(new StubAppleHostHooks(hooksCoordinator));

        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseApplePushNotifications(opts => opts.RegistrationTimeout = TimeSpan.FromSeconds(15))
            .BuildConfiguration();
        using var extTextures = new ExternalTextureHost(hooksOnlyHost.TryPostMainThreadAction);
        var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hooksOnlyHost, bridge, extTextures, disposables);
        IPushNotificationService resolved = bridge.GetPushNotifications();
        Assert.IsType<ApplePushNotificationService>(resolved);
        bridge.Dispose();

        // Public constructor with IAppleHostHooks fallback path (non-coordinator extension lookup)
        using (var pubSvc = new ApplePushNotificationService(hooksOnlyHost, new ApplePushOptions()))
        {
            Assert.Equal("deadbeef", pubSvc.CurrentToken);
            pubSvc.ForegroundPresentation = PushForegroundPresentation.Banner | PushForegroundPresentation.Sound;
            Assert.Equal(PushForegroundPresentation.Banner | PushForegroundPresentation.Sound, pubSvc.ForegroundPresentation);
        }

        // Unbundled UnregisterAsync -> RequiresAppBundle, UnsubscribeFromTopicAsync -> Unsupported
        using (var unbundled = new ApplePushNotificationService(
            host: null,
            options: null,
            hasBundleIdOverride: static () => false,
            authorizeOverride: null,
            registerRemoteOverride: null,
            unregisterRemoteOverride: null))
        {
            Assert.Equal(PushStatus.RequiresAppBundle, (await unbundled.UnregisterAsync()).Status);
            Assert.Equal(PushStatus.Unsupported, (await unbundled.UnsubscribeFromTopicAsync("news")).Status);
        }

        // Bundled service with injectable authorization & registration hooks
        PushPermissionStatus nextPerm = PushPermissionStatus.Denied;
        using ApplePushNotificationService svc = WithInlineSyncContext(() => new ApplePushNotificationService(
            hooksOnlyHost,
            new ApplePushOptions { RegistrationTimeout = TimeSpan.FromSeconds(5) },
            hasBundleIdOverride: static () => true,
            authorizeOverride: (_, _) => new ValueTask<PushPermissionStatus>(nextPerm),
            registerRemoteOverride: static () => { },
            unregisterRemoteOverride: static () => { }));

        // Denied & Unavailable authorization results
        PushRegistrationResult denied = await svc.RegisterAsync();
        Assert.Equal(PushStatus.PermissionDenied, denied.Status);
        Assert.Equal(PushPermissionStatus.Denied, await svc.GetPermissionStatusAsync());

        nextPerm = PushPermissionStatus.Unavailable;
        PushRegistrationResult unavail = await svc.RegisterAsync();
        Assert.Equal(PushStatus.Failed, unavail.Status);
        Assert.Equal(PushPermissionStatus.Unavailable, await svc.GetPermissionStatusAsync());

        // Authorized: test supersede, cancellation, DidFailToRegister (explicit + blank message), TokenRefreshed, DidReceiveRemoteNotification, HandleNotificationTapJson
        nextPerm = PushPermissionStatus.Authorized;

        // Supersede first registration with second, then fail second via DidFailToRegisterForRemoteNotifications
        Task<PushRegistrationResult> reg1 = svc.RegisterAsync().AsTask();
        Task<PushRegistrationResult> reg2 = svc.RegisterAsync().AsTask();
        PushRegistrationResult reg1Res = await reg1;
        Assert.Equal(PushStatus.Failed, reg1Res.Status);
        Assert.Contains("Superseded", reg1Res.ErrorMessage, StringComparison.Ordinal);

        svc.DidFailToRegisterForRemoteNotifications("APNs entitlement missing");
        PushRegistrationResult reg2Res = await reg2;
        Assert.Equal(PushStatus.Failed, reg2Res.Status);
        Assert.Equal("APNs entitlement missing", reg2Res.ErrorMessage);

        // Blank error message uses default fallback
        Task<PushRegistrationResult> reg3 = svc.RegisterAsync().AsTask();
        svc.DidFailToRegisterForRemoteNotifications("   ");
        PushRegistrationResult reg3Res = await reg3;
        Assert.Equal("APNs remote registration failed.", reg3Res.ErrorMessage);

        // External CancellationToken cancels pending registration promptly
        using var cancelCts = new CancellationTokenSource();
        Task<PushRegistrationResult> regCancel = svc.RegisterAsync(cancellationToken: cancelCts.Token).AsTask();
        cancelCts.Cancel();
        await Assert.ThrowsAsync<TaskCanceledException>(() => regCancel);

        // TokenRefreshed event + empty token ignored + late token after UnregisterAsync ignored
        string? refreshedToken = null;
        svc.TokenRefreshed += u => refreshedToken = u.Token;
        svc.DidRegisterForRemoteNotifications(ReadOnlySpan<byte>.Empty);
        Assert.Null(refreshedToken);

        Task<PushRegistrationResult> regOk = svc.RegisterAsync().AsTask();
        svc.DidRegisterForRemoteNotifications([0x01, 0x02, 0xAB, 0xCD]);
        Assert.Equal(PushStatus.Ok, (await regOk).Status);
        Assert.Equal("0102abcd", refreshedToken);

        Assert.Equal(PushStatus.Ok, (await svc.UnregisterAsync()).Status);
        refreshedToken = null;
        svc.DidRegisterForRemoteNotifications([0xFF, 0xEE]);
        Assert.Null(refreshedToken);
        Assert.Null(svc.CurrentToken);

        // DidReceiveRemoteNotification (invalid JSON ignored, valid JSON invokes NotificationReceived)
        PushNotificationMessage? receivedMsg = null;
        svc.NotificationReceived += m => receivedMsg = m;
        svc.DidReceiveRemoteNotification("{not-valid-json");
        Assert.Null(receivedMsg);
        svc.DidReceiveRemoteNotification("""{"identifier":"fg-1","userInfo":{"aps":{"alert":{"title":"Hello","body":"World"}}}}""");
        Assert.NotNull(receivedMsg);
        Assert.Equal("fg-1", receivedMsg.MessageId);

        // HandleNotificationTapJson: invalid JSON ignored; without subscriber buffers for pull; with subscriber delivers once and deduplicates duplicate
        svc.HandleNotificationTapJson("{bad", isColdStart: false);
        const string bufferedTapJson = """{"identifier":"tap-buf-1","userInfo":{"aps":{"alert":"Buffered"}}}""";
        svc.HandleNotificationTapJson(bufferedTapJson, isColdStart: true);
        PushNotificationTap? pulledTap = svc.TakePendingLaunchNotification();
        Assert.NotNull(pulledTap);
        Assert.Equal("tap-buf-1", pulledTap.Value.Message.MessageId);

        int tapDeliveries = 0;
        svc.NotificationTapped += _ => tapDeliveries++;
        const string liveTapJson = """{"identifier":"tap-live-1","userInfo":{"aps":{"alert":"Live"}}}""";
        svc.HandleNotificationTapJson(liveTapJson, isColdStart: false);
        svc.HandleNotificationTapJson(liveTapJson, isColdStart: false); // duplicate suppressed
        Assert.Equal(1, tapDeliveries);

        // CopyUtf8 helper (null, zero, oversized, valid UTF-8)
        MethodInfo copyUtf8 = typeof(ApplePushNotificationService).GetMethod("CopyUtf8", BindingFlags.NonPublic | BindingFlags.Static)!;
        unsafe
        {
            Assert.Null(copyUtf8.Invoke(null, [Pointer.Box(null, typeof(byte*)), 5]));
            byte[] utf8 = Encoding.UTF8.GetBytes("{\"ok\":true}");
            fixed (byte* ptr = utf8)
            {
                Assert.Equal("{\"ok\":true}", copyUtf8.Invoke(null, [Pointer.Box(ptr, typeof(byte*)), utf8.Length]));
                Assert.Null(copyUtf8.Invoke(null, [Pointer.Box(ptr, typeof(byte*)), 0]));
                Assert.Null(copyUtf8.Invoke(null, [Pointer.Box(ptr, typeof(byte*)), PushPayloadParser.MaxPayloadBytes + 1]));
            }
        }

        // Seed a pending permission TCS + pending registration, then Dispose() resolves both cleanly
        var pendingPermTcs = new TaskCompletionSource<PushPermissionStatus>();
        var pendingPerms = (ConcurrentDictionary<long, TaskCompletionSource<PushPermissionStatus>>)
            typeof(ApplePushNotificationService).GetField("_pendingPermissions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(svc)!;
        pendingPerms[77L] = pendingPermTcs;
        Task<PushRegistrationResult> pendingRegAtDispose = svc.RegisterAsync().AsTask();

        svc.Dispose();
        svc.Dispose(); // idempotent

        Assert.Equal(PushPermissionStatus.Unavailable, await pendingPermTcs.Task);
        Assert.Equal(PushStatus.Failed, (await pendingRegAtDispose).Status);
        Assert.False(svc.IsSupported);
        Assert.False(svc.HasAppBundleIdentifier);
        Assert.Equal(default, svc.Capabilities);

        // Post-dispose callbacks and async calls are safe no-ops / Unsupported
        svc.DidRegisterForRemoteNotifications([0x01]);
        svc.DidFailToRegisterForRemoteNotifications("ignored");
        svc.DidReceiveRemoteNotification("""{"identifier":"after-dispose","userInfo":{"aps":{"alert":"No"}}}""");
        svc.HandleNotificationTapJson("""{"identifier":"tap-after-dispose","userInfo":{"aps":{"alert":"No"}}}""", isColdStart: false);
        Assert.Equal(PushStatus.Unsupported, (await svc.RegisterAsync()).Status);
        Assert.Equal(PushStatus.Unsupported, (await svc.UnregisterAsync()).Status);
    }

    private sealed class StubAppleHostHooks(AppleHostHooksCoordinator coordinator) : IAppleHostHooks
    {
        public AppleHostPlatform Platform => AppleHostPlatform.MacOS;
        public nint PresentationWindowHandle => 0;
        public nint PresentationViewControllerHandle => 0;
        public Uri? InitialOpenUrl => coordinator.InitialUri;
        public byte[]? LastRemoteNotificationToken => coordinator.LastRemoteNotificationToken;
        public string? TakeInitialRemoteNotificationPayload() => coordinator.TakeInitialRemoteNotificationPayload();
        public IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler) => coordinator.RegisterOpenUrlHandler(handler);
        public IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler) => coordinator.RegisterContinueUserActivityHandler(handler);
        public IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler) => coordinator.RegisterRemoteNotificationHandler(handler);
        public IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler) => coordinator.RegisterBackgroundUrlSessionHandler(handler);
        public AppleBookmarkResult TryCreateSecurityScopedBookmark(string path, bool readOnly = true) => new(false, [], "unsupported");
        public AppleResolvedBookmarkResult TryResolveSecurityScopedBookmark(ReadOnlySpan<byte> bookmarkData, bool readOnly = true) => new(false, string.Empty, false, "unsupported");
        public bool TryStartAccessingSecurityScopedResource(string path, [MaybeNullWhen(false)] out IDisposable accessScope)
        {
            accessScope = null;
            return false;
        }

        public bool TrySetExcludeFromBackup(string path, bool exclude) => false;
    }

    private sealed class HooksInterfaceOnlyHostContext(IAppleHostHooks hooks) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "HooksOnly";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800; height = 600; }
        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (typeof(TExtension) == typeof(IAppleHostHooks) && hooks is TExtension typed)
            {
                extension = typed;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
