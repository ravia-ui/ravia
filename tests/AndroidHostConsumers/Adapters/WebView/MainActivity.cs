using Android.App;
using Ravia;
using Ravia.Host.Android;
using Ravia.WebView.Android;

namespace LeanWebView;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) =>
        builder.UseAndroidWebView().UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core + WebView"u8);
}
