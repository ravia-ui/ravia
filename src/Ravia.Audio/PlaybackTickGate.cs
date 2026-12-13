namespace Ravia.Audio;

/// <summary>Instruction returned by <see cref="PlaybackTickGate.OnStateChanged"/>.</summary>
public enum PlaybackTickTransition : byte
{
    /// <summary>Keep the tick source as it is.</summary>
    None = 0,

    /// <summary>Install the periodic position source (Apple periodic time observer / Android delayed handler post).</summary>
    Start = 1,

    /// <summary>Remove the periodic position source.</summary>
    Stop = 2,
}

/// <summary>
/// Pure 0%-idle rule for <see cref="IAudioPlayer.PositionChanged"/>: a periodic position source exists only while the player
/// is <see cref="AudioPlayerState.Playing"/>. Buffering, paused, ended, failed and idle players have no timer at all.
/// </summary>
public sealed class PlaybackTickGate
{
    /// <summary>Creates a gate with the given tick period.</summary>
    public PlaybackTickGate(TimeSpan interval) =>
        Interval = interval <= TimeSpan.Zero ? AudioPlayerOptions.DefaultPositionUpdateInterval : interval;

    /// <summary>Tick period.</summary>
    public TimeSpan Interval { get; }

    /// <summary>Tick period in whole milliseconds (≥ 1).</summary>
    public int IntervalMilliseconds => Math.Max(1, (int)Interval.TotalMilliseconds);

    /// <summary><c>true</c> while the periodic source should exist.</summary>
    public bool IsTicking { get; private set; }

    /// <summary>Returns the tick-source transition for a new player state.</summary>
    public PlaybackTickTransition OnStateChanged(AudioPlayerState state)
    {
        bool shouldTick = state == AudioPlayerState.Playing;
        if (shouldTick == IsTicking)
        {
            return PlaybackTickTransition.None;
        }

        IsTicking = shouldTick;
        return shouldTick ? PlaybackTickTransition.Start : PlaybackTickTransition.Stop;
    }

    /// <summary>Forces the gate off (dispose paths); returns <see cref="PlaybackTickTransition.Stop"/> when a source was active.</summary>
    public PlaybackTickTransition Reset()
    {
        bool was = IsTicking;
        IsTicking = false;
        return was ? PlaybackTickTransition.Stop : PlaybackTickTransition.None;
    }
}
