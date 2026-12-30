using Ravia;
using Ravia.Host.Android;

namespace Legacy;

public static class App
{
    public static void Configure(RaviaAppBuilder builder)
    {
        builder.UseAndroidHostBridge().UseAndroidVideo().UseNativeHostUnderlay().UseRoot<Page>();

        // Compile the old Context-based API and verify the generic surface contract on launch.
        IVideoPlayerFactory factory = AndroidRaviaVideo.CreateDefaultFactory(Android.App.Application.Context);
        using var player = factory.CreatePlayer("file:///underlay.mp4", drmProtected: true);
        if (player is not AndroidMediaVideoPlayer || player.DrmUnderlaySurface is not IAndroidNativeHostSurface)
        {
            throw new System.InvalidOperationException("The secure player did not supply an Android underlay.");
        }
    }
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b)
    {
        Style style = Style.Default with { Width = Dimension.Px(320), Height = Dimension.Px(180) };
        b.OpenVideo(style, new VideoProps("synthetic://nv12", playing: true, loop: true), b.OwnerId.Value, 1);
        b.CloseVideo();
    }
}
