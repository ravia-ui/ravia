using System.Diagnostics;
using System.Text;
using Ravia.Cli.Plugins;
using Ravia.Tests.Fixtures;
using Ravia.Tests;
using Xunit;

namespace Ravia.Integration.Tests;

[Trait("Group", "packages")]
public sealed class LaneEM9c1PreRestoreAndCpmTests
{
    // MF1 (real dotnet restore): Selected-target restore (ordinary + static-graph) pulls zero foreign adapters,
    // works with deleted obj/bin & no ravia on PATH, flat single-project omitting <RaviaAppRole> works, and offline repeat works.
    [Fact]
    public async Task MF1_RealDotnetRestore_SelectedTargetZeroForeignAdapters_StaticGraph_FlatNoRole_AndOffline()
    {
        using var feedDir = new TempM9c1Dir();
        using var cacheDir = new TempM9c1Dir();
        using var wsDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(wsDir.Path, feedDir.Path);
        LaneEM9c1PluginResolutionTests.CreateSplitPerOsWorkspace(wsDir.Path, includeLinux: false);

        var svc = PluginWorkflowService.CreateDefault();
        RaviaPluginCommandReport addRes = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            wsDir.Path,
            wsDir.Path,
            Version: "2.4.0",
            Sources: [feedDir.Path]));
        Assert.True(addRes.Succeeded, addRes.Error);

        string winCsproj = Path.Combine(wsDir.Path, "MyApp.Windows", "MyApp.Windows.csproj");
        string winObj = Path.Combine(wsDir.Path, "MyApp.Windows", "obj");
        string sharedObj = Path.Combine(wsDir.Path, "MyApp.Shared", "obj");

        // (c) Ordinary restore with deleted obj/bin and fresh package cache -> zero Android/Apple adapters fetched!
        DeleteIfExists(winObj);
        DeleteIfExists(sharedObj);
        (int exit1, string out1) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", winCsproj, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.True(exit1 == 0, $"Ordinary restore failed:\n{out1}");

        string assetsJson = File.ReadAllText(Path.Combine(winObj, "project.assets.json"));
        Assert.Contains("Acme.BarcodeScanner/2.4.0", assetsJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Acme.BarcodeScanner.Windows/2.4.0", assetsJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Acme.BarcodeScanner.Android", assetsJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Acme.BarcodeScanner.Apple", assetsJson, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(cacheDir.Path, "acme.barcodescanner.android")));
        Assert.False(Directory.Exists(Path.Combine(cacheDir.Path, "acme.barcodescanner.apple")));

        // Static-graph restore with deleted obj/bin also succeeds cleanly with zero foreign adapters.
        DeleteIfExists(winObj);
        DeleteIfExists(sharedObj);
        (int exitSg, string outSg) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", winCsproj, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "-p:RestoreUseStaticGraphEvaluation=true", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.True(exitSg == 0, $"Static-graph restore failed:\n{outSg}");

        // (d) Flat single-project omitting <RaviaAppRole> derives _RaviaPlgRole=App and restores cleanly.
        using var flatDir = new TempM9c1Dir();
        using var flatCache = new TempM9c1Dir();
        M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(flatDir.Path, feedDir.Path);
        string flatCsproj = Path.Combine(flatDir.Path, "FlatApp.csproj");
        File.WriteAllText(flatCsproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
            </Project>
            """);
        RaviaPluginCommandReport flatAdd = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            flatCsproj,
            flatDir.Path,
            Version: "2.4.0",
            Sources: [feedDir.Path]));
        Assert.True(flatAdd.Succeeded, flatAdd.Error);

        (int flatExit, string flatOut) = await RunDotnetAsync(
            flatDir.Path,
            ["restore", flatCsproj, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", flatCache.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.True(flatExit == 0, $"Flat single-project restore failed:\n{flatOut}");
        string flatAssets = File.ReadAllText(Path.Combine(flatDir.Path, "obj", "project.assets.json"));
        Assert.Contains("Acme.BarcodeScanner/2.4.0", flatAssets, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Acme.BarcodeScanner.Windows/2.4.0", flatAssets, StringComparison.OrdinalIgnoreCase);

        // (e) Offline repeat restore using warm globalPackagesFolder (zero remote/local feed needed).
        using var offlineCache = new TempM9c1Dir();
        M9PluginTestFeedBuilder.CreateNupkg(
            offlineCache.Path,
            "Acme.BarcodeScanner",
            "2.4.0",
            manifestJson: M9PluginTestFeedBuilder.AcmeBarcodeScanner240Manifest,
            hierarchical: true);
        M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(wsDir.Path, "https://offline-unreachable.invalid/v3/index.json", offlineCache.Path);

        RaviaPluginCommandReport offlineRes = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
            wsDir.Path,
            wsDir.Path,
            Platform: "windows",
            Rid: "win-arm64",
            Offline: true));
        Assert.True(offlineRes.Succeeded, offlineRes.Error);

        (int offlineDotnetExit, string offlineDotnetOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", winCsproj, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--source", cacheDir.Path, "--packages", cacheDir.Path, "--no-dependencies", "-nr:false"],
            stripRaviaFromPath: true);
        Assert.True(offlineDotnetExit == 0, $"Offline dotnet restore failed:\n{offlineDotnetOut}");
    }

    // MF4: Pre-restore drift detection (RAVPLG005) across single-TFM, multi-TFM, static-graph,
    // DesignTimeBuild, Ravia.App.Plugins.targets + sibling test project, BOM+CRLF, and spaces/parens paths.
    [Fact]
    public async Task MF4_PreRestoreDrift_MultiTfm_StaticGraph_DesignTimeBuild_SiblingTest_BomCrlf_AndEscapedPaths()
    {
        using var feedDir = new TempM9c1Dir();
        using var cacheDir = new TempM9c1Dir();
        using var wsDir = new TempM9c1Dir(leafSubdirName: "My App (v1)");
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(wsDir.Path, feedDir.Path);

        string csprojPath = Path.Combine(wsDir.Path, "MultiApp.csproj");
        File.WriteAllText(csprojPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-android</TargetFrameworks>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
            </Project>
            """);

        var svc = PluginWorkflowService.CreateDefault();
        RaviaPluginCommandReport addRes = await svc.AddAsync(new RaviaPluginAddRequest(
            "Acme.BarcodeScanner",
            csprojPath,
            wsDir.Path,
            Version: "2.4.0",
            Sources: [feedDir.Path]));
        Assert.True(addRes.Succeeded, addRes.Error);

        // (e) Synchronized workspace with UTF-8 BOM + CRLF in ravia.plugins.json AND spaces/parentheses path passes restore!
        string cfgPath = Path.Combine(wsDir.Path, "ravia.plugins.json");
        string cfgOriginal = File.ReadAllText(cfgPath);
        string cfgCrlf = cfgOriginal.Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllText(cfgPath, cfgCrlf, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        (int bomExit, string bomOut) = await RunDotnetAsync(
            wsDir.Path,
            ["msbuild", csprojPath, "-t:_RaviaValidatePluginsDrift", "-p:TargetFramework=net11.0", "-p:RuntimeIdentifier=win-arm64", "-nr:false"]);
        Assert.True(bomExit == 0, $"BOM+CRLF + escaped-path drift target should pass:\n{bomOut}");

        // Readiness note #2 + R1 #1: Passing -r ios-arm64 during outer multi-TFM check must NOT treat ios-arm64 as _RaviaPlgDesktopRid,
        // and passing -r win-arm64 during inner net11.0-android evaluation must NOT bleed win-arm64 into android!
        (int scopedRidExit, string scopedRidOut) = await RunDotnetAsync(
            wsDir.Path,
            ["msbuild", csprojPath, "-t:_RaviaValidatePluginsDrift", "-p:RuntimeIdentifier=ios-arm64", "-nr:false"]);
        Assert.True(scopedRidExit == 0, $"Outer multi-TFM with -r ios-arm64 should keep desktop RID scoped cleanly:\n{scopedRidOut}");

        (int innerAndroidWithWinRidExit, string innerAndroidWithWinRidOut) = await RunDotnetAsync(
            wsDir.Path,
            ["msbuild", csprojPath, "-t:_RaviaValidatePluginsDrift", "-p:TargetFramework=net11.0-android", "-p:RuntimeIdentifier=win-arm64", "-nr:false"]);
        Assert.True(innerAndroidWithWinRidExit == 0, $"Inner net11.0-android with -r win-arm64 must scope to android/android-arm64:\n{innerAndroidWithWinRidOut}");

        // R1 #12: Outer multi-TFM evaluation (TargetFramework == '') with -r win-arm64 must NOT leak desktop adapter PackageReferences!
        (int outerItemsExit, string outerItemsOut) = await RunDotnetAsync(
            wsDir.Path,
            ["msbuild", csprojPath, "-getItem:PackageReference", "-p:RuntimeIdentifier=win-arm64", "-nr:false"]);
        Assert.True(outerItemsExit == 0, $"Outer -getItem:PackageReference failed:\n{outerItemsOut}");
        Assert.DoesNotContain("Acme.BarcodeScanner.Windows", outerItemsOut, StringComparison.OrdinalIgnoreCase);

        // R1 #1: x64-only <RuntimeIdentifiers>win-x64</RuntimeIdentifiers> without -r resolves windows/win-x64 (zero false RAVPLG005 on ARM64 hosts).
        using (var x64Dir = new TempM9c1Dir())
        {
            string x64Proj = Path.Combine(x64Dir.Path, "X64Only.csproj");
            File.WriteAllText(x64Proj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RuntimeIdentifiers>win-x64</RuntimeIdentifiers>
                  </PropertyGroup>
                </Project>
                """);
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest("Acme.BarcodeScanner", x64Proj, x64Dir.Path, Version: "2.4.0", Sources: [feedDir.Path]))).Succeeded);
            (int x64Exit, string x64Out) = await RunDotnetAsync(
                x64Dir.Path,
                ["msbuild", x64Proj, "-t:_RaviaValidatePluginsDrift", "-nr:false"]);
            Assert.True(x64Exit == 0, $"x64-only <RuntimeIdentifiers> head should pass drift check:\n{x64Out}");
        }

        // R2 #1: Multi-RID desktop project (<RuntimeIdentifiers>win-x64;osx-arm64;linux-x64</RuntimeIdentifiers>) without -r
        // selects host osx-arm64 (NOT win-x64!) and preserves osx-arm64 when <RaviaDesktopHost>MacOS</RaviaDesktopHost> is declared.
        using (var multiRidDir = new TempM9c1Dir())
        {
            string multiRidProj = Path.Combine(multiRidDir.Path, "MultiRidDesktop.csproj");
            File.WriteAllText(multiRidProj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RuntimeIdentifiers>win-x64;osx-arm64;linux-x64</RuntimeIdentifiers>
                  </PropertyGroup>
                </Project>
                """);
            Assert.True((await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                multiRidProj,
                multiRidDir.Path,
                Version: "2.4.0",
                Optional: true,
                Sources: [feedDir.Path]))).Succeeded);

            (int ridPropExit, string ridPropOut) = await RunDotnetAsync(
                multiRidDir.Path,
                ["msbuild", multiRidProj, "-getProperty:_RaviaPlgRid", "-nr:false"]);
            Assert.True(ridPropExit == 0, $"Multi-RID _RaviaPlgRid query failed:\n{ridPropOut}");
            if (OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64)
            {
                Assert.Equal("osx-arm64", ridPropOut.Trim());
            }

            (int macHostRidExit, string macHostRidOut) = await RunDotnetAsync(
                multiRidDir.Path,
                ["msbuild", multiRidProj, "-getProperty:_RaviaPlgRid", "-p:RaviaDesktopHost=MacOS", "-nr:false"]);
            Assert.True(macHostRidExit == 0, $"Multi-RID RaviaDesktopHost=MacOS _RaviaPlgRid query failed:\n{macHostRidOut}");
            Assert.Equal("osx-arm64", macHostRidOut.Trim());
        }

        // (a) Tamper ravia.plugins.json AND tamper ravia.plugins.lock.json -> ordinary dotnet restore and static-graph restore fail with RAVPLG005.
        File.WriteAllText(cfgPath, cfgOriginal + "\n ");
        DeleteIfExists(Path.Combine(wsDir.Path, "obj"));
        (int driftExit, string driftOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", csprojPath, "-p:TargetFramework=net11.0", "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.NotEqual(0, driftExit);
        Assert.Contains("RAVPLG005", driftOut, StringComparison.Ordinal);
        Assert.Contains("ravia plugin restore", driftOut, StringComparison.Ordinal);

        (int driftSgExit, string driftSgOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", csprojPath, "-p:TargetFramework=net11.0", "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "-p:RestoreUseStaticGraphEvaluation=true", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.NotEqual(0, driftSgExit);
        Assert.Contains("RAVPLG005", driftSgOut, StringComparison.Ordinal);

        // Also test tampering ravia.plugins.lock.json while ravia.plugins.json stays valid.
        File.WriteAllText(cfgPath, cfgOriginal);
        string lockPath = Path.Combine(wsDir.Path, "ravia.plugins.lock.json");
        string lockOriginal = File.ReadAllText(lockPath);
        File.WriteAllText(lockPath, lockOriginal + "\n ");
        (int lockTamperExit, string lockTamperOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", csprojPath, "-p:TargetFramework=net11.0", "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.NotEqual(0, lockTamperExit);
        Assert.Contains("RAVPLG005", lockTamperOut, StringComparison.Ordinal);

        // (c) DesignTimeBuild=true skips _RaviaValidatePluginsDrift cleanly even while drifted!
        (int dtbExit, string dtbOut) = await RunDotnetAsync(
            wsDir.Path,
            ["msbuild", csprojPath, "-t:_RaviaValidatePluginsDrift", "-p:DesignTimeBuild=true", "-nr:false"]);
        Assert.True(dtbExit == 0, $"DesignTimeBuild=true must skip drift check:\n{dtbOut}");

        // Restore valid lock before testing newly added TFM (net11.0-ios).
        File.WriteAllText(lockPath, lockOriginal);

        // (b) Add net11.0-ios TFM to multi-TFM .csproj without re-running 'ravia plugin restore' ->
        //     BOTH real ordinary multi-TFM dotnet restore AND static-graph restore fail pre-restore with RAVPLG005 naming ios/ios-arm64!
        string csprojWithIos = File.ReadAllText(csprojPath).Replace("net11.0;net11.0-android", "net11.0;net11.0-android;net11.0-ios", StringComparison.Ordinal);
        File.WriteAllText(csprojPath, csprojWithIos);
        DeleteIfExists(Path.Combine(wsDir.Path, "obj"));

        (int tfmOrdExit, string tfmOrdOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", csprojPath, "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.NotEqual(0, tfmOrdExit);
        Assert.Contains("RAVPLG005", tfmOrdOut, StringComparison.Ordinal);
        Assert.Contains("ios/ios-arm64", tfmOrdOut, StringComparison.Ordinal);

        (int tfmSgExit, string tfmSgOut) = await RunDotnetAsync(
            wsDir.Path,
            ["restore", csprojPath, "-p:RestoreUseStaticGraphEvaluation=true", "--packages", cacheDir.Path, "-nr:false"],
            stripRaviaFromPath: true);
        Assert.NotEqual(0, tfmSgExit);
        Assert.Contains("RAVPLG005", tfmSgOut, StringComparison.Ordinal);
        Assert.Contains("ios/ios-arm64", tfmSgOut, StringComparison.Ordinal);

        // (d) Belt-and-suspenders Ravia.App.Plugins.targets: fails app when props deleted, NEVER fails sibling IsTestProject=true!
        string pluginsTargetsPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.App", "buildTransitive", "Ravia.App.Plugins.targets"));
        Assert.True(File.Exists(pluginsTargetsPath), $"Expected targets file at {pluginsTargetsPath}");

        using var fallbackWs = new TempM9c1Dir();
        File.WriteAllText(Path.Combine(fallbackWs.Path, "ravia.plugins.json"), """{"plugins":{"Acme.BarcodeScanner":"2.4.0"}}""");
        string appDir = Path.Combine(fallbackWs.Path, "MyApp");
        string testDir = Path.Combine(fallbackWs.Path, "MyApp.Tests");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(testDir);

        string appProj = Path.Combine(appDir, "MyApp.csproj");
        File.WriteAllText(appProj, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <Import Project="{pluginsTargetsPath}" />
            </Project>
            """);

        string testProj = Path.Combine(testDir, "MyApp.Tests.csproj");
        File.WriteAllText(testProj, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <Import Project="{pluginsTargetsPath}" />
            </Project>
            """);

        (int missingPropsAppExit, string missingPropsAppOut) = await RunDotnetAsync(
            fallbackWs.Path,
            ["msbuild", appProj, "-t:_RaviaAppCheckMissingPluginsProps", "-nr:false"]);
        Assert.NotEqual(0, missingPropsAppExit);
        Assert.Contains("RAVPLG005", missingPropsAppOut, StringComparison.Ordinal);

        (int siblingTestExit, string siblingTestOut) = await RunDotnetAsync(
            fallbackWs.Path,
            ["msbuild", testProj, "-t:_RaviaAppCheckMissingPluginsProps", "-nr:false"]);
        Assert.True(siblingTestExit == 0, $"Sibling IsTestProject=true must never trigger RAVPLG005:\n{siblingTestOut}");
    }

    // MF6: CPM enabled via Directory.Packages.props AND via Directory.Build.props, real dotnet restore with
    // TreatWarningsAsErrors=true (zero NU1008/NU1506), conflicting + matching manual <PackageVersion> rejected (RAVPLG003),
    // and clean empty removal state.
    [Fact]
    public async Task MF6_CentralPackageManagement_DirPackagesAndDirBuild_RealRestore_Conflict_AndEmptyRemoval()
    {
        using var feedDir = new TempM9c1Dir();
        using var cacheDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);
        M9PluginTestFeedBuilder.CreateNupkg(feedDir.Path, "User.OwnPkg", "3.0.0");

        foreach (bool enableInDirBuildProps in new[] { false, true })
        {
            using var wsDir = new TempM9c1Dir();
            M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(wsDir.Path, feedDir.Path);

            if (enableInDirBuildProps)
            {
                File.WriteAllText(Path.Combine(wsDir.Path, "Directory.Build.props"), """
                    <Project>
                      <PropertyGroup>
                        <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                      </PropertyGroup>
                    </Project>
                    """);
                File.WriteAllText(Path.Combine(wsDir.Path, "Directory.Packages.props"), """
                    <Project>
                      <ItemGroup>
                        <PackageVersion Include="User.OwnPkg" Version="3.0.0" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            else
            {
                File.WriteAllText(Path.Combine(wsDir.Path, "Directory.Packages.props"), """
                    <Project>
                      <PropertyGroup>
                        <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                      </PropertyGroup>
                      <ItemGroup>
                        <PackageVersion Include="User.OwnPkg" Version="3.0.0" />
                      </ItemGroup>
                    </Project>
                    """);
            }

            string csprojPath = Path.Combine(wsDir.Path, "CpmApp.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="User.OwnPkg" />
                  </ItemGroup>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addRes = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                csprojPath,
                wsDir.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(addRes.Succeeded, addRes.Error);
            Assert.True(addRes.CpmEnabled);

            string propsXml = File.ReadAllText(Path.Combine(wsDir.Path, "ravia.plugins.generated.props"));
            string versionsXml = File.ReadAllText(Path.Combine(wsDir.Path, "ravia.plugins.versions.props"));
            string dirPkgXml = File.ReadAllText(Path.Combine(wsDir.Path, "Directory.Packages.props"));

            Assert.Contains("<PackageReference Include=\"Acme.BarcodeScanner\" />", propsXml, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"Acme.BarcodeScanner\" Version=", propsXml, StringComparison.Ordinal);
            Assert.Contains("<PackageVersion Include=\"Acme.BarcodeScanner\" Version=\"[2.4.0]\" />", versionsXml, StringComparison.Ordinal);
            Assert.Contains("<PackageVersion Include=\"Acme.BarcodeScanner.Windows\" Version=\"[2.4.0]\" />", versionsXml, StringComparison.Ordinal);
            Assert.Contains("<PackageVersion Include=\"User.OwnPkg\" Version=\"3.0.0\" />", dirPkgXml, StringComparison.Ordinal);
            Assert.Contains("ravia.plugins.versions.props", dirPkgXml, StringComparison.Ordinal);

            // Real dotnet restore under CPM + TreatWarningsAsErrors=true succeeds with zero NU1008/NU1506!
            (int restoreExit, string restoreOut) = await RunDotnetAsync(
                wsDir.Path,
                ["restore", csprojPath, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
                stripRaviaFromPath: true);
            Assert.True(restoreExit == 0, $"CPM dotnet restore failed (enableInDirBuildProps={enableInDirBuildProps}):\n{restoreOut}");

            // R1 #7: ravia plugin check detects tampered/deleted ravia.plugins.versions.props AND missing RaviaPluginsKnownTargets with RAVPLG005!
            string versionsPath = Path.Combine(wsDir.Path, "ravia.plugins.versions.props");
            string versionsBackup = File.ReadAllText(versionsPath);
            File.WriteAllText(versionsPath, versionsBackup + "\n<!-- tampered -->\n");
            RaviaPluginCommandReport cpmDriftCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(csprojPath, wsDir.Path, Sources: [feedDir.Path]));
            Assert.False(cpmDriftCheck.Succeeded);
            Assert.Contains(cpmDriftCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping && d.FieldPath == "ravia.plugins.versions.props");
            File.WriteAllText(versionsPath, versionsBackup);

            string propsPath = Path.Combine(wsDir.Path, "ravia.plugins.generated.props");
            string propsBackup = File.ReadAllText(propsPath);
            string propsNoKnown = System.Text.RegularExpressions.Regex.Replace(
                propsBackup,
                @"<RaviaPluginsKnownTargets>.*?</RaviaPluginsKnownTargets>",
                string.Empty);
            File.WriteAllText(propsPath, propsNoKnown);
            RaviaPluginCommandReport noKnownCheck = await svc.CheckAsync(new RaviaPluginCheckRequest(csprojPath, wsDir.Path, Sources: [feedDir.Path]));
            Assert.False(noKnownCheck.Succeeded);
            Assert.Contains(noKnownCheck.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping && d.Message.Contains("RaviaPluginsKnownTargets", StringComparison.Ordinal));
            File.WriteAllText(propsPath, propsBackup);

            // Remove last plugin -> valid empty ravia.plugins.versions.props and clean restore + drift check.
            RaviaPluginCommandReport remRes = await svc.RemoveAsync(new RaviaPluginRemoveRequest(
                "Acme.BarcodeScanner",
                csprojPath,
                wsDir.Path,
                Sources: [feedDir.Path]));
            Assert.True(remRes.Succeeded, remRes.Error);
            string emptyVersionsXml = File.ReadAllText(Path.Combine(wsDir.Path, "ravia.plugins.versions.props"));
            Assert.DoesNotContain("<PackageVersion", emptyVersionsXml, StringComparison.Ordinal);

            (int emptyRestoreExit, string emptyRestoreOut) = await RunDotnetAsync(
                wsDir.Path,
                ["restore", csprojPath, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
                stripRaviaFromPath: true);
            Assert.True(emptyRestoreExit == 0, $"CPM restore after final plugin removal failed:\n{emptyRestoreOut}");
        }

        // (d) Conflicting (1.0.0) AND matching-version (2.4.0) user <PackageVersion> in Directory.Packages.props fail with RAVPLG003.
        foreach (string manualVer in new[] { "1.0.0", "2.4.0" })
        {
            using var conflictDir = new TempM9c1Dir();
            File.WriteAllText(Path.Combine(conflictDir.Path, "Directory.Packages.props"), $"""
                <Project>
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageVersion Include="Acme.BarcodeScanner" Version="{manualVer}" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(conflictDir.Path, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                  </PropertyGroup>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport res = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                conflictDir.Path,
                conflictDir.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.False(res.Succeeded);
            Assert.Contains(res.Diagnostics, d =>
                d.Code == RaviaPluginDiagnosticCode.DependencyConflict &&
                d.Message.Contains("Directory.Packages.props", StringComparison.Ordinal) &&
                d.Message.Contains("ravia.plugins.json", StringComparison.Ordinal));
        }

        // R1 #8: Directory.Build.props-only CPM (no pre-existing Directory.Packages.props) bootstraps Directory.Packages.props & restores cleanly.
        using (var bootDir = new TempM9c1Dir())
        {
            M9PluginTestFeedBuilder.WriteIsolatedNuGetConfig(bootDir.Path, feedDir.Path);
            File.WriteAllText(Path.Combine(bootDir.Path, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                </Project>
                """);
            string bootProj = Path.Combine(bootDir.Path, "BootApp.csproj");
            File.WriteAllText(bootProj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport bootAdd = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                bootProj,
                bootDir.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(bootAdd.Succeeded, bootAdd.Error);
            Assert.True(File.Exists(Path.Combine(bootDir.Path, "Directory.Packages.props")));
            Assert.Contains("ravia.plugins.versions.props", File.ReadAllText(Path.Combine(bootDir.Path, "Directory.Packages.props")), StringComparison.Ordinal);

            (int bootRestoreExit, string bootRestoreOut) = await RunDotnetAsync(
                bootDir.Path,
                ["restore", bootProj, "-p:RuntimeIdentifier=win-arm64", "-p:SelfContained=false", "-p:UseAppHost=false", "--packages", cacheDir.Path, "-nr:false"],
                stripRaviaFromPath: true);
            Assert.True(bootRestoreExit == 0, $"Directory.Build.props-only CPM restore failed:\n{bootRestoreOut}");
        }
    }

    private static void DeleteIfExists(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunDotnetAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        bool stripRaviaFromPath = false)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        for (int i = 0; i < args.Count; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        if (stripRaviaFromPath)
        {
            string? currentPath = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(currentPath))
            {
                string filtered = string.Join(
                    Path.PathSeparator,
                    currentPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                        .Where(static seg => !File.Exists(Path.Combine(seg, "ravia")) && !File.Exists(Path.Combine(seg, "ravia.exe"))));
                psi.Environment["PATH"] = filtered;
            }
        }

        using Process proc = Process.Start(psi)!;
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync().ConfigureAwait(false);
        string combined = await stdoutTask.ConfigureAwait(false) + "\n" + await stderrTask.ConfigureAwait(false);
        return (proc.ExitCode, combined);
    }

    [Fact]
    public async Task ExternalReview_Regressions_CameraPermissionIsolation_MultiScopeCpm_AndTransactionCleanup()
    {
        using var feedDir = new TempM9c1Dir();
        M9PluginTestFeedBuilder.PopulateStandardFeed(feedDir.Path);

        // 1. P1 #3: Installing Ravia.Camera with --platforms android must NOT leak Camera permission onto Apple builds,
        //    while legacy non-plugin Ravia.Camera consumers still inherit Camera permission unchanged.
        using (var camWs = new TempM9c1Dir())
        {
            string repoRoot = LocateRepoRoot();
            string cameraTargets = Path.Combine(repoRoot, "src", "Ravia.Camera", "buildTransitive", "Ravia.Camera.targets");

            string cameraManifest = """
                {
                  "schemaVersion": 1,
                  "id": "Ravia.Camera",
                  "version": "1.0.0",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "macos": { "package": "Ravia.Camera.Apple", "version": "1.0.0", "rids": ["osx-arm64"], "entryPoint": "Ravia.Camera.Apple.AppleCameraPlugin", "permissions": ["Camera"] },
                    "android": { "package": "Ravia.Camera.Android", "version": "1.0.0", "rids": ["android-arm64"], "entryPoint": "Ravia.Camera.Android.AndroidCameraPlugin", "permissions": ["Camera"] }
                  }
                }
                """;
            M9PluginTestFeedBuilder.CreateNupkg(feedDir.Path, "Ravia.Camera", "1.0.0", manifestJson: cameraManifest);

            string appCsproj = Path.Combine(camWs.Path, "CamApp.csproj");
            File.WriteAllText(appCsproj, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaPluginTargets>macos/osx-arm64;android/android-arm64</RaviaPluginTargets>
                  </PropertyGroup>
                  <Import Project="{cameraTargets}" />
                </Project>
                """);

            // Legacy mode (no ravia.plugins.generated.props): Ravia.Camera.targets contributes Camera permission.
            (int legacyExit, string legacyOut) = await RunDotnetAsync(
                camWs.Path,
                ["msbuild", appCsproj, "-nologo", "-getItem:RaviaRequiredPermission"],
                stripRaviaFromPath: false);
            Assert.True(legacyExit == 0, legacyOut);
            Assert.Contains("\"Identity\": \"Camera\"", legacyOut, StringComparison.Ordinal);

            // Plugin-managed mode with --platforms android: macOS build gets ZERO Camera permission!
            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addCam = await svc.AddAsync(new RaviaPluginAddRequest(
                "Ravia.Camera",
                camWs.Path,
                camWs.Path,
                Version: "1.0.0",
                Platforms: ["android"],
                Sources: [feedDir.Path]));
            Assert.True(addCam.Succeeded, addCam.Error);

            (int macExit, string macOut) = await RunDotnetAsync(
                camWs.Path,
                ["msbuild", appCsproj, "-nologo", "-p:RuntimeIdentifier=osx-arm64", "-getItem:RaviaRequiredPermission"],
                stripRaviaFromPath: false);
            Assert.True(macExit == 0, macOut);
            Assert.DoesNotContain("\"Identity\": \"Camera\"", macOut, StringComparison.Ordinal);
        }

        // 2. P2 #9: Multi-scope Directory.Packages.props patches & validates every governing scope;
        //    mixed CPM (one head enabled, one disabled) is rejected before writing files.
        using (var multiCpmWs = new TempM9c1Dir())
        {
            LaneEM9c1PluginResolutionTests.CreateSplitPerOsWorkspace(multiCpmWs.Path, includeLinux: false);
            string[] headDirs = ["MyApp.Shared", "MyApp.Windows", "MyApp.Android", "MyApp.MacOS"];
            foreach (string head in headDirs)
            {
                File.WriteAllText(Path.Combine(multiCpmWs.Path, head, "Directory.Packages.props"), """
                    <Project>
                      <PropertyGroup>
                        <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                      </PropertyGroup>
                    </Project>
                    """);
            }

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport cpmAdd = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                multiCpmWs.Path,
                multiCpmWs.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(cpmAdd.Succeeded, cpmAdd.Error);

            foreach (string head in headDirs)
            {
                string dpXml = File.ReadAllText(Path.Combine(multiCpmWs.Path, head, "Directory.Packages.props"));
                Assert.Contains("../ravia.plugins.versions.props", dpXml, StringComparison.Ordinal);
            }

            Assert.True((await svc.CheckAsync(new RaviaPluginCheckRequest(multiCpmWs.Path, multiCpmWs.Path, Sources: [feedDir.Path]))).Succeeded);

            // Removing the import from one head's Directory.Packages.props must fail check.
            string macDpPath = Path.Combine(multiCpmWs.Path, "MyApp.MacOS", "Directory.Packages.props");
            File.WriteAllText(macDpPath, "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>");
            RaviaPluginCommandReport cpmDrift = await svc.CheckAsync(new RaviaPluginCheckRequest(multiCpmWs.Path, multiCpmWs.Path, Sources: [feedDir.Path]));
            Assert.False(cpmDrift.Succeeded);
            Assert.Contains(cpmDrift.Diagnostics, d => d.Code == RaviaPluginDiagnosticCode.StaleMapping);

            // Mixed CPM (one head sets ManagePackageVersionsCentrally=false) must fail discovery cleanly before writing files.
            File.WriteAllText(macDpPath, "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>");
            RaviaPluginCommandReport mixedRes = await svc.RestoreAsync(new RaviaPluginRestoreRequest(multiCpmWs.Path, multiCpmWs.Path, Sources: [feedDir.Path]));
            Assert.False(mixedRes.Succeeded);
            Assert.Contains("Mixed Central Package Management", mixedRes.Error ?? string.Empty, StringComparison.Ordinal);
        }

        // 2b. Follow-up P2 #3: Root Directory.Build.props enables CPM with only ONE nested Directory.Packages.props ->
        //     missing root Directory.Packages.props is bootstrapped alongside patching the nested one.
        using (var hybridCpmWs = new TempM9c1Dir())
        {
            LaneEM9c1PluginResolutionTests.CreateSplitPerOsWorkspace(hybridCpmWs.Path, includeLinux: false);
            File.WriteAllText(Path.Combine(hybridCpmWs.Path, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                </Project>
                """);
            string nestedDp = Path.Combine(hybridCpmWs.Path, "MyApp.Windows", "Directory.Packages.props");
            File.WriteAllText(nestedDp, "<Project><ItemGroup /></Project>");

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addHybrid = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                hybridCpmWs.Path,
                hybridCpmWs.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(addHybrid.Succeeded, addHybrid.Error);

            string rootDp = Path.Combine(hybridCpmWs.Path, "Directory.Packages.props");
            Assert.True(File.Exists(rootDp), "Missing root Directory.Packages.props must be bootstrapped.");
            Assert.Contains("ravia.plugins.versions.props", File.ReadAllText(rootDp), StringComparison.Ordinal);
            Assert.Contains("../ravia.plugins.versions.props", File.ReadAllText(nestedDp), StringComparison.Ordinal);
            Assert.True((await svc.CheckAsync(new RaviaPluginCheckRequest(hybridCpmWs.Path, hybridCpmWs.Path, Sources: [feedDir.Path]))).Succeeded);
        }

        // 2c. Follow-up P2 #5: Ordinary <ItemGroup> placed BEFORE <PropertyGroup> containing TargetFramework/RaviaAppRole ->
        //     generated import is inserted AFTER those declarations so MSBuild evaluates package references accurately.
        using (var latePropWs = new TempM9c1Dir())
        {
            string csproj = Path.Combine(latePropWs.Path, "LatePropApp.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <None Include="README.md" />
                  </ItemGroup>
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                    <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                  </PropertyGroup>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addLate = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                latePropWs.Path,
                latePropWs.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(addLate.Succeeded, addLate.Error);

            (int msbExit, string msbOut) = await RunDotnetAsync(
                latePropWs.Path,
                ["msbuild", csproj, "-nologo", "-getItem:PackageReference"],
                stripRaviaFromPath: false);
            Assert.True(msbExit == 0, msbOut);
            Assert.Contains("\"Identity\": \"Acme.BarcodeScanner\"", msbOut, StringComparison.Ordinal);
            Assert.Contains("\"Identity\": \"Acme.BarcodeScanner.Apple\"", msbOut, StringComparison.Ordinal);
        }

        // 2d. Round 3 P1: Nested <PropertyGroup> inside <Choose>/<When>/<Otherwise> and <Target> must place <Import>
        //     at top-level <Project> scope (after the enclosing <Choose>, never inside <When> or <Target>), validated via MSBuild.
        using (var chooseWs = new TempM9c1Dir())
        {
            string csproj = Path.Combine(chooseWs.Path, "ChooseApp.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <None Include="README.md" />
                  </ItemGroup>
                  <Choose>
                    <When Condition="'$(UseAlt)' != 'true'">
                      <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net11.0</TargetFramework>
                        <RaviaAppRole>App</RaviaAppRole>
                        <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                        <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                      </PropertyGroup>
                    </When>
                    <Otherwise>
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                      </PropertyGroup>
                    </Otherwise>
                  </Choose>
                  <Target Name="CustomTarget">
                    <PropertyGroup>
                      <OutputType>Exe</OutputType>
                    </PropertyGroup>
                  </Target>
                </Project>
                """);

            var svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addChoose = await svc.AddAsync(new RaviaPluginAddRequest(
                "Acme.BarcodeScanner",
                chooseWs.Path,
                chooseWs.Path,
                Version: "2.4.0",
                Sources: [feedDir.Path]));
            Assert.True(addChoose.Succeeded, addChoose.Error);

            (int chooseMsbExit, string chooseMsbOut) = await RunDotnetAsync(
                chooseWs.Path,
                ["msbuild", csproj, "-nologo", "-getItem:PackageReference"],
                stripRaviaFromPath: false);
            Assert.True(chooseMsbExit == 0, chooseMsbOut);
            Assert.Contains("\"Identity\": \"Acme.BarcodeScanner\"", chooseMsbOut, StringComparison.Ordinal);
            Assert.Contains("\"Identity\": \"Acme.BarcodeScanner.Apple\"", chooseMsbOut, StringComparison.Ordinal);
        }

        // 3. P3 #2: Transaction cancellation during staging leaves zero .ravia-tmp-* files, and rollback I/O failures are reported.
        using (var txWs = new TempM9c1Dir())
        {
            string targetFile = Path.Combine(txWs.Path, "test.json");
            File.WriteAllText(targetFile, "original");
            var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                PluginWorkspaceTransaction.CommitPlannedFilesAsync(
                    txWs.Path,
                    [new RaviaPluginPlannedFile(targetFile, "manifest", "update", "updated")],
                    expectedBaselineHashes: null,
                    dryRun: false,
                    ct: cts.Token));
            Assert.Empty(Directory.GetFiles(txWs.Path, "*.ravia-tmp-*"));

            // Inject failure after replacing file 1 while locking file 1's directory read-only during rollback on Unix.
            if (!OperatingSystem.IsWindows())
            {
                string subDir = Path.Combine(txWs.Path, "locked");
                Directory.CreateDirectory(subDir);
                string file1 = Path.Combine(subDir, "first.txt");
                string file2 = Path.Combine(txWs.Path, "second.txt");
                File.WriteAllText(file1, "v1");
                File.WriteAllText(file2, "v1");

                try
                {
                    RaviaPluginCommitResult failRes = await PluginWorkspaceTransaction.CommitPlannedFilesAsync(
                        txWs.Path,
                        [
                            new RaviaPluginPlannedFile(file1, "a", "update", "v2"),
                            new RaviaPluginPlannedFile(file2, "b", "update", "v2"),
                        ],
                        expectedBaselineHashes: null,
                        dryRun: false,
                        beforeReplaceHook: (path, index) =>
                        {
                            if (index == 1 && !OperatingSystem.IsWindows())
                            {
                                // Make file1 read-only so rollback restore throws UnauthorizedAccessException.
                                File.SetUnixFileMode(file1, UnixFileMode.UserRead);
                                throw new IOException("Simulated second-file failure");
                            }

                            return Task.CompletedTask;
                        });

                    Assert.False(failRes.Succeeded);
                    Assert.Contains("incomplete", failRes.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    if (File.Exists(file1))
                    {
                        File.SetUnixFileMode(file1, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                }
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }
}
