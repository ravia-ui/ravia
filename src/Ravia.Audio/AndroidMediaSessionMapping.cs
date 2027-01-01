namespace Ravia.Audio;

/// <summary>
/// Platform-neutral bitmask mirroring Android <c>android.media.session.PlaybackState.ACTION_*</c> flags
/// so mapping and policy logic stay 100% headlessly testable in <c>Ravia.Audio.Tests</c>.
/// </summary>
[Flags]
public enum AndroidPlaybackActionFlags : long
{
    /// <summary>No actions enabled.</summary>
    None = 0L,

    /// <summary><c>PlaybackState.ACTION_STOP</c> (1 &lt;&lt; 0).</summary>
    Stop = 1L << 0,

    /// <summary><c>PlaybackState.ACTION_PAUSE</c> (1 &lt;&lt; 1).</summary>
    Pause = 1L << 1,

    /// <summary><c>PlaybackState.ACTION_PLAY</c> (1 &lt;&lt; 2).</summary>
    Play = 1L << 2,

    /// <summary><c>PlaybackState.ACTION_REWIND</c> (1 &lt;&lt; 3).</summary>
    Rewind = 1L << 3,

    /// <summary><c>PlaybackState.ACTION_SKIP_TO_PREVIOUS</c> (1 &lt;&lt; 4).</summary>
    SkipToPrevious = 1L << 4,

    /// <summary><c>PlaybackState.ACTION_SKIP_TO_NEXT</c> (1 &lt;&lt; 5).</summary>
    SkipToNext = 1L << 5,

    /// <summary><c>PlaybackState.ACTION_FAST_FORWARD</c> (1 &lt;&lt; 6).</summary>
    FastForward = 1L << 6,

    /// <summary><c>PlaybackState.ACTION_SEEK_TO</c> (1 &lt;&lt; 8).</summary>
    SeekTo = 1L << 8,

    /// <summary><c>PlaybackState.ACTION_PLAY_PAUSE</c> (1 &lt;&lt; 9).</summary>
    PlayPause = 1L << 9,
}

/// <summary>Compact notification action button kind rendered in Android <c>Notification.MediaStyle</c>.</summary>
public enum AndroidNotificationActionKind : byte
{
    /// <summary>Skip to previous track.</summary>
    Previous = 0,

    /// <summary>Start or resume playback.</summary>
    Play = 1,

    /// <summary>Pause playback.</summary>
    Pause = 2,

    /// <summary>Skip to next track.</summary>
    Next = 3,

    /// <summary>Stop playback and dismiss the session.</summary>
    Stop = 4,
}

/// <summary>
/// Foreground-service lifecycle transition chosen by <see cref="AndroidNowPlayingPolicy"/> for
/// <c>RaviaMediaPlaybackService</c>.
/// </summary>
public enum AndroidNowPlayingTransition : byte
{
    /// <summary>No service transition needed.</summary>
    None = 0,

    /// <summary>Promote or update <c>RaviaMediaPlaybackService</c> in foreground with <c>StatePlaying</c>.</summary>
    StartOrUpdateForeground = 1,

    /// <summary>
    /// Keep <c>RaviaMediaPlaybackService</c> foreground-attached with <c>StatePaused</c> while the Activity
    /// is backgrounded (0.0% CPU; swipe-dismissible via <c>OnStop</c>/<c>DeleteIntent</c>) so lock-screen and
    /// Bluetooth Play resume never hits Android 12–15 <c>ForegroundServiceStartNotAllowedException</c>.
    /// </summary>
    UpdatePausedForeground = 2,

    /// <summary>
    /// Detach the foreground notification via <c>StopForeground(Detach)</c> while the Activity is foregrounded
    /// so pausing in-app leaves a dismissible notification safely.
    /// </summary>
    DetachForegroundNotification = 3,

    /// <summary>Stop foreground service and remove notification completely (<c>StopForeground(Remove)</c> + <c>StopSelf</c>).</summary>
    StopAndClear = 4,
}

/// <summary>
/// Pure C# helpers translating Ravia <see cref="RemoteCommands"/> into Android <c>MediaSession</c>
/// <c>PlaybackState</c> action flags and <c>Notification.MediaStyle</c> compact action layouts.
/// </summary>
public static class AndroidMediaSessionMapping
{
    /// <summary>Maximum compact action slots supported by Android <c>Notification.MediaStyle</c>.</summary>
    public const int MaxCompactActions = 3;

    /// <summary>Maps Ravia <see cref="RemoteCommands"/> flags to Android <c>PlaybackState</c> action flags.</summary>
    public static AndroidPlaybackActionFlags ToAndroidActions(RemoteCommands enabled)
    {
        AndroidPlaybackActionFlags flags = AndroidPlaybackActionFlags.None;

        if ((enabled & RemoteCommands.Play) != 0)
        {
            flags |= AndroidPlaybackActionFlags.Play;
        }

        if ((enabled & RemoteCommands.Pause) != 0)
        {
            flags |= AndroidPlaybackActionFlags.Pause;
        }

        if ((enabled & RemoteCommands.TogglePlayPause) != 0)
        {
            flags |= AndroidPlaybackActionFlags.PlayPause;
        }

        if ((enabled & RemoteCommands.Stop) != 0)
        {
            flags |= AndroidPlaybackActionFlags.Stop;
        }

        if ((enabled & RemoteCommands.NextTrack) != 0)
        {
            flags |= AndroidPlaybackActionFlags.SkipToNext;
        }

        if ((enabled & RemoteCommands.PreviousTrack) != 0)
        {
            flags |= AndroidPlaybackActionFlags.SkipToPrevious;
        }

        if ((enabled & RemoteCommands.SkipForward) != 0)
        {
            flags |= AndroidPlaybackActionFlags.FastForward;
        }

        if ((enabled & RemoteCommands.SkipBackward) != 0)
        {
            flags |= AndroidPlaybackActionFlags.Rewind;
        }

        if ((enabled & RemoteCommands.ChangePlaybackPosition) != 0)
        {
            flags |= AndroidPlaybackActionFlags.SeekTo;
        }

        return flags;
    }

    /// <summary>
    /// Builds an ordered list of at most 3 compact notification actions for <c>Notification.MediaStyle</c>
    /// based on <paramref name="enabled"/> commands and whether media is currently <paramref name="isPlaying"/>.
    /// </summary>
    public static AndroidNotificationActionKind[] BuildCompactActionLayout(RemoteCommands enabled, bool isPlaying)
    {
        Span<AndroidNotificationActionKind> scratch = stackalloc AndroidNotificationActionKind[MaxCompactActions];
        int count = 0;

        if ((enabled & RemoteCommands.PreviousTrack) != 0)
        {
            scratch[count++] = AndroidNotificationActionKind.Previous;
        }

        bool canPause = (enabled & (RemoteCommands.Pause | RemoteCommands.TogglePlayPause)) != 0;
        bool canPlay = (enabled & (RemoteCommands.Play | RemoteCommands.TogglePlayPause)) != 0;
        if (isPlaying && canPause)
        {
            scratch[count++] = AndroidNotificationActionKind.Pause;
        }
        else if (!isPlaying && canPlay)
        {
            scratch[count++] = AndroidNotificationActionKind.Play;
        }
        else if (canPause)
        {
            scratch[count++] = AndroidNotificationActionKind.Pause;
        }
        else if (canPlay)
        {
            scratch[count++] = AndroidNotificationActionKind.Play;
        }

        if (count < MaxCompactActions && (enabled & RemoteCommands.NextTrack) != 0)
        {
            scratch[count++] = AndroidNotificationActionKind.Next;
        }

        if (count < MaxCompactActions && (enabled & RemoteCommands.Stop) != 0)
        {
            scratch[count++] = AndroidNotificationActionKind.Stop;
        }

        if (count == 0)
        {
            return Array.Empty<AndroidNotificationActionKind>();
        }

        var result = new AndroidNotificationActionKind[count];
        scratch[..count].CopyTo(result);
        return result;
    }

    /// <summary>Maps an <see cref="AndroidNotificationActionKind"/> back to its corresponding <see cref="RemoteCommands"/> flag.</summary>
    public static RemoteCommands ToRemoteCommand(AndroidNotificationActionKind action) =>
        action switch
        {
            AndroidNotificationActionKind.Previous => RemoteCommands.PreviousTrack,
            AndroidNotificationActionKind.Play => RemoteCommands.Play,
            AndroidNotificationActionKind.Pause => RemoteCommands.Pause,
            AndroidNotificationActionKind.Next => RemoteCommands.NextTrack,
            AndroidNotificationActionKind.Stop => RemoteCommands.Stop,
            _ => RemoteCommands.None,
        };

    /// <summary>Returns compact slot indices <c>[0..min(actionCount, 3)-1]</c> for <c>MediaStyle.SetShowActionsInCompactView</c>.</summary>
    public static int[] BuildCompactActionIndices(int actionCount)
    {
        int clamped = Math.Clamp(actionCount, 0, MaxCompactActions);
        if (clamped == 0)
        {
            return Array.Empty<int>();
        }

        int[] indices = new int[clamped];
        for (int i = 0; i < clamped; i++)
        {
            indices[i] = i;
        }

        return indices;
    }
}

/// <summary>
/// Pure C# foreground-service and background-playback policy for <c>Ravia.Audio.Android</c>.
/// </summary>
public static class AndroidNowPlayingPolicy
{
    /// <summary>
    /// Computes the exact <see cref="AndroidNowPlayingTransition"/> for <c>RaviaMediaPlaybackService</c>.
    /// Keeps an already-foregrounded service attached in <c>StatePaused</c> while the Activity is backgrounded
    /// so Android 12–15 lock-screen/Bluetooth resume never hits <c>ForegroundServiceStartNotAllowedException</c>,
    /// never cold-starts a foreground service from background when <paramref name="isServiceForegrounded"/> is <c>false</c>,
    /// and detaches only when paused while the Activity is foregrounded.
    /// </summary>
    public static AndroidNowPlayingTransition ComputeTransition(
        bool isActive,
        bool isPlaying,
        bool isActivityForeground,
        bool isStoppingOrClearing = false,
        bool isServiceForegrounded = true)
    {
        if (isStoppingOrClearing || !isActive)
        {
            return AndroidNowPlayingTransition.StopAndClear;
        }

        if (isPlaying)
        {
            return AndroidNowPlayingTransition.StartOrUpdateForeground;
        }

        if (isActivityForeground)
        {
            return AndroidNowPlayingTransition.DetachForegroundNotification;
        }

        return isServiceForegrounded
            ? AndroidNowPlayingTransition.UpdatePausedForeground
            : AndroidNowPlayingTransition.None;
    }

    /// <summary>
    /// Determines whether an <see cref="IAudioPlayer"/> should continue playing during Android
    /// <c>Activity.OnStop</c>. Only the player actively bound via <see cref="INowPlaying.BindPlayer"/>
    /// stays alive under <c>PauseOnBackground = true</c> while NowPlaying is active.
    /// </summary>
    public static bool ShouldKeepPlayerAliveInBackground(
        bool isBoundToNowPlaying,
        bool isNowPlayingActive,
        bool pauseOnBackground,
        bool allowBackgroundWithNowPlaying)
    {
        if (!pauseOnBackground)
        {
            return true;
        }

        return allowBackgroundWithNowPlaying && isBoundToNowPlaying && isNowPlayingActive;
    }
}
