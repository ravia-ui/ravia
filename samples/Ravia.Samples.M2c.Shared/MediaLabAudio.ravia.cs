using Ravia.Audio;

namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Mobile Media Lab audio section: UI sound effects (polyphony limit), an HTTPS stream (iOS: lock screen / Control Center
/// via Now Playing; Android: paused when the activity stops), and a microphone level meter fed by the 0 B PCM sink with a
/// rate-limited <see cref="AudioUiNotifier"/>.
/// </summary>
public partial class MediaLabAudio
{
    private const string StreamUrl = "https://www.soundhelix.com/examples/mp3/SoundHelix-Song-1.mp3";

    private readonly MeterSink _sink = new();
    private IAudioService _audio = UnsupportedAudioService.Instance;
    private SoundEffectId _tap;
    private SoundEffectId _tick;
    private int _played;
    private int _rejected;
    private IAudioPlayer? _player;
    private NowPlayingBinder? _nowPlaying;
    private bool _playing;
    private float _rate = 1f;
    private bool _micOn;
    private string _sfxStatus = "loading clips…";
    private string _playerStatus = "no stream";
    private string _micStatus = "mic off";
    private string _serviceName = nameof(UnsupportedAudioService);
    private CachedEnumText<AudioOutputPort> _outputText;
    private CachedEnumText<AudioPlayerState> _playerStateText;

    // Every status line is an inline @($"...") in the markup, formatted straight into the frame arena (0 B per frame,
    // including the ~30 Hz meter refreshes); enums go through CachedEnumText and the meter bar is pre-built.
    private string NowPlayingWord => _audio.NowPlaying.IsSupported ? "on" : "unsupported";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _audio = Bridge.TryGetService<IAudioService>(out IAudioService? audio) ? audio : UnsupportedAudioService.Instance;
        _serviceName = _audio.GetType().Name;
        LoadClips();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _nowPlaying?.Dispose();
        _player?.Dispose();
        _sink.Notifier?.Dispose();
        if (_micOn)
        {
            _ = _audio.Microphone.StopAsync();
        }
    }

    private async void LoadClips()
    {
        if (!_audio.IsSupported)
        {
            _sfxStatus = "sound effects unavailable";
            return;
        }

        string dir = Path.Combine(Path.GetTempPath(), "ravia-media-lab-audio");
        SoundEffectLoadResult tap = await _audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(MediaLabClips.Write(dir, "tap.wav", 1200, 45)));
        SoundEffectLoadResult tick = await _audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(MediaLabClips.Write(dir, "tick.wav", 2400, 18)));
        _tap = tap.Id;
        _tick = tick.Id;
        _sfxStatus = $"tap {tap.Status} · tick {tick.Status}";
        StateHasChanged();
    }

    private void PlayTap() => Count(_audio.SoundEffects.Play(_tap));

    private void PlayTick() => Count(_audio.SoundEffects.Play(_tick, 0.7f, 1.5f));

    private void PlayBurst()
    {
        // 12 overlapping voices against MaxPolyphony = 8: the rest are rejected (RejectNew) without allocating.
        for (int i = 0; i < 12; i++)
        {
            Count(_audio.SoundEffects.Play(_tap, 0.5f, 0.8f + (i * 0.05f)));
        }
    }

    private void Count(bool played)
    {
        if (played)
        {
            _played++;
        }
        else
        {
            _rejected++;
        }

        StateHasChanged();
    }

    private async void OpenStream()
    {
        if (_player is null)
        {
            _player = _audio.CreatePlayer(new AudioPlayerOptions(TimeSpan.FromMilliseconds(500)));
            _player.StateChanged += OnPlayerState;
            _player.PositionChanged += OnPlayerPosition;
            _nowPlaying = new NowPlayingBinder(
                _audio.NowPlaying,
                _player,
                new NowPlayingInfo("SoundHelix Song 1", "SoundHelix", "Ravia Media Lab"),
                RemoteCommands.Transport);
        }

        _playerStatus = "opening…";
        StateHasChanged();
        bool ok = await _player.OpenAsync(AudioMediaSource.FromUri(new Uri(StreamUrl)));
        _playerStatus = ok ? "ready" : $"open failed: {_player.LastError?.Message}";
        if (ok)
        {
            _player.Play();
        }

        StateHasChanged();
    }

    private void TogglePlay()
    {
        if (_player is null)
        {
            return;
        }

        if (_player.State is AudioPlayerState.Playing or AudioPlayerState.Buffering)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }
    }

    private void StopPlayback() => _player?.Stop();

    private void SkipForward()
    {
        if (_player is not null)
        {
            _player.Seek(_player.PositionSeconds + 15);
            _nowPlaying?.Publish();
            StateHasChanged();
        }
    }

    private void ToggleRate()
    {
        _rate = _rate >= 1.5f ? 1f : _rate + 0.25f;
        if (_player is not null)
        {
            _player.Rate = _rate;
            _nowPlaying?.Publish();
        }

        StateHasChanged();
    }

    private void OnPlayerState(AudioPlayerState state)
    {
        _playing = state is AudioPlayerState.Playing or AudioPlayerState.Buffering;
        if (state == AudioPlayerState.Failed)
        {
            _playerStatus = $"error: {_player?.LastError?.Message}";
        }

        StateHasChanged();
    }

    private void OnPlayerPosition(double seconds)
    {
        _ = seconds;
        StateHasChanged();
    }

    private async void ToggleMic()
    {
        if (_micOn)
        {
            await _audio.Microphone.StopAsync();
            _micOn = false;
            _micStatus = "mic off";
            StateHasChanged();
            return;
        }

        _sink.Notifier ??= _audio.CreateUiNotifier(this, static owner => ((MediaLabAudio)owner).StateHasChanged());
        _micStatus = "starting…";
        StateHasChanged();
        AudioCaptureStatus status = await _audio.Microphone.StartStreamAsync(new AudioCaptureOptions(48_000, 1, AudioSampleFormat.Int16, 1024), _sink);
        _micOn = status == AudioCaptureStatus.Started;
        _micStatus = _micOn ? "streaming" : $"mic {status}";
        StateHasChanged();
    }

    /// <summary>Audio-thread sink: meters the buffer (0 B) and asks for at most one UI refresh per 33 ms.</summary>
    private sealed class MeterSink : IAudioCaptureSink
    {
        private long _buffers;

        public AudioLevelMeter Meter { get; } = new();

        public AudioUiNotifier? Notifier { get; set; }

        public long Buffers => Interlocked.Read(ref _buffers);

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            Meter.Update(interleavedPcm, info.Format);
            _ = Interlocked.Increment(ref _buffers);
            _ = Notifier?.Signal();
        }
    }
}

/// <summary>Writes short synthesized 16-bit mono WAV clips so the sample ships no binary assets.</summary>
internal static class MediaLabClips
{
    public static string Write(string directory, string name, double frequencyHz, int milliseconds)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        const int Rate = 48_000;
        int frames = Rate * milliseconds / 1000;
        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + (frames * 2));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 2);
        for (int i = 0; i < frames; i++)
        {
            double envelope = Math.Exp(-6.0 * i / frames);
            w.Write((short)(Math.Sin(2 * Math.PI * frequencyHz * i / Rate) * envelope * 0.6 * short.MaxValue));
        }

        return path;
    }
}
