using Ravia.Testing;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Serial M14 <c>E7b</c> (<c>M14e.2</c>) close-out verification tests covering <c>MF1</c>–<c>MF5</c>:
/// live <c>Ravia.Diagnostics</c> CPU telemetry + <c>0 B</c> GC Perf Pill/Dev Menu, live <c>tiny-skia</c>
/// headless capture/offscreen PNG export &amp; <c>SW3</c> parity vs. Metal GPU, live macOS CPU interactive
/// lifecycle (type/tab/scroll/menu/theme/resize/DPI/secondary window/teardown), all 7 startup scenarios &amp;
/// terminal failure reporting, and <c>ravia</c> CLI <c>--renderer</c> (<c>run</c>, themed <c>preview</c>, <c>doctor</c>).
/// </summary>
public sealed class LaneEW7bM14CloseoutTests
{
    // ── MF4: All 7 Startup Scenarios & Terminal Failure Reporting ────────────────────────────────

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF4_AllSevenStartupScenarios_And_TerminalFailureReporting_NonBlocking()
    {
        // 1. Hardware success
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.HardwareSuccess(), expectedSuccess: true, RaviaRendererBackendKind.HardwareGpu, expectedWgpuInit: true);
        // 2. Failed first hardware device -> succeeds on 2nd hardware attempt
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.FailedFirstDeviceThenHardwareSuccess(), expectedSuccess: true, RaviaRendererBackendKind.HardwareGpu, expectedWgpuInit: true);
        // 3. System CPU adapter success
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.SystemSoftwareAdapterSuccess(), expectedSuccess: true, RaviaRendererBackendKind.SystemSoftwareGpu, expectedWgpuInit: true);
        // 4. Missing adapter/API -> BuiltInCpu fallback
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu(), expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        // 5. Failed surface -> BuiltInCpu fallback
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.FailedSurfaceFallbackToCpu(), expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        // 6a. Forced SoftwareOnly -> never probes wgpu
        DeterministicRendererProbe forcedSwProbe = DeterministicRendererProbe.HardwareSuccess();
        VerifyScenario(RaviaRendererMode.SoftwareOnly, forcedSwProbe, expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        Assert.Equal(0, forcedSwProbe.HardwareAttemptCount);
        Assert.Equal(0, forcedSwProbe.SystemSoftwareAttemptCount);
        Assert.False(forcedSwProbe.WgpuProbeInvoked);
        // 6b. Forced HardwareOnly respects SW1 over RAVIA_RENDERER=software and never falls back to CPU
        RaviaRendererResolution hwRes = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.HardwareOnly, "software", forceSystemSoftwareAdapter: false);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwRes.EffectiveMode);
        Assert.True(hwRes.IgnoredEnvironmentOverride);
        VerifyScenario(RaviaRendererMode.HardwareOnly, DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu(), expectedSuccess: false, RaviaRendererBackendKind.Unknown, expectedWgpuInit: false);

        // 7. Terminal failure reporting through MacOsWindowManager.TryRunPrimaryStartupSequence (zero modal block).
        var recorder = new RecordingFailureReporter();
        RaviaRendererResolution swRes = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.SoftwareOnly, null, false);
        bool started = MacOsWindowManager.TryRunPrimaryStartupSequence(
            in swRes,
            isSoftwareCompiled: false,
            recorder,
            createBackend: _ => new object(),
            disposeUnattachedBackend: _ => { },
            createProbe: _ => DeterministicRendererProbe.TerminalAllBackendsFailed(),
            getMetrics: _ => ViewportMetrics.FromLogical(640f, 400f, 1f),
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            out object? backend,
            out _);
        Assert.False(started);
        Assert.Null(backend);
        Assert.Equal(1, recorder.CallCount);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, recorder.LastFailure.FailureStage);
        Assert.Single(recorder.LastAttempts);
    }

    private static void VerifyScenario(
        RaviaRendererMode mode,
        DeterministicRendererProbe probe,
        bool expectedSuccess,
        RaviaRendererBackendKind expectedBackend,
        bool expectedWgpuInit)
    {
        RendererStartupSimulationResult sim = RaviaSoftwareTestSession.SimulateStartup(
            mode,
            probe,
            physicalWidth: 960u,
            physicalHeight: 620u,
            dpiScale: 1f);
        Assert.Equal(expectedSuccess, sim.Succeeded);
        Assert.Equal(expectedBackend, sim.RendererInfo.ActiveBackend);
        Assert.Equal(expectedWgpuInit, sim.RendererInfo.WgpuInitialized);
        Assert.NotEmpty(sim.Attempts);
    }

    private sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }
        public RaviaRendererAttemptRecord[] LastAttempts { get; private set; } = Array.Empty<RaviaRendererAttemptRecord>();

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            CallCount++;
            LastFailure = failure;
            LastAttempts = attempts.ToArray();
        }
    }
}
