using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host.MacOS;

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

    private sealed class RendererArgsHolder(string[] args)
    {
        public string[] Args { get; } = args;
    }

    private sealed class RendererFailureReporterHolder(IRendererFailureReporter reporter)
    {
        public IRendererFailureReporter Reporter { get; } = reporter;
    }

    private static readonly ConsoleRendererFailureReporter s_defaultConsoleFailureReporter = new();

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RaviaAppBuilder, ExtendedWindowOptionsHolder> s_windowOptions = new();

    private sealed class ExtendedWindowOptionsHolder
    {
        public float MinLogicalWidth;
        public float MinLogicalHeight;
        public float MaxLogicalWidth;
        public float MaxLogicalHeight;
        public float? InitialX;
        public float? InitialY;
        public WindowState InitialState = WindowState.Normal;
        public WindowTitleBarStyle TitleBarStyle = WindowTitleBarStyle.Default;
        public bool Resizable = true;
        public bool EnableFileDrop;
        public IWindowCloseGuard? CloseGuard;
        public WindowShutdownMode ShutdownMode = WindowShutdownMode.OnLastWindowClose;
        public bool CloseOnUnhandledEscape = true;
        public WindowMaterial Material = WindowMaterial.None;
        public bool EnableEdr;
    }

    /// <summary>Alias for <see cref="RaviaAppBuilder.UseWindowTitle(string)"/> setting the primary window title.</summary>
    public static RaviaAppBuilder UseTitle(this RaviaAppBuilder builder, string title)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseWindowTitle(title);
    }

    /// <summary>Configures initial logical screen position for the primary window.</summary>
    public static RaviaAppBuilder UseWindowPosition(this RaviaAppBuilder builder, float logicalX, float logicalY)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ExtendedWindowOptionsHolder holder = GetOrCreateWindowOptions(builder);
        holder.InitialX = logicalX;
        holder.InitialY = logicalY;
        return builder;
    }

    /// <summary>Configures logical min/max size constraints on the primary window.</summary>
    public static RaviaAppBuilder UseWindowConstraints(this RaviaAppBuilder builder, WindowConstraints constraints)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ExtendedWindowOptionsHolder holder = GetOrCreateWindowOptions(builder);
        holder.MinLogicalWidth = constraints.MinWidth;
        holder.MinLogicalHeight = constraints.MinHeight;
        holder.MaxLogicalWidth = constraints.MaxWidth;
        holder.MaxLogicalHeight = constraints.MaxHeight;
        return builder;
    }

    /// <summary>Configures the titlebar chrome style on the primary window.</summary>
    public static RaviaAppBuilder UseTitleBarStyle(this RaviaAppBuilder builder, WindowTitleBarStyle style)
    {
        ArgumentNullException.ThrowIfNull(builder);
        GetOrCreateWindowOptions(builder).TitleBarStyle = style;
        return builder;
    }

    /// <summary>Enables or disables OS Finder / Explorer file drag-and-drop on the primary window.</summary>
    public static RaviaAppBuilder UseFileDrop(this RaviaAppBuilder builder, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        GetOrCreateWindowOptions(builder).EnableFileDrop = enabled;
        return builder;
    }

    /// <summary>Attaches an <see cref="IWindowCloseGuard"/> evaluated on all user close paths of the primary window.</summary>
    public static RaviaAppBuilder UseWindowCloseGuard(this RaviaAppBuilder builder, IWindowCloseGuard closeGuard)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(closeGuard);
        GetOrCreateWindowOptions(builder).CloseGuard = closeGuard;
        return builder;
    }

    /// <summary>Configures multi-window shutdown policy (<see cref="WindowShutdownMode.OnLastWindowClose"/> or <see cref="WindowShutdownMode.OnMainWindowClose"/>).</summary>
    public static RaviaAppBuilder UseShutdownMode(this RaviaAppBuilder builder, WindowShutdownMode mode)
    {
        ArgumentNullException.ThrowIfNull(builder);
        GetOrCreateWindowOptions(builder).ShutdownMode = mode;
        return builder;
    }

    /// <summary>
    /// Configures the behind-window OS vibrancy material on the primary desktop window
    /// (e.g., macOS <c>NSGlassEffectView</c> / <c>NSVisualEffectView</c>, or <c>M9</c> Mica/Wayland blur).
    /// </summary>
    public static RaviaAppBuilder UseWindowMaterial(this RaviaAppBuilder builder, WindowMaterial material)
    {
        ArgumentNullException.ThrowIfNull(builder);
        GetOrCreateWindowOptions(builder).Material = material;
        return builder;
    }

    /// <summary>
    /// Opts the host swapchain into Extended Dynamic Range (<c>Rgba16Float</c> / HDR headroom with
    /// <c>kCGColorSpaceExtendedSRGB</c> on Apple Metal displays), degrading cleanly to SDR when unsupported.
    /// </summary>
    public static RaviaAppBuilder UseEdr(this RaviaAppBuilder builder, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        GetOrCreateWindowOptions(builder).EnableEdr = enabled;
        return builder;
    }

    /// <summary>
    /// Strongly-typed convenience helper opening a secondary window hosting a fresh <typeparamref name="TRoot"/> component.
    /// </summary>
    public static ValueTask<IRaviaWindow?> OpenWindowAsync<TRoot>(
        this IWindowManager windowManager,
        WindowCreateOptions options,
        CancellationToken cancellationToken = default)
        where TRoot : RaviaComponent, new()
    {
        ArgumentNullException.ThrowIfNull(windowManager);
        ArgumentNullException.ThrowIfNull(options);
        return windowManager.OpenWindowAsync(options, static () => new TRoot(), cancellationToken);
    }

    private static ExtendedWindowOptionsHolder GetOrCreateWindowOptions(RaviaAppBuilder builder)
    {
        if (s_windowOptions.TryGetValue(builder, out ExtendedWindowOptionsHolder? existing))
        {
            return existing;
        }

        var holder = new ExtendedWindowOptionsHolder();
        s_windowOptions.AddOrUpdate(builder, holder);
        _ = builder.SetHostExtension(holder);
        return holder;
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
    /// Supplies explicit command-line arguments scanned for <c>--renderer=auto|hardware|software|system-software</c>
    /// during startup policy resolution (<c>M14</c> <c>SW1</c>).
    /// </summary>
    /// <remarks>
    /// When omitted under <see cref="RaviaRendererMode.Auto"/>, the desktop host scans
    /// <see cref="Environment.GetCommandLineArgs"/>. Pass <see cref="Array.Empty{T}"/> in tests or
    /// embedded hosts to prevent host-runner flags from influencing renderer selection.
    /// </remarks>
    public static RaviaAppBuilder UseRendererArgs(this RaviaAppBuilder builder, string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(args);
        return builder.SetHostExtension(new RendererArgsHolder(args));
    }

    /// <summary>
    /// Registers a custom <see cref="IRendererFailureReporter"/> invoked if terminal startup renderer
    /// selection fails (<c>M14</c> <c>D7b</c>).
    /// </summary>
    /// <remarks>
    /// When omitted, interactive macOS GUI sessions default to <see cref="MacOsRendererFailureDialog.Instance"/>
    /// and headless / <c>--smoke-check</c> runs default to <see cref="ConsoleRendererFailureReporter"/>.
    /// </remarks>
    public static RaviaAppBuilder UseRendererFailureReporter(
        this RaviaAppBuilder builder,
        IRendererFailureReporter reporter)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(reporter);
        return builder.SetHostExtension(new RendererFailureReporterHolder(reporter));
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

    internal static bool TryGetRendererArgs(
        this RaviaAppConfiguration configuration,
        [MaybeNullWhen(false)] out string[] args)
    {
        if (configuration.TryGetHostExtension<RendererArgsHolder>(out RendererArgsHolder? holder))
        {
            args = holder.Args;
            return true;
        }

        args = null;
        return false;
    }

    internal static string[] ResolveCommandLineArgs(this RaviaAppConfiguration? configuration)
    {
        if (configuration is not null && configuration.TryGetRendererArgs(out string[]? explicitArgs))
        {
            return explicitArgs;
        }

        return Environment.GetCommandLineArgs();
    }

    internal static IRendererFailureReporter ResolveFailureReporter(
        this RaviaAppConfiguration? configuration,
        bool isInteractiveSession,
        IDesktopHostProvider? provider = null)
    {
        if (configuration is not null &&
            configuration.TryGetHostExtension<RendererFailureReporterHolder>(out RendererFailureReporterHolder? holder))
        {
            return holder.Reporter;
        }

        IDesktopHostProvider? activeProvider = RaviaApp.ResolveDesktopHostProvider(provider, configuration);
        if (activeProvider is not null)
        {
            return activeProvider.GetDefaultFailureReporter(isInteractiveSession);
        }

        return isInteractiveSession && OperatingSystem.IsMacOS()
            ? MacOsRendererFailureDialog.Instance
            : s_defaultConsoleFailureReporter;
    }

    internal static bool GetEdrEnabled(this RaviaAppConfiguration configuration) =>
        configuration.TryGetHostExtension<ExtendedWindowOptionsHolder>(out ExtendedWindowOptionsHolder? ext) && ext.EnableEdr;

    internal static WindowOptions ToWindowOptions(this RaviaAppConfiguration configuration)
    {
        SmokeCheckOptions? smokeOptions = configuration.TryGetSmokeCheckOptions(out SmokeCheckOptions parsed)
            ? parsed
            : null;
        _ = configuration.TryGetHostExtension<ExtendedWindowOptionsHolder>(out ExtendedWindowOptionsHolder? ext);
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
            DiagnosticsAuthToken: configuration.DiagnosticsAuthToken,
            MinLogicalWidth: ext?.MinLogicalWidth ?? 0f,
            MinLogicalHeight: ext?.MinLogicalHeight ?? 0f,
            MaxLogicalWidth: ext?.MaxLogicalWidth ?? 0f,
            MaxLogicalHeight: ext?.MaxLogicalHeight ?? 0f,
            InitialX: ext?.InitialX,
            InitialY: ext?.InitialY,
            InitialState: ext?.InitialState ?? WindowState.Normal,
            TitleBarStyle: ext?.TitleBarStyle ?? WindowTitleBarStyle.Default,
            Resizable: ext?.Resizable ?? true,
            EnableFileDrop: ext?.EnableFileDrop ?? false,
            CloseGuard: ext?.CloseGuard,
            ShutdownMode: ext?.ShutdownMode ?? WindowShutdownMode.OnLastWindowClose,
            CloseOnUnhandledEscape: ext?.CloseOnUnhandledEscape ?? true,
            Material: ext?.Material ?? WindowMaterial.None,
            EnableEdr: ext?.EnableEdr ?? false,
            RendererMode: configuration.RendererMode);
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
    public static int Run(RaviaAppBuilder builder) => RunBuilderCore(builder, explicitProvider: null);

    /// <summary>
    /// Runs a Ravia UI application configured via <see cref="RaviaAppBuilder"/> using an explicit
    /// <see cref="IDesktopHostProvider"/> without mutating <see cref="RaviaDesktopHostRegistry"/> (<c>M9.0</c> <c>D1</c>).
    /// </summary>
    /// <returns><c>0</c> on clean exit or passing smoke-check; non-zero on failure.</returns>
    public static int Run(RaviaAppBuilder builder, IDesktopHostProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return RunBuilderCore(builder, explicitProvider: provider);
    }

    private static int RunBuilderCore(RaviaAppBuilder builder, IDesktopHostProvider? explicitProvider)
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

        return RunCore(options, scene, config, explicitProvider);
    }

    /// <summary>
    /// Disposes registered <see cref="IRaviaPlugin"/> <see cref="IDisposable"/> instances in reverse registration order,
    /// isolating per-plugin failures so every remaining plugin still disposes cleanly before rethrowing.
    /// </summary>
    public static void DisposePluginsReverse(List<IDisposable> pluginDisposables)
    {
        ArgumentNullException.ThrowIfNull(pluginDisposables);
        Exception? firstFailure = null;
        List<Exception>? additionalFailures = null;
        try
        {
            for (int i = pluginDisposables.Count - 1; i >= 0; i--)
            {
                try
                {
                    pluginDisposables[i].Dispose();
                }
                catch (Exception ex)
                {
                    if (firstFailure is null)
                    {
                        firstFailure = ex;
                    }
                    else
                    {
                        additionalFailures ??= [firstFailure];
                        additionalFailures.Add(ex);
                    }
                }
            }
        }
        finally
        {
            pluginDisposables.Clear();
        }

        if (additionalFailures is not null)
        {
            throw new AggregateException(additionalFailures);
        }

        if (firstFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }
    }
}
