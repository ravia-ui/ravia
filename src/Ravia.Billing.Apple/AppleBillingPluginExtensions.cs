using Ravia.Bridge;

namespace Ravia.Billing.Apple;

/// <summary>Fluent registration helpers for <see cref="AppleBillingService"/> (StoreKit 2).</summary>
public static class AppleBillingPluginExtensions
{
    /// <summary>Registers <see cref="AppleBillingService"/> as the default <see cref="IBillingService"/> (lazy: created on first use).</summary>
    public static RaviaAppBuilder UseAppleBilling(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AppleBillingPlugin());
    }

    /// <summary>
    /// Registers <see cref="AppleBillingService"/> directly on a host-composed <see cref="RaviaBridgeServices"/>
    /// (<c>BridgeFactory</c> heads and desktop <c>RaviaApp.Run</c>) as a lazy factory.
    /// </summary>
    public static RaviaBridgeServices RegisterAppleBilling(
        this RaviaBridgeServices bridge,
        IBridgeHostContext? hostContext = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        bridge.RegisterOrUpdateDefault<IBillingService>(() => new AppleBillingService(hostContext), ownsLifetime: true);
        return bridge;
    }

    private sealed class AppleBillingPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            _ = context.Bridge.RegisterAppleBilling(context.HostContext);
    }
}
