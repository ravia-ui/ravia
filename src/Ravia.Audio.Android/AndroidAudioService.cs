using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Audio.Android;

/// <summary>Options for the Android audio adapter.</summary>
public sealed class AndroidAudioOptions
{
    /// <summary><c>SoundPool</c> streams (default 8, clamped to 1–32).</summary>
    public int MaxPolyphony { get; set; } = 8;

    /// <summary>What a play does when every voice is busy (default <see cref="SoundEffectVoicePolicy.RejectNew"/>).</summary>
    public SoundEffectVoicePolicy VoicePolicy { get; set; }

    /// <summary>Decoded PCM budget for sound effects (default <see cref="SoundClipBudget.DefaultBudgetBytes"/>).</summary>
    public long SoundEffectBudgetBytes { get; set; } = SoundClipBudget.DefaultBudgetBytes;

    /// <summary>
    /// Pause unbound players when the activity stops (default <c>true</c>). Players bound via
    /// <see cref="INowPlaying.BindPlayer"/> continue playing when <see cref="AllowBackgroundPlaybackWithNowPlaying"/> is <c>true</c>.
    /// </summary>
    public bool PauseOnBackground { get; set; } = true;

    /// <summary>
    /// Allows the player actively bound to <see cref="IAudioService.NowPlaying"/> (<see cref="RaviaMediaPlaybackService"/>)
    /// to continue playing when the Activity moves to the background even when <see cref="PauseOnBackground"/> is <c>true</c>
    /// (default <c>true</c>).
    /// </summary>
    public bool AllowBackgroundPlaybackWithNowPlaying { get; set; } = true;

    /// <summary>Request audio focus (<c>AUDIOFOCUS_GAIN</c>) on the first play when the app has not activated the session (default <c>true</c>).</summary>
    public bool AutoRequestFocus { get; set; } = true;
}

/// <summary>
/// <see cref="IAudioService"/> over built-in Android APIs only (<c>SoundPool</c>, <c>MediaPlayer</c>, <c>AudioRecord</c>,
/// <c>AudioFocusRequest</c>, <c>MediaSession</c>, and <see cref="RaviaMediaPlaybackService"/>). Sub-services are created on first use.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidAudioService : IAudioService, IAndroidLifecycleObserver, IDisposable
{
    private readonly IAndroidHostHooks? _hooks;
    private readonly IRaviaBridge? _bridge;
    private readonly List<AndroidAudioPlayer> _players = [];
    private IDisposable? _lifecycle;
    private AndroidAudioFocus? _session;
    private ISoundEffects? _soundEffects;
    private AndroidNowPlaying? _nowPlaying;
    private IAudioCapture? _microphone;
    private bool _isActivityForeground = true;
    private bool _disposed;

    /// <summary>Creates the service.</summary>
    public AndroidAudioService(IAndroidHostHooks? hooks, IBridgeHostContext? host = null, IRaviaBridge? bridge = null, AndroidAudioOptions? options = null)
    {
        _hooks = hooks;
        _bridge = bridge;
        Options = options ?? new AndroidAudioOptions();
        MainThread = new AudioMainThread(host);
    }

    /// <summary>Adapter options.</summary>
    public AndroidAudioOptions Options { get; }

    /// <inheritdoc />
    public bool IsSupported => Context is not null;

    /// <inheritdoc />
    public IAudioSession Session => (IAudioSession?)Focus ?? UnsupportedAudioSession.Instance;

    /// <inheritdoc />
    public ISoundEffects SoundEffects => _soundEffects ??= Context is { } ctx ? new AndroidSoundEffects(this, ctx) : UnsupportedSoundEffects.Instance;

    /// <inheritdoc />
    public INowPlaying NowPlaying
    {
        get
        {
            _nowPlaying ??= CreateNowPlayingOrNull();
            return (INowPlaying?)_nowPlaying ?? UnsupportedNowPlaying.Instance;
        }
    }

    /// <inheritdoc />
    public IAudioCapture Microphone => _microphone ??= Context is not null ? new AndroidAudioCapture(this) : UnsupportedAudioCapture.Instance;

    internal AudioMainThread MainThread { get; }

    internal IAndroidHostHooks? Hooks => _hooks;

    internal IPermissions? Permissions => _bridge?.Permissions;

    internal Context? Context => _hooks?.CurrentActivity?.ApplicationContext;

    internal AndroidAudioFocus? Focus
    {
        get
        {
            if (_session is null && Context is { } ctx)
            {
                _session = new AndroidAudioFocus(this, ctx);
                _session.FocusChanged += OnFocusChanged;
                _session.RouteChanged += OnRouteChanged;
            }

            return _session;
        }
    }

    /// <inheritdoc />
    public IAudioPlayer CreatePlayer(in AudioPlayerOptions options = default)
    {
        Context? ctx = Context;
        if (ctx is null)
        {
            return new UnsupportedAudioPlayer();
        }

        MainThread.CaptureCurrentContext();
        if (Options.PauseOnBackground)
        {
            EnsureLifecycleObserver();
        }

        var player = new AndroidAudioPlayer(this, ctx, in options);
        _players.Add(player);
        return player;
    }

    /// <inheritdoc />
    public AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread)
    {
        MainThread.CaptureCurrentContext();
        return new AudioUiNotifier(owner, onUiThread, MainThread.Post);
    }

    /// <summary>Tracks Activity foreground state for <see cref="AndroidNowPlaying"/> foreground-service transitions.</summary>
    void IAndroidLifecycleObserver.OnStart(Activity activity)
    {
        _ = activity;
        _isActivityForeground = true;
        _nowPlaying?.OnActivityForegroundChanged(isForeground: true);
    }

    /// <summary>
    /// Pauses unbound playing players when the activity stops (<see cref="AndroidAudioOptions.PauseOnBackground"/>)
    /// while allowing the <see cref="INowPlaying.BindPlayer"/>-bound player to continue via <see cref="RaviaMediaPlaybackService"/>.
    /// </summary>
    void IAndroidLifecycleObserver.OnStop(Activity activity)
    {
        _ = activity;
        _isActivityForeground = false;
        _nowPlaying?.OnActivityForegroundChanged(isForeground: false);

        IAudioPlayer? boundPlayer = _nowPlaying?.BoundPlayer;
        bool nowPlayingActive = _nowPlaying?.IsActive == true;

        for (int i = _players.Count - 1; i >= 0; i--)
        {
            AndroidAudioPlayer player = _players[i];
            if (player.State is not (AudioPlayerState.Playing or AudioPlayerState.Buffering))
            {
                continue;
            }

            bool keepAlive = AndroidNowPlayingPolicy.ShouldKeepPlayerAliveInBackground(
                isBoundToNowPlaying: ReferenceEquals(player, boundPlayer),
                isNowPlayingActive: nowPlayingActive,
                pauseOnBackground: Options.PauseOnBackground,
                allowBackgroundWithNowPlaying: Options.AllowBackgroundPlaybackWithNowPlaying);
            if (!keepAlive)
            {
                player.Pause();
            }
        }
    }

    /// <summary>Tears down active <see cref="AndroidNowPlaying"/> session and foreground service on Activity destruction.</summary>
    void IAndroidLifecycleObserver.OnDestroy(Activity activity)
    {
        _ = activity;
        Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _nowPlaying?.Dispose();
        _nowPlaying = null;
        _lifecycle?.Dispose();
        _lifecycle = null;
    }

    internal void Remove(AndroidAudioPlayer player)
    {
        _ = _players.Remove(player);
        if (_players.Count == 0 && _nowPlaying is null)
        {
            _lifecycle?.Dispose();
            _lifecycle = null;
        }
    }

    private void EnsureLifecycleObserver()
    {
        if (_lifecycle is null && _hooks is not null && !_disposed)
        {
            _lifecycle = _hooks.RegisterLifecycleObserver(this);
        }
    }

    private AndroidNowPlaying? CreateNowPlayingOrNull()
    {
        if (_disposed || Context is not { } ctx)
        {
            return null;
        }

        MainThread.CaptureCurrentContext();
        EnsureLifecycleObserver();
        var np = new AndroidNowPlaying(this, ctx);
        np.OnActivityForegroundChanged(_isActivityForeground);
        return np;
    }

    /// <summary>Requests <c>AUDIOFOCUS_GAIN</c> before the first play unless the app manages focus itself.</summary>
    internal void EnsurePlaybackFocus()
    {
        AndroidAudioFocus? focus = Focus;
        if (Options.AutoRequestFocus && focus is not null && !focus.IsActive)
        {
            _ = focus.ActivateForPlayback();
        }
    }

    /// <summary>Abandons auto-requested focus once no player is playing.</summary>
    internal void OnPlayerIdle()
    {
        for (int i = 0; i < _players.Count; i++)
        {
            if (_players[i].State is AudioPlayerState.Playing or AudioPlayerState.Buffering || _players[i].FocusPolicy.ResumeArmed)
            {
                return;
            }
        }

        if (_session is { IsActive: true, IsAutoActivated: true })
        {
            _session.Deactivate();
        }
    }

    private void OnFocusChanged(AudioFocusChange change)
    {
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            AndroidAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnFocusChange(change, p.State == AudioPlayerState.Playing));
        }
    }

    private void OnRouteChanged(AudioRouteChange change)
    {
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            AndroidAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnRouteChange(in change, p.State == AudioPlayerState.Playing));
        }
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Audio.Android</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidAudioPlugin : IRaviaPlugin
{
    private readonly Action<AndroidAudioOptions>? _configure;

    /// <summary>Initializes a new <see cref="AndroidAudioPlugin"/> instance with default options.</summary>
    public AndroidAudioPlugin()
        : this(configure: null)
    {
    }

    /// <summary>Initializes a new <see cref="AndroidAudioPlugin"/> instance with an optional options callback.</summary>
    public AndroidAudioPlugin(Action<AndroidAudioOptions>? configure)
    {
        _configure = configure;
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.Bridge.RegisterAndroidAudio(context.HostContext, _configure);
    }
}

/// <summary>Fluent registration of <see cref="AndroidAudioService"/>.</summary>
[ExcludeFromCodeCoverage]
public static class AndroidAudioPluginExtensions
{
    /// <summary>Registers the Android audio adapter wired to <see cref="IAndroidHostHooks"/> (lazy: built on first use).</summary>
    public static RaviaAppBuilder UseAndroidAudio(this RaviaAppBuilder builder, Action<AndroidAudioOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidAudioPlugin(configure));
    }

    /// <summary>Registers <see cref="AndroidAudioService"/> directly on a host-composed bridge (<c>BridgeFactory</c> heads).</summary>
    public static RaviaBridgeServices RegisterAndroidAudio(
        this RaviaBridgeServices bridge,
        IBridgeHostContext hostContext,
        Action<AndroidAudioOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(hostContext);
        var options = new AndroidAudioOptions();
        configure?.Invoke(options);
        _ = hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
        bridge.RegisterOrUpdateDefault<IAudioService>(() => new AndroidAudioService(hooks, hostContext, bridge, options), ownsLifetime: true);
        return bridge;
    }
}
