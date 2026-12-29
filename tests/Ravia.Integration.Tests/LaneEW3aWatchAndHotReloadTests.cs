using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m3a")]
[Trait("Requires", "M3a")]
public sealed class LaneEW3aWatchAndHotReloadTests
{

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

        // 3. Run the declared Debug build of samples/Ravia.Samples.M3a with --check-hot-reload
        BuiltFixture m3a = BuiltFixtures.Get("M3a");
        ProcessCommandResult checkRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
            m3a.AppHostPath,
            ["--check-hot-reload"]);
        Assert.Equal(0, checkRes.ExitCode);
        Assert.Contains("hot-reload-check=ok", checkRes.StandardOutput, StringComparison.Ordinal);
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
}
