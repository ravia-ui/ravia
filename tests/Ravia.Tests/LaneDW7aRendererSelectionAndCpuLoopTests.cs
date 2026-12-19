using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.D;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneDW7aRendererSelectionAndCpuLoopTests
{
    // Must-Fail #4: All 7 m14.md §6 startup scenarios + bounded attempts cap + 0 B GC on Select success path.
    [Fact]
    public void Selector_AllSevenM14Scenarios_And_BoundedAttempts()
    {
        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        var autoRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: 1920u,
            PhysicalHeight: 1240u,
            DpiScale: 2f);

        // Input validation guards.
        Assert.Throws<ArgumentNullException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            _ = RaviaRendererSelector.Select(null!, in autoRequest, buf, out _);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            RaviaRendererSelectionRequest bad = autoRequest with { PhysicalWidth = 0u };
            _ = RaviaRendererSelector.Select(DeterministicRendererProbe.HardwareSuccess(), in bad, buf, out _);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            RaviaRendererSelectionRequest bad = autoRequest with { PhysicalHeight = 0u };
            _ = RaviaRendererSelector.Select(DeterministicRendererProbe.HardwareSuccess(), in bad, buf, out _);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            RaviaRendererSelectionRequest bad = autoRequest with { DpiScale = float.NaN };
            _ = RaviaRendererSelector.Select(DeterministicRendererProbe.HardwareSuccess(), in bad, buf, out _);
        });

        // Scenario 1: Primary hardware GPU succeeds on attempt 0.
        DeterministicRendererProbe s1Probe = DeterministicRendererProbe.HardwareSuccess("Apple M4 Max");
        RaviaRendererSelectionResult s1 = RaviaRendererSelector.Select(s1Probe, in autoRequest, attempts, out int s1Count);
        Assert.True(s1.Succeeded);
        Assert.Null(s1.Failure);
        Assert.True(s1.WgpuProbed);
        Assert.Equal(1, s1Count);
        Assert.Equal(1, s1.TotalAttempts);
        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, s1.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.AllGpu, s1.RendererInfo.ActiveCapabilities);
        Assert.True(s1.RendererInfo.WgpuInitialized);
        Assert.True(s1.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererMode.Auto, s1.RendererInfo.RequestedMode);
        Assert.Equal(RaviaRendererFailureStage.None, s1.RendererInfo.LastFailureStage);
        Assert.Equal("Apple M4 Max", s1.RendererInfo.AdapterName);
        s1.ThrowIfFailed();

        // Scenario 2: First hardware device fails creation; second hardware adapter succeeds.
        DeterministicRendererProbe s2Probe = DeterministicRendererProbe.FailedFirstDeviceThenHardwareSuccess("Integrated GPU");
        RaviaRendererSelectionResult s2 = RaviaRendererSelector.Select(s2Probe, in autoRequest, attempts, out int s2Count);
        Assert.True(s2.Succeeded);
        Assert.Equal(2, s2Count);
        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, s2.RendererInfo.ActiveBackend);
        Assert.Equal(RaviaRendererFailureStage.DeviceCreation, s2.RendererInfo.LastFailureStage);
        Assert.Equal("Integrated GPU", s2.RendererInfo.AdapterName);
        Assert.False(attempts[0].Succeeded);
        Assert.Equal(RaviaRendererFailureStage.DeviceCreation, attempts[0].FailureStage);
        Assert.True(attempts[1].Succeeded);

        // Scenario 3: Hardware unavailable; system software GPU adapter (WARP/Lavapipe) succeeds.
        DeterministicRendererProbe s3Probe = DeterministicRendererProbe.SystemSoftwareAdapterSuccess("WARP");
        RaviaRendererSelectionResult s3 = RaviaRendererSelector.Select(s3Probe, in autoRequest, attempts, out int s3Count);
        Assert.True(s3.Succeeded);
        Assert.Equal(2, s3Count);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, s3.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.AllGpu, s3.RendererInfo.ActiveCapabilities);
        Assert.True(s3.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, s3.RendererInfo.LastFailureStage);
        Assert.Equal("WARP", s3.RendererInfo.AdapterName);

        // Scenario 4: Missing adapter/API -> built-in CPU + presenter succeed.
        DeterministicRendererProbe s4Probe = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RaviaRendererSelectionResult s4 = RaviaRendererSelector.Select(s4Probe, in autoRequest, attempts, out int s4Count);
        Assert.True(s4.Succeeded);
        Assert.Equal(4, s4Count);
        Assert.True(s4.WgpuProbed);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s4.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.None, s4.RendererInfo.ActiveCapabilities);
        Assert.False(s4.RendererInfo.WgpuInitialized);
        Assert.True(s4.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, s4.RendererInfo.LastFailureStage);

        // Scenario 5: Failed GPU surface creation -> built-in CPU + presenter succeed.
        DeterministicRendererProbe s5Probe = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        RaviaRendererSelectionResult s5 = RaviaRendererSelector.Select(s5Probe, in autoRequest, attempts, out int s5Count);
        Assert.True(s5.Succeeded);
        Assert.Equal(4, s5Count);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s5.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.None, s5.RendererInfo.ActiveCapabilities);
        Assert.False(s5.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, s5.RendererInfo.LastFailureStage);

        // Scenario 6: Forced SoftwareOnly when software renderer is NOT compiled -> UnsupportedMode, zero wgpu probes.
        DeterministicRendererProbe s6DisabledProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: false);
        RaviaRendererSelectionRequest swReq = autoRequest with { AppRequestedMode = RaviaRendererMode.SoftwareOnly };
        RaviaRendererSelectionReport s6Report = RaviaRendererSelector.SelectWithReport(s6DisabledProbe, in swReq);
        Assert.False(s6Report.Result.Succeeded);
        Assert.False(s6Report.Result.WgpuProbed);
        Assert.False(s6DisabledProbe.WgpuProbeInvoked);
        RaviaRendererAttemptRecord s6Attempt = Assert.Single(s6Report.Attempts);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, s6Attempt.FailureStage);
        Assert.NotNull(s6Report.Result.Failure);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, s6Report.Result.Failure!.Value.FailureStage);
        Assert.Equal((uint)RaviaStatus.Unsupported, s6Report.Result.Failure.Value.StatusCode);
        Assert.False(s6Report.Result.RendererInfo.SoftwareCompiled);
        RaviaRendererSelectionException ex = Assert.Throws<RaviaRendererSelectionException>(() => s6Report.Result.ThrowIfFailed());
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, ex.Failure.FailureStage);

        // Scenario 7a: Terminal all-backends failure at SoftwareInit.
        DeterministicRendererProbe s7CpuProbe = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: false);
        RaviaRendererSelectionReport s7CpuReport = RaviaRendererSelector.SelectWithReport(s7CpuProbe, in autoRequest);
        Assert.False(s7CpuReport.Result.Succeeded);
        Assert.Equal(3, s7CpuReport.Result.TotalAttempts);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, s7CpuReport.Result.Failure!.Value.FailureStage);
        Assert.Equal(RaviaRendererFailureStage.SoftwareInit, s7CpuReport.Attempts[2].FailureStage);
        Assert.NotNull(s7CpuReport.Result.Failure.Value.Detail);
        Assert.Contains("SoftwareInit", s7CpuReport.Result.Failure.Value.Detail!, StringComparison.Ordinal);

        // Scenario 7b: Terminal all-backends failure at PresenterInit.
        DeterministicRendererProbe s7PresProbe = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: true);
        RaviaRendererSelectionReport s7PresReport = RaviaRendererSelector.SelectWithReport(s7PresProbe, in autoRequest);
        Assert.False(s7PresReport.Result.Succeeded);
        Assert.Equal(4, s7PresReport.Result.TotalAttempts);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, s7PresReport.Result.Failure!.Value.FailureStage);
        Assert.Equal(RaviaRendererFailureStage.PresenterInit, s7PresReport.Attempts[3].FailureStage);
        Assert.NotNull(s7PresReport.Result.Failure.Value.Detail);
        Assert.Contains("PresenterInit", s7PresReport.Result.Failure.Value.Detail!, StringComparison.Ordinal);

        // Adversarial MaxHardwareAttempts = int.MaxValue must remain strictly bounded (<= 5 HW, <= 8 total) and safe on tiny buffer.
        var adversarialProbe = new AdversarialStartupProbe();
        Span<RaviaRendererAttemptRecord> tinyBuffer = stackalloc RaviaRendererAttemptRecord[2];
        RaviaRendererSelectionResult adv = RaviaRendererSelector.Select(adversarialProbe, in autoRequest, tinyBuffer, out int advWritten);
        Assert.False(adv.Succeeded);
        Assert.Equal(RaviaRendererSelector.MaxHardwareAttemptsCap, adversarialProbe.HardwareCalls);
        Assert.Equal(RaviaRendererSelector.MaxTotalAttempts, adv.TotalAttempts);
        Assert.Equal(2, advWritten);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, adv.Failure!.Value.FailureStage);

        // 0 B managed GC on Select success path.
        DeterministicRendererProbe gcProbe = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Span<RaviaRendererAttemptRecord> localAttempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            RaviaRendererSelectionResult res = RaviaRendererSelector.Select(gcProbe, in autoRequest, localAttempts, out int count);
            if (!res.Succeeded || count != 4)
            {
                throw new InvalidOperationException("Expected 4-attempt CPU fallback.");
            }
        }, warmupIterations: 3, measuredIterations: 60, label: "RaviaRendererSelector.Select 0 B GC");
    }

    // Must-Fail #5: Forced modes, RAVIA_RENDERER precedence, HardwareOnly fallback-adapter guard, and secondary-window inheritance.
    [Fact]
    public void Selector_ForcedModes_EnvPrecedence_And_SecondaryWindowInheritance()
    {
        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];

        // HardwareOnly ignores RAVIA_RENDERER=software and never probes system software or CPU.
        DeterministicRendererProbe hwFailProbe = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        var hwOnlyReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.HardwareOnly,
            EnvironmentValue: "software",
            PhysicalWidth: 800u,
            PhysicalHeight: 600u,
            DpiScale: 1f);
        RaviaRendererSelectionResult hwOnlyRes = RaviaRendererSelector.Select(hwFailProbe, in hwOnlyReq, attempts, out _);
        Assert.False(hwOnlyRes.Succeeded);
        Assert.True(hwOnlyRes.PolicyResolution.IgnoredEnvironmentOverride);
        Assert.True(hwOnlyRes.RendererInfo.IgnoredEnvironmentOverride);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwOnlyRes.RendererInfo.RequestedMode);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, hwOnlyRes.Failure!.Value.FailureStage);
        Assert.Equal(0, hwFailProbe.SystemSoftwareAttemptCount);
        Assert.Equal(0, hwFailProbe.BuiltInCpuAttemptCount);
        Assert.Equal(0, hwFailProbe.PresenterAttemptCount);

        // HardwareOnly rejects a misbehaving probe returning IsFallbackAdapter == true.
        var sneakyFallbackProbe = new DeterministicRendererProbe(
            hardwareOutcomes: [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "Sneaky WARP", isFallbackAdapter: true)],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "WARP", isFallbackAdapter: true),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));
        RaviaRendererSelectionResult sneakyHw = RaviaRendererSelector.Select(sneakyFallbackProbe, in hwOnlyReq, attempts, out int sneakyCount);
        Assert.False(sneakyHw.Succeeded);
        Assert.Equal(1, sneakyCount);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, sneakyHw.Failure!.Value.FailureStage);
        Assert.Equal((uint)RaviaStatus.Unsupported, sneakyHw.Failure.Value.StatusCode);

        // Same probe under Auto classifies it honestly as SystemSoftwareGpu.
        var autoReq = new RaviaRendererSelectionRequest(AppRequestedMode: RaviaRendererMode.Auto, PhysicalWidth: 800u, PhysicalHeight: 600u, DpiScale: 1f);
        RaviaRendererSelectionResult sneakyAuto = RaviaRendererSelector.Select(sneakyFallbackProbe, in autoReq, attempts, out _);
        Assert.True(sneakyAuto.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, sneakyAuto.RendererInfo.ActiveBackend);

        // SoftwareOnly NEVER probes wgpu even with RAVIA_RENDERER=hardware.
        DeterministicRendererProbe swProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        var swOnlyReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.SoftwareOnly,
            EnvironmentValue: "hardware",
            PhysicalWidth: 800u,
            PhysicalHeight: 600u,
            DpiScale: 2f,
            RequireCpuPresenter: false);
        RaviaRendererSelectionResult swRes = RaviaRendererSelector.Select(swProbe, in swOnlyReq, attempts, out int swCount);
        Assert.True(swRes.Succeeded);
        Assert.False(swRes.WgpuProbed);
        Assert.False(swProbe.WgpuProbeInvoked);
        Assert.Equal(0, swProbe.PresenterAttemptCount);
        Assert.Equal(1, swCount);
        Assert.True(swRes.RendererInfo.IgnoredEnvironmentOverride);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, swRes.RendererInfo.ActiveBackend);

        // Auto + RAVIA_RENDERER=software skips wgpu completely; RequestedMode stays Auto while EffectiveMode is SoftwareOnly.
        DeterministicRendererProbe envSwProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        var envSwReq = autoReq with { EnvironmentValue = "software" };
        RaviaRendererSelectionResult envSwRes = RaviaRendererSelector.Select(envSwProbe, in envSwReq, attempts, out _);
        Assert.True(envSwRes.Succeeded);
        Assert.False(envSwRes.WgpuProbed);
        Assert.False(envSwProbe.WgpuProbeInvoked);
        Assert.Equal(RaviaRendererMode.Auto, envSwRes.RendererInfo.RequestedMode);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, envSwRes.PolicyResolution.EffectiveMode);

        // Auto + RAVIA_RENDERER=system-software skips hardware attempts and selects SystemSoftwareGpu directly.
        DeterministicRendererProbe envSysProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        var envSysReq = autoReq with { EnvironmentValue = "system-software" };
        RaviaRendererSelectionResult envSysRes = RaviaRendererSelector.Select(envSysProbe, in envSysReq, attempts, out _);
        Assert.True(envSysRes.Succeeded);
        Assert.Equal(0, envSysProbe.HardwareAttemptCount);
        Assert.Equal(1, envSysProbe.SystemSoftwareAttemptCount);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, envSysRes.RendererInfo.ActiveBackend);
        Assert.True(envSysRes.RendererInfo.PreferSystemSoftwareAdapter);

        // Auto + RAVIA_RENDERER=hardware disallows fallback.
        DeterministicRendererProbe envHwFailProbe = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        var envHwReq = autoReq with { EnvironmentValue = "hardware" };
        RaviaRendererSelectionResult envHwRes = RaviaRendererSelector.Select(envHwFailProbe, in envHwReq, attempts, out _);
        Assert.False(envHwRes.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, envHwRes.Failure!.Value.FailureStage);
        Assert.Equal(0, envHwFailProbe.BuiltInCpuAttemptCount);

        // Auto when hardware + system software fail and software is NOT compiled -> AllBackendsFailed with Unsupported status.
        var autoNoSwProbe = new DeterministicRendererProbe(
            hardwareOutcomes: [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed)],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.UnsupportedMode, RaviaStatus.Unsupported),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            isSoftwareCompiled: false);
        RaviaRendererSelectionResult autoNoSwRes = RaviaRendererSelector.Select(autoNoSwProbe, in autoReq, attempts, out _);
        Assert.False(autoNoSwRes.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, autoNoSwRes.Failure!.Value.FailureStage);
        Assert.Equal((uint)RaviaStatus.Unsupported, autoNoSwRes.Failure.Value.StatusCode);

        // Secondary-window validation & inheritance:
        // 1. Reject failed or Unknown primary results.
        Assert.Throws<ArgumentException>(() => RaviaRendererSelectionRequest.CreateForSecondaryWindow(in hwOnlyRes, 640u, 480u, 1f));
        RaviaRendererSelectionResult unknownPrimary = swRes with { RendererInfo = swRes.RendererInfo with { ActiveBackend = RaviaRendererBackendKind.Unknown } };
        Assert.Throws<ArgumentException>(() => RaviaRendererSelectionRequest.CreateForSecondaryWindow(in unknownPrimary, 640u, 480u, 1f));

        // 2. Reject contradictory explicit AppRequestedMode vs InheritedBackend.
        Assert.Throws<ArgumentException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            var bad = new RaviaRendererSelectionRequest(AppRequestedMode: RaviaRendererMode.HardwareOnly, InheritedBackend: RaviaRendererBackendKind.BuiltInCpu);
            _ = RaviaRendererSelector.Select(swProbe, in bad, buf, out _);
        });
        Assert.Throws<ArgumentException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            var bad = new RaviaRendererSelectionRequest(AppRequestedMode: RaviaRendererMode.SoftwareOnly, InheritedBackend: RaviaRendererBackendKind.HardwareGpu);
            _ = RaviaRendererSelector.Select(swProbe, in bad, buf, out _);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<RaviaRendererAttemptRecord> buf = stackalloc RaviaRendererAttemptRecord[4];
            var bad = new RaviaRendererSelectionRequest(InheritedBackend: (RaviaRendererBackendKind)99);
            _ = RaviaRendererSelector.Select(swProbe, in bad, buf, out _);
        });

        // 3. Secondary inheriting BuiltInCpu skips wgpu, preserves primary PolicyResolution metadata, and enforces !IsSoftwareCompiled -> UnsupportedMode.
        DeterministicRendererProbe primaryCpuProbe = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        RaviaRendererSelectionResult primaryCpu = RaviaRendererSelector.Select(primaryCpuProbe, in autoReq, attempts, out _);
        RaviaRendererSelectionRequest secondaryCpuReq = RaviaRendererSelectionRequest.CreateForSecondaryWindow(in primaryCpu, 640u, 480u, 2f);
        DeterministicRendererProbe secondaryCpuProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        RaviaRendererSelectionResult secondaryCpu = RaviaRendererSelector.Select(secondaryCpuProbe, in secondaryCpuReq, attempts, out _);
        Assert.True(secondaryCpu.Succeeded);
        Assert.False(secondaryCpu.WgpuProbed);
        Assert.False(secondaryCpuProbe.WgpuProbeInvoked);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, secondaryCpu.RendererInfo.ActiveBackend);
        Assert.Equal(primaryCpu.PolicyResolution, secondaryCpu.PolicyResolution);

        DeterministicRendererProbe secondaryNoSwProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: false);
        RaviaRendererSelectionResult secondaryNoSw = RaviaRendererSelector.Select(secondaryNoSwProbe, in secondaryCpuReq, attempts, out _);
        Assert.False(secondaryNoSw.Succeeded);
        Assert.False(secondaryNoSw.WgpuProbed);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, secondaryNoSw.Failure!.Value.FailureStage);

        // 4. Secondary inheriting SystemSoftwareGpu only probes SystemSoftwareGpu and does not silently fall back to CPU on failure.
        RaviaRendererSelectionRequest secondarySysReq = RaviaRendererSelectionRequest.CreateForSecondaryWindow(in envSysRes, 640u, 480u, 1f);
        DeterministicRendererProbe secondarySysOkProbe = DeterministicRendererProbe.SystemSoftwareAdapterSuccess("WARP-2");
        RaviaRendererSelectionResult secondarySysOk = RaviaRendererSelector.Select(secondarySysOkProbe, in secondarySysReq, attempts, out _);
        Assert.True(secondarySysOk.Succeeded);
        Assert.Equal(0, secondarySysOkProbe.HardwareAttemptCount);
        Assert.Equal(1, secondarySysOkProbe.SystemSoftwareAttemptCount);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, secondarySysOk.RendererInfo.ActiveBackend);

        DeterministicRendererProbe secondarySysFailProbe = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RaviaRendererSelectionResult secondarySysFail = RaviaRendererSelector.Select(secondarySysFailProbe, in secondarySysReq, attempts, out _);
        Assert.False(secondarySysFail.Succeeded);
        Assert.Equal(0, secondarySysFailProbe.BuiltInCpuAttemptCount);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, secondarySysFail.Failure!.Value.FailureStage);

        // 5. Secondary inheriting HardwareGpu probes only hardware and preserves policy.
        DeterministicRendererProbe primaryHwProbe = DeterministicRendererProbe.HardwareSuccess("Apple M-Series");
        RaviaRendererSelectionResult primaryHw = RaviaRendererSelector.Select(primaryHwProbe, in autoReq, attempts, out _);
        RaviaRendererSelectionRequest secondaryHwReq = RaviaRendererSelectionRequest.CreateForSecondaryWindow(in primaryHw, 640u, 480u, 2f);
        DeterministicRendererProbe secondaryHwProbe = DeterministicRendererProbe.HardwareSuccess("Apple M-Series #2");
        RaviaRendererSelectionResult secondaryHw = RaviaRendererSelector.Select(secondaryHwProbe, in secondaryHwReq, attempts, out _);
        Assert.True(secondaryHw.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, secondaryHw.RendererInfo.ActiveBackend);

        // FromEnvironment helper populates valid dimensions & DPI.
        RaviaRendererSelectionRequest fromEnv = RaviaRendererSelectionRequest.FromEnvironment(RaviaRendererMode.SoftwareOnly, 320u, 240u, 2f);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, fromEnv.AppRequestedMode);
        Assert.Equal(320u, fromEnv.PhysicalWidth);
        Assert.Equal(240u, fromEnv.PhysicalHeight);
        Assert.Equal(2f, fromEnv.DpiScale);
    }

    // Must-Fail #6: CpuFrameRenderer + FrameLoopController theme swap, Resize+DPI, lease release before throw, capture, disposed guards.
    [Fact]
    public void CpuFrameRenderer_FrameLoopController_ThemeSwap_ResizeDpi_LeaseSafety_And_Capture()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var producer = new SyntheticCpuPixelProducer(320u, 240u, RaviaCpuPixelFormat.Bgra8Premul, softwareCompiled: true);
        using var presenter = new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);

        // Ctor validation & RendererInfo invariant normalization.
        Assert.Throws<ArgumentNullException>(() => new CpuFrameRenderer(null!, producer, presenter));
        Assert.Throws<ArgumentNullException>(() => new CpuFrameRenderer(context, null!, presenter));
        Assert.Throws<ArgumentNullException>(() => new CpuFrameRenderer(context, producer, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CpuFrameRenderer(context, producer, presenter, RaviaRendererMode.Auto, initialDpiScale: 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CpuFrameRenderer(context, producer, presenter, RaviaRendererMode.Auto, initialDpiScale: float.NaN));

        // Ctor #1 normalizes bogus HardwareGpu/AllGpu/WgpuInitialized=true metadata into BuiltInCpu invariants.
        var dirtyInfo = new RaviaRendererInfo(
            RequestedMode: RaviaRendererMode.Auto,
            ActiveBackend: RaviaRendererBackendKind.HardwareGpu,
            ActiveCapabilities: RenderCapabilities.AllGpu,
            SoftwareCompiled: true,
            WgpuInitialized: true,
            LastFailureStage: RaviaRendererFailureStage.SurfaceCreation);
        using var renderer = new CpuFrameRenderer(context, producer, presenter, dirtyInfo, initialDpiScale: 1f);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, renderer.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.None, renderer.RendererInfo.ActiveCapabilities);
        Assert.False(renderer.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, renderer.RendererInfo.LastFailureStage);
        Assert.Same(producer, renderer.Producer);
        Assert.Same(presenter, renderer.Presenter);

        // Ctor #2 reads SoftwareCompiled from producer.
        using var uncompiledProducer = new SyntheticCpuPixelProducer(64u, 64u, softwareCompiled: false);
        using var ctor2Renderer = new CpuFrameRenderer(context, uncompiledProducer, presenter, RaviaRendererMode.SoftwareOnly, initialDpiScale: 2f);
        Assert.False(ctor2Renderer.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, ctor2Renderer.RendererInfo.RequestedMode);

        // SW2 invariants: TryRedrawCached always false, SetTransparentSwapchain(true) always false.
        Assert.Equal(default, renderer.RedrawCached());
        Assert.False(renderer.TryRedrawCached(out _));
        Assert.False(renderer.TryRedrawCached(1L, out _));
        ThemePalette lightPalette = ThemePalettes.Light;
        Assert.False(renderer.TryRedrawCached(1L, in lightPalette, out _));
        Assert.False(renderer.SetTransparentSwapchain(true));
        Assert.True(renderer.SetTransparentSwapchain(false));

        // Wire into FrameLoopController.
        var scene = new MinimalSolidScene();
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 240f, 1f));
        controller.SetRenderCapabilities(RenderCapabilities.None);

        FrameStepResult first = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, first.Kind);
        Assert.Equal(1, presenter.PresentCount);
        Assert.Equal(1L, renderer.FrameGeneration);
        Assert.Equal(320u, presenter.PresentedWidth);
        Assert.Equal(240u, presenter.PresentedHeight);
        Assert.Equal(1f, presenter.DpiScale);
        uint darkFirstPixel = presenter.LastFirstPixelRaw;

        // Theme swap forces full CPU redraw (TryRedrawCached == false -> FullRender) and updates pixels.
        controller.SwapThemePalette(in lightPalette);
        FrameStepResult afterTheme = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, afterTheme.Kind);
        Assert.Equal(2, presenter.PresentCount);
        Assert.NotEqual(darkFirstPixel, presenter.LastFirstPixelRaw);

        // HandleResize propagates BOTH physical dimensions AND DpiScale via defaulted 3-arg IFrameRenderer.Resize.
        FrameStepResult afterResize = controller.HandleResize(ViewportMetrics.FromLogical(200f, 150f, 2f));
        Assert.Equal(FrameStepKind.FullRender, afterResize.Kind);
        Assert.Equal(400u, producer.PhysicalWidth);
        Assert.Equal(300u, producer.PhysicalHeight);
        Assert.Equal(400u, presenter.PresentedWidth);
        Assert.Equal(300u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);
        Assert.Equal(2f, renderer.DpiScale);

        // Invalid DPI on direct Resize is ignored (existing DPI preserved).
        renderer.Resize(400u, 300u, float.NaN);
        Assert.Equal(2f, renderer.DpiScale);

        // Lease-release-before-throw safety when presenter fails.
        presenter.InjectedPresentStatus = RaviaStatus.RenderFailed;
        scene.MarkDirty();
        RaviaNativeException presentEx = Assert.Throws<RaviaNativeException>(() => controller.StepIfDirty());
        Assert.Equal(RaviaStatus.RenderFailed, presentEx.Status);
        Assert.False(producer.IsLeased);

        // Next frame recovers cleanly once presenter succeeds again!
        presenter.InjectedPresentStatus = RaviaStatus.Ok;
        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.False(producer.IsLeased);

        // Capture, telemetry, layout-only, trim, invalidate, clear.
        renderer.GetConfiguredDimensions(out uint cfgW, out uint cfgH);
        Assert.Equal(400u, cfgW);
        Assert.Equal(300u, cfgH);
        Assert.True(renderer.TryGetImageCacheStats(out _));
        Assert.True(renderer.ComputeLayoutOnly(arena));

        byte[] captureBuf = new byte[400 * 300 * 4];
        Assert.Equal(RaviaStatus.Ok, renderer.TryCaptureRgba8(captureBuf, out uint capW, out uint capH, out RaviaRenderStats capStats));
        Assert.Equal(400u, capW);
        Assert.Equal(300u, capH);
        Assert.Equal(1u, capStats.DrawCalls);
        Assert.Equal(255, captureBuf[3]);

        renderer.TrimImageCache(aggressive: true);
        Assert.Equal(1, producer.TrimCount);
        renderer.InvalidatePresenter();
        Assert.Equal(1, presenter.InvalidateCount);
        renderer.ClearPresenter();
        Assert.Equal(1, presenter.ClearCount);

        // Dispose ownership semantics & post-dispose guards.
        using var ownedProducer = new SyntheticCpuPixelProducer(64u, 64u);
        using var ownedPresenter = new RecordingCpuBitmapPresenter();
        var owningRenderer = new CpuFrameRenderer(context, ownedProducer, ownedPresenter, ownsProducer: true, ownsPresenter: true);
        owningRenderer.Dispose();
        owningRenderer.Dispose(); // idempotent
        Assert.True(owningRenderer.IsDisposed);
        Assert.True(ownedPresenter.IsDisposed);
        Assert.True(ownedProducer.IsBackingMemoryFreed);
        Assert.Equal(1, ownedPresenter.ClearCount);

        Assert.Throws<ObjectDisposedException>(() => owningRenderer.Resize(32u, 32u));
        Assert.Throws<ObjectDisposedException>(() => owningRenderer.Resize(32u, 32u, 2f));
        Assert.Throws<ObjectDisposedException>(() => owningRenderer.RenderFrame(arena));
        Assert.Throws<ObjectDisposedException>(() => owningRenderer.RenderFrame(arena, out _));
        Assert.Throws<ObjectDisposedException>(() => owningRenderer.RenderFrame(arena, in lightPalette, out _));
        Assert.Throws<ObjectDisposedException>(() => owningRenderer.ComputeLayoutOnly(arena));

        owningRenderer.GetConfiguredDimensions(out uint dispW, out uint dispH);
        Assert.Equal(0u, dispW);
        Assert.Equal(0u, dispH);
        Assert.False(owningRenderer.TryGetImageCacheStats(out _));
        Assert.Equal(RaviaStatus.InvalidHandle, owningRenderer.TryCaptureRgba8(captureBuf, out _, out _, out _));
        owningRenderer.SetTheme(in lightPalette);
        owningRenderer.TrimImageCache(false);
        owningRenderer.InvalidatePresenter();
        owningRenderer.ClearPresenter();
    }

    // Must-Fail #7: 0 B steady-state managed GC across 120 FrameLoopController redraws + 0 idle submissions across 60 ticks.
    [Fact]
    public void CpuFrameRenderer_SteadyStateZeroGc_And_ZeroIdleSubmissions()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var producer = new SyntheticCpuPixelProducer(320u, 240u, RaviaCpuPixelFormat.Bgra8Premul);

        ICpuBitmapPresenter presenter = OperatingSystem.IsMacOS()
            ? MacOsCpuBitmapPresenter.CreateDetached(320u, 240u, dpiScale: 2f)
            : new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);

        using (presenter)
        using (var renderer = new CpuFrameRenderer(context, producer, presenter, RaviaRendererInfo.DefaultBuiltInCpu, initialDpiScale: 2f))
        {
            var scene = new MinimalSolidScene();
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(160f, 120f, 2f));
            controller.SetRenderCapabilities(RenderCapabilities.None);

            // Initial render.
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            // 120 steady-state redraws must allocate 0 B on the managed GC heap.
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                scene.MarkDirty();
                FrameStepResult step = controller.StepIfDirty();
                if (step.Kind != FrameStepKind.FullRender)
                {
                    throw new InvalidOperationException($"Expected FullRender, got {step.Kind}.");
                }
            }, warmupIterations: 5, measuredIterations: 120, label: "FrameLoopController + CpuFrameRenderer 120-frame steady-state");

            // 60 consecutive idle ticks must produce 0 frame submissions (0.0% idle CPU).
            long generationBeforeIdle = renderer.FrameGeneration;
            int presentsBeforeIdle = presenter is MacOsCpuBitmapPresenter macPresenter
                ? macPresenter.PresentCount
                : ((RecordingCpuBitmapPresenter)presenter).PresentCount;

            for (int i = 0; i < 60; i++)
            {
                FrameStepResult idle = controller.StepIfDirty();
                Assert.Equal(FrameStepKind.Idle, idle.Kind);
            }

            Assert.Equal(generationBeforeIdle, renderer.FrameGeneration);
            int presentsAfterIdle = presenter is MacOsCpuBitmapPresenter macPresenterAfter
                ? macPresenterAfter.PresentCount
                : ((RecordingCpuBitmapPresenter)presenter).PresentCount;
            Assert.Equal(presentsBeforeIdle, presentsAfterIdle);
        }
    }

    // Must-Fail #8: LaneDShowcasePage interactive scenarios, presenter probe, WCAG AA / VisualLinter 0 violations, 0 idle frames, clean Dispose.
    [Fact]
    public async Task LaneDShowcasePage_InteractiveScenarios_And_PresenterProbe()
    {
        using RaviaTestHost host = RaviaTestHost.Create(
            new LaneDShowcasePage(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul),
            });

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        Assert.False(host.RendererInfo.WgpuInitialized);

        UiElementRef? statusNode = await host.FindByKeyAsync("lane-d-status");
        Assert.NotNull(statusNode);
        Assert.NotNull(statusNode!.Text);
        Assert.Contains("Scenario S1", statusNode.Text!, StringComparison.Ordinal);
        Assert.NotNull(await host.FindByKeyAsync("lane-d-attempt-count"));
        Assert.NotNull(await host.FindByKeyAsync("lane-d-result-summary"));
        Assert.NotNull(await host.FindByKeyAsync("lane-d-presenter-summary"));
        host.AssertNoVisualIssues();
        host.AssertIdleZeroRenders();

        // Exercise Scenario 5 (failed surface -> BuiltInCpu) + Secondary Window simulation.
        await host.TapAsync(UiTarget.ByKey("lane-d-scenario-5"));
        await host.WaitForSettledAsync();
        string? s5Summary = (await host.FindByKeyAsync("lane-d-result-summary"))?.Text;
        Assert.NotNull(s5Summary);
        Assert.Contains("BuiltInCpu", s5Summary!, StringComparison.Ordinal);
        Assert.Contains("SurfaceCreation", s5Summary!, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-d-secondary"));
        await host.WaitForSettledAsync();
        string? secondaryText = (await host.FindByKeyAsync("lane-d-secondary-summary"))?.Text;
        Assert.NotNull(secondaryText);
        Assert.Contains("WgpuProbed=False", secondaryText!, StringComparison.Ordinal);

        // Exercise Scenario 7 (terminal all-backends failure) + mode / env / software-compiled toggles.
        await host.TapAsync(UiTarget.ByKey("lane-d-scenario-7"));
        await host.WaitForSettledAsync();
        string? s7Summary = (await host.FindByKeyAsync("lane-d-result-summary"))?.Text;
        Assert.NotNull(s7Summary);
        Assert.Contains("AllBackendsFailed", s7Summary!, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-d-mode-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-d-env-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-d-compiled-toggle"));
        await host.WaitForSettledAsync();

        // Exercise macOS CPU bitmap presenter probe controls.
        string? presenterBefore = (await host.FindByKeyAsync("lane-d-presenter-summary"))?.Text;
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-format"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-dpi"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-stride"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-present"));
        await host.WaitForSettledAsync();
        string? presenterAfter = (await host.FindByKeyAsync("lane-d-presenter-summary"))?.Text;
        Assert.NotNull(presenterAfter);
        if (OperatingSystem.IsMacOS())
        {
            Assert.NotEqual(presenterBefore, presenterAfter);
            Assert.Contains("PresentCount=", presenterAfter!, StringComparison.Ordinal);
            Assert.Contains("Status=Ok", presenterAfter!, StringComparison.Ordinal);
        }

        // Verify 0 visual lint violations in both Dark and Light themes, 0 idle renders, and zero wgpu initialization.
        host.AssertNoVisualIssues();
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues();
        host.AssertIdleZeroRenders();
        Assert.False(host.RendererInfo.WgpuInitialized);
    }

    private sealed class MinimalSolidScene : IRaviaScene
    {
        private bool _dirty = true;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool HasPendingUpdates => _dirty;

        public void MarkDirty() => _dirty = true;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            _ = key;
            _ = invalidation;
            return false;
        }

        public void Render(ref FrameBuilder builder, ViewportMetrics metrics)
        {
            _dirty = false;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(metrics.LogicalWidth),
                Height = Dimension.Px(metrics.LogicalHeight),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = builder.OpenBox(in rootStyle, componentId: 1u, stableKey: 1u);
            builder.CloseBox();
        }
    }

    private sealed class AdversarialStartupProbe : IRendererStartupProbe
    {
        public int HardwareCalls { get; private set; }

        public bool IsSoftwareCompiled => true;

        public int MaxHardwareAttempts => int.MaxValue;

        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter)
        {
            _ = attemptIndex;
            _ = disallowSystemSoftwareAdapter;
            HardwareCalls++;
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.HardwareGpu,
                RaviaRendererFailureStage.DeviceCreation,
                RaviaStatus.GpuInitFailed,
                "Device failed.");
        }

        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.SurfaceCreation,
                RaviaStatus.GpuInitFailed,
                "System software surface failed.");

        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = maxImageCacheBytes;
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
        }

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = dpiScale;
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.PresenterInit,
                RaviaStatus.RenderFailed,
                "Presenter init failed.");
        }
    }
}
