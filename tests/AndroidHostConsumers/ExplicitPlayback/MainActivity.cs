using Android.App;
using Ravia;
using Ravia.Host.Android;

namespace ExplicitPlayback;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder)
    {
        builder.UsePlugin(new AndroidVideoPlugin()).UseNativeHostUnderlay().UseRoot<Page>();
        IVideoPlayerFactory factory = AndroidRaviaVideo.CreateDefaultFactory(Android.App.Application.Context);
        using var player = factory.CreatePlayer("file:///underlay.mp4", drmProtected: true);
        if (player is not AndroidMediaVideoPlayer || player.DrmUnderlaySurface is not IAndroidNativeHostSurface)
        {
            throw new System.InvalidOperationException("Explicit playback did not supply an Android underlay.");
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
