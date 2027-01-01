using Android.App;
using Ravia;
using Ravia.Host.Android;

namespace LegacySource;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder)
    {
        builder.UseAndroidHostBridge().UseAndroidVideo().UseNativeHostUnderlay().UseRoot<Page>();
    }
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Legacy host"u8);
}
