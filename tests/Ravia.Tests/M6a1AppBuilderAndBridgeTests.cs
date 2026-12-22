using Ravia.Bridge;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Ravia.Testing;
using Ravia.Video;
using Xunit;

namespace Ravia.Tests;

public sealed class M6a1AppBuilderAndBridgeTests
{
    private interface ITestCustomPluginService
    {
        string Name { get; }
    }

    private sealed class TestCustomPluginService(string name, List<string>? disposeLog = null)
        : ITestCustomPluginService, IDisposable
    {
        public string Name { get; } = name;
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            disposeLog?.Add($"service:{Name}");
        }
    }

    private sealed class RecordingPlugin(
        string id,
        List<string> log,
        Action<RaviaPluginContext>? onRegister = null) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add($"plugin:register:{id}");
            onRegister?.Invoke(context);
        }

        public void Dispose() => log.Add($"plugin:dispose:{id}");
    }

    private sealed class FakeUserServiceProvider(Dictionary<Type, object> services) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? value) ? value : null;
    }

    private sealed class DiInspectorRoot(
        IFileDialog ctorDialog,
        ITestCustomPluginService ctorPlugin,
        IPrintService ctorPrint,
        List<string> lifecycleLog) : RaviaComponent
    {
        public IFileDialog CtorDialog { get; } = ctorDialog;
        public ITestCustomPluginService CtorPlugin { get; } = ctorPlugin;
        public IPrintService CtorPrint { get; } = ctorPrint;
        public IFileDialog? InjectedDialog { get; private set; }
        public IPrintService? InjectedPrint { get; private set; }
        public IRaviaBridge? InjectedBridge { get; private set; }
        public IFileDialog? BridgeDialogAtInit { get; private set; }
        public ITestCustomPluginService? BridgePluginAtInit { get; private set; }

        protected override void InjectServices(IServiceProvider services)
        {
            InjectedDialog = RaviaServiceLookup.GetRequired<IFileDialog>(services, typeof(DiInspectorRoot));
            InjectedPrint = RaviaServiceLookup.GetRequired<IPrintService>(services, typeof(DiInspectorRoot));
            InjectedBridge = RaviaServiceLookup.GetRequired<IRaviaBridge>(services, typeof(DiInspectorRoot));
        }

        protected override void OnInitialized()
        {
            lifecycleLog.Add("root:init");
            BridgeDialogAtInit = Bridge.FileDialog;
            _ = Bridge.TryGetService<ITestCustomPluginService>(out ITestCustomPluginService? svc);
            BridgePluginAtInit = svc;
        }

        public override void OnUnmount() => lifecycleLog.Add("root:unmount");

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style style = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in style, selfId.Value);
            _ = b.Text(Style.Default, "M6a1 DI Inspector"u8);
            b.CloseCol();
        }
    }

    // Must-Fail #2: Two-phase E2E fake replacement & deferred-mount Constructor DI consistency
    [Fact]
    public void MustFail2_ReplaceBridgeServiceWinsAcrossConstructorDiInjectAndBridgeRegardlessOfOrder()
    {
        var log = new List<string>();
        var userDiDialog = new InMemoryFileDialog();
        var pluginDefaultDialog = new InMemoryFileDialog();
        var e2eFakeDialog = new InMemoryFileDialog();
        e2eFakeDialog.EnqueueOpenResult(FileDialogResult.Selected("/fake/album"));

        var userServices = new FakeUserServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IFileDialog)] = userDiDialog,
        });

        // Call ReplaceBridgeService BEFORE ConfigureBridge and UsePlugin to prove call-order independence!
        DiInspectorRoot? root = null;
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 E2E Test")
            .UseInitialSize(640f, 480f)
            .UseServices(userServices)
            .ReplaceBridgeService<IFileDialog>(e2eFakeDialog)
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(pluginDefaultDialog))
            .UsePlugin(new RecordingPlugin("p1", log, ctx =>
            {
                ctx.Bridge.RegisterOrUpdateDefault<IFileDialog>(pluginDefaultDialog);
                ctx.Bridge.RegisterOrUpdateDefault<ITestCustomPluginService>(new TestCustomPluginService("alpha"));
            }))
            .UseRoot(sp =>
            {
                root = new DiInspectorRoot(
                    RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(DiInspectorRoot)),
                    RaviaServiceLookup.GetRequired<ITestCustomPluginService>(sp, typeof(DiInspectorRoot)),
                    RaviaServiceLookup.GetRequired<IPrintService>(sp, typeof(DiInspectorRoot)),
                    log);
                return root;
            });

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.NotNull(root);

        Assert.Same(e2eFakeDialog, root.CtorDialog);
        Assert.Same(e2eFakeDialog, root.InjectedDialog);
        Assert.Same(e2eFakeDialog, root.BridgeDialogAtInit);
        Assert.Same(e2eFakeDialog, host.Bridge.FileDialog);
        Assert.True(host.Bridge.TryGetService<IFileDialog>(out IFileDialog? resolvedViaGeneric));
        Assert.Same(e2eFakeDialog, resolvedViaGeneric);

        Assert.Equal("alpha", root.CtorPlugin.Name);
        Assert.Same(root.CtorPlugin, root.BridgePluginAtInit);
        Assert.Same(host.Bridge, root.InjectedBridge);
        Assert.NotNull(root.CtorPrint);
        Assert.Same(root.CtorPrint, root.InjectedPrint);

        // Unconfigured built-in capability on an empty RaviaBridgeServices resolves Unsupported* singleton via DI.
        var emptyBridge = new RaviaBridgeServices();
        Assert.Same(UnsupportedPrintService.Instance, emptyBridge.GetService(typeof(IPrintService)));
        Assert.Same(NullClipboard.Instance, emptyBridge.GetService(typeof(IClipboard)));
        Assert.Null(emptyBridge.GetService(typeof(ITestCustomPluginService)));

        // Parallel RaviaBridgeServices instances never cross-contaminate O(1) slots.
        using var bridgeA = new RaviaBridgeServices();
        using var bridgeB = new RaviaBridgeServices();
        bridgeA.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("A"));
        bridgeB.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("B"));
        Assert.Equal("A", bridgeA.GetRequiredService<ITestCustomPluginService>().Name);
        Assert.Equal("B", bridgeB.GetRequiredService<ITestCustomPluginService>().Name);
    }

    // Must-Fail #3: Lazy factory isolation & 5-stage reverse teardown ordering
    [Fact]
    public void MustFail3_LazyFactoriesNeverInvokeUnusedAndTeardownRunsInReverseOrder()
    {
        var log = new List<string>();
        int unusedFactoryInvocations = 0;
        int usedFactoryInvocations = 0;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 Lifecycle")
            .UsePlugin(new RecordingPlugin("first", log, ctx =>
            {
                ctx.Bridge.RegisterService<ITestCustomPluginService>(() =>
                {
                    usedFactoryInvocations++;
                    return new TestCustomPluginService("used", log);
                });
                ctx.Bridge.RegisterOrUpdateDefault<IWebAuthenticator>(() =>
                {
                    unusedFactoryInvocations++;
                    return new InMemoryWebAuthenticator();
                });
            }))
            .UsePlugin(new RecordingPlugin("second", log))
            .UseRoot(sp => new DiInspectorRoot(
                RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(DiInspectorRoot)),
                RaviaServiceLookup.GetRequired<ITestCustomPluginService>(sp, typeof(DiInspectorRoot)),
                RaviaServiceLookup.GetRequired<IPrintService>(sp, typeof(DiInspectorRoot)),
                log));

        using (RaviaTestHost host = RaviaTestHost.Create(builder))
        {
            Assert.Equal(1, usedFactoryInvocations);
            Assert.Equal(0, unusedFactoryInvocations);
            Assert.Equal(["plugin:register:first", "plugin:register:second", "root:init"], log);
        }

        // Unused lazy factory was never materialized, even during Dispose().
        Assert.Equal(0, unusedFactoryInvocations);

        // Exact 5-stage reverse teardown order: root:unmount -> plugin:dispose:second -> plugin:dispose:first -> service:used.
        Assert.Equal(
            [
                "plugin:register:first",
                "plugin:register:second",
                "root:init",
                "root:unmount",
                "plugin:dispose:second",
                "plugin:dispose:first",
                "service:used",
            ],
            log);
    }

    [Fact]
    public void RaviaBridgeServices_DuplicateRegistrationThrows_AndUnsupportedSingletonsNeverDispose()
    {
        using var bridge = new RaviaBridgeServices();
        bridge.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("one"));
        Assert.Throws<InvalidOperationException>(() =>
            bridge.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("two")));

        var disposeLog = new List<string>();
        var firstOwned = new TestCustomPluginService("owned-1", disposeLog);
        var secondOwned = new TestCustomPluginService("owned-2", disposeLog);
        bridge.ReplaceService<ITestCustomPluginService>(firstOwned);
        bridge.ReplaceService<ITestCustomPluginService>(secondOwned);
        Assert.True(firstOwned.Disposed);
        Assert.Equal(["service:owned-1"], disposeLog);

        // Replacing with shared UnsupportedTrayIcon singleton does not break Dispose.
        bridge.ReplaceService<ITrayIcon>(UnsupportedTrayIcon.Instance);
        bridge.Dispose();
        Assert.True(secondOwned.Disposed);
        Assert.False(UnsupportedTrayIcon.Instance.IsSupported);
    }

    // Must-Fail #5: HostDeepLinkService & AppleHostHooksCoordinator cold-launch + UI-thread runtime delivery
    [Fact]
    public void MustFail5_HostDeepLinkServiceAndAppleCoordinator_ColdLaunchShortCircuitAndUiThreadDelivery()
    {
        using var coordinator = new AppleHostHooksCoordinator();
        var coldUri = new Uri("ravia://albums/42?tab=map");
        coordinator.CaptureInitialOpenUrl(coldUri, "com.apple.Safari");

        int uiPosts = 0;
        bool onUiThread = false;
        var hostContext = new StubHostContext(
            isMainThread: () => onUiThread,
            tryPost: action =>
            {
                uiPosts++;
                bool prev = onUiThread;
                onUiThread = true;
                try
                {
                    action();
                }
                finally
                {
                    onUiThread = prev;
                }

                return true;
            });

        using var deepLinks = new HostDeepLinkService(hostContext, coordinator);
        Assert.True(deepLinks.IsSupported);
        Assert.Equal(coldUri, deepLinks.InitialUri);
        Assert.Equal(coldUri, deepLinks.LatestUri);

        Assert.True(deepLinks.TryConsumeInitialUri(out Uri? consumed));
        Assert.Equal(coldUri, consumed);
        Assert.Null(deepLinks.InitialUri);
        Assert.False(deepLinks.TryConsumeInitialUri(out Uri? secondConsume));
        Assert.Null(secondConsume);

        // Synchronous Apple handler short-circuiting.
        int firstHits = 0;
        int secondHits = 0;
        using IDisposable h1 = coordinator.RegisterOpenUrlHandler(u =>
        {
            firstHits++;
            return u.Host == "stop";
        });
        using IDisposable h2 = coordinator.RegisterOpenUrlHandler(_ =>
        {
            secondHits++;
            return true;
        });

        var delivered = new List<(Uri Uri, bool WasOnUiThread)>();
        IDisposable sub = deepLinks.Subscribe(evt => delivered.Add((evt.Uri, onUiThread)));

        // Off-thread runtime open-URL short-circuits h2 and marshals deep-link subscriber to UI thread.
        Assert.True(coordinator.DispatchOpenUrl(new Uri("ravia://stop/item")));
        Assert.Equal(1, firstHits);
        Assert.Equal(0, secondHits);
        Assert.Equal(1, uiPosts);
        Assert.Single(delivered);
        Assert.True(delivered[0].WasOnUiThread);

        // Universal Link (NSUserActivityTypeBrowsingWeb) dispatches through coordinator to deep-link subscribers.
        int uaHits = 0;
        using IDisposable uaSub = coordinator.RegisterContinueUserActivityHandler(act =>
        {
            uaHits++;
            return act.IsBrowsingWeb;
        });
        var universalLink = new Uri("https://perfecttimeline.app/share/abc");
        Assert.True(coordinator.DispatchContinueUserActivity(
            new AppleUserActivity(AppleUserActivity.BrowsingWebActivityType, universalLink, "Share")));
        Assert.Equal(1, uaHits);
        Assert.Equal(2, delivered.Count);
        Assert.Equal(universalLink, delivered[1].Uri);
        Assert.Equal(universalLink, deepLinks.LatestUri);

        // Unsubscribing stops delivery cleanly.
        sub.Dispose();
        _ = coordinator.DispatchOpenUrl(new Uri("ravia://after/dispose"));
        Assert.Equal(2, delivered.Count);

        // APNs & background URL session dispatch coverage.
        byte[]? capturedToken = null;
        string? capturedError = null;
        string? capturedPayload = null;
        var apns = new RecordingApnsHandler(
            t => capturedToken = t.ToArray(),
            e => capturedError = e,
            p => capturedPayload = p);
        using IDisposable apnsReg = coordinator.RegisterRemoteNotificationHandler(apns);
        coordinator.DispatchRemoteNotificationRegistration([1, 2, 3, 4]);
        coordinator.DispatchRemoteNotificationRegistrationFailed("offline");
        coordinator.DispatchRemoteNotificationReceived("{\"aps\":{\"badge\":1}}");
        Assert.Equal([1, 2, 3, 4], capturedToken);
        Assert.Equal("offline", capturedError);
        Assert.Equal("{\"aps\":{\"badge\":1}}", capturedPayload);

        bool bgHandled = false;
        using IDisposable bgReg = coordinator.RegisterBackgroundUrlSessionHandler((id, done) =>
        {
            bgHandled = id == "upload-1";
            done();
            return true;
        });
        bool doneCalled = false;
        Assert.True(coordinator.DispatchBackgroundUrlSession("upload-1", () => doneCalled = true));
        Assert.True(bgHandled);
        Assert.True(doneCalled);
    }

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
    public void Regression_Phase1BridgeLayeringPreservesOrder_AndVideoFactoryInvokedOnce()
    {
        var baseDialog = new InMemoryFileDialog();
        var layeredPlatformDialog = new InMemoryFileDialog();
        int videoFactoryCalls = 0;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(baseDialog))
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(layeredPlatformDialog))
            .UseVideoPlayerFactory(() =>
            {
                videoFactoryCalls++;
                return new NullVideoPlayerFactory();
            })
            .UseRoot<SimpleRoot>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.Same(layeredPlatformDialog, host.Bridge.FileDialog);
        Assert.Equal(1, videoFactoryCalls);
    }

    private sealed class SimpleRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in s, selfId.Value);
            b.CloseCol();
        }
    }

    private sealed class NullVideoPlayerFactory : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? sourceUri, bool requireDrm = false)
        {
            _ = sourceUri;
            _ = requireDrm;
            throw new NotSupportedException();
        }
    }

    // Must-Fail #7: Expanded Ravia.Bridge contracts, InMemoryRaviaBridge generic-slot/DI parity & Unsupported* fallbacks
    [Fact]
    public async Task MustFail7_ExpandedBridgeContracts_InMemoryAndUnsupportedParity()
    {
        using var inMem = new InMemoryRaviaBridge();
        IRaviaBridge bridge = inMem;

        // IAppDirectories
        Assert.True(bridge.AppDirectories.IsSupported);
        Assert.NotEmpty(bridge.AppDirectories.AppDataDirectory);
        Assert.True(bridge.AppDirectories.TrySetExcludeFromBackup("/tmp/cache.db", true));
        Assert.True(inMem.AppDirectories.IsExcludedFromBackup("/tmp/cache.db"));
        Assert.False(bridge.AppDirectories.TrySetExcludeFromBackup(" ", true));

        // IShare.RevealInFileManagerAsync
        Assert.True(bridge.Share.CanRevealInFileManager);
        Assert.True(await bridge.Share.RevealInFileManagerAsync("/tmp/export.mp4"));
        Assert.Equal(["/tmp/export.mp4"], inMem.Share.RevealedFilePaths);
        Assert.False(await bridge.Share.RevealInFileManagerAsync(" "));

        // IWebAuthenticator + TryGetQueryParameter (query & fragment)
        var authOptions = new WebAuthenticatorOptions(
            new Uri("https://idp.example.com/authorize"),
            new Uri("ravia://auth/callback"),
            PreferEphemeralSession: true);
        inMem.WebAuthenticator.EnqueueResult(
            WebAuthenticatorResult.Succeeded(new Uri("ravia://auth/callback?code=xyz%20123#state=s1")));
        WebAuthenticatorResult authResult = await bridge.WebAuthenticator.AuthenticateAsync(authOptions);
        Assert.Equal(WebAuthenticatorStatus.Success, authResult.Status);
        Assert.True(authResult.TryGetQueryParameter("code", out string? code));
        Assert.Equal("xyz 123", code);
        Assert.True(authResult.TryGetQueryParameter("state", out string? state));
        Assert.Equal("s1", state);
        Assert.False(authResult.TryGetQueryParameter("missing", out string? missing));
        Assert.Null(missing);

        WebAuthenticatorResult invalidAuth = await bridge.WebAuthenticator.AuthenticateAsync(
            new WebAuthenticatorOptions(new Uri("ftp://bad"), new Uri("ravia://cb")));
        Assert.Equal(WebAuthenticatorStatus.InvalidRequest, invalidAuth.Status);

        // IDeepLinkService
        inMem.DeepLinks.SetInitialUri(new Uri("ravia://open/1"));
        Assert.True(bridge.DeepLinks.TryConsumeInitialUri(out Uri? initUri));
        Assert.Equal(new Uri("ravia://open/1"), initUri);
        Uri? liveUri = null;
        using IDisposable dlSub = bridge.DeepLinks.Subscribe(e => liveUri = e.Uri);
        inMem.DeepLinks.SimulateUri(new Uri("ravia://open/2"));
        Assert.Equal(new Uri("ravia://open/2"), liveUri);

        // IMediaPicker
        inMem.MediaPicker.EnqueuePickResult(MediaPickerResult.Picked(new MediaPickerItem("/tmp/p.jpg", "image/jpeg", "p.jpg")));
        inMem.MediaPicker.EnqueueCaptureResult(MediaPickerResult.Picked(new MediaPickerItem("/tmp/c.mp4", "video/mp4", "c.mp4")));
        MediaPickerResult pickRes = await bridge.MediaPicker.PickAsync(new MediaPickerOptions(MediaKind.Photo, AllowMultiple: true));
        Assert.Equal(MediaPickerStatus.Picked, pickRes.Status);
        Assert.Equal("/tmp/p.jpg", pickRes.FirstItem?.FilePath);
        MediaPickerResult capRes = await bridge.MediaPicker.CaptureAsync(new MediaPickerOptions(MediaKind.Video));
        Assert.Equal("/tmp/c.mp4", capRes.FirstItem?.FilePath);

        // IPrintService
        PrintResult invalidPrint = await bridge.Print.PrintAsync(new PrintRequest("", PrintDocumentKind.PlainText, TextContent: "hi"));
        Assert.Equal(PrintStatus.InvalidRequest, invalidPrint.Status);
        PrintResult okPrint = await bridge.Print.PrintAsync(new PrintRequest("Receipt", PrintDocumentKind.PlainText, TextContent: "Hello"));
        Assert.Equal(PrintStatus.Completed, okPrint.Status);
        Assert.Single(inMem.Print.History);

        // InMemoryRaviaBridge generic-slot + IServiceProvider + IRaviaBridgeOverrideProvider parity
        inMem.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("inmem-plugin"));
        Assert.True(bridge.TryGetService<ITestCustomPluginService>(out ITestCustomPluginService? custom));
        Assert.Equal("inmem-plugin", custom.Name);
        Assert.Same(custom, inMem.GetService(typeof(ITestCustomPluginService)));
        Assert.Same(inMem.Print, inMem.GetService(typeof(IPrintService)));

        // Unsupported* allocation-free fallbacks
        Assert.False(UnsupportedAppDirectories.Instance.IsSupported);
        Assert.False(UnsupportedAppDirectories.Instance.TrySetExcludeFromBackup("/a", true));
        Assert.Equal(WebAuthenticatorStatus.Unavailable, (await UnsupportedWebAuthenticator.Instance.AuthenticateAsync(authOptions)).Status);
        Assert.False(UnsupportedDeepLinkService.Instance.IsSupported);
        Assert.False(UnsupportedDeepLinkService.Instance.TryConsumeInitialUri(out Uri? uInit));
        Assert.Null(uInit);
        using (UnsupportedDeepLinkService.Instance.Subscribe(_ => { })) { }
        Assert.Equal(MediaPickerStatus.Unavailable, (await UnsupportedMediaPicker.Instance.PickAsync()).Status);
        Assert.Equal(MediaPickerStatus.Unavailable, (await UnsupportedMediaPicker.Instance.CaptureAsync()).Status);
        Assert.Equal(PrintStatus.Unavailable, (await UnsupportedPrintService.Instance.PrintAsync(new PrintRequest("J", PrintDocumentKind.PlainText, TextContent: "x"))).Status);
        IShare unsupportedShare = UnsupportedShare.Instance;
        Assert.False(unsupportedShare.CanRevealInFileManager);
        Assert.False(await unsupportedShare.RevealInFileManagerAsync("/tmp/a"));
    }

    [Fact]
    public async Task MacOsPureBridgeHelpersAndVideoPluginWorkDeterministically()
    {
        // MacOsAppDirectories sanitization
        Assert.Equal("Perfect-Timeline", MacOsAppDirectories.SanitizeFolderSegment("Perfect Timeline"));
        Assert.Equal("com.ravia.app", MacOsAppDirectories.SanitizeFolderSegment("com.ravia.app"));
        Assert.Equal("RaviaApp", MacOsAppDirectories.SanitizeFolderSegment("   "));

        // MacOsWebAuthenticator scheme validation
        Assert.False(MacOsWebAuthenticator.ValidateOptions(
            new WebAuthenticatorOptions(new Uri("https://a.com"), new Uri("https://cb.com")),
            out string? httpErr));
        Assert.NotNull(httpErr);
        Assert.True(MacOsWebAuthenticator.ValidateOptions(
            new WebAuthenticatorOptions(new Uri("https://a.com"), new Uri("ravia://cb")),
            out string? okErr));
        Assert.Null(okErr);

        // MacOsMediaPicker wrapper over IFileDialog
        var fakeDialog = new InMemoryFileDialog();
        fakeDialog.EnqueueOpenResult(FileDialogResult.Selected("/tmp/photo.heic", "/tmp/clip.mp4"));
        var picker = new MacOsMediaPicker(fakeDialog);
        Assert.True(picker.IsSupported);
        Assert.False(picker.IsCaptureSupported);
        MediaPickerResult picked = await picker.PickAsync(new MediaPickerOptions(MediaKind.Any, AllowMultiple: true));
        Assert.Equal(MediaPickerStatus.Picked, picked.Status);
        Assert.Equal(2, picked.Items.Length);
        Assert.Equal("image/heic", picked.Items[0].ContentType);
        Assert.Equal("video/mp4", picked.Items[1].ContentType);
        Assert.Equal(MediaPickerStatus.Unavailable, (await picker.CaptureAsync()).Status);

        // MacOsPrintService validation
        Assert.False(MacOsPrintService.ValidateRequest(
            new PrintRequest("Doc", PrintDocumentKind.PdfFile, FilePath: "/definitely/does/not/exist.pdf"),
            out string? missingFileErr));
        Assert.NotNull(missingFileErr);
        Assert.True(MacOsPrintService.ValidateRequest(
            new PrintRequest("Doc", PrintDocumentKind.PlainText, TextContent: "Hello"),
            out string? textOkErr));
        Assert.Null(textOkErr);

        // RaviaVideoPluginExtensions UseVideo() registers IVideoPlayerFactory via RaviaPluginContext
        RaviaAppBuilder videoBuilder = RaviaAppBuilder.Create()
            .UseVideo(syntheticOnly: true)
            .UseRoot<EmptyRoot>();
        using RaviaTestHost host = RaviaTestHost.Create(videoBuilder);
        Assert.True(host.Bridge.TryGetService<IVideoPlayerFactory>(out IVideoPlayerFactory? vFactory));
        Assert.NotNull(vFactory);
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

    [Fact]
    public void ResolveBridgeServices_PreservesFactoryRaviaBridgeServices_AndFailsFastOnCustomNonMutableBridge()
    {
        var hostContext = new StubHostContext(() => true, action =>
        {
            action();
            return true;
        });

        // 1. Null hostContext throws ArgumentNullException
        Assert.Throws<ArgumentNullException>(() =>
            RaviaAppConfiguration.ResolveBridgeServices(null, null!));

        // 2. Null bridgeFactory returns a fresh RaviaBridgeServices instance
        using RaviaBridgeServices defaultBridge = RaviaAppConfiguration.ResolveBridgeServices(null, hostContext);
        Assert.NotNull(defaultBridge);

        // 3. bridgeFactory returning RaviaBridgeServices preserves exact instance & pre-registered capabilities across ApplyToHost
        var customClipboard = new InMemoryClipboard();
        customClipboard.SetText("from-factory");
        using var factoryBridge = RaviaBridgeServices.WithClipboard(customClipboard);

        RaviaBridgeServices resolved = RaviaAppConfiguration.ResolveBridgeServices(_ => factoryBridge, hostContext);
        Assert.Same(factoryBridge, resolved);

        var config = RaviaAppBuilder.Create()
            .ConfigureBridge((b, _) => b.RegisterOrUpdateDefault<IFileDialog>(new InMemoryFileDialog(), ownsLifetime: false))
            .BuildConfiguration();
        using var externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction);
        var disposables = new List<IDisposable>();
        _ = config.ApplyToHost(hostContext, resolved, externalTextures, disposables);
        Assert.Same(customClipboard, resolved.Clipboard);
        Assert.Equal("from-factory", resolved.Clipboard.GetText());
        Assert.IsType<InMemoryFileDialog>(resolved.FileDialog);

        // 4. bridgeFactory returning a custom non-RaviaBridgeServices IRaviaBridge disposes it and throws InvalidOperationException
        var nonMutableBridge = new DisposableCustomBridgeDouble();
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            RaviaAppConfiguration.ResolveBridgeServices(_ => nonMutableBridge, hostContext));
        Assert.True(nonMutableBridge.Disposed);
        Assert.Contains("RaviaBridgeServices", ex.Message, StringComparison.Ordinal);

        // 5. bridgeFactory returning null throws InvalidOperationException
        Assert.Throws<InvalidOperationException>(() =>
            RaviaAppConfiguration.ResolveBridgeServices(_ => null!, hostContext));
    }

    private sealed class DisposableCustomBridgeDouble : IRaviaBridge, IDisposable
    {
        public bool Disposed { get; private set; }
        public IClipboard Clipboard => NullClipboard.Instance;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;

        public void Dispose() => Disposed = true;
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

    private sealed class EmptyRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style style = Style.Default;
            _ = b.OpenCol(in style, selfId.Value);
            b.CloseCol();
        }
    }

    private sealed class RecordingApnsHandler(
        Action<ReadOnlySpan<byte>> onReg,
        Action<string> onFail,
        Action<string> onRecv) : IAppleRemoteNotificationHandler
    {
        public void DidRegisterForRemoteNotifications(ReadOnlySpan<byte> deviceToken) => onReg(deviceToken);
        public void DidFailToRegisterForRemoteNotifications(string errorMessage) => onFail(errorMessage);
        public void DidReceiveRemoteNotification(string payloadJson) => onRecv(payloadJson);
    }

    private sealed class StubHostContext(Func<bool> isMainThread, Func<Action, bool> tryPost) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Stub";
        public bool IsMainThread => isMainThread();
        public void PostMainThreadAction(Action action) => _ = tryPost(action);
        public bool TryPostMainThreadAction(Action action) => tryPost(action);
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800f; height = 600f; }
    }
}
