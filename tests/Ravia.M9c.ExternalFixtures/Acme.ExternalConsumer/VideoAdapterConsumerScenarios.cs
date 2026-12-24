using Ravia;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Video;
using Ravia.Video.Apple;

namespace Acme.ExternalConsumer;

internal static class VideoAdapterConsumerScenarios
{
    public static void RunAll()
    {
        VideoPlatformPlayerFactory? original = RaviaVideo.RegisterDefaultPlatformFactory(null);
        try
        {
            // 1. Unregistered portable Ravia.Video falls back deterministically to SyntheticYuvVideoPlayer (MF7).
            AssertEx.True(!RaviaVideo.HasRegisteredPlatformFactory, "No platform factory registered initially");
            using (IVideoPlayer fallback = RaviaVideo.CreateDefaultFactory().CreatePlayer("https://example.invalid/video.mp4", drmProtected: false))
            {
                AssertEx.True(fallback is SyntheticYuvVideoPlayer, "Unregistered RaviaVideo falls back to SyntheticYuvVideoPlayer");
            }

            // 2. RegisterDefaultPlatformFactory returns previous delegate for deterministic restore (D-VID-1).
            static IVideoPlayer? CustomFactory(string source, bool drm) =>
                source.StartsWith("custom://", StringComparison.Ordinal) ? new SyntheticYuvVideoPlayer(source, drm) : null;

            VideoPlatformPlayerFactory? prev1 = RaviaVideo.RegisterDefaultPlatformFactory(CustomFactory);
            AssertEx.True(prev1 is null, "First RegisterDefaultPlatformFactory returns null");
            AssertEx.True(RaviaVideo.HasRegisteredPlatformFactory, "HasRegisteredPlatformFactory is true after registration");

            VideoPlatformPlayerFactory? prev2 = RaviaVideo.RegisterDefaultPlatformFactory(null);
            AssertEx.True(prev2 == (VideoPlatformPlayerFactory)CustomFactory, "Second RegisterDefaultPlatformFactory returns previous delegate");
            AssertEx.True(!RaviaVideo.HasRegisteredPlatformFactory, "Cleared platform factory restores false");

            // 3. Public parameterless RaviaVideoPlugin & AppleVideoPlugin + UseVideo() + UseAppleVideo() (MF7).
            var portablePlugin = new RaviaVideoPlugin();
            var applePlugin = new AppleVideoPlugin();

            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UseVideo()
                .UsePlugin(portablePlugin)
                .UseAppleVideo()
                .UsePlugin(applePlugin)
                .BuildConfiguration();

            using var hostCtx = new ConsumerHostContext(701, osContext: null);
            using var extTex = new ExternalTextureHost(hostCtx.TryPostMainThreadAction);
            using var bridge = new RaviaBridgeServices();
            var disposables = new List<IDisposable>();
            _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

            AssertEx.True(RaviaVideo.HasRegisteredPlatformFactory, "AppleVideoPlugin registered default platform factory");
            AssertEx.True(bridge.TryGetService<IVideoPlayerFactory>(out IVideoPlayerFactory? bridgeFactory), "Bridge has IVideoPlayerFactory");
            AssertEx.NotNull(bridgeFactory, "Bridge IVideoPlayerFactory is non-null");

            // synthetic:// ALWAYS resolves to SyntheticYuvVideoPlayer even when AppleVideoPlugin is active.
            using (IVideoPlayer syntheticPlayer = RaviaVideo.CreateDefaultFactory().CreatePlayer("synthetic://bars", drmProtected: false))
            {
                AssertEx.True(syntheticPlayer is SyntheticYuvVideoPlayer, "synthetic:// always resolves to SyntheticYuvVideoPlayer");
            }

            // Non-synthetic source activates AppleAvFoundationVideoPlayer on arm64 macOS/iOS (and falls back elsewhere).
            using (IVideoPlayer realPlayer = RaviaVideo.CreateDefaultFactory().CreatePlayer("https://example.invalid/stream.mp4", drmProtected: false))
            {
                if (AppleRaviaVideo.IsSupportedHost)
                {
                    AssertEx.True(realPlayer is AppleAvFoundationVideoPlayer, "AppleVideoPlugin activates AppleAvFoundationVideoPlayer on arm64 macOS/iOS");
                }
                else
                {
                    AssertEx.True(realPlayer is SyntheticYuvVideoPlayer, "Non-Apple hosts fall back to SyntheticYuvVideoPlayer");
                }
            }

            // 4. RegisterAppleVideo bridge extension path.
            using var directBridge = new RaviaBridgeServices();
            _ = directBridge.RegisterAppleVideo();
            AssertEx.True(directBridge.TryGetService<IVideoPlayerFactory>(out IVideoPlayerFactory? directFactory) && directFactory is not null, "RegisterAppleVideo binds IVideoPlayerFactory");

            RaviaApp.DisposePluginsReverse(disposables);
        }
        finally
        {
            _ = RaviaVideo.RegisterDefaultPlatformFactory(original);
        }
    }
}
