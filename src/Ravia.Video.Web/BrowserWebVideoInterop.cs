using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.Video.Web;

/// <summary>
/// Standalone trim-safe loader for <c>_content/Ravia.Video.Web/ravia-web-video.js</c> on browser WASM hosts.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public static partial class WebVideoModule
{
    /// <summary>Logical <c>[JSImport]</c> module name.</summary>
    public const string ModuleName = "ravia-web-video";

    /// <summary>Loads the <c>ravia-web-video.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureLoadedAsync(string moduleUrl = "../_content/Ravia.Video.Web/ravia-web-video.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);
}

/// <summary>
/// <c>[JSImport]</c> browser implementation of <see cref="IWebVideoInterop"/> targeting
/// <c>_content/Ravia.Video.Web/ravia-web-video.js</c>. All <c>[JSImport]</c> signatures strictly adhere
/// to <c>.NET 11</c> <c>SYSLIB1072</c> rules (<c>int</c>, <c>double</c>, <c>bool</c>, <c>string</c>,
/// <c>Task&lt;T&gt;</c>, <c>&lt;= 3</c>-arg <c>Action</c>, and mutable <c>MemoryView</c> spans).
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebVideoInterop : IWebVideoInterop
{
    private static readonly List<Action<uint, int, int>> s_stateListeners = new(2);
    private static readonly List<Action<uint>> s_telemetryListeners = new(2);
    private static readonly List<Action> s_afterEventListeners = new(2);
    private static bool s_jsCallbacksWired;

    private Action? _onAfterEvent;
    private Action<uint, int, int>? _onStateOrError;
    private Action<uint>? _onTelemetryUpdated;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool IsNativeHlsSupported => IsNativeHlsSupportedJs();

    /// <inheritdoc />
    public bool IsPictureInPictureSupported => IsPictureInPictureSupportedJs();

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent)
    {
        if (_onAfterEvent is not null)
        {
            _ = s_afterEventListeners.Remove(_onAfterEvent);
        }

        _onAfterEvent = onAfterEvent;
        if (onAfterEvent is not null && !s_afterEventListeners.Contains(onAfterEvent))
        {
            s_afterEventListeners.Add(onAfterEvent);
        }
    }

    /// <inheritdoc />
    public void RegisterPlayerCallbacks(
        Action<uint, int, int> onStateOrError,
        Action<uint> onTelemetryUpdated)
    {
        ArgumentNullException.ThrowIfNull(onStateOrError);
        ArgumentNullException.ThrowIfNull(onTelemetryUpdated);
        if (_onStateOrError is not null) _ = s_stateListeners.Remove(_onStateOrError);
        if (_onTelemetryUpdated is not null) _ = s_telemetryListeners.Remove(_onTelemetryUpdated);

        _onStateOrError = onStateOrError;
        _onTelemetryUpdated = onTelemetryUpdated;
        s_stateListeners.Add(onStateOrError);
        s_telemetryListeners.Add(onTelemetryUpdated);

        if (!s_jsCallbacksWired)
        {
            s_jsCallbacksWired = true;
            RegisterCallbacksJs(DispatchStateOrErrorFromJs, DispatchTelemetryUpdatedFromJs);
        }
    }

    /// <inheritdoc />
    public bool ReadTelemetry(uint componentId, Span<double> destination)
    {
        if (destination.Length < 6)
        {
            return false;
        }

        return ReadTelemetryJs(unchecked((int)componentId), destination.Slice(0, 6));
    }

    /// <inheritdoc />
    public void SyncPlayer(
        uint componentId,
        uint surfaceKey,
        string? sourceUrl,
        bool useHlsJs,
        string? hlsModuleUrl,
        bool allowCdnFallback,
        bool playing,
        bool muted,
        bool loop,
        float volume,
        float playbackRate,
        bool showControls,
        bool enableMediaSession,
        string? title,
        string? artist)
    {
        if (_disposed)
        {
            return;
        }

        SyncPlayerJs(
            unchecked((int)componentId),
            unchecked((int)surfaceKey),
            sourceUrl ?? string.Empty,
            useHlsJs,
            hlsModuleUrl ?? string.Empty,
            allowCdnFallback,
            playing,
            muted,
            loop,
            volume,
            playbackRate,
            showControls,
            enableMediaSession,
            title ?? string.Empty,
            artist ?? string.Empty);
    }

    /// <inheritdoc />
    public void Seek(uint componentId, double positionSeconds)
    {
        if (!_disposed)
        {
            SeekPlayerJs(unchecked((int)componentId), positionSeconds);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> SetPictureInPictureAsync(uint componentId, bool enabled, CancellationToken ct = default)
    {
        if (_disposed || ct.IsCancellationRequested)
        {
            return false;
        }

        return await SetPictureInPictureJs(unchecked((int)componentId), enabled).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void DetachPlayer(uint componentId) => DetachPlayerJs(unchecked((int)componentId));

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_onStateOrError is not null) _ = s_stateListeners.Remove(_onStateOrError);
        if (_onTelemetryUpdated is not null) _ = s_telemetryListeners.Remove(_onTelemetryUpdated);
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onStateOrError = null;
        _onTelemetryUpdated = null;
        _onAfterEvent = null;
    }

    private static void DispatchStateOrErrorFromJs(int rawCompId, int eventKind, int arg)
    {
        uint cid = unchecked((uint)rawCompId);
        for (int i = 0; i < s_stateListeners.Count; i++)
        {
            s_stateListeners[i](cid, eventKind, arg);
        }

        for (int i = 0; i < s_afterEventListeners.Count; i++)
        {
            s_afterEventListeners[i]();
        }
    }

    private static void DispatchTelemetryUpdatedFromJs(int rawCompId)
    {
        uint cid = unchecked((uint)rawCompId);
        for (int i = 0; i < s_telemetryListeners.Count; i++)
        {
            s_telemetryListeners[i](cid);
        }

        for (int i = 0; i < s_afterEventListeners.Count; i++)
        {
            s_afterEventListeners[i]();
        }
    }

    [JSImport("isNativeHlsSupported", WebVideoModule.ModuleName)]
    private static partial bool IsNativeHlsSupportedJs();

    [JSImport("isPictureInPictureSupported", WebVideoModule.ModuleName)]
    private static partial bool IsPictureInPictureSupportedJs();

    [JSImport("registerCallbacks", WebVideoModule.ModuleName)]
    private static partial void RegisterCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onStateOrError,
        [JSMarshalAs<JSType.Function<JSType.Number>>] Action<int> onTelemetryUpdated);

    [JSImport("readTelemetry", WebVideoModule.ModuleName)]
    private static partial bool ReadTelemetryJs(int compId, [JSMarshalAs<JSType.MemoryView>] Span<double> destination);

    [JSImport("syncPlayer", WebVideoModule.ModuleName)]
    private static partial void SyncPlayerJs(
        int compId,
        int surfaceKey,
        string sourceUrl,
        bool useHlsJs,
        string hlsModuleUrl,
        bool allowCdnFallback,
        bool playing,
        bool muted,
        bool loop,
        double volume,
        double playbackRate,
        bool showControls,
        bool enableMediaSession,
        string title,
        string artist);

    [JSImport("seekPlayer", WebVideoModule.ModuleName)]
    private static partial void SeekPlayerJs(int compId, double positionSeconds);

    [JSImport("setPictureInPictureAsync", WebVideoModule.ModuleName)]
    private static partial Task<bool> SetPictureInPictureJs(int compId, bool enabled);

    [JSImport("detachPlayer", WebVideoModule.ModuleName)]
    private static partial void DetachPlayerJs(int compId);
}
