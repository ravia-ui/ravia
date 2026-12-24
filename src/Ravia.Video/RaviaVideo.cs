namespace Ravia.Video;

/// <summary>
/// Platform-specific hardware <see cref="IVideoPlayer"/> factory delegate invoked by
/// <see cref="RaviaVideo.CreateDefaultFactory"/> for non-<c>synthetic://</c> sources.
/// Return <c>null</c> to decline the source and fall back to <see cref="SyntheticYuvVideoPlayer"/>.
/// </summary>
/// <param name="source">Normalized media source URL or local path.</param>
/// <param name="drmProtected">True when the media requires a hardware DRM underlay.</param>
public delegate IVideoPlayer? VideoPlatformPlayerFactory(string source, bool drmProtected);

/// <summary>
/// Public entrypoint for wiring <c>Ravia.Video</c> zero-copy hardware &amp; synthetic media decoders
/// into desktop and mobile hosts (zero reflection, NativeAOT-safe).
/// </summary>
public static class RaviaVideo
{
    private static VideoPlatformPlayerFactory? s_defaultPlatformFactory;

    /// <summary>
    /// True when a platform hardware adapter (for example <c>Ravia.Video.Apple</c>) has registered a
    /// default platform <see cref="VideoPlatformPlayerFactory"/>.
    /// </summary>
    public static bool HasRegisteredPlatformFactory => Volatile.Read(ref s_defaultPlatformFactory) is not null;

    /// <summary>
    /// Registers or clears the process-default platform <see cref="VideoPlatformPlayerFactory"/>
    /// consulted by <see cref="CreateDefaultFactory"/> for non-<c>synthetic://</c> sources,
    /// returning the previously registered factory so callers and tests can restore it deterministically.
    /// </summary>
    /// <param name="factory">Platform factory delegate, or <c>null</c> to clear the registration.</param>
    /// <returns>The previously registered <see cref="VideoPlatformPlayerFactory"/>, or <c>null</c>.</returns>
    public static VideoPlatformPlayerFactory? RegisterDefaultPlatformFactory(VideoPlatformPlayerFactory? factory) =>
        Interlocked.Exchange(ref s_defaultPlatformFactory, factory);

    /// <summary>
    /// Creates the default <see cref="IVideoPlayerFactory"/> for the current host:
    /// <list type="bullet">
    /// <item><c>synthetic://*</c> and blank sources always resolve to <see cref="SyntheticYuvVideoPlayer"/> (0 B GC, deterministic offline CI).</item>
    /// <item>Local/HTTP/HLS sources delegate to the registered platform adapter (for example <c>Ravia.Video.Apple</c>) when one is registered via <see cref="RegisterDefaultPlatformFactory"/>.</item>
    /// <item>When no platform adapter is registered or the adapter declines the source, falls back cleanly to <see cref="SyntheticYuvVideoPlayer"/>.</item>
    /// </list>
    /// </summary>
    public static IVideoPlayerFactory CreateDefaultFactory() => DefaultVideoPlayerFactory.Instance;

    /// <summary>Creates a deterministic synthetic-only <see cref="IVideoPlayerFactory"/> for headless CI and testing.</summary>
    public static IVideoPlayerFactory CreateSyntheticFactory() => SyntheticOnlyVideoPlayerFactory.Instance;

    private sealed class DefaultVideoPlayerFactory : IVideoPlayerFactory
    {
        internal static readonly DefaultVideoPlayerFactory Instance = new();

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            if (string.IsNullOrWhiteSpace(source) ||
                source.StartsWith("synthetic://", StringComparison.OrdinalIgnoreCase))
            {
                return new SyntheticYuvVideoPlayer(source, drmProtected);
            }

            VideoPlatformPlayerFactory? platform = Volatile.Read(ref s_defaultPlatformFactory);
            if (platform?.Invoke(source, drmProtected) is { } player)
            {
                return player;
            }

            return new SyntheticYuvVideoPlayer(source, drmProtected);
        }
    }

    private sealed class SyntheticOnlyVideoPlayerFactory : IVideoPlayerFactory
    {
        internal static readonly SyntheticOnlyVideoPlayerFactory Instance = new();

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) =>
            new SyntheticYuvVideoPlayer(source, drmProtected);
    }
}
