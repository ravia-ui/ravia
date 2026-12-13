namespace Ravia.Bridge;

/// <summary>Identifies which Ravia media package currently owns the device microphone.</summary>
public enum MicrophoneClient : byte
{
    /// <summary>The microphone is free.</summary>
    None = 0,

    /// <summary><c>Ravia.Audio</c> PCM microphone capture.</summary>
    AudioCapture = 1,

    /// <summary><c>Ravia.Camera</c> video recording with an audio track.</summary>
    CameraRecording = 2,
}

/// <summary>
/// Lock-free, allocation-free first-owner-wins arbiter for the single device microphone shared by
/// <c>Ravia.Audio</c> capture and <c>Ravia.Camera</c> video recording with audio.
/// </summary>
/// <remarks>
/// The arbiter never preempts: a second client gets a "busy" result (<c>AudioCaptureStatus.Busy</c> /
/// <c>CameraCaptureStatus.MicrophoneBusy</c>) until the owner calls <see cref="Release"/>. Camera recording
/// without audio never acquires the microphone.
/// </remarks>
public sealed class MicrophoneArbiter
{
    private int _owner;

    /// <summary>Process-wide arbiter used by the platform media adapters.</summary>
    public static MicrophoneArbiter Shared { get; } = new();

    /// <summary>Current owner, or <see cref="MicrophoneClient.None"/> when the microphone is free.</summary>
    public MicrophoneClient Owner => (MicrophoneClient)Volatile.Read(ref _owner);

    /// <summary>
    /// Attempts to take ownership for <paramref name="client"/>. Returns <c>true</c> only when the microphone was free.
    /// Ownership is exclusive, not re-entrant: a second acquire by the same client kind (for example a second camera
    /// session) returns <c>false</c>, so one owner's <see cref="Release"/> can never free a microphone another instance
    /// still uses. Callers release only what their own successful acquire took.
    /// </summary>
    public bool TryAcquire(MicrophoneClient client) =>
        client != MicrophoneClient.None &&
        Interlocked.CompareExchange(ref _owner, (int)client, (int)MicrophoneClient.None) == (int)MicrophoneClient.None;

    /// <summary>
    /// Releases ownership when <paramref name="client"/> is the current owner. Returns <c>false</c> (and changes
    /// nothing) for any other client, so a non-owner can never free the microphone.
    /// </summary>
    public bool Release(MicrophoneClient client) =>
        client != MicrophoneClient.None &&
        Interlocked.CompareExchange(ref _owner, (int)MicrophoneClient.None, (int)client) == (int)client;
}
