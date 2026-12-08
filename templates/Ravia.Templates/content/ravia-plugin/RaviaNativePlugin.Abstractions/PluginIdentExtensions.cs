using Ravia;

namespace RaviaNativePlugin;

/// <summary>
/// Trim-safe <see cref="RaviaAppBuilder"/> extensions registering <see cref="IPluginIdentService"/>.
/// Unused when uncalled (trims to 0 B under NativeAOT).
/// </summary>
public static class PluginIdentExtensions
{
    /// <summary>Registers the default fallback <see cref="IPluginIdentService"/> on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UsePluginIdent(
        this RaviaAppBuilder builder,
        IPluginIdentService? service = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new DefaultPlugin(service ?? UnsupportedPluginIdentService.Instance));
    }

    private sealed class DefaultPlugin(IPluginIdentService service) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(service, ownsLifetime: false);
    }
}
