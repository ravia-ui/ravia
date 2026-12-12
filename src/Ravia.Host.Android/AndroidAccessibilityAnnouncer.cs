using Android.Content;
using Android.Views.Accessibility;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Native Android TalkBack <see cref="IAccessibilityAnnouncer"/> backed by <see cref="AccessibilityManager"/>
/// and <see cref="AccessibilityEvent"/> (API 30+ constructor with localized API 28–29 <c>Obtain</c> fallback).
/// Short-circuits immediately when TalkBack / accessibility services are disabled.
/// </summary>
internal sealed class AndroidAccessibilityAnnouncer(IBridgeHostContext hostContext, Context context) : IAccessibilityAnnouncer
{
    private readonly Context _appContext = context.ApplicationContext ?? context;

    public bool IsSupported => true;

    public void Announce(string message, AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (_appContext.GetSystemService(Context.AccessibilityService) is not AccessibilityManager mgr || !mgr.IsEnabled)
        {
            return;
        }

        _ = priority; // Android AccessibilityEvent announcement queue is OS-managed; assertive/polite both dispatch via AccessibilityEvent.
        _ = hostContext.TryPostMainThreadAction(() =>
        {
            if (_appContext.GetSystemService(Context.AccessibilityService) is not AccessibilityManager manager || !manager.IsEnabled)
            {
                return;
            }

            try
            {
                AccessibilityEvent? evt = CreateAnnouncementEvent();
                if (evt is null)
                {
                    return;
                }

                using (evt)
                {
                    evt.PackageName = _appContext.PackageName;
                    evt.Text?.Add(new Java.Lang.String(message));
                    manager.SendAccessibilityEvent(evt);
                }
            }
            catch
            {
                // Ignore transient TalkBack service teardown errors.
            }
        });
    }

    private static AccessibilityEvent? CreateAnnouncementEvent()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
#pragma warning disable CA1422 // EventTypes.Announcement is deprecated on API 36+, retained as the cross-version TalkBack announcement event.
            return new AccessibilityEvent((int)EventTypes.Announcement);
#pragma warning restore CA1422
        }

#pragma warning disable CA1422 // Obtain(EventTypes) is required on Android API 28-29 before the AccessibilityEvent(int) constructor existed.
        return AccessibilityEvent.Obtain(EventTypes.Announcement);
#pragma warning restore CA1422
    }
}
