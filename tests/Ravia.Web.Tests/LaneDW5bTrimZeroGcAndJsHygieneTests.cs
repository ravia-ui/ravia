using System.Reflection;
using System.Runtime.Versioning;
using System.Xml.Linq;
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

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bTrimZeroGcAndJsHygieneTests
{
    private sealed class AssetVideoProbeComponent : RaviaComponent, IRaviaWebRenderable
    {
        public int RenderCount;

        public override void Render(scoped ref FrameBuilder b, ComponentId id) { }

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

    // MF-7: 0 B unused trim isolation, AllowDefaultCdnFallback == false defaults,
    // non-browser UseWeb*() safe no-op, and SYSLIB1072 [JSImport] + [SupportedOSPlatform("browser")] hygiene.
    [Fact]
    public void TrimIsolation_BrowserGuardsAndJsImportHygiene()
    {
        Assembly webAsm = typeof(RaviaWebHost).Assembly;
        AssemblyName[] webRefs = webAsm.GetReferencedAssemblies();
        Assert.DoesNotContain(webRefs, r => r.Name is "Ravia.Video.Web" or "Ravia.MapLibre.Web" or "Ravia.Audio.Web" or "Ravia.Camera.Web" or "Microsoft.JSInterop");

        // CSP-safe default: external CDN fallback MUST default to false
        Assert.False(WebVideoOptions.Default.AllowDefaultCdnFallback);
        Assert.False(WebMapLibreOptions.Default.AllowDefaultCdnFallback);

        // Non-browser UseWeb*() without explicit interop must succeed cleanly without throwing
        var bridge = new RaviaBridgeServices();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridge);
        _ = host.UseWebVideo();
        _ = host.UseWebMapLibre();
        _ = host.UseWebMaps();
        _ = bridge.UseWebAudio();
        _ = host.UseWebCamera(bridge);

        // Every [JSImport] method across all 4 packages must reside in a [SupportedOSPlatform("browser")] type
        // and obey SYSLIB1072 parameter/return rules (no uint, Span<float>, ReadOnlySpan<T>, ValueTask,
        // unannotated long, or >3-arg Action/Func callbacks).
        Assembly[] webPluginAssemblies =
        [
            typeof(BrowserWebVideoInterop).Assembly,
            typeof(BrowserWebMapLibreInterop).Assembly,
            typeof(BrowserWebAudioInterop).Assembly,
            typeof(BrowserWebCameraInterop).Assembly,
        ];

        int jsImportCount = 0;
        foreach (Assembly asm in webPluginAssemblies)
        {
            foreach (Type type in asm.GetTypes())
            {
                MethodInfo[] methods = type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                foreach (MethodInfo m in methods)
                {
                    bool hasJsImport = false;
                    foreach (CustomAttributeData attr in m.CustomAttributes)
                    {
                        if (string.Equals(attr.AttributeType.FullName, "System.Runtime.InteropServices.JavaScript.JSImportAttribute", StringComparison.Ordinal))
                        {
                            hasJsImport = true;
                            break;
                        }
                    }

                    if (!hasJsImport)
                    {
                        continue;
                    }

                    jsImportCount++;
                    SupportedOSPlatformAttribute? osAttr = type.GetCustomAttribute<SupportedOSPlatformAttribute>();
                    Assert.NotNull(osAttr);
                    Assert.Equal("browser", osAttr!.PlatformName);

                    Assert.NotEqual(typeof(uint), m.ReturnType);
                    Assert.False(m.ReturnType == typeof(ValueTask) || (m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>)));

                    foreach (ParameterInfo p in m.GetParameters())
                    {
                        Assert.NotEqual(typeof(uint), p.ParameterType);
                        Assert.NotEqual(typeof(Span<float>), p.ParameterType);
                        Assert.False(p.ParameterType.IsGenericType && p.ParameterType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>));

                        if (p.ParameterType == typeof(long))
                        {
                            bool hasNumberMarshal = false;
                            foreach (CustomAttributeData pa in p.CustomAttributes)
                            {
                                if (pa.AttributeType.Name.StartsWith("JSMarshalAsAttribute", StringComparison.Ordinal) &&
                                    pa.AttributeType.FullName?.Contains("JSType+Number", StringComparison.Ordinal) == true)
                                {
                                    hasNumberMarshal = true;
                                    break;
                                }
                            }

                            Assert.True(hasNumberMarshal, $"[JSImport] {type.Name}.{m.Name} long parameter '{p.Name}' must have [JSMarshalAs<JSType.Number>].");
                        }

                        if (p.ParameterType.IsGenericType && p.ParameterType.FullName?.StartsWith("System.Action`", StringComparison.Ordinal) == true)
                        {
                            Assert.True(p.ParameterType.GetGenericArguments().Length <= 3, $"[JSImport] {type.Name}.{m.Name} has >3-arg Action callback.");
                        }

                        if (p.ParameterType.IsGenericType && p.ParameterType.FullName?.StartsWith("System.Func`", StringComparison.Ordinal) == true)
                        {
                            // Func<T1..Tn, TResult> has n = GenericArguments.Length - 1 input arguments.
                            Assert.True(p.ParameterType.GetGenericArguments().Length - 1 <= 3, $"[JSImport] {type.Name}.{m.Name} has >3-input Func callback.");
                        }
                    }
                }
            }
        }

        Assert.True(jsImportCount >= 30, $"Expected >= 30 [JSImport] methods across the 4 packages, found {jsImportCount}.");
    }

    // MF-7 & MF-8: Static JS hygiene (>>> 0 unsigned ID normalization, zero Blob: AudioWorklet URL,
    // __raviaMediaSessionOwner token, pagehide cleanup), browser-wasm skip in Ravia.MapLibre.targets,
    // and package-prefixed unique MSBuild target/property/item names across all 4 .targets files.
    [Fact]
    public void JsStaticHygiene_MapLibreBrowserWasmSkipAndUniqueTargetsPrefixes()
    {
        string repoRoot = LocateRepoRoot();

        string videoJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Video.Web/wwwroot/ravia-web-video.js"));
        string mapJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.MapLibre.Web/wwwroot/ravia-web-maplibre.js"));
        string overlaysJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.MapLibre.Web/wwwroot/ravia-web-maplibre-overlays.js"));
        string audioJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Audio.Web/wwwroot/ravia-web-audio.js"));
        string workletJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Audio.Web/wwwroot/ravia-web-audio-worklet.js"));
        string cameraJs = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.Camera.Web/wwwroot/ravia-web-camera.js"));

        // Unsigned 32-bit ID normalization in DOM selectors
        Assert.Contains(">>> 0", videoJs);
        Assert.Contains(">>> 0", mapJs);
        Assert.Contains(">>> 0", overlaysJs);
        Assert.Contains(">>> 0", cameraJs);

        // pagehide teardown hooks across all 4 browser modules
        Assert.Contains("pagehide", videoJs);
        Assert.Contains("pagehide", mapJs);
        Assert.Contains("pagehide", audioJs);
        Assert.Contains("pagehide", cameraJs);

        // Shared MediaSession ownership coordination between Video and Audio
        Assert.Contains("__raviaMediaSessionOwner", videoJs);
        Assert.Contains("__raviaMediaSessionOwner", audioJs);

        // Static CSP-safe AudioWorklet (zero Blob: URL for worklet!)
        Assert.Contains("ravia-web-audio-worklet.js", audioJs);
        Assert.DoesNotContain("createObjectURL", audioJs);
        Assert.Contains("registerProcessor", workletJs);

        // MF-8: Ravia.MapLibre.targets skips native libmaplibre-native-c under browser-wasm
        string mapLibreTargets = File.ReadAllText(Path.Combine(repoRoot, "src/Ravia.MapLibre/buildTransitive/Ravia.MapLibre.targets"));
        Assert.Contains("_RaviaMapLibreIsBrowser", mapLibreTargets);
        Assert.Contains("browser-wasm", mapLibreTargets);
        Assert.Contains("UsingMicrosoftNETSdkWebAssembly", mapLibreTargets);
        Assert.Contains("'$(_RaviaMapLibreIsBrowser)' != 'true'", mapLibreTargets);

        // MF-8: All 4 buildTransitive/Ravia.*.Web.targets have unique package-prefixed MSBuild targets,
        // properties, and items, and expose all expected JS assets.
        (string Path, string Prefix, string[] Assets)[] targets =
        [
            ("src/Ravia.Video.Web/buildTransitive/Ravia.Video.Web.targets", "_RaviaVideoWeb", ["ravia-web-video.js"]),
            ("src/Ravia.MapLibre.Web/buildTransitive/Ravia.MapLibre.Web.targets", "_RaviaMapLibreWeb", ["ravia-web-maplibre.js", "ravia-web-maplibre-overlays.js"]),
            ("src/Ravia.Audio.Web/buildTransitive/Ravia.Audio.Web.targets", "_RaviaAudioWeb", ["ravia-web-audio.js", "ravia-web-audio-worklet.js"]),
            ("src/Ravia.Camera.Web/buildTransitive/Ravia.Camera.Web.targets", "_RaviaCameraWeb", ["ravia-web-camera.js"]),
        ];

        var seenSymbols = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string relPath, string prefix, string[] assets) in targets)
        {
            string xml = File.ReadAllText(Path.Combine(repoRoot, relPath));
            var doc = XDocument.Parse(xml);

            string expectedTarget = $"{prefix}StaticAssets";
            Assert.Contains(expectedTarget, xml);
            Assert.True(seenSymbols.Add(expectedTarget), $"Duplicate MSBuild target name: {expectedTarget}");

            foreach (XElement prop in doc.Descendants("PropertyGroup").Elements())
            {
                string name = prop.Name.LocalName;
                Assert.StartsWith(prefix, name, StringComparison.Ordinal);
                _ = seenSymbols.Add(name);
            }

            foreach (XElement item in doc.Descendants("ItemGroup").Elements())
            {
                string name = item.Name.LocalName;
                Assert.StartsWith(prefix, name, StringComparison.Ordinal);
            }

            foreach (string asset in assets)
            {
                Assert.Contains(asset, xml);
            }
        }
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
