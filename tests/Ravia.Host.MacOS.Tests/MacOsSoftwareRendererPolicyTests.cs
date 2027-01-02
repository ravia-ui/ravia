using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW7bLiveStartupAndDialogTestsSupport;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Verifies <see cref="MacOsRendererStartupProbe"/> and <see cref="DelegateStartupProbe"/>
/// enforce managed <c>Ravia.EnableSoftwareRenderer</c> policy separately from truthful
/// <c>IsSoftwareCompiled</c> reporting.
/// </summary>
public sealed class MacOsSoftwareRendererPolicyTests
{
    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MacOsProbe_DisabledManagedPolicy_RejectsSoftwareAndAutoFallback_WhileKeepingCompiledTruthful()
    {
        RaviaSoftwareRendererPolicyState desktopFalse = RaviaSoftwareRendererPolicy.Evaluate(true, false, isMobile: false);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(320f, 240f, 1f);
        var options = new WindowOptions("Policy Probe", 320f, 240f, SmokeCheckMode: true, RendererMode: RaviaRendererMode.Auto);

        using var probe = new MacOsRendererStartupProbe(
            options,
            metrics,
            hasMetalLayer: () => false,
            getNativeSurfaceHandle: () => 0,
            createCpuPresenter: () => throw new InvalidOperationException("Presenter must not be created when software policy is disabled."),
            surfaceFactory: null,
            presenterOverride: null,
            softwareCompiledOverride: true,
            softwarePolicyOverride: desktopFalse);

        Assert.True(probe.IsSoftwareCompiled);
        Assert.Equal(desktopFalse, probe.SoftwarePolicy);

        // Direct TryCreateBuiltInCpu fails with UnsupportedMode and managed-policy diagnostic (0 native allocations).
        RaviaStartupProbeOutcome directCpu = probe.TryCreateBuiltInCpu(320u, 240u, 0UL);
        Assert.False(directCpu.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, directCpu.FailureStage);
        Assert.Equal(RaviaStatus.Unsupported, directCpu.Status);
        Assert.Contains("RaviaEnableSoftwareRenderer=false", directCpu.Detail, StringComparison.Ordinal);
        Assert.False(probe.HasUnclaimedResources);

        // Selector under SoftwareOnly fails UnsupportedMode while preserving truthful SoftwareCompiled=true.
        var swReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.SoftwareOnly,
            PhysicalWidth: 320u,
            PhysicalHeight: 240u,
            DpiScale: 1f);
        RaviaRendererSelectionReport swReport = RaviaRendererSelector.SelectWithReport(probe, in swReq);
        Assert.False(swReport.Result.Succeeded);
        Assert.True(swReport.Result.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, swReport.Result.Failure!.Value.FailureStage);
        Assert.Contains("RaviaEnableSoftwareRenderer=false", swReport.Result.Failure.Value.Detail, StringComparison.Ordinal);

        // Selector under Auto when Metal layer is inactive fails AllBackendsFailed without creating CPU renderer or presenter.
        var autoReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: 320u,
            PhysicalHeight: 240u,
            DpiScale: 1f);
        RaviaRendererSelectionReport autoReport = RaviaRendererSelector.SelectWithReport(probe, in autoReq);
        Assert.False(autoReport.Result.Succeeded);
        Assert.True(autoReport.Result.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, autoReport.Result.Failure!.Value.FailureStage);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, autoReport.Attempts[^1].FailureStage);
        Assert.False(probe.HasUnclaimedResources);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void DelegateStartupProbe_PropagatesMobilePolicyToSelector()
    {
        RaviaSoftwareRendererPolicyState mobileTrue = RaviaSoftwareRendererPolicy.Evaluate(true, true, isMobile: true);
        int cpuCalls = 0;
        using var probe = new DelegateStartupProbe(
            isSoftwareCompiled: true,
            maxHardwareAttempts: 1,
            hardware: (_, _) => RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No HW"),
            systemSoftware: () => RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported, "No SysSW"),
            builtInCpu: (_, _, _) =>
            {
                cpuCalls++;
                return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
            },
            presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            softwarePolicy: mobileTrue);

        // Auto fallback stays OFF even when mobile has RaviaEnableSoftwareRenderer=true.
        var autoReq = new RaviaRendererSelectionRequest(AppRequestedMode: RaviaRendererMode.Auto, PhysicalWidth: 320u, PhysicalHeight: 240u, DpiScale: 1f);
        RaviaRendererSelectionReport autoReport = RaviaRendererSelector.SelectWithReport(probe, in autoReq);
        Assert.False(autoReport.Result.Succeeded);
        Assert.Equal(0, cpuCalls);
        Assert.True(autoReport.Result.RendererInfo.SoftwareCompiled);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, autoReport.Result.Failure!.Value.FailureStage);

        // Explicit SoftwareOnly is allowed when mobile sets RaviaEnableSoftwareRenderer=true.
        var swReq = new RaviaRendererSelectionRequest(AppRequestedMode: RaviaRendererMode.SoftwareOnly, PhysicalWidth: 320u, PhysicalHeight: 240u, DpiScale: 1f);
        RaviaRendererSelectionReport swReport = RaviaRendererSelector.SelectWithReport(probe, in swReq);
        Assert.True(swReport.Result.Succeeded);
        Assert.Equal(1, cpuCalls);
    }
}
