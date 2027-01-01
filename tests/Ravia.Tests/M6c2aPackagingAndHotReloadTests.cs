using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Text;
using System.Xml.Linq;
using Ravia.Cli;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c2aPackagingAndHotReloadTests
{
    [Fact]
    public void MobileHotReload_BackgroundedAndSurfaceDetached_DefersAtZeroIdleCpu_PreservesState_AndKeepsZeroGcSteadyState()
    {
        using var arena = new FrameArena();
        var renderer = new MockFrameRenderer();
        var root = new StatefulMobileRoot();
        var scene = new ComponentScene<StatefulMobileRoot>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(390f, 844f, 3f));

        int guardedWakeups = 0;
        Action mobileGuardedWakeup = () =>
        {
            if (controller.IsDirty || controller.HasActiveAnimations)
            {
                guardedWakeups++;
            }
        };

        int observerCalls = 0;
        Type[]? lastObservedTypes = null;
        Action<Type[]?> throwingObserver = static _ => throw new InvalidOperationException("Simulated observer failure.");
        Action<Type[]?> healthyObserver = types =>
        {
            observerCalls++;
            lastObservedTypes = types;
        };

        RaviaHotReloadRegistry.HotReloadApplied += throwingObserver;
        RaviaHotReloadRegistry.HotReloadApplied += healthyObserver;
        scene.AttachWakeup(mobileGuardedWakeup);

        try
        {
            // Initial frame renders root + child.
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(1, root.RenderCount);
            Assert.Equal(1, root.Child.RenderCount);
            Assert.Equal(0L, scene.Host.HotReloadGeneration);
            Assert.False(controller.IsDirty);

            root.Child.LiveCounter = 42;

            // Empty and all-null Type[] updates must be complete no-ops (no UpdateCount bump, no observer, no wakeup).
            long countBeforeEmpty = RaviaHotReloadRegistry.UpdateCount;
            RaviaHotReloadRegistry.NotifyHotReload([]);
            RaviaHotReloadRegistry.NotifyHotReload([null!]);
            Assert.Equal(countBeforeEmpty, RaviaHotReloadRegistry.UpdateCount);
            Assert.Equal(0, observerCalls);
            Assert.Equal(0, guardedWakeups);

            // 1. Backgrounded Hot Reload: must keep IsDirty == false (0 wakeup spins / 0.0% idle CPU)
            //    and defer drain until foreground resume.
            controller.HandleLifecycleChanged(AppLifecycleState.Background);
            long countBeforeBg = RaviaHotReloadRegistry.UpdateCount;
            RaviaHotReloadRegistry.NotifyHotReload([typeof(StatefulMobileChild)]);

            Assert.Equal(countBeforeBg + 1, RaviaHotReloadRegistry.UpdateCount);
            Assert.Equal(1, observerCalls); // Throwing subscriber isolated; healthy subscriber still ran.
            Assert.NotNull(lastObservedTypes);
            Assert.Single(lastObservedTypes);
            Assert.Equal(typeof(StatefulMobileChild), lastObservedTypes[0]);
            Assert.False(controller.IsDirty);
            Assert.Equal(0, guardedWakeups);
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
            Assert.Equal(1, root.Child.RenderCount);

            // Returning to foreground renders the queued Hot Reload with live state preserved.
            controller.HandleLifecycleChanged(AppLifecycleState.Active);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(2, root.Child.RenderCount);
            Assert.Equal(42, root.Child.LiveCounter);
            Assert.Equal(1L, scene.Host.HotReloadGeneration);
            Assert.False(controller.IsDirty);

            // 2. Surface-detached Hot Reload (Android SurfaceDestroyed): 0 wakeups, renders cleanly on ResumeSurface.
            controller.SuspendSurface();
            int wakeupsBeforeDetach = guardedWakeups;
            RaviaHotReloadRegistry.NotifyHotReload([typeof(StatefulMobileChild)]);
            Assert.False(controller.IsDirty);
            Assert.Equal(wakeupsBeforeDetach, guardedWakeups);
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

            controller.ResumeSurface(renderer);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(3, root.Child.RenderCount);
            Assert.Equal(42, root.Child.LiveCounter);
            Assert.Equal(2L, scene.Host.HotReloadGeneration);

            // 3. RaviaHotReloadHandler.UpdateApplication respects MetadataUpdater.IsSupported.
            long countBeforeHandler = RaviaHotReloadRegistry.UpdateCount;
            RaviaHotReloadHandler.UpdateApplication([typeof(StatefulMobileChild)]);
            if (MetadataUpdater.IsSupported)
            {
                Assert.Equal(countBeforeHandler + 1, RaviaHotReloadRegistry.UpdateCount);
                Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            }
            else
            {
                Assert.Equal(countBeforeHandler, RaviaHotReloadRegistry.UpdateCount);
            }

            // 4. Steady-state render & idle frames after Hot Reload must allocate 0 bytes on the GC heap.
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    if (controller.StepIfDirty().Kind != FrameStepKind.Idle)
                    {
                        throw new InvalidOperationException("Expected Idle frame.");
                    }

                    root.Child.TouchDirty();
                    if (controller.StepIfDirty().Kind != FrameStepKind.FullRender)
                    {
                        throw new InvalidOperationException("Expected FullRender frame.");
                    }
                },
                warmupIterations: 3,
                measuredIterations: 15,
                label: "Post-HotReload steady-state render loop");
        }
        finally
        {
            scene.DetachWakeup();
            RaviaHotReloadRegistry.HotReloadApplied -= throwingObserver;
            RaviaHotReloadRegistry.HotReloadApplied -= healthyObserver;
        }
    }

    [Fact]
    public void HotReload_ChildTypeOnlyUpdate_PropagatesThroughMemoizedParent_PreservingSiblingMemoization()
    {
        using var arena = new FrameArena();
        var renderer = new MockFrameRenderer();
        var root = new MemoizedParentRoot();
        var scene = new ComponentScene<MemoizedParentRoot>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 480f, 2f));

        scene.AttachWakeup(null);
        try
        {
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(1, root.RenderCount);
            Assert.Equal(1, root.Middle.RenderCount);
            Assert.Equal(1, root.Middle.Leaf.RenderCount);
            Assert.Equal(1, root.UntouchedSibling.RenderCount);

            root.Middle.Leaf.SavedValue = 99;
            root.UntouchedSibling.SavedValue = 77;

            // Update ONLY the deeply nested leaf component type while parent + middle are memoized.
            RaviaHotReloadRegistry.NotifyHotReload([typeof(HotReloadLeaf)]);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            Assert.Equal(2, root.Middle.Leaf.RenderCount);
            Assert.Equal(99, root.Middle.Leaf.SavedValue);
            Assert.Equal(1, root.UntouchedSibling.RenderCount); // Sibling stayed memoized!
            Assert.Equal(77, root.UntouchedSibling.SavedValue);
            Assert.Equal(1L, scene.Host.HotReloadGeneration);
        }
        finally
        {
            scene.DetachWakeup();
        }
    }

    [Fact]
    public void RaviaCliApp_FindNativeLibraryPath_ProbesFlatAndRuntimesRidNativeAcrossHintDirectories()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-cli-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            string baseDir = Path.Combine(tempRoot, "tool-base");
            string hintDir = Path.Combine(tempRoot, "project-bin");
            string ridDir = Path.Combine(hintDir, "runtimes", "osx-arm64", "native");
            Directory.CreateDirectory(baseDir);
            Directory.CreateDirectory(ridDir);

            string ridFile = Path.Combine(ridDir, "libravia_native.dylib");
            File.WriteAllBytes(ridFile, [0x01, 0x02]);

            // Finds nested runtimes/<rid>/native/ inside NativeHintDirs when baseDir has none.
            string? resolved = RaviaCliApp.FindNativeLibraryPath([baseDir, hintDir], "libravia_native.dylib", "osx-arm64");
            Assert.Equal(ridFile, resolved);

            // Flat library in an earlier candidate directory takes precedence.
            string flatFile = Path.Combine(baseDir, "libravia_native.dylib");
            File.WriteAllBytes(flatFile, [0x03, 0x04]);
            string? flatResolved = RaviaCliApp.FindNativeLibraryPath([baseDir, hintDir], "libravia_native.dylib", "osx-arm64");
            Assert.Equal(flatFile, flatResolved);

            // Missing file returns null cleanly; current RID is populated on supported desktop OSes.
            Assert.Null(RaviaCliApp.FindNativeLibraryPath([Path.Combine(tempRoot, "missing")], "libravia_native.dylib", "osx-arm64"));
            Assert.NotNull(RaviaCliApp.GetCurrentNativeRid());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void PackagingContracts_NuspecsPropsAndTemplates_MatchLockedM6c2aInvariants()
    {
        string repoRoot = LocateRepoRoot();

        // 1. Directory.Build.props version is 0.1.0-alpha.6.
        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        string? version = buildProps.Descendants("Version").FirstOrDefault()?.Value.Trim();
        Assert.Equal("0.1.0-alpha.6", version);

        // 2. Ravia.App.nuspec declares all 3 TFMs with Ravia.Compiler Analyzers+Build+BuildTransitive and no macOS native on mobile.
        XDocument appNuspec = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.App", "Ravia.App.nuspec"));
        XNamespace ns = appNuspec.Root!.Name.Namespace;
        Dictionary<string, Dictionary<string, XElement>> appGroups = appNuspec
            .Descendants(ns + "group")
            .ToDictionary(
                g => g.Attribute("targetFramework")!.Value,
                g => g.Elements(ns + "dependency").ToDictionary(d => d.Attribute("id")!.Value));

        foreach (string tfm in new[] { "net11.0", "net11.0-ios16.0", "net11.0-android28.0" })
        {
            Assert.True(appGroups.ContainsKey(tfm), $"Missing {tfm} group in Ravia.App.nuspec");
            Assert.True(appGroups[tfm].TryGetValue("Ravia.Compiler", out XElement? compilerDep));
            Assert.Contains("Analyzers", compilerDep!.Attribute("include")!.Value);
            Assert.Contains("BuildTransitive", compilerDep.Attribute("include")!.Value);
        }

        Assert.False(appGroups["net11.0"].ContainsKey("Ravia.Native.osx-arm64"));
        Assert.False(appGroups["net11.0-ios16.0"].ContainsKey("Ravia.Native.osx-arm64"));
        Assert.False(appGroups["net11.0-android28.0"].ContainsKey("Ravia.Native.osx-arm64"));

        HashSet<string> appNuspecFiles = appNuspec
            .Descendants(ns + "file")
            .Select(f => f.Attribute("src")?.Value ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("buildTransitive/Ravia.App.Native.props", appNuspecFiles);
        Assert.Contains("buildTransitive/Ravia.App.Native.targets", appNuspecFiles);

        // 3. Ravia.Testing.nuspec scopes Ravia.Native.osx-arm64 strictly to net11.0 (0 B macOS on mobile).
        XDocument testingNuspec = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.Testing", "Ravia.Testing.nuspec"));
        XNamespace tns = testingNuspec.Root!.Name.Namespace;
        Dictionary<string, HashSet<string>> testingGroups = testingNuspec
            .Descendants(tns + "group")
            .ToDictionary(
                g => g.Attribute("targetFramework")!.Value,
                g => g.Elements(tns + "dependency").Select(d => d.Attribute("id")!.Value).ToHashSet());

        Assert.Contains("Ravia.Native.osx-arm64", testingGroups["net11.0"]);
        Assert.DoesNotContain("Ravia.Native.osx-arm64", testingGroups["net11.0-ios16.0"]);
        Assert.DoesNotContain("Ravia.Native.osx-arm64", testingGroups["net11.0-android28.0"]);

        // 4. Split/RaviaStarterApp.Shared.csproj compiles standalone in NuGet mode without pulling Ravia.App.
        string splitShared = File.ReadAllText(Path.Combine(
            repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", "Split", "RaviaStarterApp.Shared", "RaviaStarterApp.Shared.csproj"));
        Assert.DoesNotContain("Include=\"Ravia.App\"", splitShared, StringComparison.Ordinal);
        Assert.Contains("<Nullable>enable</Nullable>", splitShared, StringComparison.Ordinal);
        Assert.Contains("<ImplicitUsings>enable</ImplicitUsings>", splitShared, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Compiler\"", splitShared, StringComparison.Ordinal);

        // 5. Ravia.Native.osx-arm64.targets links staticlib only for osx-arm64 and fails fast on other osx* RIDs (e.g. osx-x64) across apps, tests, and libraries.
        string nativeOsxTargets = File.ReadAllText(Path.Combine(
            repoRoot, "src", "Ravia.Native.osx-arm64", "buildTransitive", "Ravia.Native.osx-arm64.targets"));
        Assert.Contains("_RaviaNativeOsxEffectiveRid", nativeOsxTargets, StringComparison.Ordinal);
        Assert.Contains("'$(_RaviaNativeOsxEffectiveRid)' == 'osx-arm64'", nativeOsxTargets, StringComparison.Ordinal);
        Assert.Contains("_VerifyRaviaNativeOsxArchitecture", nativeOsxTargets, StringComparison.Ordinal);
        Assert.Contains("$(_RaviaNativeOsxEffectiveRid.StartsWith('osx')) and '$(_RaviaNativeOsxEffectiveRid)' != 'osx-arm64'", nativeOsxTargets, StringComparison.Ordinal);
        XDocument nativeOsxDoc = XDocument.Parse(nativeOsxTargets);
        string verifyCondition = nativeOsxDoc
            .Descendants("Target")
            .Single(t => t.Attribute("Name")?.Value == "_VerifyRaviaNativeOsxArchitecture")
            .Attribute("Condition")!.Value;
        Assert.DoesNotContain("OutputType", verifyCondition, StringComparison.Ordinal);

        // 6. Ravia.App.props enables PublishAot before Sdk.targets for NuGet-mode Release desktop builds (avoiding NETSDK1191),
        //    and Ravia.App.targets gates local macOS Apple LinkerArgs on macOS target RID.
        string appProps = File.ReadAllText(Path.Combine(
            repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains("<PublishAot Condition=\"'$(PublishAot)' == '' and '$(RaviaRepoRoot)' == '' and '$(Configuration)' == 'Release'", appProps, StringComparison.Ordinal);
        string appTargets = File.ReadAllText(Path.Combine(
            repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("'$(RuntimeIdentifier)' == '' or $(RuntimeIdentifier.StartsWith('osx'))", appTargets, StringComparison.Ordinal);

        // 7. Publish workflow uses xcode-27 + maui-mobile & wasm-tools workloads + dynamic Xcode matching
        //    RecommendedXcodeVersion from the installed .NET for iOS workload (ordered after workload install),
        //    verifies via --skip-gpu-preview on GPU-less GitHub runners, and independently verifies the exact
        //    39-package manifest + .snupkg siblings without blind *.nupkg push.
        string packScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "pack-nuget.sh"));
        string publishWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));
        Assert.Contains("runs-on: xcode-27", publishWorkflow, StringComparison.Ordinal);
        int workloadInstallIdx = publishWorkflow.IndexOf("dotnet workload install maui-mobile wasm-tools", StringComparison.Ordinal);
        int xcodeResolveIdx = publishWorkflow.IndexOf("-p:OutputType=Exe -getProperty:RecommendedXcodeVersion", StringComparison.Ordinal);
        int xcodeSelectIdx = publishWorkflow.IndexOf("sudo xcode-select -s \"${XCODE_APP}/Contents/Developer\"", StringComparison.Ordinal);
        Assert.True(workloadInstallIdx >= 0, "Publish workflow must install maui-mobile and wasm-tools workloads.");
        Assert.True(xcodeResolveIdx > workloadInstallIdx, "Publish workflow must resolve app RecommendedXcodeVersion (-p:OutputType=Exe) after installing workloads.");
        Assert.True(xcodeSelectIdx > xcodeResolveIdx, "Publish workflow must xcode-select the resolved Xcode bundle.");
        Assert.Contains("--skip-gpu-preview", publishWorkflow, StringComparison.Ordinal);
        Assert.Contains(".snupkg", packScript, StringComparison.Ordinal);
        Assert.Contains("tools/Ravia.Web.DevHost/Ravia.Web.DevHost.csproj", packScript, StringComparison.Ordinal);
        Assert.Contains("EXPECTED_PACKAGES=(", publishWorkflow, StringComparison.Ordinal);
        Assert.Contains("dotnet nuget push \"./artifacts/nuget/${pid}.${PACKAGE_VERSION}.nupkg\"", publishWorkflow, StringComparison.Ordinal);
        Assert.DoesNotContain("dotnet nuget push \"./artifacts/nuget/*.nupkg\"", publishWorkflow, StringComparison.Ordinal);

        string[] expectedIds =
        [
            "Ravia.Bridge", "Ravia", "Ravia.Navigation", "Ravia.Controls", "Ravia.Fx", "Ravia.Compiler",
            "Ravia.Gpu", "Ravia.Host", "Ravia.Host.MacOS", "Ravia.Native.osx-arm64", "Ravia.Native.ios",
            "Ravia.Native.android-arm64", "Ravia.Host.iOS", "Ravia.Host.Android",
            "Ravia.Bridge.MauiEssentials", "Ravia.Testing", "Ravia.Diagnostics", "Ravia.App",
            "Ravia.Video", "Ravia.Video.Apple", "Ravia.Maps", "Ravia.MapLibre", "Ravia.A2Ui", "Ravia.A2Ui.Video",
            "Ravia.RichText", "Ravia.Sqlite", "Ravia.Rust", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView",
            "Ravia.Billing", "Ravia.PushNotifications",
            "Ravia.Web", "Ravia.WebGpu", "Ravia.Video.Web", "Ravia.MapLibre.Web", "Ravia.Audio.Web", "Ravia.Camera.Web",
            "Ravia.Templates", "Ravia.Cli",
        ];
        Assert.Equal(40, expectedIds.Length);
        foreach (string id in expectedIds)
        {
            Assert.Contains($"\"{id}\"", packScript, StringComparison.Ordinal);
            Assert.Contains($"\n            {id}\n", publishWorkflow, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PackNuGetScript_EmbeddedPythonAudit_ExecutesCleanlyAgainstSyntheticFeed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string repoRoot = LocateRepoRoot();
        string packScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "pack-nuget.sh"));
        int startMarker = packScript.IndexOf("<<'PY'", StringComparison.Ordinal);
        Assert.True(startMarker >= 0, "Could not locate embedded Python audit start marker in tools/pack-nuget.sh.");
        int scriptStart = packScript.IndexOf('\n', startMarker) + 1;
        int scriptEnd = packScript.IndexOf("\nPY\n", scriptStart, StringComparison.Ordinal);
        if (scriptEnd < 0)
        {
            scriptEnd = packScript.IndexOf("\nPY", scriptStart, StringComparison.Ordinal);
        }

        Assert.True(scriptEnd > scriptStart, "Could not locate embedded Python audit end marker in tools/pack-nuget.sh.");
        string pyAudit = packScript[scriptStart..scriptEnd];

        const string ver = "0.1.0-test.1";
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-pack-audit-{Guid.NewGuid():N}");
        string outDir = Path.Combine(tempRoot, "out");
        string binDir = Path.Combine(tempRoot, "bin");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(binDir);

        try
        {
            string pyPath = Path.Combine(tempRoot, "audit.py");
            File.WriteAllText(pyPath, pyAudit, new UTF8Encoding(false));

            // Create minimal nm, llvm-nm, and xcrun shims so the complete Python audit (including SW4 & iOS exports) runs cleanly.
            WriteExecutableShim(Path.Combine(binDir, "xcrun"), """
                #!/usr/bin/env sh
                echo "0000000000000000 (__TEXT,__text) external _ravia_context_create"
                """);
            WriteExecutableShim(Path.Combine(binDir, "nm"), """
                #!/usr/bin/env sh
                target=""
                for a in "$@"; do target="$a"; done
                echo "0000000000000000 T _ravia_software_create"
                case "$target" in
                  *osx-arm64*) echo "0000000000000001 T ravia_native::software::render" ;;
                esac
                i=0
                while [ "$i" -lt 105 ]; do
                  echo "0000000000000010 T _sym_$i"
                  i=$((i + 1))
                done
                """);
            WriteExecutableShim(Path.Combine(binDir, "llvm-nm"), """
                #!/usr/bin/env sh
                echo "0000000000000000 T ravia_software_create"
                i=0
                while [ "$i" -lt 105 ]; do
                  echo "0000000000000010 T sym_$i"
                  i=$((i + 1))
                done
                """);

            string[] allIds =
            [
                "Ravia.Bridge", "Ravia", "Ravia.Navigation", "Ravia.Controls", "Ravia.Fx", "Ravia.Compiler",
                "Ravia.Gpu", "Ravia.Host", "Ravia.Host.MacOS", "Ravia.Native.osx-arm64", "Ravia.Native.ios",
                "Ravia.Native.android-arm64", "Ravia.Host.iOS", "Ravia.Host.Android",
                "Ravia.Bridge.MauiEssentials", "Ravia.Testing", "Ravia.Diagnostics", "Ravia.App",
                "Ravia.Video", "Ravia.Video.Apple", "Ravia.Maps", "Ravia.MapLibre", "Ravia.A2Ui", "Ravia.A2Ui.Video",
                "Ravia.RichText", "Ravia.Sqlite", "Ravia.Rust", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView",
                "Ravia.Billing", "Ravia.PushNotifications",
                "Ravia.Web", "Ravia.WebGpu", "Ravia.Video.Web", "Ravia.MapLibre.Web", "Ravia.Audio.Web", "Ravia.Camera.Web",
                "Ravia.Templates", "Ravia.Cli",
            ];

            foreach (string id in allIds)
            {
                WriteSyntheticAuditPackage(outDir, id, ver, pluginManifestVersionOverride: null);
            }

            (int passExit, string passOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.True(passExit == 0, $"Embedded pack-nuget.sh Python audit failed (exit {passExit}):\n{passOutput}");
            Assert.Contains("PACK_NUGET_AUDIT_PASS", passOutput, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(outDir, "build-manifest.json")));

            // The unversioned Android target follows the installed workload.
            WriteSyntheticAuditPackage(outDir, "Ravia.Host.Android", ver, null, androidTfm: "net11.0-android36.0");
            (int alternateExit, string alternateOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.True(alternateExit == 0, alternateOutput);

            string hostPackage = Path.Combine(outDir, $"Ravia.Host.Android.{ver}.nupkg");
            foreach (string fault in new[] { "duplicate group", "wrong dependency" })
            {
                WriteSyntheticAuditPackage(outDir, "Ravia.Host.Android", ver, null);
                using (ZipArchive archive = ZipFile.Open(hostPackage, ZipArchiveMode.Update))
                {
                    ZipArchiveEntry entry = archive.GetEntry("Ravia.Host.Android.nuspec")!;
                    XDocument spec;
                    using (Stream stream = entry.Open())
                    {
                        spec = XDocument.Load(stream);
                    }

                    XElement group = spec.Descendants().Single(element => element.Name.LocalName == "group");
                    if (fault == "duplicate group")
                    {
                        group.AddAfterSelf(new XElement(group));
                    }
                    else
                    {
                        group.Elements().Single(dep => (string?)dep.Attribute("id") == "Ravia.Video")
                            .SetAttributeValue("id", "Ravia.Video.Android");
                    }

                    entry.Delete();
                    WriteEntry(archive, "Ravia.Host.Android.nuspec", spec.ToString());
                }

                (int badExit, string badOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
                Assert.NotEqual(0, badExit);
                Assert.Contains(fault == "duplicate group" ? "Duplicate dependency group" : "Ravia.Video.Android",
                    badOutput, StringComparison.Ordinal);
            }

            // Stale output of a previous source build must not reintroduce a second JNI owner.
            foreach (string leaked in new[] { "Ravia.Host.Android.aar", "stale.so" })
            {
                WriteSyntheticAuditPackage(outDir, "Ravia.Host.Android", ver, null);
                using (ZipArchive archive = ZipFile.Open(hostPackage, ZipArchiveMode.Update))
                {
                    WriteEntry(archive, $"lib/net11.0-android37.0/{leaked}", "stale");
                }

                (int staleExit, string staleOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
                Assert.NotEqual(0, staleExit);
                Assert.Contains("Duplicate native lib in Ravia.Host.Android", staleOutput, StringComparison.Ordinal);
            }

            WriteSyntheticAuditPackage(outDir, "Ravia.Host.Android", ver, pluginManifestVersionOverride: null);

            // A forwarder without the assembly that defines its target must fail the package audit.
            using (ZipArchive archive = ZipFile.Open(Path.Combine(outDir, $"Ravia.Host.Android.{ver}.nupkg"), ZipArchiveMode.Update))
            {
                archive.GetEntry("lib/net11.0-android37.0/Ravia.Video.Android.dll")!.Delete();
            }

            (int missingExit, string missingOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.NotEqual(0, missingExit);
            Assert.Contains("Ravia.Video.Android", missingOutput, StringComparison.Ordinal);
            WriteSyntheticAuditPackage(outDir, "Ravia.Host.Android", ver, pluginManifestVersionOverride: null);

            // Negative proof: mismatched plugin manifest version must fail section #8 of the audit.
            WriteSyntheticAuditPackage(outDir, "Ravia.Video", ver, pluginManifestVersionOverride: "9.9.9");
            (int failExit, string failOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.NotEqual(0, failExit);
            Assert.Contains("manifest version", failOutput, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void PackNuGetScript_EmbeddedPythonAudit_RejectsUnexpectedHiddenRaviaSymbol()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string repoRoot = LocateRepoRoot();
        string packScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "pack-nuget.sh"));
        int startMarker = packScript.IndexOf("<<'PY'", StringComparison.Ordinal);
        Assert.True(startMarker >= 0, "Could not locate embedded Python audit start marker in tools/pack-nuget.sh.");
        int scriptStart = packScript.IndexOf('\n', startMarker) + 1;
        int scriptEnd = packScript.IndexOf("\nPY\n", scriptStart, StringComparison.Ordinal);
        if (scriptEnd < 0)
        {
            scriptEnd = packScript.IndexOf("\nPY", scriptStart, StringComparison.Ordinal);
        }

        Assert.True(scriptEnd > scriptStart, "Could not locate embedded Python audit end marker in tools/pack-nuget.sh.");
        string pyAudit = packScript[scriptStart..scriptEnd];

        const string ver = "0.1.0-test.1";
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-pack-hidden-audit-{Guid.NewGuid():N}");
        string outDir = Path.Combine(tempRoot, "out");
        string binDir = Path.Combine(tempRoot, "bin");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(binDir);

        try
        {
            string pyPath = Path.Combine(tempRoot, "audit.py");
            File.WriteAllText(pyPath, pyAudit, new UTF8Encoding(false));

            WriteExecutableShim(Path.Combine(binDir, "nm"), """
                #!/usr/bin/env sh
                target=""
                for a in "$@"; do target="$a"; done
                echo "0000000000000000 T _ravia_software_create"
                case "$target" in
                  *osx-arm64*) echo "0000000000000001 T ravia_native::software::render" ;;
                esac
                i=0
                while [ "$i" -lt 105 ]; do
                  echo "0000000000000010 T _sym_$i"
                  i=$((i + 1))
                done
                """);
            WriteExecutableShim(Path.Combine(binDir, "llvm-nm"), """
                #!/usr/bin/env sh
                echo "0000000000000000 T ravia_software_create"
                i=0
                while [ "$i" -lt 105 ]; do
                  echo "0000000000000010 T sym_$i"
                  i=$((i + 1))
                done
                """);

            string[] allIds =
            [
                "Ravia.Bridge", "Ravia", "Ravia.Navigation", "Ravia.Controls", "Ravia.Fx", "Ravia.Compiler",
                "Ravia.Gpu", "Ravia.Host", "Ravia.Host.MacOS", "Ravia.Native.osx-arm64", "Ravia.Native.ios",
                "Ravia.Native.android-arm64", "Ravia.Host.iOS", "Ravia.Host.Android",
                "Ravia.Bridge.MauiEssentials", "Ravia.Testing", "Ravia.Diagnostics", "Ravia.App",
                "Ravia.Video", "Ravia.Video.Apple", "Ravia.Maps", "Ravia.MapLibre", "Ravia.A2Ui", "Ravia.A2Ui.Video",
                "Ravia.RichText", "Ravia.Sqlite", "Ravia.Rust", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView",
                "Ravia.Billing", "Ravia.PushNotifications",
                "Ravia.Web", "Ravia.WebGpu", "Ravia.Video.Web", "Ravia.MapLibre.Web", "Ravia.Audio.Web", "Ravia.Camera.Web",
                "Ravia.Templates", "Ravia.Cli",
            ];

            foreach (string id in allIds)
            {
                WriteSyntheticAuditPackage(outDir, id, ver, pluginManifestVersionOverride: null);
            }

            // (a) Unexpected hidden ('private external') _ravia_* symbol in Ravia.Native.ios must fail the iOS symbol audit.
            WriteExecutableShim(Path.Combine(binDir, "xcrun"), """
                #!/usr/bin/env sh
                echo "0000000000000000 (__TEXT,__text) external _ravia_context_create"
                echo "0000000000000010 (__TEXT,__text) private external _ravia_unexpected_hidden"
                """);

            (int hiddenExit, string hiddenOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.NotEqual(0, hiddenExit);
            Assert.Contains("unexpected hidden symbols", hiddenOutput, StringComparison.Ordinal);
            Assert.Contains("_ravia_unexpected_hidden", hiddenOutput, StringComparison.Ordinal);

            // (b) Even the Three-only basisu allowlisted symbol must be rejected on non-Three Ravia.Native.ios.
            WriteExecutableShim(Path.Combine(binDir, "xcrun"), """
                #!/usr/bin/env sh
                echo "0000000000000000 (__TEXT,__text) external _ravia_context_create"
                echo "0000000000000010 (__TEXT,__text) private external _ravia_basisu_init"
                """);

            (int basisuExit, string basisuOutput) = RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot);
            Assert.NotEqual(0, basisuExit);
            Assert.Contains("unexpected hidden symbols", basisuOutput, StringComparison.Ordinal);
            Assert.Contains("_ravia_basisu_init", basisuOutput, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void WriteExecutableShim(string path, string content)
    {
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static (int ExitCode, string Output) RunPythonAudit(string pyPath, string outDir, string version, string binDir, string repoRoot)
    {
        var psi = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(pyPath);
        psi.ArgumentList.Add(outDir);
        psi.ArgumentList.Add(version);
        psi.ArgumentList.Add("0"); // include_camera
        psi.ArgumentList.Add("0"); // include_audio
        psi.ArgumentList.Add("0"); // include_webview
        psi.ArgumentList.Add("0"); // include_billing
        psi.ArgumentList.Add("0"); // include_push
        psi.ArgumentList.Add("0"); // include_three
        psi.ArgumentList.Add(binDir); // ndk_llvm_bin
        psi.ArgumentList.Add("1"); // include_macos_host
        psi.ArgumentList.Add(repoRoot);
        psi.Environment["PATH"] = $"{binDir}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";

        using Process proc = Process.Start(psi)!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout + "\n" + stderr);
    }

    private static void WriteSyntheticAuditPackage(string outDir, string pkgId, string version, string? pluginManifestVersionOverride,
        string androidTfm = "net11.0-android37.0")
    {
        string depsXml = pkgId switch
        {
            "Ravia.Host.iOS" => $"<dependencies><group targetFramework=\"net11.0-ios16.0\"><dependency id=\"Ravia.Native.ios\" version=\"{version}\" /></group></dependencies>",
            "Ravia.Host.Android" => $"<dependencies><group targetFramework=\"{androidTfm}\"><dependency id=\"Ravia.Native.android-arm64\" version=\"{version}\" /><dependency id=\"Ravia\" version=\"{version}\" /><dependency id=\"Ravia.Bridge\" version=\"{version}\" /><dependency id=\"Ravia.Gpu\" version=\"{version}\" /><dependency id=\"Ravia.Host\" version=\"{version}\" /><dependency id=\"Ravia.Video\" version=\"{version}\" /></group></dependencies>",
            "Ravia.Testing" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia.Native.osx-arm64\" version=\"{version}\" /></group><group targetFramework=\"net11.0-ios16.0\" /><group targetFramework=\"net11.0-android28.0\" /></dependencies>",
            "Ravia.App" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia.Compiler\" version=\"{version}\" include=\"Analyzers,Build,BuildTransitive\" /></group><group targetFramework=\"net11.0-ios16.0\"><dependency id=\"Ravia.Compiler\" version=\"{version}\" include=\"Analyzers,Build,BuildTransitive\" /></group><group targetFramework=\"net11.0-android28.0\"><dependency id=\"Ravia.Compiler\" version=\"{version}\" include=\"Analyzers,Build,BuildTransitive\" /><dependency id=\"Ravia.Host.Android\" version=\"{version}\" /></group></dependencies>",
            "Ravia.Host.MacOS" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia.Host\" version=\"{version}\" /></group></dependencies>",
            "Ravia.WebGpu" or "Ravia.Video.Web" or "Ravia.MapLibre.Web" or "Ravia.Audio.Web" or "Ravia.Camera.Web" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia.Web\" version=\"{version}\" /></group></dependencies>",
            "Ravia.Fx" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia\" version=\"{version}\" /></group></dependencies>",
            "Ravia.Video.Apple" => $"<dependencies><group targetFramework=\"net11.0\"><dependency id=\"Ravia.Video\" version=\"{version}\" /></group></dependencies>",
            _ => "<dependencies />",
        };

        string nuspec = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{pkgId}</id>
                <version>{version}</version>
                <authors>Ravia</authors>
                <description>Synthetic audit package</description>
                {depsXml}
              </metadata>
            </package>
            """;

        string target = Path.Combine(outDir, $"{pkgId}.{version}.nupkg");
        using var fs = File.Create(target);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        WriteEntry(zip, $"{pkgId}.nuspec", nuspec);

        switch (pkgId)
        {
            case "Ravia.Native.osx-arm64":
                WriteEntry(zip, "runtimes/osx-arm64/native/libravia_native.dylib", "stub");
                WriteEntry(zip, "native/osx-arm64/libravia_native.a", "stub");
                WriteEntry(zip, "buildTransitive/Ravia.Native.osx-arm64.targets", "<Project />");
                break;
            case "Ravia.Native.ios":
                WriteEntry(zip, "native/ios/ravia_native.xcframework/Info.plist", "<plist />");
                WriteEntry(zip, "native/ios/ravia_native.xcframework/ios-arm64/libravia_native.a", "stub");
                WriteEntry(zip, "native/ios/ravia_native.xcframework/ios-arm64-simulator/libravia_native.a", "stub");
                WriteEntry(zip, "native/ios/ios-arm64.exports", "_ravia_context_create\n");
                WriteEntry(zip, "native/ios/ios-arm64-simulator.exports", "_ravia_context_create\n");
                WriteEntry(zip, "buildTransitive/Ravia.Native.ios.targets", "<Project />");
                break;
            case "Ravia.Host.Android":
                foreach (string assembly in new[] { "Ravia.Host.Android", "Ravia.Host.Android.Core", "Ravia.Video.Android" })
                {
                    WriteEntry(zip, $"lib/{androidTfm}/{assembly}.dll", "stub");
                    WriteEntry(zip, $"lib/{androidTfm}/{assembly}.xml", "<doc />");
                }

                break;
            case "Ravia.Native.android-arm64":
                WriteEntry(zip, "native/android/arm64-v8a/libravia_native.so", "stub");
                WriteEntry(zip, "buildTransitive/Ravia.Native.android-arm64.targets", "<Project />");
                break;
            case "Ravia.Testing":
                WriteEntry(zip, "lib/net11.0/Ravia.Testing.dll", "stub");
                WriteEntry(zip, "lib/net11.0/Ravia.Testing.xml", "<doc />");
                WriteEntry(zip, "buildTransitive/Ravia.Testing.targets", "<Project />");
                break;
            case "Ravia.App":
                WriteEntry(zip, "buildTransitive/Ravia.App.props", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.App.Native.props", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.App.targets", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.App.Native.targets", "<Project />");
                WriteEntry(zip, "build/Ravia.App.Native.props", "<Project />");
                WriteEntry(zip, "build/Ravia.App.Native.targets", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.App.Plugins.targets", "<Project />");
                WriteEntry(zip, "build/Ravia.App.Plugins.targets", "<Project />");
                break;
            case "Ravia.Host.MacOS":
                WriteEntry(zip, "lib/net11.0/Ravia.Host.MacOS.dll", "stub");
                WriteEntry(zip, "lib/net11.0/Ravia.Host.MacOS.xml", "<doc />");
                WriteEntry(zip, "build/Ravia.Host.MacOS.targets", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.Host.MacOS.targets", "<Project />");
                break;
            case "Ravia.MapLibre":
                WriteEntry(zip, "buildTransitive/Ravia.MapLibre.targets", "<Project />");
                break;
            case "Ravia.A2Ui":
                WriteEntry(zip, "analyzers/dotnet/cs/Ravia.A2Ui.Generators.dll", "stub");
                break;
            case "Ravia.Sqlite":
                WriteEntry(zip, "analyzers/dotnet/cs/Ravia.Sqlite.Generators.dll", "stub");
                WriteEntry(zip, "buildTransitive/Ravia.Sqlite.targets", "<Project />");
                break;
            case "Ravia.Cli":
                WriteEntry(zip, "tools/net11.0/any/runtimes/osx-arm64/native/libravia_native.dylib", "stub");
                break;
            case "Ravia.Web":
                WriteEntry(zip, "lib/net11.0/Ravia.Web.dll", "stub");
                WriteEntry(zip, "lib/net11.0/Ravia.Web.xml", "<doc />");
                WriteEntry(zip, "build/Ravia.Web.props", "<Project />");
                WriteEntry(zip, "build/Ravia.Web.targets", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.Web.props", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.Web.targets", "<Project />");
                foreach (string f in new[] { "ravia-web.js", "ravia-web-parity.js", "ravia-web-canvas2d.js", "ravia-web.css", "ravia-bridges.js" })
                {
                    WriteEntry(zip, $"staticwebassets/{f}", "// stub");
                }

                WriteEntry(zip, "tools/devhost/Ravia.Web.DevHost.dll", "stub");
                WriteEntry(zip, "tools/devhost/Ravia.Web.DevHost.runtimeconfig.json", "{}");
                WriteEntry(zip, "tools/devhost/Ravia.Web.DevHost.deps.json", "{}");
                break;
            case "Ravia.WebGpu":
                WriteEntry(zip, "lib/net11.0/Ravia.WebGpu.dll", "stub");
                WriteEntry(zip, "lib/net11.0/Ravia.WebGpu.xml", "<doc />");
                WriteEntry(zip, "build/Ravia.WebGpu.targets", "<Project />");
                WriteEntry(zip, "buildTransitive/Ravia.WebGpu.targets", "<Project />");
                foreach (string f in new[]
                {
                    "ravia-webgpu.js", "ravia-webgpu-canvas2d.js", "ravia-webgpu-fx.js", "ravia-webgpu-input.js",
                    "ravia-webgpu-ime.js", "ravia-webgpu-lifecycle.js", "ravia-webgpu-raster.js", "ravia-webgpu-viewport.js",
                    "ravia-primitives.wgsl", "ravia-blur-kawase.wgsl", "ravia-fx-core.wgsl", "ravia-fx-procedural.wgsl", "ravia-light-sdf.wgsl",
                })
                {
                    WriteEntry(zip, $"staticwebassets/{f}", "// stub");
                }

                break;
            case "Ravia.Fx":
            case "Ravia.Video.Apple":
                WriteEntry(zip, $"lib/net11.0/{pkgId}.dll", "stub");
                WriteEntry(zip, $"lib/net11.0/{pkgId}.xml", "<doc />");
                break;
            case "Ravia.Video.Web":
            case "Ravia.MapLibre.Web":
            case "Ravia.Audio.Web":
            case "Ravia.Camera.Web":
                WriteEntry(zip, $"lib/net11.0/{pkgId}.dll", "stub");
                WriteEntry(zip, $"lib/net11.0/{pkgId}.xml", "<doc />");
                WriteEntry(zip, $"build/{pkgId}.targets", "<Project />");
                WriteEntry(zip, $"buildTransitive/{pkgId}.targets", "<Project />");
                string[] assets = pkgId switch
                {
                    "Ravia.Video.Web" => ["ravia-web-video.js"],
                    "Ravia.MapLibre.Web" => ["ravia-web-maplibre.js", "ravia-web-maplibre-overlays.js"],
                    "Ravia.Audio.Web" => ["ravia-web-audio.js", "ravia-web-audio-worklet.js"],
                    _ => ["ravia-web-camera.js"],
                };
                foreach (string asset in assets)
                {
                    WriteEntry(zip, $"staticwebassets/{asset}", "// stub");
                }

                break;
            case "Ravia.Video":
            case "Ravia.Camera":
            case "Ravia.Audio":
            case "Ravia.WebView":
                string mVer = pluginManifestVersionOverride ?? version;
                WriteEntry(zip, $"lib/net11.0/{pkgId}.dll", "stub");
                WriteEntry(zip, "ravia/ravia.plugin.json", $"{{\"schemaVersion\":1,\"id\":\"{pkgId}\",\"version\":\"{mVer}\",\"kind\":\"native\",\"platforms\":{{\"macos\":{{\"package\":\"{pkgId}.Apple\",\"version\":\"{mVer}\",\"rids\":[\"osx-arm64\"],\"entryPoint\":\"{pkgId}.Apple.Plugin\"}}}}}}");
                break;
            default:
                WriteEntry(zip, $"lib/net11.0/{pkgId}.dll", "stub");
                break;
        }
    }

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
        using Stream stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test output directory.");
    }

    private sealed class StatefulMobileRoot : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public StatefulMobileChild Child { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 10u, 1u, out StatefulMobileChild? child, out ComponentId childId))
            {
                child = Child;
                childId = b.MountChild(selfId, 10u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class StatefulMobileChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int LiveCounter { get; set; }

        public void TouchDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Box(Style.Default, selfId.Value, 2u);
        }
    }

    private sealed class MemoizedParentRoot : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public MemoizedMiddle Middle { get; } = new();
        public HotReloadSibling UntouchedSibling { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenCol(Style.Default, selfId.Value, 100u);
            if (!b.TryGetChild(selfId, 101u, 1u, out MemoizedMiddle? mid, out ComponentId midId))
            {
                mid = Middle;
                midId = b.MountChild(selfId, 101u, 1u, mid);
            }

            b.RenderChild(mid, midId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 102u, 2u, out HotReloadSibling? sib, out ComponentId sibId))
            {
                sib = UntouchedSibling;
                sibId = b.MountChild(selfId, 102u, 2u, sib);
            }

            b.RenderChild(sib, sibId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class MemoizedMiddle : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public HotReloadLeaf Leaf { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenCol(Style.Default, selfId.Value, 200u);
            if (!b.TryGetChild(selfId, 201u, 1u, out HotReloadLeaf? leaf, out ComponentId leafId))
            {
                leaf = Leaf;
                leafId = b.MountChild(selfId, 201u, 1u, leaf);
            }

            b.RenderChild(leaf, leafId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class HotReloadLeaf : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int SavedValue { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Box(Style.Default, selfId.Value, 300u);
        }
    }

    private sealed class HotReloadSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int SavedValue { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Box(Style.Default, selfId.Value, 400u);
        }
    }

    private sealed class MockFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 1, 64);
        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }
}
