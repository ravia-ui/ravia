using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

public abstract partial class IosRaviaAppDelegate
{
    private RaviaAppConfiguration? _cachedAppConfig;
    private bool _appConfigBuilt;
    private IosRestorationHostSource? _restorationSource;
    private RaviaCrashHookInstaller? _crashHookInstaller;

    /// <summary>
    /// Optional hook invoked inside <see cref="FinishedLaunching"/> strictly before returning to UIKit
    /// so <see cref="IBackgroundTasks"/> handlers are registered with <c>BGTaskScheduler</c> on both
    /// <see cref="ConfigureApp(RaviaAppBuilder)"/> and <see cref="BridgeFactory"/> apps.
    /// </summary>
    protected virtual void ConfigureBackgroundTasks(IBackgroundTaskRegistry registry)
    {
        _ = registry;
    }

    private RaviaAppConfiguration? GetOrBuildAppConfiguration()
    {
        if (!_appConfigBuilt)
        {
            _cachedAppConfig = TryBuildAppConfiguration();
            _appConfigBuilt = true;
        }

        return _cachedAppConfig;
    }

    [ExcludeFromCodeCoverage]
    private void InitializeBackgroundTasksBeforeLaunchCompletes()
    {
        RaviaAppConfiguration? appConfig = GetOrBuildAppConfiguration();
        ConfigureBackgroundTasks(BackgroundTaskHandlerRegistry.Default);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<string> registered = BackgroundTaskHandlerRegistry.Default.GetRegisteredTaskIds();
        for (int i = 0; i < registered.Count; i++)
        {
            _ = ids.Add(registered[i]);
        }

        if (appConfig is not null)
        {
            for (int i = 0; i < appConfig.BackgroundTaskIds.Count; i++)
            {
                _ = ids.Add(appConfig.BackgroundTaskIds[i]);
            }
        }

        if (ids.Count > 0)
        {
            IosBackgroundTasks.RegisterLaunchHandlers(ids);
        }
    }

    [ExcludeFromCodeCoverage]
    private void InitializeRestorationSourceForScene(
        string? scenePersistentIdentifier,
        NSUserActivity? stateRestorationActivity,
        RaviaAppConfiguration? appConfig)
    {
        _restorationSource?.Dispose();
        RestorationOptions options = appConfig?.RestorationOptions ?? default;
        _restorationSource = new IosRestorationHostSource(scenePersistentIdentifier, stateRestorationActivity, options);
    }

    [ExcludeFromCodeCoverage]
    private void RegisterDefaultD3cBridgeServices(
        RaviaBridgeServices services,
        RaviaAppConfiguration? appConfig)
    {
        RestorationOptions options = appConfig?.RestorationOptions ?? default;
        if (_restorationSource is not null)
        {
            IosRestorationHostSource source = _restorationSource;
            services.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(source, options));
        }

        services.RegisterOrUpdateDefault<IBackgroundTasks>(static () => IosBackgroundTasks.Instance, ownsLifetime: false);
    }

    [ExcludeFromCodeCoverage]
    private void AttachLifecycleCrashHooksAndActiveServices(RaviaAppConfiguration? appConfig)
    {
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = RaviaCrashHookInstaller.TryCreateAndAttach(
            appConfig,
            _bridge,
            _controller,
            _uiSyncContext);
        BackgroundTaskHandlerRegistry.SetActiveHostServices(_bridge, appConfig?.Services ?? (_bridge as IServiceProvider));
    }

    [ExcludeFromCodeCoverage]
    internal NSUserActivity? HandleGetStateRestorationActivity(UIScene scene)
    {
        _ = scene;
        return _restorationSource?.BuildStateRestorationActivity();
    }

    [ExcludeFromCodeCoverage]
    private void NotifyRestorationBackground() => _restorationSource?.SaveSnapshotCoalesced();

    [ExcludeFromCodeCoverage]
    private void NotifyRestorationForeground() => _restorationSource?.NotifyEnteredForeground();

    [ExcludeFromCodeCoverage]
    private void DisposeLifecycleD3c()
    {
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = null;
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
        _restorationSource?.Dispose();
        _restorationSource = null;
    }
}
