using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Audio;

/// <summary>
/// Simulated microphone. Uses the real <see cref="MicrophonePermissionGate"/>, <see cref="MicrophoneArbiter"/> and
/// <see cref="AudioCaptureDispatcher"/>; PCM is injected with <see cref="PumpCaptureBuffer"/> / <see cref="PumpSine"/>.
/// </summary>
public sealed class InMemoryAudioCapture : IAudioCapture
{
    private readonly InMemoryAudioService _owner;
    private IAudioCaptureSink? _sink;
    private AudioCaptureOptions _options;
    private byte[] _scratch = [];
    private long _sequence;
    private int _micHeld;

    internal InMemoryAudioCapture(InMemoryAudioService owner) => _owner = owner;

    /// <inheritdoc />
    public AudioCaptureState State { get; private set; }

    /// <inheritdoc />
    public AudioLevelMeter Level { get; } = new();

    /// <summary>Microphone arbiter (default <see cref="MicrophoneArbiter.Shared"/>; tests inject their own).</summary>
    public MicrophoneArbiter Arbiter { get; set; } = MicrophoneArbiter.Shared;

    /// <summary>Bridge permission service consulted first (see <see cref="MicrophonePermissionGate"/>).</summary>
    public IPermissions? Permissions { get; set; }

    /// <summary>Result of the simulated native prompt (<c>true</c> = deny).</summary>
    public bool DenyPermission { get; set; }

    /// <summary>Simulates a host with no microphone.</summary>
    public bool SimulateUnavailable { get; set; }

    /// <summary>Times the native permission fallback was used.</summary>
    public int NativeFallbackCalls { get; private set; }

    /// <summary>Normalized options of the running stream.</summary>
    public AudioCaptureOptions ActiveOptions => _options;

    /// <inheritdoc />
    public event Action<AudioCaptureState>? StateChanged;

    /// <inheritdoc />
    public async ValueTask<AudioCaptureStatus> StartStreamAsync(AudioCaptureOptions options, IAudioCaptureSink sink, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (State is AudioCaptureState.Streaming or AudioCaptureState.Starting)
        {
            return AudioCaptureStatus.Busy;
        }

        if (SimulateUnavailable)
        {
            return AudioCaptureStatus.Unavailable;
        }

        SetState(AudioCaptureState.Starting);
        bool granted;
        try
        {
            granted = await MicrophonePermissionGate.EnsureAsync(Permissions, NativePromptAsync, ct).ConfigureAwait(true);
        }
        catch
        {
            // Cancelled or a throwing permission service: never leave the capture wedged in Starting.
            SetState(AudioCaptureState.Idle);
            throw;
        }

        if (!granted)
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.PermissionDenied;
        }

        if (!Arbiter.TryAcquire(MicrophoneClient.AudioCapture))
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.Busy;
        }

        _ = Interlocked.Exchange(ref _micHeld, 1);
        _options = options.Normalize();
        _sink = sink;
        _sequence = 0;
        SetState(AudioCaptureState.Streaming);
        return AudioCaptureStatus.Started;
    }

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct = default)
    {
        if (State is AudioCaptureState.Streaming or AudioCaptureState.Failed)
        {
            _sink = null;
            ReleaseMicrophone();
            Level.Reset();
            SetState(AudioCaptureState.Idle);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Delivers raw interleaved PCM (sized to whole frames) to the sink while streaming.</summary>
    public bool PumpCaptureBuffer(ReadOnlySpan<byte> interleavedPcm)
    {
        if (State != AudioCaptureState.Streaming)
        {
            return false;
        }

        int frameBytes = _options.Channels * AudioCaptureOptions.BytesPerSample(_options.Format);
        var info = new AudioBufferInfo(interleavedPcm.Length / frameBytes, _options.Channels, _options.SampleRate, _options.Format, _owner.NowMs * 1_000_000, ++_sequence);
        return AudioCaptureDispatcher.Dispatch(_sink, Level, interleavedPcm, in info);
    }

    /// <summary>Synthesizes and delivers one buffer of a sine wave (amplitude 0–1) at the stream format.</summary>
    public bool PumpSine(double frequencyHz, float amplitude, int frames)
    {
        if (State != AudioCaptureState.Streaming || frames <= 0)
        {
            return false;
        }

        int channels = _options.Channels;
        int bytes = frames * channels * AudioCaptureOptions.BytesPerSample(_options.Format);
        if (_scratch.Length < bytes)
        {
            _scratch = new byte[bytes];
        }

        Span<byte> buffer = _scratch.AsSpan(0, bytes);
        double step = 2 * Math.PI * frequencyHz / _options.SampleRate;
        if (_options.Format == AudioSampleFormat.Float32)
        {
            Span<float> samples = MemoryMarshal.Cast<byte, float>(buffer);
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = amplitude * (float)Math.Sin(step * (i / channels));
            }
        }
        else
        {
            Span<short> samples = MemoryMarshal.Cast<byte, short>(buffer);
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (short)Math.Round(amplitude * 32767 * Math.Sin(step * (i / channels)));
            }
        }

        return PumpCaptureBuffer(buffer);
    }

    /// <summary>Simulates the engine failing (route loss, media-services reset): releases the microphone.</summary>
    public void SimulateFailure()
    {
        if (State != AudioCaptureState.Streaming)
        {
            return;
        }

        _sink = null;
        ReleaseMicrophone();
        SetState(AudioCaptureState.Failed);
    }

    // The arbiter is keyed by client kind, so only release what this instance acquired: a stop after a failure
    // must never free a microphone another capture instance has since taken.
    private void ReleaseMicrophone()
    {
        if (Interlocked.Exchange(ref _micHeld, 0) != 0)
        {
            _ = Arbiter.Release(MicrophoneClient.AudioCapture);
        }
    }

    private ValueTask<bool> NativePromptAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        NativeFallbackCalls++;
        return ValueTask.FromResult(!DenyPermission);
    }

    private void SetState(AudioCaptureState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        StateChanged?.Invoke(state);
    }
}
