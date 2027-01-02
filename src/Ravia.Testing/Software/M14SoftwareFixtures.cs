using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Result of capturing a single frame through an <see cref="ICpuCaptureHarness"/> (<c>M14</c>).
/// </summary>
/// <param name="Status">Structured status code of the capture operation.</param>
/// <param name="RendererInfo">Active renderer identity and capability metadata during capture.</param>
/// <param name="RenderStats">Layout/primitive telemetry returned by the CPU renderer.</param>
/// <param name="Image">Captured straight sRGB <c>RGBA8</c> image on success, or <c>null</c> on failure.</param>
/// <param name="RenderDurationMs">Measured wall-clock render duration in milliseconds.</param>
public readonly record struct CpuCaptureResult(
    RaviaStatus Status,
    RaviaRendererInfo RendererInfo,
    RaviaRenderStats RenderStats,
    RgbaImage? Image,
    double RenderDurationMs);

/// <summary>
/// Lane E headless CPU capture harness seam (<c>M14</c> <c>E7a</c>/<c>E7b</c>).
/// </summary>
public interface ICpuCaptureHarness : IDisposable
{
    /// <summary>Active renderer identity and capability snapshot.</summary>
    RaviaRendererInfo RendererInfo { get; }

    /// <summary>Renders and captures <paramref name="arena"/> at the requested physical dimensions.</summary>
    CpuCaptureResult CaptureFrame(FrameArena arena, in ThemePalette palette, uint physicalWidth, uint physicalHeight);
}

/// <summary>
/// Deterministic, zero-steady-state-GC <see cref="ICpuPixelProducer"/> test double backed by reusable
/// unmanaged <see cref="NativeMemory"/> for <c>M14</c> Wave 7A/7B testing before and alongside native
/// <c>tiny-skia</c> integration.
/// </summary>
public sealed unsafe class SyntheticCpuPixelProducer : ICpuPixelProducer
{
    private readonly Lock _lock = new();
    private byte* _buffer;
    private nuint _bufferCapacity;
    private uint _physicalWidth;
    private uint _physicalHeight;
    private uint _strideBytes;
    private uint _generation;
    private ulong _activeLeaseToken;
    private ulong _nextLeaseToken = 1;
    private bool _disposePending;
    private bool _disposed;
    private ThemePalette _palette = ThemePalettes.Dark;
    private int _trimCount;

    /// <summary>Creates a synthetic CPU pixel producer at <paramref name="physicalWidth"/> × <paramref name="physicalHeight"/>.</summary>
    public SyntheticCpuPixelProducer(
        uint physicalWidth,
        uint physicalHeight,
        RaviaCpuPixelFormat nativePixelFormat = RaviaCpuPixelFormat.Rgba8Premul,
        bool softwareCompiled = true)
    {
        if (!CpuPixelBufferBounds.TryComputeBufferLength(
                physicalWidth,
                physicalHeight,
                out uint strideBytes,
                out ulong byteLen,
                out bool exceedsBudget))
        {
            throw new RaviaNativeException(
                "SyntheticCpuPixelProducer",
                exceedsBudget ? RaviaStatus.BudgetExceeded : RaviaStatus.InvalidArgument);
        }

        _physicalWidth = physicalWidth;
        _physicalHeight = physicalHeight;
        _strideBytes = strideBytes;
        NativePixelFormat = nativePixelFormat;
        RendererInfo = new RaviaRendererInfo(
            RequestedMode: RaviaRendererMode.SoftwareOnly,
            ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
            ActiveCapabilities: RenderCapabilities.None,
            SoftwareCompiled: softwareCompiled,
            WgpuInitialized: false);
        EnsureBuffer((nuint)byteLen);
    }

    /// <summary>Optional injected status returned by <see cref="RenderFrame(RaviaGpuContext, FrameArena, out RaviaRenderStats)"/>.</summary>
    public RaviaStatus InjectedRenderStatus { get; set; } = RaviaStatus.Ok;

    /// <summary>Number of frames successfully rendered by this producer.</summary>
    public int RenderCount { get; private set; }

    /// <summary>Number of leases successfully acquired and released.</summary>
    public int CompletedLeaseCount { get; private set; }

    /// <summary>True while an unreleased <see cref="RaviaCpuPixelLease"/> is active.</summary>
    public bool IsLeased
    {
        get
        {
            lock (_lock)
            {
                return _activeLeaseToken != 0;
            }
        }
    }

    /// <summary>True once native backing memory has actually been freed (after release if deferred).</summary>
    public bool IsBackingMemoryFreed
    {
        get
        {
            lock (_lock)
            {
                return _buffer == null;
            }
        }
    }

    /// <summary>Cumulative number of <see cref="TrimImageCache"/> calls observed.</summary>
    public int TrimCount => Volatile.Read(ref _trimCount);

    /// <inheritdoc />
    public uint PhysicalWidth => _physicalWidth;

    /// <inheritdoc />
    public uint PhysicalHeight => _physicalHeight;

    /// <inheritdoc />
    public RaviaCpuPixelFormat NativePixelFormat { get; }

    /// <inheritdoc />
    public RaviaRendererInfo RendererInfo { get; }

    /// <inheritdoc />
    public RaviaStatus Resize(uint physicalWidth, uint physicalHeight)
    {
        lock (_lock)
        {
            if (_disposed || _disposePending)
            {
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                return RaviaStatus.RenderFailed;
            }

            if (!CpuPixelBufferBounds.TryComputeBufferLength(
                    physicalWidth,
                    physicalHeight,
                    out uint strideBytes,
                    out ulong byteLen,
                    out bool exceedsBudget))
            {
                return exceedsBudget ? RaviaStatus.BudgetExceeded : RaviaStatus.InvalidArgument;
            }

            EnsureBuffer((nuint)byteLen);
            _physicalWidth = physicalWidth;
            _physicalHeight = physicalHeight;
            _strideBytes = strideBytes;
            _generation = 0;
            return RaviaStatus.Ok;
        }
    }

    /// <inheritdoc />
    public void SetTheme(in ThemePalette palette)
    {
        lock (_lock)
        {
            _palette = palette;
        }
    }

    /// <inheritdoc />
    public RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, out RaviaRenderStats stats)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        ThemePalette unused = default;
        return RenderFrameCore(context, arena, applyTheme: false, in unused, out stats);
    }

    /// <inheritdoc />
    public RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, in ThemePalette palette, out RaviaRenderStats stats)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        return RenderFrameCore(context, arena, applyTheme: true, in palette, out stats);
    }

    private RaviaStatus RenderFrameCore(
        RaviaGpuContext context,
        FrameArena arena,
        bool applyTheme,
        in ThemePalette palette,
        out RaviaRenderStats stats)
    {
        lock (_lock)
        {
            if (_disposed || _disposePending || _buffer == null)
            {
                stats = default;
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                stats = default;
                return RaviaStatus.RenderFailed;
            }

            if (InjectedRenderStatus != RaviaStatus.Ok)
            {
                stats = default;
                return InjectedRenderStatus;
            }

            if (applyTheme)
            {
                _palette = palette;
            }

            context.ComputeLayout(arena);
            FillDeterministicPattern(in _palette, arena.NodeCount);
            _generation++;
            RenderCount++;
            stats = new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
            return RaviaStatus.Ok;
        }
    }

    /// <inheritdoc />
    public RaviaStatus AcquireFrameLease(out RaviaCpuPixelLease lease)
    {
        lock (_lock)
        {
            if (_disposed || _disposePending || _buffer == null)
            {
                lease = default;
                return RaviaStatus.InvalidHandle;
            }

            if (_activeLeaseToken != 0)
            {
                lease = default;
                return RaviaStatus.RenderFailed;
            }

            if (_generation == 0)
            {
                lease = default;
                return RaviaStatus.CacheInvalidated;
            }

            ulong token = _nextLeaseToken++;
            if (token == 0)
            {
                token = _nextLeaseToken++;
            }

            _activeLeaseToken = token;
            var view = new RaviaCpuPixelBufferView(
                dataPtr: (nint)_buffer,
                byteLength: (nuint)((ulong)_physicalHeight * _strideBytes),
                width: _physicalWidth,
                height: _physicalHeight,
                strideBytes: _strideBytes,
                pixelFormat: NativePixelFormat,
                colorSpace: RaviaCpuColorSpace.Srgb,
                generation: _generation);
            lease = new RaviaCpuPixelLease(this, token, in view);
            return RaviaStatus.Ok;
        }
    }

    /// <inheritdoc />
    public void ReleaseFrameLease(ulong leaseToken)
    {
        if (leaseToken == 0)
        {
            return;
        }

        lock (_lock)
        {
            if (_activeLeaseToken != leaseToken)
            {
                return;
            }

            _activeLeaseToken = 0;
            CompletedLeaseCount++;
            if (_disposePending)
            {
                _disposePending = false;
                FreeBufferLocked();
            }
        }
    }

    /// <inheritdoc />
    public RaviaStatus CopyRgba8Straight(Span<byte> rgbaOutput, out uint physicalWidth, out uint physicalHeight)
    {
        lock (_lock)
        {
            if (_disposed || _disposePending || _buffer == null)
            {
                physicalWidth = 0;
                physicalHeight = 0;
                return RaviaStatus.InvalidHandle;
            }

            if (_generation == 0)
            {
                physicalWidth = _physicalWidth;
                physicalHeight = _physicalHeight;
                return RaviaStatus.CacheInvalidated;
            }

            physicalWidth = _physicalWidth;
            physicalHeight = _physicalHeight;

            if (rgbaOutput.IsEmpty)
            {
                return RaviaStatus.Ok;
            }

            int required = checked((int)((ulong)_physicalWidth * _physicalHeight * 4UL));
            if (rgbaOutput.Length < required)
            {
                return RaviaStatus.OutOfMemory;
            }

            CopyPixelsToStraightRgba8(rgbaOutput);
            return RaviaStatus.Ok;
        }
    }

    /// <inheritdoc />
    public void TrimImageCache(RaviaGpuContext context, bool aggressive)
    {
        _ = context;
        _ = aggressive;
        Interlocked.Increment(ref _trimCount);
    }

    /// <inheritdoc />
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        lock (_lock)
        {
            stats = new RaviaImageCacheStats();
            return !_disposed;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_activeLeaseToken != 0)
            {
                _disposePending = true;
                return;
            }

            FreeBufferLocked();
        }
    }

    private void EnsureBuffer(nuint requiredBytes)
    {
        if (_buffer != null && _bufferCapacity >= requiredBytes)
        {
            return;
        }

        byte* next = (byte*)NativeMemory.AllocZeroed(requiredBytes);
        if (_buffer != null)
        {
            NativeMemory.Free(_buffer);
        }

        _buffer = next;
        _bufferCapacity = requiredBytes;
    }

    private void FreeBufferLocked()
    {
        if (_buffer != null)
        {
            NativeMemory.Free(_buffer);
            _buffer = null;
            _bufferCapacity = 0;
        }
    }

    private void FillDeterministicPattern(in ThemePalette palette, uint nodeCount)
    {
        ThemeColorRgba bg = palette.Resolve(ColorToken.FromTheme(ThemeColorId.AppBackground));
        ThemeColorRgba accent = palette.Resolve(ColorToken.FromTheme(ThemeColorId.Accent));
        byte bgR = FloatToByte(bg.R);
        byte bgG = FloatToByte(bg.G);
        byte bgB = FloatToByte(bg.B);
        byte acR = FloatToByte(accent.R);
        byte acG = FloatToByte(accent.G);
        byte acB = FloatToByte(accent.B);
        uint bandHeight = Math.Max(4u, Math.Min(_physicalHeight / 4u, 32u + (nodeCount & 0x1Fu)));

        Span<byte> pxBytes = stackalloc byte[4];
        uint acPacked = PackPixel(pxBytes, acR, acG, acB, NativePixelFormat);
        uint bgPacked = PackPixel(pxBytes, bgR, bgG, bgB, NativePixelFormat);
        int width = checked((int)_physicalWidth);

        for (uint y = 0; y < _physicalHeight; y++)
        {
            byte* row = _buffer + ((nuint)y * _strideBytes);
            new Span<uint>(row, width).Fill(y < bandHeight ? acPacked : bgPacked);
        }
    }

    private static uint PackPixel(Span<byte> tmp, byte r, byte g, byte b, RaviaCpuPixelFormat fmt)
    {
        if (fmt == RaviaCpuPixelFormat.Bgra8Premul)
        {
            tmp[0] = b;
            tmp[1] = g;
            tmp[2] = r;
        }
        else
        {
            tmp[0] = r;
            tmp[1] = g;
            tmp[2] = b;
        }

        tmp[3] = 255;
        return System.Runtime.InteropServices.MemoryMarshal.Read<uint>(tmp);
    }

    private void CopyPixelsToStraightRgba8(Span<byte> dst)
    {
        int dstRowStride = checked((int)(_physicalWidth * 4u));
        if (NativePixelFormat != RaviaCpuPixelFormat.Bgra8Premul)
        {
            // FillDeterministicPattern writes opaque (a == 255) pixels in RGBA byte order, so row copy is bit-exact.
            for (uint y = 0; y < _physicalHeight; y++)
            {
                byte* srcRow = _buffer + ((nuint)y * _strideBytes);
                new ReadOnlySpan<byte>(srcRow, dstRowStride).CopyTo(dst.Slice(checked((int)y * dstRowStride), dstRowStride));
            }

            return;
        }

        for (uint y = 0; y < _physicalHeight; y++)
        {
            byte* srcRow = _buffer + ((nuint)y * _strideBytes);
            int dstRowOffset = checked((int)y * dstRowStride);
            for (uint x = 0; x < _physicalWidth; x++)
            {
                byte* sp = srcRow + (x * 4u);
                int di = dstRowOffset + (int)(x * 4u);
                dst[di] = sp[2];
                dst[di + 1] = sp[1];
                dst[di + 2] = sp[0];
                dst[di + 3] = sp[3];
            }
        }
    }

    private static byte FloatToByte(float value) =>
        (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
}

/// <summary>
/// Deterministic, zero-steady-state-GC <see cref="ICpuBitmapPresenter"/> test double recording presented
/// frames, stride/bounds validation, DPI scale, resizes, invalidations, clears, and teardown.
/// </summary>
public sealed unsafe class RecordingCpuBitmapPresenter : ICpuBitmapPresenter
{
    private bool _disposed;

    /// <summary>Creates a recording presenter advertising <paramref name="preferredPixelFormat"/>.</summary>
    public RecordingCpuBitmapPresenter(RaviaCpuPixelFormat preferredPixelFormat = RaviaCpuPixelFormat.Bgra8Premul)
    {
        PreferredPixelFormat = preferredPixelFormat;
    }

    /// <summary>Optional injected failure status returned by <see cref="Present"/>.</summary>
    public RaviaStatus InjectedPresentStatus { get; set; } = RaviaStatus.Ok;

    /// <summary>Number of successful <see cref="Present"/> calls.</summary>
    public int PresentCount { get; private set; }

    /// <summary>Number of <see cref="Resize"/> calls.</summary>
    public int ResizeCount { get; private set; }

    /// <summary>Number of <see cref="Invalidate"/> calls.</summary>
    public int InvalidateCount { get; private set; }

    /// <summary>Number of <see cref="Clear"/> calls.</summary>
    public int ClearCount { get; private set; }

    /// <summary>Last observed frame generation from <see cref="Present"/>.</summary>
    public uint LastGeneration { get; private set; }

    /// <summary>Last observed pixel format from <see cref="Present"/>.</summary>
    public RaviaCpuPixelFormat LastPixelFormat { get; private set; }

    /// <summary>Packed first pixel (<c>0xB0_B1_B2_B3</c>) sampled synchronously during the latest <see cref="Present"/>.</summary>
    public uint LastFirstPixelRaw { get; private set; }

    /// <summary>True once <see cref="Dispose"/> has run.</summary>
    public bool IsDisposed => _disposed;

    /// <inheritdoc />
    public uint PresentedWidth { get; private set; }

    /// <inheritdoc />
    public uint PresentedHeight { get; private set; }

    /// <inheritdoc />
    public float DpiScale { get; private set; } = 1f;

    /// <inheritdoc />
    public RaviaCpuPixelFormat PreferredPixelFormat { get; }

    /// <inheritdoc />
    public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
    {
        if (_disposed)
        {
            return RaviaStatus.InvalidHandle;
        }

        if (!float.IsFinite(dpiScale) || dpiScale <= 0f || !pixels.IsValid)
        {
            return RaviaStatus.InvalidArgument;
        }

        if (InjectedPresentStatus != RaviaStatus.Ok)
        {
            return InjectedPresentStatus;
        }

        byte* ptr = (byte*)pixels.DataPtr;
        LastFirstPixelRaw = ((uint)ptr[0] << 24) | ((uint)ptr[1] << 16) | ((uint)ptr[2] << 8) | ptr[3];
        PresentedWidth = pixels.Width;
        PresentedHeight = pixels.Height;
        DpiScale = dpiScale;
        LastGeneration = pixels.Generation;
        LastPixelFormat = pixels.PixelFormat;
        PresentCount++;
        return RaviaStatus.Ok;
    }

    /// <inheritdoc />
    public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        PresentedWidth = physicalWidth;
        PresentedHeight = physicalHeight;
        if (float.IsFinite(dpiScale) && dpiScale > 0f)
        {
            DpiScale = dpiScale;
        }

        ResizeCount++;
    }

    /// <inheritdoc />
    public void Invalidate() => InvalidateCount++;

    /// <inheritdoc />
    public void Clear()
    {
        LastFirstPixelRaw = 0;
        LastGeneration = 0;
        ClearCount++;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
    }
}

/// <summary>
/// Scriptable <see cref="IRendererStartupProbe"/> fixture deterministically reproducing all 7
/// <c>m14.md</c> §6 startup-selection scenarios without touching real OS GPU drivers.
/// </summary>
public sealed class DeterministicRendererProbe : IRendererStartupProbe, ISoftwareRendererPolicySource
{
    private readonly RaviaStartupProbeOutcome[] _hardwareOutcomes;
    private readonly RaviaStartupProbeOutcome _systemSoftwareOutcome;
    private readonly RaviaStartupProbeOutcome _builtInCpuOutcome;
    private readonly RaviaStartupProbeOutcome _presenterOutcome;
    private readonly RaviaSoftwareRendererPolicyState? _softwarePolicyOverride;

    /// <summary>Creates a deterministic probe with explicit outcomes per stage.</summary>
    public DeterministicRendererProbe(
        RaviaStartupProbeOutcome[] hardwareOutcomes,
        RaviaStartupProbeOutcome systemSoftwareOutcome,
        RaviaStartupProbeOutcome builtInCpuOutcome,
        RaviaStartupProbeOutcome presenterOutcome,
        bool isSoftwareCompiled = true)
        : this(
            hardwareOutcomes,
            systemSoftwareOutcome,
            builtInCpuOutcome,
            presenterOutcome,
            isSoftwareCompiled,
            softwarePolicyOverride: null)
    {
    }

    internal DeterministicRendererProbe(
        RaviaStartupProbeOutcome[] hardwareOutcomes,
        RaviaStartupProbeOutcome systemSoftwareOutcome,
        RaviaStartupProbeOutcome builtInCpuOutcome,
        RaviaStartupProbeOutcome presenterOutcome,
        bool isSoftwareCompiled,
        RaviaSoftwareRendererPolicyState? softwarePolicyOverride)
    {
        ArgumentNullException.ThrowIfNull(hardwareOutcomes);
        _hardwareOutcomes = hardwareOutcomes;
        _systemSoftwareOutcome = systemSoftwareOutcome;
        _builtInCpuOutcome = builtInCpuOutcome;
        _presenterOutcome = presenterOutcome;
        IsSoftwareCompiled = isSoftwareCompiled;
        _softwarePolicyOverride = softwarePolicyOverride;
    }

    /// <summary>Number of hardware probe calls observed.</summary>
    public int HardwareAttemptCount { get; private set; }

    /// <summary>Number of system-software probe calls observed.</summary>
    public int SystemSoftwareAttemptCount { get; private set; }

    /// <summary>Number of built-in CPU probe calls observed.</summary>
    public int BuiltInCpuAttemptCount { get; private set; }

    /// <summary>Number of presenter probe calls observed.</summary>
    public int PresenterAttemptCount { get; private set; }

    /// <summary>True when any <c>wgpu</c> hardware or system-software probe was invoked.</summary>
    public bool WgpuProbeInvoked => HardwareAttemptCount > 0 || SystemSoftwareAttemptCount > 0;

    /// <inheritdoc />
    public bool IsSoftwareCompiled { get; }

    RaviaSoftwareRendererPolicyState ISoftwareRendererPolicySource.SoftwarePolicy =>
        _softwarePolicyOverride ?? RaviaSoftwareRendererPolicy.Current;

    /// <inheritdoc />
    public int MaxHardwareAttempts => Math.Max(1, _hardwareOutcomes.Length);

    /// <inheritdoc />
    public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter)
    {
        _ = disallowSystemSoftwareAdapter;
        HardwareAttemptCount++;
        if (_hardwareOutcomes.Length == 0)
        {
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.HardwareGpu,
                RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.GpuInitFailed,
                "No hardware adapters available.");
        }

        int clamped = Math.Clamp(attemptIndex, 0, _hardwareOutcomes.Length - 1);
        return _hardwareOutcomes[clamped];
    }

    /// <inheritdoc />
    public RaviaStartupProbeOutcome TryCreateSystemSoftware()
    {
        SystemSoftwareAttemptCount++;
        return _systemSoftwareOutcome;
    }

    /// <inheritdoc />
    public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes)
    {
        _ = physicalWidth;
        _ = physicalHeight;
        _ = maxImageCacheBytes;
        BuiltInCpuAttemptCount++;
        return _builtInCpuOutcome;
    }

    /// <inheritdoc />
    public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        _ = physicalWidth;
        _ = physicalHeight;
        _ = dpiScale;
        PresenterAttemptCount++;
        return _presenterOutcome;
    }

    /// <summary>Scenario 1: Primary hardware GPU succeeds on attempt 0.</summary>
    public static DeterministicRendererProbe HardwareSuccess(string adapterName = "Apple M-Series GPU") =>
        new(
            hardwareOutcomes: [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, adapterName)],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.Unsupported),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

    /// <summary>Scenario 2: First hardware device fails creation; second hardware adapter succeeds.</summary>
    public static DeterministicRendererProbe FailedFirstDeviceThenHardwareSuccess(string fallbackAdapterName = "Integrated GPU") =>
        new(
            hardwareOutcomes:
            [
                RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.DeviceCreation,
                    RaviaStatus.GpuInitFailed,
                    "Discrete GPU device creation failed."),
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, fallbackAdapterName),
            ],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.Unsupported),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

    /// <summary>Scenario 3: Hardware unavailable; system software GPU adapter (WARP/Lavapipe) succeeds.</summary>
    public static DeterministicRendererProbe SystemSoftwareAdapterSuccess(string adapterName = "System Software Adapter (WARP/Lavapipe)") =>
        new(
            hardwareOutcomes:
            [
                RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.AdapterEnumeration,
                    RaviaStatus.GpuInitFailed,
                    "No compatible hardware adapter."),
            ],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Ok(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                adapterName,
                isFallbackAdapter: true),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

    /// <summary>Scenario 4: No hardware or system software adapter/API available; built-in CPU + presenter succeed.</summary>
    public static DeterministicRendererProbe MissingAdapterAndApiFallbackToCpu() =>
        new(
            hardwareOutcomes:
            [
                RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.AdapterEnumeration,
                    RaviaStatus.GpuInitFailed,
                    "Graphics driver unavailable."),
            ],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.GpuInitFailed,
                "No system software GPU adapter."),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

    /// <summary>Scenario 5: Hardware GPU surface creation fails; built-in CPU + native bitmap presenter succeed.</summary>
    public static DeterministicRendererProbe FailedSurfaceFallbackToCpu() =>
        new(
            hardwareOutcomes:
            [
                RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.SurfaceCreation,
                    RaviaStatus.GpuInitFailed,
                    "OS graphics surface initialization failed."),
            ],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.SurfaceCreation,
                RaviaStatus.GpuInitFailed,
                "System adapter surface failed."),
            builtInCpuOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

    /// <summary>Scenario 6: Forced mode fixture (configurable whether built-in software is compiled).</summary>
    public static DeterministicRendererProbe ForcedModeFixture(bool isSoftwareCompiled = true) =>
        new(
            hardwareOutcomes: [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Mock Hardware GPU")],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Ok(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                "Mock System Software Adapter",
                isFallbackAdapter: true),
            builtInCpuOutcome: isSoftwareCompiled
                ? RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu)
                : RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    RaviaRendererFailureStage.UnsupportedMode,
                    RaviaStatus.Unsupported,
                    "Built-in CPU renderer is not compiled into this binary."),
            presenterOutcome: RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            isSoftwareCompiled: isSoftwareCompiled);

    /// <summary>Scenario 7: Terminal failure where hardware, system software, and built-in CPU/presenter all fail.</summary>
    public static DeterministicRendererProbe TerminalAllBackendsFailed(bool failAtPresenter = false) =>
        new(
            hardwareOutcomes:
            [
                RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.AdapterEnumeration,
                    RaviaStatus.GpuInitFailed,
                    "No hardware adapter."),
            ],
            systemSoftwareOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.GpuInitFailed,
                "No system software adapter."),
            builtInCpuOutcome: failAtPresenter
                ? RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu)
                : RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    RaviaRendererFailureStage.SoftwareInit,
                    RaviaStatus.OutOfMemory,
                    "CPU backing buffer allocation failed."),
            presenterOutcome: RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.PresenterInit,
                RaviaStatus.RenderFailed,
                "Native bitmap presenter initialization failed."));
}
