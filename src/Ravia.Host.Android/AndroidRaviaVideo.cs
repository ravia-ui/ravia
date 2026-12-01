using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Ravia.Video;

namespace Ravia.Host.Android;

/// <summary>
/// Android video player factory entrypoint pairing deterministic <see cref="SyntheticYuvVideoPlayer"/>
/// (<c>synthetic://nv12</c> / <c>synthetic://p010</c>) with hardware-accelerated <see cref="AndroidMediaVideoPlayer"/>
/// for local/HTTP clear playback and Widevine L1 secure <c>SurfaceView</c> DRM underlays.
/// </summary>
[ExcludeFromCodeCoverage]
public static class AndroidRaviaVideo
{
    /// <summary>Creates an Android <see cref="IVideoPlayerFactory"/> bound to <paramref name="context"/>.</summary>
    public static IVideoPlayerFactory CreateDefaultFactory(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new AndroidVideoPlayerFactory(context);
    }

    private sealed class AndroidVideoPlayerFactory(Context context) : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            if (string.IsNullOrWhiteSpace(source) ||
                source.StartsWith("synthetic://", StringComparison.OrdinalIgnoreCase))
            {
                return new SyntheticYuvVideoPlayer(source, drmProtected);
            }

            return new AndroidMediaVideoPlayer(context, drmProtected);
        }
    }
}
