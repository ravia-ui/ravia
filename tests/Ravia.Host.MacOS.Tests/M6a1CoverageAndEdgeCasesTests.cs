using Ravia.Bridge;
using Ravia.Host.MacOS.Bridge;
using Xunit;
using static Ravia.Tests.M6a1CoverageAndEdgeCasesTestsSupport;

namespace Ravia.Host.MacOS.Tests;

public sealed class M6a1CoverageAndEdgeCasesTests
{
    private sealed class DummyVideoFactory : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? sourceUri, bool requireDrm = false)
        {
            _ = sourceUri;
            _ = requireDrm;
            throw new NotSupportedException();
        }
    }

    private sealed class DummyNativeHostBackend : INativeHostBackend
    {
        public void SetUnderlayModeActive(bool active) => _ = active;
        public void AttachUnderlay(uint slotId, INativeHostSurface surface) { _ = slotId; _ = surface; }
        public void UpdateUnderlay(uint slotId, INativeHostSurface surface, in NativeHostPlacement placement) { _ = slotId; _ = surface; _ = placement; }
        public void DetachUnderlay(uint slotId, INativeHostSurface surface) { _ = slotId; _ = surface; }
    }

    private sealed class DummyLocalization : ILocalization
    {
        public string CurrentCulture => "en-US";
        public bool IsRightToLeft => false;
        public uint CultureEpoch => 1;
        public string this[string key] => key;
        public bool SetCulture(string cultureName) { _ = cultureName; return true; }
        public bool TryGetString(string key, out string value)
        {
            value = key;
            return true;
        }
        public bool TryGetUtf8(string key, out ReadOnlySpan<byte> utf8)
        {
            utf8 = System.Text.Encoding.UTF8.GetBytes(key);
            return true;
        }
        public void Subscribe(IRaviaObserver observer) => _ = observer;
        public void Unsubscribe(IRaviaObserver observer) => _ = observer;
    }

    [Fact]
    public void RaviaAppBuilder_FluentOptionsAndHostExtensions_SnapshotConfigurationAndWindowOptions()
    {
        var services = new RaviaBridgeServices();
        var loc = new DummyLocalization();
        var dummyBackend = new DummyNativeHostBackend();
        var explicitScene = new ComponentScene<ParameterlessRoot>(new ParameterlessRoot());
        var smokeOpts = new SmokeCheckOptions(MaxExpectedDrawCalls: 6);

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("Fluent App")
            .UseInitialSize(800f, 600f)
            .UseBudgets(
                maxImageCacheBytes: 16UL * 1024 * 1024,
                maxViewportBytes: 32UL * 1024 * 1024,
                maxVideoBytes: 24UL * 1024 * 1024,
                maxExternalTextureStagingBytes: 8UL * 1024 * 1024)
            .UseTheme(
                light: default(ThemePalette),
                dark: default(ThemePalette),
                initialDark: true,
                initialPalette: default(ThemePalette),
                enableThemeToggleKey: false)
            .UseLocalization(loc)
            .UseServices(services, () => new RaviaServiceScopeHandle(services, null))
            .UseFocusRingMode(FocusRingMode.KeyboardOnly)
            .UseDiagnostics(port: 5511, authToken: "secret")
            .UseSmokeCheck(smokeOpts)
            .UseNativeHostUnderlay(true)
            .UseHttpImageFetcher()
            .UseVideoPlayerFactory(static () => new DummyVideoFactory())
            .UseNativeHostBackend(dummyBackend)
            .UseMacOsBridge()
            .RegisterBridgeService<ILazyService>(_ => new LazyService(1))
            .ReplaceBridgeService<ILazyService>(_ => new LazyService(2))
            .UseRoot<ParameterlessRoot>()
            .UseScene(explicitScene);

        RaviaAppConfiguration cfg = builder.BuildConfiguration();
        Assert.Equal("Fluent App", cfg.Title);
        Assert.Equal(800f, cfg.LogicalWidth);
        Assert.Equal(600f, cfg.LogicalHeight);
        Assert.Equal(16UL * 1024 * 1024, cfg.MaxImageCacheBytes);
        Assert.Equal(32UL * 1024 * 1024, cfg.MaxViewportBytes);
        Assert.Equal(24UL * 1024 * 1024, cfg.MaxVideoBytes);
        Assert.Equal(8UL * 1024 * 1024, cfg.MaxExternalTextureStagingBytes);
        Assert.True(cfg.InitialDarkTheme);
        Assert.False(cfg.EnableThemeToggleKey);
        Assert.Equal(FocusRingMode.KeyboardOnly, cfg.FocusRingMode);
        Assert.Same(loc, cfg.Localization);
        Assert.Same(services, cfg.Services);
        Assert.NotNull(cfg.ServiceScopeFactory);
        Assert.Equal(5511, cfg.DiagnosticsPort);
        Assert.Equal("secret", cfg.DiagnosticsAuthToken);
        Assert.True(cfg.SmokeCheckMode);
        Assert.True(cfg.EnableNativeHostUnderlay);
        Assert.NotNull(cfg.ImageFetcherFactory);
        Assert.NotNull(cfg.VideoPlayerFactory);
        Assert.Same(dummyBackend, cfg.NativeHostBackend);
        Assert.True(cfg.TryGetHostExtension<IRaviaScene>(out IRaviaScene? sceneExt));
        Assert.Same(explicitScene, sceneExt);
        Assert.True(cfg.TryGetSmokeCheckOptions(out SmokeCheckOptions smoke));
        Assert.Equal(6u, smoke.MaxExpectedDrawCalls);

        WindowOptions winOpts = cfg.ToWindowOptions();
        Assert.Equal("Fluent App", winOpts.Title);
        Assert.Equal(800f, winOpts.LogicalWidth);
        Assert.Equal(600f, winOpts.LogicalHeight);
        Assert.Equal(5511, winOpts.DiagnosticsPort);
        Assert.Equal("secret", winOpts.DiagnosticsAuthToken);
        Assert.Equal(6u, winOpts.SmokeCheckOptions!.Value.MaxExpectedDrawCalls);

        Assert.False(RaviaAppBuilder.Create().BuildConfiguration().IsConfigured);
        Assert.True(RaviaAppBuilder.Create().UseBudgets(maxImageCacheBytes: 1024).BuildConfiguration().IsConfigured);
        Assert.True(cfg.IsConfigured);

        // Validation guards.
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create().UseWindowTitle(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => RaviaAppBuilder.Create().UseInitialSize(0f, 100f));
        Assert.Throws<ArgumentOutOfRangeException>(() => RaviaAppBuilder.Create().UseInitialSize(100f, float.NaN));

        // HeadlessBridgeHostContext contract.
        using var headlessCtx = new HeadlessBridgeHostContext(" ", 640f, 480f);
        Assert.Equal("RaviaApp", headlessCtx.ApplicationTitle);
        Assert.Equal(0, headlessCtx.WindowHandle);
        Assert.Equal(0, headlessCtx.ViewHandle);
        Assert.Equal(0, headlessCtx.ApplicationHandle);
        Assert.True(headlessCtx.IsMainThread);
        headlessCtx.GetLogicalContentSize(out float w, out float h);
        Assert.Equal(640f, w);
        Assert.Equal(480f, h);

        bool ran = false;
        headlessCtx.PostMainThreadAction(() => ran = true);
        Assert.True(ran);
        Assert.False(headlessCtx.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? missingExt));
        Assert.Null(missingExt);

        using var extHost = new ExternalTextureHost();
        headlessCtx.AttachExternalTextureHost(extHost);
        Assert.True(headlessCtx.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? foundExt));
        Assert.Same(extHost, foundExt);

        headlessCtx.RequestClose();
        Assert.True(headlessCtx.ShutdownToken.IsCancellationRequested);
        Assert.False(headlessCtx.TryPostMainThreadAction(static () => { }));
    }

    [Fact]
    public async Task InMemoryAndMacOsBridgeAdapters_GuardAndFallbackPaths()
    {
        // InMemory bridge M6a.1 doubles: cancellations, invalid options, empty queues.
        var bridge = new InMemoryRaviaBridge();
        Assert.False(bridge.AppDirectories.TrySetExcludeFromBackup(" ", true));
        Assert.True(bridge.AppDirectories.TrySetExcludeFromBackup("/data/db", true));
        Assert.True(bridge.AppDirectories.IsExcludedFromBackup("/data/db"));

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        var invalidAuth = new WebAuthenticatorOptions(new Uri("ftp://example.com"), new Uri("myapp://cb"));
        Assert.Equal(WebAuthenticatorStatus.InvalidRequest, (await bridge.WebAuthenticator.AuthenticateAsync(invalidAuth)).Status);
        Assert.Equal(WebAuthenticatorStatus.Cancelled, (await bridge.WebAuthenticator.AuthenticateAsync(
            new WebAuthenticatorOptions(new Uri("https://example.com/auth"), new Uri("myapp://cb")), canceled.Token)).Status);
        Assert.Equal(WebAuthenticatorStatus.Cancelled, (await bridge.WebAuthenticator.AuthenticateAsync(
            new WebAuthenticatorOptions(new Uri("https://example.com/auth"), new Uri("myapp://cb")))).Status);

        Assert.Equal(MediaPickerStatus.Cancelled, (await bridge.MediaPicker.PickAsync(default, canceled.Token)).Status);
        Assert.Equal(MediaPickerStatus.Cancelled, (await bridge.MediaPicker.PickAsync()).Status);
        Assert.Equal(MediaPickerStatus.Cancelled, (await bridge.MediaPicker.CaptureAsync(default, canceled.Token)).Status);
        Assert.Equal(MediaPickerStatus.Cancelled, (await bridge.MediaPicker.CaptureAsync()).Status);
        bridge.MediaPicker.EnqueueCaptureResult(MediaPickerResult.Picked(new MediaPickerItem("/cap.jpg", "image/jpeg")));
        Assert.Equal(MediaPickerStatus.Picked, (await bridge.MediaPicker.CaptureAsync()).Status);

        Assert.Equal(PrintStatus.InvalidRequest, (await bridge.Print.PrintAsync(new PrintRequest(" ", PrintDocumentKind.PlainText, TextContent: "hi"))).Status);
        Assert.Equal(PrintStatus.Cancelled, (await bridge.Print.PrintAsync(new PrintRequest("Doc", PrintDocumentKind.PlainText, TextContent: "hi"), canceled.Token)).Status);
        Assert.Equal(PrintStatus.Completed, (await bridge.Print.PrintAsync(new PrintRequest("Doc", PrintDocumentKind.PlainText, TextContent: "hi"))).Status);
        Assert.Equal(PrintStatus.InvalidRequest, (await bridge.Print.PrintAsync(new PrintRequest("Job", PrintDocumentKind.PdfFile, FilePath: " "))).Status);
        Assert.Equal(PrintStatus.InvalidRequest, (await bridge.Print.PrintAsync(new PrintRequest("Job", PrintDocumentKind.ImageFile, FilePath: " "))).Status);

        // InMemoryDeepLinkService SetInitialUri + HostDeepLinkService lifecycle.
        bridge.DeepLinks.SetInitialUri(new Uri("ravia://reset/path"));
        Assert.Equal("ravia://reset/path", bridge.DeepLinks.InitialUri?.ToString());
        Assert.True(bridge.DeepLinks.TryConsumeInitialUri(out Uri? consumed));
        Assert.Equal("ravia://reset/path", consumed.ToString());
        Assert.False(bridge.DeepLinks.TryConsumeInitialUri(out Uri? second));
        Assert.Null(second);

        // InMemoryFileDialog multi-file, folder, save-as + InMemoryShare reveal.
        bridge.FileDialog.EnqueueOpenResult(FileDialogResult.Selected("/a.png", "/b.png"));
        FileDialogResult multi = await bridge.FileDialog.OpenAsync(new OpenFileDialogOptions(AllowMultiple: true));
        Assert.Equal(2, multi.Paths.Length);
        bridge.FileDialog.EnqueueOpenResult(FileDialogResult.Selected("/my-folder"));
        Assert.Equal("/my-folder", (await bridge.FileDialog.OpenAsync(new OpenFileDialogOptions(CanChooseDirectories: true, CanChooseFiles: false))).FirstPath);
        bridge.FileDialog.EnqueueSaveResult(FileDialogResult.Selected("/out.mp4"));
        Assert.Equal("/out.mp4", (await bridge.FileDialog.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "out.mp4"))).FirstPath);
        Assert.True(bridge.Share.CanRevealInFileManager);
        Assert.True(await bridge.Share.RevealInFileManagerAsync("/out.mp4"));
        Assert.Single(bridge.Share.RevealedFilePaths);
        Assert.False(await bridge.Share.RevealInFileManagerAsync(" "));

        // Unsupported bridge singletons return clean unsupported/unavailable outcomes.
        Assert.False(UnsupportedAppDirectories.Instance.IsSupported);
        Assert.Empty(UnsupportedAppDirectories.Instance.AppDataDirectory);
        Assert.Empty(UnsupportedAppDirectories.Instance.CacheDirectory);
        Assert.NotEmpty(UnsupportedAppDirectories.Instance.TempDirectory);
        Assert.Null(UnsupportedAppDirectories.Instance.DocumentsDirectory);
        Assert.False(UnsupportedAppDirectories.Instance.TrySetExcludeFromBackup("/tmp", true));
        Assert.False(UnsupportedWebAuthenticator.Instance.IsSupported);
        Assert.Equal(WebAuthenticatorStatus.Unavailable, (await UnsupportedWebAuthenticator.Instance.AuthenticateAsync(
            new WebAuthenticatorOptions(new Uri("https://example.com"), new Uri("myapp://cb")))).Status);
        Assert.False(UnsupportedDeepLinkService.Instance.IsSupported);
        Assert.Null(UnsupportedDeepLinkService.Instance.InitialUri);
        Assert.Null(UnsupportedDeepLinkService.Instance.LatestUri);
        Assert.False(UnsupportedDeepLinkService.Instance.TryConsumeInitialUri(out Uri? unsupUri));
        Assert.Null(unsupUri);
        UnsupportedDeepLinkService.Instance.Subscribe(static _ => { }).Dispose();
        Assert.False(UnsupportedMediaPicker.Instance.IsSupported);
        Assert.False(UnsupportedMediaPicker.Instance.IsCaptureSupported);
        Assert.Equal(MediaPickerStatus.Unavailable, (await UnsupportedMediaPicker.Instance.PickAsync()).Status);
        Assert.Equal(MediaPickerStatus.Unavailable, (await UnsupportedMediaPicker.Instance.CaptureAsync()).Status);
        Assert.False(UnsupportedPrintService.Instance.IsSupported);
        Assert.Equal(PrintStatus.Unavailable, (await UnsupportedPrintService.Instance.PrintAsync(
            new PrintRequest("Doc", PrintDocumentKind.PlainText, TextContent: "x"))).Status);
        IShare unsupShare = UnsupportedShare.Instance;
        Assert.False(unsupShare.CanRevealInFileManager);
        Assert.False(await unsupShare.RevealInFileManagerAsync("/x"));

        using var ctx = new HeadlessBridgeHostContext("My App! 123", 400f, 300f);
        var hostSource = new AppleHostHooksCoordinator();
        using var hostDeepLinks = new HostDeepLinkService(ctx, hostSource);
        Assert.True(hostDeepLinks.IsSupported);
        Assert.False(hostDeepLinks.TryConsumeInitialUri(out Uri? noUri));
        Assert.Null(noUri);

        // MacOS bridge pure-logic & pre-cancelled/invalid-request guards (safe headless, zero Cocoa UI).
        var macDirs = new MacOsAppDirectories(ctx);
        Assert.NotEmpty(macDirs.AppDataDirectory);
        Assert.NotEmpty(macDirs.CacheDirectory);
        Assert.NotEmpty(macDirs.TempDirectory);
        Assert.Equal("My-App-123", MacOsAppDirectories.SanitizeFolderSegment("My App! 123"));
        Assert.Equal("RaviaApp", MacOsAppDirectories.SanitizeFolderSegment("!!!"));

        var macAuth = new MacOsWebAuthenticator(ctx);
        Assert.False(macAuth.IsSupported);
        Assert.Equal(WebAuthenticatorStatus.Unavailable, (await macAuth.AuthenticateAsync(
            new WebAuthenticatorOptions(new Uri("https://example.com"), new Uri("myapp://cb")), canceled.Token)).Status);

        var macPrint = new MacOsPrintService(ctx);
        Assert.False(macPrint.IsSupported);
        Assert.Equal(PrintStatus.Unavailable, (await macPrint.PrintAsync(new PrintRequest("J", PrintDocumentKind.PlainText, TextContent: "x"), canceled.Token)).Status);
        Assert.True(MacOsPrintService.ValidateRequest(new PrintRequest("J", PrintDocumentKind.PlainText, TextContent: "x"), out string? okErr));
        Assert.Null(okErr);
        Assert.False(MacOsPrintService.ValidateRequest(new PrintRequest(" ", PrintDocumentKind.PlainText, TextContent: "x"), out string? invErr));
        Assert.NotNull(invErr);
        Assert.False(MacOsPrintService.ValidateRequest(new PrintRequest("J", PrintDocumentKind.PdfFile, FilePath: "/nonexistent/ravia-print.pdf"), out string? missErr));
        Assert.NotNull(missErr);

        var macMedia = new MacOsMediaPicker(ctx);
        Assert.False(macMedia.IsCaptureSupported);
        Assert.Equal(MediaPickerStatus.Unavailable, (await macMedia.PickAsync(default, canceled.Token)).Status);
        Assert.Equal(MediaPickerStatus.Unavailable, (await macMedia.CaptureAsync()).Status);

        var macShare = new MacOsShare(ctx);
        Assert.False(await macShare.RevealInFileManagerAsync(" "));
        Assert.False(await macShare.RevealInFileManagerAsync("/tmp/a", canceled.Token));

        // Legacy RaviaBridgeServices constructor + factory seeding + HostDeepLinkService live pub/sub.
        using (var legacyBridge = new RaviaBridgeServices(
            clipboard: new InMemoryClipboard(),
            fileDialogFactory: static () => new InMemoryFileDialog(),
            secureStoreFactory: static () => new InMemorySecureStore(),
            shareFactory: static () => new InMemoryShare(),
            notificationsFactory: static () => new InMemoryNotifications(),
            menuBarFactory: static () => new InMemoryMenuBar(),
            trayIconFactory: static () => new InMemoryTrayIcon(),
            hapticsFactory: static () => new InMemoryHaptics()))
        {
            Assert.IsType<InMemoryClipboard>(legacyBridge.Clipboard);
            Assert.IsType<InMemoryFileDialog>(legacyBridge.FileDialog);
            Assert.IsType<InMemorySecureStore>(legacyBridge.SecureStore);
            Assert.IsType<InMemoryShare>(legacyBridge.Share);
            Assert.IsType<InMemoryNotifications>(legacyBridge.Notifications);
            Assert.IsType<InMemoryMenuBar>(legacyBridge.MenuBar);
            Assert.IsType<InMemoryTrayIcon>(legacyBridge.TrayIcon);
            Assert.IsType<InMemoryHaptics>(legacyBridge.Haptics);
        }

        var receivedLinks = new List<Uri>();
        using (var sub = hostDeepLinks.Subscribe(e => receivedLinks.Add(e.Uri)))
        {
            _ = hostSource.DispatchOpenUrl(new Uri("ravia://live/1"));
            Assert.Single(receivedLinks);
            Assert.Equal("ravia://live/1", hostDeepLinks.LatestUri?.ToString());
        }

        _ = hostSource.DispatchOpenUrl(new Uri("ravia://live/2"));
        Assert.Single(receivedLinks);
        hostSource.Dispose();
        hostSource.Dispose();
        Assert.False(hostSource.DispatchOpenUrl(new Uri("ravia://after-dispose")));
        Assert.False(hostSource.DispatchContinueUserActivity(new AppleUserActivity(AppleUserActivity.BrowsingWebActivityType, new Uri("https://ravia.dev"))));
        hostSource.RegisterOpenUrlHandler(static _ => true).Dispose();
        hostSource.RegisterContinueUserActivityHandler(static _ => true).Dispose();
        hostSource.RegisterRemoteNotificationHandler(new RecordingApnsHandler()).Dispose();
        hostSource.RegisterBackgroundUrlSessionHandler(static (_, _) => false).Dispose();

        // ExternalTextureHost growth past 8 slots.
        using var growHost = new ExternalTextureHost();
        var ids = new ExternalTextureId[10];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = growHost.RegisterTexture();
            Assert.True(ids[i].IsValid);
        }

        for (int i = 0; i < ids.Length; i++)
        {
            Assert.True(growHost.UnregisterTexture(ids[i]));
        }
    }
}
