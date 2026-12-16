using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.Audio.Web;

/// <summary>
/// Standalone trim-safe loader for <c>_content/Ravia.Audio.Web/ravia-web-audio.js</c> on browser WASM hosts.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public static partial class WebAudioModule
{
    /// <summary>Logical <c>[JSImport]</c> module name.</summary>
    public const string ModuleName = "ravia-web-audio";

    /// <summary>Loads the <c>ravia-web-audio.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureLoadedAsync(string moduleUrl = "../_content/Ravia.Audio.Web/ravia-web-audio.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);
}

/// <summary>
/// <c>[JSImport]</c> browser implementation of <see cref="IWebAudioInterop"/> targeting
/// <c>_content/Ravia.Audio.Web/ravia-web-audio.js</c>. Strictly <c>SYSLIB1072</c>-clean.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebAudioInterop : IWebAudioInterop
{
    private static readonly List<Action<int>> s_sfxEndedListeners = new(2);
    private static readonly List<Action<int, int, int>> s_playerEventListeners = new(2);
    private static readonly List<Action<int, double>> s_remoteCmdListeners = new(2);
    private static readonly List<Action<int, int>> s_visibilityListeners = new(2);
    private static readonly List<Action<int, int, int>> s_micPcmListeners = new(2);
    private static readonly List<Action> s_afterEventListeners = new(2);
    private static bool s_primaryWired;
    private static bool s_secondaryWired;

    private Action? _onAfterEvent;
    private Action<int>? _onSfxEnded;
    private Action<int, int, int>? _onPlayerEvent;
    private Action<int, double>? _onRemoteCommand;
    private Action<int, int>? _onVisibilityOrRoute;
    private Action<int, int, int>? _onMicPcmReady;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported => IsSupportedJs();

    /// <inheritdoc />
    public bool IsMediaSessionSupported => IsMediaSessionSupportedJs();

    /// <inheritdoc />
    public long NowMilliseconds => Environment.TickCount64;

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent)
    {
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onAfterEvent = onAfterEvent;
        if (onAfterEvent is not null && !s_afterEventListeners.Contains(onAfterEvent))
        {
            s_afterEventListeners.Add(onAfterEvent);
        }
    }

    /// <inheritdoc />
    public void RegisterCallbacks(
        Action<int> onSfxVoiceEnded,
        Action<int, int, int> onPlayerEvent,
        Action<int, double> onRemoteCommand)
    {
        if (_onSfxEnded is not null) _ = s_sfxEndedListeners.Remove(_onSfxEnded);
        if (_onPlayerEvent is not null) _ = s_playerEventListeners.Remove(_onPlayerEvent);
        if (_onRemoteCommand is not null) _ = s_remoteCmdListeners.Remove(_onRemoteCommand);

        _onSfxEnded = onSfxVoiceEnded;
        _onPlayerEvent = onPlayerEvent;
        _onRemoteCommand = onRemoteCommand;
        s_sfxEndedListeners.Add(onSfxVoiceEnded);
        s_playerEventListeners.Add(onPlayerEvent);
        s_remoteCmdListeners.Add(onRemoteCommand);

        if (!s_primaryWired)
        {
            s_primaryWired = true;
            RegisterCallbacksJs(DispatchSfxEndedFromJs, DispatchPlayerEventFromJs, DispatchRemoteCommandFromJs);
        }
    }

    /// <inheritdoc />
    public void RegisterSecondaryCallbacks(Action<int, int> onVisibilityOrRoute, Action<int, int, int> onMicPcmReady)
    {
        if (_onVisibilityOrRoute is not null) _ = s_visibilityListeners.Remove(_onVisibilityOrRoute);
        if (_onMicPcmReady is not null) _ = s_micPcmListeners.Remove(_onMicPcmReady);

        _onVisibilityOrRoute = onVisibilityOrRoute;
        _onMicPcmReady = onMicPcmReady;
        s_visibilityListeners.Add(onVisibilityOrRoute);
        s_micPcmListeners.Add(onMicPcmReady);

        if (!s_secondaryWired)
        {
            s_secondaryWired = true;
            RegisterSecondaryCallbacksJs(DispatchVisibilityFromJs, DispatchMicPcmFromJs);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string> LoadClipAsync(int clipId, string url, long maxDecodedBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await LoadClipJs(clipId, url, maxDecodedBytes).ConfigureAwait(false) ?? "4|0";
    }

    /// <inheritdoc />
    public bool PlayClip(int clipId, int streamId, float volume, float rate, bool autoResume) =>
        PlayClipJs(clipId, streamId, volume, rate, autoResume);

    /// <inheritdoc />
    public void StopStream(int streamId) => StopStreamJs(streamId);

    /// <inheritdoc />
    public void StopAllClips() => StopAllClipsJs();

    /// <inheritdoc />
    public void UnloadClip(int clipId) => UnloadClipJs(clipId);

    /// <inheritdoc />
    public void SuspendAudioContext() => SuspendAudioContextJs();

    /// <inheritdoc />
    public void ScheduleAudioContextIdleSuspend(int delayMilliseconds) =>
        ScheduleAudioContextIdleSuspendJs(Math.Max(1, delayMilliseconds));

    /// <inheritdoc />
    public void ResumeAudioContext() => ResumeAudioContextJs();

    /// <inheritdoc />
    public bool CreatePlayer(int playerId) => CreatePlayerJs(playerId);

    /// <inheritdoc />
    public async ValueTask<bool> OpenPlayerAsync(int playerId, string url, int positionIntervalMs, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await OpenPlayerJs(playerId, url, positionIntervalMs).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ControlPlayer(int playerId, int command, double numericArg) => ControlPlayerJs(playerId, command, numericArg);

    /// <inheritdoc />
    public bool ReadPlayerMetrics(int playerId, Span<double> destination) =>
        destination.Length >= 2 && ReadPlayerMetricsJs(playerId, destination.Slice(0, 2));

    /// <inheritdoc />
    public void DisposePlayer(int playerId) => DisposePlayerJs(playerId);

    /// <inheritdoc />
    public void SetNowPlayingMetadata(string title, string? artist, string? album, string? artworkUrl, double duration, double elapsed, float rate) =>
        SetNowPlayingMetadataJs(title, artist ?? string.Empty, album ?? string.Empty, artworkUrl ?? string.Empty, duration, elapsed, rate);

    /// <inheritdoc />
    public void SetNowPlayingCommands(int commandMask) => SetNowPlayingCommandsJs(commandMask);

    /// <inheritdoc />
    public void ClearNowPlaying() => ClearNowPlayingJs();

    /// <inheritdoc />
    public async ValueTask<string> StartMicCaptureAsync(int sampleRate, int channels, int formatCode, int bufferFrames, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await StartMicCaptureJs(sampleRate, channels, formatCode, bufferFrames).ConfigureAwait(false) ?? "4|0|0";
    }

    /// <inheritdoc />
    public int ReadMicPcm(Span<byte> destination) => ReadMicPcmJs(destination);

    /// <inheritdoc />
    public void StopMicCapture() => StopMicCaptureJs();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_onSfxEnded is not null) _ = s_sfxEndedListeners.Remove(_onSfxEnded);
        if (_onPlayerEvent is not null) _ = s_playerEventListeners.Remove(_onPlayerEvent);
        if (_onRemoteCommand is not null) _ = s_remoteCmdListeners.Remove(_onRemoteCommand);
        if (_onVisibilityOrRoute is not null) _ = s_visibilityListeners.Remove(_onVisibilityOrRoute);
        if (_onMicPcmReady is not null) _ = s_micPcmListeners.Remove(_onMicPcmReady);
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onSfxEnded = null;
        _onPlayerEvent = null;
        _onRemoteCommand = null;
        _onVisibilityOrRoute = null;
        _onMicPcmReady = null;
        _onAfterEvent = null;

        if (s_sfxEndedListeners.Count == 0 &&
            s_playerEventListeners.Count == 0 &&
            s_remoteCmdListeners.Count == 0 &&
            s_visibilityListeners.Count == 0 &&
            s_micPcmListeners.Count == 0 &&
            s_afterEventListeners.Count == 0)
        {
            StopMicCaptureJs();
            StopAllClipsJs();
            ClearNowPlayingJs();
        }
    }

    private static void DispatchSfxEndedFromJs(int streamId)
    {
        for (int i = 0; i < s_sfxEndedListeners.Count; i++) s_sfxEndedListeners[i](streamId);
    }

    private static void DispatchPlayerEventFromJs(int playerId, int eventKind, int arg)
    {
        for (int i = 0; i < s_playerEventListeners.Count; i++) s_playerEventListeners[i](playerId, eventKind, arg);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    private static void DispatchRemoteCommandFromJs(int commandBit, double value)
    {
        for (int i = 0; i < s_remoteCmdListeners.Count; i++) s_remoteCmdListeners[i](commandBit, value);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    private static void DispatchVisibilityFromJs(int hidden, int routeCode)
    {
        for (int i = 0; i < s_visibilityListeners.Count; i++) s_visibilityListeners[i](hidden, routeCode);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    private static void DispatchMicPcmFromJs(int frameCount, int sampleRate, int channels)
    {
        for (int i = 0; i < s_micPcmListeners.Count; i++) s_micPcmListeners[i](frameCount, sampleRate, channels);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    [JSImport("isSupported", WebAudioModule.ModuleName)]
    private static partial bool IsSupportedJs();

    [JSImport("isMediaSessionSupported", WebAudioModule.ModuleName)]
    private static partial bool IsMediaSessionSupportedJs();

    [JSImport("registerCallbacks", WebAudioModule.ModuleName)]
    private static partial void RegisterCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number>>] Action<int> onSfxEnded,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onPlayerEvent,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Action<int, double> onRemoteCommand);

    [JSImport("registerSecondaryCallbacks", WebAudioModule.ModuleName)]
    private static partial void RegisterSecondaryCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Action<int, int> onVisibilityOrRoute,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onMicPcmReady);

    [JSImport("loadClipAsync", WebAudioModule.ModuleName)]
    private static partial Task<string?> LoadClipJs(int clipId, string url, [JSMarshalAs<JSType.Number>] long maxDecodedBytes);

    [JSImport("playClip", WebAudioModule.ModuleName)]
    private static partial bool PlayClipJs(int clipId, int streamId, double volume, double rate, bool autoResume);

    [JSImport("stopStream", WebAudioModule.ModuleName)]
    private static partial void StopStreamJs(int streamId);

    [JSImport("stopAllClips", WebAudioModule.ModuleName)]
    private static partial void StopAllClipsJs();

    [JSImport("unloadClip", WebAudioModule.ModuleName)]
    private static partial void UnloadClipJs(int clipId);

    [JSImport("suspendAudioContext", WebAudioModule.ModuleName)]
    private static partial void SuspendAudioContextJs();

    [JSImport("scheduleAudioContextIdleSuspend", WebAudioModule.ModuleName)]
    private static partial void ScheduleAudioContextIdleSuspendJs(int delayMilliseconds);

    [JSImport("resumeAudioContext", WebAudioModule.ModuleName)]
    private static partial void ResumeAudioContextJs();

    [JSImport("createPlayer", WebAudioModule.ModuleName)]
    private static partial bool CreatePlayerJs(int playerId);

    [JSImport("openPlayerAsync", WebAudioModule.ModuleName)]
    private static partial Task<bool> OpenPlayerJs(int playerId, string url, int intervalMs);

    [JSImport("controlPlayer", WebAudioModule.ModuleName)]
    private static partial void ControlPlayerJs(int playerId, int command, double numericArg);

    [JSImport("readPlayerMetrics", WebAudioModule.ModuleName)]
    private static partial bool ReadPlayerMetricsJs(int playerId, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("disposePlayer", WebAudioModule.ModuleName)]
    private static partial void DisposePlayerJs(int playerId);

    [JSImport("setNowPlayingMetadata", WebAudioModule.ModuleName)]
    private static partial void SetNowPlayingMetadataJs(string title, string artist, string album, string artworkUrl, double duration, double elapsed, double rate);

    [JSImport("setNowPlayingCommands", WebAudioModule.ModuleName)]
    private static partial void SetNowPlayingCommandsJs(int commandMask);

    [JSImport("clearNowPlaying", WebAudioModule.ModuleName)]
    private static partial void ClearNowPlayingJs();

    [JSImport("startMicCaptureAsync", WebAudioModule.ModuleName)]
    private static partial Task<string?> StartMicCaptureJs(int sampleRate, int channels, int formatCode, int bufferFrames);

    [JSImport("readMicPcm", WebAudioModule.ModuleName)]
    private static partial int ReadMicPcmJs([JSMarshalAs<JSType.MemoryView>] Span<byte> destination);

    [JSImport("stopMicCapture", WebAudioModule.ModuleName)]
    private static partial void StopMicCaptureJs();
}
