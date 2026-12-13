using Ravia.Bridge;

namespace Ravia.Navigation;

/// <summary>
/// One-line <see cref="RaviaAppBuilder"/> extension methods wiring OS deep links, iOS Universal Links,
/// and Android App Links (<see cref="IDeepLinkService"/>) into a <see cref="ShellNavigationController"/>
/// or <see cref="NavigationController"/> via <see cref="UniversalLinkCoordinator"/>.
/// </summary>
public static class UniversalLinkExtensions
{
    /// <summary>
    /// Registers a <see cref="UniversalLinkCoordinator"/> routing cold-launch and runtime
    /// <see cref="IDeepLinkService"/> URIs into <paramref name="shell"/>.
    /// Safe in any call order relative to <see cref="RaviaAppBuilder.ReplaceBridgeService{TService}(TService, bool)"/>
    /// on both queued hosts and synchronous headless hosts.
    /// </summary>
    public static RaviaAppBuilder UseUniversalLinks(
        this RaviaAppBuilder builder,
        ShellNavigationController shell,
        UniversalLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(shell);
        return builder.UsePlugin(new UniversalLinkPlugin(new UniversalLinkCoordinator(shell, options), ownsCoordinator: true));
    }

    /// <summary>
    /// Registers a <see cref="UniversalLinkCoordinator"/> routing cold-launch and runtime
    /// <see cref="IDeepLinkService"/> URIs into a single-stack <paramref name="navigator"/>.
    /// Safe in any call order relative to <see cref="RaviaAppBuilder.ReplaceBridgeService{TService}(TService, bool)"/>
    /// on both queued hosts and synchronous headless hosts.
    /// </summary>
    public static RaviaAppBuilder UseUniversalLinks(
        this RaviaAppBuilder builder,
        NavigationController navigator,
        UniversalLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(navigator);
        return builder.UsePlugin(new UniversalLinkPlugin(new UniversalLinkCoordinator(navigator, options), ownsCoordinator: true));
    }

    /// <summary>
    /// Registers an externally constructed <see cref="UniversalLinkCoordinator"/> with the application builder.
    /// </summary>
    /// <param name="builder">Application builder to configure.</param>
    /// <param name="coordinator">Pre-configured coordinator instance.</param>
    /// <param name="ownsCoordinator">When <c>true</c>, disposes <paramref name="coordinator"/> on host shutdown.</param>
    public static RaviaAppBuilder UseUniversalLinks(
        this RaviaAppBuilder builder,
        UniversalLinkCoordinator coordinator,
        bool ownsCoordinator = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(coordinator);
        return builder.UsePlugin(new UniversalLinkPlugin(coordinator, ownsCoordinator));
    }

    private sealed class UniversalLinkPlugin(
        UniversalLinkCoordinator coordinator,
        bool ownsCoordinator) : IRaviaPlugin, IDisposable
    {
        private bool _disposed;

        public void Register(RaviaPluginContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            context.Bridge.RegisterService(coordinator, ownsLifetime: false);

            // Guard against synchronous hosts (such as HeadlessBridgeHostContext) that execute
            // TryPostMainThreadAction inline during Phase 3 plugin registration before Phase 4
            // ReplaceBridgeService<IDeepLinkService> overrides run. When invoked inline while
            // inRegister == true, defer binding to NavHost.OnInitialized() / ShellNavHost.OnInitialized()
            // without touching context.Bridge.DeepLinks (preserving lazy HostDeepLinkService).
            bool inRegister = true;
            _ = context.HostContext.TryPostMainThreadAction(() =>
            {
                if (inRegister || _disposed)
                {
                    return;
                }

                _ = coordinator.EnsureBound(context.Bridge.DeepLinks);
            });
            inRegister = false;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (ownsCoordinator)
            {
                coordinator.Dispose();
            }
        }
    }
}
