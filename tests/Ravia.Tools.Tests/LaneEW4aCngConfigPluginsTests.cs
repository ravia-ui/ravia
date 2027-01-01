using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.App.Cng;
using Ravia.Bridge;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Web;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Wave 4A — Slice E4a (<c>M11b</c>) Zero-<c>Platforms/</c> CNG Entrypoints &amp; MSBuild Config Plugins
/// unit and MSBuild E2E tests covering Must-Fail scenarios <c>MF1</c>–<c>MF8</c>.
/// </summary>
[Collection("M4d1DiagnosticsNonParallel")]
public sealed partial class LaneEW4aCngConfigPluginsTests
{
    // ── MF4: Android MakeRelative, hyphenated ApplicationId, XML/C# escaping & unprovisioned iOS entitlements ──

    [Fact]
    public void AndroidArtifactsOutput_HyphenatedAppId_XmlCSharpEscaping_AndUnprovisionedIosEntitlements()
    {
        string repoRoot = LocateRepoRoot();
        string tempRoot = CreateTempDir("mf4");
        try
        {
            // 1. Verify MSBuild MakeRelative wiring in Ravia.App.Cng.targets (zero XA1018 under UseArtifactsOutput=true).
            string cngTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Cng.targets"));
            Assert.Contains("[MSBuild]::MakeRelative('$(MSBuildProjectDirectory)', '$(_RaviaCngAndroidManifestFullPath)')", cngTargets, StringComparison.Ordinal);

            // 2. Hyphenated ApplicationId + XML/C# metacharacters in Title / UsageDescription / PathPrefix.
            string weirdTitle = "Notes & \"Quotes\" <v1> \\ Line";
            string weirdUsage = "Scan <QR> & \"Receipts\" 'now'";
            string weirdPathPrefix = "/notes/v1&all";

            RaviaResolvedConfig cfg = RaviaPermissionValidator.ValidateAndResolve(
                declared: [new RaviaPermissionSpec("Camera", weirdUsage)],
                required: [],
                deepLinks: [new RaviaDeepLinkSpec("web-notes", Scheme: "https", Host: "notes.example.com", PathPrefix: weirdPathPrefix, AutoVerify: true)],
                targetPlatform: "android",
                runtimeIdentifier: null,
                isAppleHost: false,
                validateApplePermissions: false,
                applicationId: "com.my-company.notes",
                assemblyName: "MyNotes");

            Assert.False(cfg.HasErrors);
            Assert.Equal("com.my-company.notes", cfg.AppleBundleIdentifier);
            Assert.Equal("com.my_company.notes", cfg.AndroidPackageName);

            // Android manifest & iOS plist parse cleanly via XDocument (proper XML escaping).
            var manifestOpts = new RaviaManifestOptions(weirdTitle, "1.0.0", "1", false, false, false, false);
            string androidXml = RaviaManifestGenerator.GenerateAndroidFullManifest(manifestOpts, cfg);
            XDocument parsedAndroid = XDocument.Parse(androidXml);
            Assert.Equal("com.my_company.notes", parsedAndroid.Root?.Attribute("package")?.Value);
            XNamespace androidNs = "http://schemas.android.com/apk/res/android";
            XElement? appEl = parsedAndroid.Root?.Element("application");
            Assert.Equal(weirdTitle, appEl?.Attribute(androidNs + "label")?.Value);
            Assert.Null(appEl?.Attribute(androidNs + "icon"));
            Assert.Null(appEl?.Attribute(androidNs + "roundIcon"));
            Assert.Null(appEl?.Attribute(androidNs + "theme"));

            // Split HasAndroidIconResources / HasAndroidSplashTheme checks emit only matching attributes.
            XElement? iconsOnlyApp = XDocument.Parse(RaviaManifestGenerator.GenerateAndroidFullManifest(
                manifestOpts with { HasAndroidIconResources = true, HasAndroidSplashTheme = false }, cfg)).Root?.Element("application");
            Assert.Equal("@mipmap/ic_launcher", iconsOnlyApp?.Attribute(androidNs + "icon")?.Value);
            Assert.Equal("@mipmap/ic_launcher_round", iconsOnlyApp?.Attribute(androidNs + "roundIcon")?.Value);
            Assert.Null(iconsOnlyApp?.Attribute(androidNs + "theme"));

            XElement? splashOnlyApp = XDocument.Parse(RaviaManifestGenerator.GenerateAndroidFullManifest(
                manifestOpts with { HasAndroidIconResources = false, HasAndroidSplashTheme = true }, cfg)).Root?.Element("application");
            Assert.Null(splashOnlyApp?.Attribute(androidNs + "icon"));
            Assert.Null(splashOnlyApp?.Attribute(androidNs + "roundIcon"));
            Assert.Equal("@style/Theme.Ravia.Splash", splashOnlyApp?.Attribute(androidNs + "theme")?.Value);

            string iosXml = RaviaManifestGenerator.GenerateIosFullInfoPlist(manifestOpts, cfg);
            XDocument parsedIos = XDocument.Parse(iosXml, LoadOptions.None);
            Assert.Contains("com.my-company.notes", iosXml, StringComparison.Ordinal);
            Assert.Contains(weirdUsage, parsedIos.Descendants("string").Select(static e => e.Value));

            // Android MainActivity.g.cs parses cleanly with zero C# syntax errors!
            var epOpts = new RaviaEntrypointOptions("MyNotes", "MyNotes.App", weirdTitle, cfg.AndroidPackageName, true, true);
            string mainActivityCs = RaviaEntrypointGenerator.GenerateAndroidMainActivity(epOpts, cfg.DeepLinks);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(mainActivityCs, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));
            Assert.Empty(tree.GetDiagnostics());
            Assert.Contains("Name = \"com.my_company.notes.MainActivity\"", mainActivityCs, StringComparison.Ordinal);
            Assert.Contains("AutoVerify = true", mainActivityCs, StringComparison.Ordinal);

            // 3. Java keyword in ApplicationId emits RAV062 on Android.
            RaviaResolvedConfig kwCfg = RaviaPermissionValidator.ValidateAndResolve(
                declared: [],
                required: [],
                deepLinks: [],
                targetPlatform: "android",
                runtimeIdentifier: null,
                isAppleHost: false,
                validateApplePermissions: false,
                applicationId: "com.int.notes",
                assemblyName: "MyNotes");
            Assert.True(kwCfg.HasErrors);
            Assert.Contains(kwCfg.Diagnostics, static d => d.Code == "RAV062" && d.Message.Contains("keyword", StringComparison.OrdinalIgnoreCase));

            // 4. Universal Link entitlements: always written to Ravia.Config.Entitlements.plist;
            //    unprovisioned iOS Device skips CustomEntitlements with RAV064 warning; explicit true/false overrides work.
            string outDir = Path.Combine(tempRoot, "ent-out");
            var engineUnprov = new RecordingBuildEngine();
            var unprovTask = new GenerateRaviaManifestsTask
            {
                BuildEngine = engineUnprov,
                OutputDirectory = outDir,
                TargetPlatform = "ios",
                ApplicationTitle = "Notes",
                ApplicationId = "com.my-company.notes",
                GenerateFullInfoPlist = true,
                IsUnprovisionedIosDevice = true,
                DeepLinks = [CreateTaskItem("web-notes", ("Scheme", "https"), ("Host", "notes.example.com"), ("AutoVerify", "true"))],
            };
            Assert.True(unprovTask.Execute());
            Assert.True(File.Exists(unprovTask.GeneratedEntitlementsPlist));
            Assert.Equal("applinks:notes.example.com", unprovTask.AssociatedDomainsValue);
            Assert.False(unprovTask.ShouldInjectAssociatedDomainsEntitlement);
            Assert.Contains(engineUnprov.Warnings, static w => w.Code == "RAV064");

            var engineSim = new RecordingBuildEngine();
            var simTask = new GenerateRaviaManifestsTask
            {
                BuildEngine = engineSim,
                OutputDirectory = outDir,
                TargetPlatform = "ios",
                ApplicationTitle = "Notes",
                ApplicationId = "com.my-company.notes",
                GenerateFullInfoPlist = true,
                IsUnprovisionedIosDevice = false,
                DeepLinks = [CreateTaskItem("web-notes", ("Scheme", "https"), ("Host", "notes.example.com"))],
            };
            Assert.True(simTask.Execute());
            Assert.True(simTask.ShouldInjectAssociatedDomainsEntitlement);
            Assert.Empty(engineSim.Warnings);

            var engineOptOut = new RecordingBuildEngine();
            var optOutTask = new GenerateRaviaManifestsTask
            {
                BuildEngine = engineOptOut,
                OutputDirectory = outDir,
                TargetPlatform = "ios",
                ApplicationTitle = "Notes",
                ApplicationId = "com.my-company.notes",
                GenerateFullInfoPlist = true,
                IsUnprovisionedIosDevice = true,
                GenerateAssociatedDomainsEntitlement = "false",
                DeepLinks = [CreateTaskItem("web-notes", ("Scheme", "https"), ("Host", "notes.example.com"))],
            };
            Assert.True(optOutTask.Execute());
            Assert.False(optOutTask.ShouldInjectAssociatedDomainsEntitlement);
            Assert.Empty(engineOptOut.Warnings);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── MF5: iOS UILaunchScreen, MauiEssentials ref gate, Desktop lazy deep-link & --smoke-check ordering ──

    [Fact]
    public void IosUILaunchScreen_MauiEssentialsRefGate_DesktopLazyDeepLink_AndSmokeCheckOrdering()
    {
        RaviaResolvedConfig emptyCfg = RaviaPermissionValidator.ValidateAndResolve(
            [], [], [], "ios", null, true, false, "com.acme.zero", "ZeroApp");

        // (a) Zero-asset iOS emits UILaunchScreen <dict />; with storyboard emits UILaunchStoryboardName instead.
        string zeroAssetPlist = RaviaManifestGenerator.GenerateIosFullInfoPlist(
            new RaviaManifestOptions("Zero", "1.0.0", "1", HasIosAssetCatalog: false, HasIosLaunchStoryboard: false, HasAndroidIconResources: false, HasAndroidSplashTheme: false),
            emptyCfg);
        Assert.Contains("<key>UILaunchScreen</key>", zeroAssetPlist, StringComparison.Ordinal);
        Assert.DoesNotContain("UILaunchStoryboardName", zeroAssetPlist, StringComparison.Ordinal);

        string withStoryboardPlist = RaviaManifestGenerator.GenerateIosFullInfoPlist(
            new RaviaManifestOptions("Zero", "1.0.0", "1", HasIosAssetCatalog: true, HasIosLaunchStoryboard: true, HasAndroidIconResources: false, HasAndroidSplashTheme: false),
            emptyCfg);
        Assert.Contains("<key>UILaunchStoryboardName</key>", withStoryboardPlist, StringComparison.Ordinal);
        Assert.Contains("<key>XSAppIconAssets</key>", withStoryboardPlist, StringComparison.Ordinal);
        Assert.DoesNotContain("<key>UILaunchScreen</key>", withStoryboardPlist, StringComparison.Ordinal);

        // (b) MauiEssentials reference gate: false emits zero Ravia.Bridge.MauiEssentials symbols.
        var noMauiOpts = new RaviaEntrypointOptions("ZeroApp", "ZeroApp.App", "Zero", "com.acme.zero", WireMauiEssentials: false, HasDeepLinks: false);
        string iosDelegateNoMaui = RaviaEntrypointGenerator.GenerateIosAppDelegate(noMauiOpts);
        string androidActNoMaui = RaviaEntrypointGenerator.GenerateAndroidMainActivity(noMauiOpts, []);
        Assert.DoesNotContain("MauiEssentials", iosDelegateNoMaui, StringComparison.Ordinal);
        Assert.DoesNotContain("MauiEssentials", androidActNoMaui, StringComparison.Ordinal);

        var withMauiOpts = noMauiOpts with { WireMauiEssentials = true };
        Assert.Contains("UseMauiEssentialsBridge(builder)", RaviaEntrypointGenerator.GenerateIosAppDelegate(withMauiOpts), StringComparison.Ordinal);
        string androidActWithMaui = RaviaEntrypointGenerator.GenerateAndroidMainActivity(withMauiOpts, []);
        Assert.Contains("MauiEssentialsBridge.Init(this, savedInstanceState)", androidActWithMaui, StringComparison.Ordinal);
        Assert.Contains("UseMauiEssentialsBridge(builder)", androidActWithMaui, StringComparison.Ordinal);

        // (c) Desktop Program.g.cs: lazy HostDeepLinkService ONLY when HasDeepLinks=true, and App.Configure before UseSmokeCheck.
        string desktopNoLinks = RaviaEntrypointGenerator.GenerateDesktopProgram(noMauiOpts);
        Assert.DoesNotContain("HostDeepLinkService", desktopNoLinks, StringComparison.Ordinal);
        Assert.DoesNotContain("IDeepLinkHostSource", desktopNoLinks, StringComparison.Ordinal);
        int cfgIdx = desktopNoLinks.IndexOf("ZeroApp.App.Configure(builder);", StringComparison.Ordinal);
        int smokeIdx = desktopNoLinks.IndexOf("builder.UseSmokeCheck(enabled: true);", StringComparison.Ordinal);
        Assert.True(cfgIdx > 0 && smokeIdx > cfgIdx, "App.Configure(builder) must execute before --smoke-check.");

        string desktopWithLinks = RaviaEntrypointGenerator.GenerateDesktopProgram(noMauiOpts with { HasDeepLinks = true });
        Assert.Contains("HostDeepLinkService", desktopWithLinks, StringComparison.Ordinal);
        Assert.Contains("IDeepLinkHostSource", desktopWithLinks, StringComparison.Ordinal);

        // Roslyn-compile both Desktop Program.g.cs variants against real Ravia + Ravia.Bridge + Ravia.Host assemblies!
        string stubApp = "namespace ZeroApp; public static class App { public static void Configure(global::Ravia.RaviaAppBuilder builder) { _ = builder; } }";
        AssertRoslynCompiles("DesktopNoLinksTest", [stubApp, desktopNoLinks], includeWeb: false);
        AssertRoslynCompiles("DesktopWithLinksTest", [stubApp, desktopWithLinks], includeWeb: false);
    }

    // ── MF7: Browser WASM RID/SDK classification, zero false RAV060, Roslyn-compiled Web bootstrap ──

    [Fact]
    public void BrowserWasmTarget_ClassifiesRidAndSdkCorrectly_ZeroFalseRav060_AndEmitsCompleteBootstrap()
    {
        string repoRoot = LocateRepoRoot();

        // 1. Cross-compiled non-Apple RIDs on macOS host NEVER trigger false RAV060.
        Assert.False(RaviaPermissionValidator.IsAppleBuild("", "browser-wasm", isAppleHost: true));
        Assert.False(RaviaPermissionValidator.IsAppleBuild("", "linux-x64", isAppleHost: true));
        Assert.False(RaviaPermissionValidator.IsAppleBuild("", "win-x64", isAppleHost: true));
        Assert.False(RaviaPermissionValidator.IsAppleBuild("browser", "", isAppleHost: true));
        Assert.False(RaviaPermissionValidator.IsAppleBuild("android", "", isAppleHost: true));

        // Apple targets & native macOS builds DO trigger Apple validation.
        Assert.True(RaviaPermissionValidator.IsAppleBuild("ios", "", isAppleHost: false));
        Assert.True(RaviaPermissionValidator.IsAppleBuild("macos", "", isAppleHost: false));
        Assert.True(RaviaPermissionValidator.IsAppleBuild("maccatalyst", "", isAppleHost: false));
        Assert.True(RaviaPermissionValidator.IsAppleBuild("", "", isAppleHost: true));
        Assert.True(RaviaPermissionValidator.IsAppleBuild("", "osx-arm64", isAppleHost: true));

        foreach (string nonAppleRid in new[] { "browser-wasm", "linux-x64", "win-x64" })
        {
            var engine = new RecordingBuildEngine();
            var valTask = new ValidateRaviaPermissionsTask
            {
                BuildEngine = engine,
                TargetPlatform = string.Empty,
                RuntimeIdentifier = nonAppleRid,
                IsAppleHostOverride = "true",
                ValidateApplePermissions = true,
                RequiredPermissions = [CreateTaskItem("Camera", ("Source", "Ravia.Camera"))],
                AssemblyName = "WebNotes",
            };
            Assert.True(valTask.Execute());
            Assert.Empty(engine.Errors);
        }

        // Verify Ravia.App.targets guards desktop NativeAOT/native libs/macOS linker args & Ravia.Diagnostics.targets off Browser WASM.
        string appTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("_RaviaIsWebTarget", appTargets, StringComparison.Ordinal);
        Assert.Contains("$(RuntimeIdentifier)' == 'browser-wasm'", appTargets, StringComparison.Ordinal);
        Assert.Contains("$(UsingMicrosoftNETSdkWebAssembly)' == 'true'", appTargets, StringComparison.Ordinal);
        Assert.Contains("and '$(_RaviaIsWebTarget)' != 'true' and ('$(Configuration)' == 'Debug' or '$(EnableRaviaDiagnostics)' == 'true')", appTargets, StringComparison.Ordinal);
        Assert.DoesNotContain("'$(RaviaTargetPlatform)' == ''", appTargets, StringComparison.Ordinal);

        // 2. GenerateRaviaEntrypointsTask skips Web Program.g.cs when HasRaviaWebReference=false or ejected.
        string tempRoot = CreateTempDir("mf7");
        try
        {
            string outDir = Path.Combine(tempRoot, "web-out");
            var noWebRefTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = new RecordingBuildEngine(),
                OutputDirectory = outDir,
                TargetPlatform = "browser",
                RootNamespace = "WebNotes",
                AppEntryType = "WebNotes.App",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = false,
            };
            Assert.True(noWebRefTask.Execute());
            Assert.Empty(noWebRefTask.GeneratedCompileItems);

            var withWebRefTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = new RecordingBuildEngine(),
                OutputDirectory = outDir,
                TargetPlatform = "browser",
                RootNamespace = "WebNotes",
                AppEntryType = "WebNotes.App",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = true,
                WebRootElementId = "ravia-root",
            };
            Assert.True(withWebRefTask.Execute());
            Assert.Single(withWebRefTask.GeneratedCompileItems);

            string webProgram = File.ReadAllText(withWebRefTask.GeneratedCompileItems[0].ItemSpec);
            Assert.Contains("using Ravia.Web.Bridges;", webProgram, StringComparison.Ordinal);
            Assert.Contains("BrowserWebDomBackend.EnsureModuleLoadedAsync()", webProgram, StringComparison.Ordinal);
            Assert.Contains("BrowserJsInteropBridge.EnsureModuleLoadedAsync()", webProgram, StringComparison.Ordinal);
            Assert.Contains("bridges.RegisterBrowserBridges(interop);", webProgram, StringComparison.Ordinal);
            Assert.Contains("builder.BuildConfiguration()", webProgram, StringComparison.Ordinal);
            Assert.Contains("services: config.Services", webProgram, StringComparison.Ordinal);
            Assert.Contains("webHost.Components.Localization = config.Localization;", webProgram, StringComparison.Ordinal);
            Assert.Contains("config.RootFactory(config.Services ?? bridges)", webProgram, StringComparison.Ordinal);
            Assert.Contains("domBackend.AttachHost(webHost);", webProgram, StringComparison.Ordinal);
            Assert.Contains("webHost.SetWakeupCallback", webProgram, StringComparison.Ordinal);
            Assert.Contains("interop.AttachBridges(bridges", webProgram, StringComparison.Ordinal);
            Assert.Contains("webHost.MountRoot(root, \"ravia-root\");", webProgram, StringComparison.Ordinal);
            Assert.Contains("private static global::Ravia.Web.RaviaWebHost? s_webHost;", webProgram, StringComparison.Ordinal);

            // Roslyn-compile GenerateWebProgram output against real Ravia + Ravia.Bridge + Ravia.Web assemblies!
            string stubWebApp = "namespace WebNotes; public static class App { public static void Configure(global::Ravia.RaviaAppBuilder builder) { _ = builder; } }";
            AssertRoslynCompiles("GeneratedWebProgramTest", [stubWebApp, webProgram], includeWeb: true);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── MF8: Ravia.Cli CNG awareness (shared catalog, precedence, RID-nested obj, strict assets --check) ──

    [Fact]
    public async Task RaviaCli_CngAwareness_SharedCatalog_RidNestedObj_AndStrictAssetsRoundTrip()
    {
        string repoRoot = LocateRepoRoot();
        string tempRoot = CreateTempDir("mf8");
        try
        {
            // 1. PackageMacOsCommand resolves <RaviaPermission> (with <RaviaUsageDescription> winning) & <RaviaDeepLink> (skipping https).
            string appDir = Path.Combine(tempRoot, "MacCngApp");
            Directory.CreateDirectory(Path.Combine(appDir, "Assets"));
            File.Copy(
                Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", "RaviaStarterApp", "Assets", "app-icon.svg"),
                Path.Combine(appDir, "Assets", "app-icon.svg"));

            string csprojPath = Path.Combine(appDir, "MacCngApp.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <AssemblyName>MacCngApp</AssemblyName>
                    <ApplicationTitle>Mac CNG App</ApplicationTitle>
                    <ApplicationId>com.acme.maccng</ApplicationId>
                    <ApplicationDisplayVersion>2.0.0</ApplicationDisplayVersion>
                    <ApplicationVersion>42</ApplicationVersion>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" />
                    <RaviaPermission Include="Camera" UsageDescription="From RaviaPermission" />
                    <RaviaPermission Include="Microphone" UsageDescription="Record voice notes" />
                    <RaviaPermission Include="CustomSensor" IosPlistKey="NSMotionUsageDescription" UsageDescription="Track steps" />
                    <RaviaUsageDescription Include="NSCameraUsageDescription" Text="Explicit override wins" />
                    <RaviaDeepLink Include="mynotes" Host="open" PathPrefix="/notes" />
                    <RaviaDeepLink Include="web" Scheme="https" Host="notes.acme.com" AutoVerify="true" />
                  </ItemGroup>
                </Project>
                """);

            string stubPub = Path.Combine(tempRoot, "pub");
            string outDir = Path.Combine(tempRoot, "bundle-out");
            Directory.CreateDirectory(stubPub);
            File.WriteAllBytes(Path.Combine(stubPub, "MacCngApp"), [0xCF, 0xFA, 0xED, 0xFE]);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var macEnv = LaneEW2DoctorTests.FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            var noOpRunner = new SimpleMockRunner();
            int exitCode = await PackageMacOsCommand.RunAsync(
                ["--project", csprojPath, "--publish-dir", stubPub, "--no-sign", "--out", outDir, "--json"],
                stdout,
                stderr,
                noOpRunner,
                macEnv,
                rasterizerFactory: static () => new CpuStubRasterizer());
            Assert.True(exitCode == 0, stderr.ToString());

            string infoPlistPath = Path.Combine(outDir, "Mac CNG App.app", "Contents", "Info.plist");
            Assert.True(File.Exists(infoPlistPath));
            string plistText = File.ReadAllText(infoPlistPath);
            Assert.Contains("Explicit override wins", plistText, StringComparison.Ordinal);
            Assert.DoesNotContain("From RaviaPermission", plistText, StringComparison.Ordinal);
            Assert.Contains("NSMicrophoneUsageDescription", plistText, StringComparison.Ordinal);
            Assert.Contains("Record voice notes", plistText, StringComparison.Ordinal);
            Assert.Contains("NSMotionUsageDescription", plistText, StringComparison.Ordinal);
            Assert.Contains("<string>mynotes</string>", plistText, StringComparison.Ordinal);
            Assert.DoesNotContain("<string>https</string>", plistText, StringComparison.Ordinal);

            // 2. RunTargetAdapters.ResolveApplicationId resolves RID-nested obj/**/ravia-cng/Info.plist,
            //    AndroidManifest.xml, and artifacts/obj/<App>/.../ravia-cng/Info.plist!
            string iosCngProjDir = Path.Combine(tempRoot, "IosCngRun");
            string ridPlistDir = Path.Combine(iosCngProjDir, "obj", "Debug", "net11.0-ios", "iossimulator-arm64", "ravia-cng");
            Directory.CreateDirectory(ridPlistDir);
            File.WriteAllText(Path.Combine(ridPlistDir, "Info.plist"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>CFBundleIdentifier</key>
                  <string>com.acme.ridnested</string>
                </dict>
                </plist>
                """);

            var iosRunProj = new ResolvedRunProject(
                Target: RunTarget.Ios,
                ProjectPath: Path.Combine(iosCngProjDir, "IosCngRun.csproj"),
                ProjectDirectory: iosCngProjDir,
                TargetFramework: "net11.0-ios",
                AssemblyName: "IosCngRun",
                ApplicationId: null,
                ApplicationTitle: "IosCngRun",
                IsWebAssembly: false,
                UseArtifactsOutput: false,
                WatchRoots: [iosCngProjDir]);
            Assert.Equal("com.acme.ridnested", RunTargetAdapters.ResolveApplicationId(iosRunProj));

            // Android CNG manifest discovery
            string androidCngDir = Path.Combine(tempRoot, "AndroidCngRun");
            string androidManifestDir = Path.Combine(androidCngDir, "obj", "Debug", "net11.0-android", "ravia-cng");
            Directory.CreateDirectory(androidManifestDir);
            File.WriteAllText(Path.Combine(androidManifestDir, "AndroidManifest.xml"), """
                <?xml version="1.0" encoding="utf-8"?>
                <manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.acme.android_cng" />
                """);
            var androidRunProj = iosRunProj with
            {
                ProjectPath = Path.Combine(androidCngDir, "AndroidCngRun.csproj"),
                ProjectDirectory = androidCngDir,
                Target = RunTarget.Android,
                TargetFramework = "net11.0-android",
                AssemblyName = "AndroidCngRun",
            };
            Assert.Equal("com.acme.android_cng", RunTargetAdapters.ResolveApplicationId(androidRunProj));

            // Artifacts output (artifacts/obj/<AssemblyName>/.../ravia-cng/Info.plist)
            string artWs = Path.Combine(tempRoot, "ArtWs");
            string artProjDir = Path.Combine(artWs, "src", "ArtApp");
            string artPlistDir = Path.Combine(artWs, "artifacts", "obj", "ArtApp", "debug_net11.0-ios_iossimulator-arm64", "ravia-cng");
            Directory.CreateDirectory(artProjDir);
            Directory.CreateDirectory(artPlistDir);
            File.WriteAllText(Path.Combine(artPlistDir, "Info.plist"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>CFBundleIdentifier</key>
                  <string>com.acme.artifactsobj</string>
                </dict>
                </plist>
                """);
            var artRunProj = iosRunProj with
            {
                ProjectPath = Path.Combine(artProjDir, "ArtApp.csproj"),
                ProjectDirectory = artProjDir,
                AssemblyName = "ArtApp",
                UseArtifactsOutput = true,
            };
            Assert.Equal("com.acme.artifactsobj", RunTargetAdapters.ResolveApplicationId(artRunProj));

            // 2b. Android hyphenated ApplicationId normalization, tracked manifest override, omitted ApplicationId CNG fallback,
            //     and LaunchAndroidAppAsync post-build re-resolution!
            string hyphenDir = Path.Combine(tempRoot, "HyphenAndroid");
            Directory.CreateDirectory(hyphenDir);
            var hyphenAndroidProj = androidRunProj with
            {
                ProjectPath = Path.Combine(hyphenDir, "HyphenAndroid.csproj"),
                ProjectDirectory = hyphenDir,
                AssemblyName = "HyphenAndroid",
                ApplicationId = "com.my-company.notes",
            };
            Assert.Equal("com.my_company.notes", RunTargetAdapters.ResolveApplicationId(hyphenAndroidProj));

            // Tracked user Platforms/Android/AndroidManifest.xml overrides package even when ApplicationId is set.
            string trackedDir = Path.Combine(hyphenDir, "Platforms", "Android");
            Directory.CreateDirectory(trackedDir);
            File.WriteAllText(Path.Combine(trackedDir, "AndroidManifest.xml"), """
                <?xml version="1.0" encoding="utf-8"?>
                <manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.custom.override" />
                """);
            Assert.Equal("com.custom.override", RunTargetAdapters.ResolveApplicationId(hyphenAndroidProj));

            // Omitted ApplicationId + no tracked/intermediate manifests + App.cs present -> CNG fallback ApplicationId.
            string omittedDir = Path.Combine(tempRoot, "OmittedAppId");
            Directory.CreateDirectory(omittedDir);
            File.WriteAllText(Path.Combine(omittedDir, "App.cs"), "namespace OmittedAppId; public static class App { }");
            var omittedAndroidProj = androidRunProj with
            {
                ProjectPath = Path.Combine(omittedDir, "OmittedAppId.csproj"),
                ProjectDirectory = omittedDir,
                AssemblyName = "My-ZApp",
                ApplicationId = null,
            };
            Assert.Equal("com.companyname.myzapp", RunTargetAdapters.ResolveApplicationId(omittedAndroidProj));

            // LaunchAndroidAppAsync re-resolves ApplicationId after BuildAndInstallAndroidAsync generates ravia-cng/AndroidManifest.xml.
            var preBuildPlan = new RunTargetPlan(
                Project: omittedAndroidProj,
                Device: new SelectedRunDevice(RunTarget.Android, "emulator-5554", "Pixel"),
                Options: new RunCommandOptions
                {
                    ProjectPath = omittedAndroidProj.ProjectPath,
                    Target = RunTarget.Android,
                    Configuration = "Debug",
                    NoHotReload = true,
                    NoTunnel = true,
                    NoLogs = true,
                    NonInteractive = true,
                },
                TunnelMode: "none",
                HostDiagnosticsPort: null,
                DeviceDiagnosticsPort: null,
                HotReloadEnabled: false,
                ApplicationId: "com.companyname.myzapp",
                SimulatorRid: null,
                Commands: [],
                Warnings: []);
            string postBuildCngDir = Path.Combine(omittedDir, "obj", "Debug", "net11.0-android", "ravia-cng");
            Directory.CreateDirectory(postBuildCngDir);
            File.WriteAllText(Path.Combine(postBuildCngDir, "AndroidManifest.xml"), """
                <?xml version="1.0" encoding="utf-8"?>
                <manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.acme.post_build_pkg" />
                """);
            var recordingRunner = new RecordingProcessRunner();
            (bool launchOk, string? launchErr) = await RunTargetAdapters.LaunchAndroidAppAsync(preBuildPlan, recordingRunner, CancellationToken.None);
            Assert.True(launchOk, launchErr);
            (string FileName, string[] Args) launchCall = Assert.Single(recordingRunner.Calls);
            Assert.Equal("adb", launchCall.FileName);
            Assert.Contains("com.acme.post_build_pkg", launchCall.Args);

            // 3. AssetsGenerator.VerifyAssets strictly fails before generate with actionable hint, passes after generate.
            string starterCopy = Path.Combine(tempRoot, "StarterVerify");
            CopyDirectory(Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", "RaviaStarterApp"), starterCopy);
            string starterCsproj = Path.Combine(starterCopy, "RaviaStarterApp.csproj");

            var checkOut1 = new StringWriter();
            var checkErr1 = new StringWriter();
            int preGenCheck = await AssetsCommand.RunAsync(
                ["--check", "--project", starterCsproj],
                checkOut1,
                checkErr1,
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
            Assert.Equal(1, preGenCheck);
            Assert.Contains("run 'ravia assets generate'", checkOut1.ToString() + checkErr1.ToString(), StringComparison.OrdinalIgnoreCase);

            int genExit = await AssetsCommand.RunAsync(
                ["generate", "--project", starterCsproj],
                new StringWriter(),
                new StringWriter(),
                CancellationToken.None,
                rasterizerFactory: static () => new CpuStubRasterizer());
            Assert.Equal(0, genExit);

            int postGenCheck = await AssetsCommand.RunAsync(
                ["--check", "--project", starterCsproj],
                new StringWriter(),
                new StringWriter(),
                CancellationToken.None,
                rasterizerFactory: static () => throw new InvalidOperationException("No GPU in --check"));
            Assert.Equal(0, postGenCheck);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── Additional coverage: Catalog, Validators, Diagnostics (RAV062), Nuspec & Plugin Props ──

    [Fact]
    public void CatalogValidators_CustomPermissions_AndPackagingContracts_AreComprehensive()
    {
        // All 24 standard definitions + Biometrics alias.
        Assert.Equal(24, RaviaPermissionCatalog.StandardDefinitions.Count);
        Assert.True(RaviaPermissionCatalog.TryGetStandard("Biometrics", out RaviaPermissionDefinition? bio));
        Assert.Equal("FaceId", bio!.Name);
        Assert.False(RaviaPermissionCatalog.TryGetStandard("   ", out _));

        // Identifier validators.
        Assert.True(RaviaPermissionCatalog.IsValidApplePlistKey("NSCameraUsageDescription"));
        Assert.False(RaviaPermissionCatalog.IsValidApplePlistKey("1BadKey"));
        Assert.False(RaviaPermissionCatalog.IsValidApplePlistKey("Bad Key!"));

        Assert.True(RaviaPermissionCatalog.IsValidAndroidPermission("android.permission.CAMERA"));
        Assert.False(RaviaPermissionCatalog.IsValidAndroidPermission("CAMERA"));
        Assert.False(RaviaPermissionCatalog.IsValidAndroidPermission("android.1bad"));

        Assert.True(RaviaPermissionCatalog.IsValidUrlScheme("my+app-1.0"));
        Assert.False(RaviaPermissionCatalog.IsValidUrlScheme("1app"));
        Assert.False(RaviaPermissionCatalog.IsValidUrlScheme("my_app"));

        Assert.True(RaviaPermissionCatalog.IsValidHost("notes.acme.com"));
        Assert.True(RaviaPermissionCatalog.IsValidHost("*.acme.com"));
        Assert.False(RaviaPermissionCatalog.IsValidHost("-bad.com"));
        Assert.False(RaviaPermissionCatalog.IsValidHost("bad..com"));

        Assert.True(RaviaPermissionCatalog.IsValidCSharpTypeName("global::MyNotes.App"));
        Assert.False(RaviaPermissionCatalog.IsValidCSharpTypeName("1Invalid.App"));

        // Fallback ApplicationId synthesis & leading digit / Java keyword guard.
        Assert.Equal("com.companyname.mynotes", RaviaPermissionCatalog.ResolveFallbackApplicationId("My-Notes!"));
        Assert.Equal("com.companyname.app123", RaviaPermissionCatalog.ResolveFallbackApplicationId("123"));
        Assert.Equal("com.companyname.app", RaviaPermissionCatalog.ResolveFallbackApplicationId(""));
        Assert.Equal("com.companyname.appclass", RaviaPermissionCatalog.ResolveFallbackApplicationId("Class"));
        Assert.Equal("com.companyname.appint", RaviaPermissionCatalog.ResolveFallbackApplicationId("int"));

        Assert.False(RaviaPermissionCatalog.TryNormalizeAndroidPackageName("single", out _, out _));
        Assert.False(RaviaPermissionCatalog.TryNormalizeAndroidPackageName("com.1digit.app", out _, out _));
        Assert.False(RaviaPermissionCatalog.TryNormalizeAndroidPackageName("com..app", out _, out _));

        // Invalid non-empty AndroidMaxSdkVersion metadata emits RAV062 on both ValidateRaviaPermissionsTask and GenerateRaviaManifestsTask.
        foreach (string badMaxSdk in new[] { "abc", "0", "-5" })
        {
            var badSdkEngine = new RecordingBuildEngine();
            var badSdkValidate = new ValidateRaviaPermissionsTask
            {
                BuildEngine = badSdkEngine,
                TargetPlatform = "android",
                AssemblyName = "TestApp",
                ApplicationId = "com.acme.test",
                Permissions = [CreateTaskItem("CustomStorage", ("AndroidPermission", "android.permission.READ_EXTERNAL_STORAGE"), ("AndroidMaxSdkVersion", badMaxSdk))],
            };
            Assert.False(badSdkValidate.Execute());
            Assert.Contains(badSdkEngine.Errors, static e => e.Code == "RAV062" && e.Message is not null && e.Message.Contains("AndroidMaxSdkVersion", StringComparison.Ordinal));
        }

        var goodSdkEngine = new RecordingBuildEngine();
        var goodSdkValidate = new ValidateRaviaPermissionsTask
        {
            BuildEngine = goodSdkEngine,
            TargetPlatform = "android",
            AssemblyName = "TestApp",
            ApplicationId = "com.acme.test",
            Permissions = [CreateTaskItem("CustomStorage", ("AndroidPermission", "android.permission.READ_EXTERNAL_STORAGE"), ("AndroidMaxSdkVersion", "32"))],
        };
        Assert.True(goodSdkValidate.Execute());
        Assert.Empty(goodSdkEngine.Errors);

        // RAV062 validation errors for unknown permission, bad custom keys, bad deep links, invalid entry type.
        RaviaResolvedConfig badCfg = RaviaPermissionValidator.ValidateAndResolve(
            declared:
            [
                new RaviaPermissionSpec(""),
                new RaviaPermissionSpec("TotallyUnknown"),
                new RaviaPermissionSpec("BadCustom", UsageDescription: "desc", IosPlistKey: "1bad", AndroidPermission: "no_dots"),
                new RaviaPermissionSpec("CustomOk", UsageDescription: "Use NFC", IosPlistKey: "NFCReaderUsageDescription", AndroidPermission: "android.permission.NFC", IosBackgroundMode: "bluetooth-central"),
                new RaviaPermissionSpec("PhotoLibrary", UsageDescription: "Pick photos"),
                new RaviaPermissionSpec("CustomUnboundedStorage", AndroidPermission: "android.permission.READ_EXTERNAL_STORAGE"),
            ],
            required: [new RaviaRequiredPermissionSpec("UnknownReq", "ThirdParty")],
            deepLinks:
            [
                new RaviaDeepLinkSpec("1badscheme"),
                new RaviaDeepLinkSpec("badhost", Scheme: "myapp", Host: "bad..host"),
                new RaviaDeepLinkSpec("httpnohost", Scheme: "https"),
                new RaviaDeepLinkSpec("badprefix", Scheme: "myapp", PathPrefix: "no-leading-slash"),
                new RaviaDeepLinkSpec("badpath", Scheme: "myapp", Path: "no-leading-slash"),
            ],
            targetPlatform: "ios",
            runtimeIdentifier: null,
            isAppleHost: true,
            validateApplePermissions: true,
            applicationId: "com.acme.test",
            assemblyName: "TestApp");

        Assert.True(badCfg.HasErrors);
        Assert.True(badCfg.Diagnostics.Count(static d => d.Code == "RAV062") >= 8);
        Assert.Equal("Use NFC", badCfg.AppleUsageDescriptions["NFCReaderUsageDescription"]);
        Assert.Contains("bluetooth-central", badCfg.AppleBackgroundModes);
        // Unbounded READ_EXTERNAL_STORAGE dropped MaxSdkVersion=32 from PhotoLibrary!
        AndroidPermissionEntry storage = Assert.Single(badCfg.AndroidPermissions, static p => p.Name == "android.permission.READ_EXTERNAL_STORAGE");
        Assert.Null(storage.MaxSdkVersion);

        // Invalid AppEntryType emits RAV062 from GenerateRaviaEntrypointsTask.
        var badEntryEngine = new RecordingBuildEngine();
        var badEntryTask = new GenerateRaviaEntrypointsTask
        {
            BuildEngine = badEntryEngine,
            OutputDirectory = Path.Combine(Path.GetTempPath(), "ravia_unused_" + Guid.NewGuid().ToString("N")),
            TargetPlatform = "",
            AppEntryType = "123Invalid..Type",
            GenerateDesktopEntrypoint = true,
        };
        Assert.False(badEntryTask.Execute());
        Assert.Contains(badEntryEngine.Errors, static e => e.Code == "RAV062");

        // Verify Ravia.App.nuspec packs Ravia.App.Tasks.dll under tasks/net11.0/ and flows BuildTransitive for MauiEssentials.
        string repoRoot = LocateRepoRoot();
        string nuspec = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "Ravia.App.nuspec"));
        Assert.Contains("target=\"tasks/net11.0/Ravia.App.Tasks.dll\"", nuspec, StringComparison.Ordinal);
        Assert.Contains("target=\"buildTransitive/Ravia.App.Cng.targets\"", nuspec, StringComparison.Ordinal);
        Assert.Contains("id=\"Ravia.Bridge.MauiEssentials\" version=\"$version$\" exclude=\"Analyzers\"", nuspec, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"Ravia.Bridge.MauiEssentials\" version=\"$version$\" exclude=\"Build,Analyzers\"", nuspec, StringComparison.Ordinal);

        // Verify all 4 first-party plugins ship buildTransitive/*.props + _RaviaGetExportedRequiredPermissions.
        foreach (string plugin in new[] { "Ravia.Camera", "Ravia.Audio", "Ravia.PushNotifications", "Ravia.Bridge.MauiEssentials" })
        {
            Assert.True(File.Exists(Path.Combine(repoRoot, "src", plugin, "buildTransitive", plugin + ".props")));
            string csproj = File.ReadAllText(Path.Combine(repoRoot, "src", plugin, plugin + ".csproj"));
            Assert.Contains("_RaviaGetExportedRequiredPermissions", csproj, StringComparison.Ordinal);
            Assert.Contains($"buildTransitive/{plugin}.props", csproj, StringComparison.Ordinal);
        }
    }

    private static void AssertRoslynCompiles(string assemblyName, string[] sources, bool includeWeb)
    {
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Console).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Task).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Collections").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.ComponentModel").Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaBridgeServices).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Ravia.Navigation.NavigationController).Assembly.Location),
        };

        if (includeWeb)
        {
            refs.Add(MetadataReference.CreateFromFile(typeof(RaviaWebHost).Assembly.Location));
        }
        else
        {
            refs.Add(MetadataReference.CreateFromFile(typeof(RaviaApp).Assembly.Location));
        }

        SyntaxTree[] trees = sources
            .Select(static s => CSharpSyntaxTree.ParseText(s, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)))
            .ToArray();

        CSharpCompilation comp = CSharpCompilation.Create(
            assemblyName,
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        var emit = comp.Emit(peStream);
        Diagnostic[] failures = emit.Diagnostics
            .Where(static d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .ToArray();
        Assert.True(emit.Success && failures.Length == 0, string.Join('\n', failures.Select(static d => d.ToString())));
    }

    private static ITaskItem CreateTaskItem(string itemSpec, params (string Key, string Value)[] metadata)
    {
        var item = new TestTaskItem(itemSpec);
        for (int i = 0; i < metadata.Length; i++)
        {
            item.SetMetadata(metadata[i].Key, metadata[i].Value);
        }

        return item;
    }

    private static string LocateRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(Path.Combine(cur, "RaviaUi.slnx")))
            {
                return cur;
            }

            cur = Path.GetDirectoryName(cur);
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx.");
    }

    private static string CreateTempDir(string suffix)
    {
        string tempRoot = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() &&
            (tempRoot.StartsWith("/var/", StringComparison.Ordinal) || tempRoot.StartsWith("/tmp/", StringComparison.Ordinal)))
        {
            tempRoot = "/private" + tempRoot;
        }

        string path = Path.Combine(tempRoot, $"ravia_e4a_{suffix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupTempDir(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            string name = Path.GetFileName(dir);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectory(dir, Path.Combine(destDir, name));
        }
    }

    private sealed class RecordingBuildEngine : IBuildEngine
    {
        public List<BuildErrorEventArgs> Errors { get; } = new();
        public List<BuildWarningEventArgs> Warnings { get; } = new();
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => string.Empty;
        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) => true;
        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);
        public void LogMessageEvent(BuildMessageEventArgs e) { }
        public void LogWarningEvent(BuildWarningEventArgs e) => Warnings.Add(e);
    }

    private sealed class TestTaskItem(string itemSpec) : ITaskItem
    {
        private readonly Dictionary<string, string> _meta = new(StringComparer.OrdinalIgnoreCase);
        public string ItemSpec { get; set; } = itemSpec;
        public ICollection MetadataNames => _meta.Keys;
        public int MetadataCount => _meta.Count;
        public IDictionary CloneCustomMetadata() => new Dictionary<string, string>(_meta, StringComparer.OrdinalIgnoreCase);
        public void CopyMetadataTo(ITaskItem destinationItem)
        {
            foreach (KeyValuePair<string, string> kv in _meta)
            {
                destinationItem.SetMetadata(kv.Key, kv.Value);
            }
        }
        public string GetMetadata(string metadataName) => _meta.TryGetValue(metadataName, out string? v) ? v : string.Empty;
        public void RemoveMetadata(string metadataName) => _meta.Remove(metadataName);
        public void SetMetadata(string metadataName, string metadataValue) => _meta[metadataName] = metadataValue;
    }

    private sealed class SimpleMockRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            _ = fileName;
            _ = arguments;
            _ = ct;
            return Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
        }
    }

    private sealed class RecordingProcessRunner : IProcessCommandRunner
    {
        public List<(string FileName, string[] Args)> Calls { get; } = new();

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            _ = ct;
            Calls.Add((fileName, [.. arguments]));
            return Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
        }
    }

    private sealed class CpuStubRasterizer : ISvgAssetRasterizer
    {
        public byte[] RenderPng(
            ReadOnlySpan<byte> svgUtf8Bytes,
            int canvasSizePx,
            int artworkBoxPx,
            AssetCompositionKind composition,
            byte bgR,
            byte bgG,
            byte bgB)
        {
            byte[] rgba = new byte[canvasSizePx * canvasSizePx * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = bgR;
                rgba[i + 1] = bgG;
                rgba[i + 2] = bgB;
                rgba[i + 3] = 255;
            }

            return IcnsWriter.EncodeOpaqueRgb24Png(new RgbaImage(canvasSizePx, canvasSizePx, rgba), bgR, bgG, bgB);
        }

        public void Dispose() { }
    }
}
