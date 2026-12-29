using System.Collections;
using System.Diagnostics;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Ravia.App.Cng;
using Ravia.Bridge;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Integration.Tests;

/// <summary>
/// Wave 4A — Slice E4a (<c>M11b</c>) Zero-<c>Platforms/</c> CNG Entrypoints &amp; MSBuild Config Plugins
/// unit and MSBuild E2E tests covering Must-Fail scenarios <c>MF1</c>–<c>MF8</c>.
/// </summary>
[Collection("M4d1DiagnosticsNonParallel")]
[Trait("Group", "cng")]
[Trait("Requires", "AppTasks")]
public sealed partial class LaneEW4aCngConfigPluginsTests(ITestOutputHelper log)
{
    // ── MF1: RAV060 ProjectReference (1-hop & 2-hop) + RaviaPermission / root-dict-only Info.plist ──

    [Fact]
    public async Task Rav060_ProjectReferencePluginPropagation_FailsFast_AndHonorsRaviaPermissionOrRootPlistOnly()
    {
        string repoRoot = LocateRepoRoot();
        _ = BuiltFixtures.Get("AppTasks"); // Ravia.App.Cng.targets loads the Release build tasks.

        string tempRoot = CreateTempDir("mf1");
        try
        {
            // 1. Direct <ProjectReference> to Ravia.Camera (missing UsageDescription -> RAV060 on macOS Apple host).
            string appDir = Path.Combine(tempRoot, "CamApp");
            Directory.CreateDirectory(appDir);
            WriteMinimalCngAppFiles(appDir, "CamApp");

            string camCsproj = Path.Combine(repoRoot, "src", "Ravia.Camera", "Ravia.Camera.csproj");
            string audioCsproj = Path.Combine(repoRoot, "src", "Ravia.Audio", "Ravia.Audio.csproj");
            string pushCsproj = Path.Combine(repoRoot, "src", "Ravia.PushNotifications", "Ravia.PushNotifications.csproj");
            string appCsprojPath = Path.Combine(appDir, "CamApp.csproj");

            WriteCngCsproj(
                appCsprojPath,
                repoRoot,
                "CamApp",
                extraItems: $"""<ProjectReference Include="{camCsproj}" />""");

            if (OperatingSystem.IsMacOS())
            {
                (int failExit, string failOut) = await RunDotnetAsync(["build", appCsprojPath, "-f", "net11.0", "-nr:false", "--no-restore"], appDir);
                if (failOut.Contains("assets.json", StringComparison.OrdinalIgnoreCase) || failOut.Contains("NU1004", StringComparison.OrdinalIgnoreCase))
                {
                    (failExit, failOut) = await RunDotnetAsync(["build", appCsprojPath, "-f", "net11.0", "-nr:false"], appDir);
                }

                Assert.NotEqual(0, failExit);
                Assert.Contains("RAV060", failOut, StringComparison.Ordinal);
                Assert.Contains("Camera", failOut, StringComparison.Ordinal);
                Assert.Contains("Ravia.Camera", failOut, StringComparison.Ordinal);
                Assert.Contains("NSCameraUsageDescription", failOut, StringComparison.Ordinal);

                // 2. Satisfy via <RaviaPermission Include="Camera" UsageDescription="Scan QR" /> -> builds cleanly!
                WriteCngCsproj(
                    appCsprojPath,
                    repoRoot,
                    "CamApp",
                    extraItems: $"""
                        <ProjectReference Include="{camCsproj}" />
                        <ProjectReference Include="{audioCsproj}" />
                        <ProjectReference Include="{pushCsproj}" />
                        <RaviaPermission Include="Camera" UsageDescription="Scan QR codes." />
                        """);
                (int okExit, string okOut) = await RunDotnetAsync(["build", appCsprojPath, "-f", "net11.0", "-nr:false"], appDir);
                Assert.True(okExit == 0, okOut);
                Assert.DoesNotContain("RAV060", okOut, StringComparison.Ordinal);

                // 3. 2-hop <ProjectReference>: TwoHopApp -> SharedLib (imports Ravia.App.targets as Library) -> Ravia.Camera.
                string sharedDir = Path.Combine(tempRoot, "SharedLib");
                Directory.CreateDirectory(sharedDir);
                string sharedCsproj = Path.Combine(sharedDir, "SharedLib.csproj");
                File.WriteAllText(sharedCsproj, $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                        <RaviaAppRole>Library</RaviaAppRole>
                        <RaviaRepoRoot>{repoRoot}</RaviaRepoRoot>
                      </PropertyGroup>
                      <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.props" />
                      <ItemGroup>
                        <ProjectReference Include="{camCsproj}" />
                      </ItemGroup>
                      <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.targets" />
                    </Project>
                    """);
                File.WriteAllText(Path.Combine(sharedDir, "Marker.cs"), "namespace SharedLib; public static class Marker { }");

                string twoHopDir = Path.Combine(tempRoot, "TwoHopApp");
                Directory.CreateDirectory(twoHopDir);
                WriteMinimalCngAppFiles(twoHopDir, "TwoHopApp");
                string twoHopCsproj = Path.Combine(twoHopDir, "TwoHopApp.csproj");
                WriteCngCsproj(
                    twoHopCsproj,
                    repoRoot,
                    "TwoHopApp",
                    extraItems: $"""<ProjectReference Include="{sharedCsproj}" />""");

                (int twoHopFail, string twoHopOut) = await RunDotnetAsync(["build", twoHopCsproj, "-f", "net11.0", "-nr:false"], twoHopDir);
                Assert.NotEqual(0, twoHopFail);
                Assert.Contains("RAV060", twoHopOut, StringComparison.Ordinal);
                Assert.Contains("Ravia.Camera", twoHopOut, StringComparison.Ordinal);

                // 4. Ravia.Audio feature gate: RaviaAudioCapture=true triggers RAV060 for Microphone; default playback-only does not.
                WriteCngCsproj(
                    appCsprojPath,
                    repoRoot,
                    "CamApp",
                    extraProperties: "<RaviaAudioCapture>true</RaviaAudioCapture>",
                    extraItems: $"""<ProjectReference Include="{audioCsproj}" />""");
                (int micFail, string micOut) = await RunDotnetAsync(["build", appCsprojPath, "-f", "net11.0", "-nr:false"], appDir);
                Assert.NotEqual(0, micFail);
                Assert.Contains("RAV060", micOut, StringComparison.Ordinal);
                Assert.Contains("Microphone", micOut, StringComparison.Ordinal);
                Assert.Contains("NSMicrophoneUsageDescription", micOut, StringComparison.Ordinal);

                // 4b. Legacy/--split app with RaviaGenerateEntrypoints=false (no App.cs, no direct RaviaPermission/DeepLink)
                //     MUST still collect <ProjectReference> permissions and fail fast with RAV060!
                string legacyDir = Path.Combine(tempRoot, "LegacySplitCamApp");
                Directory.CreateDirectory(legacyDir);
                File.WriteAllText(Path.Combine(legacyDir, "Program.cs"), "namespace LegacySplitCamApp; internal static class Program { public static int Main() => 0; }");
                string legacyCsproj = Path.Combine(legacyDir, "LegacySplitCamApp.csproj");
                WriteCngCsproj(
                    legacyCsproj,
                    repoRoot,
                    "LegacySplitCamApp",
                    extraProperties: "<RaviaGenerateEntrypoints>false</RaviaGenerateEntrypoints>",
                    extraItems: $"""<ProjectReference Include="{camCsproj}" />""");
                (int legacyFail, string legacyOut) = await RunDotnetAsync(["build", legacyCsproj, "-f", "net11.0", "-nr:false"], legacyDir);
                Assert.NotEqual(0, legacyFail);
                Assert.Contains("RAV060", legacyOut, StringComparison.Ordinal);
                Assert.Contains("Camera", legacyOut, StringComparison.Ordinal);
                Assert.Contains("Ravia.Camera", legacyOut, StringComparison.Ordinal);
                Assert.Contains("NSCameraUsageDescription", legacyOut, StringComparison.Ordinal);
            }

            // 5. Ejected Info.plist root-dict vs nested sub-dict check (always runs cross-platform via validator & task).
            string nestedPlistPath = Path.Combine(tempRoot, "Nested.Info.plist");
            File.WriteAllText(nestedPlistPath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>SomeNestedDict</key>
                  <dict>
                    <key>NSCameraUsageDescription</key>
                    <string>Should NOT satisfy root TCC check</string>
                  </dict>
                </dict>
                </plist>
                """);

            RaviaResolvedConfig nestedRes = RaviaPermissionValidator.ValidateAndResolve(
                declared: [],
                required: [new RaviaRequiredPermissionSpec("Camera", "Ravia.Camera")],
                deepLinks: [],
                targetPlatform: "ios",
                runtimeIdentifier: null,
                isAppleHost: true,
                validateApplePermissions: true,
                applicationId: "com.acme.cam",
                assemblyName: "CamApp",
                existingUserInfoPlistPath: nestedPlistPath);
            Assert.True(nestedRes.HasErrors);
            Assert.Contains(nestedRes.Diagnostics, static d => d.Code == "RAV060" && d.Message.Contains("NSCameraUsageDescription", StringComparison.Ordinal));

            string rootPlistPath = Path.Combine(tempRoot, "Root.Info.plist");
            File.WriteAllText(rootPlistPath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>NSCameraUsageDescription</key>
                  <string>Root-level camera usage description</string>
                </dict>
                </plist>
                """);

            RaviaResolvedConfig rootRes = RaviaPermissionValidator.ValidateAndResolve(
                declared: [],
                required: [new RaviaRequiredPermissionSpec("Camera", "Ravia.Camera")],
                deepLinks: [],
                targetPlatform: "ios",
                runtimeIdentifier: null,
                isAppleHost: true,
                validateApplePermissions: true,
                applicationId: "com.acme.cam",
                assemblyName: "CamApp",
                existingUserInfoPlistPath: rootPlistPath);
            Assert.False(rootRes.HasErrors);

            // 6. BackgroundAudio + MauiEssentials non-TCC defaults (NetworkState, Vibrate) emit 0 false RAV060.
            RaviaResolvedConfig audioBgRes = RaviaPermissionValidator.ValidateAndResolve(
                declared: [],
                required:
                [
                    new RaviaRequiredPermissionSpec("NetworkState", "Ravia.Bridge.MauiEssentials"),
                    new RaviaRequiredPermissionSpec("Vibrate", "Ravia.Bridge.MauiEssentials"),
                    new RaviaRequiredPermissionSpec("BackgroundAudio", "Ravia.Audio"),
                    new RaviaRequiredPermissionSpec("BackgroundAudio", "Ravia.Audio"), // duplicate dedup check
                ],
                deepLinks: [],
                targetPlatform: "ios",
                runtimeIdentifier: null,
                isAppleHost: true,
                validateApplePermissions: true,
                applicationId: "com.acme.audio",
                assemblyName: "AudioApp");
            Assert.False(audioBgRes.HasErrors);
            Assert.Contains("audio", audioBgRes.AppleBackgroundModes);
            Assert.Contains(audioBgRes.AndroidPermissions, static p => p.Name == "android.permission.FOREGROUND_SERVICE");
            Assert.Contains(audioBgRes.AndroidPermissions, static p => p.Name == "android.permission.FOREGROUND_SERVICE_MEDIA_PLAYBACK");
            Assert.Contains(audioBgRes.AndroidPermissions, static p => p.Name == "android.permission.ACCESS_NETWORK_STATE");
            Assert.Contains(audioBgRes.AndroidPermissions, static p => p.Name == "android.permission.VIBRATE");
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── MF2: Per-file eject pruning + split Info.plist scalar/array union merges + Android overlay ──

    [Fact]
    public async Task PerFileEject_PrunesStaleStubs_AndMergesUserPlistScalarsAndArrayUnions()
    {
        string repoRoot = LocateRepoRoot();
        _ = BuiltFixtures.Get("AppTasks"); // Ravia.App.Cng.targets loads the Release build tasks.

        string tempRoot = CreateTempDir("mf2");
        try
        {
            // 1. Build zero-Platforms desktop CNG app -> Program.g.cs generated.
            string appDir = Path.Combine(tempRoot, "EjectApp");
            Directory.CreateDirectory(appDir);
            WriteMinimalCngAppFiles(appDir, "EjectApp");
            string csproj = Path.Combine(appDir, "EjectApp.csproj");
            WriteCngCsproj(csproj, repoRoot, "EjectApp");

            (int firstExit, string firstOut) = await RunDotnetAsync(["build", csproj, "-f", "net11.0", "-nr:false"], appDir);
            Assert.True(firstExit == 0, firstOut);
            string generatedProgram = Path.Combine(appDir, "obj", "Debug", "net11.0", "ravia-cng", "Program.g.cs");
            Assert.True(File.Exists(generatedProgram), $"Expected {generatedProgram}");

            // 2. Eject Platforms/Desktop/Program.cs and rebuild WITHOUT dotnet clean -> Program.g.cs pruned, zero duplicate Main errors!
            string ejectedDir = Path.Combine(appDir, "Platforms", "Desktop");
            Directory.CreateDirectory(ejectedDir);
            File.WriteAllText(Path.Combine(ejectedDir, "Program.cs"), """
                using Ravia;
                using Ravia.Host;
                namespace EjectApp;
                internal static class CustomProgram
                {
                    public static int Main(string[] args)
                    {
                        _ = args;
                        RaviaAppBuilder builder = RaviaAppBuilder.Create();
                        App.Configure(builder);
                        return RaviaApp.Run(builder);
                    }
                }
                """);

            (int secondExit, string secondOut) = await RunDotnetAsync(["build", csproj, "-f", "net11.0", "-nr:false"], appDir);
            Assert.True(secondExit == 0, secondOut);
            Assert.False(File.Exists(generatedProgram), "Stale Program.g.cs should be pruned after ejecting Platforms/Desktop/Program.cs.");

            // 3. Ejected iOS Info.plist merge: preserve user NSCameraUsageDescription, add NSLocationWhenInUseUsageDescription,
            //    and union UIBackgroundModes [fetch, audio] + CFBundleURLTypes [legacy, mynotes].
            string userPlistPath = Path.Combine(tempRoot, "User.Info.plist");
            File.WriteAllText(userPlistPath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>NSCameraUsageDescription</key>
                  <string>User custom camera reason</string>
                  <key>UIBackgroundModes</key>
                  <array>
                    <string>fetch</string>
                  </array>
                  <key>CFBundleURLTypes</key>
                  <array>
                    <dict>
                      <key>CFBundleURLName</key>
                      <string>com.acme.legacy</string>
                      <key>CFBundleURLSchemes</key>
                      <array>
                        <string>legacy</string>
                      </array>
                    </dict>
                  </array>
                </dict>
                </plist>
                """);

            string iosOutDir = Path.Combine(tempRoot, "ios-out");
            var iosEngine = new RecordingBuildEngine();
            var iosTask = new GenerateRaviaManifestsTask
            {
                BuildEngine = iosEngine,
                ProjectFile = csproj,
                OutputDirectory = iosOutDir,
                TargetPlatform = "ios",
                ApplicationTitle = "Eject App",
                ApplicationId = "com.acme.eject",
                AssemblyName = "EjectApp",
                GenerateFullInfoPlist = false,
                ExistingUserInfoPlist = userPlistPath,
                Permissions =
                [
                    CreateTaskItem("Camera", ("UsageDescription", "CNG camera reason")),
                    CreateTaskItem("LocationWhenInUse", ("UsageDescription", "Show nearby notes")),
                    CreateTaskItem("BackgroundAudio"),
                ],
                DeepLinks =
                [
                    CreateTaskItem("mynotes", ("Host", "open")),
                ],
            };

            Assert.True(iosTask.Execute());
            Assert.Empty(iosTask.GeneratedInfoPlist);
            Assert.True(File.Exists(iosTask.GeneratedPartialPlist));
            Assert.True(File.Exists(iosTask.GeneratedPartialArraysPlist));

            string scalarXml = File.ReadAllText(iosTask.GeneratedPartialPlist);
            Assert.DoesNotContain("NSCameraUsageDescription", scalarXml, StringComparison.Ordinal);
            Assert.Contains("NSLocationWhenInUseUsageDescription", scalarXml, StringComparison.Ordinal);
            Assert.Contains("Show nearby notes", scalarXml, StringComparison.Ordinal);

            string arraysXml = File.ReadAllText(iosTask.GeneratedPartialArraysPlist);
            Assert.Contains("<string>fetch</string>", arraysXml, StringComparison.Ordinal);
            Assert.Contains("<string>audio</string>", arraysXml, StringComparison.Ordinal);
            Assert.Contains("<string>legacy</string>", arraysXml, StringComparison.Ordinal);
            Assert.Contains("<string>mynotes</string>", arraysXml, StringComparison.Ordinal);

            // 4. Ejected AndroidManifest.xml + ejected MainActivity.cs -> overlay XML & RAV063 warning when DeepLinkActivityName unset.
            string androidOutDir = Path.Combine(tempRoot, "android-out");
            var androidEngine = new RecordingBuildEngine();
            var androidTask = new GenerateRaviaManifestsTask
            {
                BuildEngine = androidEngine,
                ProjectFile = csproj,
                OutputDirectory = androidOutDir,
                TargetPlatform = "android",
                ApplicationTitle = "Eject App",
                ApplicationId = "com.acme.eject",
                AssemblyName = "EjectApp",
                GenerateFullAndroidManifest = false,
                IsAndroidMainActivityEjected = true,
                Permissions = [CreateTaskItem("Camera", ("UsageDescription", "Scan"))],
                DeepLinks = [CreateTaskItem("mynotes", ("Host", "open"), ("PathPrefix", "/notes"))],
            };
            Assert.True(androidTask.Execute());
            Assert.Empty(androidTask.GeneratedAndroidManifest);
            Assert.True(File.Exists(androidTask.GeneratedAndroidOverlay));
            Assert.Contains(androidEngine.Warnings, static w => w.Code == "RAV063");
            string overlayXml = File.ReadAllText(androidTask.GeneratedAndroidOverlay);
            XDocument overlayDoc = XDocument.Parse(overlayXml);
            Assert.Null(overlayDoc.Root?.Attribute("package"));
            Assert.Contains("android.permission.CAMERA", overlayXml, StringComparison.Ordinal);
            Assert.DoesNotContain("<intent-filter>", overlayXml, StringComparison.Ordinal);

            // With DeepLinkActivityName set -> overlay includes <activity><intent-filter>, omits package, and emits zero RAV063!
            var androidEngine2 = new RecordingBuildEngine();
            var androidTask2 = new GenerateRaviaManifestsTask
            {
                BuildEngine = androidEngine2,
                ProjectFile = csproj,
                OutputDirectory = androidOutDir,
                TargetPlatform = "android",
                ApplicationTitle = "Eject App",
                ApplicationId = "com.acme.eject",
                AssemblyName = "EjectApp",
                GenerateFullAndroidManifest = false,
                IsAndroidMainActivityEjected = true,
                DeepLinkActivityName = "com.acme.eject.MainActivity",
                Permissions = [CreateTaskItem("Camera", ("UsageDescription", "Scan"))],
                DeepLinks = [CreateTaskItem("mynotes", ("Host", "open"), ("PathPrefix", "/notes"), ("AutoVerify", "true"))],
            };
            Assert.True(androidTask2.Execute());
            Assert.Empty(androidEngine2.Warnings);
            string overlayWithFilters = File.ReadAllText(androidTask2.GeneratedAndroidOverlay);
            XDocument overlayWithFiltersDoc = XDocument.Parse(overlayWithFilters);
            Assert.Null(overlayWithFiltersDoc.Root?.Attribute("package"));
            Assert.Contains("com.acme.eject.MainActivity", overlayWithFilters, StringComparison.Ordinal);
            Assert.Contains("android:autoVerify=\"true\"", overlayWithFilters, StringComparison.Ordinal);
            Assert.Contains("android:scheme=\"mynotes\"", overlayWithFilters, StringComparison.Ordinal);

            // 5. Ejected MainActivity.cs + GenerateFullAndroidManifest=true + DeepLinkActivityName -> emits BOTH full manifest
            //    and deep-link-only Ravia.Config.Overlay.xml (omitting package and duplicate <uses-permission> entries).
            string androidFullPlusOverlayDir = Path.Combine(tempRoot, "android-full-overlay-out");
            var androidEngine3 = new RecordingBuildEngine();
            var androidTask3 = new GenerateRaviaManifestsTask
            {
                BuildEngine = androidEngine3,
                ProjectFile = csproj,
                OutputDirectory = androidFullPlusOverlayDir,
                TargetPlatform = "android",
                ApplicationTitle = "Eject App",
                ApplicationId = "com.acme.eject",
                AssemblyName = "EjectApp",
                GenerateFullAndroidManifest = true,
                IsAndroidMainActivityEjected = true,
                DeepLinkActivityName = "com.acme.eject.MainActivity",
                Permissions = [CreateTaskItem("Camera", ("UsageDescription", "Scan"))],
                DeepLinks = [CreateTaskItem("mynotes", ("Host", "open"), ("PathPrefix", "/notes"), ("AutoVerify", "true"))],
            };
            Assert.True(androidTask3.Execute());
            Assert.Empty(androidEngine3.Warnings);
            Assert.True(File.Exists(androidTask3.GeneratedAndroidManifest));
            Assert.True(File.Exists(androidTask3.GeneratedAndroidOverlay));

            XDocument fullManifestDoc = XDocument.Parse(File.ReadAllText(androidTask3.GeneratedAndroidManifest));
            Assert.Equal("com.acme.eject", fullManifestDoc.Root?.Attribute("package")?.Value);
            Assert.Single(fullManifestDoc.Descendants("uses-permission"));

            string dlOnlyOverlayXml = File.ReadAllText(androidTask3.GeneratedAndroidOverlay);
            XDocument dlOnlyOverlayDoc = XDocument.Parse(dlOnlyOverlayXml);
            Assert.Null(dlOnlyOverlayDoc.Root?.Attribute("package"));
            Assert.Empty(dlOnlyOverlayDoc.Descendants("uses-permission"));
            Assert.Contains("com.acme.eject.MainActivity", dlOnlyOverlayXml, StringComparison.Ordinal);
            Assert.Contains("android:scheme=\"mynotes\"", dlOnlyOverlayXml, StringComparison.Ordinal);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── MF3: Incremental no-op second build preserves mtime + task serialization contract ──

    [Fact]
    public async Task IncrementalBuild_SecondBuildIsNoOp_AndMultiTfmTaskBuildSerializesCleanly()
    {
        string repoRoot = LocateRepoRoot();
        _ = BuiltFixtures.Get("AppTasks"); // Ravia.App.Cng.targets loads the Release build tasks.

        string tempRoot = CreateTempDir("mf3");
        try
        {
            string appDir = Path.Combine(tempRoot, "IncApp");
            Directory.CreateDirectory(appDir);
            WriteMinimalCngAppFiles(appDir, "IncApp");
            string csproj = Path.Combine(appDir, "IncApp.csproj");
            WriteCngCsproj(csproj, repoRoot, "IncApp");

            (int b1, string out1) = await RunDotnetAsync(["build", csproj, "-f", "net11.0", "-nr:false"], appDir);
            Assert.True(b1 == 0, out1);
            string progPath = Path.Combine(appDir, "obj", "Debug", "net11.0", "ravia-cng", "Program.g.cs");
            string dllPath = Path.Combine(appDir, "bin", "Debug", "net11.0", "IncApp.dll");
            Assert.True(File.Exists(progPath));
            Assert.True(File.Exists(dllPath));
            DateTime firstWrite = File.GetLastWriteTimeUtc(progPath);
            DateTime firstDllWrite = File.GetLastWriteTimeUtc(dllPath);

            await Task.Delay(50);

            (int b2, string out2) = await RunDotnetAsync(["build", csproj, "-f", "net11.0", "-nr:false", "--no-restore"], appDir);
            Assert.True(b2 == 0, out2);
            DateTime secondWrite = File.GetLastWriteTimeUtc(progPath);
            DateTime secondDllWrite = File.GetLastWriteTimeUtc(dllPath);
            Assert.Equal(firstWrite, secondWrite);
            Assert.Equal(firstDllWrite, secondDllWrite);

            // Verify CngFileWriter preserves mtimes on identical Info.plist & AndroidManifest.xml and updates only when mutated.
            string manifestDir = Path.Combine(tempRoot, "manifests");
            var options = new RaviaManifestOptions("Inc App", "1.0.0", "1", false, false, false, false);
            RaviaResolvedConfig cfg1 = RaviaPermissionValidator.ValidateAndResolve(
                [new RaviaPermissionSpec("Camera", "Scan v1")], [], [], "ios", null, true, true, "com.acme.inc", "IncApp");
            string plistPath = Path.Combine(manifestDir, "Info.plist");
            string androidPath = Path.Combine(manifestDir, "AndroidManifest.xml");

            Assert.True(CngFileWriter.WriteIfChanged(plistPath, RaviaManifestGenerator.GenerateIosFullInfoPlist(options, cfg1)));
            Assert.True(CngFileWriter.WriteIfChanged(androidPath, RaviaManifestGenerator.GenerateAndroidFullManifest(options, cfg1)));
            DateTime plistT1 = File.GetLastWriteTimeUtc(plistPath);
            DateTime androidT1 = File.GetLastWriteTimeUtc(androidPath);

            await Task.Delay(50);

            // Identical rewrite -> returns false and preserves timestamps.
            Assert.False(CngFileWriter.WriteIfChanged(plistPath, RaviaManifestGenerator.GenerateIosFullInfoPlist(options, cfg1)));
            Assert.False(CngFileWriter.WriteIfChanged(androidPath, RaviaManifestGenerator.GenerateAndroidFullManifest(options, cfg1)));
            Assert.Equal(plistT1, File.GetLastWriteTimeUtc(plistPath));
            Assert.Equal(androidT1, File.GetLastWriteTimeUtc(androidPath));

            // Mutate only UsageDescription -> Info.plist updates while AndroidManifest.xml stays untouched!
            RaviaResolvedConfig cfg2 = RaviaPermissionValidator.ValidateAndResolve(
                [new RaviaPermissionSpec("Camera", "Scan v2")], [], [], "ios", null, true, true, "com.acme.inc", "IncApp");
            Assert.True(CngFileWriter.WriteIfChanged(plistPath, RaviaManifestGenerator.GenerateIosFullInfoPlist(options, cfg2)));
            Assert.False(CngFileWriter.WriteIfChanged(androidPath, RaviaManifestGenerator.GenerateAndroidFullManifest(options, cfg2)));
            Assert.Equal(androidT1, File.GetLastWriteTimeUtc(androidPath));

            // Verify serialized build-ordering ProjectReference + normalized Properties + artifacts isolation in Ravia.App.Cng.targets.
            string cngTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Cng.targets"));
            Assert.Contains("ReferenceOutputAssembly=\"false\"", cngTargets, StringComparison.Ordinal);
            Assert.Contains("PrivateAssets=\"all\"", cngTargets, StringComparison.Ordinal);
            Assert.Contains("SetConfiguration=\"Configuration=Release\"", cngTargets, StringComparison.Ordinal);
            Assert.Contains("SetPlatform=\"Platform=AnyCPU\"", cngTargets, StringComparison.Ordinal);
            Assert.Contains("Properties=\"Configuration=Release;Platform=AnyCPU\"", cngTargets, StringComparison.Ordinal);
            Assert.Contains("UseArtifactsOutput;ArtifactsPath;OutputPath;BaseOutputPath;IntermediateOutputPath;BaseIntermediateOutputPath", cngTargets, StringComparison.Ordinal);
            Assert.Contains("Properties/AndroidManifest.xml", cngTargets, StringComparison.Ordinal);
            Assert.Contains("mipmap-anydpi-v26/ic_launcher.xml", cngTargets, StringComparison.Ordinal);
            Assert.Contains("values/styles.xml", cngTargets, StringComparison.Ordinal);

            // Exercise a real parallel multi-TFM MSBuild invocation proving Ravia.App.Tasks.dll serializes without file-lock races.
            bool hasIos = OperatingSystem.IsMacOS() && IsMobileWorkloadInstalled("ios");
            bool hasAndroid = IsMobileWorkloadInstalled("android");
            if (hasIos || hasAndroid)
            {
                string secondTfm = hasIos ? "net11.0-ios" : "net11.0-android";
                string multiDir = Path.Combine(tempRoot, "MultiTfmApp");
                Directory.CreateDirectory(multiDir);
                WriteMinimalCngAppFiles(multiDir, "MultiTfmApp");
                string multiCsproj = Path.Combine(multiDir, "MultiTfmApp.csproj");
                File.WriteAllText(multiCsproj, $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <TargetFrameworks>net11.0;{secondTfm}</TargetFrameworks>
                        <OutputType>Exe</OutputType>
                        <AssemblyName>MultiTfmApp</AssemblyName>
                        <RootNamespace>MultiTfmApp</RootNamespace>
                        <ApplicationTitle>MultiTfmApp</ApplicationTitle>
                        <ApplicationId>com.acme.multitfmapp</ApplicationId>
                        <RaviaRepoRoot>{repoRoot}</RaviaRepoRoot>
                        <NuGetAudit>false</NuGetAudit>
                      </PropertyGroup>
                      <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.props" />
                      <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.targets" />
                    </Project>
                    """);
                (int multiExit, string multiOut) = await RunDotnetAsync(["build", multiCsproj, "-nr:false", "-p:NuGetAudit=false"], multiDir);
                Assert.True(multiExit == 0, multiOut);
                Assert.True(File.Exists(Path.Combine(multiDir, "obj", "Debug", "net11.0", "ravia-cng", "Program.g.cs")));
                string[] mobileGenerated = Directory.GetFiles(
                    Path.Combine(multiDir, "obj", "Debug", secondTfm),
                    hasIos ? "AppDelegate.g.cs" : "MainActivity.g.cs",
                    SearchOption.AllDirectories);
                Assert.NotEmpty(mobileGenerated);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── MF6: Zero-Platforms RaviaStarterApp builds Desktop + valid iOS/Android manifests + 0 B GC ──

    [Fact]
    public async Task ZeroPlatformsStarterTemplate_BuildsDesktopNativeAotSmokeCheck_Ios_Android_AndZeroGc()
    {
        string repoRoot = LocateRepoRoot();
        _ = BuiltFixtures.Get("AppTasks"); // Ravia.App.Cng.targets loads the Release build tasks.

        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string starterSrc = Path.Combine(templateRoot, "RaviaStarterApp");
        string starterTestsSrc = Path.Combine(templateRoot, "RaviaStarterApp.Tests");
        Assert.False(Directory.Exists(Path.Combine(starterSrc, "Platforms")));
        string appCsText = File.ReadAllText(Path.Combine(starterSrc, "App.cs"));
        Assert.DoesNotContain("using Ravia.Host;", appCsText, StringComparison.Ordinal);

        string tempRoot = CreateTempDir("mf6");
        try
        {
            string appCopy = Path.Combine(tempRoot, "RaviaStarterApp");
            string testsCopy = Path.Combine(tempRoot, "RaviaStarterApp.Tests");
            CopyDirectory(starterSrc, appCopy);
            CopyDirectory(starterTestsSrc, testsCopy);

            // Replace template placeholders with real repo root and clean csproj for build.
            string csprojPath = Path.Combine(appCopy, "RaviaStarterApp.csproj");
            string csprojText = File.ReadAllText(csprojPath)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.3", StringComparison.Ordinal)
                .Replace("<!--#if (desktop-only)-->\n    <TargetFramework>net11.0</TargetFramework>\n<!--#else-->\n", string.Empty, StringComparison.Ordinal)
                .Replace("<!--#if (desktop-only)-->\r\n    <TargetFramework>net11.0</TargetFramework>\r\n<!--#else-->\r\n", string.Empty, StringComparison.Ordinal)
                .Replace("<!--#endif-->", string.Empty, StringComparison.Ordinal);
            File.WriteAllText(csprojPath, csprojText);

            string testsCsprojPath = Path.Combine(testsCopy, "RaviaStarterApp.Tests.csproj");
            string testsCsprojText = File.ReadAllText(testsCsprojPath)
                .Replace("__RAVIA_REPO_ROOT__", repoRoot, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.3", StringComparison.Ordinal);
            File.WriteAllText(testsCsprojPath, testsCsprojText);

            // 1. Desktop build + Program.g.cs check.
            (int buildExit, string buildOut) = await RunDotnetAsync(["build", csprojPath, "-f", "net11.0", "-nr:false", "-p:NuGetAudit=false"], appCopy);
            Assert.True(buildExit == 0, buildOut);
            Assert.True(File.Exists(Path.Combine(appCopy, "obj", "Debug", "net11.0", "ravia-cng", "Program.g.cs")));

            // 2. Run real RaviaStarterApp.Tests (verifies AppShell navigation, visual linter, and 0 B GC!).
            (int testExit, string testOut) = await RunDotnetAsync(["test", testsCsprojPath, "-nr:false", "-p:NuGetAudit=false"], testsCopy);
            Assert.True(testExit == 0, testOut);

            // 3. Real net11.0-ios build (when iOS workload is installed on macOS).
            if (OperatingSystem.IsMacOS() && IsMobileWorkloadInstalled("ios"))
            {
                (int iosExit, string iosOut) = await RunDotnetAsync(["build", csprojPath, "-f", "net11.0-ios", "-r", "iossimulator-arm64", "-nr:false", "-p:NuGetAudit=false"], appCopy);
                Assert.True(iosExit == 0, iosOut);
                string[] iosPlists = Directory.GetFiles(Path.Combine(appCopy, "obj", "Debug", "net11.0-ios"), "Info.plist", SearchOption.AllDirectories);
                string? cngIosPlist = iosPlists.FirstOrDefault(static p => p.Contains("ravia-cng", StringComparison.OrdinalIgnoreCase));
                Assert.NotNull(cngIosPlist);
                string iosPlistText = File.ReadAllText(cngIosPlist!);
                Assert.Contains("<key>UILaunchScreen</key>", iosPlistText, StringComparison.Ordinal);
                Assert.Contains("<string>RaviaSceneDelegate</string>", iosPlistText, StringComparison.Ordinal);
            }

            // 4. Real net11.0-android build (when Android workload is installed).
            if (IsMobileWorkloadInstalled("android"))
            {
                (int androidExit, string androidOut) = await RunDotnetAsync(["build", csprojPath, "-f", "net11.0-android", "-nr:false", "-p:NuGetAudit=false"], appCopy);
                Assert.True(androidExit == 0, androidOut);
                string[] androidManifests = Directory.GetFiles(Path.Combine(appCopy, "obj", "Debug", "net11.0-android"), "AndroidManifest.xml", SearchOption.AllDirectories);
                string? cngAndroidManifest = androidManifests.FirstOrDefault(static p => p.Contains("ravia-cng", StringComparison.OrdinalIgnoreCase));
                Assert.NotNull(cngAndroidManifest);
                string androidManifestText = File.ReadAllText(cngAndroidManifest!);
                Assert.Contains("android.permission.ACCESS_NETWORK_STATE", androidManifestText, StringComparison.Ordinal);
                Assert.Contains("android.permission.VIBRATE", androidManifestText, StringComparison.Ordinal);
                string[] androidActivities = Directory.GetFiles(Path.Combine(appCopy, "obj", "Debug", "net11.0-android"), "MainActivity.g.cs", SearchOption.AllDirectories);
                Assert.NotEmpty(androidActivities);
                string mainActivityText = File.ReadAllText(androidActivities[0]);
                Assert.Contains("MauiEssentialsBridge.Init(this, savedInstanceState)", mainActivityText, StringComparison.Ordinal);
                Assert.Contains("UseMauiEssentialsBridge(builder)", mainActivityText, StringComparison.Ordinal);
            }

            // 5. Release NativeAOT publish + --smoke-check, linked with an up-to-date Release engine.
            if (ReleaseEngine.UnsupportedReason is { } reason)
            {
                log.WriteLine($"SKIPPED: NativeAOT publish and smoke check of the starter app. {reason}");
            }
            else
            {
                await ReleaseEngine.BuildAsync(repoRoot);

                // Keep both the publish and any retry under this fixture's unique cleanup root.
                string pubDir = Path.Combine(tempRoot, "publish");

                // Ravia.App.targets enables PublishAot=true automatically for Release desktop App targets
                // without propagating a global -p:PublishAot=true into netstandard2.0 analyzer ProjectReferences.
                (int pubExit, string pubOut) = await RunDotnetAsync(
                    ["publish", csprojPath, "-f", "net11.0", "-c", "Release", "-p:NuGetAudit=false", "-nr:false", "-o", pubDir],
                    appCopy);
                Assert.True(pubExit == 0, pubOut);
                string exePath = Path.Combine(pubDir, OperatingSystem.IsWindows() ? "RaviaStarterApp.exe" : "RaviaStarterApp");
                Assert.True(File.Exists(exePath), $"Expected NativeAOT binary at {exePath}");
                Assert.False(File.Exists(Path.Combine(pubDir, "RaviaStarterApp.dll")), "Expected NativeAOT publish with no managed RaviaStarterApp.dll.");
                (int smokeExit, string smokeOut) = await StarterSmoke.RunAsync(exePath, OperatingSystem.IsMacOS(), RunProcessAsync);
                log.WriteLine(smokeOut);
                Assert.True(smokeExit == 0, smokeOut);
                log.WriteLine("RAN: NativeAOT publish and smoke check of the starter app.");
            }

            // Verify synthesized iOS Info.plist (UILaunchScreen + RaviaSceneDelegate), AndroidManifest.xml (ACCESS_NETWORK_STATE + VIBRATE),
            // and MainActivity.g.cs (MauiEssentialsBridge) cross-platform even on hosts without mobile workloads.
            RaviaResolvedConfig starterMobileCfg = RaviaPermissionValidator.ValidateAndResolve(
                declared: [],
                required:
                [
                    new RaviaRequiredPermissionSpec("NetworkState", "Ravia.Bridge.MauiEssentials"),
                    new RaviaRequiredPermissionSpec("Vibrate", "Ravia.Bridge.MauiEssentials"),
                ],
                deepLinks: [],
                targetPlatform: "android",
                runtimeIdentifier: null,
                isAppleHost: false,
                validateApplePermissions: false,
                applicationId: "com.companyname.raviastarterapp",
                assemblyName: "RaviaStarterApp");

            var manifestOpts = new RaviaManifestOptions("RaviaStarterApp", "1.0.0", "1", false, false, false, false);
            string iosPlist = RaviaManifestGenerator.GenerateIosFullInfoPlist(manifestOpts, starterMobileCfg);
            Assert.Contains("<key>UILaunchScreen</key>", iosPlist, StringComparison.Ordinal);
            Assert.Contains("<string>RaviaSceneDelegate</string>", iosPlist, StringComparison.Ordinal);

            string androidManifest = RaviaManifestGenerator.GenerateAndroidFullManifest(manifestOpts, starterMobileCfg);
            Assert.Contains("android.permission.ACCESS_NETWORK_STATE", androidManifest, StringComparison.Ordinal);
            Assert.Contains("android.permission.VIBRATE", androidManifest, StringComparison.Ordinal);

            var epOpts = new RaviaEntrypointOptions("RaviaStarterApp", "RaviaStarterApp.App", "RaviaStarterApp", starterMobileCfg.AndroidPackageName, true, false);
            string mainAct = RaviaEntrypointGenerator.GenerateAndroidMainActivity(epOpts, []);
            Assert.Contains("MauiEssentialsBridge.Init(this, savedInstanceState)", mainAct, StringComparison.Ordinal);
            Assert.Contains("UseMauiEssentialsBridge(builder)", mainAct, StringComparison.Ordinal);

            // Verify 0 B steady-state render GC delta using RaviaTestHost with a CNG-style RaviaAppBuilder root.
            RaviaAppBuilder builder = RaviaAppBuilder.Create();
            builder.UseWindowTitle("RaviaStarterApp").UseRoot<ZeroGcStarterProbeView>();
            RaviaAppConfiguration cfg = builder.BuildConfiguration();
            Assert.NotNull(cfg.RootFactory);
            RaviaComponent root = cfg.RootFactory!(new RaviaBridgeServices());
            using RaviaTestHost<ZeroGcStarterProbeView> host = RaviaTestHost.Create(
                (ZeroGcStarterProbeView)root,
                new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f });
            await host.WaitForSettledAsync();
            host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "CngZeroPlatformsStarter");
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    // ── Helpers ──

    private static void WriteMinimalCngAppFiles(string appDir, string ns)
    {
        File.WriteAllText(Path.Combine(appDir, "App.cs"), $$"""
            using Ravia;
            namespace {{ns}};
            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseWindowTitle("{{ns}}").UseRoot<MinimalView>();
                }
            }

            public sealed class MinimalView : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentId selfId = b.OwnerId;
                    Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
                    _ = b.OpenCol(in s, selfId.Value, 1u);
                    b.CloseCol();
                }
            }
            """);
    }

    private static void WriteCngCsproj(
        string csprojPath,
        string repoRoot,
        string assemblyName,
        string extraProperties = "",
        string extraItems = "")
    {
        File.WriteAllText(csprojPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <AssemblyName>{assemblyName}</AssemblyName>
                <RootNamespace>{assemblyName}</RootNamespace>
                <ApplicationTitle>{assemblyName}</ApplicationTitle>
                <ApplicationId>com.acme.{assemblyName.ToLowerInvariant()}</ApplicationId>
                <RaviaRepoRoot>{repoRoot}</RaviaRepoRoot>
                <NuGetAudit>false</NuGetAudit>
                {extraProperties}
              </PropertyGroup>
              <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.props" />
              <ItemGroup>
                {extraItems}
              </ItemGroup>
              <Import Project="$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.targets" />
            </Project>
            """);
    }

    private static Task<(int ExitCode, string Output)> RunDotnetAsync(string[] args, string workingDir) =>
        RunProcessAsync("dotnet", args, workingDir);

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(string fileName, string[] args, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        for (int i = 0; i < args.Length; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName} process.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync().ConfigureAwait(false);
        string combined = (await stdoutTask.ConfigureAwait(false)) + "\n" + (await stderrTask.ConfigureAwait(false));
        return (proc.ExitCode, combined);
    }

    private static bool IsMobileWorkloadInstalled(string platform)
    {
        string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (string.IsNullOrWhiteSpace(dotnetRoot))
        {
            dotnetRoot = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet")
                : "/usr/local/share/dotnet";
        }

        string packsDir = Path.Combine(dotnetRoot, "packs");
        if (!Directory.Exists(packsDir))
        {
            return false;
        }

        string prefix = string.Equals(platform, "ios", StringComparison.OrdinalIgnoreCase)
            ? "Microsoft.iOS.Sdk"
            : "Microsoft.Android.Sdk";
        return Directory.EnumerateDirectories(packsDir, prefix + "*", SearchOption.TopDirectoryOnly).Any();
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

    private sealed class ZeroGcStarterProbeView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);
            Style txt = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, "Zero-Platforms CNG Starter"u8, selfId.Value, 2u);
            b.CloseCol();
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
}
