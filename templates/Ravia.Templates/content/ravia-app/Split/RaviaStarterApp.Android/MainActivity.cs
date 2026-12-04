using Android.Content.PM;
using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Host;
using Ravia.Host.Android;
using RaviaStarterApp;

namespace RaviaStarterApp.Android;

[Activity(
    Label = "RaviaStarterApp",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation |
                           ConfigChanges.ScreenSize |
                           ConfigChanges.KeyboardHidden |
                           ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize |
                           ConfigChanges.Density)]
public sealed class MainActivity : AndroidRaviaActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        MauiEssentialsBridge.Init(this, savedInstanceState);
        base.OnCreate(savedInstanceState);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        MauiEssentialsBridge.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    protected override IRaviaScene CreateScene()
    {
        var (root, _, _) = AppBootstrap.CreateShell();
        root.OwnsControllers = true;
        return new ComponentScene<AppShell>(root);
    }

    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => MauiEssentialsBridge.CreateDefault;
}
