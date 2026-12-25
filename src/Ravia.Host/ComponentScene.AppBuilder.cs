namespace Ravia.Host;

public sealed partial class ComponentScene<TRoot>
{
    /// <summary>
    /// Internal deferred-mount constructor used by <see cref="RaviaAppBuilder"/> hosts so
    /// <c>IBridgeHostContext</c>, <c>ExternalTextureHost</c>, <c>RaviaBridgeServices</c>,
    /// <c>IRaviaPlugin.Register(...)</c>, and post-plugin <c>ReplaceBridgeService&lt;T&gt;</c>
    /// overrides are wired <em>before</em> <paramref name="rootFactory"/> runs Constructor DI and
    /// <c>OnInitialized</c>.
    /// </summary>
    internal ComponentScene(
        Func<IServiceProvider, TRoot> rootFactory,
        bool scopedRoot,
        ThemePalette? initialPalette = null,
        bool enableThemeToggleKey = true,
        FocusRingMode focusRingMode = FocusRingMode.Always,
        IServiceProvider? services = null,
        Func<RaviaServiceScopeHandle>? serviceScopeFactory = null,
        ILocalization? localization = null,
        ThemePalette? lightPalette = null,
        ThemePalette? darkPalette = null,
        bool? initialDarkTheme = null,
        ThemeFollowMode themeFollowMode = ThemeFollowMode.Explicit)
    {
        ArgumentNullException.ThrowIfNull(rootFactory);
        _deferredRootFactory = rootFactory;
        _deferredRootScoped = scopedRoot;
        _host = new ComponentHost { FocusRingMode = focusRingMode };
        if (services is not null || serviceScopeFactory is not null)
        {
            _host.ConfigureServices(services, serviceScopeFactory);
        }

        if (localization is not null)
        {
            _host.Localization = localization;
        }

        _interaction = new InteractionController();
        _lightPalette = lightPalette ?? ThemePalettes.Light;
        _darkPalette = darkPalette ?? ThemePalettes.Dark;
        _themeFollowMode = themeFollowMode;
        _darkTheme = initialDarkTheme ?? (
            !initialPalette.HasValue ||
            initialPalette.Value.GetColor(ThemeColorId.AppBackground) != _lightPalette.GetColor(ThemeColorId.AppBackground));
        _initialPalette = initialPalette ?? (_darkTheme ? _darkPalette : _lightPalette);
        _enableThemeToggleKey = enableThemeToggleKey;
    }

    /// <summary>
    /// Materializes and mounts the deferred root component using <see cref="ComponentHost.ActiveServices"/>
    /// (which now includes all registered plugins and explicit bridge overrides).
    /// </summary>
    internal void MountDeferredRoot()
    {
        if (_root is not null)
        {
            return;
        }

        Func<IServiceProvider, TRoot> factory = _deferredRootFactory
            ?? throw new InvalidOperationException("No deferred root component factory is configured on this ComponentScene.");
        _deferredRootFactory = null;

        if (_deferredRootScoped)
        {
            TRoot? captured = null;
            _rootId = _host.MountScopedRoot(sp =>
            {
                captured = factory(sp)
                    ?? throw new InvalidOperationException("Root component factory returned null.");
                return captured;
            });
            _root = captured;
        }
        else
        {
            TRoot created = factory(_host.ActiveServices)
                ?? throw new InvalidOperationException("Root component factory returned null.");
            _root = created;
            _rootId = _host.MountRoot(created);
        }
    }
}

/// <summary>
/// Reflection-free <see cref="ComponentScene{TRoot}"/> factory helpers for <see cref="RaviaAppConfiguration"/>.
/// </summary>
public static class ComponentSceneFactory
{
    /// <summary>
    /// Creates a deferred-mount <see cref="ComponentScene{TRoot}"/> (type-erased to <see cref="RaviaComponent"/>
    /// for zero-reflection NativeAOT) from <paramref name="configuration"/>. Call
    /// <see cref="MountDeferredRootIfPending"/> after attaching bridge services and running plugins.
    /// </summary>
    public static ComponentScene<RaviaComponent> CreateDeferred(RaviaAppConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Func<IServiceProvider, RaviaComponent> rootFactory = configuration.RootFactory
            ?? throw new InvalidOperationException(
                "RaviaAppBuilder requires UseRoot<TRoot>(...) or UseScene(...) before running the host.");

        ResolveSceneThemeDefaults(configuration, out bool? effectiveDarkTheme, out ThemeFollowMode effectiveFollowMode);

        return new ComponentScene<RaviaComponent>(
            rootFactory,
            configuration.RootIsScoped,
            initialPalette: configuration.InitialPalette,
            enableThemeToggleKey: configuration.EnableThemeToggleKey,
            focusRingMode: configuration.FocusRingMode ?? FocusRingMode.Always,
            services: configuration.Services,
            serviceScopeFactory: configuration.ServiceScopeFactory,
            localization: configuration.Localization,
            lightPalette: configuration.LightPalette,
            darkPalette: configuration.DarkPalette,
            initialDarkTheme: effectiveDarkTheme,
            themeFollowMode: effectiveFollowMode);
    }

    private static void ResolveSceneThemeDefaults(
        RaviaAppConfiguration? configuration,
        out bool? effectiveDarkTheme,
        out ThemeFollowMode effectiveFollowMode)
    {
        if (configuration is null)
        {
            effectiveDarkTheme = null;
            effectiveFollowMode = ThemeFollowMode.Explicit;
            return;
        }

        effectiveDarkTheme = configuration.InitialDarkTheme;
        effectiveFollowMode = configuration.ThemeFollowMode;

        if (configuration.InitialColorScheme is ColorScheme scheme)
        {
            switch (scheme)
            {
                case ColorScheme.Light:
                    effectiveDarkTheme = false;
                    effectiveFollowMode = ThemeFollowMode.Explicit;
                    break;
                case ColorScheme.Dark:
                    effectiveDarkTheme = true;
                    effectiveFollowMode = ThemeFollowMode.Explicit;
                    break;
                case ColorScheme.System:
                    effectiveFollowMode = ThemeFollowMode.System;
                    break;
            }
        }
    }

    /// <summary>Mounts the deferred root component if <paramref name="scene"/> was created via <see cref="CreateDeferred"/>.</summary>
    public static void MountDeferredRootIfPending(IRaviaScene scene)
    {
        if (scene is ComponentScene<RaviaComponent> deferred)
        {
            deferred.MountDeferredRoot();
        }
    }

    /// <summary>
    /// Creates a deferred-mount <see cref="ComponentScene{TRoot}"/> wrapping a secondary window's
    /// <paramref name="component"/> while propagating <paramref name="configuration"/> (<c>Services</c>,
    /// <c>ServiceScopeFactory</c>, <c>Localization</c>, palettes, theme follow mode, and focus ring mode).
    /// </summary>
    internal static ComponentScene<RaviaComponent> CreateForSecondaryComponent(
        RaviaComponent component,
        RaviaAppConfiguration? configuration,
        FocusRingMode? fallbackFocusRingMode = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        ResolveSceneThemeDefaults(configuration, out bool? effectiveDarkTheme, out ThemeFollowMode effectiveFollowMode);
        return new ComponentScene<RaviaComponent>(
            _ => component,
            scopedRoot: configuration?.RootIsScoped ?? false,
            initialPalette: configuration?.InitialPalette,
            enableThemeToggleKey: configuration?.EnableThemeToggleKey ?? true,
            focusRingMode: configuration?.FocusRingMode ?? fallbackFocusRingMode ?? FocusRingMode.Always,
            services: configuration?.Services,
            serviceScopeFactory: configuration?.ServiceScopeFactory,
            localization: configuration?.Localization,
            lightPalette: configuration?.LightPalette,
            darkPalette: configuration?.DarkPalette,
            initialDarkTheme: effectiveDarkTheme,
            themeFollowMode: effectiveFollowMode);
    }
}
