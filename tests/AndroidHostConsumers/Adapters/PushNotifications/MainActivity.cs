using Android.App;
using Ravia;
using Ravia.Host.Android;
using Ravia.PushNotifications.Android;

namespace LeanPushNotifications;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) =>
        builder.UseAndroidPushNotifications().UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core + Push"u8);
}
