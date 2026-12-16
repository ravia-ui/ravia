using System.Globalization;
using Ravia.Bridge;

namespace Ravia.Audio.Web;

/// <summary>
/// Browser <see cref="IAudioCapture"/> over <c>navigator.mediaDevices.getUserMedia</c> and static CSP-safe
/// <c>AudioWorklet</c> PCM capture, reusing <see cref="MicrophonePermissionGate"/>,
/// <see cref="MicrophoneArbiter.Shared"/>, <see cref="AudioCaptureDispatcher"/>, and <see cref="AudioLevelMeter"/>.
/// Pulls PCM bytes via <c>MemoryView</c> into a single pre-allocated staging buffer for <c>0 B</c> steady-state GC.
/// </summary>
public sealed class BrowserAudioCapture : IAudioCapture, IDisposable
{
    private static readonly Func<CancellationToken, ValueTask<bool>> s_browserGetUserMediaHandlesPrompt =
        static _ => ValueTask.FromResult(true);

    private readonly IWebAudioInterop _interop;
    private readonly IPermissions? _permissions;
    private readonly AudioLevelMeter _level = new();
    private byte[] _pcmStagingBuffer = [];
    private IAudioCaptureSink? _sink;
    private AudioCaptureOptions _activeOptions;
    private AudioCaptureState _state = AudioCaptureState.Idle;
    private long _sequence;
    private bool _ownsArbiter;
    private bool _disposed;

    internal BrowserAudioCapture(IWebAudioInterop interop, IPermissions? permissions)
    {
        _interop = interop;
        _permissions = permissions;
    }

    /// <inheritdoc />
    public AudioCaptureState State => _state;

    /// <inheritdoc />
    public AudioLevelMeter Level => _level;

    /// <inheritdoc />
    public event Action<AudioCaptureState>? StateChanged;

    /// <inheritdoc />
    public async ValueTask<AudioCaptureStatus> StartStreamAsync(
        AudioCaptureOptions options,
        IAudioCaptureSink sink,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_interop.IsSupported)
        {
            return AudioCaptureStatus.Unavailable;
        }

        if (_state is AudioCaptureState.Starting or AudioCaptureState.Streaming)
        {
            return AudioCaptureStatus.Busy;
        }

        SetState(AudioCaptureState.Starting);

        bool granted;
        try
        {
            granted = await MicrophonePermissionGate.EnsureAsync(
                _permissions,
                s_browserGetUserMediaHandlesPrompt,
                ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && _state == AudioCaptureState.Starting)
            {
                SetState(AudioCaptureState.Idle);
            }

            throw;
        }
        catch
        {
            if (!_disposed && _state == AudioCaptureState.Starting)
            {
                SetState(AudioCaptureState.Failed);
            }

            throw;
        }

        if (_disposed || _state != AudioCaptureState.Starting)
        {
            return AudioCaptureStatus.Failed;
        }

        if (!granted)
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.PermissionDenied;
        }

        if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.AudioCapture))
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.Busy;
        }

        _ownsArbiter = true;
        AudioCaptureOptions norm = options.Normalize();
        int requiredBytes = norm.BufferFrames * norm.Channels * AudioCaptureOptions.BytesPerSample(norm.Format);
        if (_pcmStagingBuffer.Length < requiredBytes)
        {
            _pcmStagingBuffer = new byte[requiredBytes];
        }

        try
        {
            string raw = await _interop.StartMicCaptureAsync(
                norm.SampleRate,
                norm.Channels,
                (int)norm.Format,
                norm.BufferFrames,
                ct).ConfigureAwait(true);

            if (_disposed || _state != AudioCaptureState.Starting)
            {
                _interop.StopMicCapture();
                ReleaseArbiter();
                return AudioCaptureStatus.Failed;
            }

            if (!TryParseStartReply(raw, out AudioCaptureStatus status, out int actualSampleRate, out int actualChannels))
            {
                ReleaseArbiter();
                SetState(AudioCaptureState.Failed);
                return AudioCaptureStatus.Failed;
            }

            if (status != AudioCaptureStatus.Started)
            {
                ReleaseArbiter();
                SetState(status == AudioCaptureStatus.Failed ? AudioCaptureState.Failed : AudioCaptureState.Idle);
                return status;
            }

            _activeOptions = norm with
            {
                SampleRate = actualSampleRate > 0 ? actualSampleRate : norm.SampleRate,
                Channels = actualChannels == 2 ? 2 : 1,
            };
            int actualBytes = _activeOptions.BufferFrames * _activeOptions.Channels * AudioCaptureOptions.BytesPerSample(_activeOptions.Format);
            if (_pcmStagingBuffer.Length < actualBytes)
            {
                _pcmStagingBuffer = new byte[actualBytes];
            }

            _sink = sink;
            _sequence = 0;
            _level.Reset();
            SetState(AudioCaptureState.Streaming);
            return AudioCaptureStatus.Started;
        }
        catch (OperationCanceledException)
        {
            _interop.StopMicCapture();
            ReleaseArbiter();
            if (!_disposed)
            {
                SetState(AudioCaptureState.Idle);
            }

            throw;
        }
        catch
        {
            _interop.StopMicCapture();
            ReleaseArbiter();
            if (!_disposed)
            {
                SetState(AudioCaptureState.Failed);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        StopInternal();
        return ValueTask.CompletedTask;
    }

    internal void OnMicPcmReady(int frameCount, int sampleRate, int channels)
    {
        if (_disposed || _state != AudioCaptureState.Streaming || frameCount <= 0)
        {
            return;
        }

        int ch = channels == 2 ? 2 : 1;
        int sr = sampleRate > 0 ? sampleRate : _activeOptions.SampleRate;
        int expectedBytes = frameCount * ch * AudioCaptureOptions.BytesPerSample(_activeOptions.Format);
        if (expectedBytes <= 0 || expectedBytes > _pcmStagingBuffer.Length)
        {
            return;
        }

        int read = _interop.ReadMicPcm(_pcmStagingBuffer.AsSpan(0, expectedBytes));
        if (read < expectedBytes)
        {
            return;
        }

        long seq = Interlocked.Increment(ref _sequence);
        long timestampNs = _interop.NowMilliseconds * 1_000_000L;
        var info = new AudioBufferInfo(frameCount, ch, sr, _activeOptions.Format, timestampNs, seq);
        _ = AudioCaptureDispatcher.Dispatch(_sink, _level, _pcmStagingBuffer.AsSpan(0, expectedBytes), in info);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopInternal();
    }

    private void StopInternal()
    {
        _sink = null;
        _interop.StopMicCapture();
        ReleaseArbiter();
        _level.Reset();
        if (_state != AudioCaptureState.Idle)
        {
            SetState(AudioCaptureState.Idle);
        }
    }

    private void ReleaseArbiter()
    {
        if (_ownsArbiter)
        {
            _ownsArbiter = false;
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
        }
    }

    private void SetState(AudioCaptureState next)
    {
        if (_state == next)
        {
            return;
        }

        _state = next;
        StateChanged?.Invoke(next);
    }

    private static bool TryParseStartReply(
        string? raw,
        out AudioCaptureStatus status,
        out int sampleRate,
        out int channels)
    {
        status = AudioCaptureStatus.Failed;
        sampleRate = 0;
        channels = 0;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        int p1 = raw.IndexOf('|');
        if (p1 <= 0)
        {
            return false;
        }

        int p2 = raw.IndexOf('|', p1 + 1);
        if (p2 <= p1)
        {
            return false;
        }

        if (!int.TryParse(raw.AsSpan(0, p1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code) ||
            !int.TryParse(raw.AsSpan(p1 + 1, p2 - p1 - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out sampleRate) ||
            !int.TryParse(raw.AsSpan(p2 + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out channels))
        {
            return false;
        }

        status = code switch
        {
            0 => AudioCaptureStatus.Started,
            1 => AudioCaptureStatus.PermissionDenied,
            2 => AudioCaptureStatus.Unavailable,
            3 => AudioCaptureStatus.Busy,
            _ => AudioCaptureStatus.Failed,
        };
        return true;
    }
}
