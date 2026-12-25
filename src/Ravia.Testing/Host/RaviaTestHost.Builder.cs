using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Testing;

public partial class RaviaTestHost
{
    /// <summary>Host-owned external GPU texture registry attached to this test host.</summary>
    public IExternalTextureHost ExternalTextures => _externalTextures;

    /// <summary>Active per-window <see cref="IAppearanceService"/> when configured on <see cref="RaviaAppBuilder"/>, or <c>null</c>.</summary>
    public IAppearanceService? Appearance => _appearanceHandle;

    /// <summary>Underlying <see cref="GpuViewportManager"/> (exposed for device-loss / remount tests).</summary>
    public GpuViewportManager ViewportManager => _viewportManager;

    /// <summary>
    /// Host <see cref="AppleHostHooksCoordinator"/> exposed when created via
    /// <see cref="Create(RaviaAppBuilder, RaviaTestHostOptions?)"/> for simulating cold-launch and
    /// runtime Apple URL / Handoff / APNs callbacks in headless tests.
    /// </summary>
    public AppleHostHooksCoordinator? AppleHostHooksCoordinator => _testHostContext?.AppleCoordinator;

    /// <summary>
    /// Creates a headless <see cref="RaviaTestHost"/> from a shared <see cref="RaviaAppBuilder"/>
    /// (supporting plugins, deferred Constructor-DI root mounting, <see cref="IExternalTextureHost"/>,
    /// and deterministic E2E fake replacement via <c>ReplaceBridgeService&lt;T&gt;</c>).
    /// </summary>
    public static RaviaTestHost Create(
        RaviaAppBuilder builder,
        RaviaTestHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        RaviaAppConfiguration config = builder.BuildConfiguration();
        RaviaTestHostOptions opts = MergeOptions(config, options);

        ComponentScene<RaviaComponent> scene = ComponentSceneFactory.CreateDeferred(config);
        return new RaviaTestHost(scene, scene.Host, scene.InteractionController, opts, config);
    }

    private static RaviaTestHostOptions MergeOptions(
        RaviaAppConfiguration config,
        RaviaTestHostOptions? overrides)
    {
        if (overrides is not null)
        {
            return new RaviaTestHostOptions
            {
                LogicalWidth = overrides.LogicalWidth,
                LogicalHeight = overrides.LogicalHeight,
                DpiScale = overrides.DpiScale,
                InputModality = overrides.InputModality,
                SafeArea = overrides.SafeArea,
                InitialPalette = overrides.InitialPalette ?? config.InitialPalette,
                LightPalette = overrides.LightPalette ?? config.LightPalette,
                DarkPalette = overrides.DarkPalette ?? config.DarkPalette,
                Services = overrides.Services ?? config.Services,
                ServiceScopeFactory = overrides.ServiceScopeFactory ?? config.ServiceScopeFactory,
                Localization = overrides.Localization ?? config.Localization,
                FocusRingMode = config.FocusRingMode ?? overrides.FocusRingMode,
                EnableThemeToggleKey = overrides.EnableThemeToggleKey,
                ThemeFollowMode = overrides.ThemeFollowMode != ThemeFollowMode.Explicit ? overrides.ThemeFollowMode : config.ThemeFollowMode,
                InitialAccessibilityPreferences = overrides.InitialAccessibilityPreferences,
                EnableGpuRendering = overrides.EnableGpuRendering,
                VirtualFrameStepSeconds = overrides.VirtualFrameStepSeconds,
                MaxImageCacheBytes = config.MaxImageCacheBytes > 0 ? config.MaxImageCacheBytes : overrides.MaxImageCacheBytes,
                MaxViewportBytes = config.MaxViewportBytes > 0 ? config.MaxViewportBytes : overrides.MaxViewportBytes,
                MaxVideoBytes = config.MaxVideoBytes > 0 ? config.MaxVideoBytes : overrides.MaxVideoBytes,
                Bridge = overrides.Bridge,
                ImageFetcherFactory = overrides.ImageFetcherFactory ?? config.ImageFetcherFactory,
                VideoPlayerFactory = overrides.VideoPlayerFactory,
                NativeHostBackend = overrides.NativeHostBackend ?? config.NativeHostBackend,
                SystemMaterialProvider = overrides.SystemMaterialProvider,
                InitialRenderCapabilities = overrides.InitialRenderCapabilities,
                RendererMode = overrides.RendererMode != RaviaRendererMode.Auto ? overrides.RendererMode : config.RendererMode,
                ForceSystemSoftwareAdapter = overrides.ForceSystemSoftwareAdapter,
                RendererEnvironmentOverride = overrides.RendererEnvironmentOverride,
                CpuPixelProducerFactory = overrides.CpuPixelProducerFactory,
                CaptureExceptions = overrides.CaptureExceptions,
                PlatformPrimaryModifier = overrides.PlatformPrimaryModifier,
                UseDeterministicTestFont = overrides.UseDeterministicTestFont,
            };
        }

        return new RaviaTestHostOptions
        {
            LogicalWidth = config.LogicalWidth,
            LogicalHeight = config.LogicalHeight,
            InitialPalette = config.InitialPalette,
            LightPalette = config.LightPalette,
            DarkPalette = config.DarkPalette,
            Services = config.Services,
            ServiceScopeFactory = config.ServiceScopeFactory,
            Localization = config.Localization,
            FocusRingMode = config.FocusRingMode ?? FocusRingMode.Always,
            EnableThemeToggleKey = config.EnableThemeToggleKey,
            ThemeFollowMode = config.ThemeFollowMode,
            MaxImageCacheBytes = config.MaxImageCacheBytes > 0 ? config.MaxImageCacheBytes : RaviaTestHostOptions.Default.MaxImageCacheBytes,
            MaxViewportBytes = config.MaxViewportBytes > 0 ? config.MaxViewportBytes : RaviaTestHostOptions.Default.MaxViewportBytes,
            MaxVideoBytes = config.MaxVideoBytes > 0 ? config.MaxVideoBytes : RaviaTestHostOptions.Default.MaxVideoBytes,
            ImageFetcherFactory = config.ImageFetcherFactory,
            VideoPlayerFactory = null,
            NativeHostBackend = config.NativeHostBackend,
            RendererMode = config.RendererMode,
        };
    }

    private static void SeedTestBridgeDefaults(
        RaviaBridgeServices target,
        InMemoryRaviaBridge defaults,
        TestBridgeHostContext hostContext)
    {
        target.RegisterOrUpdateDefault<IClipboard>(defaults.Clipboard);
        target.RegisterOrUpdateDefault<IFileDialog>(defaults.FileDialog);
        target.RegisterOrUpdateDefault<ISecureStore>(defaults.SecureStore);
        target.RegisterOrUpdateDefault<IShare>(defaults.Share);
        target.RegisterOrUpdateDefault<INotifications>(defaults.Notifications);
        target.RegisterOrUpdateDefault<IMenuBar>(defaults.MenuBar);
        target.RegisterOrUpdateDefault<ITrayIcon>(defaults.TrayIcon);
        target.RegisterOrUpdateDefault<IHaptics>(defaults.Haptics);
        target.RegisterOrUpdateDefault<IAppDirectories>(defaults.AppDirectories);
        target.RegisterOrUpdateDefault<IWebAuthenticator>(defaults.WebAuthenticator);
        target.RegisterOrUpdateDefault<IDeepLinkService>(() => new HostDeepLinkService(hostContext, hostContext.AppleCoordinator));
        target.RegisterOrUpdateDefault<IMediaPicker>(defaults.MediaPicker);
        target.RegisterOrUpdateDefault<IPrintService>(defaults.Print);
    }

    private sealed class TestBridgeHostContext(
        string title,
        float logicalWidth,
        float logicalHeight,
        Func<Action, bool> tryPostToUiThread,
        Func<bool> isMainThread,
        CancellationToken shutdownToken,
        IExternalTextureHost externalTextures) : IBridgeHostContext, IDisposable
    {
        private readonly AppleHostHooksCoordinator _appleCoordinator = new();
        private readonly TestAppleHostHooks _appleHooks = new();

        public AppleHostHooksCoordinator AppleCoordinator => _appleCoordinator;

        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => title;
        public bool IsMainThread => isMainThread();
        public CancellationToken ShutdownToken => shutdownToken;

        public void PostMainThreadAction(Action action) => _ = tryPostToUiThread(action);
        public bool TryPostMainThreadAction(Action action) => tryPostToUiThread(action);
        public void RequestClose() { }

        public void GetLogicalContentSize(out float width, out float height)
        {
            width = logicalWidth;
            height = logicalHeight;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (externalTextures is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            if (_appleCoordinator is TExtension deepLinkSource)
            {
                extension = deepLinkSource;
                return true;
            }

            if (_appleHooks is TExtension apple)
            {
                _appleHooks.Bind(_appleCoordinator);
                extension = apple;
                return true;
            }

            extension = null;
            return false;
        }

        public void Dispose() => _appleCoordinator.Dispose();
    }

    private sealed class TestAppleHostHooks : IAppleHostHooks
    {
        private AppleHostHooksCoordinator? _coordinator;

        public void Bind(AppleHostHooksCoordinator coordinator) => _coordinator = coordinator;

        public AppleHostPlatform Platform => AppleHostPlatform.MacOS;
        public nint PresentationWindowHandle => 0;
        public nint PresentationViewControllerHandle => 0;
        public Uri? InitialOpenUrl => _coordinator?.InitialUri;

        public IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler) =>
            _coordinator!.RegisterOpenUrlHandler(handler);

        public IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler) =>
            _coordinator!.RegisterContinueUserActivityHandler(handler);

        public IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler) =>
            _coordinator!.RegisterRemoteNotificationHandler(handler);

        public IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler) =>
            _coordinator!.RegisterBackgroundUrlSessionHandler(handler);

        public AppleBookmarkResult TryCreateSecurityScopedBookmark(string path, bool readOnly = true) =>
            AppleBookmarkResult.Failure("Headless test host.");

        public AppleResolvedBookmarkResult TryResolveSecurityScopedBookmark(ReadOnlySpan<byte> bookmarkData, bool readOnly = true) =>
            AppleResolvedBookmarkResult.Failure("Headless test host.");

        public bool TryStartAccessingSecurityScopedResource(string path, [MaybeNullWhen(false)] out IDisposable accessScope)
        {
            accessScope = null;
            return false;
        }

        public bool TrySetExcludeFromBackup(string path, bool exclude) => false;
    }
}
