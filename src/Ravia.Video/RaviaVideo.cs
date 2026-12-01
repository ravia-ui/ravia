using Ravia.Video.Apple;

namespace Ravia.Video;

/// <summary>
/// Public entrypoint for wiring <c>Ravia.Video</c> zero-copy hardware &amp; synthetic media decoders
/// into desktop and mobile hosts (zero reflection, NativeAOT-safe).
/// </summary>
public static class RaviaVideo
{
    /// <summary>
    /// Creates the default <see cref="IVideoPlayerFactory"/> for the current host:
    /// <list type="bullet">
    /// <item><c>synthetic://*</c> sources always resolve to <see cref="SyntheticYuvVideoPlayer"/> (0 B GC, deterministic offline CI).</item>
    /// <item>Local/HTTP/HLS sources on arm64 macOS &amp; iOS resolve to <see cref="AppleAvFoundationVideoPlayer"/> (zero-copy <c>CVMetalTextureCache</c> + <c>AVPlayerLayer</c> DRM).</item>
    /// <item>Other hosts fall back cleanly to <see cref="SyntheticYuvVideoPlayer"/> unless an OS factory (e.g., <c>AndroidRaviaVideo</c>) is registered.</item>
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

            if (AppleAvFoundationRuntime.IsSupportedHost)
            {
                return new AppleAvFoundationVideoPlayer(source, drmProtected);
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
