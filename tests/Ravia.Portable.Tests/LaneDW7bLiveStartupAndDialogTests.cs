using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDW7bLiveStartupAndDialogTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Lane D Wave 7B (<c>D7b</c> / <c>M14d.2</c>) tests covering Must-Fail Matrix rows
/// <c>MF1</c>–<c>MF6</c>: CLI <c>--renderer=</c> + <c>RAVIA_RENDERER</c> <c>SW1</c> precedence,
/// live macOS <see cref="RaviaRendererMode.SoftwareOnly"/> startup (zero <c>CAMetalLayer</c> / zero <c>wgpu</c>),
/// GPU surface rollback + <c>A7b</c> attempt detail retention + partial-failure cleanup,
/// secondary-window inheritance &amp; non-modal failure, CPU window lifecycle/resize/theme-swap (<c>0 B</c> GC),
/// and single-owner terminal failure reporting / <c>NSAlert</c> suppression seam.
/// </summary>
public sealed class LaneDW7bLiveStartupAndDialogTests
{
    [Fact]
    [Trait("RendererBackend", "CpuOnly")]
    public void MF1_CliPolicyResolution_Precedence_Handoff_And_ZeroGc()
    {
        // TryParseArgs matrix (valid, case-insensitive, last-wins, invalid, missing).
        RaviaRendererCliParseResult none = RaviaRendererCli.TryParseArgs(["--tab=d", "--smoke-check"]);
        Assert.False(none.Found);
        Assert.False(none.IsValid);
        Assert.Null(none.RawValue);

        RaviaRendererCliParseResult sw = RaviaRendererCli.TryParseArgs(["--renderer=hardware", "--renderer=software"]);
        Assert.True(sw.Found);
        Assert.True(sw.IsValid);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, sw.Mode);
        Assert.False(sw.ForceSystemSoftwareAdapter);
        Assert.Equal("--renderer=software", sw.RawValue);

        RaviaRendererCliParseResult sysSw = RaviaRendererCli.TryParseArgs(["--renderer=SYSTEM-SOFTWARE"]);
        Assert.True(sysSw.Found);
        Assert.True(sysSw.IsValid);
        Assert.Equal(RaviaRendererMode.Auto, sysSw.Mode);
        Assert.True(sysSw.ForceSystemSoftwareAdapter);

        RaviaRendererCliParseResult bogus = RaviaRendererCli.TryParseArgs(["--renderer=bogus"]);
        Assert.True(bogus.Found);
        Assert.False(bogus.IsValid);

        // Explicit app HardwareOnly / SoftwareOnly never downgrade or upgrade.
        RaviaRendererResolution hwLocked = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.HardwareOnly,
            ["--renderer=software"],
            environmentValue: "software",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwLocked.RequestedMode);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwLocked.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.AppPolicy, hwLocked.Source);
        Assert.False(hwLocked.PreferSystemSoftwareAdapter);
        Assert.True(hwLocked.IgnoredEnvironmentOverride);

        RaviaRendererResolution swLocked = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.SoftwareOnly,
            ["--renderer=hardware"],
            environmentValue: "hardware",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, swLocked.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.AppPolicy, swLocked.Source);
        Assert.True(swLocked.IgnoredEnvironmentOverride);

        // Auto + forceSystemSoftwareAdapter wins over CLI & env.
        RaviaRendererResolution testOverride = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=software"],
            environmentValue: "hardware",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.Auto, testOverride.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.TestOverride, testOverride.Source);
        Assert.True(testOverride.PreferSystemSoftwareAdapter);

        // Auto + valid CLI flag wins over RAVIA_RENDERER and records IgnoredEnvironmentOverride.
        RaviaRendererResolution cliWins = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=system-software"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.Auto, cliWins.RequestedMode);
        Assert.Equal(RaviaRendererMode.Auto, cliWins.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.EnvironmentOverride, cliWins.Source);
        Assert.True(cliWins.PreferSystemSoftwareAdapter);
        Assert.True(cliWins.IgnoredEnvironmentOverride);
        Assert.True(cliWins.IsEnvironmentValueValid);

        // Auto + --renderer=auto overrides conflicting env var cleanly with Source = Default.
        RaviaRendererResolution cliAuto = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=auto"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.Auto, cliAuto.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.Default, cliAuto.Source);
        Assert.False(cliAuto.PreferSystemSoftwareAdapter);
        Assert.True(cliAuto.IgnoredEnvironmentOverride);

        // Auto + invalid --renderer=bogus falls back to RAVIA_RENDERER.
        RaviaRendererResolution bogusFallback = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=bogus"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.SoftwareOnly, bogusFallback.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.EnvironmentOverride, bogusFallback.Source);
        Assert.True(bogusFallback.IsEnvironmentValueValid);

        // InheritedPolicyResolution handoff with InheritedBackend == null preserves exact SW1 metadata.
        bool hardwareCalled = false;
        bool sysSwCalled = false;
        var probe = new DelegateStartupProbe(
            isSoftwareCompiled: true,
            maxHardwareAttempts: 1,
            hardware: (_, _) =>
            {
                hardwareCalled = true;
                return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Mock HW");
            },
            systemSoftware: () =>
            {
                sysSwCalled = true;
                return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "Mock SysSW", isFallbackAdapter: true);
            },
            builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

        var handoffReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: cliWins.RequestedMode,
            PhysicalWidth: 640u,
            PhysicalHeight: 480u,
            DpiScale: 1f,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: cliWins);
        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        RaviaRendererSelectionResult handoffRes = RaviaRendererSelector.Select(probe, in handoffReq, attempts, out int count);
        Assert.True(handoffRes.Succeeded);
        Assert.False(hardwareCalled);
        Assert.True(sysSwCalled);
        Assert.Equal(1, count);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, handoffRes.RendererInfo.ActiveBackend);
        Assert.Equal(RaviaRendererMode.Auto, handoffRes.PolicyResolution.RequestedMode);
        Assert.True(handoffRes.PolicyResolution.PreferSystemSoftwareAdapter);
        Assert.True(handoffRes.PolicyResolution.IgnoredEnvironmentOverride);

        // Builder extensions store explicit args and custom failure reporter.
        var reporter = new RecordingFailureReporter();
        string[] customArgs = ["--renderer=software"];
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseRendererArgs(customArgs)
            .UseRendererFailureReporter(reporter)
            .BuildConfiguration();
        Assert.Same(customArgs, cfg.ResolveCommandLineArgs());
        Assert.Same(reporter, cfg.ResolveFailureReporter(isInteractiveSession: true));

        // 0 B GC gate on TryParseArgs and ResolvePolicy.
        string[] gcArgs = ["--tab=d", "--renderer=system-software"];
        _ = RaviaRendererCli.TryParseArgs(gcArgs);
        _ = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, gcArgs, "software");
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RaviaRendererCliParseResult p = RaviaRendererCli.TryParseArgs(gcArgs);
            RaviaRendererResolution r = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, gcArgs, "software");
            Assert.True(p.IsValid);
            Assert.True(r.PreferSystemSoftwareAdapter);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }
}
