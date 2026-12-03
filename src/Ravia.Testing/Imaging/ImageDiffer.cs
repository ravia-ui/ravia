using System.Globalization;

namespace Ravia.Testing;

/// <summary>Pixel comparison tolerances and ignore-region masks for <see cref="ImageDiffer.Compare"/>.</summary>
public class ImageDiffOptions
{
    /// <summary>Default comparison tolerances (<c>MaxChannelDelta = 2</c>, <c>MaxDiffPixelRatio = 0.001</c>).</summary>
    public static ImageDiffOptions Default { get; } = new();

    /// <summary>Maximum allowed absolute delta on any single RGBA channel before a pixel counts as mismatched (default <c>2</c>).</summary>
    public int MaxChannelDelta { get; init; } = 2;

    /// <summary>Maximum allowed fraction of mismatched evaluated pixels in <c>[0, 1]</c> (default <c>0.001</c> = <c>0.1%</c>).</summary>
    public double MaxDiffPixelRatio { get; init; } = 0.001;

    /// <summary>Optional physical pixel regions excluded from diff scoring and highlighted neutral blue-gray in heatmaps.</summary>
    public IReadOnlyList<UiRect>? IgnoreRegions { get; init; }
}

/// <summary>Configuration for golden PNG comparison via <see cref="RaviaTestHost.AssertMatchesGoldenAsync"/>.</summary>
public sealed class GoldenDiffOptions : ImageDiffOptions
{
    /// <summary>Default golden diff options.</summary>
    public static new GoldenDiffOptions Default { get; } = new();

    /// <summary>
    /// When <c>true</c>, writes/overwrites the golden PNG baseline instead of failing on mismatch.
    /// Defaults to <c>null</c> (reads <c>RAVIA_UPDATE_GOLDENS == "1"</c>).
    /// </summary>
    public bool? UpdateMode { get; init; }

    /// <summary>Directory where failure artifacts (<c>.actual.png</c>, <c>.diff.png</c>, <c>.side-by-side.png</c>, <c>.layout.json</c>) are written.</summary>
    public string? FailureArtifactDirectory { get; init; }

    /// <summary>When <c>true</c> (default), writes a paired <c>.layout.json</c> dump alongside failure PNGs (and golden baselines when updating).</summary>
    public bool WriteLayoutJsonOnFailure { get; init; } = true;
}

/// <summary>Configuration for comparing rendered UI against an external Figma/design mockup PNG.</summary>
public sealed class MockupDiffOptions : ImageDiffOptions
{
    /// <summary>Default mockup comparison options.</summary>
    public static new MockupDiffOptions Default { get; } = new();

    /// <summary>
    /// When <c>false</c> (default), <see cref="ImageDiffOptions.IgnoreRegions"/> are expressed in logical points
    /// and scaled by the active <c>DpiScale</c>; set <c>true</c> if already in physical pixels.
    /// </summary>
    public bool IgnoreRegionsInPhysicalPixels { get; init; }

    /// <summary>Optional directory where <c>.actual.png</c>, <c>.diff.png</c>, and <c>.side-by-side.png</c> are written.</summary>
    public string? OutputArtifactDirectory { get; init; }

    /// <summary>Optional artifact filename stem used when <see cref="OutputArtifactDirectory"/> is set.</summary>
    public string? ArtifactName { get; init; }
}

/// <summary>Structured result returned by <see cref="ImageDiffer"/> golden and reference-mockup comparisons.</summary>
public sealed class ImageDiffReport
{
    /// <summary>Creates an <see cref="ImageDiffReport"/>.</summary>
    public ImageDiffReport(
        bool passed,
        bool dimensionsMatch,
        int expectedWidth,
        int expectedHeight,
        int actualWidth,
        int actualHeight,
        int diffPixelCount,
        int evaluatedPixelCount,
        int maxChannelDelta,
        double meanAbsoluteError,
        double rmse,
        double psnr,
        UiRect diffBoundingBox,
        RgbaImage diffHeatmap,
        RgbaImage sideBySide)
    {
        Passed = passed;
        DimensionsMatch = dimensionsMatch;
        ExpectedWidth = expectedWidth;
        ExpectedHeight = expectedHeight;
        ActualWidth = actualWidth;
        ActualHeight = actualHeight;
        DiffPixelCount = diffPixelCount;
        EvaluatedPixelCount = evaluatedPixelCount;
        MaxChannelDelta = maxChannelDelta;
        MeanAbsoluteError = meanAbsoluteError;
        Rmse = rmse;
        Psnr = psnr;
        DiffBoundingBox = diffBoundingBox;
        DiffHeatmap = diffHeatmap;
        SideBySide = sideBySide;
    }

    /// <summary><c>true</c> when dimensions matched and diff metrics satisfied configured tolerances.</summary>
    public bool Passed { get; }

    /// <summary><c>true</c> when expected and actual images have identical width and height.</summary>
    public bool DimensionsMatch { get; }

    /// <summary>Expected image width in pixels.</summary>
    public int ExpectedWidth { get; }

    /// <summary>Expected image height in pixels.</summary>
    public int ExpectedHeight { get; }

    /// <summary>Actual rendered image width in pixels.</summary>
    public int ActualWidth { get; }

    /// <summary>Actual rendered image height in pixels.</summary>
    public int ActualHeight { get; }

    /// <summary>Number of evaluated pixels exceeding <see cref="ImageDiffOptions.MaxChannelDelta"/>.</summary>
    public int DiffPixelCount { get; }

    /// <summary>Total non-ignored pixels evaluated.</summary>
    public int EvaluatedPixelCount { get; }

    /// <summary>Fraction of mismatched evaluated pixels (<c>DiffPixelCount / EvaluatedPixelCount</c>).</summary>
    public double DiffPixelRatio => EvaluatedPixelCount > 0 ? (double)DiffPixelCount / EvaluatedPixelCount : 0.0;

    /// <summary>Largest single-channel absolute delta observed across all evaluated pixels (<c>0..255</c>).</summary>
    public int MaxChannelDelta { get; }

    /// <summary>Mean absolute per-channel error across evaluated pixels (<c>0..255</c>).</summary>
    public double MeanAbsoluteError { get; }

    /// <summary>Root mean squared per-channel error across evaluated pixels.</summary>
    public double Rmse { get; }

    /// <summary>Peak signal-to-noise ratio in dB (<see cref="double.PositiveInfinity"/> when identical).</summary>
    public double Psnr { get; }

    /// <summary>Bounding box in physical pixels enclosing all mismatched pixels (or <see cref="UiRect.Empty"/> when none).</summary>
    public UiRect DiffBoundingBox { get; }

    /// <summary>Heatmap image (30% grayscale matching background + yellow→orange→magenta diff intensity ramp).</summary>
    public RgbaImage DiffHeatmap { get; }

    /// <summary>Composite horizontal strip: <c>[expected | 2px divider | actual | 2px divider | heatmap]</c>.</summary>
    public RgbaImage SideBySide { get; }
}

/// <summary>
/// Deterministic straight-<c>Rgba8Unorm</c> pixel differ generating visual heatmaps, side-by-side triage strips,
/// golden baseline management (<c>RAVIA_UPDATE_GOLDENS=1</c>), and reference-mockup comparisons.
/// </summary>
public static class ImageDiffer
{
    /// <summary>Environment variable name enabling golden baseline creation/refresh when set to <c>"1"</c>.</summary>
    public const string UpdateGoldensEnvVar = "RAVIA_UPDATE_GOLDENS";

    /// <summary>Compares <paramref name="expected"/> and <paramref name="actual"/> pixel by pixel, generating heatmap and side-by-side images.</summary>
    public static ImageDiffReport Compare(
        RgbaImage expected,
        RgbaImage actual,
        ImageDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        ImageDiffOptions opts = options ?? ImageDiffOptions.Default;

        int maxW = Math.Max(expected.Width, actual.Width);
        int maxH = Math.Max(expected.Height, actual.Height);
        bool dimsMatch = expected.Width == actual.Width && expected.Height == actual.Height;
        int channelTol = Math.Max(0, opts.MaxChannelDelta);
        double ratioTol = Math.Clamp(opts.MaxDiffPixelRatio, 0.0, 1.0);
        IReadOnlyList<UiRect>? ignore = opts.IgnoreRegions;

        long sideBySideWidth = ((long)maxW * 3L) + 4L;
        long sideBySideBytes = sideBySideWidth * maxH * 4L;
        if (sideBySideWidth > int.MaxValue || sideBySideBytes > Array.MaxLength)
        {
            throw new InvalidOperationException(
                $"Combined diff canvas ({maxW}x{maxH}) exceeds maximum representable RGBA buffer size.");
        }

        byte[] heatmapBytes = new byte[(int)((long)maxW * maxH * 4L)];
        int diffPixels = 0;
        int evaluatedPixels = 0;
        int maxObservedDelta = 0;
        double sumAbsError = 0.0;
        double sumSqError = 0.0;
        int minX = int.MaxValue;
        int minY = int.MaxValue;
        int maxX = -1;
        int maxY = -1;

        for (int y = 0; y < maxH; y++)
        {
            for (int x = 0; x < maxW; x++)
            {
                int dst = ((y * maxW) + x) * 4;
                if (IsIgnored(ignore, x, y))
                {
                    heatmapBytes[dst] = 96;
                    heatmapBytes[dst + 1] = 112;
                    heatmapBytes[dst + 2] = 136;
                    heatmapBytes[dst + 3] = 255;
                    continue;
                }

                evaluatedPixels++;
                bool inExp = x < expected.Width && y < expected.Height;
                bool inAct = x < actual.Width && y < actual.Height;

                if (!inExp || !inAct)
                {
                    diffPixels++;
                    maxObservedDelta = 255;
                    sumAbsError += 255.0 * 4.0;
                    sumSqError += 255.0 * 255.0 * 4.0;
                    TrackBounds(x, y, ref minX, ref minY, ref maxX, ref maxY);
                    WriteHeatPixel(heatmapBytes, dst, 255);
                    continue;
                }

                int eIdx = ((y * expected.Width) + x) * 4;
                int aIdx = ((y * actual.Width) + x) * 4;
                byte er = expected.Pixels[eIdx];
                byte eg = expected.Pixels[eIdx + 1];
                byte eb = expected.Pixels[eIdx + 2];
                byte ea = expected.Pixels[eIdx + 3];
                byte ar = actual.Pixels[aIdx];
                byte ag = actual.Pixels[aIdx + 1];
                byte ab = actual.Pixels[aIdx + 2];
                byte aa = actual.Pixels[aIdx + 3];

                int dr = Math.Abs(er - ar);
                int dg = Math.Abs(eg - ag);
                int db = Math.Abs(eb - ab);
                int da = Math.Abs(ea - aa);
                int pxMax = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
                if (pxMax > maxObservedDelta)
                {
                    maxObservedDelta = pxMax;
                }

                sumAbsError += dr + dg + db + da;
                sumSqError += (dr * dr) + (dg * dg) + (db * db) + (da * da);

                if (pxMax > channelTol)
                {
                    diffPixels++;
                    TrackBounds(x, y, ref minX, ref minY, ref maxX, ref maxY);
                    WriteHeatPixel(heatmapBytes, dst, pxMax);
                }
                else
                {
                    byte luma = (byte)Math.Clamp((int)(((ar * 0.299) + (ag * 0.587) + (ab * 0.114)) * 0.30), 0, 255);
                    heatmapBytes[dst] = luma;
                    heatmapBytes[dst + 1] = luma;
                    heatmapBytes[dst + 2] = luma;
                    heatmapBytes[dst + 3] = 255;
                }
            }
        }

        double denomChannels = evaluatedPixels > 0 ? evaluatedPixels * 4.0 : 1.0;
        double mae = evaluatedPixels > 0 ? sumAbsError / denomChannels : 0.0;
        double mse = evaluatedPixels > 0 ? sumSqError / denomChannels : 0.0;
        double rmse = Math.Sqrt(mse);
        double psnr = mse <= 1e-12 ? double.PositiveInfinity : 20.0 * Math.Log10(255.0 / rmse);

        UiRect diffBox = diffPixels > 0
            ? new UiRect(minX, minY, (maxX - minX) + 1, (maxY - minY) + 1)
            : UiRect.Empty;

        double diffRatio = evaluatedPixels > 0 ? (double)diffPixels / evaluatedPixels : 0.0;
        bool passed = dimsMatch && diffRatio <= ratioTol;

        var heatmap = new RgbaImage(maxW, maxH, heatmapBytes);
        RgbaImage sideBySide = ComposeSideBySide(expected, actual, heatmap, maxW, maxH);

        return new ImageDiffReport(
            passed,
            dimsMatch,
            expected.Width,
            expected.Height,
            actual.Width,
            actual.Height,
            diffPixels,
            evaluatedPixels,
            maxObservedDelta,
            mae,
            rmse,
            psnr,
            diffBox,
            heatmap,
            sideBySide);
    }

    /// <summary>
    /// Verifies <paramref name="actual"/> against a golden PNG baseline at <paramref name="goldenPath"/>,
    /// updating the baseline under <c>UpdateMode</c> / <c>RAVIA_UPDATE_GOLDENS=1</c> or writing visual
    /// triage artifacts and throwing <see cref="RaviaAssertionException"/> on mismatch.
    /// </summary>
    public static ImageDiffReport AssertMatchesGolden(
        string goldenPath,
        RgbaImage actual,
        UiTreeSnapshot? tree = null,
        GoldenDiffOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goldenPath);
        ArgumentNullException.ThrowIfNull(actual);
        GoldenDiffOptions opts = options ?? GoldenDiffOptions.Default;

        bool updateMode = opts.UpdateMode ??
            string.Equals(Environment.GetEnvironmentVariable(UpdateGoldensEnvVar), "1", StringComparison.Ordinal);

        if (updateMode)
        {
            actual.SavePng(goldenPath);
            if (opts.WriteLayoutJsonOnFailure && tree is not null)
            {
                string jsonPath = Path.ChangeExtension(goldenPath, ".layout.json");
                LayoutGeometryJson.SaveToFile(tree, jsonPath);
            }

            return Compare(actual, actual, opts);
        }

        string stem = Path.GetFileNameWithoutExtension(goldenPath);
        string artifactDir = !string.IsNullOrWhiteSpace(opts.FailureArtifactDirectory)
            ? opts.FailureArtifactDirectory
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(goldenPath)) ?? ".", "diff-artifacts");

        if (!File.Exists(goldenPath))
        {
            var written = new List<string>(2);
            Directory.CreateDirectory(artifactDir);
            string actualOut = Path.Combine(artifactDir, stem + ".actual.png");
            actual.SavePng(actualOut);
            written.Add(actualOut);
            if (opts.WriteLayoutJsonOnFailure && tree is not null)
            {
                string jsonOut = Path.Combine(artifactDir, stem + ".layout.json");
                LayoutGeometryJson.SaveToFile(tree, jsonOut);
                written.Add(jsonOut);
            }

            throw new RaviaAssertionException(
                $"Golden PNG baseline not found at '{goldenPath}'. Set {UpdateGoldensEnvVar}=1 (or GoldenDiffOptions.UpdateMode = true) to create it. " +
                $"Actual output saved to '{actualOut}'.",
                artifactPaths: written);
        }

        RgbaImage expected = RgbaImage.LoadPng(goldenPath);
        ImageDiffReport report = Compare(expected, actual, opts);
        if (report.Passed)
        {
            return report;
        }

        var artifacts = new List<string>(4);
        Directory.CreateDirectory(artifactDir);
        string actualPath = Path.Combine(artifactDir, stem + ".actual.png");
        string diffPath = Path.Combine(artifactDir, stem + ".diff.png");
        string sideBySidePath = Path.Combine(artifactDir, stem + ".side-by-side.png");
        actual.SavePng(actualPath);
        report.DiffHeatmap.SavePng(diffPath);
        report.SideBySide.SavePng(sideBySidePath);
        artifacts.Add(actualPath);
        artifacts.Add(diffPath);
        artifacts.Add(sideBySidePath);

        if (opts.WriteLayoutJsonOnFailure && tree is not null)
        {
            string jsonPath = Path.Combine(artifactDir, stem + ".layout.json");
            LayoutGeometryJson.SaveToFile(tree, jsonPath);
            artifacts.Add(jsonPath);
        }

        string reason = !report.DimensionsMatch
            ? $"dimensions mismatch (expected {report.ExpectedWidth}x{report.ExpectedHeight}, got {report.ActualWidth}x{report.ActualHeight})"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{report.DiffPixelCount}/{report.EvaluatedPixelCount} pixels ({report.DiffPixelRatio * 100.0:F3}%) exceeded MaxChannelDelta={opts.MaxChannelDelta} (maxObserved={report.MaxChannelDelta}, MAE={report.MeanAbsoluteError:F2}, RMSE={report.Rmse:F2})");

        throw new RaviaAssertionException(
            $"Golden PNG mismatch for '{goldenPath}': {reason}. Artifacts written to '{artifactDir}'.",
            artifactPaths: artifacts);
    }

    /// <summary>
    /// Compares <paramref name="actual"/> against an external design mockup PNG at <paramref name="mockupPngPath"/>,
    /// scaling logical <see cref="ImageDiffOptions.IgnoreRegions"/> by <paramref name="dpiScale"/> unless
    /// <see cref="MockupDiffOptions.IgnoreRegionsInPhysicalPixels"/> is set.
    /// </summary>
    public static ImageDiffReport CompareAgainstMockup(
        string mockupPngPath,
        RgbaImage actual,
        float dpiScale = 1f,
        MockupDiffOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mockupPngPath);
        ArgumentNullException.ThrowIfNull(actual);
        MockupDiffOptions opts = options ?? MockupDiffOptions.Default;

        RgbaImage mockup = RgbaImage.LoadPng(mockupPngPath);
        float safeScale = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        IReadOnlyList<UiRect>? physicalIgnore = opts.IgnoreRegions;
        if (physicalIgnore is { Count: > 0 } && !opts.IgnoreRegionsInPhysicalPixels && MathF.Abs(safeScale - 1f) > 0.0001f)
        {
            var scaled = new UiRect[physicalIgnore.Count];
            for (int i = 0; i < physicalIgnore.Count; i++)
            {
                UiRect r = physicalIgnore[i];
                scaled[i] = new UiRect(r.X * safeScale, r.Y * safeScale, r.Width * safeScale, r.Height * safeScale);
            }

            physicalIgnore = scaled;
        }

        var effectiveOptions = new ImageDiffOptions
        {
            MaxChannelDelta = opts.MaxChannelDelta,
            MaxDiffPixelRatio = opts.MaxDiffPixelRatio,
            IgnoreRegions = physicalIgnore,
        };

        ImageDiffReport report = Compare(mockup, actual, effectiveOptions);

        if (!string.IsNullOrWhiteSpace(opts.OutputArtifactDirectory))
        {
            Directory.CreateDirectory(opts.OutputArtifactDirectory);
            string stem = !string.IsNullOrWhiteSpace(opts.ArtifactName)
                ? opts.ArtifactName
                : Path.GetFileNameWithoutExtension(mockupPngPath);
            actual.SavePng(Path.Combine(opts.OutputArtifactDirectory, stem + ".actual.png"));
            report.DiffHeatmap.SavePng(Path.Combine(opts.OutputArtifactDirectory, stem + ".diff.png"));
            report.SideBySide.SavePng(Path.Combine(opts.OutputArtifactDirectory, stem + ".side-by-side.png"));
        }

        return report;
    }

    private static bool IsIgnored(IReadOnlyList<UiRect>? regions, int x, int y)
    {
        if (regions is null || regions.Count == 0)
        {
            return false;
        }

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

    private static void TrackBounds(int x, int y, ref int minX, ref int minY, ref int maxX, ref int maxY)
    {
        if (x < minX) minX = x;
        if (y < minY) minY = y;
        if (x > maxX) maxX = x;
        if (y > maxY) maxY = y;
    }

    private static void WriteHeatPixel(byte[] dst, int offset, int maxDelta)
    {
        float t = Math.Clamp(maxDelta / 255f, 0f, 1f);
        byte r;
        byte g;
        byte b;
        if (t < 0.5f)
        {
            // Yellow (255, 230, 0) -> Orange (255, 128, 0)
            float u = t * 2f;
            r = 255;
            g = (byte)Math.Clamp((int)(230f - (102f * u)), 0, 255);
            b = 0;
        }
        else
        {
            // Orange (255, 128, 0) -> Vivid Magenta/Red (255, 0, 96)
            float u = (t - 0.5f) * 2f;
            r = 255;
            g = (byte)Math.Clamp((int)(128f * (1f - u)), 0, 255);
            b = (byte)Math.Clamp((int)(96f * u), 0, 255);
        }

        dst[offset] = r;
        dst[offset + 1] = g;
        dst[offset + 2] = b;
        dst[offset + 3] = 255;
    }

    private static RgbaImage ComposeSideBySide(RgbaImage expected, RgbaImage actual, RgbaImage heatmap, int panelW, int panelH)
    {
        const int dividerW = 2;
        int totalW = (panelW * 3) + (dividerW * 2);
        byte[] pixels = new byte[totalW * panelH * 4];

        // Fill dark neutral backdrop (#1E2430FF) for any dimension-mismatch padding.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 30;
            pixels[i + 1] = 36;
            pixels[i + 2] = 48;
            pixels[i + 3] = 255;
        }

        BlitPanel(expected, pixels, totalW, offsetX: 0);
        FillDivider(pixels, totalW, panelH, offsetX: panelW, dividerW);
        BlitPanel(actual, pixels, totalW, offsetX: panelW + dividerW);
        FillDivider(pixels, totalW, panelH, offsetX: (panelW * 2) + dividerW, dividerW);
        BlitPanel(heatmap, pixels, totalW, offsetX: (panelW * 2) + (dividerW * 2));

        return new RgbaImage(totalW, panelH, pixels);
    }

    private static void BlitPanel(RgbaImage src, byte[] dst, int dstWidth, int offsetX)
    {
        int rowBytes = src.Width * 4;
        for (int y = 0; y < src.Height; y++)
        {
            int dstOff = ((y * dstWidth) + offsetX) * 4;
            Buffer.BlockCopy(src.Pixels, y * rowBytes, dst, dstOff, rowBytes);
        }
    }

    private static void FillDivider(byte[] dst, int dstWidth, int height, int offsetX, int dividerW)
    {
        for (int y = 0; y < height; y++)
        {
            for (int dx = 0; dx < dividerW; dx++)
            {
                int off = ((y * dstWidth) + offsetX + dx) * 4;
                dst[off] = 100;
                dst[off + 1] = 116;
                dst[off + 2] = 139;
                dst[off + 3] = 255;
            }
        }
    }
}
