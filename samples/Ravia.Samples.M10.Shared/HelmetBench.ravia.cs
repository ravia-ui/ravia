using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using Timer = System.Threading.Timer;
using Vector2 = Ravia.Three.Vector2;

namespace Ravia.Samples.M10.Shared;

/// <summary>Reads the process memory ledger into <paramref name="sample"/> (Apple: <c>TASK_VM_INFO</c> and the
/// malloc zones; Android: <c>/proc/self</c>); supplied by the app head. Returns <see langword="false"/> when the footprint could not be read.
/// Must not allocate.</summary>
public delegate bool MemoryProbe(ref MemorySample sample);

/// <summary>One process memory reading for the route-33 ledger (bytes; 0 when the platform lacks the field).</summary>
public struct MemorySample
{
    /// <summary><c>phys_footprint</c>.</summary>
    public ulong Footprint;

    /// <summary><c>ledger_phys_footprint_peak</c> (lifetime peak).</summary>
    public ulong Peak;

    /// <summary><c>internal</c> (anonymous resident memory).</summary>
    public ulong Internal;

    /// <summary><c>compressed</c>.</summary>
    public ulong Compressed;

    /// <summary><c>ledger_purgeable_nonvolatile</c>.</summary>
    public ulong PurgeableNonvolatile;

    /// <summary><c>ledger_tag_graphics_footprint</c> (IOAccelerator / Metal memory charged to the footprint).</summary>
    public ulong Graphics;

    /// <summary><c>ledger_tag_graphics_footprint_compressed</c>.</summary>
    public ulong GraphicsCompressed;

    /// <summary><c>ledger_tag_media_footprint</c>.</summary>
    public ulong Media;

    /// <summary>Bytes in use in all malloc zones (<c>malloc_zone_statistics(NULL)</c>).</summary>
    public ulong MallocInUse;

    /// <summary><c>MTLDevice.currentAllocatedSize</c> (every resource of the shared device).</summary>
    public ulong Device;

    /// <summary>Why this reading cannot count towards the gate, or <see langword="null"/> when it can.</summary>
    public readonly string? Problem => Footprint == 0 ? "footprint is 0"
        : Peak < Footprint ? "lifetime peak is below the footprint"
        : null;
}

/// <summary>
/// Route 33 (plan m10c §8 / F3a-3 §11): the scripted SciFiHelmet + HDR memory run for physical devices. Phases:
/// empty baseline, cold load of the ASTC model with the studio HDR as background and environment, warm,
/// an orbit with the frame loop running, a Demand pause that must draw nothing, purge and recover, and unmount. A
/// 1 Hz sampler on a timer thread (off the frame path, into preallocated rows) records the footprint, its lifetime
/// peak, the managed heap and the renderer counters; the CSV is written to the app's Documents folder at the end.
/// A run with any unreadable or implausible reading ends as <c>invalid</c> instead of reporting a maximum. The sampler
/// itself allocates managed memory (<see cref="GC.GetGCMemoryInfo()"/>), so this route is no 0 B evidence.
/// </summary>
public partial class HelmetBench
{
    private const int MaxRows = 8192;
    private static readonly string[] PhaseNames = ["baseline", "load", "warm", "orbit", "pause", "purge", "unmount", "remount", "unmount2", "done"];
    private static readonly string[] MarkerNames = ["", "created", "first-frame", "hdr-decoded", "gltf-loaded", "added",
        "load-settled", "purge-start", "purge-settled", "unmount-start", "unmounted", "gc", "remount-first-frame", "unmounted2", "gc2", "environment-settled"];

    /// <summary>Reads the process footprint; without one (<see langword="null"/>) the run ends as invalid.</summary>
    public static MemoryProbe? Probe { get; set; }

    /// <summary>What <see cref="MemorySample.Footprint"/> and <see cref="MemorySample.Peak"/> hold on this platform, for the CSV
    /// header and the status line. On Android neither is the gate value (graphics memory is not in <c>/proc/self</c>).</summary>
    public static (string Footprint, string Peak) Fields { get; set; } = ("phys_footprint", "lifetime peak");

    /// <summary>Where the CSV goes, or <see langword="null"/> for the app's Documents folder.</summary>
    public static string? ResultFolder { get; set; }

    /// <summary>The GPU name the head reports (Metal device name).</summary>
    public static string Gpu { get; set; } = "unknown";

    /// <summary>Sampling period in milliseconds (<c>RAVIA_BENCH_PERIOD_MS</c>, default 1000; Phase 0 attribution uses 250).</summary>
    public static int PeriodMs { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("RAVIA_BENCH_PERIOD_MS"), out int ms) && ms > 0 ? ms : 1000;

    /// <summary>Loads the HDR environment alone first (<c>RAVIA_BENCH_SPLIT=1</c>, Phase 0 attribution).</summary>
    private static bool Split => Environment.GetEnvironmentVariable("RAVIA_BENCH_SPLIT") == "1";

    /// <summary>Phase length multiplier (tests shorten the run).</summary>
    public static double TimeScale { get; set; } = 1;

    /// <summary>The written CSV path once the run finished.</summary>
    public string? ResultPath { get; private set; }

    /// <summary>The gate value in bytes: the kernel's lifetime peak, which also covers app launch and anything between
    /// two samples (never below <see cref="MaxSampled"/>).</summary>
    public ulong MaxFootprint { get; private set; }

    /// <summary>The largest footprint seen by a sample, in bytes.</summary>
    public ulong MaxSampled { get; private set; }

    /// <summary>Why the finished run does not count, or <see langword="null"/>.</summary>
    public string? Invalid { get; private set; }

    private readonly Row[] _rows = new Row[MaxRows];
    private readonly long _startTicks = Environment.TickCount64;
    private readonly long _startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private int _count;
    private volatile int _phase;
    private volatile int _marker;
    private bool _sawFrame;
    private volatile RendererInfo? _info;
    private Timer? _sampler;
    private ThreeState? _state;
    private Texture? _studio;
    private GltfAsset? _helmet;
    private LoadingManager? _manager;
    private bool _mounted = true;
    private bool _orbiting;
    private bool _started;
    private float _angle;
    private long _pausedFrames = -1;
    private string _status = "Waiting for the canvas…";
    private string _environment = string.Empty;

    private FrameLoop Loop => _orbiting ? FrameLoop.Always : FrameLoop.Demand;

    private SceneBackground? Sky => _studio is { } studio ? (SceneBackground?)studio : null;

    private record struct Row(double Seconds, int Phase, int Marker, bool Read, MemorySample Memory, long Heap, long Committed,
        long Frame, long TextureBytes, long WorkBytes, long TargetBytes, long Textures);

    private void Created(ThreeState state)
    {
        _state = state;
        _info = state.Renderer.Info;
        _sawFrame = false;
        Mark(1);
        if (_started) return;
        _started = true;
        _sampler = new Timer(static s => ((HelmetBench)s!).Sample(), this, 0, Period(PeriodMs));
        RunAsync(RunBenchAsync);
    }

    /// <summary>Records a marker row now (allocation-free; also called from the frame callback).</summary>
    private void Mark(int marker)
    {
        _marker = marker;
        Sample();
        _marker = 0;
    }

    private static int Period(double ms) => Math.Max(1, (int)(ms * TimeScale));

    private void Sample()
    {
        int index = Interlocked.Increment(ref _count) - 1;
        if (index >= MaxRows) return;
        MemorySample memory = default;
        bool read = Probe?.Invoke(ref memory) ?? false;
        RendererInfo? info = _info;
        GCMemoryInfo gc = GC.GetGCMemoryInfo();
        _rows[index] = new Row((Environment.TickCount64 - _startTicks) / 1000.0, _phase, _marker, read, memory,
            GC.GetTotalMemory(false), gc.TotalCommittedBytes, info?.Frame ?? 0,
            info?.Memory.TextureBytes ?? 0, info?.Memory.TextureWorkBytes ?? 0, info?.Render.TargetBytes ?? 0,
            info?.Memory.Textures ?? 0);
    }

    private Task Wait(double seconds) => Task.Delay(Period(seconds * 1000));

    private void Enter(int phase, string status)
    {
        _phase = phase;
        Sample();
        _status = $"{PhaseNames[phase]} · {status}";
        StateHasChanged();
    }

    private async Task RunBenchAsync()
    {
        try
        {
            await RunPhasesAsync();
        }
        finally
        {
            // Also after a failure or an early end: no row is written and nothing is loaded any more.
            StopSampler();
            _manager?.Dispose();
            _manager = null;
        }
    }

    private async Task RunPhasesAsync()
    {
        Enter(0, "empty canvas");
        await Wait(10);
        if (IsUnmounted || _state is not { IsDisposed: false } state) return;

        Enter(1, "loading SciFiHelmet + studio HDR");
        _studio = new HDRLoader().Load(ImageSource.FromEmbedded(typeof(Environments).Assembly, "Assets/studio.hdr"));
        _studio.Mapping = ThreeConstants.EquirectangularReflectionMapping;
        Mark(3);
        if (Split)
        {
            // Attribution only: draw the environment alone first, so its prefilter cost separates from the model's.
            StateHasChanged();
            state.Invalidate();
            await Wait(5);
            Mark(15);
        }

        _manager = new LoadingManager(state, CancellationToken.None);
        try
        {
            var gltf = new GLTFLoader(SciFiHelmet.Open, _manager).SetKTX2Loader(new KTX2Loader(SciFiHelmet.Open, _manager));
            gltf.DetectSupport(state.Renderer);
            _helmet = await gltf.LoadAsync(SciFiHelmet.Uri);
        }
        catch (GltfLoadException e)
        {
            _status = $"Load failed · {e.Code} {e.Pointer}";
            StateHasChanged();
            return;
        }

        Mark(4);
        if (IsUnmounted || state.IsDisposed) return;
        state.Scene.Add(_helmet.Scene);
        state.Invalidate();
        StateHasChanged();
        Mark(5);
        await Wait(3);
        Mark(6);
        Vector2 size = default;
        state.Renderer.GetDrawingBufferSize(ref size);
        _environment = string.Create(CultureInfo.InvariantCulture,
            $"dpr={state.Renderer.Info.Render.PixelRatio};msaa={state.Renderer.Info.Render.SampleCount};drawable={size.X}x{size.Y};logical={state.Size.X}x{state.Size.Y}");

        Enter(2, "warm");
        await Wait(30);

        Enter(3, "orbit");
        _orbiting = true;
        StateHasChanged();
        await Wait(60);
        _orbiting = false;
        StateHasChanged();
        await Wait(1);

        Enter(4, "paused (Demand)");
        long before = state.Renderer.Info.Frame;
        await Wait(10);
        _pausedFrames = state.Renderer.Info.Frame - before;

        Enter(5, "purge and recover");
        Mark(7);
        state.Renderer.PurgeTextures();
        state.Invalidate();
        await Wait(15);
        Mark(8);

        Enter(6, "unmount");
        Mark(9);
        if (_helmet is { } helmet)
        {
            state.Scene.Remove(helmet.Scene);
            helmet.Dispose();
            _helmet = null;
        }

        _manager?.Dispose();
        _manager = null;
        _info = null;
        _mounted = false;
        StateHasChanged();
        await Wait(10);
        Mark(10);
        Collect();
        await Wait(2);
        Mark(11);

        // Second mount/unmount cycle (plan Phase 0 Q-E): an empty canvas again, then the no-canvas baseline; a residual
        // that grows across cycles is a leak, a flat one is retention.
        Enter(7, "remount (empty canvas)");
        _studio?.Dispose();
        _studio = null;
        _mounted = true;
        StateHasChanged();
        await Wait(10);
        Enter(8, "unmount again");
        _info = null;
        _mounted = false;
        StateHasChanged();
        await Wait(10);
        Mark(13);
        Collect();
        await Wait(2);
        Mark(14);

        _phase = 9;
        Sample();
        StopSampler();
        Finish();
    }

    /// <summary>Stops the timer and waits for a callback already running, so no row is still being written.</summary>
    private void StopSampler()
    {
        if (_sampler is not { } sampler) return;
        _sampler = null;
        using var stopped = new ManualResetEvent(false);
        if (sampler.Dispose(stopped)) stopped.WaitOne();
    }

    /// <summary>Full blocking collection for attribution only (the bench, never product code).</summary>
    private static void Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    private void Orbit(FrameState s)
    {
        if (!_sawFrame)
        {
            _sawFrame = true;
            Mark(_phase == 7 ? 12 : 2);
        }

        if (!_orbiting) return;
        _angle += s.Delta * 0.6f;
        s.State.Camera.Position.Set(MathF.Sin(_angle) * 3.2f, 0.4f, MathF.Cos(_angle) * 3.2f);
        s.State.Camera.LookAt(0, 0, 0);
    }

    private void Finish()
    {
        int rows = Math.Min(_count, MaxRows);
        ulong sampled = 0, peak = 0;
        string? invalid = Probe is null ? "no memory probe" : _count > MaxRows ? "more samples than rows" : null;
        for (int i = 0; i < rows; i++)
        {
            Row r = _rows[i];
            sampled = Math.Max(sampled, r.Memory.Footprint);
            peak = Math.Max(peak, Math.Max(r.Memory.Footprint, r.Memory.Peak));
            if (invalid is null && (r.Read ? r.Memory.Problem : "memory could not be read") is { } problem)
                invalid = string.Create(CultureInfo.InvariantCulture, $"{problem} at {r.Seconds:0.000} s");
        }

        string? commit = Environment.GetEnvironmentVariable("RAVIA_BENCH_COMMIT");
        if (string.IsNullOrWhiteSpace(commit)) commit = null;
        var csv = new StringBuilder();
        csv.Append("# result=").Append(invalid is null ? "valid" : "invalid: " + invalid)
            .Append(";commit=").Append(commit ?? "UNKNOWN (set RAVIA_BENCH_COMMIT)")
            .Append(";os=").Append(RuntimeInformation.OSDescription).Append(";gpu=").Append(Gpu)
            .Append(';').Append(_environment).Append(";pausedFrames=").Append(_pausedFrames)
            .Append(";startUnixMs=").Append(_startUnixMs).Append(";footprint=").Append(Fields.Footprint).Append(";peak=").Append(Fields.Peak)
            .Append(";fixture=").Append(SciFiHelmet.File).Append(";sha256=").Append(Hash()).Append('\n');
        csv.Append("seconds,phase,marker,footprint,peak,internal,compressed,purgeableNonvolatile,graphics,graphicsCompressed,media,mallocInUse,heap,committed,device,frame,textureBytes,workBytes,targetBytes,textures\n");
        for (int i = 0; i < rows; i++)
        {
            Row r = _rows[i];
            MemorySample m = r.Memory;
            csv.Append(CultureInfo.InvariantCulture, $"{r.Seconds:0.000},{PhaseNames[r.Phase]},{MarkerNames[r.Marker]},{m.Footprint},{m.Peak},{m.Internal},{m.Compressed},{m.PurgeableNonvolatile},{m.Graphics},{m.GraphicsCompressed},{m.Media},{m.MallocInUse},{r.Heap},{r.Committed},{m.Device},{r.Frame},{r.TextureBytes},{r.WorkBytes},{r.TargetBytes},{r.Textures}\n");
        }

        MaxFootprint = peak;
        MaxSampled = sampled;
        Invalid = invalid;
        string run = Environment.GetEnvironmentVariable("RAVIA_BENCH_RUN") ?? "0";
        string folder = ResultFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (folder.Length == 0) folder = Path.GetTempPath();
        Directory.CreateDirectory(folder);
        ResultPath = Path.Combine(folder, $"helmet-bench-{run}.csv");
        File.WriteAllText(ResultPath, csv.ToString());
        _status = string.Create(CultureInfo.InvariantCulture,
            $"{(invalid is null ? "done" : $"invalid · {invalid}")} · {Fields.Peak} {peak / 1048576.0:0.0} MiB · max sampled {sampled / 1048576.0:0.0} MiB · commit {commit ?? "UNKNOWN"} · paused frames {_pausedFrames} · {ResultPath}");
        Console.WriteLine($"RAVIA_BENCH {_status}");
        StateHasChanged();
    }

    private static string Hash()
    {
        using FileStream stream = File.OpenRead(SciFiHelmet.Locate());
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        StopSampler();
        _helmet?.Dispose();
        _helmet = null;
        _manager?.Dispose();
        _studio?.Dispose();
        base.OnUnmount();
    }
}
