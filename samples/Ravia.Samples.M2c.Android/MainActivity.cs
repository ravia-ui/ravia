using Android.Content.PM;
using Android.Runtime;
using Ravia.Audio.Android;
using Ravia.Billing.Android;
using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Camera.Android;
using Ravia.Host;
using Ravia.Host.Android;
using Ravia.PushNotifications.Android;
using Ravia.Samples.M2c.Shared;
using Ravia.WebView.Android;

namespace Ravia.Samples.M2c.Android;

/// <summary>Android Application entrypoint registering cold-wakeup background task handlers before any Activity or JobService runs.</summary>
[Application]
public sealed class M2cApplication : Application
{
    /// <summary>JNI constructor.</summary>
    public M2cApplication(nint handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    /// <inheritdoc />
    public override void OnCreate()
    {
        base.OnCreate();
        BackgroundTaskHandlerRegistry.Register(MediaLabLifecycle.RefreshTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
        BackgroundTaskHandlerRegistry.Register(MediaLabLifecycle.ProcessingTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
    }
}

/// <summary>Bare net11.0-android activity booting the shared M2c showcase.</summary>
[Activity(
    Label = "Ravia M2c",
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
    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        MauiEssentialsBridge.Init(this, savedInstanceState);
        base.OnCreate(savedInstanceState);
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        MauiEssentialsBridge.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    /// <inheritdoc />
    protected override void ConfigureBackgroundTasks(IBackgroundTaskRegistry registry)
    {
        registry.RegisterHandler(MediaLabLifecycle.RefreshTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
        registry.RegisterHandler(MediaLabLifecycle.ProcessingTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
    }

    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<App>(new App());

    /// <inheritdoc />
    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => static context =>
    {
        IRaviaBridge bridge = MauiEssentialsBridge.CreateDefault(context);
        if (bridge is RaviaBridgeServices services)
        {
            _ = services.RegisterAndroidWebView(context);
            _ = services.RegisterAndroidCamera(context);
            _ = services.RegisterAndroidAudio(context);
            _ = services.RegisterAndroidBilling(context);
            _ = services.RegisterAndroidPushNotifications(context);
            _ = services.RegisterAndroidRestoration(context);
            _ = services.RegisterNativeView<NativeShowcaseProps>(
                NativeShowcaseProps.ViewKey,
                context,
                static ctx =>
                {
                    _ = ctx.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
                    return new AndroidNativeShowcaseAdapter(hooks);
                });
        }

        return bridge;
    };
}
