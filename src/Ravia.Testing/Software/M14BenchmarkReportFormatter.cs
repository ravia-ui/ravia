using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ravia.Testing;

/// <summary>
/// Deterministic, zero-reflection Markdown and NativeAOT source-generated JSON report formatter
/// for <see cref="M14BenchmarkReport"/> (<c>M14</c> <c>E7a</c>).
/// </summary>
public static class M14BenchmarkReportFormatter
{
    private const double BytesPerMiB = 1024.0 * 1024.0;

    /// <summary>
    /// Formats <paramref name="report"/> as a deterministic GitHub-Flavored Markdown report using
    /// <see cref="CultureInfo.InvariantCulture"/>, including explicit <see cref="M14BenchmarkReport.IncludesHeadlessReadbackCopy"/>
    /// disclosure and <c>SW3</c> budget verdicts.
    /// </summary>
    public static string ToMarkdown(M14BenchmarkReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder(1024);
        sb.Append("# ").Append(report.SuiteLabel).Append('\n');
        sb.Append('\n');
        sb.Append("- **Machine:** ").Append(report.MachineLabel).Append('\n');
        sb.Append("- **Timestamp (UTC):** ").Append(report.TimestampUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("- **Renderer Mode:** `").Append(report.RendererMode).Append("`\n");
        sb.Append("- **Built-In Software Compiled:** `").Append(report.SoftwareCompiled ? "true" : "false").Append("`\n");
        sb.Append("- **Includes Headless Readback Copy:** `").Append(report.IncludesHeadlessReadbackCopy ? "true" : "false").Append('`');
        if (report.IncludesHeadlessReadbackCopy)
        {
            sb.Append(" *(headless `TestFrameRenderer` timings include `CopyRgba8Straight` into a reusable unmanaged slab)*");
        }

        sb.Append('\n');
        sb.Append('\n');

        sb.Append("| Resolution | Workload | Backend | Wgpu | Cold (ms) | p50 (ms) | p95 (ms) | Max (ms) | Buffers | Buf MiB | Cache MiB | Idle | Render GC (B) | Workload GC (B) | Verdict |\n");
        sb.Append("|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|\n");

        for (int i = 0; i < report.Entries.Count; i++)
        {
            M14BenchmarkEntry e = report.Entries[i];
            double bufMiB = e.EstimatedPixelBuffersBytes / BytesPerMiB;
            double cacheMiB = e.CpuImageCacheResidentBytes / BytesPerMiB;
            bool entryPassed = e.MeetsZeroGcBudget && e.MeetsIdleBudget && e.MeetsMemoryBudget && e.MeetsInteractiveFpsGoal;
            string verdict = entryPassed ? "PASS" : "FAIL";
            string fpsMarker = e.EnforceInteractiveFpsGoal ? " *" : string.Empty;

            sb.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| {e.Resolution.Name}{fpsMarker} | {e.Workload} | {e.ActiveBackend} | {(e.WgpuInitialized ? "yes" : "no")} | {e.ColdStartMs:F2} | {e.FrameTimeP50Ms:F2} | {e.FrameTimeP95Ms:F2} | {e.FrameTimeMaxMs:F2} | {e.ActivePixelBufferCount} | {bufMiB:F2} | {cacheMiB:F2} | {e.IdleFrameSubmissions} | {e.SteadyStateRenderAllocBytes} | {e.WorkloadStepAllocBytes} | {verdict} |\n"));
        }

        sb.Append('\n');
        sb.Append("## SW3 Budget Summary\n\n");
        sb.Append("- **0 B Steady-State Render GC:** ").Append(FormatPass(report.AllZeroGcPassed)).Append('\n');
        sb.Append("- **0 Idle Frame Submissions:** ").Append(FormatPass(report.AllIdleZeroPassed)).Append('\n');
        sb.Append("- **Pixel Buffer & Image Cache Memory Budgets:** ").Append(FormatPass(report.AllMemoryBudgetsPassed)).Append('\n');
        sb.Append("- **1x Interactive p95 Frame-Time Goal (`*` rows):** ").Append(FormatPass(report.AllInteractive1xP95Passed)).Append('\n');

        return sb.ToString();
    }

    /// <summary>
    /// Serializes <paramref name="report"/> to deterministic JSON using NativeAOT source-generated metadata
    /// (zero runtime reflection; supports both <paramref name="indented"/> <c>true</c> and <c>false</c>).
    /// </summary>
    public static string ToJson(M14BenchmarkReport report, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(report);
        return indented
            ? JsonSerializer.Serialize(report, RaviaTestingJsonContext.Default.M14BenchmarkReport)
            : JsonSerializer.Serialize(report, RaviaTestingCompactJsonContext.Default.M14BenchmarkReport);
    }

    /// <summary>
    /// Deserializes an <see cref="M14BenchmarkReport"/> from JSON using NativeAOT source-generated metadata.
    /// </summary>
    public static M14BenchmarkReport FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, RaviaTestingJsonContext.Default.M14BenchmarkReport)
            ?? throw new JsonException("Deserialized M14BenchmarkReport was null.");
    }

    /// <summary>
    /// Saves paired <c>&lt;stem&gt;.md</c> and <c>&lt;stem&gt;.json</c> benchmark reports into
    /// <paramref name="directory"/> (creating the directory if needed).
    /// </summary>
    public static (string MarkdownPath, string JsonPath) SaveReportFiles(
        M14BenchmarkReport report,
        string directory,
        string stem,
        bool indentedJson = true)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stem);

        Directory.CreateDirectory(directory);
        string mdPath = Path.Combine(directory, stem + ".md");
        string jsonPath = Path.Combine(directory, stem + ".json");
        File.WriteAllText(mdPath, ToMarkdown(report));
        File.WriteAllText(jsonPath, ToJson(report, indentedJson));
        return (mdPath, jsonPath);
    }

    private static string FormatPass(bool passed) => passed ? "PASS" : "FAIL";
}
