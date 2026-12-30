using Android.App;
using Ravia;
using Ravia.Host.Android;

namespace Lean;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) => builder.UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core only"u8);
}
