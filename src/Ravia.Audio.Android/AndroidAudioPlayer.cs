using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Media;
using Android.OS;
using Java.Lang;

namespace Ravia.Audio.Android;

/// <summary>
/// <c>MediaPlayer</c> streaming player (built-in; no Media3/ExoPlayer). <c>PrepareAsync</c> maps to
/// <see cref="AudioPlayerState.Opening"/> → <see cref="AudioPlayerState.Ready"/>; <c>MEDIA_INFO_BUFFERING_START/END</c>
/// (701/702) map to <see cref="AudioPlayerState.Buffering"/>. Position ticks are one cached <see cref="IRunnable"/> posted
/// with <c>Handler.PostDelayed</c> only while playing (<see cref="PlaybackTickGate"/>). Listeners run on the main looper.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidAudioPlayer :
    Java.Lang.Object,
    IAudioPlayer,
    MediaPlayer.IOnPreparedListener,
    MediaPlayer.IOnCompletionListener,
    MediaPlayer.IOnErrorListener,
    MediaPlayer.IOnInfoListener,
    IRunnable
{
    private const int MediaInfoBufferingStart = 701;
    private const int MediaInfoBufferingEnd = 702;

    private readonly AndroidAudioService _owner;
    private readonly Context _context;
    private readonly PlaybackTickGate _ticks;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private MediaPlayer? _player;
    private TaskCompletionSource<bool>? _opening;
    private bool _prepared;
    private bool _playWhenPrepared;
    private float _volume = 1f;
    private float _rate = 1f;
    private bool _loop;

    public AndroidAudioPlayer(AndroidAudioService owner, Context context, in AudioPlayerOptions options)
    {
        _owner = owner;
        _context = context;
        _ticks = new PlaybackTickGate(options.EffectivePositionUpdateInterval);
    }

    public event Action<AudioPlayerState>? StateChanged;

    public event Action<double>? PositionChanged;

    public AudioPlayerState State { get; private set; }

    public double PositionSeconds => _prepared && _player is not null ? _player.CurrentPosition / 1000.0 : 0;

    public double DurationSeconds { get; private set; }

    public AudioPlayerError? LastError { get; private set; }

    public AudioFocusPolicy FocusPolicy { get; } = new();

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = System.Math.Clamp(value, 0f, 1f);
            _player?.SetVolume(_volume, _volume);
        }
    }

    public float Rate
    {
        get => _rate;
        set
        {
            _rate = System.Math.Clamp(value, 0.5f, 2f);
            ApplyRate(State == AudioPlayerState.Playing);
        }
    }

    public bool Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            if (_player is not null)
            {
                _player.Looping = value;
            }
        }
    }

    public ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        _owner.MainThread.CaptureCurrentContext();
        ReleasePlayer();
        _opening?.TrySetResult(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _opening = tcs;
        LastError = null;
        DurationSeconds = 0;
        _prepared = false;
        _playWhenPrepared = false;

        var player = new MediaPlayer();
        using (AudioAttributes attributes = new AudioAttributes.Builder()
            .SetUsage(AudioUsageKind.Media)!
            .SetContentType(AudioContentType.Music)!
            .Build()!)
        {
            player.SetAudioAttributes(attributes);
        }

        player.SetOnPreparedListener(this);
        player.SetOnCompletionListener(this);
        player.SetOnErrorListener(this);
        player.SetOnInfoListener(this);
        player.Looping = _loop;
        player.SetVolume(_volume, _volume);
        try
        {
            if (source.IsLocalFile)
            {
                player.SetDataSource(source.Uri.LocalPath);
            }
            else
            {
                player.SetDataSource(_context, global::Android.Net.Uri.Parse(source.Uri.AbsoluteUri)!);
            }
        }
        catch (Java.Lang.Exception ex)
        {
            player.Release();
            player.Dispose();
            _opening = null;
            Fail(-1, ex.Message ?? "Could not set data source");
            return ValueTask.FromResult(false);
        }

        _player = player;
        SetState(AudioPlayerState.Opening);
        player.PrepareAsync();
        if (ct.CanBeCanceled)
        {
            _ = ct.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetCanceled(), tcs);
        }

        return new ValueTask<bool>(tcs.Task);
    }

    public void Play()
    {
        MediaPlayer? player = _player;
        if (player is null)
        {
            return;
        }

        if (!_prepared)
        {
            _playWhenPrepared = true;
            return;
        }

        _owner.EnsurePlaybackFocus();
        if (State == AudioPlayerState.Ended)
        {
            player.SeekTo(0);
        }

        player.Start();
        ApplyRate(true);
        SetState(AudioPlayerState.Playing);
    }

    public void Pause()
    {
        FocusPolicy.Reset();
        _playWhenPrepared = false;
        if (_player is { } player && _prepared && State is AudioPlayerState.Playing or AudioPlayerState.Buffering)
        {
            player.Pause();
            SetState(AudioPlayerState.Paused);
        }
    }

    public void Stop()
    {
        FocusPolicy.Reset();
        _playWhenPrepared = false;
        if (_player is { } player && _prepared)
        {
            player.Pause();
            player.SeekTo(0);
            SetState(AudioPlayerState.Ready);
        }

        // Explicit stop abandons auto-requested focus; a pause keeps it so a transient loss can still resume.
        _owner.OnPlayerIdle();
    }

    public void Seek(double seconds)
    {
        if (_player is { } player && _prepared)
        {
            player.SeekTo((int)System.Math.Clamp(seconds * 1000.0, 0, int.MaxValue));
        }
    }

    public void OnPrepared(MediaPlayer? mp)
    {
        try
        {
            _prepared = true;
            int duration = mp?.Duration ?? -1;
            DurationSeconds = duration > 0 ? duration / 1000.0 : 0;
            SetState(AudioPlayerState.Ready);
            if (_opening is { } opening)
            {
                _opening = null;
                _ = opening.TrySetResult(true);
            }

            if (_playWhenPrepared)
            {
                _playWhenPrepared = false;
                Play();
            }

            _owner.MainThread.RequestFrame();
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
        }
    }

    public void OnCompletion(MediaPlayer? mp)
    {
        try
        {
            if (!_loop)
            {
                SetState(AudioPlayerState.Ended);
                _owner.OnPlayerIdle();
                _owner.MainThread.RequestFrame();
            }
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
        }
    }

    public bool OnError(MediaPlayer? mp, MediaError what, int extra)
    {
        try
        {
            Fail((int)what, $"MediaPlayer error {(int)what}/{extra}");
            _owner.MainThread.RequestFrame();
            return true;
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
            return true;
        }
    }

    public bool OnInfo(MediaPlayer? mp, MediaInfo what, int extra)
    {
        try
        {
            switch ((int)what)
            {
                case MediaInfoBufferingStart when State == AudioPlayerState.Playing:
                    SetState(AudioPlayerState.Buffering);
                    _owner.MainThread.RequestFrame();
                    return true;
                case MediaInfoBufferingEnd when State == AudioPlayerState.Buffering:
                    SetState(AudioPlayerState.Playing);
                    _owner.MainThread.RequestFrame();
                    return true;
                default:
                    return false;
            }
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
            return false;
        }
    }

    /// <summary>Position tick (cached runnable; re-posted only while playing).</summary>
    public void Run()
    {
        if (!_ticks.IsTicking || State != AudioPlayerState.Playing || _player is null)
        {
            return;
        }

        // Scheduled before the handler runs: a handler that pauses or disposes the player then cancels this tick, and one that
        // pauses and resumes does not end up with two.
        _ = _handler.PostDelayed(this, _ticks.IntervalMilliseconds);
        try
        {
            PositionChanged?.Invoke(PositionSeconds);
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; a throwing handler must not stop the ticks.
        }

        _owner.MainThread.RequestFrame();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleasePlayer();
            _opening?.TrySetResult(false);
            _opening = null;
            StateChanged = null;
            PositionChanged = null;
            _handler.Dispose();
            _owner.Remove(this);
        }

        base.Dispose(disposing);
    }

    private void ApplyRate(bool playing)
    {
        // Setting PlaybackParams on a paused MediaPlayer starts it, so only apply while playing.
        if (!playing || _player is not { } player || !_prepared)
        {
            return;
        }

        using PlaybackParams? current = player.PlaybackParams;
        if (current is null)
        {
            return;
        }

        player.PlaybackParams = current.SetSpeed(_rate)!;
    }

    private void Fail(int code, string message)
    {
        LastError = new AudioPlayerError(code, message);

        // A MediaPlayer in the Error state throws on Position/SeekTo/Start/Pause: drop it so every later call is a
        // guarded no-op until the next OpenAsync (which builds a fresh player).
        _playWhenPrepared = false;
        ReleasePlayer();
        SetState(AudioPlayerState.Failed);
        if (_opening is { } opening)
        {
            _opening = null;
            _ = opening.TrySetResult(false);
        }

        // Not a duplicate: ReleasePlayer's call above still saw the pre-Failed (possibly Playing) state, so only this
        // one can release auto-activated session focus. OnPlayerIdle is idempotent.
        _owner.OnPlayerIdle();
    }

    private void ReleasePlayer()
    {
        _ = _ticks.Reset();
        _handler.RemoveCallbacks(this);
        MediaPlayer? player = _player;
        _player = null;
        _prepared = false;
        if (player is null)
        {
            return;
        }

        player.SetOnPreparedListener(null);
        player.SetOnCompletionListener(null);
        player.SetOnErrorListener(null);
        player.SetOnInfoListener(null);
        player.Release();
        player.Dispose();
        _owner.OnPlayerIdle();
    }

    private void SetState(AudioPlayerState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        switch (_ticks.OnStateChanged(state))
        {
            case PlaybackTickTransition.Start:
                _ = _handler.PostDelayed(this, _ticks.IntervalMilliseconds);
                break;
            case PlaybackTickTransition.Stop:
                _handler.RemoveCallbacks(this);
                break;
        }

        StateChanged?.Invoke(state);
    }
}
