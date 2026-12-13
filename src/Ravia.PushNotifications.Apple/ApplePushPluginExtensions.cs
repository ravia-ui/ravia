using Ravia.Bridge;

namespace Ravia.PushNotifications.Apple;

/// <summary>Fluent registration helpers for <see cref="ApplePushNotificationService"/> (APNs).</summary>
public static class ApplePushPluginExtensions
{
    /// <summary>Registers <see cref="ApplePushNotificationService"/> as the default <see cref="IPushNotificationService"/> (lazy: created on first use).</summary>
    public static RaviaAppBuilder UseApplePushNotifications(
        this RaviaAppBuilder builder,
        Action<ApplePushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new ApplePushPlugin(configure));
    }

    /// <summary>
    /// Registers <see cref="ApplePushNotificationService"/> directly on a host-composed <see cref="RaviaBridgeServices"/>
    /// (<c>BridgeFactory</c> heads and desktop <c>RaviaApp.Run</c>) as a lazy factory.
    /// </summary>
    public static RaviaBridgeServices RegisterApplePushNotifications(
        this RaviaBridgeServices bridge,
        IBridgeHostContext? hostContext = null,
        Action<ApplePushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var options = new ApplePushOptions();
        configure?.Invoke(options);
        bridge.RegisterOrUpdateDefault<IPushNotificationService>(() => new ApplePushNotificationService(hostContext, options), ownsLifetime: true);
        return bridge;
    }

    private sealed class ApplePushPlugin(Action<ApplePushOptions>? configure) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            _ = context.Bridge.RegisterApplePushNotifications(context.HostContext, configure);
    }
}
