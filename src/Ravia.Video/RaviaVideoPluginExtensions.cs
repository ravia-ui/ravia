namespace Ravia.Video;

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

    private sealed class RaviaVideoPlugin(bool syntheticOnly) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            Func<IVideoPlayerFactory> factory = syntheticOnly
                ? RaviaVideo.CreateSyntheticFactory
                : RaviaVideo.CreateDefaultFactory;
            context.SetVideoPlayerFactory(factory);
            context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(factory, ownsLifetime: false);
        }
    }
}
