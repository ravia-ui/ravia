using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M14;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class PreWave7M14SyncTests
{
    // Must-Fail #1: Exact C-ABI struct sizes, offsets & 0 B growth on existing structs.
    [Fact]
    public void PreWave7_AbiLayoutParity_ExactSizesAndOffsets()
    {
        // Existing core ABI structs remain strictly unchanged (0 B growth).
        Assert.Equal(256, Marshal.SizeOf<ElementNode>());
        Assert.Equal(32, Marshal.SizeOf<NodeEffectExt>());
        Assert.Equal(280, Marshal.SizeOf<FramePacket>());
        Assert.Equal(40, Marshal.SizeOf<RaviaSurfaceDesc>());
        Assert.Equal(16, Marshal.SizeOf<RaviaRenderStats>());

        // New M14 structs match Rust abi_m14.rs byte-for-byte.
        Assert.Equal(24, Marshal.SizeOf<RaviaNativeRendererCapabilities>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.AbiVersion)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.Flags)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuWidth)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuHeight)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuBufferMiB)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.DefaultCpuImageCacheMiB)));

        Assert.Equal(24, Marshal.SizeOf<RaviaSoftwareRendererOptions>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Width)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Height)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.PreferredFormat)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Flags)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.MaxImageCacheBytes)));

        Assert.Equal(40, Marshal.SizeOf<RaviaCpuPixelBufferView>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.DataPtr)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.ByteLength)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Width)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Height)));
        Assert.Equal(24, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.StrideBytes)));
        Assert.Equal(28, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.PixelFormat)));
        Assert.Equal(32, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.ColorSpace)));
        Assert.Equal(36, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Generation)));

        Assert.Equal(32, Marshal.SizeOf<RaviaAdapterAttemptInfo>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.AttemptIndex)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.BackendKind)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.FailureStage)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.Status)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.WgpuDeviceType)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.VendorId)));
        Assert.Equal(24, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.DeviceId)));
        Assert.Equal(28, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.Flags)));

        Assert.Equal(24, Marshal.SizeOf<RaviaGpuSelectionReport>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedBackendKind)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.FailureStage)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.AttemptCount)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedWgpuDeviceType)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedVendorId)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedDeviceId)));
    }

    // Must-Fail #2: Complete SW1 precedence truth table.
    [Theory]
    [InlineData(RaviaRendererMode.HardwareOnly, null, false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "auto", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "hardware", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "software", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "system-software", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "software", true, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "bad-value", true, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, false)]
    [InlineData(RaviaRendererMode.SoftwareOnly, null, false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "software", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "hardware", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "system-software", true, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.Auto, null, false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "  auto  ", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, null, true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "HARDWARE", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.EnvironmentOverride, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "hardware", true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, true, true)]
    [InlineData(RaviaRendererMode.Auto, "  SoFtWaRe ", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.EnvironmentOverride, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "system-software", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.EnvironmentOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "system-software", true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "unknown-mode", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, false)]
    public void PreWave7_PolicyResolver_FullPrecedenceTruthTable(
        RaviaRendererMode appMode,
        string? envValue,
        bool forceSystemSoftware,
        RaviaRendererMode expectedEffective,
        RaviaRendererPreferenceSource expectedSource,
        bool expectedPreferSystemSoftware,
        bool expectedIgnoredEnv,
        bool expectedEnvValid)
    {
        RaviaRendererResolution result = RaviaRendererPolicyResolver.Resolve(appMode, envValue, forceSystemSoftware);
        Assert.Equal(appMode, result.RequestedMode);
        Assert.Equal(expectedEffective, result.EffectiveMode);
        Assert.Equal(expectedSource, result.Source);
        Assert.Equal(expectedPreferSystemSoftware, result.PreferSystemSoftwareAdapter);
        Assert.Equal(expectedIgnoredEnv, result.IgnoredEnvironmentOverride);
        Assert.Equal(expectedEnvValid, result.IsEnvironmentValueValid);
    }

    [Fact]
    public void PreWave7_AppBuilderAndOptions_ForwardRendererModeCleanly()
    {
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseWindowTitle("M14 Builder Test")
            .UseRendererMode(RaviaRendererMode.SoftwareOnly)
            .BuildConfiguration();
        Assert.Equal(RaviaRendererMode.SoftwareOnly, config.RendererMode);

        using RaviaTestHost builderHost = RaviaTestHost.Create(
            RaviaAppBuilder.Create()
                .UseWindowTitle("M14 Builder Host")
                .UseRendererMode(RaviaRendererMode.SoftwareOnly)
                .UseRoot<M14SharedFormScene>(),
            new RaviaTestHostOptions
            {
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul),
            });
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, builderHost.RendererInfo.ActiveBackend);
        Assert.False(builderHost.RendererInfo.WgpuInitialized);

        using RaviaTestHost builderDefaultHost = RaviaTestHost.Create(
            RaviaAppBuilder.Create()
                .UseWindowTitle("M14 Builder Default Host")
                .UseRendererMode(RaviaRendererMode.SoftwareOnly)
                .UseRoot<M14SharedFormScene>());
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, builderDefaultHost.RendererInfo.ActiveBackend);

        WindowOptions windowOptions = config.ToWindowOptions();
        Assert.Equal(RaviaRendererMode.SoftwareOnly, windowOptions.RendererMode);

        var offscreen = new OffscreenRenderOptions(
            width: 320,
            height: 240,
            rendererMode: RaviaRendererMode.HardwareOnly,
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.HardwareOnly, offscreen.RendererMode);
        Assert.True(offscreen.ForceSystemSoftwareAdapter);

        var failure = new RaviaRendererFailureInfo(
            RaviaRendererMode.HardwareOnly,
            RaviaRendererFailureStage.DeviceCreation,
            (uint)RaviaStatus.GpuInitFailed,
            AttemptCount: 2,
            Summary: "No compatible hardware GPU found.",
            Detail: "Metal unavailable");
        var ex = new RaviaRendererSelectionException(failure);
        Assert.Equal(failure, ex.Failure);
        Assert.Contains("Metal unavailable", ex.Message, StringComparison.Ordinal);

        var exNoDetail = new RaviaRendererSelectionException(failure with { Detail = null });
        Assert.Contains("No compatible hardware GPU found.", exNoDetail.Message, StringComparison.Ordinal);
    }

    // Must-Fail #3: Native capabilities query and checked CPU buffer bounds.
    [Fact]
    public void PreWave7_NativeCapabilities_And_CheckedBufferBounds()
    {
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        Assert.Equal(1u, caps.AbiVersion);
        Assert.True(caps.IsSoftwareCompiled);
        Assert.True(caps.IsHardwareProbeSupported);
        Assert.True(caps.IsSystemSoftwareProbeSupported);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, caps.MaxCpuWidth);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, caps.MaxCpuHeight);
        Assert.Equal(128u, caps.MaxCpuBufferMiB);
        Assert.Equal(48u, caps.DefaultCpuImageCacheMiB);
        Assert.True(caps == RaviaSoftwareRenderer.QueryNativeCapabilities());
        Assert.False(caps != RaviaSoftwareRenderer.QueryNativeCapabilities());
        Assert.Equal(caps.GetHashCode(), RaviaSoftwareRenderer.QueryNativeCapabilities().GetHashCode());

        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(960, 620, out uint stride, out ulong bytes, out bool exceedsBudget));
        Assert.Equal(3840u, stride);
        Assert.Equal(2_380_800UL, bytes);
        Assert.False(exceedsBudget);

        // Frozen 4-parameter overload (§4.7A) matches 5-parameter overload.
        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(960, 620, out ulong bytes4, out bool exceeds4));
        Assert.Equal(bytes, bytes4);
        Assert.False(exceeds4);
        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(8192, 4097, out _, out exceeds4));
        Assert.True(exceeds4);

        // Overflow-safe RaviaCpuPixelBufferView.IsValid regression checks (Lens A High finding).
        var overflowZeroStride = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: 0,
            width: 0x4000_0000u,
            height: 1u,
            strideBytes: 0u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overflowZeroStride.IsValid);

        var overflowSmallStride = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: 4,
            width: 0x4000_0001u,
            height: 1u,
            strideBytes: 4u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overflowSmallStride.IsValid);

        var overBudgetView = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: (nuint)(16_384UL * 16_384UL * 4UL),
            width: 16_384u,
            height: 16_384u,
            strideBytes: 16_384u * 4u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overBudgetView.IsValid);

        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(3840, 2160, out stride, out bytes, out exceedsBudget));
        Assert.Equal(15_360u, stride);
        Assert.Equal(33_177_600UL, bytes);
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(0, 100, out _, out _, out exceedsBudget));
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(CpuPixelBufferBounds.MaxDimension + 1, 10, out _, out _, out exceedsBudget));
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(8192, 4097, out _, out _, out exceedsBudget));
        Assert.True(exceedsBudget);
    }

    // Must-Fail #4: Native software & report stubs validate arguments & return Unsupported cleanly.
    [Fact]
    public void PreWave7_NativeSoftwareAndReportStubs_ValidationAndUnsupportedStatus()
    {
        var invalidOpts = new RaviaSoftwareRendererOptions
        {
            Width = 0,
            Height = 64,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            Flags = 0,
            MaxImageCacheBytes = 0,
        };
        Assert.Equal(RaviaStatus.InvalidArgument, RaviaSoftwareRenderer.TryCreate(in invalidOpts, out RaviaSoftwareRenderer? badRenderer));
        Assert.Null(badRenderer);

        var overBudgetOpts = new RaviaSoftwareRendererOptions
        {
            Width = 16_384,
            Height = 16_384,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            Flags = 0,
            MaxImageCacheBytes = 0,
        };
        Assert.Equal(RaviaStatus.BudgetExceeded, RaviaSoftwareRenderer.TryCreate(in overBudgetOpts, out RaviaSoftwareRenderer? oomRenderer));
        Assert.Null(oomRenderer);

        var validOpts = new RaviaSoftwareRendererOptions
        {
            Width = 320,
            Height = 240,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };
        Assert.Equal(RaviaStatus.Ok, RaviaSoftwareRenderer.TryCreate(in validOpts, out RaviaSoftwareRenderer? liveRenderer));
        Assert.NotNull(liveRenderer);
        liveRenderer.Dispose();
        using (var directRenderer = new RaviaSoftwareRenderer(in validOpts))
        {
            Assert.Equal(320u, directRenderer.PhysicalWidth);
            Assert.Equal(240u, directRenderer.PhysicalHeight);
        }

        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[4];

        // Conflicting adapter flags fail fast with InvalidArgument.
        var conflictDesc = new RaviaSurfaceDesc
        {
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            PhysicalWidth = 64,
            PhysicalHeight = 64,
            DpiScale = 1f,
            Flags = RaviaSurfaceFlags.ForceSystemSoftwareAdapter | RaviaSurfaceFlags.DisallowSystemSoftwareAdapter,
        };
        Assert.Equal(
            RaviaStatus.InvalidArgument,
            RaviaGpuSurface.TryCreateWithReport(in conflictDesc, attempts, out RaviaGpuSelectionReport surfReport, out RaviaGpuSurface? surf));
        Assert.Null(surf);

        // ForceSystemSoftwareAdapter reports structured Unsupported attempt until A7b.
        RaviaStatus swHeadlessStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64,
            64,
            RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
            attempts,
            out RaviaGpuSelectionReport swReport,
            out RaviaHeadlessRenderer? swHeadless);
        Assert.Equal(RaviaStatus.Unsupported, swHeadlessStatus);
        Assert.Null(swHeadless);
        Assert.Equal(1u, swReport.AttemptCount);
        Assert.Equal(RaviaRendererBackendKind.Unknown, swReport.SelectedBackend);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, swReport.TerminalFailureStage);
        RaviaRendererAttemptRecord portable = attempts[0].ToPortableRecord();
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, portable.BackendKind);
        Assert.True(portable.IsFallbackAdapter);
        Assert.False(portable.Succeeded);

        // Hardware headless creation succeeds via TryCreateWithReport on macOS GPU.
        RaviaStatus hwStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64,
            64,
            RaviaSurfaceFlags.None,
            attempts,
            out RaviaGpuSelectionReport hwReport,
            out RaviaHeadlessRenderer? hwHeadless);
        Assert.Equal(RaviaStatus.Ok, hwStatus);
        Assert.NotNull(hwHeadless);
        using (hwHeadless)
        {
            Assert.Equal(RaviaRendererBackendKind.HardwareGpu, hwReport.SelectedBackend);
            Assert.Equal(RaviaRendererFailureStage.None, hwReport.TerminalFailureStage);
            Assert.Equal(1u, hwReport.AttemptCount);
            Assert.True(attempts[0].ToPortableRecord().Succeeded);
        }
    }

    // Must-Fail #5: Scoped pixel lease, deferred Dispose(), CopyRgba8Straight & ICpuBitmapPresenter contract.
    [Fact]
    public void PreWave7_ScopedPixelLease_DeferredDispose_And_PresenterContract()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        var producer = new SyntheticCpuPixelProducer(128, 96, RaviaCpuPixelFormat.Bgra8Premul);
        using var presenter = new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);

        // Before Frame 1 -> CacheInvalidated on Acquire and CopyRgba8Straight.
        Assert.Equal(RaviaStatus.CacheInvalidated, producer.AcquireFrameLease(out RaviaCpuPixelLease unrenderedLease));
        Assert.False(unrenderedLease.IsValid);
        Assert.Equal(RaviaStatus.CacheInvalidated, producer.CopyRgba8Straight(Span<byte>.Empty, out uint qW, out uint qH));
        Assert.Equal(128u, qW);
        Assert.Equal(96u, qH);

        // Render Frame 1.
        ThemePalette dark = ThemePalettes.Dark;
        FrameBuilder b = arena.BeginFrame(128f, 96f, 1f);
        _ = b.OpenBox(Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(96f) }, 1u, 1u);
        b.CloseBox();
        Assert.Equal(RaviaStatus.Ok, producer.RenderFrame(context, arena, in dark, out RaviaRenderStats stats));
        Assert.Equal(1u, stats.DrawCalls);

        // CopyRgba8Straight dimension query, OutOfMemory, and full copy.
        Assert.Equal(RaviaStatus.Ok, producer.CopyRgba8Straight(Span<byte>.Empty, out qW, out qH));
        Assert.Equal(128u, qW);
        Assert.Equal(96u, qH);
        Assert.Equal(RaviaStatus.OutOfMemory, producer.CopyRgba8Straight(new byte[16], out _, out _));
        byte[] rgba = new byte[128 * 96 * 4];
        Assert.Equal(RaviaStatus.Ok, producer.CopyRgba8Straight(rgba, out _, out _));
        Assert.Equal(255, rgba[3]);

        // Scoped lease enforces exclusive access and synchronously presents to ICpuBitmapPresenter.
        Assert.Equal(RaviaStatus.Ok, producer.AcquireFrameLease(out RaviaCpuPixelLease lease));
        Assert.True(lease.IsValid);
        RaviaCpuPixelBufferView view = lease.View;
        Assert.True(view.IsValid);
        Assert.True(producer.IsLeased);
        Assert.Equal(RaviaStatus.RenderFailed, producer.AcquireFrameLease(out _));
        Assert.Equal(RaviaStatus.RenderFailed, producer.RenderFrame(context, arena, out _));
        Assert.Equal(RaviaStatus.RenderFailed, producer.Resize(64, 64));

        Assert.Equal(RaviaStatus.Ok, presenter.Present(in view, dpiScale: 2f));
        Assert.Equal(1, presenter.PresentCount);
        Assert.Equal(128u, presenter.PresentedWidth);
        Assert.Equal(96u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);
        Assert.Equal(1u, presenter.LastGeneration);
        Assert.Equal(RaviaCpuPixelFormat.Bgra8Premul, presenter.LastPixelFormat);

        // Dispose() while leased MUST defer native memory teardown until lease.Dispose() (zero UAF, zero throw).
        producer.Dispose();
        Assert.False(producer.IsBackingMemoryFreed);
        Assert.Equal(RaviaStatus.InvalidHandle, producer.Resize(64, 64));

        lease.Dispose();
        lease.Dispose(); // idempotent
        Assert.False(producer.IsLeased);
        Assert.True(producer.IsBackingMemoryFreed);
        Assert.Equal(1, producer.CompletedLeaseCount);

        // Presenter resize, invalidate, clear, and invalid argument guard.
        presenter.Resize(256, 192, 1.5f);
        presenter.Invalidate();
        presenter.Clear();
        Assert.Equal(1, presenter.ResizeCount);
        Assert.Equal(1, presenter.InvalidateCount);
        Assert.Equal(1, presenter.ClearCount);
        Assert.Equal(RaviaStatus.InvalidArgument, presenter.Present(default, dpiScale: 1f));
        Assert.Equal(RaviaStatus.InvalidArgument, presenter.Present(in view, dpiScale: 0f));
    }

    // Must-Fail #6: All 7 m14.md §6 startup scenarios + zero-wgpu RaviaTestHost SoftwareOnly capture.
    [Fact]
    public async Task PreWave7_Fixtures_AllSevenStartupScenarios_And_ZeroWgpuTestHost()
    {
        // 1. Hardware success
        var s1 = DeterministicRendererProbe.HardwareSuccess();
        Assert.True(s1.TryCreateHardware(0, disallowSystemSoftwareAdapter: false).Succeeded);
        Assert.True(s1.WgpuProbeInvoked);

        // 2. Failed first device -> second hardware device succeeds
        var s2 = DeterministicRendererProbe.FailedFirstDeviceThenHardwareSuccess();
        Assert.Equal(2, s2.MaxHardwareAttempts);
        Assert.Equal(RaviaRendererFailureStage.DeviceCreation, s2.TryCreateHardware(0, false).FailureStage);
        Assert.True(s2.TryCreateHardware(1, false).Succeeded);

        // 3. System software adapter success
        var s3 = DeterministicRendererProbe.SystemSoftwareAdapterSuccess();
        Assert.False(s3.TryCreateHardware(0, false).Succeeded);
        RaviaStartupProbeOutcome sysOutcome = s3.TryCreateSystemSoftware();
        Assert.True(sysOutcome.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, sysOutcome.BackendKind);
        Assert.True(sysOutcome.IsFallbackAdapter);

        // 4. Missing adapter/API -> built-in CPU succeeds
        var s4 = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, s4.TryCreateHardware(0, false).FailureStage);
        Assert.False(s4.TryCreateSystemSoftware().Succeeded);
        Assert.True(s4.TryCreateBuiltInCpu(960, 620, CpuPixelBufferBounds.DefaultImageCacheBytes).Succeeded);
        Assert.True(s4.TryCreateCpuPresenter(960, 620, 2f).Succeeded);

        // 5. Failed surface -> built-in CPU succeeds
        var s5 = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, s5.TryCreateHardware(0, false).FailureStage);
        Assert.True(s5.TryCreateBuiltInCpu(960, 620, CpuPixelBufferBounds.DefaultImageCacheBytes).Succeeded);

        // 6. Forced mode (including software-compiled = false reporting UnsupportedMode)
        var s6Disabled = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: false);
        Assert.False(s6Disabled.IsSoftwareCompiled);
        RaviaStartupProbeOutcome unsupportedCpu = s6Disabled.TryCreateBuiltInCpu(960, 620, 0);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, unsupportedCpu.FailureStage);
        Assert.Equal(RaviaStatus.Unsupported, unsupportedCpu.Status);
        Assert.False(s6Disabled.WgpuProbeInvoked);

        // 7. Terminal all-backends failure (CPU init failure & presenter failure)
        var s7CpuFail = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: false);
        Assert.Equal(RaviaRendererFailureStage.SoftwareInit, s7CpuFail.TryCreateBuiltInCpu(960, 620, 0).FailureStage);
        var s7PresenterFail = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: true);
        Assert.True(s7PresenterFail.TryCreateBuiltInCpu(960, 620, 0).Succeeded);
        Assert.Equal(RaviaRendererFailureStage.PresenterInit, s7PresenterFail.TryCreateCpuPresenter(960, 620, 1f).FailureStage);

        // Wired RaviaTestHost SoftwareOnly: NEVER initializes wgpu, defaults ActiveCapabilities to None, captures PNG!
        SyntheticCpuPixelProducer? capturedProducer = null;
        using RaviaTestHost host = RaviaTestHost.Create(new M14SharedFormScene(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
            CpuPixelProducerFactory = (w, h) =>
            {
                capturedProducer = new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul);
                return capturedProducer;
            },
        });

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        Assert.False(host.RendererInfo.WgpuInitialized);
        Assert.Equal(RenderCapabilities.None, host.ActiveCapabilities);
        Assert.Equal(RenderCapabilities.None, host.RendererInfo.ActiveCapabilities);

        RgbaImage screenshot = await host.CaptureScreenshotAsync();
        Assert.NotNull(capturedProducer);
        Assert.Equal(960, screenshot.Width);
        Assert.Equal(620, screenshot.Height);
        Assert.Equal(255, screenshot.Pixels[3]);
        Assert.False(host.RendererInfo.WgpuInitialized);

        // Resize + theme swap work in-place on CPU without initializing wgpu.
        await host.SetViewportAsync(640f, 480f, 1f);
        await host.SetThemeAsync(RaviaThemeMode.Light);
        RgbaImage resized = await host.CaptureScreenshotAsync();
        Assert.Equal(640, resized.Width);
        Assert.Equal(480, resized.Height);
        Assert.False(host.RendererInfo.WgpuInitialized);

        // Failed CPU resize (> 128 MiB budget) must throw without desynchronizing prior dimensions or corrupting capture.
        await Assert.ThrowsAsync<RaviaNativeException>(() => host.SetViewportAsync(16_384f, 16_384f, 1f));
        RgbaImage afterFailedResize = await host.CaptureScreenshotAsync();
        Assert.Equal(640, afterFailedResize.Width);
        Assert.Equal(480, afterFailedResize.Height);
        Assert.False(host.RendererInfo.WgpuInitialized);
    }

    // Must-Fail #7: 0 B steady-state managed GC across policy resolution, lease/present, and M14SharedFormScene loop.
    [Fact]
    public void PreWave7_ZeroGc_PolicyInfoLeaseAndM14FormLoop()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var producer = new SyntheticCpuPixelProducer(320, 240, RaviaCpuPixelFormat.Bgra8Premul);
        using var presenter = new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);

        using RaviaTestHost host = RaviaTestHost.Create(new M14SharedFormScene(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
            EnableGpuRendering = true,
            CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul),
        });

        ThemePalette dark = ThemePalettes.Dark;

        // Warm up JIT, unmanaged readback slab, and layout caches.
        for (int i = 0; i < 4; i++)
        {
            _ = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.Auto, "software", false);
            _ = host.RendererInfo;
            _ = host.StepFrame();

            FrameBuilder warmB = arena.BeginFrame(320f, 240f, 1f);
            _ = warmB.OpenBox(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(240f) }, 1u, 1u);
            warmB.CloseBox();
            Assert.Equal(RaviaStatus.Ok, producer.RenderFrame(context, arena, in dark, out _));
            Assert.Equal(RaviaStatus.Ok, producer.AcquireFrameLease(out RaviaCpuPixelLease warmLease));
            using (warmLease)
            {
                RaviaCpuPixelBufferView warmView = warmLease.View;
                Assert.Equal(RaviaStatus.Ok, presenter.Present(in warmView, 1f));
            }
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            RaviaRendererResolution res = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.HardwareOnly, "software", false);
            if (res.EffectiveMode != RaviaRendererMode.HardwareOnly)
            {
                throw new InvalidOperationException("Unexpected resolution.");
            }

            RaviaRendererInfo info = host.RendererInfo;
            if (info.WgpuInitialized)
            {
                throw new InvalidOperationException("wgpu must not initialize in SoftwareOnly mode.");
            }

            _ = host.StepFrame();

            FrameBuilder b = arena.BeginFrame(320f, 240f, 1f);
            _ = b.OpenBox(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(240f) }, 1u, 1u);
            b.CloseBox();
            if (producer.RenderFrame(context, arena, in dark, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Render failed.");
            }

            if (producer.AcquireFrameLease(out RaviaCpuPixelLease lease) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Lease acquire failed.");
            }

            using (lease)
            {
                RaviaCpuPixelBufferView view = lease.View;
                if (presenter.Present(in view, 1f) != RaviaStatus.Ok)
                {
                    throw new InvalidOperationException("Present failed.");
                }
            }
        }, warmupIterations: 3, measuredIterations: 30, label: "PreWave7 M14.0 zero-GC hot path");
    }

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
    public void PreWave7_SoftwareRendererWrapper_And_ReportHelpers_ValidateAndGuardLifecycle()
    {
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = 320,
            Height = 240,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            Flags = 0,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };
        Assert.Equal(RaviaStatus.Ok, RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? created));
        Assert.NotNull(created);
        created.Dispose();

        // Exercise RaviaGpuSurface.TryCreateWithReport (invalid descriptor) and RaviaHeadlessRenderer.TryCreateWithReport (error + live success).
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[4];
        RaviaSurfaceDesc invalidDesc = default;
        RaviaStatus surfaceStatus = RaviaGpuSurface.TryCreateWithReport(in invalidDesc, attempts, out RaviaGpuSelectionReport surfaceReport, out RaviaGpuSurface? surface);
        Assert.NotEqual(RaviaStatus.Ok, surfaceStatus);
        Assert.Null(surface);
        Assert.NotEqual(RaviaRendererFailureStage.None, surfaceReport.TerminalFailureStage);

        RaviaStatus badHeadlessStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            0,
            0,
            RaviaSurfaceFlags.None,
            attempts,
            out RaviaGpuSelectionReport badHeadlessReport,
            out RaviaHeadlessRenderer? badHeadless);
        Assert.Equal(RaviaStatus.InvalidArgument, badHeadlessStatus);
        Assert.Null(badHeadless);
        Assert.Equal(RaviaRendererBackendKind.Unknown, badHeadlessReport.SelectedBackend);

        RaviaStatus headlessStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64,
            64,
            RaviaSurfaceFlags.None,
            attempts,
            out RaviaGpuSelectionReport headlessReport,
            out RaviaHeadlessRenderer? liveHeadless);
        Assert.Equal(RaviaStatus.Ok, headlessStatus);
        Assert.NotNull(liveHeadless);
        Assert.Equal(RaviaRendererFailureStage.None, headlessReport.TerminalFailureStage);
        liveHeadless.Dispose();

        // Exercise all RaviaSoftwareRenderer methods against the live A7a backend + post-dispose InvalidHandle fast guards.
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(320f, 240f, 1f);
        _ = b.OpenBox(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(240f) }, 1u, 1u);
        b.CloseBox();
        ThemePalette dark = ThemePalettes.Dark;

        using var wrapper = new RaviaSoftwareRenderer(in opts);
        Assert.Equal(320u, wrapper.PhysicalWidth);
        Assert.Equal(240u, wrapper.PhysicalHeight);
        Assert.Equal(RaviaCpuPixelFormat.Rgba8Premul, wrapper.NativePixelFormat);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, wrapper.RendererInfo.ActiveBackend);
        Assert.False(wrapper.RendererInfo.WgpuInitialized);

        Assert.Equal(RaviaStatus.Ok, wrapper.Resize(160, 120));
        Assert.Equal(160u, wrapper.PhysicalWidth);
        Assert.Equal(120u, wrapper.PhysicalHeight);
        wrapper.SetTheme(in dark);
        Assert.Equal(RaviaStatus.Ok, wrapper.RenderFrame(context, arena, out _));
        Assert.Equal(RaviaStatus.Ok, wrapper.RenderFrame(context, arena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, wrapper.AcquireFrameLease(out RaviaCpuPixelLease liveLease));
        Assert.True(liveLease.IsValid);
        Assert.True(liveLease.View.IsValid);
        Assert.Equal(160u, liveLease.View.Width);
        Assert.Equal(120u, liveLease.View.Height);
        liveLease.Dispose();

        wrapper.ReleaseFrameLease(0);
        wrapper.ReleaseFrameLease(42);

        Span<byte> rgba = new byte[160 * 120 * 4];
        Assert.Equal(RaviaStatus.Ok, wrapper.CopyRgba8Straight(rgba, out uint copiedWidth, out uint copiedHeight));
        Assert.Equal(160u, copiedWidth);
        Assert.Equal(120u, copiedHeight);
        Assert.Equal(RaviaStatus.Ok, wrapper.CopyRgba8Straight(Span<byte>.Empty, out uint queriedWidth, out uint queriedHeight));
        Assert.Equal(160u, queriedWidth);
        Assert.Equal(120u, queriedHeight);
        Span<byte> tooSmall = stackalloc byte[4];
        Assert.Equal(RaviaStatus.OutOfMemory, wrapper.CopyRgba8Straight(tooSmall, out _, out _));
        Assert.Equal(RaviaStatus.Ok, wrapper.SetImageCacheBudget(32UL * 1024 * 1024));
        wrapper.TrimImageCache(context, aggressive: false);
        wrapper.TrimImageCache(context, aggressive: true);
        Assert.True(wrapper.TryGetImageCacheStats(out _));

        ((IRaviaContextDetachTarget)wrapper).DetachContextByHandle(0);
        ((IRaviaContextDetachTarget)wrapper).DetachContextByHandle(context.Handle);

        wrapper.Dispose();
        wrapper.Dispose(); // idempotent

        // Post-dispose guards must return InvalidHandle / false / no-op without throwing.
        Assert.Equal(RaviaStatus.InvalidHandle, wrapper.Resize(128, 128));
        wrapper.SetTheme(in dark);
        Assert.Equal(RaviaStatus.InvalidHandle, wrapper.RenderFrame(context, arena, out _));
        Assert.Equal(RaviaStatus.InvalidHandle, wrapper.AcquireFrameLease(out _));
        Assert.Equal(RaviaStatus.InvalidHandle, wrapper.CopyRgba8Straight(rgba, out _, out _));
        Assert.Equal(RaviaStatus.InvalidHandle, wrapper.SetImageCacheBudget(1024));
        wrapper.TrimImageCache(context, aggressive: false);
        Assert.False(wrapper.TryGetImageCacheStats(out _));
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
