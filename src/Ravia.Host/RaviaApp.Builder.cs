using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Host-level fluent extensions on <see cref="RaviaAppBuilder"/> (living in <c>Ravia.Host</c> so
/// <c>Ravia</c> and optional plugin packages never depend on <c>Ravia.Host</c>).
/// </summary>
public static class RaviaAppBuilderHostExtensions
{
    private sealed class SmokeCheckOptionsHolder(SmokeCheckOptions options)
    {
        public SmokeCheckOptions Options { get; } = options;
    }

    /// <summary>Configures an explicit pre-built <see cref="IRaviaScene"/> on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseScene(this RaviaAppBuilder builder, IRaviaScene scene)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(scene);
        return builder.SetHostExtension<IRaviaScene>(scene);
    }

    /// <summary>Enables desktop deterministic <c>--smoke-check</c> mode with custom <paramref name="options"/>.</summary>
    public static RaviaAppBuilder UseSmokeCheck(this RaviaAppBuilder builder, SmokeCheckOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .UseSmokeCheck(enabled: true)
            .SetHostExtension(new SmokeCheckOptionsHolder(options));
    }

    /// <summary>
    /// Registers strictly lazy macOS Cocoa <see cref="IRaviaBridge"/> defaults onto <paramref name="builder"/>
    /// (trims to <c>0 B</c> when uncalled).
    /// </summary>
    public static RaviaAppBuilder UseMacOsBridge(
        this RaviaAppBuilder builder,
        MacOsBridgeOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge((services, hostContext) =>
            MacOsBridge.ConfigureDefaults(services, hostContext, options));
    }

    /// <summary>
    /// Registers <see cref="HttpImageFetcher.CreateDefault"/> for remote HTTP(S) image fetching
    /// (trims <c>System.Net.Http</c> to <c>0 B</c> when uncalled).
    /// </summary>
    public static RaviaAppBuilder UseHttpImageFetcher(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseImageFetcher(HttpImageFetcher.CreateDefault);
    }

    internal static bool TryGetSmokeCheckOptions(
        this RaviaAppConfiguration configuration,
        out SmokeCheckOptions options)
    {
        if (configuration.TryGetHostExtension<SmokeCheckOptionsHolder>(out SmokeCheckOptionsHolder? holder))
        {
            options = holder.Options;
            return true;
        }

        options = default;
        return false;
    }

    internal static WindowOptions ToWindowOptions(this RaviaAppConfiguration configuration)
    {
        SmokeCheckOptions? smokeOptions = configuration.TryGetSmokeCheckOptions(out SmokeCheckOptions parsed)
            ? parsed
            : null;
        return new WindowOptions(
            Title: configuration.Title,
            LogicalWidth: configuration.LogicalWidth,
            LogicalHeight: configuration.LogicalHeight,
            SmokeCheckMode: configuration.SmokeCheckMode,
            MaxImageCacheBytes: configuration.MaxImageCacheBytes > 0 ? configuration.MaxImageCacheBytes : 48UL * 1024 * 1024,
            SmokeCheckOptions: smokeOptions,
            ImageFetcherFactory: configuration.ImageFetcherFactory,
            BridgeFactory: null,
            MaxViewportBytes: configuration.MaxViewportBytes > 0 ? configuration.MaxViewportBytes : 64UL * 1024 * 1024,
            MaxVideoBytes: configuration.MaxVideoBytes > 0 ? configuration.MaxVideoBytes : 64UL * 1024 * 1024,
            VideoPlayerFactory: configuration.VideoPlayerFactory,
            FocusRingMode: configuration.FocusRingMode,
            DiagnosticsPort: configuration.DiagnosticsPort,
            DiagnosticsAuthToken: configuration.DiagnosticsAuthToken);
    }
}

/// <summary>
/// Lightweight <see cref="IBridgeHostContext"/> used in headless desktop <c>--smoke-check</c> runs
/// when no native AppKit/Win32/Wayland window backend is attached.
/// </summary>
public sealed class HeadlessBridgeHostContext : IBridgeHostContext, IDisposable
{
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly int _mainThreadId;
    private readonly float _logicalWidth;
    private readonly float _logicalHeight;
    private IExternalTextureHost? _externalTextureHost;

    /// <summary>Creates a headless host context with the given title and logical viewport dimensions.</summary>
    public HeadlessBridgeHostContext(string applicationTitle, float logicalWidth, float logicalHeight)
    {
        ApplicationTitle = string.IsNullOrWhiteSpace(applicationTitle) ? "RaviaApp" : applicationTitle;
        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _mainThreadId = Environment.CurrentManagedThreadId;
    }

    /// <summary>Attaches the host-owned <see cref="IExternalTextureHost"/> extension.</summary>
    public void AttachExternalTextureHost(IExternalTextureHost? host) => _externalTextureHost = host;

    /// <inheritdoc />
    public nint WindowHandle => 0;

    /// <inheritdoc />
    public nint ViewHandle => 0;

    /// <inheritdoc />
    public nint ApplicationHandle => 0;

    /// <inheritdoc />
    public string ApplicationTitle { get; }

    /// <inheritdoc />
    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

    /// <inheritdoc />
    public CancellationToken ShutdownToken => _shutdownCts.Token;

    /// <inheritdoc />
    public void PostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!_shutdownCts.IsCancellationRequested)
        {
            action();
        }
    }

    /// <inheritdoc />
    public bool TryPostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_shutdownCts.IsCancellationRequested)
        {
            return false;
        }

        action();
        return true;
    }

    /// <inheritdoc />
    public void RequestClose()
    {
        if (!_shutdownCts.IsCancellationRequested)
        {
            _shutdownCts.Cancel();
        }
    }

    /// <inheritdoc />
    public void GetLogicalContentSize(out float width, out float height)
    {
        width = _logicalWidth;
        height = _logicalHeight;
    }

    /// <inheritdoc />
    public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
        where TExtension : class
    {
        if (_externalTextureHost is TExtension extTex)
        {
            extension = extTex;
            return true;
        }

        extension = null;
        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_shutdownCts.IsCancellationRequested)
        {
            _shutdownCts.Cancel();
        }

        _shutdownCts.Dispose();
    }
}

public static partial class RaviaApp
{
    /// <summary>
    /// Runs a Ravia UI application configured via <see cref="RaviaAppBuilder"/> with trim-safe plugin
    /// registration, deferred root mounting, and deterministic 5-stage reverse teardown.
    /// </summary>
    /// <returns><c>0</c> on clean exit or passing smoke-check; non-zero on failure.</returns>
    [ExcludeFromCodeCoverage]
    public static int Run(RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        RaviaAppConfiguration config = builder.BuildConfiguration();
        WindowOptions options = config.ToWindowOptions();

        IRaviaScene scene = config.TryGetHostExtension<IRaviaScene>(out IRaviaScene? explicitScene)
            ? explicitScene
            : ComponentSceneFactory.CreateDeferred(config);

        if (options.FocusRingMode.HasValue)
        {
            scene.ConfigureFocusRingMode(options.FocusRingMode.Value);
        }

        return options.SmokeCheckMode
            ? RunSmokeCheck(options, scene, config)
            : RunInteractive(options, scene, config);
    }

    /// <summary>Disposes registered <see cref="IRaviaPlugin"/> <see cref="IDisposable"/> instances in reverse registration order.</summary>
    public static void DisposePluginsReverse(List<IDisposable> pluginDisposables)
    {
        ArgumentNullException.ThrowIfNull(pluginDisposables);
        for (int i = pluginDisposables.Count - 1; i >= 0; i--)
        {
            pluginDisposables[i].Dispose();
        }

        pluginDisposables.Clear();
    }
}
