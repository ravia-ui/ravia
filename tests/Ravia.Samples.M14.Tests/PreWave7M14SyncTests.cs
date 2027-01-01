using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

public sealed class PreWave7M14SyncTests
{
    // Must-Fail #8: Shared M14 showcase builds & renders Shared Form + all {A, C, D, E} lane routes with 0 VisualLinter violations & 0 idle frames.
    [Fact]
    public async Task PreWave7_SharedM14Sample_RendersAllLaneRoutes_ZeroViolations_ZeroIdleFrames()
    {
        using RaviaTestHost host = RaviaTestHost.Create(
            new M14ShowcaseShell(initialTab: 0, requestedMode: RaviaRendererMode.SoftwareOnly),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul),
            });

        // Shared Form tab: verify title, input, submit, reset, 0 VisualLinter issues, and 0 idle renders.
        Assert.NotNull(await host.FindByKeyAsync("m14-shared-title"));
        Assert.NotNull(await host.FindByKeyAsync("m14-shared-badge"));
        host.AssertNoVisualIssues();

        await host.TapAsync(UiTarget.ByKey("m14-submit-btn"));
        Assert.Equal("Submitted", (await host.FindByKeyAsync("m14-shared-status"))?.Text);
        await host.TapAsync(UiTarget.ByKey("m14-reset-btn"));
        Assert.Equal("Ready", (await host.FindByKeyAsync("m14-shared-status"))?.Text);
        await host.WaitForSettledAsync();
        host.AssertIdleZeroRenders();
        long framesBeforeIdle = (await host.GetFrameMetricsAsync()).TotalPresentedFrames;
        _ = host.AdvanceTime(0.5f);
        Assert.Equal(framesBeforeIdle, (await host.GetFrameMetricsAsync()).TotalPresentedFrames);

        // Walk all 4 isolated lane showcase slots (A, C, D, E).
        (string TabKey, string StatusKey)[] laneTabs =
        [
            ("m14-tab-a", "lane-a-status"),
            ("m14-tab-c", "lane-c-status"),
            ("m14-tab-d", "lane-d-status"),
            ("m14-tab-e", "lane-e-status"),
        ];

        foreach ((string tabKey, string statusKey) in laneTabs)
        {
            await host.TapAsync(UiTarget.ByKey(tabKey));
            await host.WaitForSettledAsync();
            UiElementRef? statusNode = await host.FindByKeyAsync(statusKey);
            Assert.NotNull(statusNode);
            host.AssertNoVisualIssues();
            host.AssertIdleZeroRenders();
        }

        // Return to Shared tab and also verify default constructor + HardwareOnly label coverage.
        await host.TapAsync(UiTarget.ByKey("m14-tab-shared"));
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("m14-shared-title"));

        using RaviaTestHost defaultShellHost = RaviaTestHost.Create(
            new M14ShowcaseShell(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            });
        Assert.NotNull(await defaultShellHost.FindByKeyAsync("m14-shared-title"));

        using RaviaTestHost hwLabelHost = RaviaTestHost.Create(
            new M14ShowcaseShell(initialTab: 0, requestedMode: RaviaRendererMode.HardwareOnly),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            });
        Assert.NotNull(await hwLabelHost.FindByKeyAsync("m14-shared-title"));
    }

    [Fact]
    public void PreWave7_ContractsAndFixtures_ValueEquality_Exceptions_And_EdgePaths()
    {
        // Value equality on all 5 frozen C-ABI structs.
        RaviaNativeRendererCapabilities capsA = RaviaSoftwareRenderer.QueryNativeCapabilities();
        RaviaNativeRendererCapabilities capsB = capsA;
        RaviaNativeRendererCapabilities capsDiff = default;
        Assert.True(capsA == capsB);
        Assert.False(capsA != capsB);
        Assert.True(capsA.Equals((object)capsB));
        Assert.False(capsA.Equals("other"));
        Assert.Equal(capsA.GetHashCode(), capsB.GetHashCode());
        Assert.NotEqual(capsA, capsDiff);

        var optsA = new RaviaSoftwareRendererOptions { Width = 320, Height = 240, PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul };
        var optsB = new RaviaSoftwareRendererOptions { Width = 320, Height = 240, PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul };
        var optsDiff = new RaviaSoftwareRendererOptions { Width = 640, Height = 480, PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul };
        Assert.True(optsA == optsB);
        Assert.True(optsA != optsDiff);
        Assert.True(optsA.Equals((object)optsB));
        Assert.False(optsA.Equals(null));
        Assert.Equal(optsA.GetHashCode(), optsB.GetHashCode());

        var viewA = new RaviaCpuPixelBufferView(0x1000, 1024, 16, 16, 64, RaviaCpuPixelFormat.Rgba8Premul, RaviaCpuColorSpace.Srgb, 1);
        var viewB = new RaviaCpuPixelBufferView(0x1000, 1024, 16, 16, 64, RaviaCpuPixelFormat.Rgba8Premul, RaviaCpuColorSpace.Srgb, 1);
        var viewDiff = new RaviaCpuPixelBufferView(0x1000, 1024, 16, 16, 64, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, 2);
        Assert.True(viewA == viewB);
        Assert.True(viewA != viewDiff);
        Assert.True(viewA.Equals((object)viewB));
        Assert.False(viewA.Equals(123));
        Assert.Equal(viewA.GetHashCode(), viewB.GetHashCode());

        Span<RaviaAdapterAttemptInfo> reportAttempts = stackalloc RaviaAdapterAttemptInfo[2];
        _ = RaviaHeadlessRenderer.TryCreateWithReport(32, 32, RaviaSurfaceFlags.None, reportAttempts, out RaviaGpuSelectionReport reportA, out RaviaHeadlessRenderer? tmpHeadless);
        tmpHeadless?.Dispose();
        RaviaGpuSelectionReport reportB = reportA;
        RaviaGpuSelectionReport reportDiff = default;
        Assert.True(reportA == reportB);
        Assert.True(reportA != reportDiff);
        Assert.True(reportA.Equals((object)reportB));
        Assert.False(reportA.Equals(null));
        Assert.Equal(reportA.GetHashCode(), reportB.GetHashCode());

        RaviaAdapterAttemptInfo attemptA = reportAttempts[0];
        RaviaAdapterAttemptInfo attemptB = attemptA;
        RaviaAdapterAttemptInfo attemptDiff = default;
        Assert.True(attemptA == attemptB);
        Assert.False(attemptA != attemptB);
        Assert.True(attemptA.Equals((object)attemptB));
        Assert.False(attemptA.Equals(null));
        Assert.Equal(attemptA.GetHashCode(), attemptB.GetHashCode());
        _ = attemptA == attemptDiff;
        _ = attemptA.ToPortableRecord();

        // RendererModeTypes: DefaultHardware, DefaultBuiltInCpu, WithActiveCapabilities, FailureInfo, SelectionException.
        Assert.True(RaviaRendererInfo.DefaultHardware.WgpuInitialized);
        Assert.False(RaviaRendererInfo.DefaultBuiltInCpu.WgpuInitialized);
        RaviaRendererInfo updated = RaviaRendererInfo.DefaultBuiltInCpu.WithActiveCapabilities(RenderCapabilities.BackdropBlur);
        Assert.Equal(RenderCapabilities.BackdropBlur, updated.ActiveCapabilities);

        var attemptRec = new RaviaRendererAttemptRecord(0, RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, 2, false);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, attemptRec.FailureStage);
        var failNoDetail = new RaviaRendererFailureInfo(RaviaRendererMode.HardwareOnly, RaviaRendererFailureStage.DeviceCreation, 3, 1, "No GPU");
        var failWithDetail = new RaviaRendererFailureInfo(RaviaRendererMode.HardwareOnly, RaviaRendererFailureStage.DeviceCreation, 3, 1, "No GPU", "Driver detail");
        var ex1 = new RaviaRendererSelectionException(failNoDetail);
        var ex2 = new RaviaRendererSelectionException(failWithDetail, new InvalidOperationException("inner"));
        Assert.Equal(failNoDetail, ex1.Failure);
        Assert.Contains("No GPU", ex1.Message, StringComparison.Ordinal);
        Assert.Contains("Driver detail", ex2.Message, StringComparison.Ordinal);
        Assert.NotNull(ex2.InnerException);

        // CpuPixelBufferBounds negative cases.
        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(0, 10, out _, out _, out bool overZero));
        Assert.False(overZero);
        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(16_385, 1, out _, out _, out bool overDim));
        Assert.False(overDim);

        // CpuCaptureResult, SyntheticCpuPixelProducer, RecordingCpuBitmapPresenter, and TestFrameRenderer edge paths.
        var capResult = new CpuCaptureResult(RaviaStatus.Ok, RaviaRendererInfo.DefaultBuiltInCpu, default, null, 1.5);
        Assert.Equal(1.5, capResult.RenderDurationMs);

        Assert.Throws<RaviaNativeException>(() => _ = new SyntheticCpuPixelProducer(0, 10));
        Assert.Throws<RaviaNativeException>(() => _ = new SyntheticCpuPixelProducer(8192, 4097));

        using var producer = new SyntheticCpuPixelProducer(64, 48, RaviaCpuPixelFormat.Bgra8Premul);
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        FrameBuilder fb = arena.BeginFrame(64f, 48f, 1f);
        _ = fb.OpenBox(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(48f) }, 1u, 1u);
        fb.CloseBox();

        ThemePalette light = ThemePalettes.Light;
        producer.SetTheme(in light);
        producer.TrimImageCache(ctx, aggressive: false);
        Assert.Equal(1, producer.TrimCount);
        Assert.True(producer.TryGetImageCacheStats(out RaviaImageCacheStats cacheStats));
        Assert.Equal(0UL, cacheStats.BudgetBytes);
        Assert.Equal(RaviaStatus.Ok, producer.RenderFrame(ctx, arena, out _));

        // Invalid resize & buffer-too-small copy.
        Assert.Equal(RaviaStatus.InvalidArgument, producer.Resize(0, 48));
        Assert.Equal(RaviaStatus.BudgetExceeded, producer.Resize(8192, 4097));
        Assert.Equal(RaviaStatus.OutOfMemory, producer.CopyRgba8Straight(new byte[16], out uint cw, out uint ch));
        Assert.Equal(64u, cw);
        Assert.Equal(48u, ch);

        byte[] fullBuf = new byte[64 * 48 * 4];
        Assert.Equal(RaviaStatus.Ok, producer.CopyRgba8Straight(fullBuf, out _, out _));

        // RecordingCpuBitmapPresenter invalid / injected / clear / invalidate / dispose paths.
        using var presenter = new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);
        RaviaCpuPixelBufferView badView = default;
        Assert.Equal(RaviaStatus.InvalidArgument, presenter.Present(in badView, 1f));
        Assert.Equal(RaviaStatus.InvalidArgument, presenter.Present(in viewA, 0f));
        presenter.InjectedPresentStatus = RaviaStatus.RenderFailed;
        Assert.Equal(RaviaStatus.RenderFailed, presenter.Present(in viewA, 1f));
        presenter.InjectedPresentStatus = RaviaStatus.Ok;
        presenter.Resize(128, 96, 2f);
        presenter.Invalidate();
        presenter.Clear();
        Assert.Equal(1, presenter.ResizeCount);
        Assert.Equal(1, presenter.InvalidateCount);
        Assert.Equal(1, presenter.ClearCount);
        presenter.Dispose();
        Assert.True(presenter.IsDisposed);
        Assert.Equal(RaviaStatus.InvalidHandle, presenter.Present(in viewA, 1f));

        // TestFrameRenderer software-mode lifecycle: RenderFrame, SetTheme, TryRedrawCached, TrimImageCache, Readback, Dispose.
        using var testRenderer = new TestFrameRenderer(
            ctx,
            128,
            96,
            in light,
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            maxViewportBytes: 0,
            maxVideoBytes: 0,
            rendererMode: RaviaRendererMode.SoftwareOnly,
            forceSystemSoftwareAdapter: false,
            cpuProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Straight));
        Assert.False(testRenderer.IsCpuActive);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, testRenderer.RendererInfo.ActiveBackend);
        testRenderer.EnsureGpuRenderer(out bool activated);
        Assert.True(activated);
        Assert.True(testRenderer.IsCpuActive);
        _ = testRenderer.RenderFrame(arena, in light, out long frameGen);
        Assert.True(frameGen > 0);
        testRenderer.SetTheme(in light);
        Assert.Equal(default, testRenderer.RedrawCached());
        Assert.False(testRenderer.TryRedrawCached(out _));
        Assert.False(testRenderer.TryRedrawCached(frameGen, out _));
        Assert.False(testRenderer.TryRedrawCached(frameGen, in light, out _));
        testRenderer.TrimImageCache(aggressive: true);
        Assert.True(testRenderer.HasValidReadback);
        byte[] capBuf = new byte[128 * 96 * 4];
        Assert.Equal(RaviaStatus.Ok, testRenderer.TryCaptureRgba8(capBuf, out uint capW, out uint capH, out _));
        Assert.Equal(128u, capW);
        Assert.Equal(96u, capH);
        Assert.Equal(RaviaStatus.OutOfMemory, testRenderer.TryCaptureRgba8(new byte[16], out _, out _, out _));

        // SyntheticCpuPixelProducer injected failure, lease contention, and post-dispose guards.
        producer.InjectedRenderStatus = RaviaStatus.RenderFailed;
        Assert.Equal(RaviaStatus.RenderFailed, producer.RenderFrame(ctx, arena, out _));
        producer.InjectedRenderStatus = RaviaStatus.Ok;
        Assert.Equal(RaviaStatus.Ok, producer.AcquireFrameLease(out RaviaCpuPixelLease activeLease));
        Assert.Equal(RaviaStatus.RenderFailed, producer.AcquireFrameLease(out _));
        Assert.Equal(RaviaStatus.RenderFailed, producer.Resize(32, 32));
        Assert.Equal(RaviaStatus.RenderFailed, producer.RenderFrame(ctx, arena, out _));
        producer.ReleaseFrameLease(0);
        activeLease.Dispose();
        producer.Dispose();
        producer.Dispose(); // idempotent
        Assert.True(producer.IsBackingMemoryFreed);
        Assert.Equal(RaviaStatus.InvalidHandle, producer.Resize(32, 32));
        producer.SetTheme(in light);
        Assert.Equal(RaviaStatus.InvalidHandle, producer.RenderFrame(ctx, arena, out _));
        Assert.Equal(RaviaStatus.InvalidHandle, producer.AcquireFrameLease(out _));
        Assert.Equal(RaviaStatus.InvalidHandle, producer.CopyRgba8Straight(fullBuf, out _, out _));
        Assert.False(producer.TryGetImageCacheStats(out _));

        // DeterministicRendererProbe edge branches (empty hardware outcomes, presenter fail, uncompiled software).
        var emptyProbe = new DeterministicRendererProbe(
            hardwareOutcomes: [],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));
        Assert.False(emptyProbe.WgpuProbeInvoked);
        Assert.False(emptyProbe.TryCreateHardware(0, disallowSystemSoftwareAdapter: false).Succeeded);
        Assert.True(emptyProbe.WgpuProbeInvoked);
        Assert.Equal(1, emptyProbe.MaxHardwareAttempts);
        DeterministicRendererProbe presenterFail = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: true);
        Assert.True(presenterFail.TryCreateBuiltInCpu(320, 240, 0).Succeeded);
        Assert.False(presenterFail.TryCreateCpuPresenter(320, 240, 1f).Succeeded);
        DeterministicRendererProbe uncompiled = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: false);
        Assert.False(uncompiled.IsSoftwareCompiled);
        Assert.False(uncompiled.TryCreateBuiltInCpu(320, 240, 0).Succeeded);

        // M14ShowcaseCli argument parsing, warmup skip, and SmokeCheckOptions wiring.
        Assert.True(M14ShowcaseCli.IsWarmupOnly(["--warmup-shader-cache"]));
        Assert.False(M14ShowcaseCli.IsWarmupOnly([]));
        Assert.True(M14ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.SoftwareOnly));
        Assert.True(M14ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.Auto, "software"));
        Assert.False(M14ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.HardwareOnly, "software"));
        Assert.Equal(0, M14ShowcaseCli.ParseTabArg([]));
        Assert.Equal(1, M14ShowcaseCli.ParseTabArg(["--tab=a"]));
        Assert.Equal(2, M14ShowcaseCli.ParseTabArg(["--tab=lane-c"]));
        Assert.Equal(3, M14ShowcaseCli.ParseTabArg(["--tab=d"]));
        Assert.Equal(4, M14ShowcaseCli.ParseTabArg(["--tab=lane-e"]));
        Assert.Equal(0, M14ShowcaseCli.ParseTabArg(["--tab=shared"]));
        Assert.Equal(RaviaRendererMode.Auto, M14ShowcaseCli.ParseRendererModeArg([]));
        Assert.Equal(RaviaRendererMode.HardwareOnly, M14ShowcaseCli.ParseRendererModeArg(["--renderer=hardware"]));
        Assert.Equal(RaviaRendererMode.SoftwareOnly, M14ShowcaseCli.ParseRendererModeArg(["--renderer=software"]));
        Assert.Equal(RaviaRendererMode.Auto, M14ShowcaseCli.ParseRendererModeArg(["--renderer=auto"]));
        WindowOptions smokeOpts = M14ShowcaseCli.CreateWindowOptions(["--smoke-check"], RaviaRendererMode.Auto);
        Assert.True(smokeOpts.SmokeCheckMode);
        Assert.NotNull(smokeOpts.SmokeCheckOptions);
        WindowOptions interactiveOpts = M14ShowcaseCli.CreateWindowOptions([], RaviaRendererMode.SoftwareOnly);
        Assert.False(interactiveOpts.SmokeCheckMode);
        Assert.Null(interactiveOpts.SmokeCheckOptions);
    }
}
