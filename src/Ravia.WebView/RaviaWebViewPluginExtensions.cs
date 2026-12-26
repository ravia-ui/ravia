using Ravia.Bridge;

namespace Ravia.WebView;

/// <summary>
/// Fluent, NativeAOT-trim-safe registration of <see cref="IWebViewService"/>. Platform heads layer
/// <c>UseAppleWebView()</c> / <c>UseAndroidWebView()</c> on top. Unused when uncalled (trims to 0 B).
/// </summary>
public static class RaviaWebViewPluginExtensions
{
    /// <summary>Registers <c>Ravia.WebView</c> with an optional default service (defaults to <see cref="UnsupportedWebViewService"/>).</summary>
    public static RaviaAppBuilder UseWebView(this RaviaAppBuilder builder, IWebViewService? defaultService = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaWebViewPlugin(defaultService ?? UnsupportedWebViewService.Instance, isDefaultFallback: defaultService is null));
    }

    /// <summary>Resolves the registered <see cref="IWebViewService"/>, or <see cref="UnsupportedWebViewService.Instance"/>.</summary>
    public static IWebViewService GetWebView(this IRaviaBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return bridge.TryGetService<IWebViewService>(out IWebViewService? service) ? service : UnsupportedWebViewService.Instance;
    }

    private sealed class RaviaWebViewPlugin(IWebViewService service, bool isDefaultFallback) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            if (isDefaultFallback)
            {
                context.Bridge.RegisterDefaultIfMissing<IWebViewService>(service, ownsLifetime: false);
            }
            else
            {
                context.Bridge.RegisterOrUpdateDefault<IWebViewService>(service, ownsLifetime: false);
            }
        }
    }
}
