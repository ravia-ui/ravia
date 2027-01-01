using System.Reflection;
using System.Runtime.Versioning;
using Ravia.Bridge;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5aTrimAndZeroGcTests
{
    // MF-8: Trim-safe UseBrowser* registration precedence, BrowserBridgesModule, [SupportedOSPlatform("browser")], <= 4-arg [JSImport] & zero IJSRuntime
    [Fact]
    public void TrimSafe_UseBrowserPrecedence_BrowserBridgesModule_SupportedOsPlatform_And_ZeroIjsRuntime()
    {
        var interop = new InMemoryBrowserInteropBridge();

        // 1. Granular opt-in registers ONLY the requested bridge; all others stay Unsupported* singletons.
        using (var minimal = new RaviaBridgeServices())
        {
            minimal.UseBrowserPreferences(interop);
            Assert.IsType<BrowserPreferences>(minimal.Preferences);
            Assert.Same(UnsupportedWebAuthenticator.Instance, minimal.WebAuthenticator);
            Assert.Same(UnsupportedGeolocation.Instance, minimal.Geolocation);
            Assert.Same(UnsupportedSecureStore.Instance, minimal.SecureStore);
            Assert.Same(UnsupportedWakelock.Instance, minimal.Wakelock);
        }

        // 2. UseBrowser*(options) after RegisterBrowserBridges overrides prior defaults via RegisterOrUpdateDefault,
        //    while explicit ReplaceService<T> E2E overrides are NEVER clobbered.
        using (var layered = new RaviaBridgeServices())
        {
            layered.RegisterBrowserBridges(interop);
            layered.UseBrowserSecureStore(new BrowserSecureStoreOptions(BrowserSecureStoreMode.PersistentIndexedDb), interop);
            var configured = Assert.IsType<BrowserSecureStore>(layered.SecureStore);
            Assert.Equal(BrowserSecureStoreMode.PersistentIndexedDb, configured.Mode);

            var e2eFake = new InMemorySecureStore();
            layered.ReplaceService<ISecureStore>(e2eFake);
            layered.UseBrowserSecureStore(new BrowserSecureStoreOptions(BrowserSecureStoreMode.SessionEncrypted), interop);
            Assert.Same(e2eFake, layered.SecureStore);
        }

        // 3. Non-browser desktop call with interop == null is CA1416-clean and returns without crashing or rooting mocks.
        using (var desktop = new RaviaBridgeServices())
        {
            desktop
                .UseBrowserPreferences()
                .UseBrowserSecureStore()
                .UseBrowserRestorationState()
                .UseBrowserWebAuthenticator()
                .UseBrowserWakelock();
            Assert.Same(UnsupportedPreferences.Instance, desktop.Preferences);
            Assert.Same(UnsupportedWakelock.Instance, desktop.Wakelock);
        }

        // 4. Every [JSImport] type in Ravia.Web carries [SupportedOSPlatform("browser")], has <= 4-arg JS callbacks,
        //    and Ravia.Web has zero Microsoft.JSInterop / IJSRuntime references.
        Assembly webAsm = typeof(BrowserJsInteropBridge).Assembly;
        foreach (AssemblyName refAsm in webAsm.GetReferencedAssemblies())
        {
            Assert.DoesNotContain("JSInterop", refAsm.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        // Dynamically discover ALL types in Ravia.Web declaring any [JSImport] method (plus BrowserBridgesModule & BrowserJsInteropBridge).
        var jsImportTypes = new HashSet<Type>
        {
            typeof(BrowserBridgesModule),
            typeof(BrowserJsInteropBridge),
        };
        int discoveredJsImportMethods = 0;

        foreach (Type t in webAsm.GetTypes())
        {
            MethodInfo[] methods = t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (MethodInfo m in methods)
            {
                if (!m.CustomAttributes.Any(static a => string.Equals(a.AttributeType.Name, "JSImportAttribute", StringComparison.Ordinal)))
                {
                    continue;
                }

                discoveredJsImportMethods++;
                jsImportTypes.Add(t);

                foreach (ParameterInfo p in m.GetParameters())
                {
                    if (typeof(Delegate).IsAssignableFrom(p.ParameterType) && p.ParameterType.IsGenericType)
                    {
                        Assert.True(
                            p.ParameterType.GetGenericArguments().Length <= 3,
                            $"[JSImport] {t.Name}.{m.Name} parameter '{p.Name}' exceeds 3 Action args (SYSLIB1072 limit).");
                    }
                }
            }
        }

        Assert.True(discoveredJsImportMethods >= 40, $"Expected >= 40 [JSImport] methods in Ravia.Web, found {discoveredJsImportMethods}.");
        Assert.True(jsImportTypes.Count >= 8, $"Expected >= 8 browser interop types, found {jsImportTypes.Count}.");

        foreach (Type t in jsImportTypes)
        {
            var attrs = t.GetCustomAttributes<SupportedOSPlatformAttribute>(inherit: false).ToArray();
            Assert.Contains(attrs, static a => string.Equals(a.PlatformName, "browser", StringComparison.Ordinal));
        }

        // 5. Verify key JS defensive guards in src/Ravia.Web/wwwroot/ravia-bridges.js.
        string? repoRoot = FindRepoRoot();
        Assert.NotNull(repoRoot);
        string js = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Web", "wwwroot", "ravia-bridges.js"));
        Assert.Contains("probeSt('localStorage', 'lsOk')", js, StringComparison.Ordinal);
        Assert.Contains("probeSt('sessionStorage', 'ssOk')", js, StringComparison.Ordinal);
        Assert.Contains("st = window[prop];", js, StringComparison.Ordinal);
        Assert.Contains("if (s.wlWant && !s.wl && gen !== s.wlGen) acquireWl(s.wlGen);", js, StringComparison.Ordinal);
        Assert.Contains("const cur = sessionStorageGet(k);", js, StringComparison.Ordinal);
        Assert.Contains("typeof globalThis.DeviceMotionEvent?.requestPermission === 'function'", js, StringComparison.Ordinal);
        Assert.Contains("typeof globalThis.DeviceOrientationEvent?.requestPermission === 'function'", js, StringComparison.Ordinal);
        Assert.Contains(".catch((err) => { secDbPromise = null; throw err; });", js, StringComparison.Ordinal);
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Ravia.Web", "wwwroot", "ravia-bridges.js")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
