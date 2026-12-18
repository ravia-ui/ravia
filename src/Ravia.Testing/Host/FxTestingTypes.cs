namespace Ravia.Testing;

/// <summary>
/// Controls how <see cref="RaviaTestHost.CaptureFrameStripAsync"/> advances time across captured tiles.
/// </summary>
public enum FxClockMode
{
    /// <summary>
    /// Pins deterministic <c>(TimeSeconds, Seed)</c> directly on submitted <see cref="GpuFxDescriptor"/> entries
    /// per tile without mutating the host's virtual animation clock (supports arbitrary sample order).
    /// </summary>
    DescriptorOverride = 0,

    /// <summary>
    /// Validates monotonically non-decreasing <c>frameTimesSeconds</c>, steps <see cref="RaviaTestHost.AdvanceTime"/>
    /// between tiles so component springs/cooling curves progress in lockstep, and pins deterministic
    /// <c>(TimeSeconds, Seed)</c> on submitted <see cref="GpuFxDescriptor"/> entries.
    /// </summary>
    VirtualClock = 1,
}

/// <summary>
/// Configuration for <see cref="RaviaTestHost.CaptureFrameStripAsync"/> and
/// <see cref="RaviaTestHost.AssertMatchesGoldenFrameStripAsync"/>.
/// </summary>
public sealed class FxFrameStripOptions
{
    /// <summary>Default strip options (<see cref="FxClockMode.DescriptorOverride"/>, 2 px slate divider, time &amp; seed pinned).</summary>
    public static FxFrameStripOptions Default { get; } = new();

    /// <summary>Time stepping mode across strip tiles (default <see cref="FxClockMode.DescriptorOverride"/>).</summary>
    public FxClockMode ClockMode { get; init; } = FxClockMode.DescriptorOverride;

    /// <summary>Width in physical pixels of the vertical separator bar between tiles (default <c>2</c>).</summary>
    public int TileGapPx { get; init; } = 2;

    /// <summary>Packed <c>0xRRGGBBAA</c> separator fill color (default <see cref="FrameStripComposer.DefaultGapRgba8"/>).</summary>
    public uint GapRgba8 { get; init; } = FrameStripComposer.DefaultGapRgba8;

    /// <summary>When <c>true</c> (default), pins <see cref="GpuFxDescriptor.TimeSeconds"/> on time-varying descriptors.</summary>
    public bool OverrideDescriptorTime { get; init; } = true;

    /// <summary>
    /// When <c>true</c> (default), pins <see cref="GpuFxDescriptor.Seed"/> on PRNG-seeded FX descriptors
    /// (always preserving <see cref="GpuFxKind.LiquidGlass"/> and <see cref="GpuFxKind.FlutedGlass"/> grain intensity).
    /// </summary>
    public bool OverrideDescriptorSeed { get; init; } = true;

    /// <summary>Optional fixed virtual step size in seconds used under <see cref="FxClockMode.VirtualClock"/>.</summary>
    public float? VirtualStepSeconds { get; init; }
}

/// <summary>
/// Deterministic multi-frame visual-FX capture result containing the stitched horizontal strip image,
/// individual tile frames, sample timestamps, and deterministic seed.
/// </summary>
public sealed class FxFrameStrip
{
    /// <summary>Creates an <see cref="FxFrameStrip"/>.</summary>
    public FxFrameStrip(
        RgbaImage stripImage,
        IReadOnlyList<RgbaImage> frames,
        float[] frameTimesSeconds,
        float seed,
        FxClockMode clockMode)
    {
        ArgumentNullException.ThrowIfNull(stripImage);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(frameTimesSeconds);
        StripImage = stripImage;
        Frames = frames;
        FrameTimesSeconds = frameTimesSeconds;
        Seed = seed;
        ClockMode = clockMode;
    }

    /// <summary>Stitched horizontal strip <see cref="RgbaImage"/>.</summary>
    public RgbaImage StripImage { get; }

    /// <summary>Ordered per-sample captured <see cref="RgbaImage"/> tiles.</summary>
    public IReadOnlyList<RgbaImage> Frames { get; }

    /// <summary>Ordered frame timestamps in seconds used to capture each tile.</summary>
    public float[] FrameTimesSeconds { get; }

    /// <summary>Deterministic PRNG seed used across all tiles.</summary>
    public float Seed { get; }

    /// <summary>Clock stepping mode used to capture this strip.</summary>
    public FxClockMode ClockMode { get; }

    /// <summary>Encodes <see cref="StripImage"/> to PNG bytes via pure-C# <see cref="PngCodec"/>.</summary>
    public byte[] ToPngBytes() => StripImage.ToPngBytes();

    /// <summary>Encodes and writes <see cref="StripImage"/> to <paramref name="path"/>.</summary>
    public void SavePng(string path) => StripImage.SavePng(path);
}

/// <summary>
/// Result returned by <see cref="RaviaTestHost.AssertZeroIdleTicksAfterDecayAsync"/> verifying that
/// decaying or cooling visual FX settle cleanly and release animation leases (<c>0.0%</c> idle CPU).
/// </summary>
public sealed record FxDecayReport(
    bool WasInitiallyActive,
    int StepsToSettle,
    float ElapsedSeconds,
    int IdleFramesSubmitted);

/// <summary>
/// Result returned by <see cref="RaviaTestHost.AssertReducedTransparencyFallbackAsync"/> capturing
/// before/after underlay counts, fallback pixel integrity, visual lint results, and idle frame discipline.
/// </summary>
public sealed record ReducedTransparencyReport(
    int InitialNativeHostUnderlayCount,
    int FallbackNativeHostUnderlayCount,
    int DegradedSurfaceNodeCount,
    bool HasOpaqueFallbackPixels,
    int VisualLintViolations,
    int IdleFramesSubmitted,
    RgbaImage LiveScreenshot,
    RgbaImage FallbackScreenshot);

/// <summary>
/// Result returned by <see cref="RaviaTestHost.AssertCapabilityDisabledFallbackAsync"/> documenting
/// <c>M14</c> compatibility evidence when GPU visual-FX and/or <c>&lt;SystemMaterial&gt;</c> capabilities are disabled.
/// </summary>
public sealed record CapabilityFallbackReport(
    RenderCapabilities DisabledCapabilities,
    RenderCapabilities RemainingCapabilities,
    int InitialNativeHostUnderlayCount,
    int FallbackNativeHostUnderlayCount,
    int DegradedSurfaceNodeCount,
    bool HasOpaqueFallbackPixels,
    bool InteractiveControlHitTestable,
    int VisualLintViolations,
    int IdleFramesSubmitted,
    RgbaImage FallbackScreenshot);

/// <summary>
/// Zero-GC internal state configuring deterministic <c>(TimeSeconds, Seed)</c> overrides on
/// <see cref="TestFrameRenderer"/> during <see cref="RaviaTestHost.CaptureFrameStripAsync"/>.
/// </summary>
internal readonly struct TestFxOverrideState
{
    public readonly bool Active;
    public readonly float TimeSeconds;
    public readonly float Seed;
    public readonly bool OverrideTime;
    public readonly bool OverrideSeed;

    public TestFxOverrideState(float timeSeconds, float seed, bool overrideTime, bool overrideSeed)
    {
        Active = overrideTime || overrideSeed;
        TimeSeconds = timeSeconds;
        Seed = seed;
        OverrideTime = overrideTime;
        OverrideSeed = overrideSeed;
    }
}
