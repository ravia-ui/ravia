using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ravia.Testing;

/// <summary>
/// Documented region excluded from CPU-vs-GPU pixel parity scoring (for example GPU-only <c>LiquidGlass</c>,
/// <c>BackdropBlur</c>, <c>&lt;GpuViewport&gt;</c>, <c>&lt;Video&gt;</c>, or <c>LightScene</c> substitutes).
/// </summary>
/// <param name="Label">Human-readable label identifying the excluded node or surface.</param>
/// <param name="Bounds">Exclusion rectangle in physical pixels when <paramref name="IsPhysicalPixels"/> is <c>true</c>, or logical points when <c>false</c>.</param>
/// <param name="Reason">Documented reason why this region is excluded under the <c>M14</c> compatibility contract.</param>
/// <param name="IsPhysicalPixels">True when <paramref name="Bounds"/> are already in physical pixels; false when logical points scaled by <c>dpiScale</c>.</param>
public sealed record ParityExclusionRegion(
    string Label,
    UiRect Bounds,
    string Reason,
    bool IsPhysicalPixels = true);

/// <summary>
/// Interior flat-fill verification mask evaluated against a stricter per-channel delta tolerance
/// (<c>&lt;= 2/255</c> by default under <c>M14</c> <c>SW3</c>).
/// </summary>
/// <param name="Label">Human-readable label identifying the flat-fill swatch or card interior.</param>
/// <param name="Bounds">Mask rectangle in physical pixels when <paramref name="IsPhysicalPixels"/> is <c>true</c>, or logical points when <c>false</c>.</param>
/// <param name="MaxChannelDeltaOverride">Optional per-region channel delta override; defaults to <see cref="PixelParityBudget.FlatFillMaxChannelDelta"/>.</param>
/// <param name="IsPhysicalPixels">True when <paramref name="Bounds"/> are already in physical pixels; false when logical points scaled by <c>dpiScale</c>.</param>
public sealed record ParityFlatFillRegion(
    string Label,
    UiRect Bounds,
    int? MaxChannelDeltaOverride = null,
    bool IsPhysicalPixels = true);

/// <summary>
/// Per-region evaluation outcome for a <see cref="ParityFlatFillRegion"/> mask.
/// </summary>
/// <param name="Label">Region label.</param>
/// <param name="PhysicalBounds">Resolved physical-pixel rectangle evaluated.</param>
/// <param name="EvaluatedPixelCount">Count of non-excluded pixels inside this region.</param>
/// <param name="DiffPixelCount">Count of pixels exceeding <paramref name="AllowedChannelDelta"/>.</param>
/// <param name="MaxObservedChannelDelta">Maximum single-channel absolute delta observed in this region (<c>0..255</c>).</param>
/// <param name="AllowedChannelDelta">Maximum allowed single-channel absolute delta for this region.</param>
/// <param name="Passed">True when <paramref name="EvaluatedPixelCount"/> is positive and diff ratio satisfied the flat-fill budget.</param>
/// <param name="FailureReason">Diagnostic failure message when <paramref name="Passed"/> is <c>false</c>, or <c>null</c> on pass.</param>
public sealed record FlatFillRegionResult(
    string Label,
    UiRect PhysicalBounds,
    int EvaluatedPixelCount,
    int DiffPixelCount,
    int MaxObservedChannelDelta,
    int AllowedChannelDelta,
    bool Passed,
    string? FailureReason = null);

/// <summary>
/// Configurable CPU-vs-GPU pixel parity budget enforcing <c>M14</c> <c>SW3</c> exact dimensions,
/// general AA/curve tolerance, interior flat-fill masks, and documented GPU-only FX exclusion regions.
/// </summary>
public sealed record PixelParityBudget
{
    /// <summary>
    /// Frozen <c>M14</c> <c>SW3</c> default budget: exact dimensions, <c>&lt;= 2.0%</c> evaluated pixels exceeding
    /// <c>4/255</c> per channel, and <c>0%</c> flat-fill interior pixels exceeding <c>2/255</c>.
    /// </summary>
    public static PixelParityBudget Sw3Default { get; } = new();

    /// <summary>Maximum allowed per-channel delta for general pixels including anti-aliased text/curves (default <c>4</c>).</summary>
    public int GeneralMaxChannelDelta { get; init; } = 4;

    /// <summary>Maximum allowed fraction of evaluated pixels exceeding <see cref="GeneralMaxChannelDelta"/> (default <c>0.02</c> = <c>2.0%</c>).</summary>
    public double GeneralMaxDiffPixelRatio { get; init; } = 0.02;

    /// <summary>Maximum allowed per-channel delta inside interior <see cref="FlatFillRegions"/> (default <c>2</c>).</summary>
    public int FlatFillMaxChannelDelta { get; init; } = 2;

    /// <summary>Maximum allowed fraction of mismatched pixels inside each flat-fill region (default <c>0.0</c>).</summary>
    public double FlatFillMaxDiffPixelRatio { get; init; }

    /// <summary>Optional documented exclusion regions skipped during parity scoring.</summary>
    public IReadOnlyList<ParityExclusionRegion>? ExclusionRegions { get; init; }

    /// <summary>Optional interior flat-fill regions evaluated against <see cref="FlatFillMaxChannelDelta"/>.</summary>
    public IReadOnlyList<ParityFlatFillRegion>? FlatFillRegions { get; init; }
}

/// <summary>
/// NativeAOT source-generated JSON summary written alongside visual diff PNGs by <see cref="PixelParityReport.SaveArtifacts"/>.
/// </summary>
/// <param name="Passed">True when dimensions, general budget, non-vacuous pixel count, and all flat-fill budgets passed.</param>
/// <param name="DimensionsMatch">True when GPU reference and CPU capture dimensions matched exactly.</param>
/// <param name="GeneralBudgetPassed">True when evaluated pixels &gt; 0 and general diff ratio satisfied the budget.</param>
/// <param name="FlatFillBudgetsPassed">True when all configured flat-fill masks passed.</param>
/// <param name="ExpectedWidth">Reference GPU image width in pixels.</param>
/// <param name="ExpectedHeight">Reference GPU image height in pixels.</param>
/// <param name="ActualWidth">Captured CPU image width in pixels.</param>
/// <param name="ActualHeight">Captured CPU image height in pixels.</param>
/// <param name="DiffPixelCount">Number of evaluated pixels exceeding the general channel delta.</param>
/// <param name="EvaluatedPixelCount">Total non-excluded pixels evaluated.</param>
/// <param name="DiffPixelRatio">Fraction of mismatched evaluated pixels (<c>[0, 1]</c>).</param>
/// <param name="MaxChannelDelta">Largest single-channel delta observed across general evaluated pixels.</param>
/// <param name="MeanAbsoluteError">Mean absolute per-channel error (<c>0..255</c>).</param>
/// <param name="Rmse">Root mean squared per-channel error.</param>
/// <param name="PsnrDb">Peak signal-to-noise ratio in dB, or <c>null</c> when images are identical (<c>+Infinity</c>).</param>
/// <param name="FlatFillResults">Per-region flat-fill evaluation results.</param>
/// <param name="AppliedExclusionRegions">Resolved physical exclusion regions skipped during scoring.</param>
/// <param name="FailureSummary">Human-readable failure diagnostics, or empty string on pass.</param>
public sealed record PixelParitySummaryJson(
    bool Passed,
    bool DimensionsMatch,
    bool GeneralBudgetPassed,
    bool FlatFillBudgetsPassed,
    int ExpectedWidth,
    int ExpectedHeight,
    int ActualWidth,
    int ActualHeight,
    int DiffPixelCount,
    int EvaluatedPixelCount,
    double DiffPixelRatio,
    int MaxChannelDelta,
    double MeanAbsoluteError,
    double Rmse,
    double? PsnrDb,
    IReadOnlyList<FlatFillRegionResult> FlatFillResults,
    IReadOnlyList<ParityExclusionRegion> AppliedExclusionRegions,
    string FailureSummary);

/// <summary>
/// Structured CPU-vs-GPU pixel parity evaluation report with visual triage images and artifact export.
/// </summary>
public sealed class PixelParityReport
{
    /// <summary>Creates a <see cref="PixelParityReport"/>.</summary>
    public PixelParityReport(
        bool passed,
        bool dimensionsMatch,
        bool generalBudgetPassed,
        bool flatFillBudgetsPassed,
        ImageDiffReport generalReport,
        IReadOnlyList<FlatFillRegionResult> flatFillResults,
        IReadOnlyList<ParityExclusionRegion> appliedExclusionRegions,
        RgbaImage expectedImage,
        RgbaImage actualImage,
        RgbaImage diffHeatmap,
        RgbaImage sideBySide,
        string failureSummary)
    {
        ArgumentNullException.ThrowIfNull(generalReport);
        ArgumentNullException.ThrowIfNull(flatFillResults);
        ArgumentNullException.ThrowIfNull(appliedExclusionRegions);
        ArgumentNullException.ThrowIfNull(expectedImage);
        ArgumentNullException.ThrowIfNull(actualImage);
        ArgumentNullException.ThrowIfNull(diffHeatmap);
        ArgumentNullException.ThrowIfNull(sideBySide);
        ArgumentNullException.ThrowIfNull(failureSummary);

        Passed = passed;
        DimensionsMatch = dimensionsMatch;
        GeneralBudgetPassed = generalBudgetPassed;
        FlatFillBudgetsPassed = flatFillBudgetsPassed;
        GeneralReport = generalReport;
        FlatFillResults = flatFillResults;
        AppliedExclusionRegions = appliedExclusionRegions;
        ExpectedImage = expectedImage;
        ActualImage = actualImage;
        DiffHeatmap = diffHeatmap;
        SideBySide = sideBySide;
        FailureSummary = failureSummary;
    }

    /// <summary>True when dimensions, non-vacuous general tolerance, and all flat-fill budgets passed.</summary>
    public bool Passed { get; }

    /// <summary>True when expected GPU and actual CPU images have identical physical dimensions.</summary>
    public bool DimensionsMatch { get; }

    /// <summary>True when general evaluated pixel count &gt; 0 and diff ratio satisfied <see cref="PixelParityBudget"/>.</summary>
    public bool GeneralBudgetPassed { get; }

    /// <summary>True when all configured flat-fill interior masks satisfied their tolerances.</summary>
    public bool FlatFillBudgetsPassed { get; }

    /// <summary>Underlying general <see cref="ImageDiffReport"/>.</summary>
    public ImageDiffReport GeneralReport { get; }

    /// <summary>Per-region flat-fill verification results.</summary>
    public IReadOnlyList<FlatFillRegionResult> FlatFillResults { get; }

    /// <summary>Resolved physical exclusion regions skipped during evaluation.</summary>
    public IReadOnlyList<ParityExclusionRegion> AppliedExclusionRegions { get; }

    /// <summary>Reference GPU straight-sRGB image.</summary>
    public RgbaImage ExpectedImage { get; }

    /// <summary>Captured CPU straight-sRGB image.</summary>
    public RgbaImage ActualImage { get; }

    /// <summary>Visual diff heatmap (with flat-fill violations tinted cyan).</summary>
    public RgbaImage DiffHeatmap { get; }

    /// <summary>Composite <c>[expected | actual | heatmap]</c> visual triage strip.</summary>
    public RgbaImage SideBySide { get; }

    /// <summary>Actionable summary of any parity failures, or empty string when <see cref="Passed"/> is <c>true</c>.</summary>
    public string FailureSummary { get; }

    /// <summary>
    /// Converts this report into a finite-sanitized, NativeAOT-serializable <see cref="PixelParitySummaryJson"/>.
    /// Non-finite <see cref="ImageDiffReport.Psnr"/> (such as <see cref="double.PositiveInfinity"/> on identical images)
    /// is normalized to <c>null</c> in <see cref="PixelParitySummaryJson.PsnrDb"/>.
    /// </summary>
    public PixelParitySummaryJson ToSummaryJson() => new(
        Passed: Passed,
        DimensionsMatch: DimensionsMatch,
        GeneralBudgetPassed: GeneralBudgetPassed,
        FlatFillBudgetsPassed: FlatFillBudgetsPassed,
        ExpectedWidth: GeneralReport.ExpectedWidth,
        ExpectedHeight: GeneralReport.ExpectedHeight,
        ActualWidth: GeneralReport.ActualWidth,
        ActualHeight: GeneralReport.ActualHeight,
        DiffPixelCount: GeneralReport.DiffPixelCount,
        EvaluatedPixelCount: GeneralReport.EvaluatedPixelCount,
        DiffPixelRatio: SanitizeFiniteDouble(GeneralReport.DiffPixelRatio),
        MaxChannelDelta: GeneralReport.MaxChannelDelta,
        MeanAbsoluteError: SanitizeFiniteDouble(GeneralReport.MeanAbsoluteError),
        Rmse: SanitizeFiniteDouble(GeneralReport.Rmse),
        PsnrDb: SanitizeNullableFiniteDouble(GeneralReport.Psnr),
        FlatFillResults: FlatFillResults,
        AppliedExclusionRegions: AppliedExclusionRegions,
        FailureSummary: FailureSummary);

    /// <summary>
    /// Writes <c>&lt;stem&gt;.expected.png</c>, <c>&lt;stem&gt;.actual.png</c>, <c>&lt;stem&gt;.diff.png</c>,
    /// <c>&lt;stem&gt;.side-by-side.png</c>, and NativeAOT source-generated <c>&lt;stem&gt;.parity.json</c>
    /// into <paramref name="directory"/>.
    /// </summary>
    public IReadOnlyList<string> SaveArtifacts(string directory, string stem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stem);

        Directory.CreateDirectory(directory);
        string expectedPath = Path.Combine(directory, stem + ".expected.png");
        string actualPath = Path.Combine(directory, stem + ".actual.png");
        string diffPath = Path.Combine(directory, stem + ".diff.png");
        string sideBySidePath = Path.Combine(directory, stem + ".side-by-side.png");
        string jsonPath = Path.Combine(directory, stem + ".parity.json");

        ExpectedImage.SavePng(expectedPath);
        ActualImage.SavePng(actualPath);
        DiffHeatmap.SavePng(diffPath);
        SideBySide.SavePng(sideBySidePath);
        string json = JsonSerializer.Serialize(ToSummaryJson(), RaviaTestingJsonContext.Default.PixelParitySummaryJson);
        File.WriteAllText(jsonPath, json);

        return [expectedPath, actualPath, diffPath, sideBySidePath, jsonPath];
    }

    /// <summary>
    /// Throws <see cref="RaviaAssertionException"/> when <see cref="Passed"/> is <c>false</c>, optionally saving
    /// triage artifacts into <paramref name="failureArtifactDirectory"/> first.
    /// </summary>
    public void ThrowIfFailed(
        string? contextLabel = null,
        string? failureArtifactDirectory = null,
        string? artifactStem = null)
    {
        if (Passed)
        {
            return;
        }

        IReadOnlyList<string>? artifactPaths = null;
        if (!string.IsNullOrWhiteSpace(failureArtifactDirectory))
        {
            string stem = string.IsNullOrWhiteSpace(artifactStem) ? "cpu-gpu-parity" : artifactStem;
            artifactPaths = SaveArtifacts(failureArtifactDirectory, stem);
        }

        string prefix = string.IsNullOrWhiteSpace(contextLabel) ? "CPU/GPU pixel parity failed" : contextLabel;
        string suffix = artifactPaths is { Count: > 0 }
            ? $" Artifacts written to '{failureArtifactDirectory}'."
            : string.Empty;
        throw new RaviaAssertionException($"{prefix}: {FailureSummary}{suffix}", artifactPaths: artifactPaths);
    }

    internal static double SanitizeFiniteDouble(double value) => double.IsFinite(value) ? value : 0.0;

    internal static double? SanitizeNullableFiniteDouble(double value) => double.IsFinite(value) ? value : null;
}

/// <summary>
/// Deterministic <c>M14</c> <c>SW3</c> CPU-vs-GPU pixel parity evaluator and GPU-only FX exclusion collector.
/// </summary>
/// <remarks>
/// Comparisons operate on straight-alpha <c>Rgba8Unorm</c> pixel buffers across all four channels
/// <c>(R, G, B, A)</c>, matching <see cref="ImageDiffer.Compare"/> and
/// <see cref="Ravia.Gpu.ICpuPixelProducer.CopyRgba8Straight"/>. Fully transparent pixels (<c>A == 0</c>)
/// should carry zeroed RGB channels in straight-alpha output.
/// </remarks>
public static class CpuGpuParityComparer
{
    /// <summary>
    /// Evaluates <paramref name="actualCpu"/> against <paramref name="expectedGpu"/> under <paramref name="budget"/>,
    /// enforcing exact dimensions, non-vacuous pixel counts, general AA tolerance, interior flat-fill masks,
    /// and documented exclusion regions.
    /// </summary>
    public static PixelParityReport Compare(
        RgbaImage expectedGpu,
        RgbaImage actualCpu,
        PixelParityBudget? budget = null,
        float dpiScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(expectedGpu);
        ArgumentNullException.ThrowIfNull(actualCpu);
        if (!float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale), "dpiScale must be finite and positive.");
        }

        PixelParityBudget effective = budget ?? PixelParityBudget.Sw3Default;
        if (!double.IsFinite(effective.GeneralMaxDiffPixelRatio))
        {
            throw new ArgumentOutOfRangeException(
                nameof(budget),
                "PixelParityBudget.GeneralMaxDiffPixelRatio must be finite.");
        }

        if (!double.IsFinite(effective.FlatFillMaxDiffPixelRatio))
        {
            throw new ArgumentOutOfRangeException(
                nameof(budget),
                "PixelParityBudget.FlatFillMaxDiffPixelRatio must be finite.");
        }

        int generalDeltaTol = Math.Max(0, effective.GeneralMaxChannelDelta);
        double generalRatioTol = Math.Clamp(effective.GeneralMaxDiffPixelRatio, 0.0, 1.0);
        int flatDeltaDefault = Math.Max(0, effective.FlatFillMaxChannelDelta);
        double flatRatioTol = Math.Clamp(effective.FlatFillMaxDiffPixelRatio, 0.0, 1.0);

        var appliedExclusions = new List<ParityExclusionRegion>();
        var physicalExclusionRects = new List<UiRect>();
        if (effective.ExclusionRegions is { Count: > 0 } rawExclusions)
        {
            for (int i = 0; i < rawExclusions.Count; i++)
            {
                ParityExclusionRegion? region = rawExclusions[i];
                if (region is null || region.Bounds.IsEmpty)
                {
                    continue;
                }

                UiRect physRect = ToPhysicalRect(region.Bounds, region.IsPhysicalPixels, dpiScale);
                if (physRect.IsEmpty)
                {
                    continue;
                }

                appliedExclusions.Add(region with { Bounds = physRect.Sanitize(), IsPhysicalPixels = true });
                physicalExclusionRects.Add(physRect);
            }
        }

        var diffOptions = new ImageDiffOptions
        {
            MaxChannelDelta = generalDeltaTol,
            MaxDiffPixelRatio = generalRatioTol,
            IgnoreRegions = physicalExclusionRects.Count > 0 ? physicalExclusionRects : null,
        };

        ImageDiffReport generalReport = ImageDiffer.Compare(expectedGpu, actualCpu, diffOptions);
        bool dimsMatch = generalReport.DimensionsMatch;
        bool generalPassed = dimsMatch && generalReport.Passed && generalReport.EvaluatedPixelCount > 0;

        var flatResults = new List<FlatFillRegionResult>();
        bool flatFillPassed = dimsMatch;

        if (effective.FlatFillRegions is { Count: > 0 } rawFlats)
        {
            if (!dimsMatch)
            {
                flatFillPassed = false;
                for (int i = 0; i < rawFlats.Count; i++)
                {
                    ParityFlatFillRegion? region = rawFlats[i];
                    if (region is null)
                    {
                        continue;
                    }

                    UiRect physRect = ToPhysicalRect(region.Bounds, region.IsPhysicalPixels, dpiScale).Sanitize();
                    int allowed = Math.Max(0, region.MaxChannelDeltaOverride ?? flatDeltaDefault);
                    flatResults.Add(new FlatFillRegionResult(
                        region.Label,
                        physRect,
                        EvaluatedPixelCount: 0,
                        DiffPixelCount: 0,
                        MaxObservedChannelDelta: 0,
                        AllowedChannelDelta: allowed,
                        Passed: false,
                        FailureReason: "Dimensions mismatch prevented flat-fill evaluation."));
                }
            }
            else
            {
                int width = expectedGpu.Width;
                int height = expectedGpu.Height;
                byte[] expPx = expectedGpu.Pixels;
                byte[] actPx = actualCpu.Pixels;
                byte[] heatmapPx = generalReport.DiffHeatmap.Pixels;
                byte[] sideBySidePx = generalReport.SideBySide.Pixels;
                int sideBySideWidth = generalReport.SideBySide.Width;
                int sideBySideHeatmapOffsetX = (width * 2) + 4;

                for (int i = 0; i < rawFlats.Count; i++)
                {
                    ParityFlatFillRegion? region = rawFlats[i];
                    if (region is null)
                    {
                        continue;
                    }

                    UiRect physRect = ToPhysicalRect(region.Bounds, region.IsPhysicalPixels, dpiScale);
                    int allowed = Math.Max(0, region.MaxChannelDeltaOverride ?? flatDeltaDefault);
                    if (physRect.IsEmpty)
                    {
                        flatFillPassed = false;
                        flatResults.Add(new FlatFillRegionResult(
                            region.Label,
                            physRect.Sanitize(),
                            0,
                            0,
                            0,
                            allowed,
                            Passed: false,
                            FailureReason: "Flat-fill region bounds are empty or non-finite."));
                        continue;
                    }

                    int x0 = (int)Math.Clamp(Math.Floor((double)physRect.X), 0.0, width);
                    int y0 = (int)Math.Clamp(Math.Floor((double)physRect.Y), 0.0, height);
                    int x1 = (int)Math.Clamp(Math.Ceiling((double)physRect.X + physRect.Width), 0.0, width);
                    int y1 = (int)Math.Clamp(Math.Ceiling((double)physRect.Y + physRect.Height), 0.0, height);

                    int evaluated = 0;
                    int diffCount = 0;
                    int maxObserved = 0;

                    for (int y = y0; y < y1; y++)
                    {
                        for (int x = x0; x < x1; x++)
                        {
                            if (IsPointInRegions(physicalExclusionRects, x, y))
                            {
                                continue;
                            }

                            evaluated++;
                            int idx = ((y * width) + x) * 4;
                            int dr = Math.Abs(expPx[idx] - actPx[idx]);
                            int dg = Math.Abs(expPx[idx + 1] - actPx[idx + 1]);
                            int db = Math.Abs(expPx[idx + 2] - actPx[idx + 2]);
                            int da = Math.Abs(expPx[idx + 3] - actPx[idx + 3]);
                            int pxMax = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
                            if (pxMax > maxObserved)
                            {
                                maxObserved = pxMax;
                            }

                            if (pxMax > allowed)
                            {
                                diffCount++;
                                // Tint flat-fill violations vivid cyan in-place on DiffHeatmap and SideBySide right panel.
                                heatmapPx[idx] = 0;
                                heatmapPx[idx + 1] = 230;
                                heatmapPx[idx + 2] = 255;
                                heatmapPx[idx + 3] = 255;

                                int sbsX = sideBySideHeatmapOffsetX + x;
                                if (sbsX < sideBySideWidth)
                                {
                                    int sbsIdx = ((y * sideBySideWidth) + sbsX) * 4;
                                    sideBySidePx[sbsIdx] = 0;
                                    sideBySidePx[sbsIdx + 1] = 230;
                                    sideBySidePx[sbsIdx + 2] = 255;
                                    sideBySidePx[sbsIdx + 3] = 255;
                                }
                            }
                        }
                    }

                    if (evaluated == 0)
                    {
                        flatFillPassed = false;
                        flatResults.Add(new FlatFillRegionResult(
                            region.Label,
                            physRect.Sanitize(),
                            0,
                            0,
                            0,
                            allowed,
                            Passed: false,
                            FailureReason: "Flat-fill region evaluated 0 pixels (out of bounds or fully excluded)."));
                        continue;
                    }

                    double regionRatio = (double)diffCount / evaluated;
                    bool regionPassed = regionRatio <= flatRatioTol;
                    if (!regionPassed)
                    {
                        flatFillPassed = false;
                    }

                    string? failureReason = regionPassed
                        ? null
                        : string.Create(
                            CultureInfo.InvariantCulture,
                            $"Flat-fill '{region.Label}' had {diffCount}/{evaluated} pixels ({regionRatio * 100.0:F3}%) exceeding delta {allowed}/255 (maxObserved={maxObserved}).");
                    flatResults.Add(new FlatFillRegionResult(
                        region.Label,
                        physRect.Sanitize(),
                        evaluated,
                        diffCount,
                        maxObserved,
                        allowed,
                        regionPassed,
                        failureReason));
                }
            }
        }

        string failureSummary = BuildFailureSummary(
            dimsMatch,
            generalPassed,
            generalReport,
            generalDeltaTol,
            generalRatioTol,
            flatResults);

        bool overallPassed = dimsMatch && generalPassed && flatFillPassed;
        return new PixelParityReport(
            passed: overallPassed,
            dimensionsMatch: dimsMatch,
            generalBudgetPassed: generalPassed,
            flatFillBudgetsPassed: flatFillPassed,
            generalReport: generalReport,
            flatFillResults: flatResults,
            appliedExclusionRegions: appliedExclusions,
            expectedImage: expectedGpu,
            actualImage: actualCpu,
            diffHeatmap: generalReport.DiffHeatmap,
            sideBySide: generalReport.SideBySide,
            failureSummary: failureSummary);
    }

    /// <summary>Decodes PNG byte buffers and compares them using <see cref="Compare"/>.</summary>
    public static PixelParityReport ComparePngBytes(
        ReadOnlySpan<byte> expectedGpuPng,
        ReadOnlySpan<byte> actualCpuPng,
        PixelParityBudget? budget = null,
        float dpiScale = 1f)
    {
        RgbaImage expected = PngCodec.Decode(expectedGpuPng);
        RgbaImage actual = PngCodec.Decode(actualCpuPng);
        return Compare(expected, actual, budget, dpiScale);
    }

    /// <summary>
    /// Collects logical-point exclusion regions for visible nodes in <paramref name="tree"/> whose GPU rendering
    /// uses features with documented flat CPU substitutes (<c>&lt;GpuViewport&gt;</c>, <c>&lt;NativeHost&gt;</c>,
    /// <c>&lt;Video&gt;</c>, backdrop/foreground blur, GPU-only procedural/glass FX, or 2.5D <c>LightScene</c>s).
    /// </summary>
    public static IReadOnlyList<ParityExclusionRegion> CollectGpuOnlyFxExclusions(
        FrameArena arena,
        UiTreeSnapshot tree)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(tree);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        var exclusions = new List<ParityExclusionRegion>();

        for (int r = 0; r < tree.Roots.Count; r++)
        {
            CollectExclusionsRecursive(arena, nodes, tree.Roots[r], exclusions);
        }

        return exclusions;
    }

    private static void CollectExclusionsRecursive(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        UiTreeNode node,
        List<ParityExclusionRegion> exclusions)
    {
        if (node.IsVisible && !node.ClippedBounds.IsEmpty && node.NodeIndex < (uint)nodes.Length)
        {
            string? reason = DetectGpuOnlyFeatureReason(arena, node);
            if (reason is not null)
            {
                string label = !string.IsNullOrWhiteSpace(node.TestId)
                    ? node.TestId
                    : string.Create(CultureInfo.InvariantCulture, $"{node.Kind}#{node.NodeIndex}");
                exclusions.Add(new ParityExclusionRegion(
                    label,
                    node.ClippedBounds.Sanitize(),
                    reason,
                    IsPhysicalPixels: false));
            }
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            CollectExclusionsRecursive(arena, nodes, node.Children[i], exclusions);
        }
    }

    private static string? DetectGpuOnlyFeatureReason(FrameArena arena, UiTreeNode node)
    {
        if (node.Kind is ElementKind.GpuViewport or ElementKind.NativeHost or ElementKind.Video)
        {
            return $"GPU-only {node.Kind} surface substitute";
        }

        if (arena.TryGetNodeEffect(node.NodeIndex, out NodeEffectExt fx))
        {
            if ((fx.Flags & NodeEffectFlags.BackdropActive) != 0)
            {
                return "BackdropBlur/LiquidGlass/FlutedGlass flat CPU substitute";
            }

            if (float.IsFinite(fx.ForegroundBlurPx) && fx.ForegroundBlurPx > 0f)
            {
                return "ForegroundBlur GPU-only effect";
            }
        }

        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(node.NodeIndex);
        for (int i = 0; i < fxs.Length; i++)
        {
            ref readonly GpuFxDescriptor desc = ref fxs[i];
            if (desc.LayerMode == GpuFxLayerMode.Fill &&
                float.IsFinite(desc.Intensity) &&
                desc.Intensity > 1e-4f &&
                UiTreeProjector.GetRequiredCapabilityForFxKind(desc.Kind) != RenderCapabilities.None)
            {
                return $"GPU-only FX fill ({desc.Kind}) substitute";
            }
        }

        if (arena.TryGetNodeLightScene(node.NodeIndex, out _))
        {
            return "GPU-only 2.5D LightScene effect";
        }

        return null;
    }

    private static UiRect ToPhysicalRect(UiRect bounds, bool isPhysicalPixels, float dpiScale) =>
        isPhysicalPixels
            ? bounds
            : new UiRect(bounds.X * dpiScale, bounds.Y * dpiScale, bounds.Width * dpiScale, bounds.Height * dpiScale);

    private static bool IsPointInRegions(List<UiRect> regions, int x, int y)
    {
        for (int i = 0; i < regions.Count; i++)
        {
            UiRect r = regions[i];
            if (!r.IsEmpty && x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom)
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildFailureSummary(
        bool dimsMatch,
        bool generalPassed,
        ImageDiffReport generalReport,
        int generalDeltaTol,
        double generalRatioTol,
        List<FlatFillRegionResult> flatResults)
    {
        var sb = new StringBuilder();
        if (!dimsMatch)
        {
            sb.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"Dimensions mismatch: expected {generalReport.ExpectedWidth}x{generalReport.ExpectedHeight}, got {generalReport.ActualWidth}x{generalReport.ActualHeight}."));
        }
        else if (generalReport.EvaluatedPixelCount == 0)
        {
            sb.Append("General parity check evaluated 0 pixels (100% excluded).");
        }
        else if (!generalPassed)
        {
            sb.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"General parity exceeded budget: {generalReport.DiffPixelCount}/{generalReport.EvaluatedPixelCount} pixels ({generalReport.DiffPixelRatio * 100.0:F3}% > {generalRatioTol * 100.0:F3}%) exceeded delta {generalDeltaTol}/255 (maxObserved={generalReport.MaxChannelDelta})."));
        }

        for (int i = 0; i < flatResults.Count; i++)
        {
            FlatFillRegionResult flat = flatResults[i];
            if (!flat.Passed && !string.IsNullOrEmpty(flat.FailureReason))
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(flat.FailureReason);
            }
        }

        return sb.ToString();
    }
}
