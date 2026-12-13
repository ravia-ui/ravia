using Ravia.Bridge;

namespace Ravia.PushNotifications;

/// <summary>
/// Fluent, NativeAOT-trim-safe registration of <see cref="IPushNotificationService"/>. Platform heads layer
/// <c>UseApplePushNotifications()</c> / <c>UseAndroidPushNotifications()</c> on top. Core Ravia never references
/// this package, so it trims to 0 B when unused.
/// </summary>
public static class RaviaPushNotificationsPluginExtensions
{
    /// <summary>Registers <c>Ravia.PushNotifications</c> with an optional service implementation (defaults to <see cref="UnsupportedPushNotificationService"/>).</summary>
    public static RaviaAppBuilder UsePushNotifications(
        this RaviaAppBuilder builder,
        IPushNotificationService? service = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaPushNotificationsPlugin(service ?? UnsupportedPushNotificationService.Instance));
    }

    /// <summary>Resolves the registered <see cref="IPushNotificationService"/>, or <see cref="UnsupportedPushNotificationService.Instance"/>.</summary>
    public static IPushNotificationService GetPushNotifications(this IRaviaBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return bridge.TryGetService<IPushNotificationService>(out IPushNotificationService? service)
            ? service
            : UnsupportedPushNotificationService.Instance;
    }

    private sealed class RaviaPushNotificationsPlugin(IPushNotificationService service) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IPushNotificationService>(service, ownsLifetime: false);
    }
}
