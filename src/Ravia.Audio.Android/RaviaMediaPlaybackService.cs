using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace Ravia.Audio.Android;

/// <summary>
/// Built-in Android foreground service (<c>FOREGROUND_SERVICE_MEDIA_PLAYBACK</c>) publishing
/// <see cref="Notification.MediaStyle"/> lock-screen / shade controls for <see cref="AndroidNowPlaying"/>
/// with zero AndroidX, zero Media3/ExoPlayer, and zero Kotlin.
/// </summary>
[ExcludeFromCodeCoverage]
[Service(
    Name = "dev.raviaui.audio.RaviaMediaPlaybackService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public sealed class RaviaMediaPlaybackService : Service
{
    private const string ChannelId = "ravia_audio_playback";
    private const string ChannelName = "Media Playback";
    internal const int NotificationId = 0x5256_4155; // "RVAU"

    internal const string ActionStartOrUpdate = "dev.raviaui.audio.ACTION_START_OR_UPDATE";
    internal const string ActionUpdatePaused = "dev.raviaui.audio.ACTION_UPDATE_PAUSED";
    internal const string ActionDetach = "dev.raviaui.audio.ACTION_DETACH";
    internal const string ActionStop = "dev.raviaui.audio.ACTION_STOP";
    internal const string ActionDismiss = "dev.raviaui.audio.ACTION_DISMISS";
    internal const string ActionTransport = "dev.raviaui.audio.ACTION_TRANSPORT";
    internal const string ExtraActionKind = "ravia.audio.action_kind";

    private static readonly Lock s_ownerLock = new();
    private static WeakReference<AndroidNowPlaying>? s_owner;

    internal static void AttachOwner(AndroidNowPlaying owner)
    {
        lock (s_ownerLock)
        {
            s_owner = new WeakReference<AndroidNowPlaying>(owner);
        }
    }

    internal static void DetachOwner(AndroidNowPlaying owner)
    {
        lock (s_ownerLock)
        {
            if (s_owner is not null && s_owner.TryGetTarget(out AndroidNowPlaying? current) && ReferenceEquals(current, owner))
            {
                s_owner = null;
            }
        }
    }

    internal static string ActionForTransition(AndroidNowPlayingTransition transition) =>
        transition switch
        {
            AndroidNowPlayingTransition.StartOrUpdateForeground => ActionStartOrUpdate,
            AndroidNowPlayingTransition.UpdatePausedForeground => ActionUpdatePaused,
            AndroidNowPlayingTransition.DetachForegroundNotification => ActionDetach,
            _ => ActionStop,
        };

    private static AndroidNowPlaying? TryGetOwner()
    {
        lock (s_ownerLock)
        {
            if (s_owner is not null && s_owner.TryGetTarget(out AndroidNowPlaying? owner))
            {
                return owner;
            }

            return null;
        }
    }

    /// <inheritdoc />
    public override IBinder? OnBind(Intent? intent) => null;

    /// <inheritdoc />
    public override void OnCreate()
    {
        base.OnCreate();
        EnsureNotificationChannel();
    }

    /// <inheritdoc />
    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string? action = intent?.Action;
        AndroidNowPlaying? owner = TryGetOwner();
        bool isForegroundAction =
            string.Equals(action, ActionTransport, StringComparison.Ordinal) ||
            string.Equals(action, ActionStartOrUpdate, StringComparison.Ordinal) ||
            string.Equals(action, ActionUpdatePaused, StringComparison.Ordinal);

        if (string.Equals(action, ActionTransport, StringComparison.Ordinal))
        {
            int rawKind = intent?.GetIntExtra(ExtraActionKind, -1) ?? -1;
            if (owner is not null && owner.IsActive && rawKind >= 0 && rawKind <= (int)AndroidNotificationActionKind.Stop)
            {
                // Always satisfy foreground contract if launched via PendingIntent.GetForegroundService.
                PublishForegroundNotification(owner);
                owner.DispatchNotificationAction((AndroidNotificationActionKind)rawKind);
            }
            else
            {
                PublishMinimalFallbackForegroundNotification();
                StopAndRemove();
            }

            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionDismiss, StringComparison.Ordinal))
        {
            owner?.HandleServiceDismiss();
            StopAndRemove();
            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionStop, StringComparison.Ordinal) || owner is null || !owner.IsActive)
        {
            if (isForegroundAction)
            {
                PublishMinimalFallbackForegroundNotification();
            }

            StopAndRemove();
            return StartCommandResult.NotSticky;
        }

        if (string.Equals(action, ActionDetach, StringComparison.Ordinal))
        {
            StopForeground(StopForegroundFlags.Detach);
            using Notification notification = BuildNotification(owner);
            var mgr = GetSystemService(NotificationService) as NotificationManager;
            mgr?.Notify(NotificationId, notification);
            return StartCommandResult.NotSticky;
        }

        // Both ActionStartOrUpdate and ActionUpdatePaused fulfill StartForeground immediately
        // so Android 12-15 lock-screen / Bluetooth resume never triggers ForegroundServiceStartNotAllowedException
        // or 5-second ForegroundServiceDidNotStartInTimeException.
        PublishForegroundNotification(owner);
        return StartCommandResult.NotSticky;
    }

    /// <inheritdoc />
    public override void OnTaskRemoved(Intent? rootIntent)
    {
        base.OnTaskRemoved(rootIntent);
        TryGetOwner()?.HandleServiceDismiss();
        StopAndRemove();
    }

    /// <inheritdoc />
    public override void OnDestroy()
    {
        StopForeground(StopForegroundFlags.Remove);
        CancelNotification();
        base.OnDestroy();
    }

    private void PublishForegroundNotification(AndroidNowPlaying owner)
    {
        using Notification notification = BuildNotification(owner);
        StartForegroundCompat(notification);
    }

    private void PublishMinimalFallbackForegroundNotification()
    {
        using Notification notification = BuildMinimalFallbackNotification();
        StartForegroundCompat(notification);
    }

    private void StartForegroundCompat(Notification notification)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeMediaPlayback);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private Notification BuildMinimalFallbackNotification()
    {
        int smallIcon = ApplicationInfo?.Icon is > 0
            ? ApplicationInfo.Icon
            : global::Android.Resource.Drawable.IcMediaPlay;
        using var builder = new Notification.Builder(this, ChannelId);
        builder.SetSmallIcon(smallIcon);
        builder.SetContentTitle("Media playback");
        builder.SetOngoing(false);
        builder.SetShowWhen(false);
        return builder.Build()!;
    }

    private void StopAndRemove()
    {
        try
        {
            StopForeground(StopForegroundFlags.Remove);
        }
        catch
        {
            // Ignore when service was not foregrounded.
        }

        CancelNotification();
        StopSelf();
    }

    private void CancelNotification()
    {
        try
        {
            var mgr = GetSystemService(NotificationService) as NotificationManager;
            mgr?.Cancel(NotificationId);
        }
        catch
        {
            // Best-effort removal of any detached paused media notification.
        }
    }

    private void EnsureNotificationChannel()
    {
        var mgr = GetSystemService(NotificationService) as NotificationManager;
        if (mgr is null || mgr.GetNotificationChannel(ChannelId) is not null)
        {
            return;
        }

        using var channel = new NotificationChannel(ChannelId, ChannelName, NotificationImportance.Low);
        channel.SetShowBadge(false);
        channel.SetSound(null, null);
        channel.LockscreenVisibility = NotificationVisibility.Public;
        mgr.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification(AndroidNowPlaying owner)
    {
        NowPlayingInfo info = owner.CurrentInfo;
        bool isPlaying = info.PlaybackRate > 0f;
        int smallIcon = ApplicationInfo?.Icon is > 0
            ? ApplicationInfo.Icon
            : global::Android.Resource.Drawable.IcMediaPlay;

        using var builder = new Notification.Builder(this, ChannelId);
        builder.SetSmallIcon(smallIcon);
        builder.SetContentTitle(string.IsNullOrEmpty(info.Title) ? "Playing audio" : info.Title);
        if (!string.IsNullOrEmpty(info.Artist))
        {
            builder.SetContentText(info.Artist);
        }

        if (!string.IsNullOrEmpty(info.Album))
        {
            builder.SetSubText(info.Album);
        }

        if (owner.CurrentArtwork is not null)
        {
            builder.SetLargeIcon(owner.CurrentArtwork);
        }

        builder.SetVisibility(NotificationVisibility.Public);
        builder.SetOngoing(isPlaying);
        builder.SetShowWhen(false);
        builder.SetDeleteIntent(CreateDismissPendingIntent());

        Intent? launchIntent = PackageManager?.GetLaunchIntentForPackage(PackageName ?? string.Empty);
        if (launchIntent is not null)
        {
            PendingIntent? contentPending = PendingIntent.GetActivity(
                this,
                0,
                launchIntent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (contentPending is not null)
            {
                builder.SetContentIntent(contentPending);
            }
        }

        AndroidNotificationActionKind[] actions = AndroidMediaSessionMapping.BuildCompactActionLayout(
            owner.EnabledCommands,
            isPlaying);
        for (int i = 0; i < actions.Length; i++)
        {
            AddNotificationAction(builder, actions[i], i + 1);
        }

        using var style = new Notification.MediaStyle();
        if (owner.SessionToken is not null)
        {
            style.SetMediaSession(owner.SessionToken);
        }

        int[] compactIndices = AndroidMediaSessionMapping.BuildCompactActionIndices(actions.Length);
        if (compactIndices.Length > 0)
        {
            style.SetShowActionsInCompactView(compactIndices);
        }

        builder.SetStyle(style);
        return builder.Build()!;
    }

    private void AddNotificationAction(Notification.Builder builder, AndroidNotificationActionKind kind, int requestCode)
    {
        (int iconRes, string label) = kind switch
        {
            AndroidNotificationActionKind.Previous => (global::Android.Resource.Drawable.IcMediaPrevious, "Previous"),
            AndroidNotificationActionKind.Play => (global::Android.Resource.Drawable.IcMediaPlay, "Play"),
            AndroidNotificationActionKind.Pause => (global::Android.Resource.Drawable.IcMediaPause, "Pause"),
            AndroidNotificationActionKind.Next => (global::Android.Resource.Drawable.IcMediaNext, "Next"),
            AndroidNotificationActionKind.Stop => (global::Android.Resource.Drawable.IcMenuCloseClearCancel, "Stop"),
            _ => (global::Android.Resource.Drawable.IcMediaPlay, "Play"),
        };

        using var intent = new Intent(this, typeof(RaviaMediaPlaybackService));
        intent.SetAction(ActionTransport);
        intent.PutExtra(ExtraActionKind, (int)kind);
        PendingIntent? pending = PendingIntent.GetForegroundService(
            this,
            requestCode,
            intent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (pending is null)
        {
            return;
        }

        using var actionBuilder = new Notification.Action.Builder(
            global::Android.Graphics.Drawables.Icon.CreateWithResource(this, iconRes),
            label,
            pending);
        builder.AddAction(actionBuilder.Build());
    }

    private PendingIntent? CreateDismissPendingIntent()
    {
        using var intent = new Intent(this, typeof(RaviaMediaPlaybackService));
        intent.SetAction(ActionDismiss);
        return PendingIntent.GetService(
            this,
            99,
            intent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
    }
}
