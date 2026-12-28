using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[CollectionDefinition("MacOsHostRegistry", DisableParallelization = true)]
public sealed class MacOsHostRegistryCollection;

[Collection("MacOsHostRegistry")]
public sealed class M9MacOsBaselineTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class RecordingNativeHostBackend : INativeHostBackend
    {
        public int AttachCount { get; private set; }
        public int DetachCount { get; private set; }
        public void SetUnderlayModeActive(bool active) => _ = active;
        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            _ = hostId;
            AttachCount++;
            surface.OnAttached((nint)0xFACE);
        }

        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            _ = hostId;
            _ = surface;
            _ = placement;
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            _ = hostId;
            DetachCount++;
            surface.OnDetached();
        }
    }

    private sealed class SmokeNativeSurface : INativeHostSurface
    {
        public nint NativeViewHandle => (nint)0x1234;
        public void OnAttached(nint parentContainerHandle) => _ = parentContainerHandle;
        public void OnPlacementUpdated(in NativeHostPlacement placement) => _ = placement;
        public void OnDetached() { }
    }

    private sealed class NativeHostSmokeRoot : RaviaComponent
    {
        private readonly SmokeNativeSurface _surface = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(64f) });
            Style hostStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
            _ = b.OpenNativeHost(in hostStyle, _surface, Id.Value, 1u);
            b.CloseNativeHost();
            b.CloseCol();
        }
    }

    private sealed class NativeHostFallbackBackend(ViewportMetrics metrics, INativeHostBackend nativeHostBackend) : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public INativeHostBackend? NativeHostBackend => nativeHostBackend;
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

    private sealed class NativeHostFallbackFrameRenderer(RaviaRendererInfo info) : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => info;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 128f, 64f, 128f, 64f);
            }

            return new RaviaRenderStats(1, 4, 2, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 4, 2, 0);
    }

    private sealed class NativeHostFallbackSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => false;
        public IFrameRenderer FrameRenderer { get; } = new NativeHostFallbackFrameRenderer(info);
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => info;
        public void Dispose() { }
    }

    private sealed class NativeHostFallbackProbe : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "FallbackOverlayGpu");
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);
        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            new NativeHostFallbackSession(selection.RendererInfo);
        public void Dispose() { }
    }

    private sealed class NativeHostFallbackProvider(INativeHostBackend nativeHostBackend) : IDesktopHostProvider
    {
        public string PlatformId => "native-host-fallback-test";
        public string PackageId => "Ravia.Host.NativeHostFallbackTest";
        public bool UsesNativeGpuContext => false;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new NativeHostFallbackBackend(ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f), nativeHostBackend);
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            new NativeHostFallbackProbe();
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }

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

        var handle = new RaviaNativeSurfaceHandle(RaviaSurfaceKind.X11, (nint)0x0040_0001, (nint)0x9000);
        RaviaSurfaceDesc x11Desc = handle.ToSurfaceDesc(RaviaPresentMode.FifoVsync, 800, 600, 2f, RaviaSurfaceFlags.EnableEdr);
        Assert.Equal((nint)0x0040_0001, x11Desc.NativeHandlePrimary);
        Assert.Equal((nint)0x9000, x11Desc.NativeHandleSecondary);
        Assert.Equal(RaviaSurfaceKind.X11, x11Desc.Kind);
        Assert.Equal(800u, x11Desc.PhysicalWidth);
        Assert.Equal(600u, x11Desc.PhysicalHeight);
        Assert.Equal(2f, x11Desc.DpiScale);
        Assert.Equal(RaviaSurfaceFlags.EnableEdr, x11Desc.Flags);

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
    public void MF8_ExtractedMacOsLiveGuiSmokeAndEmbeddedParity()
    {
        Assert.Equal("macos", MacOsDesktopHostInfo.PlatformId);
        Assert.Equal("Ravia.Host.MacOS", MacOsDesktopHostInfo.PackageId);
        Assert.Equal("osx-arm64", MacOsDesktopHostInfo.PrimaryRid);
        Assert.Equal("macos", MacOsDesktopHostProvider.Instance.PlatformId);
        Assert.Equal("Ravia.Host.MacOS", MacOsDesktopHostProvider.Instance.PackageId);
        Assert.True(MacOsDesktopHostProvider.Instance.UsesNativeGpuContext);

        // Verify Ravia.Host.MacOS and Ravia.Host.MacOS.Tests never reference sibling OS hosts.
        string repoRoot = FindRepoRoot();
        string macHostCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "Ravia.Host.MacOS.csproj"));
        string macTestsCsproj = File.ReadAllText(Path.Combine(repoRoot, "tests", "Ravia.Host.MacOS.Tests", "Ravia.Host.MacOS.Tests.csproj"));
        foreach (string sibling in new[] { "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android" })
        {
            Assert.DoesNotContain(sibling, macHostCsproj, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(sibling, macTestsCsproj, StringComparison.OrdinalIgnoreCase);
        }

        // Post-extraction buffer accounting via ICpuBitmapPresenter.ActiveBufferCount (no concrete type check in Ravia.Host).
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
            Assert.Equal(2, macPresenter.ActiveBufferCount);
            using var macCpuRenderer = new CpuFrameRenderer(context, producer, macPresenter);
            Assert.Equal(2, macCpuRenderer.ActiveCpuPixelBufferCount);
        }

        RaviaDesktopHostRegistry.ResetForTesting();
        try
        {
            Func<RaviaAppBuilder, int> legacyBuilderEntry = RaviaApp.Run;
            Func<WindowOptions, IRaviaScene, int> legacySceneEntry = RaviaApp.Run;
            Assert.NotNull(legacyBuilderEntry);
            Assert.NotNull(legacySceneEntry);

            RaviaAppConfiguration config = RaviaAppBuilder.Create()
                .UseWindowTitle("MacExtractedBaseline")
                .UseRoot<MinimalBaselineRoot>()
                .BuildConfiguration();

            // Post-extraction: Ravia.Host itself has NO built-in Mac dialog fallback when provider is null;
            // MacOsDesktopHostProvider supplies MacOsRendererFailureDialog.Instance on interactive macOS.
            Assert.IsType<ConsoleRendererFailureReporter>(
                config.ResolveFailureReporter(isInteractiveSession: true, provider: null));
            if (OperatingSystem.IsMacOS())
            {
                Assert.Same(
                    MacOsRendererFailureDialog.Instance,
                    config.ResolveFailureReporter(isInteractiveSession: true, provider: MacOsDesktopHostProvider.Instance));
                Assert.IsType<ConsoleRendererFailureReporter>(
                    config.ResolveFailureReporter(isInteractiveSession: false, provider: MacOsDesktopHostProvider.Instance));
            }

            // WarmupShaderCache works via MacOsDesktopHostProvider (Auto + SoftwareOnly skip) and headless null provider.
            var warmupScene = new ComponentScene<MinimalBaselineRoot>(new MinimalBaselineRoot());
            Assert.Equal(0, RaviaApp.WarmupShaderCache(warmupScene, RaviaRendererMode.Auto, provider: MacOsDesktopHostProvider.Instance));
            Assert.Equal(0, RaviaApp.WarmupShaderCache(warmupScene, RaviaRendererMode.SoftwareOnly, provider: MacOsDesktopHostProvider.Instance));
            Assert.Equal(0, RaviaApp.WarmupShaderCache(warmupScene, RaviaRendererMode.Auto, provider: null));

            // Real RaviaSoftwareRenderer + CpuFrameRenderer through custom provider passes EvaluateCpuSmokeGates.
            var realCpuProvider = new NativeCpuSmokeProvider();
            int realCpuSmokeRc = RunCapturingStdout(
                () => RaviaApp.Run(
                    RaviaAppBuilder.Create()
                        .UseSmokeCheck(enabled: true)
                        .UseRendererArgs(["--renderer=software"])
                        .UseRoot<MinimalBaselineRoot>(),
                    realCpuProvider),
                out string cpuTelemetry);
            Assert.Equal(0, realCpuSmokeRc);
            Assert.Contains("Mode=ProviderCpuWindow (native-cpu-test)", cpuTelemetry, StringComparison.Ordinal);
            Assert.Contains("BuiltInCpu", cpuTelemetry, StringComparison.Ordinal);
            Assert.Contains("WgpuInitialized=False", cpuTelemetry, StringComparison.Ordinal);

            // Guardrails: native GPU/CPU providers returning null surface/renderer must fail fast.
            int nullSurfaceGpuRc = RunCapturingStderr(
                () => RaviaApp.Run(
                    RaviaAppBuilder.Create()
                        .UseSmokeCheck(enabled: true)
                        .UseRendererArgs(["--renderer=hardware"])
                        .UseRoot<MinimalBaselineRoot>(),
                    new NullSurfaceNativeGpuProvider()),
                out string nullSurfaceErr);
            Assert.Equal(1, nullSurfaceGpuRc);
            Assert.Contains("requires a live GpuSurface", nullSurfaceErr, StringComparison.Ordinal);

            int nullCpuRc = RunCapturingStderr(
                () => RaviaApp.Run(
                    RaviaAppBuilder.Create()
                        .UseSmokeCheck(new SmokeCheckOptions(VerifyAggressiveImageTrim: true))
                        .UseRendererArgs(["--renderer=software"])
                        .UseRoot<MinimalBaselineRoot>(),
                    new NullCpuRendererNativeCpuProvider()),
                out string nullCpuErr);
            Assert.Equal(1, nullCpuRc);
            Assert.Contains("requires a live CpuFrameRenderer", nullCpuErr, StringComparison.Ordinal);

            // Backend-provided NativeHostBackend is retained and attached when no plugin overrides it.
            var recordedOverlay = new RecordingNativeHostBackend();
            int nativeHostFallbackRc = RunCapturingStdout(
                () => RaviaApp.Run(
                    RaviaAppBuilder.Create()
                        .UseSmokeCheck(enabled: true)
                        .UseRoot<NativeHostSmokeRoot>(),
                    new NativeHostFallbackProvider(recordedOverlay)),
                out _);
            Assert.Equal(0, nativeHostFallbackRc);
            Assert.True(recordedOverlay.AttachCount > 0);
            Assert.Equal(recordedOverlay.AttachCount, recordedOverlay.DetachCount);

            // Live extracted macOS Apple Silicon GPU + forced CPU smoke checks + embedded RaviaView parity.
            // AppKit requires NSWindow/NSView instantiation on the OS main thread (pthread_main_np() == 1),
            // whereas xUnit executes tests on worker threads; run a self-cleaning child console executable so
            // Main() runs on the true macOS main thread AND proves buildTransitive auto-registration end-to-end.
            if (OperatingSystem.IsMacOS() && MacOsDesktopHostProvider.Instance.IsGuiSessionAvailable())
            {
                RunLiveMainThreadMacOsSmokeSubprocess(repoRoot);
            }
        }
        finally
        {
            RaviaDesktopHostRegistry.ResetForTesting();
        }
    }

    private void RunLiveMainThreadMacOsSmokeSubprocess(string repoRoot)
    {
        string macProj = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "Ravia.Host.MacOS.csproj");
        string macTargets = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "buildTransitive", "Ravia.Host.MacOS.targets");
        string tempBase = OperatingSystem.IsMacOS() ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-m9-1d-smoke-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);
            string csprojPath = Path.Combine(tempRoot, "MacLiveSmoke.csproj");
            File.WriteAllText(
                csprojPath,
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15.0</LangVersion>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <NuGetAudit>false</NuGetAudit>
                    <RaviaNativeMode>Source</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{{macProj}}" />
                  </ItemGroup>
                  <Import Project="{{macTargets}}" />
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(tempRoot, "Program.cs"),
                """
                using Ravia;
                using Ravia.Bridge;
                using Ravia.Host;
                using Ravia.Host.MacOS;

                string mode = args.Length > 0 ? args[0] : "gpu";
                if (mode == "cpu")
                {
                    // Unchanged legacy RaviaApp.Run(builder) relies on buildTransitive [ModuleInitializer] auto-registration!
                    return RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseWindowTitle("M9.1D Extracted Mac CPU Smoke")
                            .UseSmokeCheck(new SmokeCheckOptions(
                                AwaitInitialImages: false,
                                MaxExpectedDrawCalls: 4u,
                                MaxIdleFootprintMiB: 120.0,
                                MaxActiveFootprintMiB: 140.0,
                                VerifyAggressiveImageTrim: true))
                            .UseRendererArgs(["--renderer=software"])
                            .UseRoot<SmokeRoot>());
                }

                if (mode == "gpu")
                {
                    // Warm Metal pipeline & CoreCLR JIT first (mirrors Makefile aot-check --warmup-shader-cache).
                    int warmRc = RaviaApp.WarmupShaderCache(
                        new ComponentScene<SmokeRoot>(new SmokeRoot()),
                        RaviaRendererMode.Auto);
                    if (warmRc != 0)
                    {
                        return warmRc;
                    }

                    return RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseWindowTitle("M9.1D Extracted Mac GPU Smoke")
                            .UseSmokeCheck(new SmokeCheckOptions(
                                AwaitInitialImages: false,
                                MaxExpectedDrawCalls: 1u,
                                MaxIdleFootprintMiB: 160.0,
                                MaxActiveFootprintMiB: 180.0,
                                VerifyAggressiveImageTrim: true))
                            .UseRendererArgs(["--renderer=hardware"])
                            .UseRoot<SmokeRoot>());
                }

                if (mode == "embedded")
                {
                    using var embeddedView = RaviaView.Create<SmokeRoot>(320f, 200f);
                    if (embeddedView.Handle == 0)
                    {
                        Console.Error.WriteLine("EMBEDDED_HANDLE_ZERO");
                        return 10;
                    }

                    if (!embeddedView.HostContext.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? embMac) ||
                        embMac.NsWindowHandle != 0 ||
                        embMac.NsViewHandle != embeddedView.Handle ||
                        embMac.WindowGeneration <= 0)
                    {
                        Console.Error.WriteLine("EMBEDDED_MAC_CONTEXT_INVALID");
                        return 11;
                    }

                    if (!embeddedView.HostContext.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? embLife) ||
                        embLife.IsClosed)
                    {
                        Console.Error.WriteLine("EMBEDDED_LIFECYCLE_INVALID");
                        return 12;
                    }

                    embeddedView.Dispose();
                    if (!embLife.IsClosed || embMac.NsViewHandle != 0)
                    {
                        Console.Error.WriteLine("EMBEDDED_DISPOSE_INVALID");
                        return 13;
                    }

                    Console.WriteLine($"EMBEDDED_OK gen={embMac.WindowGeneration}");
                    return 0;
                }

                return 99;

                file sealed class SmokeRoot : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b)
                    {
                        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(64f) });
                        _ = b.Text(Style.Default, "MacBaseline"u8);
                        b.CloseCol();
                    }
                }
                """);

            (int buildExit, string buildOut) = RunProcess(
                "dotnet",
                $"build \"{csprojPath}\" -c Release -nr:false -p:RaviaNativeMode=Source",
                tempRoot);
            Assert.True(buildExit == 0, $"Live macOS smoke harness build failed ({buildExit}):\n{buildOut}");

            string dllPath = Path.Combine(tempRoot, "bin", "Release", "net11.0", "MacLiveSmoke.dll");
            Assert.True(File.Exists(dllPath), $"Expected smoke runner assembly at {dllPath}");

            // Temp project lives outside the repo Directory.Build.targets tree, so stage the exact native dylib
            // selected by the active test configuration (Prebuilt runtimes/osx-arm64/native/ or Source root output).
            string testRootDylib = Path.Combine(AppContext.BaseDirectory, "libravia_native.dylib");
            string testPrebuiltDylib = Path.Combine(AppContext.BaseDirectory, "runtimes", "osx-arm64", "native", "libravia_native.dylib");
            string releaseDylib = Path.Combine(repoRoot, "native", "target", "release", "libravia_native.dylib");
            string debugDylib = Path.Combine(repoRoot, "native", "target", "debug", "libravia_native.dylib");
            string dylibSrc = ResolveSelectedNativeDylibPath(testRootDylib, testPrebuiltDylib, releaseDylib, debugDylib);
            Assert.True(File.Exists(dylibSrc), $"Expected built native dylib at {dylibSrc}");
            File.Copy(dylibSrc, Path.Combine(Path.GetDirectoryName(dllPath)!, "libravia_native.dylib"), overwrite: true);

            (int cpuExit, string cpuOut) = RunProcess("dotnet", $"\"{dllPath}\" cpu", tempRoot);
            output.WriteLine("=== M9.1D Extracted Mac CPU Smoke ===\n" + cpuOut);
            Assert.True(cpuExit == 0, $"Live macOS CPU smoke failed ({cpuExit}):\n{cpuOut}");
            Assert.Contains("[Ravia M14 SmokeCheck] Mode=MacOsCpuWindow", cpuOut, StringComparison.Ordinal);
            Assert.Contains("WgpuInitialized=False, HasMetalLayer=False", cpuOut, StringComparison.Ordinal);
            Assert.Contains("SW2 ThemeSwap:         PASS", cpuOut, StringComparison.Ordinal);
            Assert.Contains("GC Bytes/24f:          0 B", cpuOut, StringComparison.Ordinal);

            (int gpuExit, string gpuOut) = RunProcess("dotnet", $"\"{dllPath}\" gpu", tempRoot);
            output.WriteLine("=== M9.1D Extracted Mac GPU Smoke ===\n" + gpuOut);
            Assert.True(gpuExit == 0, $"Live macOS GPU smoke failed ({gpuExit}):\n{gpuOut}");
            Assert.Contains("[Ravia M0 SmokeCheck] Mode=MetalWindow", gpuOut, StringComparison.Ordinal);
            Assert.Contains("OS AppKit IPC:", gpuOut, StringComparison.Ordinal);
            Assert.Contains("Live Idle Frames:      0", gpuOut, StringComparison.Ordinal);
            Assert.Contains("O(1) ThemeSwap:        PASS", gpuOut, StringComparison.Ordinal);
            Assert.Contains("GC Bytes/120f:         0 B", gpuOut, StringComparison.Ordinal);

            (int embExit, string embOut) = RunProcess("dotnet", $"\"{dllPath}\" embedded", tempRoot);
            output.WriteLine("=== M9.1D Extracted Mac Embedded RaviaView ===\n" + embOut);
            Assert.True(embExit == 0, $"Live macOS embedded RaviaView parity failed ({embExit}):\n{embOut}");
            Assert.Contains("EMBEDDED_OK", embOut, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static (int ExitCode, string CombinedOutput) RunProcess(string fileName, string arguments, string workingDirectory)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new TimeoutException($"Process '{fileName} {arguments}' timed out after 120s.");
        }

        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult());
    }

    private static int RunCapturingStdout(Func<int> run, out string stdout)
    {
        TextWriter origOut = Console.Out;
        using var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            return run();
        }
        finally
        {
            Console.SetOut(origOut);
            stdout = sw.ToString();
        }
    }

    private static int RunCapturingStderr(Func<int> run, out string stderr)
    {
        TextWriter origErr = Console.Error;
        using var sw = new StringWriter();
        Console.SetError(sw);
        try
        {
            return run();
        }
        finally
        {
            Console.SetError(origErr);
            stderr = sw.ToString();
        }
    }

    internal static string ResolveSelectedNativeDylibPath(
        string testRootDylib,
        string testPrebuiltDylib,
        string releaseDylib,
        string debugDylib)
    {
        if (File.Exists(testRootDylib))
        {
            return testRootDylib;
        }

        if (File.Exists(testPrebuiltDylib))
        {
            return testPrebuiltDylib;
        }

        if (File.Exists(releaseDylib))
        {
            return releaseDylib;
        }

        return debugDylib;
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
