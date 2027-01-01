using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera.Web;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Maps;
using Ravia.Samples.M7d.Web.Showcases.D5b;
using Ravia.Video.Web;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bTrimZeroGcAndJsHygieneTests
{
    private sealed class AssetVideoProbeComponent : RaviaComponent, IRaviaWebRenderable
    {
        public int RenderCount;

        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            RenderCount++;
            if (!b.TryGetChild(id, 1u, 1u, out Ravia.Video.Video? v, out ComponentId vid))
            {
                v = new Ravia.Video.Video();
                vid = b.MountChild(id, 1u, 1u, v);
            }

            v.Source = "asset://video/intro.mp4";
            v.ShowControls = true;
            b.RenderChild(v, vid, paramsChanged: false);
        }
    }

    // MF-6: 0 B steady-state GC across showcase RenderFrame() (with CameraView active + ALL mounted
    // components explicitly marked dirty!), asset:// Video steady-state, SFX Play(), and MapLibre
    // live SimulateCameraMove / SimulateResize / SimulatePointerEvent + snapshot reads.
    [Fact]
    public async Task SteadyStateRenderSfxPlayAndMapSnapshots_AllocateZeroBytes()
    {
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        using var videoInterop = new InMemoryWebVideoInterop();
        using var mapInterop = new InMemoryWebMapLibreInterop();
        using var audioInterop = new InMemoryWebAudioInterop();
        using var camInterop = new InMemoryWebCameraInterop();

        host.UseWebVideo(interop: videoInterop);
        host.UseWebMapLibre(interop: mapInterop);
        bridge.UseWebAudio(interop: audioInterop);
        host.UseWebCamera(bridge, interop: camInterop);

        // Verify parameterless ctor works for declarative .ravia mounting as well!
        using var defaultShowcase = new WebMediaAndMapsShowcase();
        Assert.NotNull(defaultShowcase.MapController);

        Func<MapLibreOptions, IMapLibreEngine> mapFactory = WebMapLibre.CreateEngineFactory(interop: mapInterop);
        using var mapController = new MapLibreController(options: MapLibreOptions.Default, engineFactory: mapFactory);
        using var showcase = new WebMediaAndMapsShowcase(mapController);
        host.MountRoot(showcase, "#app");
        showcase.SetCameraActive(true); // Exercise <CameraView> inside the steady-state 0 B GC loop!

        // Warm-up frames (including post-prune self-re-arming sweep)
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(host.Components.RootId);
            host.RenderFrame();
        }

        Assert.Equal(1, videoInterop.ActivePlayerCount);
        Assert.Equal(1, mapInterop.ActiveMapCount);
        Assert.Equal(1, camInterop.ActiveSessionCount);

        // Collect all mounted child ComponentIds (root + Video + MapLibreView + CameraView)
        var mountedIds = new List<ComponentId> { host.Components.RootId };
        foreach (uint vid in videoInterop.ActiveComponentIds)
        {
            mountedIds.Add(new ComponentId(vid));
        }

        int mapId = ((BrowserMapLibreEngine)mapController.Engine).MapId;
        Assert.True(mapInterop.TryGetMap(mapId, out InMemoryWebMapLibreInterop.MapRecord? mapRec));
        mountedIds.Add(new ComponentId(mapRec!.ComponentId));

        (uint ComponentId, uint SurfaceKey)? camAttached = camInterop.GetAttachedPreview(1);
        Assert.True(camAttached.HasValue);
        mountedIds.Add(new ComponentId(camAttached.Value.ComponentId));

        // Force real re-render of root AND all mounted child components on every measured frame!
        long beforeRender = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            for (int j = 0; j < mountedIds.Count; j++)
            {
                host.Components.MarkComponentDirty(mountedIds[j]);
            }

            Assert.True(host.NeedsFrame);
            _ = host.RenderFrame();
            Assert.False(host.NeedsFrame);
        }

        long afterRender = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterRender - beforeRender);

        // 0 B steady-state GC for asset:// <Video> source resolution cache
        var assetBackend = new InMemoryWebDomBackend();
        using var assetHost = new RaviaWebHost(assetBackend, new RaviaBridgeServices());
        using var assetVideoInterop = new InMemoryWebVideoInterop();
        assetHost.UseWebVideo(interop: assetVideoInterop);
        var assetProbe = new AssetVideoProbeComponent();
        assetHost.MountRoot(assetProbe, "#app");
        for (int i = 0; i < 3; i++)
        {
            assetHost.Components.MarkComponentDirty(assetHost.Components.RootId);
            assetHost.RenderFrame();
        }

        int rendersBefore = assetProbe.RenderCount;
        long beforeAssetVideo = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            assetHost.Components.MarkComponentDirty(assetHost.Components.RootId);
            assetHost.RenderFrame();
        }

        long afterAssetVideo = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(rendersBefore + 20, assetProbe.RenderCount);
        Assert.Equal(0L, afterAssetVideo - beforeAssetVideo);

        // 0 B steady-state GC for BrowserSoundEffects.Play()
        IAudioService audio = bridge.GetAudio();
        SoundEffectLoadResult loaded = await audio.SoundEffects.LoadAsync(WebAudioClipSource.FromUrl("asset://audio/tap.wav"));
        Assert.True(loaded.Succeeded);
        Assert.True(audio.SoundEffects.Play(loaded.Id));
        audioInterop.AdvanceMilliseconds(500);

        long beforeSfx = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = audio.SoundEffects.Play(loaded.Id);
            audioInterop.AdvanceMilliseconds(500);
        }

        long afterSfx = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterSfx - beforeSfx);

        // 0 B steady-state GC for MapLibre live camera/resize/pointer events + snapshot reads
        var movedCam = new MapCameraState(new GeoPoint(52.23, 21.02), 12.5, 0, 0, MapProjectionKind.Mercator);
        mapInterop.SimulateCameraMove(mapId, in movedCam, emitIdle: false);
        mapInterop.SimulateResize(mapId, 800, 600, 2.0);
        mapInterop.SimulatePointerEvent(mapId, WebMapLibreRealtimeEvents.MouseMove, 52.23, 21.02, 200f, 150f);

        double[] camBuf = new double[10];
        double[] ptrBuf = new double[6];
        double[] vpBuf = new double[3];
        _ = mapInterop.ReadCameraSnapshot(mapId, camBuf);
        _ = mapInterop.ReadPointerSnapshot(mapId, ptrBuf);
        _ = mapInterop.ReadViewportMetrics(mapId, vpBuf);

        long beforeMap = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            mapInterop.SimulateCameraMove(mapId, in movedCam, emitIdle: false);
            mapInterop.SimulateResize(mapId, 800, 600, 2.0);
            mapInterop.SimulatePointerEvent(mapId, WebMapLibreRealtimeEvents.MouseMove, 52.23, 21.02, 200f, 150f);
            _ = mapInterop.ReadCameraSnapshot(mapId, camBuf);
            _ = mapInterop.ReadPointerSnapshot(mapId, ptrBuf);
            _ = mapInterop.ReadViewportMetrics(mapId, vpBuf);
        }

        long afterMap = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterMap - beforeMap);
    }
}
