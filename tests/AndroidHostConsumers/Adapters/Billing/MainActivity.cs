using Android.App;
using Ravia;
using Ravia.Billing.Android;
using Ravia.Host.Android;

namespace LeanBilling;

[Activity(MainLauncher = true)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void ConfigureApp(RaviaAppBuilder builder) =>
        builder.UseAndroidBilling().UseRoot<Page>();
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Core + Billing"u8);
}
