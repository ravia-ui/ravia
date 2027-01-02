using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Verifies DX3 W5.1 managed software renderer policy separation from <c>IsSoftwareCompiled</c> across
/// <see cref="RaviaRendererSelector"/>, <see cref="DesktopRendererStartupCoordinator"/>,
/// <see cref="RaviaRendererFailureFormatter"/>, <see cref="RaviaApp.HeadlessRendererStartupProbe"/>,
/// <see cref="RaviaSoftwareTestSession"/>, <see cref="TestFrameRenderer"/>, and <see cref="CpuCaptureHarness"/>,
/// including separate-process proof against identical native engine bytes.
/// </summary>
public sealed class SoftwareRendererPolicyHostTests(ITestOutputHelper output)
{
    private const string ChildModeEnv = "RAVIA_SW_POLICY_HOST_CHILD_MODE";
    private const string ChildResultPathEnv = "RAVIA_SW_POLICY_HOST_RESULT_PATH";

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void SelectorAndSimulator_EnforceDesktopAndMobilePolicyMatrix_SeparatelyFromIsSoftwareCompiled()
    {
        RaviaSoftwareRendererPolicyState desktopUnset = RaviaSoftwareRendererPolicy.Evaluate(false, false, isMobile: false);
        RaviaSoftwareRendererPolicyState desktopTrue = RaviaSoftwareRendererPolicy.Evaluate(true, true, isMobile: false);
        RaviaSoftwareRendererPolicyState desktopFalse = RaviaSoftwareRendererPolicy.Evaluate(true, false, isMobile: false);
        RaviaSoftwareRendererPolicyState mobileUnset = RaviaSoftwareRendererPolicy.Evaluate(false, false, isMobile: true);
        RaviaSoftwareRendererPolicyState mobileTrue = RaviaSoftwareRendererPolicy.Evaluate(true, true, isMobile: true);
        RaviaSoftwareRendererPolicyState mobileFalse = RaviaSoftwareRendererPolicy.Evaluate(true, false, isMobile: true);

        var swRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.SoftwareOnly,
            PhysicalWidth: 640u,
            PhysicalHeight: 400u,
            DpiScale: 1f);
        var autoRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: 640u,
            PhysicalHeight: 400u,
            DpiScale: 1f);

        // 1. Desktop Unset & true allow both forced SoftwareOnly and Auto fallback.
        foreach (RaviaSoftwareRendererPolicyState allowed in new[] { desktopUnset, desktopTrue })
        {
            DeterministicRendererProbe swProbe = CreatePolicyProbe(allowed, gpuSucceeds: true);
            RaviaRendererSelectionReport swReport = RaviaRendererSelector.SelectWithReport(swProbe, in swRequest);
            Assert.True(swReport.Result.Succeeded);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, swReport.Result.RendererInfo.ActiveBackend);
            Assert.True(swReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(1, swProbe.BuiltInCpuAttemptCount);

            DeterministicRendererProbe fallbackProbe = CreatePolicyProbe(allowed, gpuSucceeds: false);
            RaviaRendererSelectionReport fallbackReport = RaviaRendererSelector.SelectWithReport(fallbackProbe, in autoRequest);
            Assert.True(fallbackReport.Result.Succeeded);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, fallbackReport.Result.RendererInfo.ActiveBackend);
            Assert.True(fallbackReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(1, fallbackProbe.BuiltInCpuAttemptCount);
        }

        // 2. Desktop false:
        //    - Forced SoftwareOnly fails UnsupportedMode with truthful SoftwareCompiled=true & 0 CPU calls.
        //    - Auto succeeds on GPU when GPU works.
        //    - Auto fails AllBackendsFailed (with UnsupportedMode on CPU stage) when GPU fails, NEVER calling CPU.
        {
            DeterministicRendererProbe forcedProbe = CreatePolicyProbe(desktopFalse, gpuSucceeds: true);
            RaviaRendererSelectionReport forcedReport = RaviaRendererSelector.SelectWithReport(forcedProbe, in swRequest);
            Assert.False(forcedReport.Result.Succeeded);
            Assert.False(forcedReport.Result.WgpuProbed);
            Assert.True(forcedReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, forcedProbe.BuiltInCpuAttemptCount);
            Assert.Equal(0, forcedProbe.PresenterAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, forcedReport.Result.Failure!.Value.FailureStage);
            Assert.Equal((uint)RaviaStatus.Unsupported, forcedReport.Result.Failure.Value.StatusCode);
            Assert.Contains("RaviaEnableSoftwareRenderer=false", forcedReport.Result.Failure.Value.Detail, StringComparison.Ordinal);

            RaviaRendererFailureInfo forcedFailure = forcedReport.Result.Failure.Value;
            RaviaRendererFailureMessage formatted = RaviaRendererFailureFormatter.Format(in forcedFailure, [.. forcedReport.Attempts]);
            Assert.Contains("no native rebuild required", formatted.Remediation, StringComparison.OrdinalIgnoreCase);

            DeterministicRendererProbe autoGpuProbe = CreatePolicyProbe(desktopFalse, gpuSucceeds: true);
            RaviaRendererSelectionReport autoGpuReport = RaviaRendererSelector.SelectWithReport(autoGpuProbe, in autoRequest);
            Assert.True(autoGpuReport.Result.Succeeded);
            Assert.Equal(RaviaRendererBackendKind.HardwareGpu, autoGpuReport.Result.RendererInfo.ActiveBackend);
            Assert.True(autoGpuReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, autoGpuProbe.BuiltInCpuAttemptCount);

            DeterministicRendererProbe autoFailProbe = CreatePolicyProbe(desktopFalse, gpuSucceeds: false);
            RaviaRendererSelectionReport autoFailReport = RaviaRendererSelector.SelectWithReport(autoFailProbe, in autoRequest);
            Assert.False(autoFailReport.Result.Succeeded);
            Assert.True(autoFailReport.Result.WgpuProbed);
            Assert.True(autoFailReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, autoFailProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, autoFailReport.Result.Failure!.Value.FailureStage);
            Assert.Equal((uint)RaviaStatus.Unsupported, autoFailReport.Result.Failure.Value.StatusCode);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, autoFailReport.Attempts[^1].FailureStage);
            Assert.Contains("RaviaEnableSoftwareRenderer=false", autoFailReport.Result.Failure.Value.Detail, StringComparison.Ordinal);

            RaviaRendererFailureInfo autoFailure = autoFailReport.Result.Failure.Value;
            RaviaRendererFailureMessage autoFormatted = RaviaRendererFailureFormatter.Format(in autoFailure, [.. autoFailReport.Attempts]);
            Assert.Contains("no native rebuild required", autoFormatted.Remediation, StringComparison.OrdinalIgnoreCase);

            // RaviaSoftwareTestSession.SimulateStartup mirrors the exact same policy separation.
            DeterministicRendererProbe simProbe = CreatePolicyProbe(desktopFalse, gpuSucceeds: false);
            RendererStartupSimulationResult simAuto = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, simProbe);
            Assert.False(simAuto.Succeeded);
            Assert.True(simAuto.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, simProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, simAuto.Failure!.Value.FailureStage);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, simAuto.Attempts[^1].FailureStage);
        }

        // 3. Mobile Unset & Mobile false: BOTH direct creation and host automatic fallback disabled.
        foreach (RaviaSoftwareRendererPolicyState mobileDisallowed in new[] { mobileUnset, mobileFalse })
        {
            DeterministicRendererProbe directProbe = CreatePolicyProbe(mobileDisallowed, gpuSucceeds: true);
            RaviaRendererSelectionReport directReport = RaviaRendererSelector.SelectWithReport(directProbe, in swRequest);
            Assert.False(directReport.Result.Succeeded);
            Assert.True(directReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, directProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, directReport.Result.Failure!.Value.FailureStage);

            DeterministicRendererProbe fallbackProbe = CreatePolicyProbe(mobileDisallowed, gpuSucceeds: false);
            RaviaRendererSelectionReport fallbackReport = RaviaRendererSelector.SelectWithReport(fallbackProbe, in autoRequest);
            Assert.False(fallbackReport.Result.Succeeded);
            Assert.True(fallbackReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, fallbackProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, fallbackReport.Result.Failure!.Value.FailureStage);
        }

        // 4. Mobile true: explicit direct creation allowed, host automatic fallback ALWAYS OFF!
        {
            DeterministicRendererProbe directProbe = CreatePolicyProbe(mobileTrue, gpuSucceeds: true);
            RaviaRendererSelectionReport directReport = RaviaRendererSelector.SelectWithReport(directProbe, in swRequest);
            Assert.True(directReport.Result.Succeeded);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, directReport.Result.RendererInfo.ActiveBackend);
            Assert.Equal(1, directProbe.BuiltInCpuAttemptCount);

            DeterministicRendererProbe fallbackProbe = CreatePolicyProbe(mobileTrue, gpuSucceeds: false);
            RaviaRendererSelectionReport fallbackReport = RaviaRendererSelector.SelectWithReport(fallbackProbe, in autoRequest);
            Assert.False(fallbackReport.Result.Succeeded);
            Assert.True(fallbackReport.Result.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, fallbackProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, fallbackReport.Result.Failure!.Value.FailureStage);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, fallbackReport.Attempts[^1].FailureStage);
            Assert.Contains("mobile host automatic fallback is always off", fallbackReport.Result.Failure.Value.Detail, StringComparison.Ordinal);

            DeterministicRendererProbe simFallbackProbe = CreatePolicyProbe(mobileTrue, gpuSucceeds: false);
            RendererStartupSimulationResult simMobileFallback = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, simFallbackProbe);
            Assert.False(simMobileFallback.Succeeded);
            Assert.True(simMobileFallback.RendererInfo.SoftwareCompiled);
            Assert.Equal(0, simFallbackProbe.BuiltInCpuAttemptCount);
            Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, simMobileFallback.Failure!.Value.FailureStage);
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void PreWindowCoordinatorAndHeadlessProbe_EnforcePolicyWithoutFlashingWindow()
    {
        RaviaSoftwareRendererPolicyState desktopFalse = RaviaSoftwareRendererPolicy.Evaluate(true, false, isMobile: false);
        RaviaRendererResolution swRes = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, ["--renderer=software"], null);

        Assert.False(DesktopRendererStartupCoordinator.TryCheckPreWindowSoftwareAllowed(
            in swRes,
            isSoftwareCompiled: true,
            desktopFalse,
            out RaviaRendererFailureInfo failure,
            out RaviaRendererAttemptRecord attempt));
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, failure.FailureStage);
        Assert.Equal((uint)RaviaStatus.Unsupported, failure.StatusCode);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, attempt.BackendKind);
        Assert.Contains("RaviaEnableSoftwareRenderer=false", failure.Detail, StringComparison.Ordinal);

        // Primary startup sequence must report terminal failure WITHOUT calling createBackend.
        int backendCreated = 0;
        var reporter = new RecordingFailureReporter();
        bool started = DesktopRendererStartupCoordinator.TryRunPrimaryStartupSequence(
            in swRes,
            isSoftwareCompiled: true,
            desktopFalse,
            reporter,
            createBackend: _ =>
            {
                backendCreated++;
                return new object();
            },
            disposeUnattachedBackend: _ => { },
            createProbe: _ => CreatePolicyProbe(desktopFalse, gpuSucceeds: true),
            getMetrics: _ => ViewportMetrics.FromLogical(640f, 400f, 1f),
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            out object? backend,
            out _);

        Assert.False(started);
        Assert.Null(backend);
        Assert.Equal(0, backendCreated);
        Assert.Equal(1, reporter.CallCount);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, reporter.LastFailure.FailureStage);

        // HeadlessRendererStartupProbe also honors explicit disabled policy while keeping IsSoftwareCompiled truthful.
        using var headlessProbe = new RaviaApp.HeadlessRendererStartupProbe(
            64u,
            48u,
            softwareCompiledOverride: true,
            softwarePolicyOverride: desktopFalse);
        Assert.True(headlessProbe.IsSoftwareCompiled);
        RaviaStartupProbeOutcome cpuOutcome = headlessProbe.TryCreateBuiltInCpu(64u, 48u, 0UL);
        Assert.False(cpuOutcome.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, cpuOutcome.FailureStage);
        Assert.Equal(RaviaStatus.Unsupported, cpuOutcome.Status);
        Assert.Contains("RaviaEnableSoftwareRenderer=false", cpuOutcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void HostStartupPolicy_ChildProcessProbe()
    {
        string? mode = Environment.GetEnvironmentVariable(ChildModeEnv);
        if (string.IsNullOrWhiteSpace(mode))
        {
            Assert.True(RaviaSoftwareRendererPolicy.IsAllowed);
            return;
        }

        string resultPath = Environment.GetEnvironmentVariable(ChildResultPathEnv)
            ?? throw new InvalidOperationException($"{ChildResultPathEnv} must be set when {ChildModeEnv} is active.");

        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        (string loadedPath, string loadedSha256) = ResolveLoadedNativeLibraryIdentity();

        RaviaRendererResolution forcedSwRes = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, ["--renderer=software"], null);
        bool preWindowOk = DesktopRendererStartupCoordinator.TryCheckPreWindowSoftwareCompiled(
            in forcedSwRes,
            caps.IsSoftwareCompiled,
            out RaviaRendererFailureInfo preFailure,
            out _);

        using var liveHeadlessProbe = new RaviaApp.HeadlessRendererStartupProbe(64u, 48u);
        var forcedSwReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: forcedSwRes.RequestedMode,
            PhysicalWidth: 64u,
            PhysicalHeight: 48u,
            DpiScale: 1f,
            RequireCpuPresenter: false,
            InheritedPolicyResolution: forcedSwRes);
        RaviaRendererSelectionReport forcedSwReport = RaviaRendererSelector.SelectWithReport(liveHeadlessProbe, in forcedSwReq);

        // Auto on live headless GPU probe: must select GPU even when software is disabled!
        using var autoGpuProbe = new RaviaApp.HeadlessRendererStartupProbe(64u, 48u);
        var autoReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: 64u,
            PhysicalHeight: 48u,
            DpiScale: 1f,
            RequireCpuPresenter: false);
        RaviaRendererSelectionReport autoGpuReport = RaviaRendererSelector.SelectWithReport(autoGpuProbe, in autoReq);

        // Auto when GPU fails: uses process-cached RaviaSoftwareRendererPolicy.Current on DeterministicRendererProbe.
        DeterministicRendererProbe gpuFailProbe = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RaviaRendererSelectionReport autoGpuFailReport = RaviaRendererSelector.SelectWithReport(gpuFailProbe, in autoReq);

        // CpuCaptureHarness + TestFrameRenderer behavior under current process policy.
        RaviaStatus captureStatus;
        RaviaRendererFailureStage captureFailureStage;
        bool captureSoftwareCompiled;
        using (var arena = new FrameArena())
        using (CpuCaptureHarness harness = CpuCaptureHarness.CreateNativeSoftware())
        {
            FrameBuilder fb = arena.BeginFrame(64f, 48f, 1f);
            Style root = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(48f) };
            _ = fb.Box(in root, 1u, 1u);
            ThemePalette palette = ThemePalettes.Dark;
            CpuCaptureResult cap = harness.CaptureFrame(arena, in palette, 64u, 48u);
            captureStatus = cap.Status;
            captureFailureStage = cap.RendererInfo.LastFailureStage;
            captureSoftwareCompiled = cap.RendererInfo.SoftwareCompiled;
        }

        RaviaRendererFailureStage testFrameSwStage = RaviaRendererFailureStage.None;
        string testFrameSwDetail = string.Empty;
        using (var ctx = new RaviaGpuContext())
        using (var renderer = new TestFrameRenderer(
            ctx,
            64u,
            48u,
            ThemePalettes.Dark,
            CpuPixelBufferBounds.DefaultImageCacheBytes,
            maxViewportBytes: 0UL,
            maxVideoBytes: 0UL,
            rendererMode: RaviaRendererMode.SoftwareOnly))
        {
            try
            {
                renderer.EnsureGpuRenderer(out _);
            }
            catch (RaviaRendererSelectionException ex)
            {
                testFrameSwStage = ex.Failure.FailureStage;
                testFrameSwDetail = ex.Failure.Detail ?? string.Empty;
            }
        }

        var payload = new JsonObject
        {
            ["mode"] = mode,
            ["loaded_path"] = loadedPath,
            ["loaded_sha256"] = loadedSha256,
            ["is_software_compiled"] = caps.IsSoftwareCompiled,
            ["pre_window_ok"] = preWindowOk,
            ["pre_window_stage"] = preFailure.FailureStage.ToString(),
            ["forced_sw_succeeded"] = forcedSwReport.Result.Succeeded,
            ["forced_sw_stage"] = (forcedSwReport.Result.Failure?.FailureStage ?? RaviaRendererFailureStage.None).ToString(),
            ["forced_sw_compiled"] = forcedSwReport.Result.RendererInfo.SoftwareCompiled,
            ["forced_sw_detail"] = forcedSwReport.Result.Failure?.Detail ?? string.Empty,
            ["auto_gpu_succeeded"] = autoGpuReport.Result.Succeeded,
            ["auto_gpu_backend"] = autoGpuReport.Result.RendererInfo.ActiveBackend.ToString(),
            ["auto_gpu_fail_succeeded"] = autoGpuFailReport.Result.Succeeded,
            ["auto_gpu_fail_backend"] = autoGpuFailReport.Result.RendererInfo.ActiveBackend.ToString(),
            ["auto_gpu_fail_stage"] = (autoGpuFailReport.Result.Failure?.FailureStage ?? RaviaRendererFailureStage.None).ToString(),
            ["auto_gpu_fail_cpu_calls"] = gpuFailProbe.BuiltInCpuAttemptCount,
            ["auto_gpu_fail_compiled"] = autoGpuFailReport.Result.RendererInfo.SoftwareCompiled,
            ["capture_status"] = captureStatus.ToString(),
            ["capture_failure_stage"] = captureFailureStage.ToString(),
            ["capture_software_compiled"] = captureSoftwareCompiled,
            ["test_frame_sw_stage"] = testFrameSwStage.ToString(),
            ["test_frame_sw_detail"] = testFrameSwDetail,
        };
        File.WriteAllText(resultPath, payload.ToJsonString());
    }

    [Fact]
    public void HostStartupPolicy_SeparateProcesses_IdenticalEngineBytes_EnforceDesktopAndMobileSwitchStates()
    {
        (string parentPath, string parentSha256) = ResolveLoadedNativeLibraryIdentity();

        JsonObject unset = RunChildHostProbe("unset");
        JsonObject enabled = RunChildHostProbe("true");
        JsonObject disabled = RunChildHostProbe("false");

        string shaUnset = unset["loaded_sha256"]!.GetValue<string>();
        string shaEnabled = enabled["loaded_sha256"]!.GetValue<string>();
        string shaDisabled = disabled["loaded_sha256"]!.GetValue<string>();

        Console.WriteLine($"[w5.1-lane-b-host] Parent engine:   {parentPath} ({parentSha256})");
        Console.WriteLine($"[w5.1-lane-b-host] Child(unset):    {unset["loaded_path"]!.GetValue<string>()} ({shaUnset})");
        Console.WriteLine($"[w5.1-lane-b-host] Child(true):     {enabled["loaded_path"]!.GetValue<string>()} ({shaEnabled})");
        Console.WriteLine($"[w5.1-lane-b-host] Child(false):    {disabled["loaded_path"]!.GetValue<string>()} ({shaDisabled})");
        output.WriteLine($"[w5.1-lane-b-host] Parent engine:   {parentPath} ({parentSha256})");
        output.WriteLine($"[w5.1-lane-b-host] Child(unset):    {unset["loaded_path"]!.GetValue<string>()} ({shaUnset})");
        output.WriteLine($"[w5.1-lane-b-host] Child(true):     {enabled["loaded_path"]!.GetValue<string>()} ({shaEnabled})");
        output.WriteLine($"[w5.1-lane-b-host] Child(false):    {disabled["loaded_path"]!.GetValue<string>()} ({shaDisabled})");

        Assert.Equal(parentSha256, shaUnset);
        Assert.Equal(parentSha256, shaEnabled);
        Assert.Equal(parentSha256, shaDisabled);

        // Unset & true permit forced --renderer=software and Auto CPU fallback.
        foreach (JsonObject allowed in new[] { unset, enabled })
        {
            Assert.True(allowed["is_software_compiled"]!.GetValue<bool>());
            Assert.True(allowed["pre_window_ok"]!.GetValue<bool>());
            Assert.True(allowed["forced_sw_succeeded"]!.GetValue<bool>());
            Assert.True(allowed["auto_gpu_succeeded"]!.GetValue<bool>());
            Assert.True(allowed["auto_gpu_fail_succeeded"]!.GetValue<bool>());
            Assert.Equal(nameof(RaviaRendererBackendKind.BuiltInCpu), allowed["auto_gpu_fail_backend"]!.GetValue<string>());
            Assert.Equal(1, allowed["auto_gpu_fail_cpu_calls"]!.GetValue<int>());
            Assert.Equal(nameof(RaviaStatus.Ok), allowed["capture_status"]!.GetValue<string>());
            Assert.Equal(nameof(RaviaRendererFailureStage.None), allowed["test_frame_sw_stage"]!.GetValue<string>());
        }

        // false disables forced --renderer=software and Auto CPU fallback, keeps GPU startup working, keeps SoftwareCompiled truthful.
        Assert.True(disabled["is_software_compiled"]!.GetValue<bool>());
        Assert.False(disabled["pre_window_ok"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaRendererFailureStage.UnsupportedMode), disabled["pre_window_stage"]!.GetValue<string>());
        Assert.False(disabled["forced_sw_succeeded"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaRendererFailureStage.UnsupportedMode), disabled["forced_sw_stage"]!.GetValue<string>());
        Assert.True(disabled["forced_sw_compiled"]!.GetValue<bool>());
        Assert.Contains("RaviaEnableSoftwareRenderer=false", disabled["forced_sw_detail"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.True(disabled["auto_gpu_succeeded"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaRendererBackendKind.HardwareGpu), disabled["auto_gpu_backend"]!.GetValue<string>());

        Assert.False(disabled["auto_gpu_fail_succeeded"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaRendererFailureStage.AllBackendsFailed), disabled["auto_gpu_fail_stage"]!.GetValue<string>());
        Assert.Equal(0, disabled["auto_gpu_fail_cpu_calls"]!.GetValue<int>());
        Assert.True(disabled["auto_gpu_fail_compiled"]!.GetValue<bool>());

        Assert.Equal(nameof(RaviaStatus.Unsupported), disabled["capture_status"]!.GetValue<string>());
        Assert.Equal(nameof(RaviaRendererFailureStage.UnsupportedMode), disabled["capture_failure_stage"]!.GetValue<string>());
        Assert.True(disabled["capture_software_compiled"]!.GetValue<bool>());

        Assert.Equal(nameof(RaviaRendererFailureStage.UnsupportedMode), disabled["test_frame_sw_stage"]!.GetValue<string>());
        Assert.Contains("RaviaEnableSoftwareRenderer=false", disabled["test_frame_sw_detail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    private static DeterministicRendererProbe CreatePolicyProbe(
        RaviaSoftwareRendererPolicyState policy,
        bool gpuSucceeds)
    {
        RaviaStartupProbeOutcome[] hw = gpuSucceeds
            ? [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Mock GPU")]
            : [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No HW GPU")];
        RaviaStartupProbeOutcome sys = RaviaStartupProbeOutcome.Fail(
            RaviaRendererBackendKind.SystemSoftwareGpu,
            RaviaRendererFailureStage.AdapterEnumeration,
            RaviaStatus.GpuInitFailed,
            "No SysSW GPU");
        return new DeterministicRendererProbe(
            hardwareOutcomes: hw,
            systemSoftwareOutcome: sys,
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            isSoftwareCompiled: true,
            softwarePolicyOverride: policy);
    }

    private static (string CanonicalPath, string Sha256) ResolveLoadedNativeLibraryIdentity()
    {
        _ = RaviaSoftwareRenderer.QueryNativeCapabilities();
        string canonical = NativeLibraryIdentity.ResolveNormalLoadedCanonicalPath();
        string sha = NativeLibraryIdentity.ComputeSha256Hex(canonical);
        return (canonical, sha);
    }

    private static JsonObject RunChildHostProbe(string mode)
    {
        string assemblyName = typeof(SoftwareRendererPolicyHostTests).Assembly.GetName().Name!;
        string baseDir = AppContext.BaseDirectory;
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-sw-policy-host-{mode}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string runtimeConfigName = assemblyName + ".runtimeconfig.json";
            foreach (string entry in Directory.EnumerateFileSystemEntries(baseDir))
            {
                string name = Path.GetFileName(entry);
                if (string.Equals(name, runtimeConfigName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string dst = Path.Combine(tempDir, name);
                if (Directory.Exists(entry))
                {
                    Directory.CreateSymbolicLink(dst, entry);
                }
                else
                {
                    File.CreateSymbolicLink(dst, entry);
                }
            }

            JsonObject root = Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllText(Path.Combine(baseDir, runtimeConfigName))));
            JsonObject runtimeOptions = root["runtimeOptions"] as JsonObject ?? new JsonObject();
            root["runtimeOptions"] = runtimeOptions;
            JsonObject configProperties = runtimeOptions["configProperties"] as JsonObject ?? new JsonObject();
            runtimeOptions["configProperties"] = configProperties;

            if (string.Equals(mode, "unset", StringComparison.Ordinal))
            {
                _ = configProperties.Remove(RaviaSoftwareRendererPolicy.AppContextSwitchName);
            }
            else
            {
                configProperties[RaviaSoftwareRendererPolicy.AppContextSwitchName] = string.Equals(mode, "true", StringComparison.Ordinal);
            }

            File.WriteAllText(
                Path.Combine(tempDir, runtimeConfigName),
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            string resultPath = Path.Combine(tempDir, "result.json");
            string dotnetExe = Environment.ProcessPath is { Length: > 0 } p &&
                string.Equals(Path.GetFileNameWithoutExtension(p), "dotnet", StringComparison.OrdinalIgnoreCase)
                ? p
                : "dotnet";

            var psi = new ProcessStartInfo(dotnetExe)
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("vstest");
            psi.ArgumentList.Add(Path.Combine(tempDir, assemblyName + ".dll"));
            psi.ArgumentList.Add("--TestCaseFilter:FullyQualifiedName=Ravia.Rendering.Tests.SoftwareRendererPolicyHostTests.HostStartupPolicy_ChildProcessProbe");

            foreach (string key in new[]
            {
                "COR_ENABLE_PROFILING", "CORECLR_ENABLE_PROFILING", "COR_PROFILER", "CORECLR_PROFILER",
                "COR_PROFILER_PATH", "CORECLR_PROFILER_PATH", "DOTNET_STARTUP_HOOKS",
            })
            {
                _ = psi.Environment.Remove(key);
            }

            psi.Environment[ChildModeEnv] = mode;
            psi.Environment[ChildResultPathEnv] = resultPath;

            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start child host vstest for mode '{mode}'.");
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(60_000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }

                proc.WaitForExit(5_000);
                string timedOutStdout = stdoutTask.Wait(2_000) ? stdoutTask.Result : "<unavailable>";
                string timedOutStderr = stderrTask.Wait(2_000) ? stderrTask.Result : "<unavailable>";
                Assert.Fail($"Child host vstest timed out for mode '{mode}'.\nstdout:\n{timedOutStdout}\nstderr:\n{timedOutStderr}");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            Assert.True(proc.ExitCode == 0, $"Child host vstest failed (exit={proc.ExitCode}) for mode '{mode}'.\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.True(File.Exists(resultPath), $"Child host probe did not write {resultPath}.");
            return Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllText(resultPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            _ = attempts;
            _ = isInteractiveSession;
            CallCount++;
            LastFailure = failure;
        }
    }
}
