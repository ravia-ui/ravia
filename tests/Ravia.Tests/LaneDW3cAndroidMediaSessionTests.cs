using Ravia.Audio;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneDW3cAndroidMediaSessionTests
{
    private sealed class TrackingNowPlaying : INowPlaying
    {
        public bool IsSupported => true;
        public RemoteCommands EnabledCommands { get; set; }
        public IAudioPlayer? BoundPlayer { get; private set; }
        public int BindCallCount { get; private set; }
        public int ClearCount { get; private set; }
        public NowPlayingInfo LastInfo { get; private set; }

        public event Action<RemoteCommandEvent>? CommandReceived;

        public void BindPlayer(IAudioPlayer? player)
        {
            BoundPlayer = player;
            BindCallCount++;
        }

        public void Update(in NowPlayingInfo info) => LastInfo = info;

        public void Clear() => ClearCount++;

        public void SimulateCommand(RemoteCommandEvent e) => CommandReceived?.Invoke(e);
    }

    // ---- MF #4 ----

    [Fact]
    public void AndroidMediaSession_CommandMapping_BackgroundPausedFgsPolicy_AndPerPlayerBindPlayer()
    {
        // 1. RemoteCommands -> Android PlaybackState bitmask mapping.
        AndroidPlaybackActionFlags allFlags = AndroidMediaSessionMapping.ToAndroidActions(
            RemoteCommands.Transport | RemoteCommands.NextTrack | RemoteCommands.PreviousTrack);

        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.Play));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.Pause));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.PlayPause));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.Stop));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.SeekTo));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.FastForward));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.Rewind));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.SkipToNext));
        Assert.True(allFlags.HasFlag(AndroidPlaybackActionFlags.SkipToPrevious));
        Assert.Equal(AndroidPlaybackActionFlags.None, AndroidMediaSessionMapping.ToAndroidActions(RemoteCommands.None));

        // 2. Compact notification action layout strictly bounded to <= 3 slots.
        AndroidNotificationActionKind[] playingLayout = AndroidMediaSessionMapping.BuildCompactActionLayout(
            RemoteCommands.Transport | RemoteCommands.NextTrack | RemoteCommands.PreviousTrack,
            isPlaying: true);
        Assert.Equal(
            [AndroidNotificationActionKind.Previous, AndroidNotificationActionKind.Pause, AndroidNotificationActionKind.Next],
            playingLayout);
        Assert.Equal([0, 1, 2], AndroidMediaSessionMapping.BuildCompactActionIndices(playingLayout.Length));

        AndroidNotificationActionKind[] pausedLayout = AndroidMediaSessionMapping.BuildCompactActionLayout(
            RemoteCommands.Transport | RemoteCommands.NextTrack | RemoteCommands.PreviousTrack,
            isPlaying: false);
        Assert.Equal(
            [AndroidNotificationActionKind.Previous, AndroidNotificationActionKind.Play, AndroidNotificationActionKind.Next],
            pausedLayout);

        AndroidNotificationActionKind[] stopFallbackLayout = AndroidMediaSessionMapping.BuildCompactActionLayout(
            RemoteCommands.Play | RemoteCommands.Stop,
            isPlaying: false);
        Assert.Equal([AndroidNotificationActionKind.Play, AndroidNotificationActionKind.Stop], stopFallbackLayout);
        Assert.Empty(AndroidMediaSessionMapping.BuildCompactActionLayout(RemoteCommands.None, isPlaying: false));

        Assert.Equal(RemoteCommands.Play, AndroidMediaSessionMapping.ToRemoteCommand(AndroidNotificationActionKind.Play));
        Assert.Equal(RemoteCommands.Pause, AndroidMediaSessionMapping.ToRemoteCommand(AndroidNotificationActionKind.Pause));
        Assert.Equal(RemoteCommands.NextTrack, AndroidMediaSessionMapping.ToRemoteCommand(AndroidNotificationActionKind.Next));
        Assert.Equal(RemoteCommands.PreviousTrack, AndroidMediaSessionMapping.ToRemoteCommand(AndroidNotificationActionKind.Previous));
        Assert.Equal(RemoteCommands.Stop, AndroidMediaSessionMapping.ToRemoteCommand(AndroidNotificationActionKind.Stop));

        // 3. Android 12–15 background-paused foreground-service retention policy.
        Assert.Equal(
            AndroidNowPlayingTransition.StartOrUpdateForeground,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: true, isActivityForeground: true));
        Assert.Equal(
            AndroidNowPlayingTransition.StartOrUpdateForeground,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: true, isActivityForeground: false));

        // CRITICAL: Paused while Activity is backgrounded MUST keep StartForeground active (UpdatePausedForeground)
        // when the service is already foregrounded so lock-screen / Bluetooth resume never hits
        // ForegroundServiceStartNotAllowedException — and MUST return None when NOT foregrounded
        // (never cold-starting FGS from Activity.OnStop when idle/never played or already foreground-detached).
        Assert.Equal(
            AndroidNowPlayingTransition.UpdatePausedForeground,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: false, isActivityForeground: false, isServiceForegrounded: true));
        Assert.Equal(
            AndroidNowPlayingTransition.None,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: false, isActivityForeground: false, isServiceForegrounded: false));

        // Detaching foreground notification is ONLY allowed when paused while Activity is foregrounded!
        Assert.Equal(
            AndroidNowPlayingTransition.DetachForegroundNotification,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: false, isActivityForeground: true));

        // Stop / Clear / Dispose / Swipe-dismiss always trigger StopAndClear.
        Assert.Equal(
            AndroidNowPlayingTransition.StopAndClear,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: false, isPlaying: false, isActivityForeground: false));
        Assert.Equal(
            AndroidNowPlayingTransition.StopAndClear,
            AndroidNowPlayingPolicy.ComputeTransition(isActive: true, isPlaying: true, isActivityForeground: true, isStoppingOrClearing: true));

        // 4. NowPlayingBinder automatically calls INowPlaying.BindPlayer(player) & BindPlayer(null) on Dispose,
        //    and ShouldKeepPlayerAliveInBackground keeps ONLY the bound player alive while unbound players pause.
        var audio = new InMemoryAudioService();
        using IAudioPlayer boundPlayer = audio.CreatePlayer();
        using IAudioPlayer unboundPlayer = audio.CreatePlayer();
        var nowPlaying = new TrackingNowPlaying();

        using (var binder = new NowPlayingBinder(
            nowPlaying,
            boundPlayer,
            new NowPlayingInfo("Track 1", "Artist"),
            RemoteCommands.Transport))
        {
            Assert.Same(boundPlayer, nowPlaying.BoundPlayer);
            Assert.Equal(1, nowPlaying.BindCallCount);

            // Bound player stays alive in background when NowPlaying is active.
            Assert.True(AndroidNowPlayingPolicy.ShouldKeepPlayerAliveInBackground(
                isBoundToNowPlaying: ReferenceEquals(boundPlayer, nowPlaying.BoundPlayer),
                isNowPlayingActive: true,
                pauseOnBackground: true,
                allowBackgroundWithNowPlaying: true));

            // Unbound secondary player still pauses on Activity.OnStop!
            Assert.False(AndroidNowPlayingPolicy.ShouldKeepPlayerAliveInBackground(
                isBoundToNowPlaying: ReferenceEquals(unboundPlayer, nowPlaying.BoundPlayer),
                isNowPlayingActive: true,
                pauseOnBackground: true,
                allowBackgroundWithNowPlaying: true));

            // When AllowBackgroundPlaybackWithNowPlaying == false, even the bound player pauses.
            Assert.False(AndroidNowPlayingPolicy.ShouldKeepPlayerAliveInBackground(
                isBoundToNowPlaying: true,
                isNowPlayingActive: true,
                pauseOnBackground: true,
                allowBackgroundWithNowPlaying: false));

            // When PauseOnBackground == false, all players remain alive.
            Assert.True(AndroidNowPlayingPolicy.ShouldKeepPlayerAliveInBackground(
                isBoundToNowPlaying: false,
                isNowPlayingActive: false,
                pauseOnBackground: false,
                allowBackgroundWithNowPlaying: false));
        }

        Assert.Null(nowPlaying.BoundPlayer);
        Assert.Equal(2, nowPlaying.BindCallCount);
        Assert.Equal(1, nowPlaying.ClearCount);
    }
}
