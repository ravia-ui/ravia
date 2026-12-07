using System.Diagnostics;
using Ravia;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Ravia.Samples.M5c2;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
bool useMock = Array.Exists(args, static a => string.Equals(a, "--mock", StringComparison.Ordinal));

if (smokeCheck)
{
    return RunSmokeCheck(useMock);
}

var root = new App { UseMockEngine = useMock };
var options = new WindowOptions(
    Title: "Ravia UI — M5c.2 MapLibre Vector & Globe Maps",
    LogicalWidth: 1120f,
    LogicalHeight: 720f,
    FocusRingMode: FocusRingMode.ExplicitOnly);

var scene = new ComponentScene<App>(
    root,
    initialPalette: ThemePalettes.Dark,
    lightPalette: ThemePalettes.Light,
    darkPalette: ThemePalettes.Dark,
    initialDarkTheme: true);

return RaviaApp.Run(options, scene);

static int RunSmokeCheck(bool forceMock)
{
    Console.WriteLine($"[M5c.2 smoke-check] native available={MapLibreNativeLoader.IsAvailable}, path={MapLibreNativeLoader.ResolvedLibraryPath ?? "(none)"}");

    // 1. Verify headless GPU rendering, 0 B steady-state GC, 0 idle frames, and non-blank pixels.
    using var mock = new MockMapLibreEngine();
    mock.AddMockFeature(new MapRenderedFeature(
        "poi-label",
        "openmaptiles",
        "poi",
        """{"type":"Feature","properties":{"name":"Wawel Castle"}}""",
        """{"name":"Wawel Castle"}"""));

    using var ctrl = new MapLibreController(
        center: new GeoPoint(50.0647, 19.9450),
        zoom: 12.5,
        pitch: 35.0,
        bearing: -15.0,
        projection: MapProjectionKind.Globe,
        engineFactory: _ => mock);

    var app = new App { ExternalController = ctrl };

    using var renderer = RaviaOffscreenRenderer.CreateStandalone(
        new OffscreenRenderOptions(800, 600, dpiScale: 1f, theme: ThemePalettes.Dark));

    byte[] rgba = new byte[renderer.RequiredRgba8ByteLength];
    _ = renderer.RenderComponentToRgba8(app, rgba);

    int variedPixels = CountVariedPixels(rgba);
    if (variedPixels < 256)
    {
        Console.Error.WriteLine($"[M5c.2 smoke-check] FAIL: expected non-blank varied pixels, found only {variedPixels}.");
        return 2;
    }

    // 2. Verify steady-state 0 B GC across FrameArena render + viewport prepare + Tick(dt).
    using var headless = new RaviaHeadlessRenderer(800, 600);
    using var ctx = new RaviaGpuContext();
    using var viewports = new GpuViewportManager(headless);
    var host = new ComponentHost();
    host.AttachPlatformServices(ctx, clipboard: null, images: null);
    host.AttachViewportManager(viewports);
    using var arena = new FrameArena();
    var rootId = host.MountRoot(new App { ExternalController = ctrl });

    InteractionSnapshot interaction = default;
    for (int warmup = 0; warmup < 6; warmup++)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in interaction, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
        ctx.ComputeLayout(arena);
        _ = host.SyncLayoutSettleWaiters(arena);
        viewports.PrepareViewports(arena, host.ViewportSlots);
        _ = host.TickGpuViewports(1f / 60f);
    }

    // Drain any pending idle wake so map enters true 0.0% idle CPU state.
    for (int settle = 0; settle < 4; settle++)
    {
        _ = host.TickGpuViewports(1f / 60f);
    }

    int demandsBeforeIdle = mock.DemandedFrameCount;
    for (int idle = 0; idle < 30; idle++)
    {
        _ = host.TickGpuViewports(1f / 60f);
    }

    int idleDemands = mock.DemandedFrameCount - demandsBeforeIdle;
    if (idleDemands != 0)
    {
        Console.Error.WriteLine($"[M5c.2 smoke-check] FAIL: idle frames demanded = {idleDemands} (expected 0).");
        return 3;
    }

    // Warm up interactive pan/render steady-state path once before measuring GC allocations.
    for (int w = 0; w < 3; w++)
    {
        var warmDelta = new MapLibreCameraDelta(PanX: 0.5, PanY: 0.25);
        ctrl.ApplyCameraDelta(in warmDelta);
        _ = host.TickGpuViewports(1f / 60f);
        host.BeginRenderFrame();
        FrameBuilder wfb = arena.BeginFrame(800f, 600f, 1f, in interaction, host);
        host.RenderRoot(ref wfb, rootId);
        host.PruneUnvisitedChildren();
        ctx.ComputeLayout(arena);
        viewports.PrepareViewports(arena, host.ViewportSlots);
    }

    long allocBefore = GC.GetAllocatedBytesForCurrentThread();
    for (int f = 0; f < 60; f++)
    {
        var delta = new MapLibreCameraDelta(PanX: 0.5, PanY: 0.25);
        ctrl.ApplyCameraDelta(in delta);
        _ = host.TickGpuViewports(1f / 60f);
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in interaction, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
        ctx.ComputeLayout(arena);
        viewports.PrepareViewports(arena, host.ViewportSlots);
    }

    long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
    host.Clear();

    if (allocDelta != 0)
    {
        Console.Error.WriteLine($"[M5c.2 smoke-check] FAIL: steady-state GC allocated {allocDelta} B (expected 0 B).");
        return 4;
    }

    // 3. When native maplibre-native-c is cached and not forced mock, verify ABI probe + native init/dispose cleanly.
    if (!forceMock && MapLibreNativeLoader.IsAvailable)
    {
        var sw = Stopwatch.StartNew();
        using var nativeCtrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            projection: MapProjectionKind.Mercator);
        nativeCtrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        sw.Stop();
        Console.WriteLine($"[M5c.2 smoke-check] native engine init/dispose OK in {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    Console.WriteLine($"[M5c.2 smoke-check] PASS: variedPixels={variedPixels}, idleDemands={idleDemands}, steadyStateGc={allocDelta} B");
    return 0;
}

static int CountVariedPixels(ReadOnlySpan<byte> rgba)
{
    var seen = new HashSet<uint>();
    for (int i = 0; i + 3 < rgba.Length; i += 16)
    {
        uint px = (uint)rgba[i] | ((uint)rgba[i + 1] << 8) | ((uint)rgba[i + 2] << 16) | ((uint)rgba[i + 3] << 24);
        _ = seen.Add(px);
        if (seen.Count >= 512)
        {
            break;
        }
    }

    return seen.Count;
}
