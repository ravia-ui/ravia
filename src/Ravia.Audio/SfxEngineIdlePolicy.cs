namespace Ravia.Audio;

/// <summary>
/// Pure lazy-start / idle-stop rule for the Apple sound-effect <c>AVAudioEngine</c> (mirrored by
/// <c>SoundEffectsEngine.swift</c> and the InMemory fake): the engine starts on the first play, a one-shot stop is armed
/// <see cref="IdleTimeout"/> after the last voice finishes (no polling), any play before the deadline cancels it, and a
/// hardware configuration change restarts the engine only when it was running.
/// </summary>
public sealed class SfxEngineIdlePolicy
{
    /// <summary>Default idle timeout (2 s).</summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(2);

    private long _deadlineMs = -1;

    /// <summary>Creates the policy.</summary>
    public SfxEngineIdlePolicy(TimeSpan idleTimeout = default) =>
        IdleTimeout = idleTimeout <= TimeSpan.Zero ? DefaultIdleTimeout : idleTimeout;

    /// <summary>Idle time after the last voice before the engine stops.</summary>
    public TimeSpan IdleTimeout { get; }

    /// <summary><c>true</c> while the engine should be running.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Armed stop deadline in milliseconds, or <c>-1</c> when none is armed.</summary>
    public long StopDeadlineMs => _deadlineMs;

    /// <summary>A play request: returns <c>true</c> when the engine must be started. Always cancels an armed stop.</summary>
    public bool OnPlay(long nowMs)
    {
        _ = nowMs;
        _deadlineMs = -1;
        if (IsRunning)
        {
            return false;
        }

        IsRunning = true;
        return true;
    }

    /// <summary>
    /// A voice finished with <paramref name="activeVoices"/> still playing. Returns the stop deadline to arm (one-shot) when
    /// the engine just became idle, or <c>-1</c>.
    /// </summary>
    public long OnVoiceFinished(int activeVoices, long nowMs)
    {
        if (!IsRunning || activeVoices > 0)
        {
            return -1;
        }

        _deadlineMs = nowMs + (long)IdleTimeout.TotalMilliseconds;
        return _deadlineMs;
    }

    /// <summary>The armed deadline fired: returns <c>true</c> when the engine must be stopped now.</summary>
    public bool OnIdleDeadline(int activeVoices, long nowMs)
    {
        if (!IsRunning || activeVoices > 0 || _deadlineMs < 0 || nowMs < _deadlineMs)
        {
            return false;
        }

        _deadlineMs = -1;
        IsRunning = false;
        return true;
    }

    /// <summary>
    /// The OS stopped the engine for a configuration change (route / sample rate): returns <c>true</c> when it must be
    /// restarted, i.e. only when it was running. An idle engine stays stopped until the next play.
    /// </summary>
    public bool OnConfigurationChange(bool wasRunning)
    {
        if (!wasRunning)
        {
            IsRunning = false;
            _deadlineMs = -1;
        }

        return wasRunning;
    }
}
