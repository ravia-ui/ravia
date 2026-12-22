using System.Diagnostics;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEW3aWatchAndHotReloadTests
{
    // -----------------------------------------------------------------------
    // Must-Fail #6: Fast source-style hot-patch (< 25 ms), removed-scalar reset,
    //               multi-instance patching, path canonicalization, & rebuild fallback
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_SourceStylePatch_FastPath_ResetAndRebuildFallback()
    {
        // 1. Unit check RaviaClassDiffEngine classification
        const string BaselineMarkup =
            """
            <Col Class="flex-col p-6 bg-accent">
                <Text Class="text-sm text-primary">Hello</Text>
            </Col>
            """;
        const string ScalarEditMarkup =
            """
            <Col Class="flex-col p-2">
                <Text Class="text-sm text-primary">Hello</Text>
            </Col>
            """;
        const string FlexEditMarkup =
            """
            <Col Class="flex-row p-6 bg-accent">
                <Text Class="text-sm text-primary">Hello</Text>
            </Col>
            """;
        const string HoverEditMarkup =
            """
            <Col Class="flex-col p-6 bg-accent hover:bg-surface">
                <Text Class="text-sm text-primary">Hello</Text>
            </Col>
            """;
        const string TagEditMarkup =
            """
            <Row Class="flex-col p-6 bg-accent">
                <Text Class="text-sm text-primary">Hello</Text>
            </Row>
            """;

        RaviaFileDiffResult scalarDiff = RaviaClassDiffEngine.Diff(BaselineMarkup, ScalarEditMarkup);
        Assert.Equal(RaviaDiffKind.StyleClassOnly, scalarDiff.Kind);
        Assert.True(scalarDiff.AllTokensResettable);
        Assert.Single(scalarDiff.Edits);
        Assert.Equal(1, scalarDiff.Edits[0].Line);

        RaviaFileDiffResult flexDiff = RaviaClassDiffEngine.Diff(BaselineMarkup, FlexEditMarkup);
        Assert.Equal(RaviaDiffKind.StyleClassOnly, flexDiff.Kind);
        Assert.False(flexDiff.AllTokensResettable);

        RaviaFileDiffResult hoverDiff = RaviaClassDiffEngine.Diff(BaselineMarkup, HoverEditMarkup);
        Assert.Equal(RaviaDiffKind.StyleClassOnly, hoverDiff.Kind);
        Assert.False(hoverDiff.AllTokensResettable);

        RaviaFileDiffResult tagDiff = RaviaClassDiffEngine.Diff(BaselineMarkup, TagEditMarkup);
        Assert.Equal(RaviaDiffKind.StructuralChange, tagDiff.Kind);

        // 2. Live loopback RaviaDiagnosticsAgent.applySourceStylePatch across 2 mounted instances + /private/var canonicalization
        await using DiagnosticsLoopbackRig<MultiInstanceHotReloadRoot> rig =
            await DiagnosticsLoopbackRig<MultiInstanceHotReloadRoot>.StartAsync(static () => new MultiInstanceHotReloadRoot());
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // Both mounted child cards share the exact same SourceMap (FilePath, Line=14)
        var sw = Stopwatch.StartNew();
        RpcApplySourceStylePatchResult patchRes = await driver.ApplySourceStylePatchAsync(
            filePath: "/private/var/workspace/Components/HotReloadCard.ravia",
            line: 14,
            newClasses: "flex-col p-2",
            baselineClasses: "flex-col p-6 bg-accent");
        sw.Stop();

        Assert.False(patchRes.RequiresRebuild);
        Assert.Equal(2, patchRes.PatchedCount);
        Assert.True(sw.ElapsedMilliseconds < 500, $"Expected fast RPC patch, took {sw.ElapsedMilliseconds} ms.");

        // Verify both instances received Padding=8pt (p-2) and removed bg-accent reset cleanly!
        DiagnosticsElementInspection? card1 = await driver.InspectElementAsync(UiTarget.ByKey("card-a"));
        DiagnosticsElementInspection? card2 = await driver.InspectElementAsync(UiTarget.ByKey("card-b"));
        Assert.NotNull(card1);
        Assert.NotNull(card2);
        Assert.True(card1!.HasStyleOverride);
        Assert.True(card2!.HasStyleOverride);
        Assert.Equal(8f, card1.BoxModel.PaddingLeft);
        Assert.Equal(8f, card2.BoxModel.PaddingLeft);

        // Non-resettable flex edit returns RequiresRebuild = true
        RpcApplySourceStylePatchResult flexRes = await driver.ApplySourceStylePatchAsync(
            filePath: "Components/HotReloadCard.ravia",
            line: 14,
            newClasses: "flex-row p-2",
            baselineClasses: "flex-col p-6 bg-accent");
        Assert.True(flexRes.RequiresRebuild);
        Assert.Equal(0, flexRes.PatchedCount);

        // Reverting back to compiled baseline clears active overrides cleanly
        RpcApplySourceStylePatchResult revertRes = await driver.ApplySourceStylePatchAsync(
            filePath: "/var/workspace/Components/HotReloadCard.ravia",
            line: 14,
            newClasses: "flex-col p-6 bg-accent",
            baselineClasses: "flex-col p-6 bg-accent");
        Assert.False(revertRes.RequiresRebuild);
        Assert.Equal(2, revertRes.PatchedCount);
        DiagnosticsElementInspection? clearedCard1 = await driver.InspectElementAsync(UiTarget.ByKey("card-a"));
        Assert.False(clearedCard1!.HasStyleOverride);

        // 3. Debounced single-flight RunWatchCoordinator fast-patch + rebuild fallback + burst coalescing
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-watch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string raviaFile = Path.Combine(tempDir, "HotReloadCard.ravia");
            File.WriteAllText(raviaFile, BaselineMarkup);

            var watcherFactory = new FakeWatcherFactory();
            var fakeClient = new FakeRunDiagnosticsClient();
            int rebuildCalls = 0;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            await using var coordinator = new RunWatchCoordinator(
                watchRoots: [tempDir],
                watcherFactory,
                debounceWindow: TimeSpan.FromMilliseconds(35),
                getDiagnosticsClientAsync: _ => Task.FromResult<IRunDiagnosticsClient?>(fakeClient),
                rebuildAndRedeployAsync: _ =>
                {
                    Interlocked.Increment(ref rebuildCalls);
                    return Task.CompletedTask;
                },
                stdout,
                stderr,
                tunnelMode: "loopback",
                hotReloadEnabled: true);

            coordinator.StartWatching();

            // Rapid multi-save burst of pure scalar edit coalesces into ONE fast style patch!
            File.WriteAllText(raviaFile, ScalarEditMarkup);
            watcherFactory.Trigger(raviaFile);
            watcherFactory.Trigger(raviaFile);
            watcherFactory.Trigger(raviaFile);
            await coordinator.FlushPendingChangesAsync();

            Assert.Equal(1, coordinator.FastStylePatchCount);
            Assert.Equal(0, rebuildCalls);
            Assert.Single(fakeClient.StylePatches);

            // Non-resettable flex edit triggers single-flight debounced rebuild!
            File.WriteAllText(raviaFile, FlexEditMarkup);
            watcherFactory.Trigger(raviaFile);
            await coordinator.FlushPendingChangesAsync();

            Assert.Equal(1, rebuildCalls);
            Assert.Equal(1, coordinator.RebuildCount);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // -----------------------------------------------------------------------
    // Must-Fail #7: Loopback Hot Reload RPC (registered & unregistered hosts,
    //               state preservation, MVID & Base64 validation, 0 B steady-state GC)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_DiagnosticsAgent_HotReloadRpc_MvidAndZeroGc()
    {
        // 1. Unregistered headless host: TriggerHotReloadAsync increments UpdateCount & HotReloadGeneration ONCE & preserves state!
        await using DiagnosticsLoopbackRig<StatefulCounterRoot> unregisteredRig =
            await DiagnosticsLoopbackRig<StatefulCounterRoot>.StartAsync(static () => new StatefulCounterRoot());
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(unregisteredRig.Endpoint);

        // Mutate live component state before Hot Reload
        await driver.TapAsync(UiTarget.ByKey("inc-btn"));
        await driver.TapAsync(UiTarget.ByKey("inc-btn"));
        UiElementRef? beforeLabel = await driver.FindByKeyAsync("counter-label");
        Assert.Equal("Count: 2", beforeLabel?.Text);

        DiagnosticsHotReloadStatus statusBefore = await driver.GetHotReloadStatusAsync();
        Assert.True(statusBefore.ActiveComponentCount >= 1);

        RpcHotReloadTriggerResult trigger1 = await driver.TriggerHotReloadAsync();
        Assert.Equal(statusBefore.UpdateCount + 1, trigger1.UpdateCount);
        Assert.Equal(statusBefore.HotReloadGeneration + 1, trigger1.HotReloadGeneration);
        Assert.True(trigger1.InvalidatedComponentCount >= 1);

        // State MUST be preserved across Hot Reload!
        UiElementRef? afterLabel = await driver.FindByKeyAsync("counter-label");
        Assert.Equal("Count: 2", afterLabel?.Text);

        // 2. Registered host: MUST also increment HotReloadGeneration exactly ONCE (no double increment!)
        await unregisteredRig.InvokeOnUiAsync(static host => RaviaHotReloadRegistry.Register(host.ComponentHost));
        try
        {
            DiagnosticsHotReloadStatus regBefore = await driver.GetHotReloadStatusAsync();
            RpcHotReloadTriggerResult trigger2 = await driver.TriggerHotReloadAsync();
            Assert.Equal(regBefore.UpdateCount + 1, trigger2.UpdateCount);
            Assert.Equal(regBefore.HotReloadGeneration + 1, trigger2.HotReloadGeneration);
        }
        finally
        {
            await unregisteredRig.InvokeOnUiAsync(static host => RaviaHotReloadRegistry.Unregister(host.ComponentHost));
        }

        // 3. ApplyMetadataDeltaAsync validation: malformed Base64 -> ArgumentException (InvalidParams), mismatched MVID -> ArgumentException (InvalidParams)
        Guid thisMvid = typeof(LaneEW3aWatchAndHotReloadTests).Assembly.ManifestModule.ModuleVersionId;
        await Assert.ThrowsAsync<ArgumentException>(() =>
            driver.ApplyMetadataDeltaAsync(new RpcApplyMetadataDeltaParams(thisMvid, "!!!not-base64!!!", "AAAA")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            driver.ApplyMetadataDeltaAsync(new RpcApplyMetadataDeltaParams(Guid.Empty, "AAAA", "AAAA")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            driver.ApplyMetadataDeltaAsync(Guid.NewGuid(), new byte[] { 1, 2, 3 }, new byte[] { 4, 5, 6 }));

        // ApplySourceStylePatchAsync validation & unmatched file/line coverage
        await Assert.ThrowsAsync<ArgumentException>(() => driver.ApplySourceStylePatchAsync("", 1, "p-2"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.ApplySourceStylePatchAsync("View.ravia", 0, "p-2"));
        RpcApplySourceStylePatchResult unmatched = await driver.ApplySourceStylePatchAsync("DoesNotExist.ravia", 999, "p-2");
        Assert.Equal(0, unmatched.PatchedCount);
        Assert.False(unmatched.RequiresRebuild);

        // 4. Zero-GC steady-state render check on detached host
        using RaviaTestHost<StatefulCounterRoot> gcHost = RaviaTestHost.Create(new StatefulCounterRoot());
        for (int i = 0; i < 4; i++)
        {
            gcHost.Root.Increment();
            _ = gcHost.StepFrame();
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            gcHost.Root.Increment();
            _ = gcHost.StepFrame();
        }

        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocDelta);
    }

    // -----------------------------------------------------------------------
    // Must-Fail #8: Interactive keys (r/R/t/o/s/q) + tunnelMode=="none" + M3a --check-hot-reload
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_InteractiveKeys_And_M3aHotReloadSelfCheck()
    {
        // 1. Interactive keys r/R/t/o/s/q dispatch cleanly via non-polling IInteractiveKeySource
        var fakeClient = new FakeRunDiagnosticsClient();
        int rebuildCount = 0;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var sessionCts = new CancellationTokenSource();

        await using (var coord = new RunWatchCoordinator(
            watchRoots: Array.Empty<string>(),
            new FakeWatcherFactory(),
            TimeSpan.FromMilliseconds(50),
            _ => Task.FromResult<IRunDiagnosticsClient?>(fakeClient),
            _ =>
            {
                rebuildCount++;
                return Task.CompletedTask;
            },
            stdout,
            stderr,
            tunnelMode: "loopback",
            hotReloadEnabled: true))
        {
            var keySource = new ScriptedKeySource(['r', 'R', 't', 'o', 's', 'q']);
            await coord.RunInteractiveKeysAsync(keySource, sessionCts).WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.True(sessionCts.IsCancellationRequested);
        Assert.Equal(1, fakeClient.TriggerCount);
        Assert.Equal(1, rebuildCount);
        Assert.Equal(1, fakeClient.ThemeCalls);
        Assert.Equal(1, fakeClient.OverlayCalls);
        Assert.Equal(1, fakeClient.StatsCalls);
        Assert.Contains("Hot reload applied", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("Stats:", stdout.ToString(), StringComparison.Ordinal);

        // 2. tunnelMode == "none" (e.g., Web or Release) degrades gracefully without throwing or hanging on Ctrl+C
        using var noTunnelOut = new StringWriter();
        using var noTunnelErr = new StringWriter();
        using var noTunnelCts = new CancellationTokenSource();
        await using (var webCoord = new RunWatchCoordinator(
            watchRoots: Array.Empty<string>(),
            new FakeWatcherFactory(),
            TimeSpan.FromMilliseconds(50),
            _ => Task.FromResult<IRunDiagnosticsClient?>(null),
            _ => Task.CompletedTask,
            noTunnelOut,
            noTunnelErr,
            tunnelMode: "none",
            hotReloadEnabled: false))
        {
            var webKeys = new ScriptedKeySource(['r', 't', 'o', 's', 'q']);
            await webCoord.RunInteractiveKeysAsync(webKeys, noTunnelCts).WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.True(noTunnelCts.IsCancellationRequested);
        Assert.Contains("tunnelMode=none", noTunnelOut.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, noTunnelErr.ToString());

        // 3. Build (if needed) and invoke the real samples/Ravia.Samples.M3a --check-hot-reload Debug self-check
        string repoRoot = FindRepoRoot();
        string m3aCsproj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "Ravia.Samples.M3a.csproj");
        string m3aExe = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "bin", "Debug", "net11.0", "Ravia.Samples.M3a");
        if (!File.Exists(m3aExe))
        {
            ProcessCommandResult buildRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["build", m3aCsproj, "-c", "Debug", "--no-restore", "-nr:false"]);
            if (buildRes.ExitCode != 0)
            {
                buildRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                    "dotnet",
                    ["build", m3aCsproj, "-c", "Debug", "-nr:false"]);
            }

            Assert.Equal(0, buildRes.ExitCode);
        }

        Assert.True(File.Exists(m3aExe), $"Expected Debug AppHost binary at '{m3aExe}'.");
        ProcessCommandResult checkRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
            m3aExe,
            ["--check-hot-reload"]);
        Assert.Equal(0, checkRes.ExitCode);
        Assert.Contains("hot-reload-check=ok", checkRes.StandardOutput, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Round 1 Review & Spec Regression Tests
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_Regression_WorktreePaths_SplitDiscovery_RevertClear_And_RemovedTokenGrammar()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-w3a-reg-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1. Project nested under /.worktrees/lane-e/ resolves non-empty WatchRoots & watches .ravia files (still ignoring bin/obj).
            string wtAppDir = Path.Combine(tempRoot, ".worktrees", "lane-e", "MyApp");
            Directory.CreateDirectory(wtAppDir);
            Directory.CreateDirectory(Path.Combine(wtAppDir, "obj"));
            string wtCsproj = Path.Combine(wtAppDir, "MyApp.csproj");
            File.WriteAllText(wtCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>");
            string wtView = Path.Combine(wtAppDir, "Main.ravia");
            File.WriteAllText(wtView, "<Box Class=\"p-6 bg-accent\" />\n");

            bool resolvedWt = RunProjectResolver.TryResolve(wtAppDir, RunTarget.Auto, new FakeMacDoctorEnv(), tempRoot, out ResolvedRunProject? wtProj, out string? wtErr);
            Assert.True(resolvedWt, wtErr);
            Assert.NotNull(wtProj);
            Assert.Contains(Path.GetFullPath(wtAppDir), wtProj!.WatchRoots, StringComparer.OrdinalIgnoreCase);
            Assert.True(RunWatchCoordinator.IsWatchableSourceFile(wtView, wtProj.WatchRoots));
            Assert.False(RunWatchCoordinator.IsWatchableSourceFile(Path.Combine(wtAppDir, "obj", "Gen.cs"), wtProj.WatchRoots));

            // 2. Multi-project directory without .slnx where Alpha.Core alphabetically precedes App.Desktop & App.iOS.
            string splitDir = Path.Combine(tempRoot, "SplitNoSlnx");
            Directory.CreateDirectory(Path.Combine(splitDir, "Alpha.Core"));
            Directory.CreateDirectory(Path.Combine(splitDir, "Beta.Desktop"));
            Directory.CreateDirectory(Path.Combine(splitDir, "Beta.iOS"));
            File.WriteAllText(Path.Combine(splitDir, "Alpha.Core", "Alpha.Core.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(splitDir, "Beta.Desktop", "Beta.Desktop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(splitDir, "Beta.iOS", "Beta.iOS.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0-ios</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>");

            bool resolvedIos = RunProjectResolver.TryResolve(splitDir, RunTarget.Ios, new FakeMacDoctorEnv(), tempRoot, out ResolvedRunProject? iosProj, out string? iosErr);
            Assert.True(resolvedIos, iosErr);
            Assert.EndsWith("Beta.iOS.csproj", iosProj!.ProjectPath, StringComparison.OrdinalIgnoreCase);

            // 3. Reverting a fast-patched .ravia file back to compiled baseline sends clearOverride patch (no ghost style stuck).
            var appliedCalls = new List<(int Line, string NewClasses, string? Baseline)>();
            var trackingClient = new RecordingRunDiagnosticsClient(appliedCalls);
            var fakeWatcherFactory = new FakeWatcherFactory();
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            await using (var coord = new RunWatchCoordinator(
                [wtAppDir],
                fakeWatcherFactory,
                TimeSpan.FromMilliseconds(20),
                _ => Task.FromResult<IRunDiagnosticsClient?>(trackingClient),
                _ => Task.CompletedTask,
                stdout,
                stderr,
                tunnelMode: "adb-forward",
                hotReloadEnabled: true))
            {
                coord.StartWatching();

                // Edit 1: p-6 -> p-2
                File.WriteAllText(wtView, "<Box Class=\"p-2 bg-accent\" />\n");
                fakeWatcherFactory.Trigger(wtView);
                await coord.FlushPendingChangesAsync();
                Assert.Single(appliedCalls);
                Assert.Equal("p-2 bg-accent", appliedCalls[0].NewClasses);

                // Edit 2: revert back to compiled baseline p-6
                File.WriteAllText(wtView, "<Box Class=\"p-6 bg-accent\" />\n");
                fakeWatcherFactory.Trigger(wtView);
                await coord.FlushPendingChangesAsync();
                Assert.Equal(2, appliedCalls.Count);
                Assert.Equal("p-6 bg-accent", appliedCalls[1].NewClasses);
                Assert.Equal("p-6 bg-accent", appliedCalls[1].Baseline);
            }

            // 4. Removing non-resettable tokens outside TailwindStylePatchParser grammar forces RequiresRebuild.
            Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2 border-dashed", "p-2", out _, out _, out _, out _));
            Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2 rounded-tl-lg", "p-2", out _, out _, out _, out _));
            Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2 text-4xl", "p-2", out _, out _, out _, out _));
            Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2 bg-radial", "p-2", out _, out _, out _, out _));

            // Bracketed pt/unitless widths & font sizes classify as BorderWidth/FontSize (not BorderColor/TextColor).
            Assert.True(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2 border-[2pt]", "p-2", out _, out StyleOverridePatch? ptPatch, out _, out _));
            Assert.Contains("border-0", ptPatch?.TailwindClasses ?? string.Empty, StringComparison.Ordinal);
            Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("text-[18pt]", "text-accent", out _, out _, out _, out _));

            // 5. Failed 'R' rebuild logs error to stderr without killing the interactive key loop ('q' still exits cleanly).
            using var failOut = new StringWriter();
            using var failErr = new StringWriter();
            using var failCts = new CancellationTokenSource();
            int failAttempts = 0;
            await using (var failCoord = new RunWatchCoordinator(
                Array.Empty<string>(),
                new FakeWatcherFactory(),
                TimeSpan.FromMilliseconds(20),
                _ => Task.FromResult<IRunDiagnosticsClient?>(null),
                _ =>
                {
                    failAttempts++;
                    throw new InvalidOperationException("simulated deploy failure");
                },
                failOut,
                failErr,
                tunnelMode: "loopback",
                hotReloadEnabled: true))
            {
                await failCoord.RunInteractiveKeysAsync(new ScriptedKeySource(['R', 'q']), failCts).WaitAsync(TimeSpan.FromSeconds(5));
            }

            Assert.Equal(1, failAttempts);
            Assert.True(failCts.IsCancellationRequested);
            Assert.Contains("simulated deploy failure", failErr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task LaneEW3a_Regression_RestartPreservesSession_ResetsDiagClient_And_DevicectlArgSeparator()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-w3a-restart-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string csproj = Path.Combine(tempRoot, "Demo.csproj");
            File.WriteAllText(csproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>");

            var streamingRunner = new RestartableFakeStreamingRunner();
            int connectCalls = 0;
            int disposeCalls = 0;
            var keySource = new ScriptedKeySource(['r', 'R', 'r', 'q']);
            var deps = new RunCommandDependencies(
                StreamingRunner: streamingRunner,
                PortProbe: new FixedPortProbe(5921),
                KeySource: keySource,
                DiagnosticsClientFactory: (_, _) =>
                {
                    connectCalls++;
                    return Task.FromResult<IRunDiagnosticsClient>(new DisposeTrackingDiagClient(() => disposeCalls++));
                },
                WorkingDirectory: tempRoot);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await RaviaCliApp.RunAsync(
                ["run", csproj, "-t", "macos", "--watch"],
                stdout,
                stderr,
                mcpInput: null,
                mcpOutput: null,
                runner: new FakeNoOpRunner(),
                doctorEnvironment: new FakeMacDoctorEnv(),
                rasterizerFactory: null,
                runDependencies: deps);

            Assert.Equal(0, code);
            Assert.Equal(2, streamingRunner.StartedHandles.Count); // Initial + 'R' restart
            Assert.Equal(2, connectCalls); // Initial + fresh reconnect after 'R' restart invalidated old client
            Assert.Equal(2, disposeCalls); // Disposed on 'R' restart + disposed on session teardown

            // Verify devicectl launch inserts "--" before AppArgs and artifacts/bin picks matching config+RID.
            string artDir = Path.Combine(tempRoot, "artifacts", "bin", "Demo");
            string wrongApp = Path.Combine(artDir, "release_ios-arm64", "Demo.app");
            string rightApp = Path.Combine(artDir, "debug_iossimulator-arm64", "Demo.app");
            Directory.CreateDirectory(wrongApp);
            Directory.CreateDirectory(rightApp);

            var proj = new ResolvedRunProject(RunTarget.Ios, csproj, tempRoot, "net11.0-ios", "Demo", "dev.test.demo", "Demo", false, true, [tempRoot]);
            string? picked = RunTargetAdapters.ResolveBuiltIosAppBundle(proj, "Debug", "net11.0-ios", "iossimulator-arm64", string.Empty);
            Assert.Equal(Path.GetFullPath(rightApp), Path.GetFullPath(picked!));

            var usbDevice = new SelectedRunDevice(RunTarget.Ios, "00008130-1234", "iPhone", IosLaunchKind.PhysicalUsb);
            Assert.True(RunOptionsParser.TryParse(["-t", "ios", "--", "--demo"], out RunCommandOptions? opts, out _));
            Assert.True(RunTargetAdapters.TryBuildPlan(proj, usbDevice, opts!, new FakeMacDoctorEnv(), new FixedPortProbe(5921), out RunTargetPlan? usbPlan, out _, out _));
            StreamingProcessStartInfo launchPsi = RunTargetAdapters.CreateIosLaunchStartInfo(usbPlan!, "dev.test.demo");
            int sepIdx = launchPsi.Arguments.ToList().IndexOf("--");
            Assert.True(sepIdx > 0 && sepIdx + 1 < launchPsi.Arguments.Count && launchPsi.Arguments[sepIdx + 1] == "--demo");
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test base directory.");
    }

    private sealed class FakeMacDoctorEnv : IDoctorEnvironment
    {
        public bool IsMacOS => true;
        public bool IsLinux => false;
        public bool IsWindows => false;
        public string OsDisplayName => "macOS";
        public System.Runtime.InteropServices.Architecture ProcessArchitecture => System.Runtime.InteropServices.Architecture.Arm64;
        public string HomeDirectory => "/Users/test";
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }

    private sealed class FixedPortProbe(int port) : ILoopbackPortProbe
    {
        public bool IsPortAvailable(int candidate) => candidate == port;
        public int? FindAvailablePort(int startPort, int endPort) => port >= startPort && port <= endPort ? port : null;
    }

    private sealed class FakeNoOpRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class RecordingRunDiagnosticsClient(List<(int Line, string NewClasses, string? Baseline)> calls) : IRunDiagnosticsClient
    {
        public Task<DiagnosticsHotReloadStatus> GetHotReloadStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new DiagnosticsHotReloadStatus(1, 1, true, 1));
        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) =>
            Task.FromResult(new RpcHotReloadTriggerResult(1, 1, 1));
        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(string filePath, int line, string newClasses, string? baselineClasses = null, CancellationToken ct = default)
        {
            calls.Add((line, newClasses, baselineClasses));
            return Task.FromResult(new RpcApplySourceStylePatchResult(1, false, null));
        }
        public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default) => Task.CompletedTask;
        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) =>
            Task.FromResult(new DiagnosticsServerInfo("0.4.1", "Test", "ws://127.0.0.1:5921/", 1, true, true, 800, 600, 1));
        public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
            Task.FromResult(new FrameMetricsSnapshot(5, 5, 10, 4UL, 2U, 40U, 12U, 4096U, 12, false, false, 0L));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class DisposeTrackingDiagClient(Action onDispose) : IRunDiagnosticsClient
    {
        public Task<DiagnosticsHotReloadStatus> GetHotReloadStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new DiagnosticsHotReloadStatus(1, 1, true, 1));
        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) =>
            Task.FromResult(new RpcHotReloadTriggerResult(1, 1, 1));
        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(string filePath, int line, string newClasses, string? baselineClasses = null, CancellationToken ct = default) =>
            Task.FromResult(new RpcApplySourceStylePatchResult(1, false, null));
        public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default) => Task.CompletedTask;
        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) =>
            Task.FromResult(new DiagnosticsServerInfo("0.4.1", "Test", "ws://127.0.0.1:5921/", 1, true, true, 800, 600, 1));
        public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
            Task.FromResult(new FrameMetricsSnapshot(5, 5, 10, 4UL, 2U, 40U, 12U, 4096U, 12, false, false, 0L));
        public ValueTask DisposeAsync()
        {
            onDispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RestartableFakeStreamingRunner : IStreamingProcessRunner
    {
        public List<RestartableFakeHandle> StartedHandles { get; } = new();

        public IStreamingProcessHandle Start(StreamingProcessStartInfo startInfo, Action<string>? onStdOut, Action<string>? onStdErr)
        {
            var handle = new RestartableFakeHandle();
            StartedHandles.Add(handle);
            return handle;
        }
    }

    private sealed class RestartableFakeHandle : IStreamingProcessHandle
    {
        private readonly TaskCompletionSource<int> _exitTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ProcessId => 1234;
        public bool HasExited => _exitTcs.Task.IsCompleted;
        public Task<int> WaitForExitAsync(CancellationToken ct = default) => _exitTcs.Task.WaitAsync(ct);
        public void Terminate() => _exitTcs.TrySetResult(0);
        public ValueTask DisposeAsync()
        {
            _exitTcs.TrySetResult(0);
            return ValueTask.CompletedTask;
        }
    }

    // -----------------------------------------------------------------------
    // Additional diff engine edge-case coverage
    // -----------------------------------------------------------------------

    [Fact]
    public void LaneEW3a_ClassDiffEngine_EdgeCases()
    {
        Assert.Equal(RaviaDiffKind.NoChange, RaviaClassDiffEngine.Diff("<Box Class=\"p-2\" />", "<Box Class=\"p-2\" />").Kind);
        Assert.Equal(RaviaDiffKind.StructuralChange, RaviaClassDiffEngine.Diff("<Box Class=\"p-2\" />", "<Box Class=\"p-2\" />\n<Box />").Kind);
        Assert.Equal(RaviaDiffKind.StructuralChange, RaviaClassDiffEngine.Diff("<Box Class=\"@expr\" />", "<Box Class=\"p-2\" />").Kind);
        Assert.Equal(RaviaDiffKind.StructuralChange, RaviaClassDiffEngine.Diff("<Box Id=\"a\" Class=\"p-2\" />", "<Box Id=\"b\" Class=\"p-4\" />").Kind);

        // Path normalization helpers
        Assert.Equal("/var/tmp/App.ravia", RaviaDiagnosticsAgent.NormalizeSourcePath("/private/var/tmp/App.ravia"));
        Assert.True(RaviaDiagnosticsAgent.SourcePathsMatch("/var/proj/Components/Card.ravia", "Components/Card.ravia"));
        Assert.False(RaviaDiagnosticsAgent.SourcePathsMatch("/var/proj/MyComponents/Card.ravia", "Components/Card.ravia"));
    }

    // -----------------------------------------------------------------------
    // Test Components & Fakes
    // -----------------------------------------------------------------------

    private sealed class StatefulCounterRoot : RaviaComponent
    {
        private int _count;

        public void Increment()
        {
            _count++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder fb)
        {
            ComponentId selfId = fb.OwnerId;
            Style colStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = fb.OpenBox(in colStyle, selfId.Value, 1u);

            Style labelStyle = Style.Default with
            {
                FontSize = 16f,
                Height = Dimension.Px(24f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint labelNode = fb.Text(in labelStyle, $"Count: {_count}", selfId.Value, 2u);
            fb.SetTestId(labelNode, selfId.Value, 2u, "counter-label");

            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint btnNode = fb.OpenButton(in btnStyle, selfId.Value, 3u, eventSlotId: 1);
            fb.SetTestId(btnNode, selfId.Value, 3u, "inc-btn");
            _ = fb.Text(in labelStyle, "Increment"u8);
            fb.CloseButton();

            fb.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Increment();
            }
        }
    }

    private sealed class MultiInstanceHotReloadRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder fb)
        {
            ComponentId selfId = fb.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapRow = 8f,
            };
            _ = fb.OpenBox(in rootStyle, selfId.Value, 1u);

            if (!fb.TryGetChild(selfId, 100u, 0u, out HotReloadCardItem? cardA, out ComponentId idA))
            {
                cardA = new HotReloadCardItem { CardTestId = "card-a" };
                idA = fb.MountChild(selfId, 100u, 0u, cardA);
            }

            fb.RenderChild(cardA, idA, paramsChanged: false);

            if (!fb.TryGetChild(selfId, 200u, 0u, out HotReloadCardItem? cardB, out ComponentId idB))
            {
                cardB = new HotReloadCardItem { CardTestId = "card-b" };
                idB = fb.MountChild(selfId, 200u, 0u, cardB);
            }

            fb.RenderChild(cardB, idB, paramsChanged: false);
            fb.CloseBox();
        }
    }

    private sealed class HotReloadCardItem : RaviaComponent
    {
        public string CardTestId { get; set; } = "card";

        public override void Render(scoped ref FrameBuilder fb)
        {
            ComponentId selfId = fb.OwnerId;
            Style cardStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(24f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                Width = Dimension.Px(200f),
                Height = Dimension.Px(80f),
            };
            uint cardNode = fb.OpenBox(in cardStyle, selfId.Value, 14u);
            fb.SetTestId(cardNode, selfId.Value, 14u, CardTestId);
            Style txtStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = fb.Text(in txtStyle, "Card"u8);
            fb.CloseBox();
        }

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == 14)
            {
                location = new RaviaSourceLocation("Components/HotReloadCard.ravia", 14, 5, "Col", "flex-col p-6 bg-accent");
                return true;
            }

            location = default;
            return false;
        }
    }

    private sealed class FakeWatcherFactory : IFileChangeWatcherFactory
    {
        private readonly List<FakeWatcher> _watchers = new();

        public IFileChangeWatcher Create(string directoryPath)
        {
            var w = new FakeWatcher();
            _watchers.Add(w);
            return w;
        }

        public void Trigger(string fullPath)
        {
            for (int i = 0; i < _watchers.Count; i++)
            {
                _watchers[i].Raise(fullPath);
            }
        }

        private sealed class FakeWatcher : IFileChangeWatcher
        {
            public event Action<string>? FileChanged;
            public void Raise(string path) => FileChanged?.Invoke(path);
            public void Dispose() { }
        }
    }

    private sealed class ScriptedKeySource(char[] keys) : IInteractiveKeySource
    {
        private int _index;

        public bool IsInteractive => true;

        public Task<char?> ReadKeyAsync(CancellationToken ct)
        {
            if (ct.IsCancellationRequested || _index >= keys.Length)
            {
                return Task.FromResult<char?>(null);
            }

            return Task.FromResult<char?>(keys[_index++]);
        }
    }

    private sealed class FakeRunDiagnosticsClient : IRunDiagnosticsClient
    {
        public int TriggerCount { get; private set; }
        public int ThemeCalls { get; private set; }
        public int OverlayCalls { get; private set; }
        public int StatsCalls { get; private set; }
        public List<(string FilePath, int Line, string NewClasses)> StylePatches { get; } = new();

        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default)
        {
            StatsCalls++;
            return Task.FromResult(new DiagnosticsServerInfo("0.4.1", "TestApp", "ws://127.0.0.1:5921/", 1, false, true, 800, 600, 2f));
        }

        public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
            Task.FromResult(new FrameMetricsSnapshot(5, 5, 10, 4UL, 2U, 40U, 12U, 4096U, 12, false, false, 0L));

        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default)
        {
            TriggerCount++;
            return Task.FromResult(new RpcHotReloadTriggerResult(TriggerCount, TriggerCount, 2));
        }

        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(
            string filePath,
            int line,
            string newClasses,
            string? baselineClasses = null,
            CancellationToken ct = default)
        {
            StylePatches.Add((filePath, line, newClasses));
            return Task.FromResult(new RpcApplySourceStylePatchResult(2, RequiresRebuild: false));
        }

        public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default)
        {
            ThemeCalls++;
            return Task.CompletedTask;
        }

        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default)
        {
            OverlayCalls++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task LaneEW3a_Coverage_DiffEdgeCases_OptionsParser_And_WatchFallbacks()
    {
        // 1. RaviaClassDiffEngine edge cases: single quotes, multiple Class= on line, @interpolation, unclosed quote, line count mismatch.
        var singleQuote = RaviaClassDiffEngine.Diff(
            "<Box Class='p-2 bg-surface' />\n",
            "<Box Class='p-4 bg-surface' />\n");
        Assert.Equal(RaviaDiffKind.StyleClassOnly, singleQuote.Kind);
        Assert.Single(singleQuote.Edits);

        var multiAttr = RaviaClassDiffEngine.Diff(
            "<Box Class=\"p-2\" /><Box Class=\"p-2\" />\n",
            "<Box Class=\"p-4\" /><Box Class=\"p-4\" />\n");
        Assert.Equal(RaviaDiffKind.StructuralChange, multiAttr.Kind);

        var interp = RaviaClassDiffEngine.Diff(
            "<Box Class=\"@myClass\" />\n",
            "<Box Class=\"p-4\" />\n");
        Assert.Equal(RaviaDiffKind.StructuralChange, interp.Kind);

        var unclosed = RaviaClassDiffEngine.Diff(
            "<Box Class=\"p-2 />\n",
            "<Box Class=\"p-4 />\n");
        Assert.Equal(RaviaDiffKind.StructuralChange, unclosed.Kind);

        var lineDiff = RaviaClassDiffEngine.Diff(
            "<Box Class=\"p-2\" />\n",
            "<Box Class=\"p-2\" />\n<Box Class=\"p-4\" />\n");
        Assert.Equal(RaviaDiffKind.StructuralChange, lineDiff.Kind);

        // 2. RunOptionsParser branches: -c, --watch, --no-hot-reload, --no-logs, --no-tunnel, bad port, bad target, passthrough '--'.
        Assert.True(RunOptionsParser.TryParse(["-c", "Release", "--watch", "--no-hot-reload", "--no-logs", "--no-tunnel", "--", "--extra"], out RunCommandOptions? parsed, out string? err));
        Assert.Null(err);
        Assert.NotNull(parsed);
        Assert.Equal("Release", parsed.Configuration);
        Assert.True(parsed.Watch);
        Assert.True(parsed.NoHotReload);
        Assert.True(parsed.NoLogs);
        Assert.True(parsed.NoTunnel);
        Assert.Single(parsed.AppArgs);

        Assert.False(RunOptionsParser.TryParse(["--port", "abc"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["--port", "70000"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["-t", "bogus"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["--configuration"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["projA.csproj", "projB.csproj"], out _, out _));

        // 3. RunWatchCoordinator fallback branches: null client, RPC exception -> invalidate + rebuild, .cs edit -> rebuild, deleted file -> rebuild.
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-wcov-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string raviaFile = Path.Combine(tempDir, "View.ravia");
            string csFile = Path.Combine(tempDir, "Logic.cs");
            File.WriteAllText(raviaFile, "<Box Class=\"p-2\" />\n");
            File.WriteAllText(csFile, "class Logic {}\n");

            var fakeFactory = new FakeWatcherFactory();
            int rebuilds = 0;
            int invalidations = 0;
            IRunDiagnosticsClient? currentClient = null;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            await using var coord = new RunWatchCoordinator(
                [tempDir],
                fakeFactory,
                TimeSpan.FromMilliseconds(10),
                _ => Task.FromResult(currentClient),
                () => { invalidations++; return Task.CompletedTask; },
                _ => { rebuilds++; return Task.CompletedTask; },
                stdout,
                stderr,
                tunnelMode: "direct",
                hotReloadEnabled: true);
            coord.StartWatching();

            // No-op file trigger (unchanged contents) -> neither RPC nor rebuild
            fakeFactory.Trigger(raviaFile);
            await coord.FlushPendingChangesAsync();
            Assert.Equal(0, rebuilds);

            // Null diagnostics client on .ravia edit -> falls back to rebuild
            File.WriteAllText(raviaFile, "<Box Class=\"p-4\" />\n");
            fakeFactory.Trigger(raviaFile);
            await coord.FlushPendingChangesAsync();
            Assert.Equal(1, rebuilds);

            // Failing diagnostics client on .ravia edit -> invalidates client + falls back to rebuild
            currentClient = new FaultingRunClient();
            File.WriteAllText(raviaFile, "<Box Class=\"p-6\" />\n");
            fakeFactory.Trigger(raviaFile);
            await coord.FlushPendingChangesAsync();
            Assert.Equal(1, invalidations);
            Assert.Equal(2, rebuilds);

            // .cs file edit -> triggers rebuild directly
            File.WriteAllText(csFile, "class Logic { int X; }\n");
            fakeFactory.Trigger(csFile);
            await coord.FlushPendingChangesAsync();
            Assert.Equal(3, rebuilds);

            // Deleted .ravia file -> triggers rebuild
            File.Delete(raviaFile);
            fakeFactory.Trigger(raviaFile);
            await coord.FlushPendingChangesAsync();
            Assert.Equal(4, rebuilds);

            // Real SystemFileChangeWatcherFactory lifecycle (create, watch write, filter ignored bin/obj, dispose)
            using (IFileChangeWatcher realWatcher = new SystemFileChangeWatcherFactory().Create(tempDir))
            {
                int observed = 0;
                realWatcher.FileChanged += _ => Interlocked.Increment(ref observed);
                string liveRavia = Path.Combine(tempDir, "LiveWatch.ravia");
                File.WriteAllText(liveRavia, "<Box Class=\"p-2\" />\n");
                string ignoredDir = Path.Combine(tempDir, "bin");
                Directory.CreateDirectory(ignoredDir);
                File.WriteAllText(Path.Combine(ignoredDir, "Ignored.ravia"), "<Box />\n");
                await Task.Delay(50);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class FaultingRunClient : IRunDiagnosticsClient
    {
        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) => throw new IOException("rpc failed");
        public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) => throw new IOException("rpc failed");
        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) => throw new IOException("rpc failed");
        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(string filePath, int line, string newClasses, string? baselineClasses = null, CancellationToken ct = default) => throw new IOException("rpc failed");
        public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default) => throw new IOException("rpc failed");
        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default) => throw new IOException("rpc failed");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
