using System.Globalization;
using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Unified <c>ravia run</c> command orchestrating build, simulator/device launch, loopback/USB/ADB
/// diagnostics tunneling, log streaming, stateful Hot Reload, and interactive terminal controls.
/// </summary>
internal static class RunCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? doctorEnvironment = null,
        RunCommandDependencies? dependencies = null,
        CancellationToken ct = default)
    {
        if (!RunOptionsParser.TryParse(args, out RunCommandOptions? options, out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options!.ShowHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        IDoctorEnvironment env = doctorEnvironment ?? SystemDoctorEnvironment.Instance;
        RunCommandDependencies deps = dependencies ?? new RunCommandDependencies();
        IStreamingProcessRunner streamingRunner = deps.StreamingRunner ?? SystemStreamingProcessRunner.Instance;
        ILoopbackPortProbe portProbe = deps.PortProbe ?? SystemLoopbackPortProbe.Instance;

        if (!RunProjectResolver.TryResolve(
            options.ProjectPath,
            options.Target,
            env,
            deps.WorkingDirectory,
            out ResolvedRunProject? project,
            out string? projectError))
        {
            await stderr.WriteLineAsync(projectError).ConfigureAwait(false);
            return 2;
        }

        if (!string.IsNullOrEmpty(options.Renderer) && project!.Target != RunTarget.MacOs)
        {
            string targetName = RunOptionsParser.ToTargetToken(project.Target);
            string guidance = project.Target == RunTarget.Web
                ? " Use '--web-renderer <html|webgpu|both>' for Web targets."
                : " Built-in desktop software rendering applies to desktop targets only.";
            await stderr.WriteLineAsync($"Option '--renderer' is not supported for target '{targetName}'.{guidance}").ConfigureAwait(false);
            return 2;
        }

        if (options.AppArgs.Count > 0 && project!.Target is RunTarget.Android or RunTarget.Web)
        {
            string targetName = RunOptionsParser.ToTargetToken(project.Target);
            await stderr.WriteLineAsync(
                $"Passing application arguments after '--' is not supported for target '{targetName}' (process argv forwarding is supported on 'macos' and 'ios').")
                .ConfigureAwait(false);
            return 2;
        }

        (SelectedRunDevice? device, string? deviceError, int deviceExit) =
            await RunDeviceSelector.SelectAsync(project!.Target, options.DeviceQuery, runner, env, ct).ConfigureAwait(false);
        if (device is null)
        {
            await stderr.WriteLineAsync(deviceError).ConfigureAwait(false);
            return deviceExit;
        }

        if (!RunTargetAdapters.TryBuildPlan(project, device, options, env, portProbe, out RunTargetPlan? plan, out string? planError, out int planExit, deps.LanAddressProvider))
        {
            await stderr.WriteLineAsync(planError).ConfigureAwait(false);
            return planExit;
        }

        if (options.DryRun)
        {
            await WriteDryRunOutputAsync(plan!, options.Json, stdout).ConfigureAwait(false);
            return 0;
        }

        return await ExecuteLiveSessionAsync(plan!, runner, streamingRunner, env, deps, stdout, stderr, ct).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteLiveSessionAsync(
        RunTargetPlan plan,
        IProcessCommandRunner runner,
        IStreamingProcessRunner streamingRunner,
        IDoctorEnvironment env,
        RunCommandDependencies deps,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        for (int i = 0; i < plan.Warnings.Count; i++)
        {
            await stderr.WriteLineAsync("[ravia run] Warning: " + plan.Warnings[i]).ConfigureAwait(false);
        }

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken sessionToken = sessionCts.Token;

        var stateLock = new Lock();
        IStreamingProcessHandle? primaryHandle = null;
        IStreamingProcessHandle? logcatHandle = null;
        IosUsbTunnelHandle? iosUsbTunnel = null;
        IWebDiagnosticsRelay? webRelay = null;
        bool webBrowserLaunched = false;
        IRunDiagnosticsClient? diagClient = null;
        bool androidForwardEstablished = false;
        bool restartingPrimary = false;
        bool sessionDisposing = false;
        long diagClientGeneration = 0;
        TaskCompletionSource<bool>? restartSignal = null;
        TaskCompletionSource<bool> idleWakeSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RunWatchCoordinator? watchCoordinator = null;
        Task keyLoopTask = Task.CompletedTask;
        var lanPairingState = new LanPairingState(
            plan.LanEnabled,
            plan.LanHost,
            plan.DeviceDiagnosticsPort ?? plan.HostDiagnosticsPort,
            plan.DiagnosticsAuthToken);

        async Task InvalidateDiagnosticsClientAsync()
        {
            IRunDiagnosticsClient? old;
            lock (stateLock)
            {
                diagClientGeneration++;
                old = diagClient;
                diagClient = null;
            }

            if (old is not null)
            {
                try
                {
                    await old.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore transport teardown errors on reconnect/restart.
                }
            }
        }

        async Task<IRunDiagnosticsClient?> GetOrConnectDiagnosticsAsync(CancellationToken token)
        {
            long connectGen;
            lock (stateLock)
            {
                if (sessionDisposing || token.IsCancellationRequested)
                {
                    return null;
                }

                if (diagClient is not null)
                {
                    return diagClient;
                }

                connectGen = diagClientGeneration;
            }

            if (string.Equals(plan.TunnelMode, "none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            Uri endpoint;
            if (string.Equals(plan.TunnelMode, "lan", StringComparison.OrdinalIgnoreCase))
            {
                int? lanPort = plan.DeviceDiagnosticsPort ?? plan.HostDiagnosticsPort;
                if (lanPort is null || string.IsNullOrWhiteSpace(plan.LanHost))
                {
                    return null;
                }

                string authorityHost = RaviaLanPairingUri.FormatHostForUri(plan.LanHost);
                endpoint = new Uri($"ws://{authorityHost}:{lanPort.Value.ToString(CultureInfo.InvariantCulture)}/");
            }
            else
            {
                if (plan.HostDiagnosticsPort is not { } port)
                {
                    return null;
                }

                endpoint = new Uri($"ws://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/");
            }

            try
            {
                IRunDiagnosticsClient created;
                if (deps.DiagnosticsClientFactory is not null)
                {
                    created = await deps.DiagnosticsClientFactory(endpoint, token).ConfigureAwait(false);
                }
                else
                {
                    TimeSpan timeout = deps.DiagnosticsConnectTimeout ?? TimeSpan.FromSeconds(3);
                    RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
                        new RaviaRemoteDriverOptions
                        {
                            Endpoint = endpoint,
                            AuthToken = plan.DiagnosticsAuthToken,
                            ConnectTimeout = timeout,
                        },
                        token).ConfigureAwait(false);
                    created = new RemoteDriverRunDiagnosticsClient(driver);
                }

                if (plan.LanEnabled)
                {
                    try
                    {
                        DiagnosticsServerInfo info = await created.GetServerInfoAsync(token).ConfigureAwait(false);
                        lanPairingState.UpdateFromServerInfo(info);
                    }
                    catch
                    {
                        // Non-fatal: keep initial LAN host/port if server info probe fails.
                    }
                }

                IRunDiagnosticsClient? duplicateToDispose = null;
                IRunDiagnosticsClient? active;
                lock (stateLock)
                {
                    if (sessionDisposing || diagClientGeneration != connectGen)
                    {
                        duplicateToDispose = created;
                        active = diagClient;
                    }
                    else if (diagClient is null)
                    {
                        diagClient = created;
                        active = created;
                    }
                    else
                    {
                        duplicateToDispose = created;
                        active = diagClient;
                    }
                }

                if (duplicateToDispose is not null)
                {
                    await duplicateToDispose.DisposeAsync().ConfigureAwait(false);
                }

                return active;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }

        async Task StartOrRestartPrimaryAsync(CancellationToken token)
        {
            await InvalidateDiagnosticsClientAsync().ConfigureAwait(false);

            IStreamingProcessHandle? oldPrimary;
            TaskCompletionSource<bool> currentRestartTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> wakeIdle;
            lock (stateLock)
            {
                if (sessionDisposing || token.IsCancellationRequested)
                {
                    return;
                }

                restartingPrimary = true;
                restartSignal = currentRestartTcs;
                wakeIdle = idleWakeSignal;
                idleWakeSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
                oldPrimary = primaryHandle;
                primaryHandle = null;
            }

            wakeIdle.TrySetResult(true);

            try
            {
                if (oldPrimary is not null)
                {
                    await oldPrimary.DisposeAsync().ConfigureAwait(false);
                }

                IStreamingProcessHandle? nextPrimary = null;
                switch (plan.Project.Target)
                {
                    case RunTarget.MacOs:
                        {
                            StreamingProcessStartInfo psi = RunTargetAdapters.CreateDotNetRunOrWatchStartInfo(plan);
                            nextPrimary = streamingRunner.Start(
                                psi,
                                onStdOut: plan.Options.NoLogs ? null : line => WriteLineSafe(stdout, line),
                                onStdErr: line => WriteLineSafe(stderr, line));
                            break;
                        }

                    case RunTarget.Web:
                        {
                            if (string.Equals(plan.TunnelMode, "web-relay", StringComparison.OrdinalIgnoreCase) &&
                                plan.HostDiagnosticsPort is { } relayPort &&
                                webRelay is null)
                            {
                                Func<int, IWebDiagnosticsRelay> relayFactory =
                                    deps.WebDiagnosticsRelayFactory ?? (static p => WebDiagnosticsRelayServer.Start(p));
                                webRelay = relayFactory(relayPort);
                            }

                            StreamingProcessStartInfo psi = RunTargetAdapters.CreateDotNetRunOrWatchStartInfo(plan);
                            nextPrimary = streamingRunner.Start(
                                psi,
                                onStdOut: line =>
                                {
                                    if (!plan.Options.NoLogs)
                                    {
                                        WriteLineSafe(stdout, line);
                                    }

                                    if (RunTargetAdapters.TryExtractWebListeningUrl(line, out Uri? listeningUri))
                                    {
                                        try
                                        {
                                            webRelay?.PinAllowedBrowserOrigin(listeningUri);
                                        }
                                        catch (ArgumentException)
                                        {
                                            // Ignore non-loopback listening URI for relay pinning.
                                        }

                                        bool shouldLaunch = false;
                                        lock (stateLock)
                                        {
                                            if (!webBrowserLaunched && plan.LaunchBrowser &&
                                                string.Equals(plan.TunnelMode, "web-relay", StringComparison.OrdinalIgnoreCase))
                                            {
                                                webBrowserLaunched = true;
                                                shouldLaunch = true;
                                            }
                                        }

                                        if (shouldLaunch)
                                        {
                                            string url = RunTargetAdapters.BuildDiagnosticsBrowserUrl(listeningUri, plan.HostDiagnosticsPort);
                                            Action<string> launcher = deps.BrowserLauncher ?? (u => RunTargetAdapters.TryLaunchOsBrowser(u, env, stderr));
                                            launcher(url);
                                        }
                                    }
                                },
                                onStdErr: line => WriteLineSafe(stderr, line));
                            break;
                        }

                    case RunTarget.Ios:
                        {
                            (bool ok, _, string? bundleId, string? err) =
                                await RunTargetAdapters.BuildAndDeployIosAsync(plan, runner, stdout, stderr, token).ConfigureAwait(false);
                            if (!ok)
                            {
                                throw new InvalidOperationException(err ?? "iOS build/deploy failed.");
                            }

                            if (string.Equals(plan.TunnelMode, "iproxy", StringComparison.OrdinalIgnoreCase) &&
                                plan.Device.IosKind == IosLaunchKind.PhysicalUsb &&
                                plan.HostDiagnosticsPort is { } hp &&
                                plan.DeviceDiagnosticsPort is { } dp &&
                                (iosUsbTunnel is null || iosUsbTunnel.HasExited))
                            {
                                if (iosUsbTunnel is not null)
                                {
                                    await iosUsbTunnel.DisposeAsync().ConfigureAwait(false);
                                    iosUsbTunnel = null;
                                }

                                // Pass null for the default production runner so IosTunnelHelper spawns its live iproxy process.
                                IProcessCommandRunner? tunnelRunner =
                                    deps.IosUsbTunnelStarter is null && ReferenceEquals(runner, MobileDiagnosticsHelper.DefaultRunner)
                                        ? null
                                        : runner;
                                Func<int, int, string?, IProcessCommandRunner?, CancellationToken, Task<IosUsbTunnelHandle>> starter =
                                    deps.IosUsbTunnelStarter ?? IosTunnelHelper.StartIosUsbTunnelAsync;
                                iosUsbTunnel = await starter(hp, dp, plan.Device.DeviceId, tunnelRunner, token).ConfigureAwait(false);
                            }

                            StreamingProcessStartInfo launchPsi = RunTargetAdapters.CreateIosLaunchStartInfo(plan, bundleId!);
                            nextPrimary = streamingRunner.Start(
                                launchPsi,
                                onStdOut: plan.Options.NoLogs ? null : line => WriteLineSafe(stdout, line),
                                onStdErr: line => WriteLineSafe(stderr, line));
                            break;
                        }

                    case RunTarget.Android:
                        {
                            (bool ok, string? err) =
                                await RunTargetAdapters.BuildAndInstallAndroidAsync(plan, runner, stdout, stderr, token).ConfigureAwait(false);
                            if (!ok)
                            {
                                throw new InvalidOperationException(err ?? "Android build/install failed.");
                            }

                            if (string.Equals(plan.TunnelMode, "adb-forward", StringComparison.OrdinalIgnoreCase) &&
                                plan.HostDiagnosticsPort is { } hp &&
                                plan.DeviceDiagnosticsPort is { } dp)
                            {
                                await MobileDiagnosticsHelper.ForwardAndroidPortAsync(
                                    hp,
                                    dp,
                                    plan.Device.DeviceId,
                                    runner,
                                    token).ConfigureAwait(false);
                                androidForwardEstablished = true;
                            }

                            if (plan.LanEnabled)
                            {
                                (bool staged, string? stageErr) =
                                    await RunTargetAdapters.StageAndroidLanConfigAsync(plan, runner, streamingRunner, token).ConfigureAwait(false);
                                if (!staged)
                                {
                                    throw new InvalidOperationException(stageErr ?? "Android LAN config staging failed.");
                                }
                            }

                            (bool launched, string? launchErr) =
                                await RunTargetAdapters.LaunchAndroidAppAsync(plan, runner, token).ConfigureAwait(false);
                            if (!launched)
                            {
                                throw new InvalidOperationException(launchErr ?? "Android app launch failed.");
                            }

                            if (!plan.Options.NoLogs && logcatHandle is null)
                            {
                                StreamingProcessStartInfo logcatPsi = RunTargetAdapters.CreateAndroidLogcatStartInfo(plan.Device);
                                logcatHandle = streamingRunner.Start(
                                    logcatPsi,
                                    onStdOut: line => WriteLineSafe(stdout, line),
                                    onStdErr: line => WriteLineSafe(stderr, line));
                            }

                            break;
                        }
                }

                bool disposeAbortedPrimary = false;
                TaskCompletionSource<bool> publishWake;
                lock (stateLock)
                {
                    if (sessionDisposing || token.IsCancellationRequested)
                    {
                        disposeAbortedPrimary = nextPrimary is not null;
                    }
                    else
                    {
                        primaryHandle = nextPrimary;
                    }

                    restartingPrimary = false;
                    publishWake = idleWakeSignal;
                    idleWakeSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                if (disposeAbortedPrimary && nextPrimary is not null)
                {
                    await nextPrimary.DisposeAsync().ConfigureAwait(false);
                }

                publishWake.TrySetResult(true);
                currentRestartTcs.TrySetResult(!disposeAbortedPrimary);
            }
            catch
            {
                lock (stateLock)
                {
                    restartingPrimary = false;
                }

                currentRestartTcs.TrySetResult(false);
                throw;
            }
        }

        try
        {
            await StartOrRestartPrimaryAsync(sessionToken).ConfigureAwait(false);

            if (plan.LanEnabled)
            {
                // Refresh QR endpoint from live diagnostics server info when reachable immediately.
                _ = await GetOrConnectDiagnosticsAsync(sessionToken).ConfigureAwait(false);
                await RunLanQrPairing.WriteQrPairingPanelAsync(stdout, lanPairingState, useAnsi: !plan.Options.NonInteractive).ConfigureAwait(false);
            }

            IInteractiveKeySource keySource = deps.KeySource ?? ConsoleInteractiveKeySource.Instance;
            bool enableMobileWatch = plan.Options.Watch && plan.Project.Target is RunTarget.Ios or RunTarget.Android;
            bool enableKeys = !plan.Options.NonInteractive && keySource.IsInteractive;

            if (enableMobileWatch || enableKeys)
            {
                watchCoordinator = new RunWatchCoordinator(
                    plan.Project.WatchRoots,
                    deps.WatcherFactory ?? SystemFileChangeWatcherFactory.Instance,
                    deps.WatchDebounceWindow ?? TimeSpan.FromMilliseconds(250),
                    GetOrConnectDiagnosticsAsync,
                    InvalidateDiagnosticsClientAsync,
                    StartOrRestartPrimaryAsync,
                    stdout,
                    stderr,
                    plan.TunnelMode,
                    plan.HotReloadEnabled,
                    lanPairingState,
                    defaultShowPerfPill: plan.Project.Target is RunTarget.Ios or RunTarget.Android);

                if (enableMobileWatch)
                {
                    watchCoordinator.StartWatching();
                }

                if (enableKeys)
                {
                    keyLoopTask = watchCoordinator.RunInteractiveKeysAsync(keySource, sessionCts);
                }
            }

            bool stayAliveAfterIosNoLogsLaunch = plan.Project.Target == RunTarget.Ios &&
                plan.Options.NoLogs &&
                (enableMobileWatch || enableKeys);

            while (!sessionToken.IsCancellationRequested)
            {
                IStreamingProcessHandle? currentPrimary;
                Task<bool>? pendingRestart;
                lock (stateLock)
                {
                    currentPrimary = primaryHandle;
                    pendingRestart = restartingPrimary ? restartSignal?.Task : null;
                }

                if (pendingRestart is not null)
                {
                    await pendingRestart.WaitAsync(sessionToken).ConfigureAwait(false);
                    continue;
                }

                if (currentPrimary is not null)
                {
                    int exitCode = await currentPrimary.WaitForExitAsync(sessionToken).ConfigureAwait(false);

                    // If a watch rebuild or 'R' restart swapped the handle, wait for the replacement instead of exiting.
                    bool replacedOrRestarting;
                    Task<bool>? restartWait;
                    lock (stateLock)
                    {
                        replacedOrRestarting = restartingPrimary || !ReferenceEquals(primaryHandle, currentPrimary);
                        restartWait = restartingPrimary ? restartSignal?.Task : null;
                    }

                    if (replacedOrRestarting)
                    {
                        if (restartWait is not null)
                        {
                            await restartWait.WaitAsync(sessionToken).ConfigureAwait(false);
                        }

                        continue;
                    }

                    if (stayAliveAfterIosNoLogsLaunch && exitCode == 0)
                    {
                        // Non-console iOS launch exits 0 once the app spawns; wait until a restart or session cancellation.
                        Task<bool> wakeTask;
                        lock (stateLock)
                        {
                            wakeTask = idleWakeSignal.Task;
                        }

                        await wakeTask.WaitAsync(sessionToken).ConfigureAwait(false);
                        continue;
                    }

                    sessionCts.Cancel();
                    return exitCode;
                }

                if (logcatHandle is not null)
                {
                    int exitCode = await logcatHandle.WaitForExitAsync(sessionToken).ConfigureAwait(false);
                    sessionCts.Cancel();
                    return exitCode;
                }

                if (enableMobileWatch || enableKeys)
                {
                    // Wait for a subsequent restart signal (e.g., after a failed rebuild) or session cancellation.
                    Task<bool> wakeTask;
                    lock (stateLock)
                    {
                        if (primaryHandle is not null || restartingPrimary)
                        {
                            continue;
                        }

                        wakeTask = idleWakeSignal.Task;
                    }

                    await wakeTask.WaitAsync(sessionToken).ConfigureAwait(false);
                    continue;
                }

                return 0;
            }

            return 0;
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested || ct.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync("[ravia run] " + ex.Message).ConfigureAwait(false);
            return 1;
        }
        finally
        {
            lock (stateLock)
            {
                sessionDisposing = true;
            }

            sessionCts.Cancel();

            try
            {
                await keyLoopTask.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch
            {
                // Interactive key loop detaches cleanly on teardown.
            }

            if (watchCoordinator is not null)
            {
                await watchCoordinator.DisposeAsync().ConfigureAwait(false);
            }

            IStreamingProcessHandle? finalPrimary;
            lock (stateLock)
            {
                finalPrimary = primaryHandle;
                primaryHandle = null;
            }

            if (finalPrimary is not null)
            {
                await finalPrimary.DisposeAsync().ConfigureAwait(false);
            }

            if (logcatHandle is not null)
            {
                await logcatHandle.DisposeAsync().ConfigureAwait(false);
            }

            await InvalidateDiagnosticsClientAsync().ConfigureAwait(false);

            if (webRelay is not null)
            {
                await webRelay.DisposeAsync().ConfigureAwait(false);
            }

            if (iosUsbTunnel is not null)
            {
                await iosUsbTunnel.DisposeAsync().ConfigureAwait(false);
            }

            if (androidForwardEstablished &&
                string.Equals(plan.TunnelMode, "adb-forward", StringComparison.OrdinalIgnoreCase) &&
                plan.HostDiagnosticsPort is { } hostPort)
            {
                using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    await MobileDiagnosticsHelper.RemoveAndroidPortForwardAsync(
                        hostPort,
                        plan.Device.DeviceId,
                        runner,
                        cleanupCts.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await stderr.WriteLineAsync($"[ravia run] Warning: failed to remove adb forward tcp:{hostPort}: {ex.Message}").ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task WriteDryRunOutputAsync(RunTargetPlan plan, bool asJson, TextWriter stdout)
    {
        RunExecutionPlanReport report = plan.ToReport();
        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.RunExecutionPlanReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return;
        }

        await stdout.WriteLineAsync($"Target:      {report.Target} ({report.DeviceName ?? report.DeviceId})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"Project:     {report.ProjectPath} [{report.TargetFramework}] ({report.Configuration})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"Tunnel:      {report.TunnelMode} (port={(report.DiagnosticsPort?.ToString(CultureInfo.InvariantCulture) ?? "none")})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"Watch:       {report.Watch} (hotReload={report.HotReloadEnabled})").ConfigureAwait(false);
        await stdout.WriteLineAsync("Commands:").ConfigureAwait(false);
        for (int i = 0; i < report.Commands.Count; i++)
        {
            RunPlannedCommand cmd = report.Commands[i];
            await stdout.WriteLineAsync($"  {i + 1}. {cmd.FileName} {string.Join(' ', cmd.Arguments)}").ConfigureAwait(false);
        }
    }

    private static void WriteLineSafe(TextWriter writer, string line)
    {
        try
        {
            writer.WriteLine(line);
        }
        catch (ObjectDisposedException)
        {
            // Output writer closed concurrently during shutdown.
        }
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia run [project] [options] [-- <app-args>]");
        stdout.WriteLine();
        stdout.WriteLine("Build, deploy, tunnel diagnostics, stream logs, and Hot Reload across macOS, iOS, Android, and Web.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -t, --target <auto|macos|ios|android|web>  Target platform (default: auto)");
        stdout.WriteLine("  --native-mode <managed-only|prebuilt|source> Native engine acquisition mode (passed as -p:RaviaNativeMode=...)");
        stdout.WriteLine("  -r, --rid <rid>                            Explicit RuntimeIdentifier (e.g. osx-arm64, win-arm64, linux-x64)");
        stdout.WriteLine("  --renderer <auto|hardware|software|system-software>  Desktop renderer policy override (default: auto)");
        stdout.WriteLine("  --web-renderer <html|webgpu|both>          Web renderer override for '-t web' (default: project RaviaWebRenderer)");
        stdout.WriteLine("  --no-browser                               Do not auto-open the OS browser for '-t web'");
        stdout.WriteLine("  -d, --device <udid|name|booted|usb|serial> Target Simulator, physical iOS USB, or Android device");
        stdout.WriteLine("  --watch | --no-watch                       Enable or disable watch & Hot Reload loop");
        stdout.WriteLine("  -c, --configuration <Debug|Release>        Build configuration (default: Debug; Release implies --no-tunnel)");
        stdout.WriteLine("  -p, --port <N>                             Explicit host diagnostics loopback port (default: auto-probe 5921..5930)");
        stdout.WriteLine("  --no-tunnel                                Disable diagnostics loopback/adb/iproxy tunnel");
        stdout.WriteLine("  --no-logs                                  Disable streaming console/logcat output");
        stdout.WriteLine("  --no-hot-reload                            Disable stateful Hot Reload & fast style patching");
        stdout.WriteLine("  --non-interactive                          Disable interactive terminal keys (r/R/t/i/o/s/w/q)");
        stdout.WriteLine("  --lan                                      Enable Debug-only authenticated LAN diagnostics + QR pairing");
        stdout.WriteLine("  --qr                                       Alias for --lan showing the Wi-Fi pairing QR code");
        stdout.WriteLine("  --lan-host <ip>                            Explicit device LAN IP for direct LAN RPC & QR pairing");
        stdout.WriteLine("  --dry-run                                  Print the resolved execution plan without spawning build/launch tools");
        stdout.WriteLine("  --json                                     Emit camelCase JSON plan with --dry-run");
        stdout.WriteLine("  -h, --help                                 Show this help message");
    }
}
