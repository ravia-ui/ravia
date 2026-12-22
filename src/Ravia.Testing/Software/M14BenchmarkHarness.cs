using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Standard <c>M14</c> <c>SW3</c> benchmark workloads exercised against a mounted scene.
/// </summary>
public enum M14BenchmarkWorkloadKind
{
    /// <summary>Full dirty static form re-render (text, rounded cards, borders, clipped images).</summary>
    StaticForm = 0,

    /// <summary>Focused <c>&lt;TextInput&gt;</c> alternating UTF-8 text insertion and backspace deletion.</summary>
    InteractiveTyping = 1,

    /// <summary>1,000-row <c>&lt;Virtualize&gt;</c> scroll view alternating downward and upward wheel scrolling.</summary>
    VirtualizedScroll1000 = 2,
}

/// <summary>
/// Default <c>M14</c> <c>SW3</c> benchmark workload sets.
/// </summary>
public static class M14BenchmarkWorkload
{
    /// <summary>All three frozen <c>M14</c> <c>SW3</c> workloads.</summary>
    public static IReadOnlyList<M14BenchmarkWorkloadKind> Sw3DefaultWorkloads { get; } =
    [
        M14BenchmarkWorkloadKind.StaticForm,
        M14BenchmarkWorkloadKind.InteractiveTyping,
        M14BenchmarkWorkloadKind.VirtualizedScroll1000,
    ];
}

/// <summary>
/// Validated logical/physical resolution configuration for <see cref="M14BenchmarkHarness"/>.
/// </summary>
public readonly record struct M14BenchmarkResolution
{
    /// <summary>
    /// Frozen <c>M14</c> <c>SW3</c> 3-resolution matrix:
    /// <c>960x620@1x</c> (interactive FPS goal enforced), <c>1920x1240@2x</c> (Retina), and
    /// <c>3840x2160@1x</c> (4K memory budget stress check).
    /// </summary>
    public static IReadOnlyList<M14BenchmarkResolution> Sw3DefaultMatrix { get; } =
    [
        new("960x620@1x", 960f, 620f, 1f, EnforceInteractiveFpsGoal: true),
        new("1920x1240@2x", 960f, 620f, 2f, EnforceInteractiveFpsGoal: false),
        new("3840x2160@1x", 3840f, 2160f, 1f, EnforceInteractiveFpsGoal: false),
    ];

    /// <summary>Creates a validated <see cref="M14BenchmarkResolution"/>.</summary>
    /// <param name="Name">Human-readable resolution label (e.g., <c>"960x620@1x"</c>).</param>
    /// <param name="LogicalWidth">Logical viewport width in points (must be finite and positive).</param>
    /// <param name="LogicalHeight">Logical viewport height in points (must be finite and positive).</param>
    /// <param name="DpiScale">Display DPI scale factor (must be finite and positive).</param>
    /// <param name="EnforceInteractiveFpsGoal">True when <c>SW3</c>'s 1x interactive <c>p95 &lt;= 33.3 ms</c> goal applies to this resolution.</param>
    [JsonConstructor]
    public M14BenchmarkResolution(
        string Name,
        float LogicalWidth,
        float LogicalHeight,
        float DpiScale,
        bool EnforceInteractiveFpsGoal = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        if (!float.IsFinite(LogicalWidth) || LogicalWidth <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(LogicalWidth), "LogicalWidth must be finite and positive.");
        }

        if (!float.IsFinite(LogicalHeight) || LogicalHeight <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(LogicalHeight), "LogicalHeight must be finite and positive.");
        }

        if (!float.IsFinite(DpiScale) || DpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(DpiScale), "DpiScale must be finite and positive.");
        }

        ViewportMetrics metrics = ViewportMetrics.FromLogical(LogicalWidth, LogicalHeight, DpiScale);
        if (!CpuPixelBufferBounds.TryComputeBufferLength(
                metrics.PhysicalWidth,
                metrics.PhysicalHeight,
                out _,
                out _,
                out bool exceedsBudget))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LogicalWidth),
                exceedsBudget
                    ? $"Physical resolution {metrics.PhysicalWidth}x{metrics.PhysicalHeight} exceeds the 128 MiB single-buffer guardrail."
                    : $"Physical resolution {metrics.PhysicalWidth}x{metrics.PhysicalHeight} is out of valid bounds.");
        }

        this.Name = Name;
        this.LogicalWidth = LogicalWidth;
        this.LogicalHeight = LogicalHeight;
        this.DpiScale = DpiScale;
        this.EnforceInteractiveFpsGoal = EnforceInteractiveFpsGoal;
        PhysicalWidth = metrics.PhysicalWidth;
        PhysicalHeight = metrics.PhysicalHeight;
    }

    /// <summary>Human-readable resolution label.</summary>
    public string Name { get; }

    /// <summary>Logical viewport width in points.</summary>
    public float LogicalWidth { get; }

    /// <summary>Logical viewport height in points.</summary>
    public float LogicalHeight { get; }

    /// <summary>Display DPI scale factor.</summary>
    public float DpiScale { get; }

    /// <summary>True when <c>SW3</c>'s 1x interactive <c>p95</c> frame-time goal is enforced for this resolution.</summary>
    public bool EnforceInteractiveFpsGoal { get; }

    /// <summary>Derived physical framebuffer width in pixels.</summary>
    public uint PhysicalWidth { get; }

    /// <summary>Derived physical framebuffer height in pixels.</summary>
    public uint PhysicalHeight { get; }
}

/// <summary>
/// Scene <c>TestId</c> targets and interaction parameters used by <see cref="M14BenchmarkHarness"/>.
/// </summary>
/// <param name="TextInputTestId"><c>TestId</c> of the <c>&lt;TextInput&gt;</c> focused during <see cref="M14BenchmarkWorkloadKind.InteractiveTyping"/>.</param>
/// <param name="ScrollViewTestId"><c>TestId</c> of the <c>&lt;ScrollView&gt;</c> scrolled during <see cref="M14BenchmarkWorkloadKind.VirtualizedScroll1000"/>.</param>
/// <param name="TypingSampleText">Sample text pre-encoded to UTF-8 once before timing.</param>
/// <param name="ScrollStepPt">Wheel scroll delta in logical points per step.</param>
public sealed record M14BenchmarkTargets(
    string TextInputTestId = "m14-note-input",
    string ScrollViewTestId = "m14-virtual-scroll",
    string TypingSampleText = "ravia-m14-cpu-bench",
    float ScrollStepPt = 190f);

/// <summary>
/// Configuration for <see cref="M14BenchmarkHarness.RunAsync{TScene}"/> (<c>M14</c> <c>SW3</c>).
/// </summary>
public sealed class M14BenchmarkOptions
{
    /// <summary>Default <c>SW3</c> benchmark options (<see cref="RaviaRendererMode.SoftwareOnly"/>, 3×3 matrix).</summary>
    public static M14BenchmarkOptions Default { get; } = new();

    /// <summary>Human-readable suite label included in Markdown and JSON reports.</summary>
    public string SuiteLabel { get; init; } = "M14 SW3 Benchmark";

    /// <summary>Optional machine/runner label; defaults to OS description and architecture.</summary>
    public string? MachineLabel { get; init; }

    /// <summary>Requested renderer mode for benchmark hosts (default <see cref="RaviaRendererMode.SoftwareOnly"/>).</summary>
    public RaviaRendererMode RendererMode { get; init; } = RaviaRendererMode.SoftwareOnly;

    /// <summary>When <c>true</c> under <see cref="RaviaRendererMode.Auto"/>, prefers a system software GPU adapter first.</summary>
    public bool ForceSystemSoftwareAdapter { get; init; }

    /// <summary>Optional injectable <c>RAVIA_RENDERER</c> override string.</summary>
    public string? RendererEnvironmentOverride { get; init; }

    /// <summary>Optional CPU pixel producer factory (defaults to <see cref="RaviaSoftwareRenderer"/> when <c>null</c>).</summary>
    public Func<uint, uint, ICpuPixelProducer>? CpuPixelProducerFactory { get; init; }

    /// <summary>Resolutions to benchmark (defaults to <see cref="M14BenchmarkResolution.Sw3DefaultMatrix"/>).</summary>
    public IReadOnlyList<M14BenchmarkResolution> Resolutions { get; init; } = M14BenchmarkResolution.Sw3DefaultMatrix;

    /// <summary>Workloads to benchmark per resolution (defaults to <see cref="M14BenchmarkWorkload.Sw3DefaultWorkloads"/>).</summary>
    public IReadOnlyList<M14BenchmarkWorkloadKind> Workloads { get; init; } = M14BenchmarkWorkload.Sw3DefaultWorkloads;

    /// <summary>Scene interaction targets (<c>TestId</c>s and typing/scroll parameters).</summary>
    public M14BenchmarkTargets Targets { get; init; } = new();

    /// <summary>Number of unmeasured warmup frames before timing each workload (default <c>3</c>).</summary>
    public int WarmupFrames { get; init; } = 3;

    /// <summary>Number of measured frames per workload (default <c>20</c>).</summary>
    public int MeasuredFrames { get; init; } = 20;

    /// <summary>Number of fresh-host cold-start iterations per resolution (median reported; default <c>2</c>).</summary>
    public int ColdStartIterations { get; init; } = 2;

    /// <summary>Number of consecutive idle <see cref="FrameLoopController.StepIfDirty"/> checks (default <c>5</c>).</summary>
    public int IdleChecks { get; init; } = 5;

    /// <summary><c>SW3</c> interactive 1x <c>p95</c> frame-time goal in milliseconds (default <c>33.3 ms</c> = 30 fps).</summary>
    public double MaxP95MsAt1xGoal { get; init; } = 33.3;

    /// <summary><c>SW3</c> maximum active CPU pixel buffers allowed (default <c>2</c>).</summary>
    public int MaxActivePixelBuffersBudget { get; init; } = 2;

    /// <summary><c>SW3</c> maximum total CPU pixel buffer memory in MiB (default <c>64.0 MiB</c> at 4K).</summary>
    public double MaxPixelBuffersMiBBudget { get; init; } = 64.0;

    /// <summary><c>SW3</c> maximum bounded CPU image cache budget in MiB (default <c>48.0 MiB</c>).</summary>
    public double MaxCpuImageCacheMiBBudget { get; init; } = 48.0;

    /// <summary>When <c>true</c> (default), pins bundled <see cref="RaviaGoldenFont"/> for cross-platform metric parity.</summary>
    public bool UseDeterministicTestFont { get; init; } = true;
}

/// <summary>
/// Per-(resolution, workload) measurement entry recorded by <see cref="M14BenchmarkHarness"/>.
/// </summary>
/// <param name="Resolution">Measured resolution specification.</param>
/// <param name="Workload">Measured workload kind.</param>
/// <param name="ActiveBackend">Concrete backend that rendered the measured frames.</param>
/// <param name="WgpuInitialized">True when <c>wgpu</c> was initialized on the benchmark host.</param>
/// <param name="EnforceInteractiveFpsGoal">True when the 1x interactive <c>p95</c> FPS goal applies to this entry.</param>
/// <param name="ColdStartMs">Median cold-start duration in milliseconds from host creation through settled pixel capture.</param>
/// <param name="FrameTimeP50Ms">Median (<c>p50</c>) workload step frame time in milliseconds.</param>
/// <param name="FrameTimeP95Ms">95th-percentile (<c>p95</c>) workload step frame time in milliseconds.</param>
/// <param name="FrameTimeMaxMs">Maximum observed workload step frame time in milliseconds.</param>
/// <param name="ActivePixelBufferCount">Count of active CPU pixel buffers (<c>0</c> on GPU, <c>1..2</c> on CPU).</param>
/// <param name="EstimatedPixelBuffersBytes">Estimated active CPU pixel buffer footprint in bytes.</param>
/// <param name="CpuImageCacheResidentBytes">Resident CPU/GPU image cache bytes reported by the active renderer.</param>
/// <param name="ManagedHeapBytes">Approximate managed GC heap size in bytes.</param>
/// <param name="ProcessWorkingSetBytes">Process physical working set in bytes.</param>
/// <param name="IdleFrameSubmissions">Frames submitted during idle checks (must be <c>0</c>).</param>
/// <param name="SteadyStateRenderAllocBytes">Managed heap bytes allocated across steady-state dirty render frames (must be <c>0</c>).</param>
/// <param name="WorkloadStepAllocBytes">Managed heap bytes allocated across the timed workload interaction window (tracked separately from render GC).</param>
/// <param name="DrawCalls">Draw calls reported on the final rendered frame.</param>
/// <param name="InstanceCount">Primitive instances reported on the final rendered frame.</param>
/// <param name="NodeCount">Active arena node count.</param>
/// <param name="MeetsZeroGcBudget">True when <paramref name="SteadyStateRenderAllocBytes"/> is <c>0</c>.</param>
/// <param name="MeetsIdleBudget">True when <paramref name="IdleFrameSubmissions"/> is <c>0</c>.</param>
/// <param name="MeetsMemoryBudget">True when active buffer count, buffer bytes, and image cache bytes satisfy <c>SW3</c> budgets.</param>
/// <param name="MeetsInteractiveFpsGoal">True when <paramref name="EnforceInteractiveFpsGoal"/> is <c>false</c> or <paramref name="FrameTimeP95Ms"/> satisfies the 1x goal.</param>
public sealed record M14BenchmarkEntry(
    M14BenchmarkResolution Resolution,
    M14BenchmarkWorkloadKind Workload,
    RaviaRendererBackendKind ActiveBackend,
    bool WgpuInitialized,
    bool EnforceInteractiveFpsGoal,
    double ColdStartMs,
    double FrameTimeP50Ms,
    double FrameTimeP95Ms,
    double FrameTimeMaxMs,
    int ActivePixelBufferCount,
    ulong EstimatedPixelBuffersBytes,
    ulong CpuImageCacheResidentBytes,
    long ManagedHeapBytes,
    long ProcessWorkingSetBytes,
    int IdleFrameSubmissions,
    long SteadyStateRenderAllocBytes,
    long WorkloadStepAllocBytes,
    uint DrawCalls,
    uint InstanceCount,
    int NodeCount,
    bool MeetsZeroGcBudget,
    bool MeetsIdleBudget,
    bool MeetsMemoryBudget,
    bool MeetsInteractiveFpsGoal);

/// <summary>
/// Aggregate <c>M14</c> <c>SW3</c> benchmark report serializable via NativeAOT source-generated JSON
/// (<see cref="M14BenchmarkReportFormatter"/>).
/// </summary>
/// <param name="SuiteLabel">Human-readable suite label.</param>
/// <param name="MachineLabel">Machine/OS/architecture description.</param>
/// <param name="TimestampUtc">UTC timestamp when the benchmark completed.</param>
/// <param name="RendererMode">Requested renderer mode configured for the run.</param>
/// <param name="SoftwareCompiled">True when the active renderer reported compiled built-in software support.</param>
/// <param name="IncludesHeadlessReadbackCopy">
/// True when measured headless CPU frames include <c>TestFrameRenderer</c>'s straight-RGBA8 readback copy
/// (disclosed transparently alongside native presenter benchmarks).
/// </param>
/// <param name="Entries">Ordered benchmark measurement entries across all configured resolutions and workloads.</param>
/// <param name="AllZeroGcPassed">True when every entry allocated <c>0 B</c> in steady-state rendering.</param>
/// <param name="AllIdleZeroPassed">True when every entry submitted <c>0</c> idle frames.</param>
/// <param name="AllMemoryBudgetsPassed">True when every entry satisfied <c>SW3</c> pixel-buffer and image-cache budgets.</param>
/// <param name="AllInteractive1xP95Passed">True when every resolution with <c>EnforceInteractiveFpsGoal</c> satisfied the 1x <c>p95</c> goal.</param>
public sealed record M14BenchmarkReport(
    string SuiteLabel,
    string MachineLabel,
    DateTimeOffset TimestampUtc,
    RaviaRendererMode RendererMode,
    bool SoftwareCompiled,
    bool IncludesHeadlessReadbackCopy,
    IReadOnlyList<M14BenchmarkEntry> Entries,
    bool AllZeroGcPassed,
    bool AllIdleZeroPassed,
    bool AllMemoryBudgetsPassed,
    bool AllInteractive1xP95Passed);

/// <summary>
/// Automated <c>M14</c> <c>SW3</c> benchmark runner measuring cold start, <c>p50</c>/<c>p95</c>/<c>max</c> frame
/// times, pixel buffer &amp; image cache footprints, <c>0</c> idle submissions, and <c>0 B</c> steady-state render GC
/// across any mounted <see cref="RaviaComponent"/> scene.
/// </summary>
public static class M14BenchmarkHarness
{
    /// <summary>
    /// Executes the configured <c>SW3</c> benchmark matrix against fresh instances created by
    /// <paramref name="sceneFactory"/>.
    /// </summary>
    public static async Task<M14BenchmarkReport> RunAsync<TScene>(
        Func<TScene> sceneFactory,
        M14BenchmarkOptions? options = null,
        CancellationToken ct = default)
        where TScene : RaviaComponent
    {
        ArgumentNullException.ThrowIfNull(sceneFactory);
        M14BenchmarkOptions opts = options ?? M14BenchmarkOptions.Default;
        ValidateOptions(opts);

        ulong cacheBudgetBytes = (ulong)Math.Round(opts.MaxCpuImageCacheMiBBudget * 1024.0 * 1024.0);
        ulong maxBuffersBudgetBytes = (ulong)Math.Round(opts.MaxPixelBuffersMiBBudget * 1024.0 * 1024.0);
        string machineLabel = string.IsNullOrWhiteSpace(opts.MachineLabel)
            ? $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.ProcessArchitecture})"
            : opts.MachineLabel.Trim();

        string sampleText = string.IsNullOrEmpty(opts.Targets.TypingSampleText) ? "a" : opts.Targets.TypingSampleText;
        byte[] typingUtf8 = Encoding.UTF8.GetBytes(sampleText);
        (int Start, int Length)[] runeSlices = BuildUtf8RuneSlices(typingUtf8);
        float scrollStep = float.IsFinite(opts.Targets.ScrollStepPt) && opts.Targets.ScrollStepPt > 1f
            ? opts.Targets.ScrollStepPt
            : 190f;

        var entries = new List<M14BenchmarkEntry>(opts.Resolutions.Count * opts.Workloads.Count);
        bool softwareCompiled = false;
        bool includesHeadlessReadbackCopy = false;

        for (int r = 0; r < opts.Resolutions.Count; r++)
        {
            ct.ThrowIfCancellationRequested();
            M14BenchmarkResolution res = opts.Resolutions[r];

            var hostOptions = new RaviaTestHostOptions
            {
                LogicalWidth = res.LogicalWidth,
                LogicalHeight = res.LogicalHeight,
                DpiScale = res.DpiScale,
                EnableGpuRendering = true,
                RendererMode = opts.RendererMode,
                ForceSystemSoftwareAdapter = opts.ForceSystemSoftwareAdapter,
                RendererEnvironmentOverride = opts.RendererEnvironmentOverride,
                CpuPixelProducerFactory = opts.CpuPixelProducerFactory,
                MaxImageCacheBytes = cacheBudgetBytes,
                UseDeterministicTestFont = opts.UseDeterministicTestFont,
            };

            double coldStartMs = await MeasureColdStartMedianMsAsync(
                sceneFactory,
                hostOptions,
                opts.ColdStartIterations,
                ct).ConfigureAwait(false);

            for (int w = 0; w < opts.Workloads.Count; w++)
            {
                ct.ThrowIfCancellationRequested();
                M14BenchmarkWorkloadKind workload = opts.Workloads[w];

                using RaviaTestHost<BenchmarkViewportRoot<TScene>> host = RaviaTestHost.Create(
                    new BenchmarkViewportRoot<TScene>(sceneFactory()),
                    hostOptions);
                _ = host.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);

                RaviaRendererInfo info = host.RendererInfo;
                if (info.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu && host.ActivePixelBufferCount < 1)
                {
                    throw new RaviaAssertionException(
                        $"CPU benchmark for {res.Name}/{workload} ran without an active CPU pixel buffer (ActivePixelBufferCount=0).");
                }

                softwareCompiled |= info.SoftwareCompiled;
                includesHeadlessReadbackCopy |= info.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu;

                float scrollX = res.LogicalWidth * 0.5f;
                float scrollY = res.LogicalHeight * 0.5f;
                if (workload == M14BenchmarkWorkloadKind.InteractiveTyping)
                {
                    await host.TapAsync(UiTarget.ByKey(opts.Targets.TextInputTestId), ct: ct).ConfigureAwait(false);
                    _ = host.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
                }
                else if (workload == M14BenchmarkWorkloadKind.VirtualizedScroll1000)
                {
                    UiElementRef? scrollEl = await host.FindByKeyAsync(opts.Targets.ScrollViewTestId, ct).ConfigureAwait(false);
                    if (scrollEl is null)
                    {
                        throw new RaviaAssertionException(
                            $"ScrollView target TestId='{opts.Targets.ScrollViewTestId}' was not found for {res.Name}/{workload}.");
                    }

                    scrollX = scrollEl.ClippedBounds.CenterX;
                    scrollY = scrollEl.ClippedBounds.CenterY;
                }

                for (int i = 0; i < opts.WarmupFrames; i++)
                {
                    _ = ExecuteWorkloadStep(host, workload, i, typingUtf8, runeSlices, scrollX, scrollY, scrollStep);
                }

                double[] samples = new double[opts.MeasuredFrames];
                long allocBeforeWorkload = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < opts.MeasuredFrames; i++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    _ = ExecuteWorkloadStep(host, workload, i, typingUtf8, runeSlices, scrollX, scrollY, scrollStep);
                    samples[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                }

                long workloadStepAllocBytes = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - allocBeforeWorkload);

                _ = host.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
                long steadyStateRenderAllocBytes = MeasureSteadyStateRenderAllocBytes(
                    host,
                    opts.WarmupFrames,
                    opts.MeasuredFrames);

                _ = host.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
                int beforeIdle = host.Controller.TotalPresentedFrames;
                for (int i = 0; i < opts.IdleChecks; i++)
                {
                    _ = host.Controller.StepIfDirty();
                }

                int idleSubmissions = host.Controller.TotalPresentedFrames - beforeIdle;

                Array.Sort(samples);
                double p50 = SanitizeFinite(ComputePercentile(samples, 0.50));
                double p95 = SanitizeFinite(ComputePercentile(samples, 0.95));
                double max = SanitizeFinite(samples[^1]);

                int activeBuffers = host.ActivePixelBufferCount;
                ulong singleBufferBytes = (ulong)res.PhysicalWidth * res.PhysicalHeight * 4UL;
                ulong estimatedBuffersBytes = (ulong)activeBuffers * singleBufferBytes;
                ulong cacheResidentBytes = host.TryGetImageCacheStats(out RaviaImageCacheStats cacheStats)
                    ? cacheStats.ResidentBytes
                    : 0UL;
                FrameMetricsSnapshot metrics = host.GetFrameMetrics();

                bool meetsZeroGc = steadyStateRenderAllocBytes == 0L;
                bool meetsIdle = idleSubmissions == 0;
                bool meetsMemory =
                    activeBuffers <= opts.MaxActivePixelBuffersBudget &&
                    estimatedBuffersBytes <= maxBuffersBudgetBytes &&
                    cacheResidentBytes <= cacheBudgetBytes;
                bool meetsFps = !res.EnforceInteractiveFpsGoal || p95 <= opts.MaxP95MsAt1xGoal;

                entries.Add(new M14BenchmarkEntry(
                    Resolution: res,
                    Workload: workload,
                    ActiveBackend: info.ActiveBackend,
                    WgpuInitialized: info.WgpuInitialized,
                    EnforceInteractiveFpsGoal: res.EnforceInteractiveFpsGoal,
                    ColdStartMs: SanitizeFinite(coldStartMs),
                    FrameTimeP50Ms: p50,
                    FrameTimeP95Ms: p95,
                    FrameTimeMaxMs: max,
                    ActivePixelBufferCount: activeBuffers,
                    EstimatedPixelBuffersBytes: estimatedBuffersBytes,
                    CpuImageCacheResidentBytes: cacheResidentBytes,
                    ManagedHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
                    ProcessWorkingSetBytes: Environment.WorkingSet,
                    IdleFrameSubmissions: idleSubmissions,
                    SteadyStateRenderAllocBytes: steadyStateRenderAllocBytes,
                    WorkloadStepAllocBytes: workloadStepAllocBytes,
                    DrawCalls: metrics.DrawCalls,
                    InstanceCount: metrics.InstanceCount,
                    NodeCount: metrics.NodeCount,
                    MeetsZeroGcBudget: meetsZeroGc,
                    MeetsIdleBudget: meetsIdle,
                    MeetsMemoryBudget: meetsMemory,
                    MeetsInteractiveFpsGoal: meetsFps));
            }
        }

        bool allZeroGc = true;
        bool allIdle = true;
        bool allMemory = true;
        bool allFps = true;
        for (int i = 0; i < entries.Count; i++)
        {
            M14BenchmarkEntry e = entries[i];
            allZeroGc &= e.MeetsZeroGcBudget;
            allIdle &= e.MeetsIdleBudget;
            allMemory &= e.MeetsMemoryBudget;
            allFps &= e.MeetsInteractiveFpsGoal;
        }

        return new M14BenchmarkReport(
            SuiteLabel: opts.SuiteLabel,
            MachineLabel: machineLabel,
            TimestampUtc: DateTimeOffset.UtcNow,
            RendererMode: opts.RendererMode,
            SoftwareCompiled: softwareCompiled,
            IncludesHeadlessReadbackCopy: includesHeadlessReadbackCopy,
            Entries: entries,
            AllZeroGcPassed: allZeroGc,
            AllIdleZeroPassed: allIdle,
            AllMemoryBudgetsPassed: allMemory,
            AllInteractive1xP95Passed: allFps);
    }

    private static void ValidateOptions(M14BenchmarkOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts.Resolutions);
        ArgumentNullException.ThrowIfNull(opts.Workloads);
        ArgumentNullException.ThrowIfNull(opts.Targets);
        if (opts.Resolutions.Count == 0)
        {
            throw new ArgumentException("At least one benchmark resolution is required.", nameof(opts));
        }

        if (opts.Workloads.Count == 0)
        {
            throw new ArgumentException("At least one benchmark workload is required.", nameof(opts));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(opts.WarmupFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(opts.MeasuredFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(opts.ColdStartIterations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(opts.IdleChecks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(opts.MaxActivePixelBuffersBudget);
        if (!double.IsFinite(opts.MaxP95MsAt1xGoal) || opts.MaxP95MsAt1xGoal <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(opts), "MaxP95MsAt1xGoal must be finite and positive.");
        }

        if (!double.IsFinite(opts.MaxPixelBuffersMiBBudget) || opts.MaxPixelBuffersMiBBudget <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(opts), "MaxPixelBuffersMiBBudget must be finite and positive.");
        }

        if (!double.IsFinite(opts.MaxCpuImageCacheMiBBudget) || opts.MaxCpuImageCacheMiBBudget <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(opts), "MaxCpuImageCacheMiBBudget must be finite and positive.");
        }
    }

    private static async Task<double> MeasureColdStartMedianMsAsync<TScene>(
        Func<TScene> sceneFactory,
        RaviaTestHostOptions hostOptions,
        int iterations,
        CancellationToken ct)
        where TScene : RaviaComponent
    {
        double[] coldSamples = new double[iterations];
        for (int i = 0; i < iterations; i++)
        {
            ct.ThrowIfCancellationRequested();
            long start = Stopwatch.GetTimestamp();
            using (RaviaTestHost<BenchmarkViewportRoot<TScene>> coldHost = RaviaTestHost.Create(
                       new BenchmarkViewportRoot<TScene>(sceneFactory()),
                       hostOptions))
            {
                _ = coldHost.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
                _ = await coldHost.CaptureScreenshotAsync(ct).ConfigureAwait(false);
            }

            coldSamples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(coldSamples);
        return ComputePercentile(coldSamples, 0.50);
    }

    private static FrameStepResult ExecuteWorkloadStep(
        RaviaTestHost host,
        M14BenchmarkWorkloadKind workload,
        int stepIndex,
        byte[] typingUtf8,
        (int Start, int Length)[] runeSlices,
        float scrollX,
        float scrollY,
        float scrollStep)
    {
        switch (workload)
        {
            case M14BenchmarkWorkloadKind.StaticForm:
                return host.StepDirtyFrameSync();

            case M14BenchmarkWorkloadKind.InteractiveTyping:
                if ((stepIndex & 1) == 0)
                {
                    (int start, int length) = runeSlices[(stepIndex >> 1) % runeSlices.Length];
                    return host.DispatchTextInputUtf8Sync(typingUtf8.AsSpan(start, length));
                }

                return host.DispatchKeyDownSync(KeyCode.Backspace);

            case M14BenchmarkWorkloadKind.VirtualizedScroll1000:
                float deltaY = ((stepIndex / 4) & 1) == 0 ? -scrollStep : scrollStep;
                return host.DispatchWheelScrollSync(scrollX, scrollY, deltaY);

            default:
                return host.StepDirtyFrameSync();
        }
    }

    private static long MeasureSteadyStateRenderAllocBytes(
        RaviaTestHost host,
        int warmupFrames,
        int measuredFrames)
    {
        for (int i = 0; i < warmupFrames; i++)
        {
            _ = host.StepDirtyFrameSync();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measuredFrames; i++)
        {
            _ = host.StepDirtyFrameSync();
        }

        long delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        if (delta > 0L && warmupFrames > 0)
        {
            // Allow one Tier-0 -> Tier-1 Dynamic PGO settle retry (matching ZeroGcAssert).
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < measuredFrames; i++)
            {
                _ = host.StepDirtyFrameSync();
            }

            delta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return delta;
    }

    private static (int Start, int Length)[] BuildUtf8RuneSlices(byte[] utf8)
    {
        var slices = new List<(int Start, int Length)>(Math.Max(1, utf8.Length));
        int i = 0;
        while (i < utf8.Length)
        {
            byte lead = utf8[i];
            int len = lead < 0x80 ? 1
                : (lead & 0xE0) == 0xC0 ? 2
                : (lead & 0xF0) == 0xE0 ? 3
                : 4;
            if (i + len > utf8.Length)
            {
                len = utf8.Length - i;
            }

            slices.Add((i, len));
            i += len;
        }

        return slices.Count > 0 ? [.. slices] : [(0, 1)];
    }

    private static double ComputePercentile(double[] sortedSamples, double percentile)
    {
        int n = sortedSamples.Length;
        if (n == 0)
        {
            return 0.0;
        }

        int rankIndex = Math.Clamp((int)Math.Ceiling(percentile * n) - 1, 0, n - 1);
        return sortedSamples[rankIndex];
    }

    private static double SanitizeFinite(double value) => double.IsFinite(value) ? value : 0.0;

    /// <summary>
    /// Full-viewport flex column root wrapper ensuring <c>flex-1</c> child scenes (such as
    /// <c>M14SharedFormScene</c>) receive explicit viewport height during standalone benchmarks (0 B steady-state GC).
    /// </summary>
    private sealed class BenchmarkViewportRoot<TScene>(TScene child) : RaviaComponent
        where TScene : RaviaComponent
    {
        private readonly TScene _child = child;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 2u, out TScene? mounted, out ComponentId childId))
            {
                mounted = _child;
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 2u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseCol();
        }
    }
}
