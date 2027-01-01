using Android.App;
using Ravia;
using Ravia.Audio.Android;
using Ravia.Host.Android;

namespace LeanAudio;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) =>
        builder.UseAndroidAudio().UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core + Audio"u8);
}
