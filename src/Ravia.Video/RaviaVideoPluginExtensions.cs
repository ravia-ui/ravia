namespace Ravia.Video;

/// <summary>
/// Public <see cref="IRaviaPlugin"/> entrypoint registering <c>Ravia.Video</c>'s portable
/// <see cref="IVideoPlayerFactory"/> on a <see cref="RaviaAppBuilder"/> or generated plugin pipeline.
/// </summary>
public sealed class RaviaVideoPlugin : IRaviaPlugin
{
    private readonly bool _syntheticOnly;

    /// <summary>
    /// Creates a <see cref="RaviaVideoPlugin"/> using <see cref="RaviaVideo.CreateDefaultFactory"/>.
    /// </summary>
    public RaviaVideoPlugin()
        : this(syntheticOnly: false)
    {
    }

    /// <summary>
    /// Creates a <see cref="RaviaVideoPlugin"/> selecting either the synthetic-only or default factory.
    /// </summary>
    /// <param name="syntheticOnly">When <c>true</c>, forces <see cref="RaviaVideo.CreateSyntheticFactory"/>.</param>
    public RaviaVideoPlugin(bool syntheticOnly)
    {
        _syntheticOnly = syntheticOnly;
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Func<IVideoPlayerFactory> factory = _syntheticOnly
            ? RaviaVideo.CreateSyntheticFactory
            : RaviaVideo.CreateDefaultFactory;
        if (_syntheticOnly)
        {
            context.SetVideoPlayerFactory(factory);
            context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(factory, ownsLifetime: false);
        }
        else
        {
            if (context.VideoPlayerFactory is null)
            {
                context.SetVideoPlayerFactory(factory);
            }

            context.Bridge.RegisterDefaultIfMissing<IVideoPlayerFactory>(context.VideoPlayerFactory ?? factory, ownsLifetime: false);
        }
    }
}

/// <summary>
/// Fluent, NativeAOT-trim-safe <see cref="RaviaAppBuilder"/> extensions wiring <c>Ravia.Video</c>
/// zero-copy hardware &amp; synthetic media players without coupling <c>Ravia.Video</c> to <c>Ravia.Host</c>.
/// </summary>
public static class RaviaVideoPluginExtensions
{
    /// <summary>
    /// Registers <c>Ravia.Video</c> playback on <paramref name="builder"/>. Unused when uncalled
    /// (trims to <c>0 B</c> under <c>PublishAot=true</c>).
    /// </summary>
    public static RaviaAppBuilder UseVideo(this RaviaAppBuilder builder, bool syntheticOnly = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaVideoPlugin(syntheticOnly));
    }
}
