using Ravia.Bridge;

namespace Ravia.Billing;

/// <summary>
/// Fluent, NativeAOT-trim-safe registration of <see cref="IBillingService"/>. Platform heads layer
/// <c>UseAppleBilling()</c> / <c>UseAndroidBilling()</c> on top. Core Ravia never references this package, so it
/// trims to 0 B when unused.
/// </summary>
public static class RaviaBillingPluginExtensions
{
    /// <summary>Registers <c>Ravia.Billing</c> with an optional service implementation (defaults to <see cref="UnsupportedBillingService"/>).</summary>
    public static RaviaAppBuilder UseBilling(this RaviaAppBuilder builder, IBillingService? service = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaBillingPlugin(service ?? UnsupportedBillingService.Instance));
    }

    /// <summary>Resolves the registered <see cref="IBillingService"/>, or <see cref="UnsupportedBillingService.Instance"/>.</summary>
    public static IBillingService GetBilling(this IRaviaBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return bridge.TryGetService<IBillingService>(out IBillingService? service) ? service : UnsupportedBillingService.Instance;
    }

    private sealed class RaviaBillingPlugin(IBillingService service) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IBillingService>(service, ownsLifetime: false);
    }
}
