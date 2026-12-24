using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Audio.Apple;

/// <summary>Options for the Apple audio adapter.</summary>
public sealed class AppleAudioOptions
{
    /// <summary>Sound-effect voices (default 8, clamped to 1–32).</summary>
    public int MaxPolyphony { get; set; } = 8;

    /// <summary>What a play does when every voice is busy (default <see cref="SoundEffectVoicePolicy.RejectNew"/>).</summary>
    public SoundEffectVoicePolicy VoicePolicy { get; set; }

    /// <summary>Idle time after the last sound effect before the <c>AVAudioEngine</c> stops (default 2 s).</summary>
    public TimeSpan SoundEffectIdleTimeout { get; set; } = SfxEngineIdlePolicy.DefaultIdleTimeout;

    /// <summary>
    /// iOS: activate the <c>AVAudioSession</c> with <see cref="AudioSessionCategory.Playback"/> before the first
    /// <see cref="IAudioPlayer.Play"/> unless the app already activated one through <see cref="IAudioSession"/> (default <c>true</c>).
    /// Skipped while a microphone client owns the record-capable category.
    /// </summary>
    public bool AutoActivateSession { get; set; } = true;
}

/// <summary>
/// <see cref="IAudioService"/> backed by the Swift <c>RaviaAudioApple</c> framework (macOS 13+ / iOS 16+). Sub-services are
/// created on first use, so the framework is not loaded until audio is actually used.
/// </summary>
public sealed class AppleAudioService : IAudioService
{
    private readonly IRaviaBridge? _bridge;
    private readonly bool _available;
    private readonly List<AppleAudioPlayer> _players = [];
    private IAudioSession? _session;
    private ISoundEffects? _soundEffects;
    private INowPlaying? _nowPlaying;
    private IAudioCapture? _microphone;

    /// <summary>Creates the service.</summary>
    /// <param name="host">Host context used to marshal events to the UI thread (optional).</param>
    /// <param name="bridge">Bridge whose <see cref="IRaviaBridge.Permissions"/> service gates the microphone (optional).</param>
    /// <param name="options">Adapter options.</param>
    public AppleAudioService(IBridgeHostContext? host = null, IRaviaBridge? bridge = null, AppleAudioOptions? options = null)
    {
        AppleAudioNativeMethods.EnsureResolverRegistered();
        _bridge = bridge;
        Options = options ?? new AppleAudioOptions();
        MainThread = new AudioMainThread(host);
        _available = AppleAudioNativeMethods.IsNativeLibraryAvailable();
    }

    /// <summary>Adapter options.</summary>
    public AppleAudioOptions Options { get; }

    /// <inheritdoc />
    public bool IsSupported => _available;

    /// <inheritdoc />
    public IAudioSession Session => _session ??= _available ? CreateSession() : UnsupportedAudioSession.Instance;

    /// <inheritdoc />
    public ISoundEffects SoundEffects => _soundEffects ??= _available ? new AppleSoundEffects(this) : UnsupportedSoundEffects.Instance;

    /// <inheritdoc />
    public INowPlaying NowPlaying => _nowPlaying ??= _available ? new AppleNowPlaying(this) : UnsupportedNowPlaying.Instance;

    /// <inheritdoc />
    public IAudioCapture Microphone => _microphone ??= _available ? new AppleAudioCapture(this) : UnsupportedAudioCapture.Instance;

    internal AudioMainThread MainThread { get; }

    internal IPermissions? Permissions => _bridge?.Permissions;

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public IAudioPlayer CreatePlayer(in AudioPlayerOptions options = default)
    {
        if (!_available)
        {
            return new UnsupportedAudioPlayer();
        }

        MainThread.CaptureCurrentContext();
        _ = Session;
        var player = new AppleAudioPlayer(this, in options);
        _players.Add(player);
        return player;
    }

    /// <inheritdoc />
    public AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread)
    {
        MainThread.CaptureCurrentContext();
        return new AudioUiNotifier(owner, onUiThread, MainThread.Post);
    }

    internal void Remove(AppleAudioPlayer player) => _ = _players.Remove(player);

    /// <summary>iOS auto-activation before play (D4): only when the app has not activated a session and no mic client owns it.</summary>
    [ExcludeFromCodeCoverage]
    internal void EnsurePlaybackSession()
    {
        if (!Options.AutoActivateSession || !OperatingSystem.IsIOS() || MicrophoneArbiter.Shared.Owner != MicrophoneClient.None)
        {
            return;
        }

        IAudioSession session = Session;
        if (!session.IsActive)
        {
            _ = session.ActivateAsync(AudioSessionCategory.Playback);
        }
    }

    [ExcludeFromCodeCoverage]
    private AppleAudioSession CreateSession()
    {
        var session = new AppleAudioSession(MainThread);
        session.Interrupted += OnInterrupted;
        session.RouteChanged += OnRouteChanged;
        return session;
    }

    [ExcludeFromCodeCoverage]
    private void OnInterrupted(AudioInterruption interruption)
    {
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            AppleAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnInterruption(in interruption, p.State is AudioPlayerState.Playing or AudioPlayerState.Buffering));
        }
    }

    [ExcludeFromCodeCoverage]
    private void OnRouteChanged(AudioRouteChange change)
    {
        for (int i = _players.Count - 1; i >= 0; i--)
        {
            AppleAudioPlayer p = _players[i];
            p.FocusPolicy.Apply(p, p.FocusPolicy.OnRouteChange(in change, p.State is AudioPlayerState.Playing or AudioPlayerState.Buffering));
        }
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Audio.Apple</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
public sealed class AppleAudioPlugin : IRaviaPlugin
{
    private readonly Action<AppleAudioOptions>? _configure;

    /// <summary>Initializes a new <see cref="AppleAudioPlugin"/> instance with default options.</summary>
    public AppleAudioPlugin()
        : this(configure: null)
    {
    }

    /// <summary>Initializes a new <see cref="AppleAudioPlugin"/> instance with an optional options callback.</summary>
    public AppleAudioPlugin(Action<AppleAudioOptions>? configure)
    {
        _configure = configure;
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.Bridge.RegisterAppleAudio(context.HostContext, _configure);
    }
}

/// <summary>Registration helpers for the Apple audio adapter.</summary>
public static class AppleAudioPluginExtensions
{
    /// <summary>Registers <see cref="AppleAudioService"/> as the default <see cref="IAudioService"/> (lazy: built on first use).</summary>
    public static RaviaAppBuilder UseAppleAudio(this RaviaAppBuilder builder, Action<AppleAudioOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AppleAudioPlugin(configure));
    }

    /// <summary>
    /// Registers <see cref="AppleAudioService"/> directly on a host-composed bridge (<c>BridgeFactory</c> heads and the macOS
    /// <c>RaviaApp.Run</c> path, which has no plugin pipeline), as a lazy factory.
    /// </summary>
    public static RaviaBridgeServices RegisterAppleAudio(
        this RaviaBridgeServices bridge,
        IBridgeHostContext? hostContext = null,
        Action<AppleAudioOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        AppleAudioOptions options = Configure(configure);
        bridge.RegisterOrUpdateDefault<IAudioService>(() => new AppleAudioService(hostContext, bridge, options), ownsLifetime: false);
        return bridge;
    }

    private static AppleAudioOptions Configure(Action<AppleAudioOptions>? configure)
    {
        var options = new AppleAudioOptions();
        configure?.Invoke(options);
        return options;
    }
}
