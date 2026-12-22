using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M6a1CoverageAndEdgeCasesTests
{
    private static int s_releaseCalls;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnExternalRelease(nint context)
    {
        _ = context;
        Interlocked.Increment(ref s_releaseCalls);
    }

    private static unsafe nint ReleaseCallbackPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &OnExternalRelease;
        return (nint)fn;
    }

    private sealed class ParameterlessRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in s, selfId.Value);
            b.CloseCol();
        }
    }

    private interface ILazyService
    {
        int Id { get; }
    }

    private sealed class LazyService(int id, Action? onDispose = null) : ILazyService, IDisposable
    {
        public int Id => id;
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            onDispose?.Invoke();
        }
    }

    private sealed class DummyViewport : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext context)
        {
            _ = context;
        }
    }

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

    private sealed class RecordingApnsHandler : IAppleRemoteNotificationHandler
    {
        public byte[]? LastToken { get; private set; }
        public string? LastError { get; private set; }
        public string? LastPayload { get; private set; }
        public void DidRegisterForRemoteNotifications(ReadOnlySpan<byte> deviceToken) => LastToken = deviceToken.ToArray();
        public void DidFailToRegisterForRemoteNotifications(string errorMessage) => LastError = errorMessage;
        public void DidReceiveRemoteNotification(string payloadJson) => LastPayload = payloadJson;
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
    public void RaviaTestHost_CreateFromBuilder_WithoutOverrides_WiresDefaultOptionsAndHostContext()
    {
        IBridgeHostContext? capturedCtx = null;
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("Default Options Host")
            .UseInitialSize(320f, 200f)
            .ConfigureBridge((_, ctx) => capturedCtx = ctx)
            .UseRoot<ParameterlessRoot>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.NotNull(capturedCtx);
        Assert.Equal("Default Options Host", capturedCtx!.ApplicationTitle);
        Assert.Equal(0, capturedCtx.WindowHandle);
        Assert.Equal(0, capturedCtx.ViewHandle);
        Assert.Equal(0, capturedCtx.ApplicationHandle);
        capturedCtx.GetLogicalContentSize(out float w, out float h);
        Assert.Equal(320f, w);
        Assert.Equal(200f, h);
        capturedCtx.RequestClose();
        bool posted = false;
        capturedCtx.PostMainThreadAction(() => posted = true);
        _ = host.Pump();
        Assert.True(posted);
        Assert.True(capturedCtx.TryGetHostExtension<IAppleHostHooks>(out IAppleHostHooks? appleHooks));
        Assert.NotNull(appleHooks);
        Assert.False(capturedCtx.TryGetHostExtension<ILazyService>(out ILazyService? absent));
        Assert.Null(absent);
    }

    [Fact]
    public void RaviaBridgeServices_FactoryRegistrationOverridesIServiceProviderAndDisposal()
    {
        int factoryCalls = 0;
        int disposedCount = 0;

        using (var bridge = new RaviaBridgeServices())
        {
            bridge.RegisterService<ILazyService>(() =>
            {
                factoryCalls++;
                return new LazyService(10, () => disposedCount++);
            });

            // Duplicate RegisterService throws.
            Assert.Throws<InvalidOperationException>(() =>
                bridge.RegisterService<ILazyService>(new LazyService(99)));
            Assert.Throws<InvalidOperationException>(() =>
                bridge.RegisterService<ILazyService>(() => new LazyService(99)));

            // Strictly lazy until first lookup.
            Assert.Equal(0, factoryCalls);
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? resolved));
            Assert.Equal(10, resolved.Id);
            Assert.Equal(1, factoryCalls);
            Assert.Same(resolved, bridge.GetService(typeof(ILazyService)));

            // ReplaceService with non-owned instance does not dispose replacement, disposes old owned one.
            var unowned = new LazyService(20, () => disposedCount++);
            bridge.ReplaceService<ILazyService>(unowned, ownsLifetime: false);
            Assert.Equal(1, disposedCount);
            Assert.True(bridge.TryGetOverride(typeof(ILazyService), out object? over));
            Assert.Same(unowned, over);
            Assert.True(((IRaviaBridgeOverrideProvider)bridge).TryGetOverride(typeof(ILazyService), out object? over2));
            Assert.Same(unowned, over2);

            // Subsequent RegisterOrUpdateDefault cannot overwrite explicit ReplaceService override.
            bridge.RegisterOrUpdateDefault<ILazyService>(new LazyService(30));
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? stillOver));
            Assert.Same(unowned, stillOver);

            // IServiceProvider resolves all built-in interfaces and returns null for unknown types.
            Assert.NotNull(bridge.GetService(typeof(IClipboard)));
            Assert.NotNull(bridge.GetService(typeof(IFileDialog)));
            Assert.NotNull(bridge.GetService(typeof(ISecureStore)));
            Assert.NotNull(bridge.GetService(typeof(IShare)));
            Assert.NotNull(bridge.GetService(typeof(INotifications)));
            Assert.NotNull(bridge.GetService(typeof(IMenuBar)));
            Assert.NotNull(bridge.GetService(typeof(ITrayIcon)));
            Assert.NotNull(bridge.GetService(typeof(IHaptics)));
            Assert.NotNull(bridge.GetService(typeof(IAppDirectories)));
            Assert.NotNull(bridge.GetService(typeof(IWebAuthenticator)));
            Assert.NotNull(bridge.GetService(typeof(IDeepLinkService)));
            Assert.NotNull(bridge.GetService(typeof(IMediaPicker)));
            Assert.NotNull(bridge.GetService(typeof(IPrintService)));
            Assert.Null(bridge.GetService(typeof(string)));

            // ReplaceService with lazy factory.
            bridge.ReplaceService<ILazyService>(() => new LazyService(40, () => disposedCount++), ownsLifetime: true);
            Assert.True(bridge.TryGetService<ILazyService>(out ILazyService? lazyRepl));
            Assert.Equal(40, lazyRepl.Id);
        }

        // Owned factory replacement disposed on bridge.Dispose(); unowned was not disposed.
        Assert.Equal(2, disposedCount);

        using var withClip = RaviaBridgeServices.WithClipboard(new InMemoryClipboard());
        Assert.IsType<InMemoryClipboard>(withClip.Clipboard);
    }

    [Fact]
    public void ExternalTextureHost_ValidationClearFrameResizeAndDispose()
    {
        Volatile.Write(ref s_releaseCalls, 0);
        nint releasePtr = ReleaseCallbackPtr();
        int uiPosted = 0;

        using (var host = new ExternalTextureHost(
            action =>
            {
                uiPosted++;
                action();
                return true;
            },
            maxStagingBytes: 4096UL))
        {
            ExternalTextureId id = host.RegisterTexture();
            Assert.Equal(ExternalTextureHost.MaxAllowedTextureDimension, host.MaxTextureDimension);
            Assert.Equal(4096UL, host.MaxStagingBytes);

            // Invalid RGBA8 payloads.
            byte[] small = new byte[16];
            Assert.False(host.PublishRgba8(id, ReadOnlySpan<byte>.Empty, 2, 2, 8));
            Assert.False(host.PublishRgba8(id, small, 0, 2, 8));
            Assert.False(host.PublishRgba8(id, small, 9000, 2, 36000));
            Assert.False(host.PublishRgba8(id, small, 4, 1, 8)); // stride < width * 4
            Assert.False(host.PublishRgba8(id, small, 4, 4, 16)); // length < requiredBytes
            Assert.False(host.PublishRgba8(ExternalTextureId.None, small, 2, 2, 8));

            // Invalid IOSurface payloads immediately fire release callback.
            Assert.False(host.PublishAppleIoSurface(id, 0, 4, 4, GpuViewportFlags.None, releasePtr, 1));
            Assert.False(host.PublishAppleIoSurface(id, (nint)0x123, 0, 4, GpuViewportFlags.None, releasePtr, 2));
            Assert.False(host.PublishAppleIoSurface(id, (nint)0x123, 9000, 4, GpuViewportFlags.None, releasePtr, 3));
            Assert.Equal(3, Volatile.Read(ref s_releaseCalls));

            // Publish RGBA8 then larger RGBA8 (slab growth), then ClearFrame.
            byte[] frame2x2 = new byte[16];
            byte[] frame8x8 = new byte[256];
            Assert.True(host.PublishRgba8(id, frame2x2, 2, 2, 8));
            Assert.True(host.PublishRgba8(id, frame8x8, 8, 8, 32));
            Assert.True(host.AllocatedStagingBytes >= 256UL);

            // Exceeding budget returns false cleanly.
            byte[] huge = new byte[4096];
            Assert.True(host.PublishRgba8(id, frame2x2, 2, 2, 8));
            Assert.False(host.PublishRgba8(id, huge, 32, 32, 128));

            // Pending IOSurface is retired cleanly by ClearFrame.
            Assert.True(host.PublishAppleIoSurface(id, (nint)0x2000, 4, 4, GpuViewportFlags.None, releasePtr, 4));
            Assert.True(host.ClearFrame(id));
            Assert.Equal(4, Volatile.Read(ref s_releaseCalls));
            Assert.False(host.ClearFrame(ExternalTextureId.None));

            // Pending IOSurface is retired cleanly by host.Dispose().
            Assert.True(host.PublishAppleIoSurface(id, (nint)0x2001, 4, 4, GpuViewportFlags.None, releasePtr, 5));
        }

        Assert.Equal(5, Volatile.Read(ref s_releaseCalls));

        // GpuViewportManager targeted redraw overflow (> 16 viewports) + null/disposed ClearExternalBacking.
        using var mgr = new GpuViewportManager();
        for (int i = 0; i < 20; i++)
        {
            mgr.RequestRedraw(new DummyViewport());
        }

        Assert.True(mgr.HasPendingRedraws);
        mgr.ClearExternalBacking(GpuViewportHandle.None);
        mgr.PollExternalRetirements();
    }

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
