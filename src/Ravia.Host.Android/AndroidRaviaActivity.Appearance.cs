using Android.OS;
using Ravia.Bridge;

namespace Ravia.Host.Android;

public abstract partial class AndroidRaviaActivity
{
    private AppearanceHostWiring? _appearanceWiring;
    private AndroidAccessibilitySettingsObserver? _accessibilitySettingsObserver;
    private Handler? _appearanceMainHandler;

    /// <summary>Active per-window <see cref="IAppearanceService"/> when configured, or <c>null</c>.</summary>
    public IAppearanceService? Appearance => _appearanceWiring?.Handle;

    private HostAppearanceCoordinator? CreateAppearanceCoordinatorBeforePlugins(
        RaviaAppConfiguration? appConfig,
        IRaviaBridge bridge,
        SystemColorScheme initialOsScheme)
    {
        if (appConfig is not { HasAppearanceConfiguration: true })
        {
            return null;
        }

        if (_appearanceMainHandler is null && Looper.MainLooper is { } mainLooper)
        {
            _appearanceMainHandler = new Handler(mainLooper);
        }

        return AppearanceHostWiring.CreateCoordinatorAndRegisterBridge(
            appConfig,
            bridge,
            initialOsScheme,
            TryPostAppearanceAction,
            static () => Looper.MyLooper() == Looper.MainLooper,
            registerOnBridge: true);
    }

    private void AttachSceneAppearance(
        HostAppearanceCoordinator? coordinator,
        RaviaAppConfiguration? appConfig,
        IRaviaBridge bridge,
        IRaviaScene scene)
    {
        if (coordinator is not null && appConfig is not null)
        {
            _appearanceWiring = AppearanceHostWiring.AttachSceneToCoordinator(
                coordinator,
                appConfig,
                bridge,
                scene,
                preserveSceneInitialPalette: AppearanceHostWiring.ShouldPreservePrimaryScenePalette(appConfig));
        }
        else
        {
            scene.AttachBridge(bridge);
        }
    }

    private void BindAppearanceController(FrameLoopController controller) =>
        _appearanceWiring?.BindController(controller);

    private void DisposeAppearanceWiring()
    {
        _appearanceWiring?.Dispose();
        _appearanceWiring = null;
    }

    private void RegisterAccessibilitySettingsObserver()
    {
        if (IsDestroyed)
        {
            return;
        }

        _accessibilitySettingsObserver ??= new AndroidAccessibilitySettingsObserver(OnAccessibilitySettingsChanged);
        _accessibilitySettingsObserver.Register(ContentResolver);
    }

    private void UnregisterAccessibilitySettingsObserver() =>
        _accessibilitySettingsObserver?.Unregister(ContentResolver);

    private void DetachAccessibilitySettingsObserver()
    {
        _accessibilitySettingsObserver?.UnregisterAndDetach(ContentResolver);
        _accessibilitySettingsObserver = null;
    }

    private void OnAccessibilitySettingsChanged()
    {
        if (IsDestroyed || _controller is null)
        {
            return;
        }

        SyncAndroidAccessibilityPreferences();
    }

    private bool TryPostAppearanceAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Guard strictly on destruction/shutdown (never _controller is null) so plugin ApplyToHost()
        // and root OnInitialized() appearance mutations before controller creation never drop their flush.
        if (IsDestroyed || _shutdownCts is { IsCancellationRequested: true })
        {
            return false;
        }

        // Post asynchronously onto Looper.MainLooper (rather than Activity.RunOnUiThread, which runs inline
        // when already on the UI thread) so back-to-back appearance mutations coalesce and startup/mid-step
        // flushes defer cleanly until after OnCreate / FrameLoopController.StepCore completes.
        // Never dispose _appearanceMainHandler while messages may remain queued on the Java Looper.
        Handler? handler = Volatile.Read(ref _appearanceMainHandler);
        if (handler is null)
        {
            Looper? mainLooper = Looper.MainLooper;
            if (mainLooper is null)
            {
                return false;
            }

            var created = new Handler(mainLooper);
            handler = Interlocked.CompareExchange(ref _appearanceMainHandler, created, null) ?? created;
        }

        return handler.Post(() =>
        {
            if (IsDestroyed || _shutdownCts is { IsCancellationRequested: true })
            {
                return;
            }

            if (_uiSyncContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiSyncContext))
            {
                SynchronizationContext.SetSynchronizationContext(_uiSyncContext);
            }

            try
            {
                action();
            }
            finally
            {
                if (_controller is { IsDirty: true } or { HasActiveAnimations: true })
                {
                    _choreographer?.RequestFrame();
                }
            }
        });
    }
}
