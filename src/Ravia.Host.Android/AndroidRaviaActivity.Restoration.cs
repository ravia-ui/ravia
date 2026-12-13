using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.Android;

public abstract partial class AndroidRaviaActivity
{
    private AndroidRestorationHostSource? _restorationSource;
    private RaviaCrashHookInstaller? _crashHookInstaller;

    /// <summary>
    /// Optional hook invoked during <see cref="OnCreate(Bundle?)"/> so apps using either
    /// <see cref="ConfigureApp(RaviaAppBuilder)"/> or <see cref="BridgeFactory"/> can register
    /// <see cref="IBackgroundTasks"/> handlers in <see cref="BackgroundTaskHandlerRegistry.Default"/>.
    /// For cold post-eviction wakeups with zero Activity, also register handlers in a <c>[ModuleInitializer]</c>
    /// or custom <c>Application.OnCreate</c>.
    /// </summary>
    protected virtual void ConfigureBackgroundTasks(IBackgroundTaskRegistry registry)
    {
        _ = registry;
    }

    [ExcludeFromCodeCoverage]
    private void InitializeRestorationAndBackgroundTasks(Bundle? savedInstanceState, RaviaAppConfiguration? appConfig)
    {
        ConfigureBackgroundTasks(BackgroundTaskHandlerRegistry.Default);
        RestorationOptions options = appConfig?.RestorationOptions ?? default;
        _restorationSource = new AndroidRestorationHostSource(savedInstanceState, options);
    }

    [ExcludeFromCodeCoverage]
    private void RegisterDefaultD3cBridgeServices(
        RaviaBridgeServices services,
        RaviaAppConfiguration? appConfig)
    {
        RestorationOptions options = appConfig?.RestorationOptions ?? default;
        if (_restorationSource is not null)
        {
            AndroidRestorationHostSource source = _restorationSource;
            services.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(source, options));
        }

        global::Android.Content.Context? appCtx = ApplicationContext ?? this;
        services.RegisterOrUpdateDefault<IBackgroundTasks>(() => new AndroidBackgroundTasks(appCtx));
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

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    protected override void OnSaveInstanceState(Bundle outState)
    {
        _restorationSource?.SaveToBundle(outState);
        base.OnSaveInstanceState(outState);
    }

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
