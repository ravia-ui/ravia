#if ANDROID
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Shared zero-<c>AndroidX</c>, NativeAOT-safe Android local notification delivery helper linked across
/// <c>Ravia.Host.Android</c> and <c>Ravia.Bridge.MauiEssentials</c>.
/// Note: Android 13+ (API 33+) host <c>AndroidManifest.xml</c> files must declare
/// <c>&lt;uses-permission android:name="android.permission.POST_NOTIFICATIONS" /&gt;</c>.
/// </summary>
internal static class AndroidNotificationDelivery
{
    private const string DefaultChannelName = "General Notifications";
    private const string SilentChannelName = "Silent Notifications";

    public static bool IsSupported(Context? context) =>
        ResolveNotificationManager(context, out _) is not null;

    public static async ValueTask<NotificationPermissionStatus> RequestPermissionAsync(
        Context? context,
        Func<string[], CancellationToken, Task<AndroidRawPermissionResult>>? requestPermissionsAsync,
        CancellationToken cancellationToken,
        CancellationToken shutdownToken)
    {
        if (cancellationToken.IsCancellationRequested || shutdownToken.IsCancellationRequested)
        {
            return NotificationPermissionStatus.Denied;
        }

        NotificationManager? mgr = ResolveNotificationManager(context, out Context? appContext);
        if (mgr is null || appContext is null)
        {
            return NotificationPermissionStatus.Unavailable;
        }

        int sdkInt = (int)Build.VERSION.SdkInt;
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return MobileBridgeMapping.EvaluateAndroidNotificationPermission(
                sdkInt,
                mgr.AreNotificationsEnabled(),
                postNotificationsRuntimeGranted: true);
        }

        bool granted = appContext.CheckSelfPermission(MobileBridgeMapping.AndroidPostNotificationsPermission) == Permission.Granted;
        if (granted)
        {
            return MobileBridgeMapping.EvaluateAndroidNotificationPermission(
                sdkInt,
                mgr.AreNotificationsEnabled(),
                postNotificationsRuntimeGranted: true);
        }

        if (requestPermissionsAsync is null)
        {
            return MobileBridgeMapping.EvaluateAndroidNotificationPermission(
                sdkInt,
                mgr.AreNotificationsEnabled(),
                postNotificationsRuntimeGranted: false,
                hasActivityForPrompt: false);
        }

        AndroidRawPermissionResult raw = await requestPermissionsAsync(
            [MobileBridgeMapping.AndroidPostNotificationsPermission],
            cancellationToken).ConfigureAwait(false);
        if (raw.IsCancelled || cancellationToken.IsCancellationRequested || shutdownToken.IsCancellationRequested)
        {
            return NotificationPermissionStatus.Denied;
        }

        return MobileBridgeMapping.EvaluateAndroidNotificationPermission(
            sdkInt,
            mgr.AreNotificationsEnabled(),
            postNotificationsRuntimeGranted: raw.AllGranted,
            hasActivityForPrompt: true);
    }

    public static ValueTask<NotificationResult> ShowAsync(
        Context? context,
        NotificationRequest request,
        CancellationToken cancellationToken,
        CancellationToken shutdownToken)
    {
        if (cancellationToken.IsCancellationRequested || shutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Cancelled."));
        }

        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title))
        {
            return ValueTask.FromResult(new NotificationResult(
                NotificationStatus.InvalidRequest,
                "Notification Id and Title are required."));
        }

        NotificationManager? mgr = ResolveNotificationManager(context, out Context? appContext);
        if (mgr is null || appContext is null)
        {
            return ValueTask.FromResult(new NotificationResult(
                NotificationStatus.Unavailable,
                "Android NotificationManager is unavailable."));
        }

        bool runtimeGranted = !OperatingSystem.IsAndroidVersionAtLeast(33) ||
            appContext.CheckSelfPermission(MobileBridgeMapping.AndroidPostNotificationsPermission) == Permission.Granted;
        if (!runtimeGranted || !mgr.AreNotificationsEnabled())
        {
            return ValueTask.FromResult(new NotificationResult(
                NotificationStatus.PermissionDenied,
                "Android notification permission is not granted or notifications are disabled."));
        }

        try
        {
            string channelId = EnsureChannel(mgr, request.PlaySound);
            int smallIcon = appContext.ApplicationInfo is { Icon: > 0 } appInfo
                ? appInfo.Icon
                : global::Android.Resource.Drawable.IcDialogInfo;

            string body = request.Body ?? string.Empty;
            using var builder = new Notification.Builder(appContext, channelId);
            _ = builder
                .SetSmallIcon(smallIcon)
                .SetContentTitle(request.Title)
                .SetContentText(body)
                .SetAutoCancel(true);

            if (!string.IsNullOrWhiteSpace(request.Subtitle))
            {
                _ = builder.SetSubText(request.Subtitle);
            }

            using Notification.BigTextStyle? bigText = body.Length > 0 ? new Notification.BigTextStyle() : null;
            if (bigText is not null)
            {
                _ = builder.SetStyle(bigText.BigText(body));
            }

            string trimmedId = request.Id.Trim();
            int numericId = MobileBridgeMapping.ComputeAndroidNotificationNumericId(trimmedId);
            using Notification built = builder.Build();
            mgr.Notify(trimmedId, numericId, built);
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Delivered));
        }
        catch (Exception ex)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, ex.Message));
        }
    }

    public static ValueTask<bool> CancelAsync(
        Context? context,
        string id,
        CancellationToken cancellationToken,
        CancellationToken shutdownToken)
    {
        if (string.IsNullOrWhiteSpace(id) ||
            cancellationToken.IsCancellationRequested ||
            shutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        NotificationManager? mgr = ResolveNotificationManager(context, out _);
        if (mgr is null)
        {
            return ValueTask.FromResult(false);
        }

        string trimmedId = id.Trim();
        int numericId = MobileBridgeMapping.ComputeAndroidNotificationNumericId(trimmedId);
        mgr.Cancel(trimmedId, numericId);
        return ValueTask.FromResult(true);
    }

    private static NotificationManager? ResolveNotificationManager(Context? context, out Context? appContext)
    {
        if (context is null)
        {
            appContext = null;
            return null;
        }

        appContext = context.ApplicationContext ?? context;
        return appContext.GetSystemService(Context.NotificationService) as NotificationManager;
    }

    private static string EnsureChannel(NotificationManager mgr, bool playSound)
    {
        string channelId = MobileBridgeMapping.SelectAndroidNotificationChannelId(playSound);
        using NotificationChannel? existing = mgr.GetNotificationChannel(channelId);
        if (existing is not null)
        {
            return channelId;
        }

        if (playSound)
        {
            using var channel = new NotificationChannel(
                channelId,
                DefaultChannelName,
                NotificationImportance.Default);
            mgr.CreateNotificationChannel(channel);
        }
        else
        {
            using var channel = new NotificationChannel(
                channelId,
                SilentChannelName,
                NotificationImportance.Low);
            channel.SetSound(null, null);
            channel.EnableVibration(false);
            mgr.CreateNotificationChannel(channel);
        }

        return channelId;
    }
}
#endif
