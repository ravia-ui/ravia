using System.Reflection;
using Acme.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M16.Tests;

/// <summary>
/// Focused in-process startup verification for <c>Ravia.Samples.M16</c>: proves the showcase
/// entry point, CLI parsing, tab/provider wiring, and software startup path succeed cleanly,
/// and that broken smoke contracts, null scene wiring, invalid renderer environment values,
/// and failing host startup paths are explicitly detected.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class M16StartupTests
{
    [Fact]
    public void M16Startup_EntryPointWarmupAndFullTabComposition_SucceedInSoftwareMode()
    {
        // 1. Exercise Program.cs top-level entry point directly in-process with software warmup.
        MethodInfo? entryPoint = typeof(M16ShowcaseCli).Assembly.EntryPoint;
        Assert.NotNull(entryPoint);
        object? rawResult = entryPoint!.Invoke(null, [new[] { "--renderer=software", "--warmup-shader-cache" }]);
        Assert.Equal(0, Assert.IsType<int>(rawResult));

        // 2. Verify CLI argument parsing and smoke-check options match Program.cs contracts.
        Assert.True(M16ShowcaseCli.IsWarmupOnly(["--warmup-shader-cache"]));
        Assert.True(M16ShowcaseCli.IsSmokeCheck(["--smoke-check"]));
        Assert.Equal(RaviaRendererMode.Auto, M16ShowcaseCli.ParseRendererModeArg([]));
        Assert.Equal(RaviaRendererMode.HardwareOnly, M16ShowcaseCli.ParseRendererModeArg(["--renderer=hardware"]));
        Assert.Equal(RaviaRendererMode.SoftwareOnly, M16ShowcaseCli.ParseRendererModeArg(["--renderer=software"]));
        Assert.True(M16ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.SoftwareOnly, envOverride: string.Empty));
        Assert.True(M16ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.Auto, envOverride: "software"));
        Assert.False(M16ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.Auto, envOverride: "hardware"));

        (string Arg, int ExpectedTab)[] tabCases =
        [
            ("--tab=shared", 0),
            ("--tab=a", 1),
            ("--tab=lane-a", 1),
            ("--tab=b", 2),
            ("--tab=lane-b", 2),
            ("--tab=c", 3),
            ("--tab=lane-c", 3),
            ("--tab=d", 4),
            ("--tab=lane-d", 4),
            ("--tab=e", 5),
            ("--tab=lane-e", 5),
        ];
        foreach ((string arg, int expectedTab) in tabCases)
        {
            Assert.Equal(expectedTab, M16ShowcaseCli.ParseTabArg([arg]));
        }

        WindowOptions smokeOpts = M16ShowcaseCli.CreateWindowOptions(["--smoke-check"], RaviaRendererMode.SoftwareOnly);
        Assert.True(smokeOpts.SmokeCheckMode);
        Assert.NotNull(smokeOpts.SmokeCheckOptions);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, smokeOpts.RendererMode);
        Assert.Equal(960f, smokeOpts.LogicalWidth);
        Assert.Equal(620f, smokeOpts.LogicalHeight);

        // 3. Verify the non-friend M16.0 startup smoke verifier passes.
        Assert.True(M16SyncSmokeVerifier.TryVerify(out string? failureReason), failureReason ?? "Unexpected smoke failure.");
        Assert.Null(failureReason);

        // 4. Exercise the REAL production Program.cs startup path (M16ShowcaseEntry.Run) across all 6 showcase tabs,
        //    verifying active tab, renderer mode, style provider attachment, and non-empty frame render.
        string[] tabArgs = ["--tab=shared", "--tab=a", "--tab=b", "--tab=c", "--tab=d", "--tab=e"];
        for (int tab = 0; tab < tabArgs.Length; tab++)
        {
            string[] cliArgs = ["--renderer=software", tabArgs[tab]];
            var probeHost = new StartupProbeDesktopHostProvider();
            using var stderr = new StringWriter();
            int exitCode = M16ShowcaseEntry.Run(cliArgs, probeHost, stderr);
            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(1, probeHost.InteractiveRunCount);
            Assert.Equal(tab, probeHost.LastActiveTab);
            Assert.Equal(RaviaRendererMode.SoftwareOnly, probeHost.LastRendererMode);
            Assert.False(probeHost.LastSmokeCheckMode);
            Assert.Same(
                tab == 3 ? LaneCControlStyleProviders.Default : M16FakeStyleProviders.Default,
                probeHost.LastStyleProvider);
            Assert.True(probeHost.LastRenderedNodeCount > 0u, $"Tab {tab} rendered 0 nodes during startup.");
            Assert.False(probeHost.LastFrameTruncated, $"Tab {tab} truncated frame arena during startup.");
        }

        // 5. Exercise the REAL production --smoke-check startup path end-to-end in software mode
        //    through RaviaApp.Run -> RaviaApp.RunProviderSmokeCheck -> RaviaSoftwareRenderer.
        var smokeHost = new NativeCpuSmokeHostProvider();
        using (var smokeStderr = new StringWriter())
        {
            int smokeExitCode = M16ShowcaseEntry.Run(["--renderer=software", "--smoke-check"], smokeHost, smokeStderr);
            Assert.Equal(0, smokeExitCode);
            Assert.Equal(string.Empty, smokeStderr.ToString());
            Assert.True(smokeHost.PresentedFrames > 0, "Expected --smoke-check software startup to present at least one frame.");
        }

        // 6. Verify demand-driven software startup settles with 0 idle frames.
        var idleShell = new M16ShowcaseShell(initialTab: 0, RaviaRendererMode.SoftwareOnly);
        using RaviaTestHost<M16ShowcaseShell> host = RaviaTestHost.Create(
            idleShell,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
            });
        idleShell.AttachHost(host.ComponentHost);
        host.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
        _ = host.PumpAndSettle();
        Assert.Equal(FrameStepKind.Idle, host.Controller.StepIfDirty().Kind);
    }

    [Fact]
    public void M16Startup_DetectsBrokenSmokeVerifierBadArgsInvalidEnvAndFailingHost()
    {
        // 1. Broken M16.0 smoke expectation MUST fail non-vacuously through the real M16ShowcaseEntry.Run path
        //    without ever invoking the desktop host.
        var unusedHost = new StartupProbeDesktopHostProvider();
        using var smokeErr = new StringWriter();
        int brokenSmokeExit = M16ShowcaseEntry.Run(
            ["--renderer=software", "--smoke-check"],
            unusedHost,
            smokeErr,
            injectBrokenSmokeExpectation: true);
        Assert.Equal(1, brokenSmokeExit);
        Assert.Equal(0, unusedHost.InteractiveRunCount);
        Assert.Contains("999", smokeErr.ToString(), StringComparison.Ordinal);

        // 2. Broken scene wiring (null shell) MUST throw ArgumentNullException immediately.
        Assert.Throws<ArgumentNullException>(() => new M16ShowcaseScene(null!));

        // 3. Broken startup host / renderer initialization through M16ShowcaseEntry.Run MUST fail non-zero
        //    and surface a structured failure report.
        var failingHost = new FailingStartupDesktopHostProvider();
        int failedExitCode = M16ShowcaseEntry.Run(["--renderer=software", "--tab=c"], failingHost);
        Assert.Equal(1, failedExitCode);
        Assert.Equal(1, failingHost.Reporter.ReportCount);
        Assert.Equal(RaviaRendererFailureStage.SoftwareInit, failingHost.Reporter.LastFailure.FailureStage);
        Assert.Contains("Simulated M16 software startup failure", failingHost.Reporter.LastFailure.Summary, StringComparison.Ordinal);

        // 4. Unknown --tab falls back to tab 0 through M16ShowcaseEntry.Run, while invalid RAVIA_RENDERER is flagged.
        var fallbackProbe = new StartupProbeDesktopHostProvider();
        Assert.Equal(0, M16ShowcaseEntry.Run(["--renderer=software", "--tab=does-not-exist"], fallbackProbe));
        Assert.Equal(0, fallbackProbe.LastActiveTab);
        Assert.Equal(RaviaRendererMode.Auto, M16ShowcaseCli.ParseRendererModeArg(["--renderer=bogus"]));

        RaviaRendererResolution invalidEnv = RaviaRendererPolicyResolver.Resolve(
            RaviaRendererMode.Auto,
            environmentValue: "bogus",
            forceSystemSoftwareAdapter: false);
        Assert.False(invalidEnv.IsEnvironmentValueValid);
        Assert.Equal(RaviaRendererMode.Auto, invalidEnv.EffectiveMode);
    }

    private sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int ReportCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            ReportCount++;
            LastFailure = failure;
        }
    }

    private sealed class StartupProbeDesktopHostProvider : IDesktopHostProvider
    {
        public string PlatformId => "m16-startup-probe";
        public string PackageId => "Ravia.Samples.M16.Tests";
        public bool UsesNativeGpuContext => false;
        public int InteractiveRunCount { get; private set; }
        public int LastActiveTab { get; private set; } = -1;
        public RaviaRendererMode LastRendererMode { get; private set; }
        public bool LastSmokeCheckMode { get; private set; }
        public IStyleProvider? LastStyleProvider { get; private set; }
        public uint LastRenderedNodeCount { get; private set; }
        public bool LastFrameTruncated { get; private set; }

        public bool IsGuiSessionAvailable() => false;

        public int RunInteractive(DesktopHostRunContext context)
        {
            InteractiveRunCount++;
            LastRendererMode = context.Options.RendererMode;
            LastSmokeCheckMode = context.Options.SmokeCheckMode;
            var m16Scene = Assert.IsType<M16ShowcaseScene>(context.Scene);
            LastActiveTab = m16Scene.Shell.ActiveTab;
            LastStyleProvider = m16Scene.Host.ActiveStyleProvider;
            using var arena = new FrameArena();
            ViewportMetrics viewport = ViewportMetrics.FromLogical(
                context.Options.LogicalWidth,
                context.Options.LogicalHeight,
                dpiScale: 1f);
            FrameBuilder fb = arena.BeginFrame(viewport.LogicalWidth, viewport.LogicalHeight, viewport.DpiScale);
            context.Scene.Render(ref fb, viewport);
            LastRenderedNodeCount = fb.NodeCount;
            LastFrameTruncated = fb.Truncated;
            context.Scene.UnmountScene();
            return (fb.NodeCount > 0u && !fb.Truncated) ? 0 : 1;
        }

        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            throw new NotSupportedException();

        public IDesktopRendererStartupProbe CreateStartupProbe(
            INativeWindowBackend backend,
            WindowOptions options,
            ViewportMetrics metrics) =>
            throw new NotSupportedException();

        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new RecordingFailureReporter();

        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports)
        {
        }
    }

    private sealed class FailingStartupDesktopHostProvider : IDesktopHostProvider
    {
        public RecordingFailureReporter Reporter { get; } = new();
        public string PlatformId => "m16-startup-failing";
        public string PackageId => "Ravia.Samples.M16.Tests";
        public bool UsesNativeGpuContext => false;

        public bool IsGuiSessionAvailable() => false;

        public int RunInteractive(DesktopHostRunContext context) =>
            throw new RaviaRendererSelectionException(new RaviaRendererFailureInfo(
                RequestedMode: context.Options.RendererMode,
                FailureStage: RaviaRendererFailureStage.SoftwareInit,
                StatusCode: 1u,
                AttemptCount: 1,
                Summary: "Simulated M16 software startup failure",
                Detail: "Injected by M16StartupTests"));

        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            throw new NotSupportedException();

        public IDesktopRendererStartupProbe CreateStartupProbe(
            INativeWindowBackend backend,
            WindowOptions options,
            ViewportMetrics metrics) =>
            throw new NotSupportedException();

        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) => Reporter;

        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports)
        {
        }
    }

    private sealed class NativeCpuSmokeHostProvider : IDesktopHostProvider
    {
        public int PresentedFrames { get; private set; }
        public string PlatformId => "m16-startup-cpu-smoke";
        public string PackageId => "Ravia.Samples.M16.Tests";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => throw new NotSupportedException();
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new HeadlessSmokeWindowBackend(ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f));
        public IDesktopRendererStartupProbe CreateStartupProbe(
            INativeWindowBackend backend,
            WindowOptions options,
            ViewportMetrics metrics) =>
            new HeadlessCpuStartupProbe(() => PresentedFrames++);
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new RecordingFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports)
        {
        }
    }

    private sealed class HeadlessSmokeWindowBackend(ViewportMetrics metrics) : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public ViewportMetrics CurrentMetrics => metrics;
        public bool ShouldClose => false;
        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
        public void SetInputCallbacks(
            Action<ViewportMetrics>? onResize,
            Action<KeyCode, KeyModifiers>? onKeyDown,
            Action<PointerInputEvent>? onPointer,
            Action? onWindowResignKey = null)
        {
        }
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public void RequestClose() { }
        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
        public void Dispose() { }
    }

    private sealed class HeadlessCpuPresenter(Action onPresent) : ICpuBitmapPresenter
    {
        public uint PresentedWidth => 960;
        public uint PresentedHeight => 620;
        public float DpiScale => 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;
        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            _ = pixels;
            _ = dpiScale;
            onPresent();
            return RaviaStatus.Ok;
        }
        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale) { }
        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    private sealed class HeadlessCpuRendererSession(
        RaviaSoftwareRenderer producer,
        HeadlessCpuPresenter presenter,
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

    private sealed class HeadlessCpuStartupProbe(Action onPresent) : IDesktopRendererStartupProbe
    {
        private RaviaSoftwareRenderer? _producer;
        private HeadlessCpuPresenter? _presenter;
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
            _presenter = new HeadlessCpuPresenter(onPresent);
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "HeadlessCpuPresenter");
        }
        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale)
        {
            _ = dpiScale;
            RaviaSoftwareRenderer producer = _producer!;
            HeadlessCpuPresenter presenter = _presenter!;
            _producer = null;
            _presenter = null;
            var cpu = new CpuFrameRenderer(context!, producer, presenter, selection.RendererInfo);
            return new HeadlessCpuRendererSession(producer, presenter, cpu, selection.RendererInfo);
        }
        public void Dispose()
        {
            _presenter?.Dispose();
            _producer?.Dispose();
        }
    }
}
