namespace Ravia.Host.iOS;

/// <summary>
/// UIKit <see cref="UIWindowSceneDelegate"/> wiring the iOS 13+/27+ scene lifecycle directly into
/// <see cref="IosRaviaAppDelegate"/> without <c>Microsoft.Maui.Controls</c>.
/// </summary>
[Preserve(AllMembers = true)]
[Register("RaviaSceneDelegate")]
public sealed class IosRaviaSceneDelegate : UIWindowSceneDelegate
{
    /// <inheritdoc />
    public override UIWindow? Window { get; set; }

    /// <inheritdoc />
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is UIWindowScene windowScene &&
            UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            Window = appDelegate.AttachWindowScene(
                windowScene,
                UIApplication.SharedApplication,
                connectionOptions,
                session.PersistentIdentifier,
                session.StateRestorationActivity);
        }
    }

    /// <inheritdoc />
    public override NSUserActivity? GetStateRestorationActivity(UIScene scene)
    {
        if (UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            return appDelegate.HandleGetStateRestorationActivity(scene);
        }

        return null;
    }

    /// <inheritdoc />
    public override void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
    {
        if (UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            appDelegate.HandleOpenUrlContexts(urlContexts);
        }
    }

    /// <inheritdoc />
    public override void ContinueUserActivity(UIScene scene, NSUserActivity userActivity)
    {
        if (UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            _ = appDelegate.HandleContinueUserActivity(userActivity);
        }
    }

    /// <inheritdoc />
    public override void DidEnterBackground(UIScene scene)
    {
        if (UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            appDelegate.HandleDidEnterBackground();
        }
    }

    /// <inheritdoc />
    public override void WillEnterForeground(UIScene scene)
    {
        if (UIApplication.SharedApplication.Delegate is IosRaviaAppDelegate appDelegate)
        {
            appDelegate.HandleWillEnterForeground();
        }
    }
}
