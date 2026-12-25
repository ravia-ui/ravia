using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Context supplied to <see cref="IRaviaPlugin.Register"/> during host startup after the native
/// host context, <see cref="IExternalTextureHost"/>, and <see cref="RaviaBridgeServices"/> exist
/// and strictly before root component Constructor DI and <see cref="RaviaComponent.OnInitialized"/> run.
/// </summary>
public sealed class RaviaPluginContext
{
    private Func<IImageFetcher>? _imageFetcherFactory;
    private Func<IVideoPlayerFactory>? _videoPlayerFactory;
    private INativeHostBackend? _nativeHostBackend;

    /// <summary>Creates a plugin registration context bound to host infrastructure.</summary>
    public RaviaPluginContext(
        IBridgeHostContext hostContext,
        RaviaBridgeServices bridge,
        IExternalTextureHost externalTextures,
        RaviaAppConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(externalTextures);
        ArgumentNullException.ThrowIfNull(configuration);
        HostContext = hostContext;
        Bridge = bridge;
        ExternalTextures = externalTextures;
        Configuration = configuration;
        _imageFetcherFactory = configuration.ImageFetcherFactory;
        _videoPlayerFactory = configuration.VideoPlayerFactory;
        _nativeHostBackend = configuration.NativeHostBackend;
    }

    /// <summary>Platform host context exposing window handles, UI-thread posting, shutdown token, and typed host extensions.</summary>
    public IBridgeHostContext HostContext { get; }

    /// <summary>Extensible O(1) generic-slot bridge registry owned by the host.</summary>
    public RaviaBridgeServices Bridge { get; }

    /// <summary>Host-owned external GPU texture registry backed by <c>&lt;GpuViewport&gt;</c>.</summary>
    public IExternalTextureHost ExternalTextures { get; }

    /// <summary>Immutable application configuration built from <see cref="RaviaAppBuilder"/>.</summary>
    public RaviaAppConfiguration Configuration { get; }

    /// <summary>Effective remote image fetcher factory after plugin registration.</summary>
    public Func<IImageFetcher>? ImageFetcherFactory => _imageFetcherFactory;

    /// <summary>Effective video player factory after plugin registration.</summary>
    public Func<IVideoPlayerFactory>? VideoPlayerFactory => _videoPlayerFactory;

    /// <summary>Effective native-host underlay backend after plugin registration.</summary>
    public INativeHostBackend? NativeHostBackend => _nativeHostBackend;

    /// <summary>Configures or replaces the remote <see cref="IImageFetcher"/> factory for the host.</summary>
    public void SetImageFetcherFactory(Func<IImageFetcher>? factory) => _imageFetcherFactory = factory;

    /// <summary>
    /// Configures or layers the <see cref="IVideoPlayerFactory"/> used by <see cref="VideoManager"/>
    /// (allowing platform plugins such as <c>UseAndroidVideo()</c> to layer cleanly over <c>UseVideo()</c>).
    /// </summary>
    public void SetVideoPlayerFactory(Func<IVideoPlayerFactory>? factory) => _videoPlayerFactory = factory;

    /// <summary>Configures the <see cref="INativeHostBackend"/> used for <c>&lt;NativeHost&gt;</c> underlays.</summary>
    public void SetNativeHostBackend(INativeHostBackend? backend) => _nativeHostBackend = backend;
}

/// <summary>
/// Explicit, NativeAOT-trim-safe plugin contract registered via <see cref="RaviaAppBuilder.UsePlugin"/>.
/// Plugins that also implement <see cref="IDisposable"/> are disposed deterministically in reverse
/// registration order after <c>ComponentHost.Clear()</c> and before bridge/GPU teardown.
/// </summary>
public interface IRaviaPlugin
{
    /// <summary>Registers bridge services, host-hook listeners, and capability factories before root mount.</summary>
    void Register(RaviaPluginContext context);
}

/// <summary>
/// Immutable snapshot built from <see cref="RaviaAppBuilder"/> consumed by desktop, mobile, and test hosts.
/// Strictly references <c>Ravia</c> and <c>Ravia.Bridge</c> types (host-specific options travel via
/// <see cref="TryGetHostExtension{TExtension}"/> so optional plugin packages never depend on <c>Ravia.Host</c>).
/// </summary>
public sealed partial class RaviaAppConfiguration
{
    private readonly Dictionary<Type, object>? _hostExtensions;

    internal RaviaAppConfiguration(
        string title,
        float logicalWidth,
        float logicalHeight,
        bool smokeCheckMode,
        ulong maxImageCacheBytes,
        ulong maxViewportBytes,
        ulong maxVideoBytes,
        ulong maxExternalTextureStagingBytes,
        ThemePalette? initialPalette,
        ThemePalette? lightPalette,
        ThemePalette? darkPalette,
        bool? initialDarkTheme,
        ThemeFollowMode themeFollowMode,
        bool enableThemeToggleKey,
        FocusRingMode? focusRingMode,
        IServiceProvider? services,
        Func<RaviaServiceScopeHandle>? serviceScopeFactory,
        ILocalization? localization,
        Func<IImageFetcher>? imageFetcherFactory,
        Func<IVideoPlayerFactory>? videoPlayerFactory,
        INativeHostBackend? nativeHostBackend,
        int? diagnosticsPort,
        string? diagnosticsAuthToken,
        bool enableNativeHostUnderlay,
        Func<IServiceProvider, RaviaComponent>? rootFactory,
        bool rootIsScoped,
        Action<RaviaBridgeServices, IBridgeHostContext>[] bridgeConfigurators,
        IRaviaPlugin[] plugins,
        Action<RaviaBridgeServices, IBridgeHostContext>[] postPluginOverrides,
        Dictionary<Type, object>? hostExtensions,
        bool isConfigured = false,
        RestorationOptions? restorationOptions = null,
        string[]? backgroundTaskIds = null,
        Func<IBridgeHostContext, IRaviaCrashReporter>? crashReporterFactory = null,
        CrashHookOptions? crashHookOptions = null,
        RaviaRendererMode rendererMode = RaviaRendererMode.Auto,
        IStyleProvider[]? styleProviders = null,
        DesignSystemId initialDesignSystemId = default,
        ColorScheme? initialColorScheme = null)
    {
        Title = title;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        SmokeCheckMode = smokeCheckMode;
        MaxImageCacheBytes = maxImageCacheBytes;
        MaxViewportBytes = maxViewportBytes;
        MaxVideoBytes = maxVideoBytes;
        MaxExternalTextureStagingBytes = maxExternalTextureStagingBytes;
        InitialPalette = initialPalette;
        LightPalette = lightPalette;
        DarkPalette = darkPalette;
        InitialDarkTheme = initialDarkTheme;
        ThemeFollowMode = themeFollowMode;
        EnableThemeToggleKey = enableThemeToggleKey;
        FocusRingMode = focusRingMode;
        Services = services;
        ServiceScopeFactory = serviceScopeFactory;
        Localization = localization;
        ImageFetcherFactory = imageFetcherFactory;
        VideoPlayerFactory = videoPlayerFactory;
        NativeHostBackend = nativeHostBackend;
        DiagnosticsPort = diagnosticsPort;
        DiagnosticsAuthToken = diagnosticsAuthToken;
        EnableNativeHostUnderlay = enableNativeHostUnderlay;
        RootFactory = rootFactory;
        RootIsScoped = rootIsScoped;
        BridgeConfigurators = bridgeConfigurators;
        Plugins = plugins;
        PostPluginOverrides = postPluginOverrides;
        _hostExtensions = hostExtensions;
        IsConfigured = isConfigured;
        RestorationOptions = restorationOptions;
        BackgroundTaskIds = backgroundTaskIds ?? Array.Empty<string>();
        CrashReporterFactory = crashReporterFactory;
        CrashHookOptions = crashHookOptions ?? new CrashHookOptions();
        RendererMode = rendererMode;
        StyleProviders = styleProviders ?? Array.Empty<IStyleProvider>();
        InitialDesignSystemId = initialDesignSystemId;
        InitialColorScheme = initialColorScheme;
    }

    /// <summary>Registered immutable design-system <see cref="IStyleProvider"/> instances (empty when unstyled).</summary>
    public IReadOnlyList<IStyleProvider> StyleProviders { get; }

    /// <summary>Initial application default <see cref="DesignSystemId"/> (<see cref="DesignSystemId.None"/> when unstyled).</summary>
    public DesignSystemId InitialDesignSystemId { get; }

    /// <summary>Optional explicit initial application default <see cref="ColorScheme"/> configured via <see cref="RaviaAppBuilder.UseColorScheme"/> or <see cref="RaviaAppBuilder.UseAppearance"/>.</summary>
    public ColorScheme? InitialColorScheme { get; }

    /// <summary>True when at least one <see cref="IStyleProvider"/> or an explicit <see cref="InitialColorScheme"/> was configured.</summary>
    public bool HasAppearanceConfiguration => StyleProviders.Count > 0 || InitialColorScheme.HasValue;

    /// <summary>
    /// Resolves the initial application default <see cref="ColorScheme"/> honoring explicit
    /// <see cref="InitialColorScheme"/>, <see cref="ThemeFollowMode"/>, <see cref="InitialDarkTheme"/>,
    /// <see cref="InitialPalette"/>, and the legacy dark desktop default (0 B GC).
    /// </summary>
    public ColorScheme ResolveInitialColorScheme()
    {
        if (InitialColorScheme.HasValue)
        {
            return InitialColorScheme.Value;
        }

        if (ThemeFollowMode == ThemeFollowMode.System)
        {
            return ColorScheme.System;
        }

        if (InitialDarkTheme.HasValue)
        {
            return InitialDarkTheme.Value ? ColorScheme.Dark : ColorScheme.Light;
        }

        if (InitialPalette.HasValue)
        {
            ThemePalette light = LightPalette ?? ThemePalettes.Light;
            return InitialPalette.Value.GetColor(ThemeColorId.AppBackground) == light.GetColor(ThemeColorId.AppBackground)
                ? ColorScheme.Light
                : ColorScheme.Dark;
        }

        return ColorScheme.Dark;
    }

    /// <summary>Requested desktop/headless renderer selection mode (<c>M14</c> <c>SW1</c>).</summary>
    public RaviaRendererMode RendererMode { get; }

    /// <summary>True when at least one builder configuration method was invoked.</summary>
    public bool IsConfigured { get; }

    /// <summary>Initial window / application title.</summary>
    public string Title { get; }

    /// <summary>Initial logical desktop window width in points.</summary>
    public float LogicalWidth { get; }

    /// <summary>Initial logical desktop window height in points.</summary>
    public float LogicalHeight { get; }

    /// <summary>When <c>true</c>, desktop hosts run the deterministic NativeAOT smoke check and exit.</summary>
    public bool SmokeCheckMode { get; }

    /// <summary>GPU image cache VRAM byte budget (0 uses host platform default).</summary>
    public ulong MaxImageCacheBytes { get; }

    /// <summary>Offscreen <c>&lt;GpuViewport&gt;</c> VRAM byte budget (0 uses host platform default).</summary>
    public ulong MaxViewportBytes { get; }

    /// <summary>Hardware <c>&lt;Video&gt;</c> YUV texture VRAM byte budget (0 uses host platform default).</summary>
    public ulong MaxVideoBytes { get; }

    /// <summary>Unmanaged staging memory cap for <see cref="IExternalTextureHost"/> (0 uses host platform default).</summary>
    public ulong MaxExternalTextureStagingBytes { get; }

    /// <summary>Optional initial theme palette.</summary>
    public ThemePalette? InitialPalette { get; }

    /// <summary>Optional custom Light theme palette.</summary>
    public ThemePalette? LightPalette { get; }

    /// <summary>Optional custom Dark theme palette.</summary>
    public ThemePalette? DarkPalette { get; }

    /// <summary>Optional explicit initial dark-mode flag.</summary>
    public bool? InitialDarkTheme { get; }

    /// <summary>Controls whether the host follows OS <see cref="SystemColorScheme"/> automatically.</summary>
    public ThemeFollowMode ThemeFollowMode { get; }

    /// <summary>When <c>true</c>, enables the desktop <see cref="KeyCode.T"/> O(1) Light/Dark theme toggle.</summary>
    public bool EnableThemeToggleKey { get; }

    /// <summary>Optional global <see cref="Ravia.FocusRingMode"/> override.</summary>
    public FocusRingMode? FocusRingMode { get; }

    /// <summary>Optional root user <see cref="IServiceProvider"/> for Constructor DI and <see cref="InjectAttribute"/>.</summary>
    public IServiceProvider? Services { get; }

    /// <summary>Optional child DI scope factory for <see cref="RaviaScopedAttribute"/> components.</summary>
    public Func<RaviaServiceScopeHandle>? ServiceScopeFactory { get; }

    /// <summary>Optional reactive <see cref="ILocalization"/> attached to <see cref="ComponentHost"/>.</summary>
    public ILocalization? Localization { get; }

    /// <summary>Optional remote <see cref="IImageFetcher"/> factory.</summary>
    public Func<IImageFetcher>? ImageFetcherFactory { get; }

    /// <summary>Optional <see cref="IVideoPlayerFactory"/> factory.</summary>
    public Func<IVideoPlayerFactory>? VideoPlayerFactory { get; }

    /// <summary>Optional custom <see cref="INativeHostBackend"/>.</summary>
    public INativeHostBackend? NativeHostBackend { get; }

    /// <summary>Optional loopback port override for <c>Ravia.Diagnostics</c>.</summary>
    public int? DiagnosticsPort { get; }

    /// <summary>Optional bearer auth token for <c>Ravia.Diagnostics</c>.</summary>
    public string? DiagnosticsAuthToken { get; }

    /// <summary>Opt-in Android transparent <c>SurfaceView</c> z-order media overlay flag for <c>&lt;NativeHost&gt;</c> underlays.</summary>
    public bool EnableNativeHostUnderlay { get; }

    /// <summary>Deferred zero-reflection root component factory invoked after plugins and bridge overrides are wired.</summary>
    public Func<IServiceProvider, RaviaComponent>? RootFactory { get; }

    /// <summary>When <c>true</c>, mounts the root component via <see cref="ComponentHost.MountScopedRoot"/>.</summary>
    public bool RootIsScoped { get; }

    /// <summary>Ordered Phase-1 bridge default configurators executed before plugins.</summary>
    public IReadOnlyList<Action<RaviaBridgeServices, IBridgeHostContext>> BridgeConfigurators { get; }

    /// <summary>Ordered explicit <see cref="IRaviaPlugin"/> registrations.</summary>
    public IReadOnlyList<IRaviaPlugin> Plugins { get; }

    /// <summary>Ordered Phase-2 post-plugin override callbacks (<c>ReplaceBridgeService&lt;T&gt;</c>).</summary>
    public IReadOnlyList<Action<RaviaBridgeServices, IBridgeHostContext>> PostPluginOverrides { get; }

    /// <summary>Optional configured <see cref="Ravia.Bridge.RestorationOptions"/> from <see cref="RaviaAppBuilder.UseRestoration"/>.</summary>
    public RestorationOptions? RestorationOptions { get; }

    /// <summary>Background task identifiers declared via <see cref="RaviaAppBuilder.UseBackgroundTasks"/>.</summary>
    public IReadOnlyList<string> BackgroundTaskIds { get; }

    /// <summary>Optional opt-in crash reporter factory from <see cref="RaviaAppBuilder.UseCrashReporter(IRaviaCrashReporter, CrashHookOptions?)"/>.</summary>
    public Func<IBridgeHostContext, IRaviaCrashReporter>? CrashReporterFactory { get; }

    /// <summary>Crash hook capture and breadcrumb options configured via <c>UseCrashReporter</c>.</summary>
    public CrashHookOptions CrashHookOptions { get; }

    /// <summary>
    /// Retrieves a typed host-specific extension object (e.g., <c>IRaviaScene</c> or <c>SmokeCheckOptions</c>
    /// stored by <c>Ravia.Host</c> extension methods) with zero reflection.
    /// </summary>
    public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension value)
        where TExtension : class
    {
        if (_hostExtensions is not null &&
            _hostExtensions.TryGetValue(typeof(TExtension), out object? raw) &&
            raw is TExtension typed)
        {
            value = typed;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Resolves the mutable <see cref="RaviaBridgeServices"/> container used by <see cref="ApplyToHost"/>.
    /// When a legacy <paramref name="bridgeFactory"/> is supplied alongside <c>ConfigureApp</c>, it must
    /// return a <see cref="RaviaBridgeServices"/> instance so builder configurators, plugins, and overrides
    /// can layer onto it without silently discarding custom capabilities.
    /// </summary>
    public static RaviaBridgeServices ResolveBridgeServices(
        Func<IBridgeHostContext, IRaviaBridge>? bridgeFactory,
        IBridgeHostContext hostContext)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        if (bridgeFactory is null)
        {
            return new RaviaBridgeServices();
        }

        IRaviaBridge? candidate = bridgeFactory(hostContext);
        if (candidate is RaviaBridgeServices existingServices)
        {
            return existingServices;
        }

        (candidate as IDisposable)?.Dispose();
        throw new InvalidOperationException(
            "When ConfigureApp(RaviaAppBuilder) is used together with BridgeFactory, BridgeFactory must return a RaviaBridgeServices instance; register custom services via builder.ConfigureBridge(...) or builder.ReplaceBridgeService<T>(...).");
    }

    /// <summary>
    /// Executes the locked startup registration pipeline onto <paramref name="bridge"/>:
    /// (1) register <paramref name="externalTextures"/> default, (2) run <see cref="BridgeConfigurators"/>,
    /// (3) run <see cref="Plugins"/>, and (4) apply <see cref="PostPluginOverrides"/> so explicit E2E
    /// fakes always win regardless of builder call order.
    /// </summary>
    public RaviaPluginContext ApplyToHost(
        IBridgeHostContext hostContext,
        RaviaBridgeServices bridge,
        IExternalTextureHost externalTextures,
        List<IDisposable> registeredPluginDisposables)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(externalTextures);
        ArgumentNullException.ThrowIfNull(registeredPluginDisposables);

        bridge.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);

        for (int i = 0; i < BridgeConfigurators.Count; i++)
        {
            BridgeConfigurators[i](bridge, hostContext);
        }

        var pluginContext = new RaviaPluginContext(hostContext, bridge, externalTextures, this);
        for (int i = 0; i < Plugins.Count; i++)
        {
            IRaviaPlugin plugin = Plugins[i];
            plugin.Register(pluginContext);
            if (plugin is IDisposable disposable)
            {
                registeredPluginDisposables.Add(disposable);
            }
        }

        for (int i = 0; i < PostPluginOverrides.Count; i++)
        {
            PostPluginOverrides[i](bridge, hostContext);
        }

        return pluginContext;
    }
}
