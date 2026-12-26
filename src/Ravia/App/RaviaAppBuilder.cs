using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Explicit, NativeAOT-trim-safe fluent builder for configuring a Ravia UI application across
/// macOS, iOS, Android, and headless <c>RaviaTestHost</c> runners. Unused plugins and platform
/// bridge adapters are never referenced and trim to <c>0 B</c> under <c>PublishAot=true</c>.
/// </summary>
public sealed partial class RaviaAppBuilder
{
    private readonly List<Action<RaviaBridgeServices, IBridgeHostContext>> _bridgeConfigurators = new();
    private readonly List<RaviaPluginRegistrationEntry> _pluginEntries = new();
    private readonly List<Action<RaviaBridgeServices, IBridgeHostContext>> _postPluginOverrides = new();
    private Dictionary<Type, object>? _hostExtensions;
    private Dictionary<string, (string PluginId, string[] DependsOn)>? _manualPluginAliasesByType;
    private Dictionary<string, string[]>? _manualPluginDepsById;
    private bool _useGeneratedPlugins = true;

    private string _title = "Ravia UI";
    private float _logicalWidth = 960f;
    private float _logicalHeight = 620f;
    private bool _smokeCheckMode;
    private ulong _maxImageCacheBytes;
    private ulong _maxViewportBytes;
    private ulong _maxVideoBytes;
    private ulong _maxExternalTextureStagingBytes;
    private ThemePalette? _initialPalette;
    private ThemePalette? _lightPalette;
    private ThemePalette? _darkPalette;
    private bool? _initialDarkTheme;
    private ThemeFollowMode _themeFollowMode = ThemeFollowMode.Explicit;
    private bool _enableThemeToggleKey = true;
    private FocusRingMode? _focusRingMode;
    private IServiceProvider? _services;
    private Func<RaviaServiceScopeHandle>? _serviceScopeFactory;
    private ILocalization? _localization;
    private Func<IImageFetcher>? _imageFetcherFactory;
    private Func<IVideoPlayerFactory>? _videoPlayerFactory;
    private INativeHostBackend? _nativeHostBackend;
    private int? _diagnosticsPort;
    private string? _diagnosticsAuthToken;
    private bool _enableNativeHostUnderlay;
    private Func<IServiceProvider, RaviaComponent>? _rootFactory;
    private bool _rootIsScoped;
    private RestorationOptions? _restorationOptions;
    private List<string>? _backgroundTaskIds;
    private Func<IBridgeHostContext, IRaviaCrashReporter>? _crashReporterFactory;
    private CrashHookOptions? _crashHookOptions;
    private RaviaRendererMode _rendererMode = RaviaRendererMode.Auto;
    private bool _isConfigured;

    private RaviaAppBuilder()
    {
    }

    /// <summary>Creates a fresh <see cref="RaviaAppBuilder"/>.</summary>
    public static RaviaAppBuilder Create() => new();

    /// <summary>Sets the initial window / application title.</summary>
    public RaviaAppBuilder UseWindowTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        _title = title;
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Configures the desktop/headless renderer selection mode (<see cref="RaviaRendererMode.Auto"/>,
    /// <see cref="RaviaRendererMode.HardwareOnly"/>, or <see cref="RaviaRendererMode.SoftwareOnly"/>).
    /// </summary>
    public RaviaAppBuilder UseRendererMode(RaviaRendererMode mode)
    {
        _rendererMode = mode;
        _isConfigured = true;
        return this;
    }

    /// <summary>Sets the initial logical window width and height in points (desktop hosts).</summary>
    public RaviaAppBuilder UseInitialSize(float logicalWidth, float logicalHeight)
    {
        if (!float.IsFinite(logicalWidth) || logicalWidth <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalWidth), "Logical width must be a positive finite number.");
        }

        if (!float.IsFinite(logicalHeight) || logicalHeight <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalHeight), "Logical height must be a positive finite number.");
        }

        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _isConfigured = true;
        return this;
    }

    /// <summary>Configures optional VRAM and unmanaged external-texture staging byte budgets (0 keeps host defaults).</summary>
    public RaviaAppBuilder UseBudgets(
        ulong maxImageCacheBytes = 0,
        ulong maxViewportBytes = 0,
        ulong maxVideoBytes = 0,
        ulong maxExternalTextureStagingBytes = 0)
    {
        if (maxImageCacheBytes > 0)
        {
            _maxImageCacheBytes = maxImageCacheBytes;
        }

        if (maxViewportBytes > 0)
        {
            _maxViewportBytes = maxViewportBytes;
        }

        if (maxVideoBytes > 0)
        {
            _maxVideoBytes = maxVideoBytes;
        }

        if (maxExternalTextureStagingBytes > 0)
        {
            _maxExternalTextureStagingBytes = maxExternalTextureStagingBytes;
        }

        _isConfigured = true;
        return this;
    }

    /// <summary>Configures initial, Light, and Dark GPU theme palettes, optional OS <see cref="ThemeFollowMode"/>, and <see cref="KeyCode.T"/> swap key.</summary>
    public RaviaAppBuilder UseTheme(
        ThemePalette? light = null,
        ThemePalette? dark = null,
        bool? initialDark = null,
        ThemePalette? initialPalette = null,
        bool enableThemeToggleKey = true,
        ThemeFollowMode followMode = ThemeFollowMode.Explicit)
    {
        _lightPalette = light;
        _darkPalette = dark;
        _initialDarkTheme = initialDark;
        _initialPalette = initialPalette;
        _enableThemeToggleKey = enableThemeToggleKey;
        _themeFollowMode = followMode;
        _isConfigured = true;
        return this;
    }

    /// <summary>Attaches a reactive <see cref="ILocalization"/> instance to the host.</summary>
    public RaviaAppBuilder UseLocalization(ILocalization localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
        _isConfigured = true;
        return this;
    }

    /// <summary>Configures the root <see cref="IServiceProvider"/> and optional child DI scope factory for Constructor DI &amp; <see cref="InjectAttribute"/>.</summary>
    public RaviaAppBuilder UseServices(
        IServiceProvider services,
        Func<RaviaServiceScopeHandle>? scopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _serviceScopeFactory = scopeFactory;
        _isConfigured = true;
        return this;
    }

    /// <summary>Sets the global default <see cref="FocusRingMode"/> policy.</summary>
    public RaviaAppBuilder UseFocusRingMode(FocusRingMode mode)
    {
        _focusRingMode = mode;
        _isConfigured = true;
        return this;
    }

    /// <summary>Configures loopback <c>Ravia.Diagnostics</c> port and optional bearer token.</summary>
    public RaviaAppBuilder UseDiagnostics(int? port = null, string? authToken = null)
    {
        _diagnosticsPort = port;
        _diagnosticsAuthToken = authToken;
        _isConfigured = true;
        return this;
    }

    /// <summary>Enables or disables desktop deterministic NativeAOT <c>--smoke-check</c> mode.</summary>
    public RaviaAppBuilder UseSmokeCheck(bool enabled = true)
    {
        _smokeCheckMode = enabled;
        _isConfigured = true;
        return this;
    }

    /// <summary>Enables opt-in Android transparent <c>SurfaceView</c> z-order media overlay for <c>&lt;NativeHost&gt;</c> underlays.</summary>
    public RaviaAppBuilder UseNativeHostUnderlay(bool enabled = true)
    {
        _enableNativeHostUnderlay = enabled;
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers a remote HTTP(S) <see cref="IImageFetcher"/> factory.</summary>
    public RaviaAppBuilder UseImageFetcher(Func<IImageFetcher> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _imageFetcherFactory = factory;
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers an <see cref="IVideoPlayerFactory"/> factory.</summary>
    public RaviaAppBuilder UseVideoPlayerFactory(Func<IVideoPlayerFactory> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _videoPlayerFactory = factory;
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers a custom <see cref="INativeHostBackend"/>.</summary>
    public RaviaAppBuilder UseNativeHostBackend(INativeHostBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _nativeHostBackend = backend;
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Adds a Phase-1 bridge configurator executed against the host's <see cref="RaviaBridgeServices"/>
    /// before plugins register. Prefer <see cref="RaviaBridgeServices.RegisterOrUpdateDefault{TService}(TService, bool)"/>
    /// inside platform bridge configurators so explicit <see cref="ReplaceBridgeService{TService}(TService, bool)"/> overrides always win.
    /// </summary>
    public RaviaAppBuilder ConfigureBridge(Action<RaviaBridgeServices, IBridgeHostContext> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _bridgeConfigurators.Add(configure);
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers a default bridge/plugin service instance during Phase-1 startup.</summary>
    public RaviaAppBuilder RegisterBridgeService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        _bridgeConfigurators.Add((bridge, _) => bridge.RegisterOrUpdateDefault(instance, ownsLifetime));
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers a strictly lazy default bridge/plugin service factory during Phase-1 startup.</summary>
    public RaviaAppBuilder RegisterBridgeService<TService>(Func<IBridgeHostContext, TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        _bridgeConfigurators.Add((bridge, ctx) => bridge.RegisterOrUpdateDefault(() => factory(ctx), ownsLifetime));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Explicitly replaces <typeparamref name="TService"/> in the dedicated post-plugin override phase
    /// (<c>IsOverride = true</c>), overriding platform defaults, plugins, and user DI registrations
    /// (designed for deterministic E2E test fakes without editing app UI code).
    /// </summary>
    public RaviaAppBuilder ReplaceBridgeService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        _postPluginOverrides.Add((bridge, _) => bridge.ReplaceService(instance, ownsLifetime));
        _isConfigured = true;
        return this;
    }

    /// <summary>Explicitly replaces <typeparamref name="TService"/> with a lazy factory in the post-plugin override phase.</summary>
    public RaviaAppBuilder ReplaceBridgeService<TService>(Func<IBridgeHostContext, TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        _postPluginOverrides.Add((bridge, ctx) => bridge.ReplaceService(() => factory(ctx), ownsLifetime));
        _isConfigured = true;
        return this;
    }

    /// <summary>Registers an explicit, reflection-free <see cref="IRaviaPlugin"/> instance.</summary>
    public RaviaAppBuilder UsePlugin(IRaviaPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        _pluginEntries.Add(new RaviaPluginRegistrationEntry(
            PluginId: plugin.GetType().FullName ?? plugin.GetType().Name,
            Plugin: plugin,
            Origin: RaviaPluginRegistrationOrigin.Manual,
            DependsOnPluginIds: Array.Empty<string>(),
            IsAnonymousManual: true));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Registers a named manual <see cref="IRaviaPlugin"/> with optional inter-plugin dependency IDs
    /// participating in <c>RAVPLG003</c> conflict checks and diagnostics reporting.
    /// </summary>
    public RaviaAppBuilder UsePlugin(string pluginId, IRaviaPlugin plugin, params string[] dependsOnPluginIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(plugin);
        _pluginEntries.Add(new RaviaPluginRegistrationEntry(
            PluginId: pluginId.Trim(),
            Plugin: plugin,
            Origin: RaviaPluginRegistrationOrigin.Manual,
            DependsOnPluginIds: NormalizeDependencies(dependsOnPluginIds),
            IsAnonymousManual: false));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Registers a CNG-generated <see cref="IRaviaPlugin"/> entry emitted from <c>ravia.plugins.generated.props</c>.
    /// Participates in deterministic topological ordering, <c>RAVPLG003</c> duplicate/conflict detection,
    /// and cold-path diagnostics reporting.
    /// </summary>
    public RaviaAppBuilder UseGeneratedPlugin(string pluginId, IRaviaPlugin plugin, params string[] dependsOnPluginIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(plugin);
        _pluginEntries.Add(new RaviaPluginRegistrationEntry(
            PluginId: pluginId.Trim(),
            Plugin: plugin,
            Origin: RaviaPluginRegistrationOrigin.Generated,
            DependsOnPluginIds: NormalizeDependencies(dependsOnPluginIds),
            IsAnonymousManual: false));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Records a trim-safe mapping from a <c>manualRegistration: true</c> plugin's CLR entry-point type
    /// name to its canonical <paramref name="pluginId"/> (and optional manifest dependencies) so anonymous
    /// or explicit <see cref="UsePlugin(IRaviaPlugin)"/> calls participate in dependency ordering and
    /// <c>RAVPLG003</c> conflict checks without rooting the type.
    /// </summary>
    public RaviaAppBuilder RegisterManualPluginAlias(
        string pluginId,
        string entryPointFullName,
        params string[] dependsOnPluginIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPointFullName);
        string normalizedId = pluginId.Trim();
        string normalizedType = entryPointFullName.Trim();
        if (normalizedType.StartsWith("global::", StringComparison.Ordinal))
        {
            normalizedType = normalizedType["global::".Length..];
        }

        string[] normalizedDeps = NormalizeDependencies(dependsOnPluginIds);
        _manualPluginAliasesByType ??= new Dictionary<string, (string PluginId, string[] DependsOn)>(StringComparer.Ordinal);
        _manualPluginAliasesByType[normalizedType] = (normalizedId, normalizedDeps);
        if (normalizedDeps.Length > 0)
        {
            _manualPluginDepsById ??= new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            _manualPluginDepsById[normalizedId] = normalizedDeps;
        }

        return this;
    }

    /// <summary>
    /// Enables or disables automatic application of head-level CNG-generated plugins registered in
    /// <see cref="RaviaGeneratedPluginRegistry"/> when <see cref="BuildConfiguration"/> runs (default <c>true</c>).
    /// </summary>
    public RaviaAppBuilder UseGeneratedPlugins(bool enabled = true)
    {
        _useGeneratedPlugins = enabled;
        _isConfigured = true;
        return this;
    }

    private static string[] NormalizeDependencies(string[]? deps)
    {
        if (deps is null || deps.Length == 0)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>(deps.Length);
        for (int i = 0; i < deps.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(deps[i]))
            {
                list.Add(deps[i].Trim());
            }
        }

        return list.Count == 0 ? Array.Empty<string>() : list.ToArray();
    }

    /// <summary>Configures a parameterless root <see cref="RaviaComponent"/> mounted after plugins and overrides wire up.</summary>
    public RaviaAppBuilder UseRoot<TRoot>()
        where TRoot : RaviaComponent, new()
    {
        _rootFactory = static _ => new TRoot();
        _rootIsScoped = false;
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Configures a deferred root <see cref="RaviaComponent"/> factory receiving the active host
    /// <see cref="IServiceProvider"/> (including plugins and <see cref="ReplaceBridgeService{TService}(TService, bool)"/> overrides)
    /// for zero-reflection Constructor DI under NativeAOT.
    /// </summary>
    public RaviaAppBuilder UseRoot<TRoot>(Func<IServiceProvider, TRoot> factory, bool scoped = false)
        where TRoot : RaviaComponent
    {
        ArgumentNullException.ThrowIfNull(factory);
        _rootFactory = sp => factory(sp);
        _rootIsScoped = scoped;
        _isConfigured = true;
        return this;
    }

    /// <summary>Configures process-death <see cref="IRestorationState"/> byte budgets and desktop persistence.</summary>
    public RaviaAppBuilder UseRestoration(RestorationOptions options = default)
    {
        _restorationOptions = options.Normalize();
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Registers OS background task handlers directly into <see cref="BackgroundTaskHandlerRegistry.Default"/>
    /// and records their IDs on <see cref="RaviaAppConfiguration.BackgroundTaskIds"/> for pre-launch iOS registration.
    /// </summary>
    public RaviaAppBuilder UseBackgroundTasks(Action<IBackgroundTaskRegistry> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _backgroundTaskIds ??= new List<string>();
        var recorder = new RecordingBackgroundTaskRegistry(_backgroundTaskIds);
        configure(recorder);
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Opts into global NativeAOT crash hooks (<c>AppDomain.UnhandledException</c>, <c>UnobservedTaskException</c>,
    /// UI <c>SynchronizationContext</c>, <c>&lt;ErrorBoundary&gt;</c>, <c>RunAsync</c>, and lifecycle breadcrumbs)
    /// routed to <paramref name="reporter"/>. When uncalled, crash hook installers trim to 0 B.
    /// </summary>
    public RaviaAppBuilder UseCrashReporter(IRaviaCrashReporter reporter, CrashHookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        _crashReporterFactory = _ => reporter;
        _crashHookOptions = options ?? new CrashHookOptions();
        _bridgeConfigurators.Add((bridge, _) => bridge.RegisterOrUpdateDefault(reporter, ownsLifetime: false));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Opts into global NativeAOT crash hooks backed by a lazy <paramref name="reporterFactory"/> invoked once on host startup.
    /// </summary>
    public RaviaAppBuilder UseCrashReporter(
        Func<IBridgeHostContext, IRaviaCrashReporter> reporterFactory,
        CrashHookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reporterFactory);
        IRaviaCrashReporter? cached = null;
        IRaviaCrashReporter Resolve(IBridgeHostContext ctx) => cached ??= reporterFactory(ctx);
        _crashReporterFactory = Resolve;
        _crashHookOptions = options ?? new CrashHookOptions();
        _bridgeConfigurators.Add((bridge, ctx) => bridge.RegisterOrUpdateDefault(() => Resolve(ctx), ownsLifetime: false));
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Stores a typed host-specific extension object (used by <c>Ravia.Host</c> extensions such as
    /// <c>UseScene(IRaviaScene)</c> and <c>UseSmokeCheck(SmokeCheckOptions)</c> without creating a
    /// circular project reference back into <c>Ravia</c>).
    /// </summary>
    public RaviaAppBuilder SetHostExtension<TExtension>(TExtension value)
        where TExtension : class
    {
        ArgumentNullException.ThrowIfNull(value);
        _hostExtensions ??= new Dictionary<Type, object>();
        _hostExtensions[typeof(TExtension)] = value;
        _isConfigured = true;
        return this;
    }

    /// <summary>Snapshots the builder into an immutable <see cref="RaviaAppConfiguration"/> (pure and side-effect-free).</summary>
    public RaviaAppConfiguration BuildConfiguration()
    {
        BuildAppearanceConfiguration(
            out IStyleProvider[] styleProviders,
            out DesignSystemId initialDesignSystemId,
            out ColorScheme? initialColorScheme);

        RaviaPluginRegistrationEntry[] combinedEntries = BuildCombinedPluginEntries();
        IRaviaPlugin[] plugins = new IRaviaPlugin[combinedEntries.Length];
        for (int i = 0; i < combinedEntries.Length; i++)
        {
            plugins[i] = combinedEntries[i].Plugin;
        }

        return new RaviaAppConfiguration(
            title: _title,
            logicalWidth: _logicalWidth,
            logicalHeight: _logicalHeight,
            smokeCheckMode: _smokeCheckMode,
            maxImageCacheBytes: _maxImageCacheBytes,
            maxViewportBytes: _maxViewportBytes,
            maxVideoBytes: _maxVideoBytes,
            maxExternalTextureStagingBytes: _maxExternalTextureStagingBytes,
            initialPalette: _initialPalette,
            lightPalette: _lightPalette,
            darkPalette: _darkPalette,
            initialDarkTheme: _initialDarkTheme,
            themeFollowMode: _themeFollowMode,
            enableThemeToggleKey: _enableThemeToggleKey,
            focusRingMode: _focusRingMode,
            services: _services,
            serviceScopeFactory: _serviceScopeFactory,
            localization: _localization,
            imageFetcherFactory: _imageFetcherFactory,
            videoPlayerFactory: _videoPlayerFactory,
            nativeHostBackend: _nativeHostBackend,
            diagnosticsPort: _diagnosticsPort,
            diagnosticsAuthToken: _diagnosticsAuthToken,
            enableNativeHostUnderlay: _enableNativeHostUnderlay,
            rootFactory: _rootFactory,
            rootIsScoped: _rootIsScoped,
            bridgeConfigurators: _bridgeConfigurators.ToArray(),
            plugins: plugins,
            postPluginOverrides: _postPluginOverrides.ToArray(),
            hostExtensions: _hostExtensions is null ? null : new Dictionary<Type, object>(_hostExtensions),
            isConfigured: _isConfigured || combinedEntries.Length > 0,
            restorationOptions: _restorationOptions,
            backgroundTaskIds: _backgroundTaskIds is null ? Array.Empty<string>() : _backgroundTaskIds.ToArray(),
            crashReporterFactory: _crashReporterFactory,
            crashHookOptions: _crashHookOptions ?? new CrashHookOptions(),
            rendererMode: _rendererMode,
            styleProviders: styleProviders,
            initialDesignSystemId: initialDesignSystemId,
            initialColorScheme: initialColorScheme,
            pluginEntries: combinedEntries);
    }

    private RaviaPluginRegistrationEntry[] BuildCombinedPluginEntries()
    {
        List<RaviaPluginRegistrationEntry>? autoEntries = null;
        Dictionary<string, (string PluginId, string[] DependsOn)>? aliasesByType = _manualPluginAliasesByType is null
            ? null
            : new Dictionary<string, (string PluginId, string[] DependsOn)>(_manualPluginAliasesByType, StringComparer.Ordinal);
        Dictionary<string, string[]>? depsById = _manualPluginDepsById is null
            ? null
            : new Dictionary<string, string[]>(_manualPluginDepsById, StringComparer.OrdinalIgnoreCase);

        if (_useGeneratedPlugins &&
            RaviaGeneratedPluginRegistry.TryGetDefaultRegistrar(out Action<RaviaAppBuilder>? registrar))
        {
            var collector = new RaviaAppBuilder { _useGeneratedPlugins = false };
            registrar(collector);
            if (collector._pluginEntries.Count > 0)
            {
                autoEntries = collector._pluginEntries;
            }

            if (collector._manualPluginAliasesByType is { Count: > 0 })
            {
                aliasesByType ??= new Dictionary<string, (string PluginId, string[] DependsOn)>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, (string PluginId, string[] DependsOn)> kvp in collector._manualPluginAliasesByType)
                {
                    aliasesByType.TryAdd(kvp.Key, kvp.Value);
                }
            }

            if (collector._manualPluginDepsById is { Count: > 0 })
            {
                depsById ??= new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string[]> kvp in collector._manualPluginDepsById)
                {
                    depsById.TryAdd(kvp.Key, kvp.Value);
                }
            }
        }

        int totalCount = (autoEntries?.Count ?? 0) + _pluginEntries.Count;
        if (totalCount == 0)
        {
            return Array.Empty<RaviaPluginRegistrationEntry>();
        }

        var combined = new List<RaviaPluginRegistrationEntry>(totalCount);
        if (autoEntries is not null)
        {
            combined.AddRange(autoEntries);
        }

        for (int i = 0; i < _pluginEntries.Count; i++)
        {
            RaviaPluginRegistrationEntry entry = _pluginEntries[i];
            if (entry.IsAnonymousManual && aliasesByType is not null)
            {
                string typeName = entry.Plugin.GetType().FullName ?? entry.Plugin.GetType().Name;
                if (aliasesByType.TryGetValue(typeName, out (string PluginId, string[] DependsOn) alias))
                {
                    entry = entry with
                    {
                        PluginId = alias.PluginId,
                        DependsOnPluginIds = MergeDependencies(entry.DependsOnPluginIds, alias.DependsOn),
                    };
                }
            }
            else if (!entry.IsAnonymousManual &&
                     depsById is not null &&
                     depsById.TryGetValue(entry.PluginId, out string[]? aliasDeps))
            {
                entry = entry with
                {
                    DependsOnPluginIds = MergeDependencies(entry.DependsOnPluginIds, aliasDeps),
                };
            }

            combined.Add(entry);
        }

        return OrderCombinedPluginEntries(combined);
    }

    private static string[] MergeDependencies(string[] existing, string[] additional)
    {
        if (additional.Length == 0)
        {
            return existing;
        }

        if (existing.Length == 0)
        {
            return additional;
        }

        var merged = new List<string>(existing.Length + additional.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < existing.Length; i++)
        {
            if (seen.Add(existing[i]))
            {
                merged.Add(existing[i]);
            }
        }

        for (int i = 0; i < additional.Length; i++)
        {
            if (seen.Add(additional[i]))
            {
                merged.Add(additional[i]);
            }
        }

        return merged.ToArray();
    }

    private static RaviaPluginRegistrationEntry[] OrderCombinedPluginEntries(List<RaviaPluginRegistrationEntry> entries)
    {
        int count = entries.Count;
        if (count <= 1)
        {
            return entries.ToArray();
        }

        bool hasAnyDependency = false;
        for (int i = 0; i < count; i++)
        {
            if (entries[i].DependsOnPluginIds.Length > 0)
            {
                hasAnyDependency = true;
                break;
            }
        }

        if (!hasAnyDependency)
        {
            return entries.ToArray();
        }

        var indicesByPluginId = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            string id = entries[i].PluginId;
            if (!indicesByPluginId.TryGetValue(id, out List<int>? list))
            {
                list = new List<int>(1);
                indicesByPluginId[id] = list;
            }

            list.Add(i);
        }

        var inDegree = new int[count];
        var dependents = new List<int>[count];
        for (int i = 0; i < count; i++)
        {
            dependents[i] = new List<int>();
        }

        for (int i = 0; i < count; i++)
        {
            IReadOnlyList<string> deps = entries[i].DependsOnPluginIds;
            if (deps.Count == 0)
            {
                continue;
            }

            var seenDepIndices = new HashSet<int>();
            for (int d = 0; d < deps.Count; d++)
            {
                if (!indicesByPluginId.TryGetValue(deps[d], out List<int>? providerIndices))
                {
                    continue;
                }

                for (int p = 0; p < providerIndices.Count; p++)
                {
                    int depIndex = providerIndices[p];
                    if (depIndex != i && seenDepIndices.Add(depIndex))
                    {
                        dependents[depIndex].Add(i);
                        inDegree[i]++;
                    }
                }
            }
        }

        var ready = new SortedSet<int>();
        for (int i = 0; i < count; i++)
        {
            if (inDegree[i] == 0)
            {
                ready.Add(i);
            }
        }

        var ordered = new RaviaPluginRegistrationEntry[count];
        int outPos = 0;
        while (ready.Count > 0)
        {
            int next = ready.Min;
            _ = ready.Remove(next);
            ordered[outPos++] = entries[next];

            List<int> children = dependents[next];
            for (int c = 0; c < children.Count; c++)
            {
                int child = children[c];
                if (--inDegree[child] == 0)
                {
                    ready.Add(child);
                }
            }
        }

        if (outPos < count)
        {
            // Preserve any remaining cyclic entries in original order so startup checks still see them.
            for (int i = 0; i < count; i++)
            {
                if (inDegree[i] > 0)
                {
                    ordered[outPos++] = entries[i];
                }
            }
        }

        return ordered;
    }

    private sealed class RecordingBackgroundTaskRegistry(List<string> recordedIds) : IBackgroundTaskRegistry
    {
        public void RegisterHandler(string taskId, IBackgroundTaskHandler handler)
        {
            BackgroundTaskHandlerRegistry.Default.RegisterHandler(taskId, handler);
            if (!recordedIds.Contains(taskId))
            {
                recordedIds.Add(taskId);
            }
        }

        public void RegisterHandler(
            string taskId,
            Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler)
        {
            BackgroundTaskHandlerRegistry.Default.RegisterHandler(taskId, handler);
            if (!recordedIds.Contains(taskId))
            {
                recordedIds.Add(taskId);
            }
        }

        public bool UnregisterHandler(string taskId)
        {
            _ = recordedIds.Remove(taskId);
            return BackgroundTaskHandlerRegistry.Default.UnregisterHandler(taskId);
        }

        public bool TryGetHandler(string taskId, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out IBackgroundTaskHandler handler) =>
            BackgroundTaskHandlerRegistry.Default.TryGetHandler(taskId, out handler);

        public IReadOnlyList<string> GetRegisteredTaskIds() =>
            BackgroundTaskHandlerRegistry.Default.GetRegisteredTaskIds();
    }
}
