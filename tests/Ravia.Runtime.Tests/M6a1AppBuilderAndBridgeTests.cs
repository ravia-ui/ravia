using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.M6a1AppBuilderAndBridgeTestsSupport;

namespace Ravia.Runtime.Tests;

public sealed class M6a1AppBuilderAndBridgeTests
{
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
