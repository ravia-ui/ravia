using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Billing.Android;

/// <summary>Fluent registration helpers for <see cref="AndroidBillingService"/> (Google Play Billing v7).</summary>
public static class AndroidBillingPluginExtensions
{
    /// <summary>Registers <see cref="AndroidBillingService"/> as the default <see cref="IBillingService"/> (lazy: created on first use).</summary>
    public static RaviaAppBuilder UseAndroidBilling(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidBillingPlugin());
    }

    /// <summary>
    /// Registers <see cref="AndroidBillingService"/> directly on a host-composed <see cref="RaviaBridgeServices"/>
    /// (Android <c>MainActivity.BridgeFactory</c>) as a lazy factory.
    /// </summary>
    public static RaviaBridgeServices RegisterAndroidBilling(
        this RaviaBridgeServices bridge,
        IBridgeHostContext? hostContext = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        bridge.RegisterOrUpdateDefault<IBillingService>(() =>
        {
            IAndroidHostHooks? hooks = null;
            if (hostContext is not null && hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? found))
            {
                hooks = found;
            }
            return new AndroidBillingService(hooks, hostContext);
        }, ownsLifetime: true);
        return bridge;
    }

    private sealed class AndroidBillingPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            _ = context.Bridge.RegisterAndroidBilling(context.HostContext);
    }
}
