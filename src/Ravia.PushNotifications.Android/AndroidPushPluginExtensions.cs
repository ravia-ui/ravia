using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.PushNotifications.Android;

/// <summary>Fluent registration helpers for <see cref="AndroidPushNotificationService"/> (FCM).</summary>
public static class AndroidPushPluginExtensions
{
    /// <summary>Registers <see cref="AndroidPushNotificationService"/> as the default <see cref="IPushNotificationService"/> (lazy: created on first use).</summary>
    public static RaviaAppBuilder UseAndroidPushNotifications(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidPushPlugin());
    }

    /// <summary>
    /// Registers <see cref="AndroidPushNotificationService"/> directly on a host-composed <see cref="RaviaBridgeServices"/>
    /// (Android <c>MainActivity.BridgeFactory</c>) as a lazy factory.
    /// </summary>
    public static RaviaBridgeServices RegisterAndroidPushNotifications(
        this RaviaBridgeServices bridge,
        IBridgeHostContext? hostContext = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        bridge.RegisterOrUpdateDefault<IPushNotificationService>(() =>
        {
            IAndroidHostHooks? hooks = null;
            if (hostContext is not null && hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? found))
            {
                hooks = found;
            }

            return new AndroidPushNotificationService(hooks, hostContext);
        }, ownsLifetime: true);
        return bridge;
    }

    private sealed class AndroidPushPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            _ = context.Bridge.RegisterAndroidPushNotifications(context.HostContext);
    }
}
