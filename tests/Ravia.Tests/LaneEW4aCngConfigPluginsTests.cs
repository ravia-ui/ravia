using System.Collections;
using System.Diagnostics;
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

namespace Ravia.Tests;

/// <summary>
/// Wave 4A — Slice E4a (<c>M11b</c>) Zero-<c>Platforms/</c> CNG Entrypoints &amp; MSBuild Config Plugins
/// unit and MSBuild E2E tests covering Must-Fail scenarios <c>MF1</c>–<c>MF8</c>.
/// </summary>
[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEW4aCngConfigPluginsTests
{
    // ── MF1: RAV060 ProjectReference (1-hop & 2-hop) + RaviaPermission / root-dict-only Info.plist ──

    [Fact]
    public async Task Rav060_ProjectReferencePluginPropagation_FailsFast_AndHonorsRaviaPermissionOrRootPlistOnly()
    {
        string repoRoot = LocateRepoRoot();
        EnsureAppTasksBuilt(repoRoot);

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
        EnsureAppTasksBuilt(repoRoot);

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
        EnsureAppTasksBuilt(repoRoot);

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

    // ── MF6: Zero-Platforms RaviaStarterApp builds Desktop + valid iOS/Android manifests + 0 B GC ──

    [Fact]
    public async Task ZeroPlatformsStarterTemplate_BuildsDesktopNativeAotSmokeCheck_Ios_Android_AndZeroGc()
    {
        string repoRoot = LocateRepoRoot();
        EnsureAppTasksBuilt(repoRoot);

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

            // 5. Release NativeAOT publish + --smoke-check when prebuilt Release native staticlib exists in repoRoot.
            string releaseStaticLib = Path.Combine(
                repoRoot,
                "native",
                "target",
                "release",
                OperatingSystem.IsWindows() ? "ravia_native.lib" : "libravia_native.a");
            if (File.Exists(releaseStaticLib))
            {
                string pubDir = Path.Combine(Path.GetTempPath(), "ravia-e4a-mf6-aot-pub");
                if (Directory.Exists(pubDir))
                {
                    Directory.Delete(pubDir, recursive: true);
                }

                // Ravia.App.targets enables PublishAot=true automatically for Release desktop App targets
                // without propagating a global -p:PublishAot=true into netstandard2.0 analyzer ProjectReferences.
                (int pubExit, string pubOut) = await RunDotnetAsync(
                    ["publish", csprojPath, "-f", "net11.0", "-c", "Release", "-p:NuGetAudit=false", "-nr:false", "-o", pubDir],
                    appCopy);
                Assert.True(pubExit == 0, pubOut);
                string exePath = Path.Combine(pubDir, OperatingSystem.IsWindows() ? "RaviaStarterApp.exe" : "RaviaStarterApp");
                Assert.True(File.Exists(exePath), $"Expected NativeAOT binary at {exePath}");
                Assert.False(File.Exists(Path.Combine(pubDir, "RaviaStarterApp.dll")), "Expected NativeAOT publish with no managed RaviaStarterApp.dll.");
                (int warmExit, string warmOut) = await RunProcessAsync(exePath, ["--warmup-shader-cache"], pubDir);
                Assert.True(warmExit == 0, warmOut);
                (int smokeExit, string smokeOut) = await RunProcessAsync(exePath, ["--smoke-check"], pubDir);
                if (smokeExit != 0 && smokeOut.Contains("GPU swapchain init", StringComparison.Ordinal))
                {
                    // macOS MTLCompilerService can still be flushing the fresh binary's shader cache on attempt 1.
                    (smokeExit, smokeOut) = await RunProcessAsync(exePath, ["--smoke-check"], pubDir);
                }

                Assert.True(smokeExit == 0, smokeOut);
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

    private static void EnsureAppTasksBuilt(string repoRoot)
    {
        string taskDll = Path.Combine(repoRoot, "src", "Ravia.App", "bin", "Release", "net11.0", "Ravia.App.Tasks.dll");
        if (File.Exists(taskDll))
        {
            return;
        }

        string proj = Path.Combine(repoRoot, "src", "Ravia.App", "Ravia.App.csproj");
        (int code, string output) = RunDotnetAsync(["build", proj, "-c", "Release", "-nr:false"], repoRoot).GetAwaiter().GetResult();
        Assert.True(code == 0, $"Failed to build Ravia.App.Tasks.dll:\n{output}");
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
