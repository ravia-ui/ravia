using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Bare-<c>Activity</c> Android <see cref="INotifications"/> implementation backed by
/// <see cref="global::Android.App.NotificationManager"/>, idempotent default/silent
/// <see cref="global::Android.App.NotificationChannel"/>s, and Android 13+ (API 33+)
/// <c>POST_NOTIFICATIONS</c> runtime permission requests via <see cref="IAndroidHostHooks"/>
/// (strictly zero <c>AndroidX</c> and zero <c>Microsoft.Maui.Controls</c>).
/// </summary>
internal sealed class AndroidNotifications(IBridgeHostContext hostContext, IAndroidHostHooks hooks) : INotifications
{
    public bool IsSupported => AndroidNotificationDelivery.IsSupported(hooks.CurrentActivity);

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default) =>
        AndroidNotificationDelivery.RequestPermissionAsync(
            hooks.CurrentActivity,
            async (permissions, ct) =>
            {
                AndroidPermissionResult typed = await hooks.RequestPermissionsAsync(permissions, ct).ConfigureAwait(false);
                var rawGrants = new int[typed.GrantResults.Length];
                for (int i = 0; i < typed.GrantResults.Length; i++)
                {
                    rawGrants[i] = (int)typed.GrantResults[i];
                }

                return new AndroidRawPermissionResult(typed.Permissions, rawGrants, typed.IsCancelled);
            },
            cancellationToken,
            hostContext.ShutdownToken);

    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default) =>
        AndroidNotificationDelivery.ShowAsync(
            hooks.CurrentActivity,
            request,
            cancellationToken,
            hostContext.ShutdownToken);

    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default) =>
        AndroidNotificationDelivery.CancelAsync(
            hooks.CurrentActivity,
            id,
            cancellationToken,
            hostContext.ShutdownToken);
}
