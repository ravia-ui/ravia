using Ravia.Bridge;

namespace Ravia.Video.Apple;

/// <summary>
/// Apple (<c>macOS</c> &amp; <c>iOS</c> arm64) hardware <see cref="IVideoPlayerFactory"/> entrypoint
/// wiring <see cref="AppleAvFoundationVideoPlayer"/> into <c>Ravia.Video</c> with zero reflection
/// and zero <c>[ModuleInitializer]</c> side effects (trims to <c>0 B</c> when unreferenced).
/// </summary>
public static class AppleRaviaVideo
{
    /// <summary>
    /// True on arm64 macOS and iOS hosts capable of hardware <c>AVFoundation</c> video decoding.
    /// </summary>
    public static bool IsSupportedHost => AppleAvFoundationRuntime.IsSupportedHost;

    /// <summary>
    /// Creates the default Apple <see cref="IVideoPlayerFactory"/>:
    /// <list type="bullet">
    /// <item><c>synthetic://*</c> and blank sources resolve to <see cref="SyntheticYuvVideoPlayer"/>.</item>
    /// <item>Local/HTTP/HLS sources on supported Apple arm64 hosts resolve to <see cref="AppleAvFoundationVideoPlayer"/>.</item>
    /// <item>Non-Apple hosts fall back cleanly to <see cref="SyntheticYuvVideoPlayer"/>.</item>
    /// </list>
    /// </summary>
    public static IVideoPlayerFactory CreateDefaultFactory() => AppleDefaultVideoPlayerFactory.Instance;

    /// <summary>
    /// Registers Apple's <see cref="AppleAvFoundationVideoPlayer"/> adapter as the process-default
    /// platform factory on <see cref="RaviaVideo"/>, returning any previously registered factory.
    /// </summary>
    /// <returns>The previously registered <see cref="VideoPlatformPlayerFactory"/>, or <c>null</c>.</returns>
    public static VideoPlatformPlayerFactory? RegisterAsDefaultPlatformFactory() =>
        RaviaVideo.RegisterDefaultPlatformFactory(TryCreateApplePlayer);

    private static IVideoPlayer? TryCreateApplePlayer(string source, bool drmProtected) =>
        AppleAvFoundationRuntime.IsSupportedHost
            ? new AppleAvFoundationVideoPlayer(source, drmProtected)
            : null;

    private sealed class AppleDefaultVideoPlayerFactory : IVideoPlayerFactory
    {
        internal static readonly AppleDefaultVideoPlayerFactory Instance = new();

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            if (string.IsNullOrWhiteSpace(source) ||
                source.StartsWith("synthetic://", StringComparison.OrdinalIgnoreCase))
            {
                return new SyntheticYuvVideoPlayer(source, drmProtected);
            }

            if (AppleAvFoundationRuntime.IsSupportedHost)
            {
                return new AppleAvFoundationVideoPlayer(source, drmProtected);
            }

            return new SyntheticYuvVideoPlayer(source, drmProtected);
        }
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Video.Apple</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
public sealed class AppleVideoPlugin : IRaviaPlugin
{
    /// <summary>Initializes a new <see cref="AppleVideoPlugin"/> instance.</summary>
    public AppleVideoPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = AppleRaviaVideo.RegisterAsDefaultPlatformFactory();
        context.SetVideoPlayerFactory(AppleRaviaVideo.CreateDefaultFactory);
        context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(
            AppleRaviaVideo.CreateDefaultFactory,
            ownsLifetime: false);
    }
}

/// <summary>
/// Fluent, NativeAOT-trim-safe registration helpers for <c>Ravia.Video.Apple</c>.
/// </summary>
public static class AppleVideoPluginExtensions
{
    /// <summary>
    /// Registers <see cref="AppleVideoPlugin"/> on <paramref name="builder"/>. Unused when uncalled
    /// (trims to <c>0 B</c> under <c>PublishAot=true</c>).
    /// </summary>
    public static RaviaAppBuilder UseAppleVideo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AppleVideoPlugin());
    }

    /// <summary>
    /// Registers Apple's <see cref="IVideoPlayerFactory"/> directly on a host-composed
    /// <paramref name="bridge"/> and on <see cref="RaviaVideo.RegisterDefaultPlatformFactory"/>.
    /// </summary>
    public static RaviaBridgeServices RegisterAppleVideo(this RaviaBridgeServices bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        _ = AppleRaviaVideo.RegisterAsDefaultPlatformFactory();
        bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(
            AppleRaviaVideo.CreateDefaultFactory,
            ownsLifetime: false);
        return bridge;
    }
}
