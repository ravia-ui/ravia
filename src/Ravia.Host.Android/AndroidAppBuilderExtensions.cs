using Android.Content;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Fluent <see cref="RaviaAppBuilder"/> extensions wiring native Android host bridge capabilities
/// and hardware Android video playback.
/// </summary>
public static class AndroidAppBuilderExtensions
{
    /// <summary>
    /// Layers native Android SAF <see cref="IFileDialog"/> (folder + save-as + multi-file),
    /// <see cref="IPrintService"/>, <see cref="INotifications"/>, and <see cref="IDeepLinkService"/> defaults onto <paramref name="builder"/>.
    /// </summary>
    public static RaviaAppBuilder UseAndroidHostBridge(this RaviaAppBuilder builder) =>
        AndroidHostBridge.UseAndroidHostBridge(builder);

    /// <summary>Registers native Android <see cref="IRestorationState"/> onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseAndroidRestoration(this RaviaAppBuilder builder, RestorationOptions options = default) =>
        AndroidHostBridge.UseAndroidRestoration(builder, options);

    /// <summary>Registers native Android <see cref="IBackgroundTasks"/> (<c>JobScheduler</c>) onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseAndroidBackgroundTasks(this RaviaAppBuilder builder) =>
        AndroidHostBridge.UseAndroidBackgroundTasks(builder);

    /// <summary>Registers native Android <see cref="IRestorationState"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterAndroidRestoration(
        this RaviaBridgeServices services,
        IBridgeHostContext hostContext,
        RestorationOptions? options = null) =>
        AndroidHostBridge.RegisterAndroidRestoration(services, hostContext, options);

    /// <summary>Registers native Android <see cref="IBackgroundTasks"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterAndroidBackgroundTasks(
        this RaviaBridgeServices services,
        Context context) =>
        AndroidHostBridge.RegisterAndroidBackgroundTasks(services, context);

    /// <summary>
    /// Layers Android hardware <see cref="IVideoPlayerFactory"/> (<see cref="AndroidRaviaVideo.CreateDefaultFactory"/>)
    /// onto <paramref name="builder"/> via the same <see cref="RaviaPluginContext.SetVideoPlayerFactory"/> channel
    /// used by <c>Ravia.Video.UseVideo()</c>.
    /// </summary>
    public static RaviaAppBuilder UseAndroidVideo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidVideoPlugin());
    }
}
