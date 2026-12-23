using System.Diagnostics.CodeAnalysis;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Immutable startup context passed to <see cref="IDesktopHostProvider.RunInteractive"/> (<c>M9.0</c> <c>D1</c>).
/// </summary>
/// <param name="Options">Resolved desktop window options.</param>
/// <param name="Scene">Primary scene to mount.</param>
/// <param name="AppConfiguration">Optional builder configuration supplying plugins, bridges, and overrides.</param>
public sealed record DesktopHostRunContext(
    WindowOptions Options,
    IRaviaScene Scene,
    RaviaAppConfiguration? AppConfiguration);

/// <summary>
/// Owns the selected GPU or built-in CPU renderer session created by an <see cref="IDesktopRendererStartupProbe"/>
/// for a desktop window (<c>M9.0</c> <c>D1</c>).
/// </summary>
public interface IDesktopWindowRendererSession : IDisposable
{
    /// <summary>True when startup selected Ravia's built-in <c>tiny-skia</c> CPU renderer.</summary>
    bool IsBuiltInCpu { get; }

    /// <summary>Active frame renderer driving <see cref="FrameLoopController"/>.</summary>
    IFrameRenderer FrameRenderer { get; }

    /// <summary>Active native GPU surface when <see cref="IsBuiltInCpu"/> is <c>false</c>; otherwise <c>null</c>.</summary>
    RaviaGpuSurface? GpuSurface { get; }

    /// <summary>Active CPU frame renderer when <see cref="IsBuiltInCpu"/> is <c>true</c>; otherwise <c>null</c>.</summary>
    CpuFrameRenderer? CpuRenderer { get; }

    /// <summary>Structured renderer backend and capability metadata recorded during selection.</summary>
    RaviaRendererInfo RendererInfo { get; }
}

/// <summary>
/// Disposable desktop startup probe pairing <see cref="IRendererStartupProbe"/> with session handoff
/// (<c>M9.0</c> <c>D1</c>).
/// </summary>
public interface IDesktopRendererStartupProbe : IRendererStartupProbe, IDisposable
{
    /// <summary>
    /// Transfers ownership of the winning GPU or CPU renderer/presenter resources into an
    /// <see cref="IDesktopWindowRendererSession"/> after <see cref="RaviaRendererSelector.Select"/> succeeds.
    /// Managed-only fake providers may receive <c>null</c> for <paramref name="context"/> when
    /// <see cref="IDesktopHostProvider.UsesNativeGpuContext"/> is <c>false</c>.
    /// </summary>
    IDesktopWindowRendererSession TakeSession(
        RaviaGpuContext? context,
        in RaviaRendererSelectionResult selection,
        float dpiScale);
}

/// <summary>
/// Thin, OS-owned desktop host provider contract (<c>M9.0</c> <c>D1</c>) implemented once per desktop OS
/// (<c>Ravia.Host.MacOS</c>, <c>Ravia.Host.Windows</c>, <c>Ravia.Host.Linux</c>) or by deterministic test fakes.
/// </summary>
/// <remarks>
/// Shared smoke-check measurements, assertions, renderer selection policy, and frame-loop orchestration
/// stay in <c>Ravia.Host</c>; providers supply only OS-specific window creation, event-pump execution,
/// GUI availability detection, native probes, failure reporting, and shader warmup surface hooks.
/// </remarks>
public interface IDesktopHostProvider
{
    /// <summary>Canonical lowercase desktop platform identifier (e.g., <c>"macos"</c>, <c>"windows"</c>, <c>"linux"</c>, <c>"fake"</c>).</summary>
    string PlatformId { get; }

    /// <summary>Owning NuGet/assembly package identifier (e.g., <c>"Ravia.Host.MacOS"</c>).</summary>
    string PackageId { get; }

    /// <summary>
    /// True when this provider requires a live native <see cref="RaviaGpuContext"/> during shared smoke checks
    /// (defaults to <c>true</c>; managed-only test fakes override to <c>false</c> to avoid loading native libraries).
    /// </summary>
    bool UsesNativeGpuContext => true;

    /// <summary>Returns <c>true</c> when an interactive desktop GUI session is available on the current host.</summary>
    bool IsGuiSessionAvailable();

    /// <summary>Runs the primary interactive desktop window loop until shutdown and returns the process exit code.</summary>
    int RunInteractive(DesktopHostRunContext context);

    /// <summary>
    /// Creates a native OS window backend for shared smoke-check or hosted runs.
    /// When <paramref name="createGpuSurface"/> is <c>false</c>, the backend must avoid initializing GPU layers.
    /// </summary>
    INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface);

    /// <summary>Creates a disposable OS startup probe bound to <paramref name="backend"/> for <see cref="RaviaRendererSelector"/>.</summary>
    IDesktopRendererStartupProbe CreateStartupProbe(
        INativeWindowBackend backend,
        WindowOptions options,
        ViewportMetrics metrics);

    /// <summary>Returns the default terminal renderer failure reporter for this OS host.</summary>
    IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession);

    /// <summary>
    /// Optionally creates a temporary OS-native GPU surface to pre-warm driver shader caches and invokes
    /// <paramref name="warmupSceneViewports"/> with that backend (no-op when unsupported or headless).
    /// </summary>
    void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports);
}

/// <summary>
/// Minimal OS event-pump seam (<c>M9.1D</c>) separating platform wait/pump/wakeup mechanics
/// (AppKit <c>NSApplication</c>, Win32 <c>MsgWaitForMultipleObjectsEx</c>, Wayland/X11 <c>poll</c>,
/// or deterministic test pumps) from shared multi-window scheduling in <c>Ravia.Host</c>.
/// </summary>
public interface IDesktopEventPump
{
    /// <summary>True when executing on the owning desktop UI event-loop thread.</summary>
    bool IsMainThread { get; }

    /// <summary>Thread-safely wakes a sleeping <see cref="WaitAndPumpEvents"/> call.</summary>
    void Wake();

    /// <summary>
    /// Clears any coalesced wakeup latch with a full memory barrier immediately before the scheduler
    /// rechecks pending queues and dirty flags so a concurrent background post racing sleep entry
    /// cannot observe a stale latch and skip waking the OS run loop.
    /// </summary>
    void ClearWakeupLatch();

    /// <summary>
    /// Blocks at 0.0% idle CPU until an OS or wakeup event arrives (or until <paramref name="timeoutSeconds"/>
    /// elapses when specified), then drains queued native events.
    /// </summary>
    void WaitAndPumpEvents(double? timeoutSeconds);

    /// <summary>Enters a zero-GC per-turn autorelease pool scope (no-op on non-Apple OSes).</summary>
    AutoreleasePoolScope EnterAutoreleasePool() => default;
}

/// <summary>
/// Thrown when an interactive desktop run lacks a registered <see cref="IDesktopHostProvider"/> or when
/// two distinct desktop host packages attempt to register as the default provider (<c>M9.0</c> <c>D1</c>).
/// </summary>
public sealed class DesktopHostProviderException : InvalidOperationException
{
    /// <summary>Creates a missing-provider or conflicting-provider exception with structured diagnostic metadata.</summary>
    public DesktopHostProviderException(
        string message,
        string? requestedRid = null,
        string? missingPackageId = null,
        IReadOnlyList<string>? conflictingPackageIds = null)
        : base(message)
    {
        RequestedRid = requestedRid;
        MissingPackageId = missingPackageId;
        ConflictingPackageIds = conflictingPackageIds ?? Array.Empty<string>();
    }

    /// <summary>Requested or inferred desktop runtime identifier (when known).</summary>
    public string? RequestedRid { get; }

    /// <summary>Recommended desktop host package identifier to reference (when missing).</summary>
    public string? MissingPackageId { get; }

    /// <summary>Conflicting desktop host package identifiers (when multiple default providers registered).</summary>
    public IReadOnlyList<string> ConflictingPackageIds { get; }
}

/// <summary>
/// Reflection-free, thread-safe registry holding the single process-default <see cref="IDesktopHostProvider"/>
/// registered by a head-only generated <c>[ModuleInitializer]</c> (<c>M9.0</c> <c>D1</c>).
/// </summary>
/// <remarks>
/// Explicit <see cref="RaviaApp.Run(WindowOptions, IRaviaScene, IDesktopHostProvider)"/>,
/// <see cref="RaviaApp.Run(RaviaAppBuilder, IDesktopHostProvider)"/>, and
/// <see cref="RaviaAppBuilderDesktopHostExtensions.UseDesktopHostProvider"/> calls never mutate this registry.
/// </remarks>
public static class RaviaDesktopHostRegistry
{
    private static readonly Lock s_lock = new();
    private static IDesktopHostProvider? s_defaultProvider;

    /// <summary>
    /// Registers <paramref name="provider"/> as the process-default desktop host provider.
    /// Re-registering the same <see cref="IDesktopHostProvider.PackageId"/> (case-insensitive) is idempotent;
    /// registering a distinct <see cref="IDesktopHostProvider.PackageId"/> throws <see cref="DesktopHostProviderException"/>
    /// naming both conflicting packages.
    /// </summary>
    public static void RegisterDefaultProvider(IDesktopHostProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (string.IsNullOrWhiteSpace(provider.PackageId))
        {
            throw new ArgumentException("Desktop host provider PackageId must not be empty.", nameof(provider));
        }

        lock (s_lock)
        {
            if (s_defaultProvider is null)
            {
                s_defaultProvider = provider;
                return;
            }

            if (string.Equals(s_defaultProvider.PackageId, provider.PackageId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string existingPkg = s_defaultProvider.PackageId;
            string incomingPkg = provider.PackageId;
            throw new DesktopHostProviderException(
                $"Conflicting default desktop host providers registered: '{existingPkg}' and '{incomingPkg}'. " +
                "Reference exactly one desktop host package per executable head or pass an explicit IDesktopHostProvider.",
                conflictingPackageIds: [existingPkg, incomingPkg]);
        }
    }

    /// <summary>Attempts to retrieve the currently registered default desktop host provider.</summary>
    public static bool TryGetDefaultProvider([MaybeNullWhen(false)] out IDesktopHostProvider provider)
    {
        lock (s_lock)
        {
            provider = s_defaultProvider;
            return provider is not null;
        }
    }

    /// <summary>
    /// Returns the registered default desktop host provider or throws <see cref="DesktopHostProviderException"/>
    /// naming <paramref name="requestedRid"/> and the recommended missing host package.
    /// </summary>
    public static IDesktopHostProvider GetRequiredDefaultProvider(string? requestedRid = null)
    {
        if (TryGetDefaultProvider(out IDesktopHostProvider? provider))
        {
            return provider;
        }

        string rid = string.IsNullOrWhiteSpace(requestedRid)
            ? System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier
            : requestedRid.Trim();
        string recommendedPkg = RecommendHostPackageForRid(rid);
        throw new DesktopHostProviderException(
            $"No desktop host provider is registered for target RID '{rid}'. " +
            $"Reference '{recommendedPkg}' in your executable project or pass an explicit IDesktopHostProvider to RaviaApp.Run.",
            requestedRid: rid,
            missingPackageId: recommendedPkg);
    }

    /// <summary>Infers the expected desktop host package ID for a desktop runtime identifier.</summary>
    public static string RecommendHostPackageForRid(string? rid)
    {
        if (string.IsNullOrWhiteSpace(rid))
        {
            return "Ravia.Host.MacOS | Ravia.Host.Windows | Ravia.Host.Linux";
        }

        string normalized = rid.Trim();
        if (normalized.StartsWith("osx", StringComparison.OrdinalIgnoreCase))
        {
            return "Ravia.Host.MacOS";
        }

        if (normalized.StartsWith("win", StringComparison.OrdinalIgnoreCase))
        {
            return "Ravia.Host.Windows";
        }

        if (normalized.StartsWith("linux", StringComparison.OrdinalIgnoreCase))
        {
            return "Ravia.Host.Linux";
        }

        return "Ravia.Host.MacOS | Ravia.Host.Windows | Ravia.Host.Linux";
    }

    internal static void ResetForTesting()
    {
        lock (s_lock)
        {
            s_defaultProvider = null;
        }
    }
}

/// <summary>
/// Fluent <see cref="RaviaAppBuilder"/> extensions for explicit per-run <see cref="IDesktopHostProvider"/> selection
/// (<c>M9.0</c> <c>D1</c>).
/// </summary>
public static class RaviaAppBuilderDesktopHostExtensions
{
    private sealed class DesktopHostProviderHolder(IDesktopHostProvider provider)
    {
        public IDesktopHostProvider Provider { get; } = provider;
    }

    /// <summary>
    /// Binds an explicit <see cref="IDesktopHostProvider"/> to this <paramref name="builder"/> without mutating
    /// <see cref="RaviaDesktopHostRegistry"/>.
    /// </summary>
    public static RaviaAppBuilder UseDesktopHostProvider(
        this RaviaAppBuilder builder,
        IDesktopHostProvider provider)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(provider);
        return builder.SetHostExtension(new DesktopHostProviderHolder(provider));
    }

    internal static bool TryGetDesktopHostProvider(
        this RaviaAppConfiguration? configuration,
        [MaybeNullWhen(false)] out IDesktopHostProvider provider)
    {
        if (configuration is not null &&
            configuration.TryGetHostExtension<DesktopHostProviderHolder>(out DesktopHostProviderHolder? holder))
        {
            provider = holder.Provider;
            return true;
        }

        provider = null;
        return false;
    }
}
