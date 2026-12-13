using System.Diagnostics.CodeAnalysis;
using Android;
using Android.Content.PM;
using Android.Media;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Audio.Android;

/// <summary>
/// Microphone PCM capture over <c>AudioRecord</c> (<c>MediaRecorder.AudioSource.Mic</c>) on a dedicated
/// <c>THREAD_PRIORITY_URGENT_AUDIO</c> thread. Reads go into one direct <c>ByteBuffer</c> whose native address is cached at
/// start, so each buffer is dispatched as a span over native memory with no managed copy (0 B per buffer).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidAudioCapture : IAudioCapture, IDisposable
{
    // AudioRecord.READ_BLOCKING (bound as a plain int in Mono.Android).
    private const int ReadBlocking = 0;

    private static readonly double NanosecondsPerTick = 1_000_000_000.0 / System.Diagnostics.Stopwatch.Frequency;

    private readonly AndroidAudioService _owner;
    private AudioRecord? _record;
    private Java.Nio.ByteBuffer? _buffer;
    private Thread? _thread;
    private AudioCaptureOptions _options;
    private CaptureRun? _run;

    public AndroidAudioCapture(AndroidAudioService owner) => _owner = owner;

    public event Action<AudioCaptureState>? StateChanged;

    public AudioCaptureState State { get; private set; }

    public AudioLevelMeter Level { get; } = new();

    public async ValueTask<AudioCaptureStatus> StartStreamAsync(AudioCaptureOptions options, IAudioCaptureSink sink, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (State is AudioCaptureState.Streaming or AudioCaptureState.Starting)
        {
            return AudioCaptureStatus.Busy;
        }

        _owner.MainThread.CaptureCurrentContext();
        SetState(AudioCaptureState.Starting);
        bool granted;
        try
        {
            granted = await MicrophonePermissionGate.EnsureAsync(_owner.Permissions, RequestRecordAudioAsync, ct).ConfigureAwait(true);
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

        if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.AudioCapture))
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.Busy;
        }

        try
        {
            _options = options.Normalize();
            AudioCaptureStatus status = OpenRecord();
            if (status != AudioCaptureStatus.Started)
            {
                _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
                SetState(AudioCaptureState.Idle);
                return status;
            }

            Level.Reset();

            // The read thread only touches its own run (record, buffer, options, sink, failure callback): a slow or
            // orphaned thread from an earlier stream can never feed or stop a newer one.
            var run = new CaptureRun(_record!, _buffer!, _options, sink);
            run.Failure = () => OnFailure(run);
            _run = run;
            _thread = new Thread(ReadLoop) { IsBackground = true, Name = "Ravia.Audio.Capture" };
            _thread.Start(run);
        }
        catch
        {
            _run?.Active = false;
            _run = null;
            _thread = null;
            ReleaseRecord();
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
            SetState(AudioCaptureState.Idle);
            throw;
        }

        SetState(AudioCaptureState.Streaming);
        return AudioCaptureStatus.Started;
    }

    public ValueTask StopAsync(CancellationToken ct = default)
    {
        StopCore(AudioCaptureState.Idle);
        return ValueTask.CompletedTask;
    }

    public void Dispose() => StopCore(AudioCaptureState.Idle);

    private AudioCaptureStatus OpenRecord()
    {
        Encoding encoding = _options.Format == AudioSampleFormat.Float32 ? Encoding.PcmFloat : Encoding.Pcm16bit;
        ChannelIn channelMask = _options.Channels == 2 ? ChannelIn.Stereo : ChannelIn.Mono;
        int minBytes = AudioRecord.GetMinBufferSize(_options.SampleRate, channelMask, encoding);
        if (minBytes <= 0)
        {
            return AudioCaptureStatus.Unavailable;
        }

        int chunkBytes = _options.BufferFrames * _options.Channels * AudioCaptureOptions.BytesPerSample(_options.Format);
        try
        {
            using AudioFormat format = new AudioFormat.Builder()
                .SetSampleRate(_options.SampleRate)!
                .SetEncoding(encoding)!
                .SetChannelMask((ChannelOut)(int)channelMask)!
                .Build()!;
            _record = new AudioRecord.Builder()
                .SetAudioSource(AudioSource.Mic)!
                .SetAudioFormat(format)!
                .SetBufferSizeInBytes(Math.Max(minBytes, chunkBytes * 2))!
                .Build()!;
        }
        catch (Java.Lang.Exception)
        {
            return AudioCaptureStatus.Unavailable;
        }

        if (_record.State != global::Android.Media.State.Initialized)
        {
            ReleaseRecord();
            return AudioCaptureStatus.Unavailable;
        }

        _buffer = Java.Nio.ByteBuffer.AllocateDirect(chunkBytes);
        try
        {
            _record.StartRecording();
        }
        catch (Java.Lang.IllegalStateException)
        {
            ReleaseRecord();
            return AudioCaptureStatus.Failed;
        }

        return AudioCaptureStatus.Started;
    }

    private void ReadLoop(object? state)
    {
        var run = (CaptureRun)state!;
        try
        {
            ReadLoopCore(run);
        }
        catch (System.Exception)
        {
            // A Java exception escaping a managed thread is fatal; report it as a capture failure instead.
            if (run.Active && run.Failure is { } failure)
            {
                _ = _owner.MainThread.Post(failure);
            }
        }
        finally
        {
            // L2: StopCore gave up waiting (Join timeout) — this thread owns the record/buffer now.
            if (run.MarkExited())
            {
                run.Release();
            }
        }
    }

    private unsafe void ReadLoopCore(CaptureRun run)
    {
        AudioRecord record = run.Record;
        Java.Nio.ByteBuffer buffer = run.Buffer;
        global::Android.OS.Process.SetThreadPriority(global::Android.OS.ThreadPriority.UrgentAudio);

        // The direct buffer's native address is stable for its lifetime: resolve it once.
        byte* address = (byte*)buffer.GetDirectBufferAddress();
        int capacity = buffer.Capacity();
        AudioCaptureOptions options = run.Options;
        int frameBytes = options.Channels * AudioCaptureOptions.BytesPerSample(options.Format);
        int rate = record.SampleRate;
        long sequence = 0;
        while (run.Active)
        {
            int read = record.Read(buffer, capacity, ReadBlocking);
            if (read < 0)
            {
                if (run.Active && run.Failure is { } failure)
                {
                    _ = _owner.MainThread.Post(failure);
                }

                return;
            }

            IAudioCaptureSink? sink = run.Sink;
            if (read == 0 || sink is null)
            {
                continue;
            }

            _ = AudioCaptureDispatcher.Dispatch(
                sink,
                Level,
                address,
                read / frameBytes,
                options.Channels,
                rate,
                options.Format,
                (long)(System.Diagnostics.Stopwatch.GetTimestamp() * NanosecondsPerTick),
                ++sequence);
        }
    }

    private void StopCore(AudioCaptureState next)
    {
        bool wasActive = _record is not null;
        CaptureRun? run = _run;
        run?.Active = false;
        run?.Sink = null;
        try
        {
            _record?.Stop();
        }
        catch (Java.Lang.IllegalStateException)
        {
            // Already stopped by the OS.
        }

        Thread? thread = _thread;
        _thread = null;
        _run = null;
        bool threadOwnsRecord = false;
        if (thread is not null && thread != Thread.CurrentThread && !thread.Join(500) && run is not null)
        {
            // The read thread is still inside AudioRecord.read: releasing now would free the buffer under it.
            threadOwnsRecord = run.TryOrphan();
        }

        if (threadOwnsRecord)
        {
            _record = null;
            _buffer = null;
        }
        else
        {
            ReleaseRecord();
        }

        if (wasActive)
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
            SetState(next);
        }
    }

    private void ReleaseRecord()
    {
        _record?.Release();
        _record?.Dispose();
        _record = null;
        _buffer?.Dispose();
        _buffer = null;
    }

    private void OnFailure(CaptureRun run)
    {
        // A failure posted by an earlier run (already stopped, possibly replaced) must not stop the current stream.
        if (State == AudioCaptureState.Streaming && ReferenceEquals(_run, run))
        {
            StopCore(AudioCaptureState.Failed);
        }
    }

    private async ValueTask<bool> RequestRecordAudioAsync(CancellationToken ct)
    {
        IAndroidHostHooks? hooks = _owner.Hooks;
        global::Android.App.Activity? activity = hooks?.CurrentActivity;
        if (hooks is null || activity is null)
        {
            return false;
        }

        if (activity.CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted)
        {
            return true;
        }

        AndroidPermissionResult result = await hooks.RequestPermissionsAsync([Manifest.Permission.RecordAudio], ct).ConfigureAwait(true);
        return result.AllGranted;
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

    /// <summary>Per-stream record/buffer pair with an exit handshake so a slow read thread can release them itself (L2).</summary>
    private sealed class CaptureRun(AudioRecord record, Java.Nio.ByteBuffer buffer, AudioCaptureOptions options, IAudioCaptureSink sink)
    {
        private const int Running = 0;
        private const int Exited = 1;
        private const int Orphaned = 2;
        private int _state;

        private volatile bool _active = true;
        private volatile IAudioCaptureSink? _sink = sink;

        public AudioRecord Record { get; } = record;

        public AudioCaptureOptions Options { get; } = options;

        /// <summary>Cleared by <c>StopCore</c> so a still-blocked read never dispatches after stop.</summary>
        public IAudioCaptureSink? Sink
        {
            get => _sink;
            set => _sink = value;
        }

        /// <summary>Posted to the main thread on a read failure; carries this run so a stale post is ignored.</summary>
        public Action? Failure { get; set; }

        /// <summary>Cleared by <c>StopCore</c>; the read loop exits on its next iteration.</summary>
        public bool Active
        {
            get => _active;
            set => _active = value;
        }

        public Java.Nio.ByteBuffer Buffer { get; } = buffer;

        /// <summary>Read thread exiting: returns <c>true</c> when the stopper already orphaned the run to this thread.</summary>
        public bool MarkExited() => Interlocked.Exchange(ref _state, Exited) == Orphaned;

        /// <summary>Stopper timed out: returns <c>true</c> when the thread is still running and will release on exit.</summary>
        public bool TryOrphan() => Interlocked.CompareExchange(ref _state, Orphaned, Running) == Running;

        public void Release()
        {
            Record.Release();
            Record.Dispose();
            Buffer.Dispose();
        }
    }
}
