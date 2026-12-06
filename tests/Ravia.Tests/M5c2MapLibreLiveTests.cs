using Ravia.Gpu;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Opt-in live integration tests exercising the real pinned <c>maplibre-native-c</c> shared library
/// against <see cref="MapLibreStylePresets.SpotgideStyleUrl"/>. Skips cleanly when
/// <c>RAVIA_LIVE_MAP_TESTS=1</c> is unset or <see cref="MapLibreNativeLoader.IsAvailable"/> is <c>false</c>.
/// </summary>
public sealed class M5c2MapLibreLiveTests
{
    private static bool ShouldRunLive =>
        string.Equals(Environment.GetEnvironmentVariable("RAVIA_LIVE_MAP_TESTS"), "1", StringComparison.Ordinal) &&
        MapLibreNativeLoader.IsAvailable;

    [Fact]
    public async Task LiveSpotgide_MercatorAndGlobe_AppleIoSurface_RenderAndQueryFeatures()
    {
        if (!ShouldRunLive)
        {
            return;
        }

        Assert.True(MapLibreNativeLoader.IsAvailable);

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0619, 19.9368), // Kraków Rynek Główny
            zoom: 13.0,
            pitch: 25.0,
            bearing: 0.0,
            projection: MapProjectionKind.Mercator);

        var styleLoadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? errorMsg = null;

        using var headless = new RaviaHeadlessRenderer(400, 300);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var host = new ComponentHost();
        host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        host.AttachViewportManager(viewports);

        var view = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = true,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(400f)).WithHeight(Dimension.Px(300f)),
            OnStyleLoaded = new RaviaCallback(styleLoadedTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnError = new RaviaCallback<string>(styleLoadedTcs, (_, msg) => errorMsg ??= msg),
        };

        ComponentId rootId = host.MountRoot(view);
        InteractionSnapshot interaction = default;
        ThemePalette light = ThemePalettes.Light;
        byte[] rgba = new byte[headless.RequiredBufferLength];

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        int frames = 0;
        while (!timeout.IsCancellationRequested && (!styleLoadedTcs.Task.IsCompleted || frames < 12))
        {
            _ = host.ViewportSlots.TickAll(1f / 60f);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in interaction, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            gpuCtx.ComputeLayout(arena);
            _ = host.SyncLayoutSettleWaiters(arena);
            viewports.PrepareViewports(arena, host.ViewportSlots);
            _ = headless.RenderFrame(gpuCtx, arena, in light, rgba);
            if (styleLoadedTcs.Task.IsCompleted)
            {
                frames++;
            }

            await Task.Delay(30, timeout.Token);
        }

        Assert.Null(errorMsg);
        Assert.True(styleLoadedTcs.Task.IsCompleted, "Spotgide style did not finish loading within timeout.");

        // Verify varied non-blank vector pixels rendered from Spotgide style.
        var colors = new HashSet<uint>();
        for (int i = 0; i + 3 < rgba.Length; i += 16)
        {
            uint px = (uint)rgba[i] | ((uint)rgba[i + 1] << 8) | ((uint)rgba[i + 2] << 16) | ((uint)rgba[i + 3] << 24);
            _ = colors.Add(px);
            if (colors.Count >= 64)
            {
                break;
            }
        }

        Assert.True(colors.Count >= 16, $"Expected varied vector map pixels from Spotgide style, got only {colors.Count} distinct colors.");

        // Toggle Globe projection and render several frames cleanly without reloading style.
        ctrl.SetProjection(MapProjectionKind.Globe);
        for (int i = 0; i < 8; i++)
        {
            _ = host.ViewportSlots.TickAll(1f / 60f);
            viewports.PrepareViewports(arena, host.ViewportSlots);
            _ = headless.RenderFrame(gpuCtx, arena, in light, rgba);
            await Task.Delay(25);
        }

        // Verify QueryRenderedFeaturesAsync completes cleanly without throwing.
        IReadOnlyList<MapRenderedFeature> hits = await ctrl.QueryRenderedFeaturesAsync(200f, 150f);
        Assert.NotNull(hits);

        host.Clear();
    }

    [Fact]
    public async Task LiveSpotgide_FrameLoopController_Retina2x_RendersAndPans()
    {
        if (!ShouldRunLive)
        {
            return;
        }

        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0580, 19.9395),
            zoom: 13.4,
            pitch: 32.0,
            bearing: -12.0,
            projection: MapProjectionKind.Mercator);

        var styleLoadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mapIdleTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<string>();
        var root = new MapLibreView
        {
            Controller = ctrl,
            StyleUrl = MapLibreStylePresets.SpotgideStyleUrl,
            ShowScaleBar = true,
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(1088f)).WithHeight(Dimension.Px(600f)),
            OnStyleLoaded = new RaviaCallback(styleLoadedTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnMapIdle = new RaviaCallback(mapIdleTcs, static o => ((TaskCompletionSource)o).TrySetResult()),
            OnError = new RaviaCallback<string>(errors, static (o, msg) => ((List<string>)o).Add(msg)),
        };

        using var headless = new RaviaHeadlessRenderer(2176, 1200);
        using var gpuCtx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var viewports = new GpuViewportManager(headless);
        var scene = new Ravia.Host.ComponentScene<MapLibreView>(root, ThemePalettes.Dark);
        scene.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        scene.AttachViewportManager(viewports);
        var renderer = new HeadlessSceneFrameRenderer(gpuCtx, headless);
        var metrics = Ravia.Host.ViewportMetrics.FromLogical(1088f, 600f, 2.0f);
        var loop = new Ravia.Host.FrameLoopController(scene, arena, renderer, metrics);
        scene.AttachWakeup(static () => { });

        // Initial frame (same as RaviaApp.Run line 266).
        _ = loop.StepIfDirty();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int frames = 0;
        int ticks = 0;
        while (!timeout.IsCancellationRequested && (!styleLoadedTcs.Task.IsCompleted || !mapIdleTcs.Task.IsCompleted || frames < 4))
        {
            if (loop.HasActiveAnimations)
            {
                ticks++;
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
                if (styleLoadedTcs.Task.IsCompleted)
                {
                    frames++;
                }
            }

            try
            {
                await Task.Delay(16, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        Assert.True(
            styleLoadedTcs.Task.IsCompleted && frames >= 1,
            $"Stuck in Retina 2x loop! styleLoaded={styleLoadedTcs.Task.IsCompleted}, frames={frames}, ticks={ticks}, hasAnim={loop.HasActiveAnimations}, isDirty={loop.IsDirty}, cam={ctrl.RenderedCamera}, errors=[{string.Join("; ", errors)}]");

        // Check CENTER region (avoiding scale bar & attribution!) is non-blank!
        var centerColors = new HashSet<uint>();
        byte[] rgba = renderer.LastRgba;
        int wPx = 2176;
        for (int y = 300; y < 900; y += 8)
        {
            for (int x = 400; x < 1700; x += 8)
            {
                int i = ((y * wPx) + x) * 4;
                uint px = (uint)rgba[i] | ((uint)rgba[i + 1] << 8) | ((uint)rgba[i + 2] << 16) | ((uint)rgba[i + 3] << 24);
                _ = centerColors.Add(px);
                if (centerColors.Count >= 64)
                {
                    break;
                }
            }
        }

        var nativeEngine = (NativeMapLibreEngine)ctrl.Engine;
        Assert.True(
            centerColors.Count >= 16,
            $"Retina 2x CENTER map is blank! centerColors={centerColors.Count}, sampleHex=0x{(centerColors.FirstOrDefault()):X8}, isMapReady={nativeEngine.IsMapReady}, isSessionAttached={nativeEngine.IsSessionAttached}, inFlight={nativeEngine.InFlightExternalFrames}, projHandle={nativeEngine.ProjectionHandle}, frames={frames}, ticks={ticks}, errors=[{string.Join("; ", errors)}]");

        // Now drag across the map and verify RenderedCamera actually moves!
        GeoPoint before = ctrl.RenderedCamera.Center;
        var downEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 500f, 300f, Ravia.Host.PointerButton.Primary);
        _ = loop.HandlePointerEvent(in downEv);
        for (int step = 1; step <= 8; step++)
        {
            var moveEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 500f + (step * 25f), 300f + (step * 10f), Ravia.Host.PointerButton.Primary);
            _ = loop.HandlePointerEvent(in moveEv);
            if (loop.HasActiveAnimations)
            {
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }

            await Task.Delay(16);
        }

        var upEv = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 700f, 380f, Ravia.Host.PointerButton.Primary);
        _ = loop.HandlePointerEvent(in upEv);
        for (int s = 0; s < 20; s++)
        {
            if (loop.HasActiveAnimations)
            {
                _ = loop.TickAnimations(1f / 60f);
            }

            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }

            await Task.Delay(16);
        }

        GeoPoint after = ctrl.RenderedCamera.Center;
        Assert.True(
            Math.Abs(after.Latitude - before.Latitude) > 0.0005 || Math.Abs(after.Longitude - before.Longitude) > 0.0005,
            $"Map did not pan on drag! before={before}, after={after}");

        // Right-click drag tilts pitch and rotates bearing.
        double pitchBefore = ctrl.RenderedCamera.Pitch;
        double bearingBefore = ctrl.RenderedCamera.Bearing;
        var secDown = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 500f, 300f, Ravia.Host.PointerButton.Secondary);
        _ = loop.HandlePointerEvent(in secDown);
        for (int step = 1; step <= 6; step++)
        {
            var secMove = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 500f + (step * 15f), 300f - (step * 10f), Ravia.Host.PointerButton.Secondary);
            _ = loop.HandlePointerEvent(in secMove);
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        var secUp = new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 590f, 240f, Ravia.Host.PointerButton.Secondary);
        _ = loop.HandlePointerEvent(in secUp);
        for (int s = 0; s < 16; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        Assert.NotEqual(bearingBefore, ctrl.RenderedCamera.Bearing);
        Assert.NotEqual(pitchBefore, ctrl.RenderedCamera.Pitch);

        // ResetNorth flattens pitch and resets bearing to 0°.
        ctrl.ResetNorth(durationMs: 0);
        for (int s = 0; s < 16; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(16);
        }

        Assert.InRange(ctrl.RenderedCamera.Bearing, -1.0, 1.0);
        Assert.InRange(ctrl.RenderedCamera.Pitch, 0.0, 1.0);

        // Resize window and verify projection updates automatically WITHOUT moving the map!
        ulong projBeforeResize = nativeEngine.ProjectionHandle;
        root.Style = StyleOverride.Empty.WithWidth(Dimension.Px(700f)).WithHeight(Dimension.Px(450f));
        _ = loop.HandleResize(Ravia.Host.ViewportMetrics.FromLogical(700f, 450f, 2.0f));
        for (int s = 0; s < 25; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(20);
        }

        Assert.NotEqual(projBeforeResize, nativeEngine.ProjectionHandle);
        GeoPoint c = ctrl.RenderedCamera.Center;
        Assert.True(ctrl.Engine.CurrentProjector.TryProject(c.Latitude, c.Longitude, out float cx, out float cy));
        Assert.InRange(cx, 340f, 360f);
        Assert.InRange(cy, 215f, 235f);

        // Switch to flat Globe and verify center maps to exact viewport center (350, 225).
        ctrl.SetProjection(MapProjectionKind.Globe);
        ctrl.JumpTo(new GeoPoint(50.0, 20.0), zoom: 2.0, pitch: 0.0, bearing: 0.0);
        for (int s = 0; s < 25; s++)
        {
            if (loop.HasActiveAnimations) { _ = loop.TickAnimations(1f / 60f); }
            if (loop.IsDirty) { _ = loop.StepIfDirty(); }
            await Task.Delay(20);
        }

        Assert.True(ctrl.Engine.CurrentProjector.TryProject(50.0, 20.0, out float gx, out float gy));
        Assert.InRange(gx, 340f, 360f);
        Assert.InRange(gy, 215f, 235f);
    }

    private sealed class HeadlessSceneFrameRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless) : Ravia.Host.IFrameRenderer
    {
        public byte[] LastRgba { get; } = new byte[headless.RequiredBufferLength];
        private ThemePalette _palette = ThemePalettes.Dark;

        public void Resize(uint physicalWidth, uint physicalHeight) => headless.Resize(physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            headless.RenderFrame(ctx, arena, in _palette, LastRgba);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            cachedFrameGeneration = 0;
            return headless.RenderFrame(ctx, arena, in _palette, LastRgba);
        }

        public RaviaRenderStats RedrawCached()
        {
            _ = headless.TrySetThemeAndRedraw(in _palette, out RaviaRenderStats stats, LastRgba);
            return stats;
        }

        public bool TryRedrawCached(out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, out stats, LastRgba);
    }
}
