using Ravia.Bridge;

namespace Ravia.Audio.Web;

/// <summary>
/// Browser <see cref="IAudioService"/> coordinator backed by <see cref="IWebAudioInterop"/>,
/// exposing lazy sound effects, streaming players, audio session, <c>navigator.mediaSession</c> Now Playing,
/// and <c>AudioWorklet</c> microphone PCM capture.
/// </summary>
public sealed class BrowserAudioService : IAudioService, IDisposable
{
    private readonly IWebAudioInterop _interop;
    private readonly bool _ownsInterop;
    private readonly WebAudioOptions _options;
    private readonly IPermissions? _permissions;
    private readonly AudioMainThread _mainThread;
    private readonly Dictionary<int, BrowserAudioPlayer> _players = [];
    private readonly List<BrowserAudioPlayer> _playerScratch = [];
    private readonly Func<Action, bool> _uiPoster;
    private readonly Func<long> _clock;

    private BrowserSoundEffects? _soundEffects;
    private BrowserAudioSession? _session;
    private BrowserNowPlaying? _nowPlaying;
    private BrowserAudioCapture? _microphone;
    private int _nextPlayerId;
    private bool _disposed;

    /// <summary>Creates a browser audio service backed by <paramref name="interop"/>.</summary>
    public BrowserAudioService(
        IWebAudioInterop interop,
        WebAudioOptions? options = null,
        IPermissions? permissions = null,
        IBridgeHostContext? hostContext = null,
        bool ownsInterop = false)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _ownsInterop = ownsInterop;
        _options = options ?? new WebAudioOptions();
        _permissions = permissions;
        _mainThread = new AudioMainThread(hostContext);
        _uiPoster = _mainThread.Post;
        _clock = () => _interop.NowMilliseconds;

        _interop.RegisterCallbacks(OnSfxVoiceEnded, OnPlayerEvent, OnRemoteCommand);
        _interop.RegisterSecondaryCallbacks(OnVisibilityOrRoute, OnMicPcmReady);
    }

    internal AudioMainThread MainThread => _mainThread;

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public IAudioSession Session => _session ??= new BrowserAudioSession(_options, DispatchInterruptionToPlayers);

    /// <inheritdoc />
    public ISoundEffects SoundEffects => _soundEffects ??= new BrowserSoundEffects(_interop, _options);

    /// <inheritdoc />
    public INowPlaying NowPlaying => _nowPlaying ??= new BrowserNowPlaying(_interop, _options);

    /// <inheritdoc />
    public IAudioCapture Microphone => _microphone ??= new BrowserAudioCapture(_interop, _permissions);

    /// <summary>Concrete sound-effects instance (for idle suspension diagnostics and tests).</summary>
    public BrowserSoundEffects BrowserSoundEffectsInstance => (BrowserSoundEffects)SoundEffects;

    /// <summary>Registers or clears the demand-frame wakeup callback invoked after async JS audio events.</summary>
    public void SetAfterEventCallback(Action? onAfterEvent) => _interop.SetAfterEventCallback(onAfterEvent);

    /// <inheritdoc />
    public IAudioPlayer CreatePlayer(in AudioPlayerOptions options = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _mainThread.CaptureCurrentContext();
        int playerId = Interlocked.Increment(ref _nextPlayerId);
        var player = new BrowserAudioPlayer(this, _interop, playerId, in options);
        _players[playerId] = player;
        return player;
    }

    /// <inheritdoc />
    public AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread)
    {
        _mainThread.CaptureCurrentContext();
        return new AudioUiNotifier(owner, onUiThread, _uiPoster, _clock);
    }

    internal void UnregisterPlayer(int playerId) => _ = _players.Remove(playerId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _microphone?.Dispose();
        _soundEffects?.StopAll();
        _nowPlaying?.Clear();

        _playerScratch.Clear();
        foreach (BrowserAudioPlayer p in _players.Values)
        {
            _playerScratch.Add(p);
        }

        for (int i = 0; i < _playerScratch.Count; i++)
        {
            _playerScratch[i].Dispose();
        }

        _playerScratch.Clear();
        _players.Clear();

        if (_ownsInterop)
        {
            _interop.Dispose();
        }
    }

    private void OnSfxVoiceEnded(int streamId)
    {
        if (!_disposed)
        {
            _soundEffects?.OnVoiceEnded(streamId);
        }
    }

    private void OnPlayerEvent(int playerId, int eventKind, int arg)
    {
        if (!_disposed && _players.TryGetValue(playerId, out BrowserAudioPlayer? player))
        {
            player.OnInteropEvent(eventKind, arg);
        }
    }

    private void OnRemoteCommand(int commandBits, double numericArg)
    {
        if (!_disposed)
        {
            _nowPlaying?.OnRemoteCommand(commandBits, numericArg);
        }
    }

    private void OnVisibilityOrRoute(int eventKind, int detail)
    {
        if (!_disposed)
        {
            ((BrowserAudioSession)Session).OnVisibilityOrRoute(eventKind, detail);
        }
    }

    private void OnMicPcmReady(int frameCount, int sampleRate, int channels)
    {
        if (!_disposed)
        {
            _microphone?.OnMicPcmReady(frameCount, sampleRate, channels);
        }
    }

    private void DispatchInterruptionToPlayers(AudioInterruption interruption)
    {
        _playerScratch.Clear();
        foreach (BrowserAudioPlayer p in _players.Values)
        {
            _playerScratch.Add(p);
        }

        for (int i = 0; i < _playerScratch.Count; i++)
        {
            _playerScratch[i].ApplyInterruption(in interruption);
        }

        _playerScratch.Clear();
    }
}
