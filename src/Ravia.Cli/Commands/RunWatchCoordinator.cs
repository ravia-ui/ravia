using System.Diagnostics.CodeAnalysis;
using Ravia.Diagnostics;
using Ravia.Testing;

namespace Ravia.Cli.Commands;

/// <summary>Injectable file-change watcher abstraction backed by <see cref="FileSystemWatcher"/> in production.</summary>
internal interface IFileChangeWatcher : IDisposable
{
    event Action<string>? FileChanged;
}

/// <summary>Factory creating <see cref="IFileChangeWatcher"/> instances per watch root directory.</summary>
internal interface IFileChangeWatcherFactory
{
    IFileChangeWatcher Create(string directoryPath);
}

/// <summary>Non-polling interactive key source detached cleanly on session cancellation.</summary>
internal interface IInteractiveKeySource
{
    bool IsInteractive { get; }
    Task<char?> ReadKeyAsync(CancellationToken ct);
}

/// <summary>Minimal live diagnostics client interface wrapping <see cref="RaviaRemoteDriver"/> for testability.</summary>
internal interface IRunDiagnosticsClient : IAsyncDisposable
{
    Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default);
    Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default);
    Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default);
    Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(
        string filePath,
        int line,
        string newClasses,
        string? baselineClasses = null,
        CancellationToken ct = default);
    Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default);
    Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default);
}

/// <summary>Production adapter wrapping <see cref="RaviaRemoteDriver"/> as <see cref="IRunDiagnosticsClient"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class RemoteDriverRunDiagnosticsClient(RaviaRemoteDriver driver) : IRunDiagnosticsClient
{
    public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) =>
        driver.GetServerInfoAsync(ct);

    public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
        driver.GetFrameMetricsAsync(ct);

    public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) =>
        driver.TriggerHotReloadAsync(ct);

    public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(
        string filePath,
        int line,
        string newClasses,
        string? baselineClasses = null,
        CancellationToken ct = default) =>
        driver.ApplySourceStylePatchAsync(filePath, line, newClasses, baselineClasses, ct);

    public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default) =>
        driver.SetThemeAsync(mode, ct);

    public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default) =>
        driver.SetOverlayOptionsAsync(options, ct);

    public ValueTask DisposeAsync() => driver.DisposeAsync();
}

/// <summary>Production <see cref="FileSystemWatcher"/> factory filtering build artifacts and hidden VCS directories.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemFileChangeWatcherFactory : IFileChangeWatcherFactory
{
    public static SystemFileChangeWatcherFactory Instance { get; } = new();

    public IFileChangeWatcher Create(string directoryPath) => new SystemFileChangeWatcher(directoryPath);

    private sealed class SystemFileChangeWatcher : IFileChangeWatcher
    {
        private readonly FileSystemWatcher _watcher;
        private readonly string[] _watchRoots;

        public SystemFileChangeWatcher(string directoryPath)
        {
            _watchRoots = [RunWatchCoordinator.NormalizeWatchPath(directoryPath)];
            _watcher = new FileSystemWatcher(directoryPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnFsEvent;
            _watcher.Created += OnFsEvent;
            _watcher.Renamed += OnFsRenamed;
        }

        public event Action<string>? FileChanged;

        private void OnFsEvent(object sender, FileSystemEventArgs e) => NotifyIfRelevant(e.FullPath);

        private void OnFsRenamed(object sender, RenamedEventArgs e) => NotifyIfRelevant(e.FullPath);

        private void NotifyIfRelevant(string fullPath)
        {
            if (RunWatchCoordinator.IsWatchableSourceFile(fullPath, _watchRoots))
            {
                FileChanged?.Invoke(fullPath);
            }
        }

        public void Dispose() => _watcher.Dispose();
    }
}

/// <summary>
/// Non-polling production console key source that disables itself when stdin is redirected and
/// detaches immediately on session cancellation without blocking <c>Ctrl+C</c> shutdown.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class ConsoleInteractiveKeySource : IInteractiveKeySource
{
    public static ConsoleInteractiveKeySource Instance { get; } = new();

    public bool IsInteractive => !Console.IsInputRedirected;

    public async Task<char?> ReadKeyAsync(CancellationToken ct)
    {
        if (!IsInteractive || ct.IsCancellationRequested)
        {
            return null;
        }

        Task<char?> readTask = Task.Run(() =>
        {
            try
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                return (char?)key.KeyChar;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        });

        try
        {
            return await readTask.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>
/// Coordinates debounced single-flight source file watching (fast <c>.ravia</c> style hot-patching +
/// rebuild fallback) and non-polling interactive terminal commands (<c>r</c>/<c>R</c>/<c>t</c>/<c>o</c>/<c>s</c>/<c>q</c>).
/// </summary>
internal sealed class RunWatchCoordinator : IAsyncDisposable
{
    private readonly IReadOnlyList<string> _watchRoots;
    private readonly IFileChangeWatcherFactory _watcherFactory;
    private readonly TimeSpan _debounceWindow;
    private readonly Func<CancellationToken, Task<IRunDiagnosticsClient?>> _getDiagnosticsClientAsync;
    private readonly Func<Task>? _invalidateDiagnosticsClientAsync;
    private readonly Func<CancellationToken, Task> _rebuildAndRedeployAsync;
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private readonly string _tunnelMode;
    private readonly bool _hotReloadEnabled;
    private readonly LanPairingState? _lanPairingState;

    private readonly Lock _pendingLock = new();
    private readonly HashSet<string> _pendingFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _compiledSnapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, string>> _activeFastPatchedLines = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _singleFlight = new(1, 1);
    private readonly List<IFileChangeWatcher> _watchers = new();
    private readonly CancellationTokenSource _internalCts = new();

    private CancellationTokenSource? _debounceCts;
    private Task _activeDrainTask = Task.CompletedTask;
    private Task _inFlightExecutionTask = Task.CompletedTask;
    private RaviaThemeMode _currentTheme = RaviaThemeMode.Dark;
    private bool _overlayEnabled;
    private bool _pickModeEnabled;
    private bool _showBoxModel;
    private bool _showHud;
    private bool _showPerfPill;
    private int _disposed;

    public RunWatchCoordinator(
        IReadOnlyList<string> watchRoots,
        IFileChangeWatcherFactory watcherFactory,
        TimeSpan debounceWindow,
        Func<CancellationToken, Task<IRunDiagnosticsClient?>> getDiagnosticsClientAsync,
        Func<CancellationToken, Task> rebuildAndRedeployAsync,
        TextWriter stdout,
        TextWriter stderr,
        string tunnelMode,
        bool hotReloadEnabled)
        : this(
            watchRoots,
            watcherFactory,
            debounceWindow,
            getDiagnosticsClientAsync,
            invalidateDiagnosticsClientAsync: null,
            rebuildAndRedeployAsync,
            stdout,
            stderr,
            tunnelMode,
            hotReloadEnabled)
    {
    }

    public RunWatchCoordinator(
        IReadOnlyList<string> watchRoots,
        IFileChangeWatcherFactory watcherFactory,
        TimeSpan debounceWindow,
        Func<CancellationToken, Task<IRunDiagnosticsClient?>> getDiagnosticsClientAsync,
        Func<Task>? invalidateDiagnosticsClientAsync,
        Func<CancellationToken, Task> rebuildAndRedeployAsync,
        TextWriter stdout,
        TextWriter stderr,
        string tunnelMode,
        bool hotReloadEnabled,
        LanPairingState? lanPairingState = null,
        bool defaultShowPerfPill = false)
    {
        _watchRoots = watchRoots;
        _watcherFactory = watcherFactory;
        _debounceWindow = debounceWindow > TimeSpan.Zero ? debounceWindow : TimeSpan.FromMilliseconds(250);
        _getDiagnosticsClientAsync = getDiagnosticsClientAsync;
        _invalidateDiagnosticsClientAsync = invalidateDiagnosticsClientAsync;
        _rebuildAndRedeployAsync = rebuildAndRedeployAsync;
        _stdout = stdout;
        _stderr = stderr;
        _tunnelMode = tunnelMode;
        _hotReloadEnabled = hotReloadEnabled;
        _lanPairingState = lanPairingState;
        _showPerfPill = defaultShowPerfPill;
    }

    internal void SeedOverlayStateForTests(bool showBoxModel, bool showHud, bool showPerfPill, bool overlayEnabled)
    {
        _showBoxModel = showBoxModel;
        _showHud = showHud;
        _showPerfPill = showPerfPill;
        _overlayEnabled = overlayEnabled;
    }

    public int FastStylePatchCount { get; private set; }
    public int RebuildCount { get; private set; }

    public void StartWatching()
    {
        CaptureCompiledSnapshots();
        for (int i = 0; i < _watchRoots.Count; i++)
        {
            string root = _watchRoots[i];
            if (!Directory.Exists(root))
            {
                continue;
            }

            IFileChangeWatcher watcher = _watcherFactory.Create(root);
            watcher.FileChanged += OnFileChanged;
            _watchers.Add(watcher);
        }
    }

    public void CaptureCompiledSnapshots()
    {
        Dictionary<string, string> captured = ReadCurrentCompiledSnapshots();
        lock (_pendingLock)
        {
            _compiledSnapshots.Clear();
            foreach (KeyValuePair<string, string> kv in captured)
            {
                _compiledSnapshots[kv.Key] = kv.Value;
            }

            _activeFastPatchedLines.Clear();
        }
    }

    private Dictionary<string, string> ReadCurrentCompiledSnapshots()
    {
        var snapshots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _watchRoots.Count; i++)
        {
            string root = _watchRoots[i];
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    if (!IsRaviaMarkupFile(file) || RunProjectResolver.IsIgnoredBuildPath(file, root))
                    {
                        continue;
                    }

                    string? content = TryReadTextWithRetry(file);
                    if (content is not null)
                    {
                        snapshots[NormalizeWatchPath(file)] = content;
                    }
                }
            }
            catch (IOException)
            {
                // Ignore transient directory enumeration failures.
            }
        }

        return snapshots;
    }

    public async Task RunInteractiveKeysAsync(
        IInteractiveKeySource keySource,
        CancellationTokenSource sessionCts)
    {
        if (!keySource.IsInteractive)
        {
            return;
        }

        await _stdout.WriteLineAsync(RunLanQrPairing.InteractiveKeysBanner).ConfigureAwait(false);
        CancellationToken ct = sessionCts.Token;
        while (!ct.IsCancellationRequested)
        {
            char? key = await keySource.ReadKeyAsync(ct).ConfigureAwait(false);
            if (key is null)
            {
                break;
            }

            bool shouldQuit = await HandleInteractiveKeyAsync(key.Value, ct).ConfigureAwait(false);
            if (shouldQuit)
            {
                sessionCts.Cancel();
                break;
            }
        }
    }

    public async Task<bool> HandleInteractiveKeyAsync(char key, CancellationToken ct)
    {
        switch (key)
        {
            case 'q':
            case 'Q':
                await _stdout.WriteLineAsync("[ravia run] Shutting down...").ConfigureAwait(false);
                return true;

            case 'R':
                await ExecuteSingleFlightRebuildAsync("manual full rebuild (R)", ct).ConfigureAwait(false);
                return false;

            case 'r':
                await ExecuteWithDiagnosticsAsync("hot reload", async client =>
                {
                    RpcHotReloadTriggerResult res = await client.TriggerHotReloadAsync(ct).ConfigureAwait(false);
                    await _stdout.WriteLineAsync(
                        $"[ravia run] Hot reload applied (updates={res.UpdateCount}, generation={res.HotReloadGeneration}, invalidated={res.InvalidatedComponentCount}).")
                        .ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                return false;

            case 't':
                await ExecuteWithDiagnosticsAsync("theme toggle", async client =>
                {
                    RaviaThemeMode nextTheme = _currentTheme == RaviaThemeMode.Dark ? RaviaThemeMode.Light : RaviaThemeMode.Dark;
                    await client.SetThemeAsync(nextTheme, ct).ConfigureAwait(false);
                    _currentTheme = nextTheme;
                    await _stdout.WriteLineAsync($"[ravia run] Theme switched to {_currentTheme}.").ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                return false;

            case 'i':
                await ExecuteWithDiagnosticsAsync("inspector/pick toggle", async client =>
                {
                    bool nextPick = !_pickModeEnabled;
                    DiagnosticsOverlayOptions nextOpts = RunLanQrPairing.BuildInspectorToggleOptions(
                        nextPick,
                        _overlayEnabled,
                        _showBoxModel,
                        _showHud,
                        _showPerfPill);
                    await client.SetOverlayOptionsAsync(nextOpts, ct).ConfigureAwait(false);
                    _pickModeEnabled = nextPick;
                    await _stdout.WriteLineAsync($"[ravia run] Inspector Tap-to-Pick {(_pickModeEnabled ? "enabled" : "disabled")}.").ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                return false;

            case 'o':
                await ExecuteWithDiagnosticsAsync("overlay toggle", async client =>
                {
                    bool nextOverlay = !_overlayEnabled;
                    await client.SetOverlayOptionsAsync(
                        new DiagnosticsOverlayOptions
                        {
                            ShowBoxModel = nextOverlay || _pickModeEnabled,
                            ShowHud = nextOverlay,
                            ShowPerfPill = _showPerfPill,
                            PickMode = _pickModeEnabled,
                        },
                        ct).ConfigureAwait(false);
                    _overlayEnabled = nextOverlay;
                    _showBoxModel = nextOverlay;
                    _showHud = nextOverlay;
                    await _stdout.WriteLineAsync($"[ravia run] Diagnostics overlay {(_overlayEnabled ? "enabled" : "disabled")}.").ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                return false;

            case 'w':
                if (_lanPairingState is { IsEnabled: true } && !_lanPairingState.TryBuildPairingUri(out _))
                {
                    IRunDiagnosticsClient? qrClient = await _getDiagnosticsClientAsync(ct).ConfigureAwait(false);
                    if (qrClient is not null)
                    {
                        try
                        {
                            DiagnosticsServerInfo info = await qrClient.GetServerInfoAsync(ct).ConfigureAwait(false);
                            _lanPairingState.UpdateFromServerInfo(info);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // Keep existing pairing state if probe fails.
                        }
                    }
                }

                await RunLanQrPairing.WriteQrPairingPanelAsync(_stdout, _lanPairingState).ConfigureAwait(false);
                return false;

            case 's':
                await ExecuteWithDiagnosticsAsync("server stats", async client =>
                {
                    DiagnosticsServerInfo info = await client.GetServerInfoAsync(ct).ConfigureAwait(false);
                    FrameMetricsSnapshot metrics = await client.GetFrameMetricsAsync(ct).ConfigureAwait(false);
                    await _stdout.WriteLineAsync(
                        $"[ravia run] Stats: {info.ApplicationTitle} ({info.LogicalWidth:F0}x{info.LogicalHeight:F0} @{info.DpiScale:F1}x) | frames={metrics.TotalPresentedFrames} nodes={metrics.NodeCount} drawCalls={metrics.DrawCalls} instances={metrics.InstanceCount} gc={metrics.LastFrameAllocatedBytes}B")
                        .ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                return false;

            default:
                return false;
        }
    }

    public async Task FlushPendingChangesAsync(CancellationToken ct = default)
    {
        Task drain;
        lock (_pendingLock)
        {
            drain = _activeDrainTask;
        }

        await drain.WaitAsync(ct).ConfigureAwait(false);
    }

    internal static string NormalizeWatchPath(string path)
    {
        string full = Path.GetFullPath(path);
        if (OperatingSystem.IsMacOS())
        {
            if (full.StartsWith("/private/var/", StringComparison.Ordinal))
            {
                return full["/private".Length..];
            }

            if (full.StartsWith("/private/tmp/", StringComparison.Ordinal))
            {
                return full["/private".Length..];
            }
        }

        return full;
    }

    internal static bool IsWatchableSourceFile(string path, IReadOnlyList<string>? watchRoots = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalizedPath = NormalizeWatchPath(path);
        string? matchingRoot = FindMatchingWatchRoot(normalizedPath, watchRoots);
        if (RunProjectResolver.IsIgnoredBuildPath(normalizedPath, matchingRoot))
        {
            return false;
        }

        string ext = Path.GetExtension(normalizedPath);
        return ext.Equals(".ravia", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".razor", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindMatchingWatchRoot(string normalizedPath, IReadOnlyList<string>? watchRoots)
    {
        if (watchRoots is null || watchRoots.Count == 0)
        {
            return null;
        }

        for (int i = 0; i < watchRoots.Count; i++)
        {
            string root = NormalizeWatchPath(watchRoots[i]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normalizedPath.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                (normalizedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                 normalizedPath.Length > root.Length &&
                 (normalizedPath[root.Length] == Path.DirectorySeparatorChar || normalizedPath[root.Length] == Path.AltDirectorySeparatorChar)))
            {
                return root;
            }
        }

        return null;
    }

    private static bool IsRaviaMarkupFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".ravia", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".razor", StringComparison.OrdinalIgnoreCase);
    }

    private void OnFileChanged(string fullPath)
    {
        if (Volatile.Read(ref _disposed) != 0 || !IsWatchableSourceFile(fullPath, _watchRoots))
        {
            return;
        }

        lock (_pendingLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            _pendingFiles.Add(NormalizeWatchPath(fullPath));
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            CancellationTokenSource nextDebounce = CancellationTokenSource.CreateLinkedTokenSource(_internalCts.Token);
            _debounceCts = nextDebounce;
            _activeDrainTask = DebounceAndProcessAsync(nextDebounce.Token);
        }
    }

    private async Task DebounceAndProcessAsync(CancellationToken debounceToken)
    {
        try
        {
            await Task.Delay(_debounceWindow, debounceToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Task exec = ProcessPendingBatchAsync(_internalCts.Token);
        lock (_pendingLock)
        {
            _inFlightExecutionTask = exec;
        }

        await exec.ConfigureAwait(false);
    }

    private async Task ProcessPendingBatchAsync(CancellationToken ct)
    {
        bool acquired = false;
        try
        {
            await _singleFlight.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;

            string[] batch;
            lock (_pendingLock)
            {
                if (_pendingFiles.Count == 0)
                {
                    return;
                }

                batch = _pendingFiles.ToArray();
                _pendingFiles.Clear();
            }

            bool allStyleFastPatched = _hotReloadEnabled && await TryApplyFastStylePatchBatchAsync(batch, ct).ConfigureAwait(false);
            if (!allStyleFastPatched)
            {
                await ExecuteRebuildCoreAsync(string.Join(", ", batch.Select(Path.GetFileName)), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Clean shutdown.
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            // Disposed concurrently during shutdown.
        }
        catch (Exception ex)
        {
            await _stderr.WriteLineAsync($"[ravia run] Watch cycle error: {ex.Message}").ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _singleFlight.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private async Task<bool> TryApplyFastStylePatchBatchAsync(string[] batch, CancellationToken ct)
    {
        if (string.Equals(_tunnelMode, "none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var patchesToApply = new List<(string FilePath, RaviaClassEdit Edit, bool IsRevertClear)>();
        var nextActivePerFile = new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        bool anyChange = false;

        for (int i = 0; i < batch.Length; i++)
        {
            string file = batch[i];
            if (!IsRaviaMarkupFile(file))
            {
                return false;
            }

            string? baseline;
            Dictionary<int, string>? prevPatchedLines = null;
            lock (_pendingLock)
            {
                _ = _compiledSnapshots.TryGetValue(file, out baseline);
                if (_activeFastPatchedLines.TryGetValue(file, out Dictionary<int, string>? existingLines))
                {
                    prevPatchedLines = new Dictionary<int, string>(existingLines);
                }
            }

            if (baseline is null)
            {
                return false;
            }

            string? updated = TryReadTextWithRetry(file);
            if (updated is null)
            {
                return false;
            }

            RaviaFileDiffResult diff = RaviaClassDiffEngine.Diff(baseline, updated);
            if (diff.Kind == RaviaDiffKind.NoChange)
            {
                // If this file previously had active fast style patches, clear them back to compiled baseline.
                if (prevPatchedLines is { Count: > 0 })
                {
                    anyChange = true;
                    foreach (KeyValuePair<int, string> kv in prevPatchedLines)
                    {
                        patchesToApply.Add((file, new RaviaClassEdit(kv.Key, kv.Value, kv.Value, true, null), true));
                    }

                    nextActivePerFile[file] = new Dictionary<int, string>();
                }

                continue;
            }

            anyChange = true;
            if (diff.Kind != RaviaDiffKind.StyleClassOnly || !diff.AllTokensResettable)
            {
                return false;
            }

            var currentActiveLines = new Dictionary<int, string>();
            for (int e = 0; e < diff.Edits.Count; e++)
            {
                RaviaClassEdit edit = diff.Edits[e];
                patchesToApply.Add((file, edit, false));
                currentActiveLines[edit.Line] = edit.BaselineClasses;
            }

            // Clear any previously patched lines in this file that were reverted back to baseline.
            if (prevPatchedLines is not null)
            {
                foreach (KeyValuePair<int, string> kv in prevPatchedLines)
                {
                    if (!currentActiveLines.ContainsKey(kv.Key))
                    {
                        patchesToApply.Add((file, new RaviaClassEdit(kv.Key, kv.Value, kv.Value, true, null), true));
                    }
                }
            }

            nextActivePerFile[file] = currentActiveLines;
        }

        if (!anyChange)
        {
            return true;
        }

        IRunDiagnosticsClient? client = await _getDiagnosticsClientAsync(ct).ConfigureAwait(false);
        if (client is null)
        {
            return false;
        }

        int totalPatchedNodes = 0;
        try
        {
            for (int i = 0; i < patchesToApply.Count; i++)
            {
                (string filePath, RaviaClassEdit edit, bool isRevertClear) = patchesToApply[i];
                RpcApplySourceStylePatchResult res = await client.ApplySourceStylePatchAsync(
                    filePath,
                    edit.Line,
                    edit.NewClasses,
                    edit.BaselineClasses,
                    ct).ConfigureAwait(false);

                if (res.RequiresRebuild || (!isRevertClear && res.PatchedCount == 0))
                {
                    return false;
                }

                totalPatchedNodes += res.PatchedCount;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_invalidateDiagnosticsClientAsync is not null)
            {
                await _invalidateDiagnosticsClientAsync().ConfigureAwait(false);
            }

            return false;
        }

        lock (_pendingLock)
        {
            foreach (KeyValuePair<string, Dictionary<int, string>> kv in nextActivePerFile)
            {
                if (kv.Value.Count == 0)
                {
                    _activeFastPatchedLines.Remove(kv.Key);
                }
                else
                {
                    _activeFastPatchedLines[kv.Key] = kv.Value;
                }
            }
        }

        FastStylePatchCount++;
        await _stdout.WriteLineAsync($"[ravia run] Fast style hot-patch applied to {totalPatchedNodes} element(s).").ConfigureAwait(false);
        return true;
    }

    private async Task ExecuteSingleFlightRebuildAsync(string reason, CancellationToken ct)
    {
        bool acquired = false;
        try
        {
            await _singleFlight.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            await ExecuteRebuildCoreAsync(reason, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Clean shutdown.
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            // Disposed concurrently during shutdown.
        }
        catch (Exception ex)
        {
            await _stderr.WriteLineAsync($"[ravia run] Rebuild failed ({reason}): {ex.Message}").ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _singleFlight.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private async Task ExecuteRebuildCoreAsync(string reason, CancellationToken ct)
    {
        // Capture pre-build snapshots BEFORE rebuilding so edits saved mid-build are never baked in and dropped.
        Dictionary<string, string> preBuildSnapshots = ReadCurrentCompiledSnapshots();
        await _stdout.WriteLineAsync($"[ravia run] Rebuilding ({reason})...").ConfigureAwait(false);
        await _rebuildAndRedeployAsync(ct).ConfigureAwait(false);
        RebuildCount++;
        lock (_pendingLock)
        {
            _compiledSnapshots.Clear();
            foreach (KeyValuePair<string, string> kv in preBuildSnapshots)
            {
                _compiledSnapshots[kv.Key] = kv.Value;
            }

            _activeFastPatchedLines.Clear();
        }
    }

    private async Task ExecuteWithDiagnosticsAsync(
        string actionName,
        Func<IRunDiagnosticsClient, Task> action,
        CancellationToken ct)
    {
        if (string.Equals(_tunnelMode, "none", StringComparison.OrdinalIgnoreCase))
        {
            await _stdout.WriteLineAsync($"[ravia run] Cannot run {actionName}: diagnostics tunnel is disabled (tunnelMode=none).").ConfigureAwait(false);
            return;
        }

        IRunDiagnosticsClient? client = await _getDiagnosticsClientAsync(ct).ConfigureAwait(false);
        if (client is null)
        {
            await _stdout.WriteLineAsync($"[ravia run] Diagnostics agent not connected yet; retry {actionName} once the app starts.").ConfigureAwait(false);
            return;
        }

        try
        {
            await action(client).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_invalidateDiagnosticsClientAsync is not null)
            {
                await _invalidateDiagnosticsClientAsync().ConfigureAwait(false);
            }

            await _stderr.WriteLineAsync($"[ravia run] {actionName} failed: {ex.Message}").ConfigureAwait(false);
        }
    }

    private static string? TryReadTextWithRetry(string filePath)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    return null;
                }

                return File.ReadAllText(filePath);
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(15);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        for (int i = 0; i < _watchers.Count; i++)
        {
            _watchers[i].FileChanged -= OnFileChanged;
            _watchers[i].Dispose();
        }

        _watchers.Clear();

        Task drainToAwait;
        Task execToAwait;
        lock (_pendingLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
            drainToAwait = _activeDrainTask;
            execToAwait = _inFlightExecutionTask;
            _internalCts.Cancel();
        }

        try
        {
            await Task.WhenAll(drainToAwait, execToAwait).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch
        {
            // Ignore shutdown cancellation/timeout.
        }

        _internalCts.Dispose();
        _singleFlight.Dispose();
    }
}
