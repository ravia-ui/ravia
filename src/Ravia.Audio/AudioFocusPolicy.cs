namespace Ravia.Audio;

/// <summary>What a player should do in response to an interruption, focus change or route change.</summary>
public enum AudioFocusAction : byte
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Pause playback.</summary>
    Pause = 1,

    /// <summary>Resume playback that the policy paused.</summary>
    Resume = 2,

    /// <summary>Lower the volume temporarily.</summary>
    Duck = 3,

    /// <summary>Restore the volume after a duck.</summary>
    Unduck = 4,
}

/// <summary>Android <c>AudioManager.OnAudioFocusChangeListener</c> focus changes.</summary>
public enum AudioFocusChange : byte
{
    /// <summary>Unrecognized code.</summary>
    Unknown = 0,

    /// <summary><c>AUDIOFOCUS_GAIN</c> (1).</summary>
    Gain = 1,

    /// <summary><c>AUDIOFOCUS_LOSS</c> (−1): another app took focus indefinitely.</summary>
    Loss = 2,

    /// <summary><c>AUDIOFOCUS_LOSS_TRANSIENT</c> (−2): a short interruption (call, navigation prompt).</summary>
    LossTransient = 3,

    /// <summary><c>AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK</c> (−3): keep playing at a lower volume.</summary>
    LossTransientCanDuck = 4,
}

/// <summary>Pure mapping of Android audio-focus codes (covered under <c>net11.0</c>).</summary>
public static class AudioFocusCodes
{
    /// <summary><c>AudioManager.AUDIOFOCUS_GAIN</c>.</summary>
    public const int Gain = 1;

    /// <summary><c>AudioManager.AUDIOFOCUS_LOSS</c>.</summary>
    public const int Loss = -1;

    /// <summary><c>AudioManager.AUDIOFOCUS_LOSS_TRANSIENT</c>.</summary>
    public const int LossTransient = -2;

    /// <summary><c>AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK</c>.</summary>
    public const int LossTransientCanDuck = -3;

    /// <summary>Maps an Android focus-change code.</summary>
    public static AudioFocusChange Map(int code) => code switch
    {
        Gain => AudioFocusChange.Gain,
        Loss => AudioFocusChange.Loss,
        LossTransient => AudioFocusChange.LossTransient,
        LossTransientCanDuck => AudioFocusChange.LossTransientCanDuck,
        _ => AudioFocusChange.Unknown,
    };

    /// <summary>Expresses a focus change as the cross-platform <see cref="AudioInterruption"/> raised by <see cref="IAudioSession.Interrupted"/>.</summary>
    public static bool TryToInterruption(AudioFocusChange change, out AudioInterruption interruption)
    {
        switch (change)
        {
            case AudioFocusChange.Gain:
                interruption = new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: true);
                return true;
            case AudioFocusChange.Loss:
            case AudioFocusChange.LossTransient:
                interruption = new AudioInterruption(AudioInterruptionKind.Began);
                return true;
            case AudioFocusChange.LossTransientCanDuck:
                interruption = new AudioInterruption(AudioInterruptionKind.Duck);
                return true;
            default:
                interruption = default;
                return false;
        }
    }
}

/// <summary>
/// Pure interruption / audio-focus / route policy applied to each player by the adapters:
/// pauses on <see cref="AudioInterruptionKind.Began"/>, permanent focus loss and <see cref="AudioRouteChangeReason.OldDeviceUnavailable"/>;
/// resumes only when the OS says <c>ShouldResume</c> <b>and</b> this policy paused a playing player.
/// </summary>
public sealed class AudioFocusPolicy
{
    /// <summary>Volume multiplier applied by <see cref="AudioFocusAction.Duck"/>.</summary>
    public const float DuckFactor = 0.2f;

    private bool _resumeOnEnd;
    private bool _playbackIntended;
    private bool _ducked;
    private float _preDuckVolume = -1f;

    /// <summary><c>true</c> while a resume is armed (the policy paused a playing player for a transient interruption).</summary>
    public bool ResumeArmed => _resumeOnEnd;

    /// <summary><c>true</c> while the volume is ducked.</summary>
    public bool IsDucked => _ducked;

    /// <summary>
    /// <c>true</c> while the player was last seen playing or buffering and no explicit pause/stop (<see cref="Reset"/>) or
    /// terminal state has happened since. An OS-initiated pause (iOS pauses <c>AVPlayer</c> itself and its KVO can arrive
    /// before the session's interruption-began notification) keeps it set, so the resume is armed regardless of order.
    /// </summary>
    public bool PlaybackIntended => _playbackIntended;

    /// <summary>
    /// Adapters report every player state change here (state reported by the platform, not by an explicit app call).
    /// <see cref="AudioPlayerState.Playing"/>/<see cref="AudioPlayerState.Buffering"/> set <see cref="PlaybackIntended"/>;
    /// <see cref="AudioPlayerState.Paused"/> keeps it (it may be OS-initiated); any other state clears it.
    /// </summary>
    public void ObserveState(AudioPlayerState state)
    {
        switch (state)
        {
            case AudioPlayerState.Playing:
            case AudioPlayerState.Buffering:
                _playbackIntended = true;
                break;
            case AudioPlayerState.Paused:
                break;
            default:
                _playbackIntended = false;
                break;
        }
    }

    /// <summary>
    /// Decides the action for an interruption given whether the player is currently playing. A player the OS already
    /// paused for this interruption (<see cref="PlaybackIntended"/>) counts as playing, so its resume is still armed.
    /// </summary>
    public AudioFocusAction OnInterruption(in AudioInterruption interruption, bool isPlaying)
    {
        if (interruption.Kind == AudioInterruptionKind.Began)
        {
            isPlaying |= _playbackIntended;
        }

        switch (interruption.Kind)
        {
            case AudioInterruptionKind.Began:
                if (interruption.WasSuspended)
                {
                    return AudioFocusAction.None;
                }

                _resumeOnEnd = isPlaying;
                return isPlaying ? AudioFocusAction.Pause : AudioFocusAction.None;
            case AudioInterruptionKind.Ended:
                bool resume = interruption.ShouldResume && _resumeOnEnd;
                _resumeOnEnd = false;
                _playbackIntended = false; // a resumed player reports Playing again and re-arms it
                if (_ducked)
                {
                    _ducked = false;
                    return resume ? AudioFocusAction.Resume : AudioFocusAction.Unduck;
                }

                return resume ? AudioFocusAction.Resume : AudioFocusAction.None;
            case AudioInterruptionKind.Duck:
                if (!isPlaying || _ducked)
                {
                    return AudioFocusAction.None;
                }

                _ducked = true;
                return AudioFocusAction.Duck;
            default:
                return AudioFocusAction.None;
        }
    }

    /// <summary>Decides the action for an Android focus change (a permanent <see cref="AudioFocusChange.Loss"/> never resumes).</summary>
    public AudioFocusAction OnFocusChange(AudioFocusChange change, bool isPlaying)
    {
        if (!AudioFocusCodes.TryToInterruption(change, out AudioInterruption interruption))
        {
            return AudioFocusAction.None;
        }

        AudioFocusAction action = OnInterruption(in interruption, isPlaying);
        if (change == AudioFocusChange.Loss)
        {
            _resumeOnEnd = false;
        }

        return action;
    }

    /// <summary>Decides the action for a route change: unplugging the active output pauses and disarms any resume.</summary>
    public AudioFocusAction OnRouteChange(in AudioRouteChange change, bool isPlaying)
    {
        if (change.Reason != AudioRouteChangeReason.OldDeviceUnavailable)
        {
            return AudioFocusAction.None;
        }

        _resumeOnEnd = false;
        _playbackIntended = false;
        return isPlaying ? AudioFocusAction.Pause : AudioFocusAction.None;
    }

    /// <summary>Clears an armed resume and the playback intent (players call this when the user pauses or stops explicitly).</summary>
    public void Reset()
    {
        _resumeOnEnd = false;
        _playbackIntended = false;
    }

    /// <summary>
    /// Applies <paramref name="action"/> to <paramref name="player"/>: pause (keeping the armed resume even though the player's
    /// own <see cref="IAudioPlayer.Pause"/> calls <see cref="Reset"/>), resume, or duck to 20 % / restore the volume.
    /// </summary>
    public void Apply(IAudioPlayer player, AudioFocusAction action)
    {
        ArgumentNullException.ThrowIfNull(player);
        switch (action)
        {
            case AudioFocusAction.Pause:
                bool armed = _resumeOnEnd;
                player.Pause();
                _resumeOnEnd = armed;
                break;
            case AudioFocusAction.Resume:
                RestoreVolume(player);
                player.Play();
                break;
            case AudioFocusAction.Duck:
                _preDuckVolume = player.Volume;
                player.Volume = _preDuckVolume * DuckFactor;
                break;
            case AudioFocusAction.Unduck:
                RestoreVolume(player);
                break;
        }
    }

    private void RestoreVolume(IAudioPlayer player)
    {
        if (_preDuckVolume >= 0f)
        {
            player.Volume = _preDuckVolume;
            _preDuckVolume = -1f;
        }
    }
}
