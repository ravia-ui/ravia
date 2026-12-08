namespace Ravia.Host.iOS;

public abstract partial class IosRaviaAppDelegate
{
    private readonly List<IDisposable> _pluginDisposables = new();
    private ExternalTextureHost? _externalTextures;

    /// <summary>
    /// Optional <see cref="RaviaAppBuilder"/> configuration hook replacing boilerplate property overrides.
    /// When overridden and <c>UseRoot&lt;TRoot&gt;()</c> or <c>UseScene(...)</c> is configured,
    /// <see cref="CreateScene"/> does not need to be overridden.
    /// </summary>
    protected virtual void ConfigureApp(RaviaAppBuilder builder)
    {
        _ = builder;
    }

    private RaviaAppConfiguration? TryBuildAppConfiguration()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        ConfigureApp(builder);
        RaviaAppConfiguration config = builder.BuildConfiguration();
        return config.IsConfigured ? config : null;
    }

    private void DisposePluginsAndExternalTextures()
    {
        RaviaApp.DisposePluginsReverse(_pluginDisposables);
        (_bridge as IDisposable)?.Dispose();
        _bridge = null;
        _externalTextures?.Dispose();
        _externalTextures = null;
    }
}
