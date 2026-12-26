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
/// Explicit, NativeAOT-trim-safe plugin contract registered via <see cref="RaviaAppBuilder.UsePlugin(IRaviaPlugin)"/>.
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
    private readonly RaviaPluginRegistrationEntry[] _pluginEntries;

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
        ColorScheme? initialColorScheme = null,
        RaviaPluginRegistrationEntry[]? pluginEntries = null)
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
        _pluginEntries = pluginEntries ?? BuildFallbackEntries(plugins);
    }

    private static RaviaPluginRegistrationEntry[] BuildFallbackEntries(IRaviaPlugin[] plugins)
    {
        if (plugins.Length == 0)
        {
            return Array.Empty<RaviaPluginRegistrationEntry>();
        }

        var entries = new RaviaPluginRegistrationEntry[plugins.Length];
        for (int i = 0; i < plugins.Length; i++)
        {
            IRaviaPlugin p = plugins[i];
            entries[i] = new RaviaPluginRegistrationEntry(
                PluginId: p.GetType().FullName ?? p.GetType().Name,
                Plugin: p,
                Origin: RaviaPluginRegistrationOrigin.Manual,
                DependsOnPluginIds: Array.Empty<string>(),
                IsAnonymousManual: true);
        }

        return entries;
    }

    /// <summary>
    /// Creates a minimal <see cref="RaviaAppConfiguration"/> carrying head-level CNG-generated plugins
    /// when direct <c>RaviaApp.Run(WindowOptions, IRaviaScene)</c> or ejected mobile <c>CreateScene()</c>
    /// heads launch without an explicit <see cref="RaviaAppBuilder"/>. Returns <c>null</c> when no
    /// generated plugin registrar is registered.
    /// </summary>
    public static RaviaAppConfiguration? TryCreateDefaultGeneratedPluginsConfiguration(
        Func<IImageFetcher>? imageFetcherFactory = null,
        Func<IVideoPlayerFactory>? videoPlayerFactory = null,
        ulong maxImageCacheBytes = 0,
        ulong maxViewportBytes = 0,
        ulong maxVideoBytes = 0,
        ulong maxExternalTextureStagingBytes = 0)
    {
        if (!RaviaGeneratedPluginRegistry.HasDefaultRegistrar)
        {
            return null;
        }

        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        if (imageFetcherFactory is not null)
        {
            builder.UseImageFetcher(imageFetcherFactory);
        }

        if (videoPlayerFactory is not null)
        {
            builder.UseVideoPlayerFactory(videoPlayerFactory);
        }

        if (maxImageCacheBytes > 0 || maxViewportBytes > 0 || maxVideoBytes > 0 || maxExternalTextureStagingBytes > 0)
        {
            builder.UseBudgets(maxImageCacheBytes, maxViewportBytes, maxVideoBytes, maxExternalTextureStagingBytes);
        }

        RaviaAppConfiguration config = builder.BuildConfiguration();
        return config.Plugins.Count > 0 ? config : null;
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
    /// fakes always win regardless of builder call order. Optional <paramref name="hostImageFetcherFactory"/>
    /// and <paramref name="hostVideoPlayerFactory"/> carry host-level property/<c>WindowOptions</c> overrides
    /// so CNG-generated plugins never clobber explicit app factories even when <c>ConfigureApp</c> is used.
    /// </summary>
    public RaviaPluginContext ApplyToHost(
        IBridgeHostContext hostContext,
        RaviaBridgeServices bridge,
        IExternalTextureHost externalTextures,
        List<IDisposable> registeredPluginDisposables,
        Func<IImageFetcher>? hostImageFetcherFactory = null,
        Func<IVideoPlayerFactory>? hostVideoPlayerFactory = null)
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
        if (pluginContext.ImageFetcherFactory is null && hostImageFetcherFactory is not null)
        {
            pluginContext.SetImageFetcherFactory(hostImageFetcherFactory);
        }

        if (pluginContext.VideoPlayerFactory is null && hostVideoPlayerFactory is not null)
        {
            pluginContext.SetVideoPlayerFactory(hostVideoPlayerFactory);
        }

        if (_pluginEntries.Length > 0)
        {
            Func<IVideoPlayerFactory>? explicitAppVideoFactory = VideoPlayerFactory ?? hostVideoPlayerFactory;
            Func<IImageFetcher>? explicitAppImageFactory = ImageFetcherFactory ?? hostImageFetcherFactory;
            bool captureDiagnostics = RaviaPluginDiagnosticsSwitch.IsSupported;
            List<RaviaRegisteredPluginRecord>? diagnosticRecords = captureDiagnostics
                ? new List<RaviaRegisteredPluginRecord>(_pluginEntries.Length)
                : null;

            var seenGeneratedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPluginTypes = new Dictionary<Type, (string PluginId, bool IsGenerated)>();
            var serviceOwners = new Dictionary<Type, PluginClaimOwner>();
            var viewKeyOwners = new Dictionary<(Type PropsType, string ViewKey), PluginClaimOwner>();
            Dictionary<string, HashSet<string>> transitiveDeps = BuildTransitiveDependencyLookup(_pluginEntries);

            var observer = new StartupPluginClaimObserver(serviceOwners, viewKeyOwners, transitiveDeps, captureDiagnostics);
            try
            {
                for (int i = 0; i < _pluginEntries.Length; i++)
                {
                    RaviaPluginRegistrationEntry entry = _pluginEntries[i];
                    IRaviaPlugin plugin = entry.Plugin;
                    Type pluginType = plugin.GetType();
                    string entryPointName = pluginType.FullName ?? pluginType.Name;

                    if (entry.IsGenerated)
                    {
                        if (!seenGeneratedIds.Add(entry.PluginId))
                        {
                            throw new RaviaPluginConflictException(
                                "RAVPLG003",
                                entry.PluginId,
                                entry.PluginId,
                                entryPointName,
                                $"RAVPLG003: Generated plugin '{entry.PluginId}' ({entryPointName}) was registered more than once.");
                        }

                        if (seenPluginTypes.TryGetValue(pluginType, out (string PluginId, bool IsGenerated) existingType))
                        {
                            throw new RaviaPluginConflictException(
                                "RAVPLG003",
                                entry.PluginId,
                                existingType.PluginId,
                                entryPointName,
                                $"RAVPLG003: Duplicate plugin activation for '{entryPointName}' between '{existingType.PluginId}' and generated plugin '{entry.PluginId}'. " +
                                "Remove the manual UsePlugin(...) call or set \"manualRegistration\": true in ravia.plugins.json.");
                        }

                        seenPluginTypes[pluginType] = (entry.PluginId, true);
                    }
                    else
                    {
                        if (seenPluginTypes.TryGetValue(pluginType, out (string PluginId, bool IsGenerated) existingType) && existingType.IsGenerated)
                        {
                            throw new RaviaPluginConflictException(
                                "RAVPLG003",
                                entry.PluginId,
                                existingType.PluginId,
                                entryPointName,
                                $"RAVPLG003: Plugin '{existingType.PluginId}' ({entryPointName}) is already activated by Ravia CNG generated registration. " +
                                "Remove the redundant manual UsePlugin(...) call or set \"manualRegistration\": true in ravia.plugins.json.");
                        }

                        if (!seenPluginTypes.ContainsKey(pluginType))
                        {
                            seenPluginTypes[pluginType] = (entry.PluginId, false);
                        }
                    }

                    Func<IVideoPlayerFactory>? videoBeforeGenerated = entry.IsGenerated ? pluginContext.VideoPlayerFactory : null;
                    Func<IImageFetcher>? imageBeforeGenerated = entry.IsGenerated ? pluginContext.ImageFetcherFactory : null;

                    observer.BeginPlugin(entry);
                    bridge.SetPluginClaimObserver(observer);
                    try
                    {
                        plugin.Register(pluginContext);
                    }
                    finally
                    {
                        bridge.SetPluginClaimObserver(null);
                    }

                    // Explicit app-configured video/image factories (builder.UseVideoPlayerFactory,
                    // WindowOptions.VideoPlayerFactory, or mobile VideoPlayerFactory/ImageFetcherFactory
                    // property overrides) must win over CNG-generated plugins while preserving any earlier
                    // manual plugin's choice and manual UseVideo() -> UseAppleVideo() layering.
                    if (entry.IsGenerated)
                    {
                        if (explicitAppVideoFactory is not null &&
                            !ReferenceEquals(pluginContext.VideoPlayerFactory, videoBeforeGenerated))
                        {
                            Func<IVideoPlayerFactory> effectiveVideo = videoBeforeGenerated ?? explicitAppVideoFactory;
                            pluginContext.SetVideoPlayerFactory(effectiveVideo);
                            bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(effectiveVideo, ownsLifetime: false);
                        }

                        if (explicitAppImageFactory is not null &&
                            !ReferenceEquals(pluginContext.ImageFetcherFactory, imageBeforeGenerated))
                        {
                            pluginContext.SetImageFetcherFactory(imageBeforeGenerated ?? explicitAppImageFactory);
                        }
                    }

                    if (plugin is IDisposable disposable)
                    {
                        registeredPluginDisposables.Add(disposable);
                    }

                    if (diagnosticRecords is not null)
                    {
                        diagnosticRecords.Add(new RaviaRegisteredPluginRecord(
                            PluginId: entry.PluginId,
                            EntryPointType: entryPointName,
                            Origin: entry.Origin,
                            RegisteredServices: observer.TakeCapturedServices(),
                            RegisteredViewKeys: observer.TakeCapturedViewKeys()));
                    }
                }
            }
            finally
            {
                bridge.SetPluginClaimObserver(null);
            }

            if (diagnosticRecords is not null)
            {
                bridge.RegisterInfrastructureDefault<IRaviaPluginDiagnosticsSnapshot>(
                    new RaviaPluginDiagnosticsSnapshot(diagnosticRecords.ToArray()),
                    ownsLifetime: false);
            }
        }

        for (int i = 0; i < PostPluginOverrides.Count; i++)
        {
            PostPluginOverrides[i](bridge, hostContext);
        }

        return pluginContext;
    }

    private static Dictionary<string, HashSet<string>> BuildTransitiveDependencyLookup(
        RaviaPluginRegistrationEntry[] entries)
    {
        var direct = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < entries.Length; i++)
        {
            RaviaPluginRegistrationEntry entry = entries[i];
            if (!direct.TryGetValue(entry.PluginId, out HashSet<string>? set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                direct[entry.PluginId] = set;
            }

            for (int d = 0; d < entry.DependsOnPluginIds.Length; d++)
            {
                string dep = entry.DependsOnPluginIds[d];
                if (!string.IsNullOrWhiteSpace(dep))
                {
                    set.Add(dep);
                }
            }
        }

        var transitive = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, HashSet<string>> kvp in direct)
        {
            var closure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>();
            foreach (string dep in kvp.Value)
            {
                if (!string.Equals(dep, kvp.Key, StringComparison.OrdinalIgnoreCase) && closure.Add(dep))
                {
                    queue.Enqueue(dep);
                }
            }

            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (!direct.TryGetValue(cur, out HashSet<string>? nextDeps))
                {
                    continue;
                }

                foreach (string next in nextDeps)
                {
                    if (!string.Equals(next, kvp.Key, StringComparison.OrdinalIgnoreCase) && closure.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            transitive[kvp.Key] = closure;
        }

        return transitive;
    }

    private readonly record struct PluginClaimOwner(string PluginId, bool IsGenerated, bool IsAnonymousManual);

    private sealed class StartupPluginClaimObserver(
        Dictionary<Type, PluginClaimOwner> serviceOwners,
        Dictionary<(Type PropsType, string ViewKey), PluginClaimOwner> viewKeyOwners,
        Dictionary<string, HashSet<string>> transitiveDeps,
        bool captureDiagnostics) : RaviaBridgeServices.IPluginClaimObserver
    {
        private RaviaPluginRegistrationEntry _current;
        private List<string>? _capturedServices;
        private List<string>? _capturedViewKeys;

        public void BeginPlugin(RaviaPluginRegistrationEntry entry)
        {
            _current = entry;
            _capturedServices = captureDiagnostics ? new List<string>() : null;
            _capturedViewKeys = captureDiagnostics ? new List<string>() : null;
        }

        public IReadOnlyList<string> TakeCapturedServices() =>
            _capturedServices is null || _capturedServices.Count == 0
                ? Array.Empty<string>()
                : _capturedServices.ToArray();

        public IReadOnlyList<string> TakeCapturedViewKeys() =>
            _capturedViewKeys is null || _capturedViewKeys.Count == 0
                ? Array.Empty<string>()
                : _capturedViewKeys.ToArray();

        public void OnServiceClaimed(Type serviceType, bool isFallbackOnly)
        {
            if (isFallbackOnly)
            {
                if (_capturedServices is not null)
                {
                    string fallbackSvcName = serviceType.FullName ?? serviceType.Name;
                    if (!_capturedServices.Contains(fallbackSvcName, StringComparer.Ordinal))
                    {
                        _capturedServices.Add(fallbackSvcName);
                    }
                }

                return;
            }

            if (serviceOwners.TryGetValue(serviceType, out PluginClaimOwner existing) &&
                IsUnrelatedConflict(existing, _current))
            {
                string svcName = serviceType.FullName ?? serviceType.Name;
                throw new RaviaPluginConflictException(
                    "RAVPLG003",
                    _current.PluginId,
                    existing.PluginId,
                    svcName,
                    $"RAVPLG003: Unrelated plugins '{existing.PluginId}' and '{_current.PluginId}' both claim bridge service '{svcName}'. " +
                    "Declare a package dependency, disable one plugin, set \"manualRegistration\": true, or use ReplaceBridgeService<T> for an explicit app override.");
            }

            serviceOwners[serviceType] = new PluginClaimOwner(_current.PluginId, _current.IsGenerated, _current.IsAnonymousManual);
            if (_capturedServices is not null)
            {
                string svcName = serviceType.FullName ?? serviceType.Name;
                if (!_capturedServices.Contains(svcName, StringComparer.Ordinal))
                {
                    _capturedServices.Add(svcName);
                }
            }
        }

        public void OnNativeViewKeyClaimed(Type propsType, string viewKey)
        {
            (Type PropsType, string ViewKey) key = (propsType, viewKey);
            if (viewKeyOwners.TryGetValue(key, out PluginClaimOwner existing) &&
                IsUnrelatedConflict(existing, _current))
            {
                throw new RaviaPluginConflictException(
                    "RAVPLG003",
                    _current.PluginId,
                    existing.PluginId,
                    viewKey,
                    $"RAVPLG003: Unrelated plugins '{existing.PluginId}' and '{_current.PluginId}' both claim NativeView key '{viewKey}' ({propsType.FullName ?? propsType.Name}). " +
                    "Declare a package dependency, disable one plugin, or set \"manualRegistration\": true.");
            }

            viewKeyOwners[key] = new PluginClaimOwner(_current.PluginId, _current.IsGenerated, _current.IsAnonymousManual);
            if (_capturedViewKeys is not null && !_capturedViewKeys.Contains(viewKey, StringComparer.Ordinal))
            {
                _capturedViewKeys.Add(viewKey);
            }
        }

        private bool IsUnrelatedConflict(PluginClaimOwner existing, RaviaPluginRegistrationEntry current)
        {
            if (string.Equals(existing.PluginId, current.PluginId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (DependsOnTransitively(current.PluginId, existing.PluginId) ||
                DependsOnTransitively(existing.PluginId, current.PluginId))
            {
                return false;
            }

            // Enforce strict unrelated-plugin conflict when at least one provider is CNG-generated
            // or when both plugins were registered with explicit distinct plugin IDs.
            return existing.IsGenerated || current.IsGenerated || (!existing.IsAnonymousManual && !current.IsAnonymousManual);
        }

        private bool DependsOnTransitively(string dependentId, string targetId) =>
            transitiveDeps.TryGetValue(dependentId, out HashSet<string>? deps) && deps.Contains(targetId);
    }
}
