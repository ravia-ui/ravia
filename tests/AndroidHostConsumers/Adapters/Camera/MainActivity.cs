using Android.App;
using Ravia;
using Ravia.Camera.Android;
using Ravia.Host.Android;

namespace LeanCamera;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) =>
        builder.UseAndroidCamera().UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core + Camera"u8);
}
