using System.Reflection;
using System.Runtime.Versioning;
using System.Xml.Linq;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera.Web;
using Ravia.MapLibre.Web;
using Ravia.Video.Web;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5bTrimZeroGcAndJsHygieneTests
{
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
