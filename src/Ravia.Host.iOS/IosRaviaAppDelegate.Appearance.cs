using Ravia.Bridge;

namespace Ravia.Host.iOS;

public abstract partial class IosRaviaAppDelegate
{
    private AppearanceHostWiring? _appearanceWiring;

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

        return AppearanceHostWiring.CreateCoordinatorAndRegisterBridge(
            appConfig,
            bridge,
            initialOsScheme,
            TryPostAppearanceAction,
            static () => NSThread.IsMain,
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

    private bool TryPostAppearanceAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Guard strictly on shutdown (never _controller is null) so plugin ApplyToHost() and
        // root OnInitialized() appearance mutations before controller creation never drop their flush.
        if (_shutdownCts is { IsCancellationRequested: true })
        {
            return false;
        }

        BeginInvokeOnMainThread(() =>
        {
            if (_shutdownCts is { IsCancellationRequested: true })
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
                    _displayLink?.RequestFrame();
                }
            }
        });
        return true;
    }
}
