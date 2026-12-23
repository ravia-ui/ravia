using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Concrete macOS AppKit / Metal / CoreGraphics <see cref="IDesktopHostProvider"/> (<c>M9.1D</c> <c>D1</c>).
/// </summary>
public sealed class MacOsDesktopHostProvider : IDesktopHostProvider
{
    private static readonly ConsoleRendererFailureReporter s_consoleReporter = new();

    private MacOsDesktopHostProvider()
    {
    }

    /// <summary>Singleton macOS desktop host provider instance.</summary>
    public static MacOsDesktopHostProvider Instance { get; } = new();

    /// <inheritdoc />
    public string PlatformId => MacOsDesktopHostInfo.PlatformId;

    /// <inheritdoc />
    public string PackageId => MacOsDesktopHostInfo.PackageId;

    /// <inheritdoc />
    public bool UsesNativeGpuContext => true;

    /// <summary>
    /// Registers <see cref="Instance"/> as the process-default desktop host provider in
    /// <see cref="RaviaDesktopHostRegistry"/> (idempotent for <c>Ravia.Host.MacOS</c>).
    /// </summary>
    public static void RegisterDefaultDesktopHost() =>
        RaviaDesktopHostRegistry.RegisterDefaultProvider(Instance);

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public bool IsGuiSessionAvailable() =>
        IsSupportedMacOsHost() && MacOsWindowBackend.IsGuiSessionAvailable();

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public int RunInteractive(DesktopHostRunContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsSupportedMacOsHost())
        {
            Console.Error.WriteLine("Interactive macOS desktop host requires macOS arm64; use --smoke-check on headless platforms.");
            return 1;
        }

        using var windowManager = new MacOsWindowManager(context.Options, context.AppConfiguration);
        return windowManager.RunPrimary(context.Scene);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
        new MacOsWindowBackend(options, createMetalLayer: createGpuSurface);

    /// <inheritdoc />
    public IDesktopRendererStartupProbe CreateStartupProbe(
        INativeWindowBackend backend,
        WindowOptions options,
        ViewportMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend is not MacOsWindowBackend macBackend)
        {
            throw new ArgumentException(
                $"MacOsDesktopHostProvider requires a {nameof(MacOsWindowBackend)} instance, got '{backend.GetType().FullName}'.",
                nameof(backend));
        }

        return new MacOsRendererStartupProbe(macBackend, options, metrics);
    }

    /// <inheritdoc />
    public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
        isInteractiveSession && OperatingSystem.IsMacOS()
            ? MacOsRendererFailureDialog.Instance
            : s_consoleReporter;

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports)
    {
        ArgumentNullException.ThrowIfNull(warmupSceneViewports);
        if (IsSupportedMacOsHost())
        {
            ObjCRuntime.EnsureFrameworksLoaded();
            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint layerCls = ObjCRuntime.GetClass("CAMetalLayer");
                nint layer = ObjCRuntime.MsgSend_IntPtr(layerCls, ObjCRuntime.RegisterSelector("layer"));
                if (layer != 0)
                {
                    var desc = new RaviaSurfaceDesc
                    {
                        NativeHandlePrimary = layer,
                        NativeHandleSecondary = 0,
                        Kind = RaviaSurfaceKind.CoreAnimationLayer,
                        PresentMode = RaviaPresentMode.FifoVsync,
                        PhysicalWidth = 64,
                        PhysicalHeight = 64,
                        DpiScale = 1f,
                        Flags = RaviaSurfaceFlags.None,
                    };
                    using var surface = new RaviaGpuSurface(in desc);
                    warmupSceneViewports(surface);
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }

        using var headless = new RaviaHeadlessRenderer(64, 64);
        warmupSceneViewports(headless);
    }

    internal static bool IsSupportedMacOsHost() =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
}
