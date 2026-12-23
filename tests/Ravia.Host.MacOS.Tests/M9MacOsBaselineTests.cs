using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[CollectionDefinition("MacOsHostRegistry", DisableParallelization = true)]
public sealed class MacOsHostRegistryCollection;

[Collection("MacOsHostRegistry")]
public sealed class M9MacOsBaselineTests
{
    private sealed class MinimalBaselineRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(64f) });
            _ = b.Text(Style.Default, "MacBaseline"u8);
            b.CloseCol();
        }
    }

    private sealed class NativeCpuProviderBackend(ViewportMetrics metrics) : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public ViewportMetrics CurrentMetrics => metrics;
        public bool ShouldClose => false;
        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public void RequestClose() { }
        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
        public void Dispose() { }
    }

    private sealed class NativeCpuRendererSession(
        RaviaSoftwareRenderer producer,
        OneBufferPresenter presenter,
        CpuFrameRenderer cpuRenderer,
        RaviaRendererInfo info) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => true;
        public IFrameRenderer FrameRenderer => cpuRenderer;
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => cpuRenderer;
        public RaviaRendererInfo RendererInfo => info;
        public void Dispose()
        {
            cpuRenderer.Dispose();
            presenter.Dispose();
            producer.Dispose();
        }
    }

    private sealed class NativeCpuStartupProbe : IDesktopRendererStartupProbe
    {
        private RaviaSoftwareRenderer? _producer;
        private OneBufferPresenter? _presenter;
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.DeviceCreation, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes)
        {
            var opts = new RaviaSoftwareRendererOptions
            {
                Width = physicalWidth,
                Height = physicalHeight,
                PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
                MaxImageCacheBytes = maxImageCacheBytes,
            };
            _producer = new RaviaSoftwareRenderer(in opts);
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "NativeSoftware");
        }

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = dpiScale;
            _presenter = new OneBufferPresenter();
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "OneBuffer");
        }

        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale)
        {
            _ = dpiScale;
            RaviaSoftwareRenderer producer = _producer!;
            OneBufferPresenter presenter = _presenter!;
            _producer = null;
            _presenter = null;
            var cpu = new CpuFrameRenderer(context!, producer, presenter, selection.RendererInfo);
            return new NativeCpuRendererSession(producer, presenter, cpu, selection.RendererInfo);
        }

        public void Dispose()
        {
            _presenter?.Dispose();
            _producer?.Dispose();
        }
    }

    private sealed class NativeCpuSmokeProvider : IDesktopHostProvider
    {
        public string PlatformId => "native-cpu-test";
        public string PackageId => "Ravia.Host.NativeCpuTest";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new NativeCpuProviderBackend(ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f));
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            new NativeCpuStartupProbe();
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }

    private sealed class StubHardwareFrameRenderer(RaviaRendererInfo info) : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => info;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, 4, 2, 0);
        public RaviaRenderStats RedrawCached() => new(1, 4, 2, 0);
    }

    private sealed class NullSurfaceHardwareSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => false;
        public IFrameRenderer FrameRenderer { get; } = new StubHardwareFrameRenderer(info);
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => info;
        public void Dispose() { }
    }

    private sealed class NullSurfaceHardwareProbe : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "NullSurfaceGpu");
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);
        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            new NullSurfaceHardwareSession(selection.RendererInfo);
        public void Dispose() { }
    }

    private sealed class NullSurfaceNativeGpuProvider : IDesktopHostProvider
    {
        public string PlatformId => "native-null-surface-test";
        public string PackageId => "Ravia.Host.NativeNullSurfaceTest";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new NativeCpuProviderBackend(ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f));
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            new NullSurfaceHardwareProbe();
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }

    private sealed class NullCpuRendererSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => true;
        public IFrameRenderer FrameRenderer { get; } = new StubHardwareFrameRenderer(info);
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => info;
        public void Dispose() { }
    }

    private sealed class NullCpuRendererProbe : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.DeviceCreation, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "NullCpuRenderer");
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "NullCpuPresenter");
        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            new NullCpuRendererSession(selection.RendererInfo);
        public void Dispose() { }
    }

    private sealed class NullCpuRendererNativeCpuProvider : IDesktopHostProvider
    {
        public string PlatformId => "native-null-cpu-test";
        public string PackageId => "Ravia.Host.NativeNullCpuTest";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new NativeCpuProviderBackend(ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f));
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            new NullCpuRendererProbe();
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }
    private sealed class OneBufferPresenter : ICpuBitmapPresenter
    {
        public uint PresentedWidth => 64;
        public uint PresentedHeight => 64;
        public float DpiScale => 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;
        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale) => RaviaStatus.Ok;
        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale) { }
        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    [Fact]
    public void MF2_D2_SurfaceDescLayoutOffsetsAndNativeInvalidHandleRejection()
    {
        Assert.Equal(0u, (uint)RaviaSurfaceKind.None);
        Assert.Equal(1u, (uint)RaviaSurfaceKind.CoreAnimationLayer);
        Assert.Equal(2u, (uint)RaviaSurfaceKind.AndroidNativeWindow);
        Assert.Equal(3u, (uint)RaviaSurfaceKind.Win32);
        Assert.Equal(4u, (uint)RaviaSurfaceKind.Wayland);
        Assert.Equal(5u, (uint)RaviaSurfaceKind.X11);

        if (nint.Size == 8)
        {
            Assert.Equal(40, Unsafe.SizeOf<RaviaSurfaceDesc>());
            Assert.Equal(0, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandlePrimary)));
            Assert.Equal(8, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.NativeHandleSecondary)));
            Assert.Equal(16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
            Assert.Equal(20, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PresentMode)));
            Assert.Equal(24, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalWidth)));
            Assert.Equal(28, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.PhysicalHeight)));
            Assert.Equal(32, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));
            Assert.Equal(36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));
        }

        // RaviaNativeSurfaceHandle builds matching RaviaSurfaceDesc.
        var handle = new RaviaNativeSurfaceHandle(RaviaSurfaceKind.X11, (nint)0x0040_0001, (nint)0x9000);
        RaviaSurfaceDesc x11Desc = handle.ToSurfaceDesc(RaviaPresentMode.FifoVsync, 800, 600, 2f, RaviaSurfaceFlags.EnableEdr);
        Assert.Equal((nint)0x0040_0001, x11Desc.NativeHandlePrimary);
        Assert.Equal((nint)0x9000, x11Desc.NativeHandleSecondary);
        Assert.Equal(RaviaSurfaceKind.X11, x11Desc.Kind);
        Assert.Equal(800u, x11Desc.PhysicalWidth);
        Assert.Equal(600u, x11Desc.PhysicalHeight);
        Assert.Equal(2f, x11Desc.DpiScale);
        Assert.Equal(RaviaSurfaceFlags.EnableEdr, x11Desc.Flags);

        // Native FFI rejects None, unknown, cross-OS, zero-dim, bad-DPI, and Apple non-zero secondary before unsafe conversion.
        RaviaSurfaceDesc[] invalidDescriptors =
        [
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.None, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle((RaviaSurfaceKind)99, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.Win32, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.Wayland, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.X11, (nint)0x0040_0001, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, (nint)0x2000).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 0, 64, 1f),
            new RaviaNativeSurfaceHandle(RaviaSurfaceKind.CoreAnimationLayer, (nint)0x1000, 0).ToSurfaceDesc(RaviaPresentMode.FifoVsync, 64, 64, float.NaN),
        ];

        for (int i = 0; i < invalidDescriptors.Length; i++)
        {
            RaviaSurfaceDesc bad = invalidDescriptors[i];
            RaviaNativeException ex = Assert.Throws<RaviaNativeException>(() =>
            {
                using var _ = new RaviaGpuSurface(in bad);
            });
            Assert.Equal(RaviaStatus.InvalidArgument, ex.Status);
        }
    }

    [Fact]
    public void MF8_MacOsStubMetadataIsolationAndCpuBufferAccountingBaseline()
    {
        Assert.Equal("macos", MacOsDesktopHostInfo.PlatformId);
        Assert.Equal("Ravia.Host.MacOS", MacOsDesktopHostInfo.PackageId);
        Assert.Equal("osx-arm64", MacOsDesktopHostInfo.PrimaryRid);

        // Verify Ravia.Host.MacOS and Ravia.Host.MacOS.Tests never reference sibling Windows/Linux hosts.
        string repoRoot = FindRepoRoot();
        string macHostCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "Ravia.Host.MacOS.csproj"));
        string macTestsCsproj = File.ReadAllText(Path.Combine(repoRoot, "tests", "Ravia.Host.MacOS.Tests", "Ravia.Host.MacOS.Tests.csproj"));
        foreach (string sibling in new[] { "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android" })
        {
            Assert.DoesNotContain(sibling, macHostCsproj, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(sibling, macTestsCsproj, StringComparison.OrdinalIgnoreCase);
        }

        // Pre-extraction baseline: CpuFrameRenderer reports 1 buffer for a 1-buffer presenter and 2 for MacOsCpuBitmapPresenter.
        using var context = new RaviaGpuContext();
        var swOpts = new RaviaSoftwareRendererOptions
        {
            Width = 64,
            Height = 64,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
        };
        using var producer = new RaviaSoftwareRenderer(in swOpts);
        using var fakePresenter = new OneBufferPresenter();
        using var fakeCpuRenderer = new CpuFrameRenderer(context, producer, fakePresenter);
        Assert.Equal(1, fakeCpuRenderer.ActiveCpuPixelBufferCount);

        if (OperatingSystem.IsMacOS())
        {
            using var macPresenter = MacOsCpuBitmapPresenter.CreateDetached(64, 64, dpiScale: 1f);
            using var macCpuRenderer = new CpuFrameRenderer(context, producer, macPresenter);
            Assert.Equal(2, macCpuRenderer.ActiveCpuPixelBufferCount);
        }

        // Unchanged provider-less Mac legacy startup & warmup contract:
        // 1-arg RaviaApp.Run(builder) and 2-arg RaviaApp.Run(options, scene) signatures remain intact,
        // empty registry falls back to built-in Mac host (null provider + MacOsRendererFailureDialog),
        // and built-in CAMetalLayer/headless shader warmup succeeds with zero IDesktopHostProvider.
        RaviaDesktopHostRegistry.ResetForTesting();
        try
        {
            Func<RaviaAppBuilder, int> legacyBuilderEntry = RaviaApp.Run;
            Func<WindowOptions, IRaviaScene, int> legacySceneEntry = RaviaApp.Run;
            Assert.NotNull(legacyBuilderEntry);
            Assert.NotNull(legacySceneEntry);

            RaviaAppConfiguration config = RaviaAppBuilder.Create()
                .UseWindowTitle("MacLegacyBaseline")
                .UseRoot<MinimalBaselineRoot>()
                .BuildConfiguration();

            Assert.False(RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? defaultProvider));
            Assert.Null(defaultProvider);
            Assert.Null(RaviaApp.ResolveDesktopHostProvider(explicitProvider: null, config));

            if (OperatingSystem.IsMacOS())
            {
                Assert.Same(
                    MacOsRendererFailureDialog.Instance,
                    config.ResolveFailureReporter(isInteractiveSession: true, provider: null));
                Assert.IsType<ConsoleRendererFailureReporter>(
                    config.ResolveFailureReporter(isInteractiveSession: false, provider: null));
            }

            var warmupScene = new ComponentScene<MinimalBaselineRoot>(new MinimalBaselineRoot());
            Assert.Equal(0, RaviaApp.WarmupShaderCache(warmupScene, RaviaRendererMode.Auto, provider: null));
            Assert.Equal(0, RaviaApp.WarmupShaderCache(warmupScene, RaviaRendererMode.SoftwareOnly, provider: null));

            // Real RaviaSoftwareRenderer + CpuFrameRenderer through IDesktopHostProvider smoke check
            // passes EvaluateCpuSmokeGates and emits the telemetry consumed by NuGet verification scripts.
            var realCpuProvider = new NativeCpuSmokeProvider();
            string cpuTelemetry;
            int realCpuSmokeRc;
            TextWriter origOut = Console.Out;
            using (var cpuOut = new StringWriter())
            {
                Console.SetOut(cpuOut);
                try
                {
                    realCpuSmokeRc = RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseSmokeCheck(enabled: true)
                            .UseRendererArgs(["--renderer=software"])
                            .UseRoot<MinimalBaselineRoot>(),
                        realCpuProvider);
                }
                finally
                {
                    Console.SetOut(origOut);
                }

                cpuTelemetry = cpuOut.ToString();
            }

            Assert.Equal(0, realCpuSmokeRc);
            Assert.Contains("BuiltInCpu", cpuTelemetry, StringComparison.Ordinal);
            Assert.Contains("WgpuInitialized=False", cpuTelemetry, StringComparison.Ordinal);

            // Native GPU provider (UsesNativeGpuContext == true) reporting HardwareGpu with GpuSurface == null
            // MUST fail instead of silently passing through the managed-only benchmark fallback.
            var nullSurfaceGpuProvider = new NullSurfaceNativeGpuProvider();
            string nullSurfaceErr;
            int nullSurfaceGpuRc;
            TextWriter origErr = Console.Error;
            using (var gpuErr = new StringWriter())
            {
                Console.SetError(gpuErr);
                try
                {
                    nullSurfaceGpuRc = RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseSmokeCheck(enabled: true)
                            .UseRendererArgs(["--renderer=hardware"])
                            .UseRoot<MinimalBaselineRoot>(),
                        nullSurfaceGpuProvider);
                }
                finally
                {
                    Console.SetError(origErr);
                }

                nullSurfaceErr = gpuErr.ToString();
            }

            Assert.Equal(1, nullSurfaceGpuRc);
            Assert.Contains("requires a live GpuSurface", nullSurfaceErr, StringComparison.Ordinal);

            // Native CPU provider (UsesNativeGpuContext == true) reporting BuiltInCpu with CpuRenderer == null
            // MUST fail instead of bypassing VerifyAggressiveImageTrim checks.
            var nullCpuRendererProvider = new NullCpuRendererNativeCpuProvider();
            string nullCpuErr;
            int nullCpuRc;
            using (var cpuErr = new StringWriter())
            {
                Console.SetError(cpuErr);
                try
                {
                    nullCpuRc = RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseSmokeCheck(new SmokeCheckOptions(VerifyAggressiveImageTrim: true))
                            .UseRendererArgs(["--renderer=software"])
                            .UseRoot<MinimalBaselineRoot>(),
                        nullCpuRendererProvider);
                }
                finally
                {
                    Console.SetError(origErr);
                }

                nullCpuErr = cpuErr.ToString();
            }

            Assert.Equal(1, nullCpuRc);
            Assert.Contains("requires a live CpuFrameRenderer", nullCpuErr, StringComparison.Ordinal);
        }
        finally
        {
            RaviaDesktopHostRegistry.ResetForTesting();
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
