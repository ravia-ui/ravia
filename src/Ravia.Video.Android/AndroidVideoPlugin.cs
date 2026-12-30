namespace Ravia.Host.Android;

/// <summary>
/// Public parameterless <see cref="IRaviaPlugin"/> entrypoint registering Android hardware
/// <see cref="IVideoPlayerFactory"/> (<see cref="AndroidRaviaVideo.CreateDefaultFactory"/>) when
/// <see cref="IAndroidHostHooks"/> is available on the host context.
/// </summary>
public sealed class AndroidVideoPlugin : IRaviaPlugin
{
    /// <summary>Creates an <see cref="AndroidVideoPlugin"/>.</summary>
    public AndroidVideoPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks))
        {
            Func<IVideoPlayerFactory> factory = () => AndroidRaviaVideo.CreateDefaultFactory(hooks.CurrentActivity);
            context.SetVideoPlayerFactory(factory);
            context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(factory, ownsLifetime: false);
        }
    }
}
