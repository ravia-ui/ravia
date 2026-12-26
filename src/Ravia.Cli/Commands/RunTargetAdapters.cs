using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Ravia.Cli.Cng;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Concrete execution plan constructed before dry-run output or live execution.</summary>
internal sealed record RunTargetPlan(
    ResolvedRunProject Project,
    SelectedRunDevice Device,
    RunCommandOptions Options,
    string TunnelMode,
    int? HostDiagnosticsPort,
    int? DeviceDiagnosticsPort,
    bool HotReloadEnabled,
    string? ApplicationId,
    string? SimulatorRid,
    IReadOnlyList<RunPlannedCommand> Commands,
    IReadOnlyList<string> Warnings,
    bool LanEnabled = false,
    string? LanHost = null,
    string? DiagnosticsAuthToken = null,
    string? WebRenderer = null,
    bool LaunchBrowser = false)
{
    public RunExecutionPlanReport ToReport() => new(
        SchemaVersion: "1.0",
        Target: RunOptionsParser.ToTargetToken(Project.Target),
        ProjectPath: Project.ProjectPath,
        TargetFramework: Project.TargetFramework,
        Configuration: Options.Configuration,
        Watch: Options.Watch,
        HotReloadEnabled: HotReloadEnabled,
        TunnelMode: TunnelMode,
        DiagnosticsPort: HostDiagnosticsPort,
        DeviceDiagnosticsPort: DeviceDiagnosticsPort,
        DeviceId: Device.DeviceId,
        DeviceName: Device.DeviceName,
        IosLaunchMode: Device.IosKind switch
        {
            IosLaunchKind.Simulator => "simulator",
            IosLaunchKind.PhysicalUsb => "usb",
            _ => null,
        },
        ApplicationId: ApplicationId,
        WatchRoots: Project.WatchRoots,
        AppArgs: Options.AppArgs,
        Commands: RunLanQrPairing.RedactPlannedCommands(Commands),
        Warnings: Warnings,
        LanEnabled: LanEnabled,
        LanHost: LanHost,
        WebRenderer: WebRenderer,
        LaunchBrowser: LaunchBrowser,
        Renderer: Options.Renderer,
        NativeMode: Options.NativeMode,
        Rid: Options.Rid);
}

/// <summary>
/// Builds exact, shell-free <c>ArgumentList</c> command plans and executes target-specific build,
/// boot, install, tunnel, launch, and log-streaming pipelines for macOS, iOS, Android, and Web.
/// </summary>
internal static partial class RunTargetAdapters
{
    public static bool TryBuildPlan(
        ResolvedRunProject project,
        SelectedRunDevice device,
        RunCommandOptions options,
        IDoctorEnvironment env,
        ILoopbackPortProbe portProbe,
        out RunTargetPlan? plan,
        out string? error,
        out int exitCode,
        ILanAddressProvider? lanAddressProvider = null)
    {
        plan = null;
        error = null;
        exitCode = 0;

        var warnings = new List<string>();
        if (project.Target == RunTarget.MacOs && !string.IsNullOrEmpty(options.Rid) &&
            !DesktopTargetResolver.TryValidateDesktopRid(options.Rid, project.DeclaredDesktopHost ?? "MacOS", env, out _, out error))
        {
            exitCode = 2;
            return false;
        }

        if (!TryValidateAndResolveWebOptions(
            project,
            options,
            portProbe,
            env,
            warnings,
            out string? webRenderer,
            out bool launchBrowser,
            out string tunnelMode,
            out int? hostPort,
            out int? devicePort,
            out error,
            out exitCode))
        {
            return false;
        }

        bool tunnelEnabled = project.Target != RunTarget.Web && !options.EffectiveNoTunnel;
        if (options.IsRelease && !options.NoTunnel && project.Target != RunTarget.Web)
        {
            warnings.Add("Configuration 'Release' automatically disables the diagnostics tunnel (--no-tunnel) to keep Release binaries production-identical.");
        }

        if (tunnelEnabled)
        {
            if (options.ExplicitPort is { } explicitPort)
            {
                if (!portProbe.IsPortAvailable(explicitPort))
                {
                    error = $"Diagnostics host port {explicitPort} is already bound on 127.0.0.1. Choose a different --port or stop the conflicting session.";
                    exitCode = 1;
                    return false;
                }

                hostPort = explicitPort;
            }
            else
            {
                int? freePort = portProbe.FindAvailablePort(
                    RaviaDiagnosticsAgent.DefaultPort,
                    RaviaDiagnosticsAgent.DefaultPort + 9);
                if (freePort is null)
                {
                    error = $"No free loopback diagnostics port available in range {RaviaDiagnosticsAgent.DefaultPort}..{RaviaDiagnosticsAgent.DefaultPort + 9}.";
                    exitCode = 1;
                    return false;
                }

                hostPort = freePort.Value;
            }

            switch (project.Target)
            {
                case RunTarget.MacOs:
                    tunnelMode = "loopback";
                    devicePort = hostPort;
                    break;
                case RunTarget.Ios when device.IosKind == IosLaunchKind.Simulator:
                    tunnelMode = "loopback";
                    devicePort = hostPort;
                    break;
                case RunTarget.Ios when device.IosKind == IosLaunchKind.PhysicalUsb:
                    tunnelMode = "iproxy";
                    devicePort = RaviaDiagnosticsAgent.DefaultPort;
                    break;
                case RunTarget.Android:
                    tunnelMode = "adb-forward";
                    devicePort = RaviaDiagnosticsAgent.DefaultPort;
                    break;
            }
        }

        bool hotReloadEnabled = options.Watch && !options.IsRelease && !options.NoHotReload;
        string? appId = ResolveApplicationId(project);
        if (!string.IsNullOrWhiteSpace(appId))
        {
            try
            {
                MobileDiagnosticsHelper.ValidateSafeIdentifier(appId, nameof(appId));
            }
            catch (ArgumentException ex)
            {
                error = $"Invalid ApplicationId / CFBundleIdentifier '{appId}': {ex.Message}";
                exitCode = 1;
                return false;
            }
        }

        string? simRid = project.Target == RunTarget.Ios && device.IosKind == IosLaunchKind.Simulator
            ? ResolveIosSimulatorRid(env)
            : null;

        ResolveLanConfiguration(
            project,
            device,
            options,
            lanAddressProvider ?? SystemLanAddressProvider.Instance,
            warnings,
            ref tunnelMode,
            ref hostPort,
            ref devicePort,
            out bool lanEnabled,
            out string? lanHost,
            out string? authToken);

        IReadOnlyList<RunPlannedCommand> commands = BuildPlannedCommands(
            project,
            device,
            options,
            tunnelMode,
            hostPort,
            devicePort,
            appId,
            simRid,
            hotReloadEnabled,
            lanEnabled,
            authToken,
            launchBrowser);

        plan = new RunTargetPlan(
            Project: project,
            Device: device,
            Options: options,
            TunnelMode: tunnelMode,
            HostDiagnosticsPort: hostPort,
            DeviceDiagnosticsPort: devicePort,
            HotReloadEnabled: hotReloadEnabled,
            ApplicationId: appId,
            SimulatorRid: simRid,
            Commands: commands,
            Warnings: warnings,
            LanEnabled: lanEnabled,
            LanHost: lanHost,
            DiagnosticsAuthToken: authToken,
            WebRenderer: webRenderer,
            LaunchBrowser: launchBrowser);
        return true;
    }

    public static string ResolveIosSimulatorRid(IDoctorEnvironment env) =>
        env.ProcessArchitecture == Architecture.Arm64 ? "iossimulator-arm64" : "iossimulator-x64";

    public static StreamingProcessStartInfo CreateDotNetRunOrWatchStartInfo(
        RunTargetPlan plan)
    {
        RunPlannedCommand cmd = plan.Commands[0];
        return new StreamingProcessStartInfo(
            FileName: cmd.FileName,
            Arguments: cmd.Arguments,
            WorkingDirectory: plan.Project.ProjectDirectory,
            Environment: cmd.Environment,
            RedirectStandardInput: true);
    }

    public static async Task<(bool Ok, string? AppBundlePath, string? BundleId, string? Error)> BuildAndDeployIosAsync(
        RunTargetPlan plan,
        IProcessCommandRunner runner,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        bool isSim = plan.Device.IosKind == IosLaunchKind.Simulator;
        string rid = isSim ? (plan.SimulatorRid ?? "iossimulator-arm64") : "ios-arm64";
        string tfm = plan.Project.TargetFramework ?? "net11.0-ios";

        List<string> buildArgs = CreateIosBuildArguments(plan.Project, plan.Options, tfm, rid, isSim);

        await stdout.WriteLineAsync($"[ravia run] Building iOS ({rid}, {plan.Options.Configuration})...").ConfigureAwait(false);
        ProcessCommandResult buildRes = await runner.RunAsync("dotnet", buildArgs, ct).ConfigureAwait(false);
        if (buildRes.ExitCode != 0)
        {
            string detail = FirstNonEmpty(buildRes.StandardError, buildRes.StandardOutput) ?? "dotnet build failed.";
            await stderr.WriteLineAsync(detail).ConfigureAwait(false);
            return (false, null, null, $"iOS build failed with exit code {buildRes.ExitCode}.");
        }

        string? appBundle = ResolveBuiltIosAppBundle(plan.Project, plan.Options.Configuration, tfm, rid, buildRes.StandardOutput);
        string bundleId = ResolveIosBundleId(appBundle, plan.ApplicationId ?? plan.Project.AssemblyName);
        MobileDiagnosticsHelper.ValidateSafeIdentifier(bundleId, nameof(bundleId));

        if (isSim)
        {
            if (plan.Device.NeedsSimulatorBoot)
            {
                await stdout.WriteLineAsync($"[ravia run] Booting iOS Simulator {plan.Device.DeviceName}...").ConfigureAwait(false);
                ProcessCommandResult bootRes = await runner.RunAsync("xcrun", ["simctl", "boot", plan.Device.DeviceId], ct).ConfigureAwait(false);
                // Exit code 149 indicates simulator is already booted; tolerate and verify via bootstatus.
                if (bootRes.ExitCode != 0 && bootRes.ExitCode != 149)
                {
                    return (false, null, null, $"xcrun simctl boot failed ({bootRes.ExitCode}): {FirstNonEmpty(bootRes.StandardError, bootRes.StandardOutput)}");
                }
            }

            if (plan.Device.NeedsSimulatorBootStatusWait)
            {
                ProcessCommandResult statusRes = await runner.RunAsync("xcrun", ["simctl", "bootstatus", plan.Device.DeviceId, "-b"], ct).ConfigureAwait(false);
                if (statusRes.ExitCode != 0)
                {
                    return (false, null, null, $"xcrun simctl bootstatus failed ({statusRes.ExitCode}): {FirstNonEmpty(statusRes.StandardError, statusRes.StandardOutput)}");
                }
            }

            string installPath = appBundle ?? BuildDefaultIosAppBundlePath(plan.Project, plan.Options.Configuration, tfm, rid);
            ProcessCommandResult installRes = await runner.RunAsync("xcrun", ["simctl", "install", plan.Device.DeviceId, installPath], ct).ConfigureAwait(false);
            if (installRes.ExitCode != 0)
            {
                return (false, null, null, $"xcrun simctl install failed ({installRes.ExitCode}): {FirstNonEmpty(installRes.StandardError, installRes.StandardOutput)}");
            }

            return (true, installPath, bundleId, null);
        }
        else
        {
            string installPath = appBundle ?? BuildDefaultIosAppBundlePath(plan.Project, plan.Options.Configuration, tfm, rid);
            ProcessCommandResult installRes = await runner.RunAsync(
                "xcrun",
                ["devicectl", "device", "install", "app", "--device", plan.Device.DeviceId, installPath],
                ct).ConfigureAwait(false);
            if (installRes.ExitCode != 0)
            {
                return (false, null, null, $"xcrun devicectl install failed ({installRes.ExitCode}): {FirstNonEmpty(installRes.StandardError, installRes.StandardOutput)}");
            }

            return (true, installPath, bundleId, null);
        }
    }

    public static StreamingProcessStartInfo CreateIosLaunchStartInfo(RunTargetPlan plan, string bundleId)
    {
        MobileDiagnosticsHelper.ValidateSafeIdentifier(bundleId, nameof(bundleId));
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var args = new List<string>();

        if (plan.Device.IosKind == IosLaunchKind.Simulator)
        {
            args.Add("simctl");
            args.Add("launch");
            args.Add("--terminate-running-process");
            if (!plan.Options.NoLogs)
            {
                args.Add("--console-pty");
            }

            args.Add(plan.Device.DeviceId);
            args.Add(bundleId);
            if (plan.Options.AppArgs.Count > 0)
            {
                args.Add("--");
                args.AddRange(plan.Options.AppArgs);
            }

            if ((plan.DeviceDiagnosticsPort ?? plan.HostDiagnosticsPort) is { } simPort)
            {
                env["SIMCTL_CHILD_RAVIA_DIAGNOSTICS_PORT"] = simPort.ToString(CultureInfo.InvariantCulture);
            }

            AppendLanEnvironment(plan.LanEnabled, plan.DiagnosticsAuthToken, "SIMCTL_CHILD_", env);
        }
        else
        {
            args.Add("devicectl");
            args.Add("device");
            args.Add("process");
            args.Add("launch");
            args.Add("--device");
            args.Add(plan.Device.DeviceId);
            args.Add("--terminate-existing");
            if (!plan.Options.NoLogs)
            {
                args.Add("--console");
            }

            args.Add(bundleId);
            if (plan.Options.AppArgs.Count > 0)
            {
                args.Add("--");
                args.AddRange(plan.Options.AppArgs);
            }

            if (plan.DeviceDiagnosticsPort is { } devicePort)
            {
                env["DEVICECTL_CHILD_RAVIA_DIAGNOSTICS_PORT"] = devicePort.ToString(CultureInfo.InvariantCulture);
            }

            AppendLanEnvironment(plan.LanEnabled, plan.DiagnosticsAuthToken, "DEVICECTL_CHILD_", env);
        }

        return new StreamingProcessStartInfo(
            FileName: "xcrun",
            Arguments: args,
            WorkingDirectory: plan.Project.ProjectDirectory,
            Environment: env.Count > 0 ? env : null,
            RedirectStandardInput: true);
    }

    public static async Task<(bool Ok, string? Error)> BuildAndInstallAndroidAsync(
        RunTargetPlan plan,
        IProcessCommandRunner runner,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        string tfm = plan.Project.TargetFramework ?? "net11.0-android";
        // Unquoted ArgumentList token so MSBuild receives `-s <serial>` without literal quote characters.
        var buildArgs = new List<string>
        {
            "build",
            plan.Project.ProjectPath,
            "-f", tfm,
            "-c", plan.Options.Configuration,
            "-t:Install",
            $"-p:AdbTarget=-s {plan.Device.DeviceId}",
        };
        DesktopTargetResolver.AppendPlannedBuildProperties(buildArgs, plan.Project, plan.Options);

        await stdout.WriteLineAsync($"[ravia run] Building and installing Android APK onto {plan.Device.DeviceName}...").ConfigureAwait(false);
        ProcessCommandResult buildRes = await runner.RunAsync("dotnet", buildArgs, ct).ConfigureAwait(false);
        if (buildRes.ExitCode != 0)
        {
            string detail = FirstNonEmpty(buildRes.StandardError, buildRes.StandardOutput) ?? "Android build/install failed.";
            await stderr.WriteLineAsync(detail).ConfigureAwait(false);
            return (false, $"Android build/install failed with exit code {buildRes.ExitCode}.");
        }

        return (true, null);
    }

    public static async Task<(bool Ok, string? Error)> LaunchAndroidAppAsync(
        RunTargetPlan plan,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string appId = ResolveApplicationId(plan.Project) ?? plan.ApplicationId ?? plan.Project.AssemblyName;
        MobileDiagnosticsHelper.ValidateSafeIdentifier(appId, nameof(appId));

        string[] launchArgs =
        [
            "-s", plan.Device.DeviceId,
            "shell", "monkey",
            "-p", appId,
            "-c", "android.intent.category.LAUNCHER",
            "1",
        ];

        ProcessCommandResult launchRes = await runner.RunAsync("adb", launchArgs, ct).ConfigureAwait(false);
        if (launchRes.ExitCode != 0)
        {
            return (false, $"Android app launch failed ({launchRes.ExitCode}): {FirstNonEmpty(launchRes.StandardError, launchRes.StandardOutput)}");
        }

        return (true, null);
    }

    public static StreamingProcessStartInfo CreateAndroidLogcatStartInfo(SelectedRunDevice device) =>
        new(
            FileName: "adb",
            Arguments: ["-s", device.DeviceId, "logcat", "-T", "1"],
            RedirectStandardInput: true);

    /// <summary>
    /// Arguments of the <c>dotnet</c> command that produces the iOS app. Release on a physical iPhone publishes, because
    /// <c>dotnet build</c> never uses NativeAOT there; the SDK cannot publish for the Simulator.
    /// </summary>
    private static List<string> CreateIosBuildArguments(
        ResolvedRunProject project,
        RunCommandOptions options,
        string tfm,
        string rid,
        bool isSimulator)
    {
        bool publish = !isSimulator && string.Equals(options.Configuration, "Release", StringComparison.OrdinalIgnoreCase);
        var args = new List<string> { publish ? "publish" : "build", project.ProjectPath, "-f", tfm, "-c", options.Configuration, "-r", rid };
        if (publish)
        {
            args.Add("-p:BuildIpa=false");
        }

        DesktopTargetResolver.AppendPlannedBuildProperties(args, project, options);
        return args;
    }

    internal static string? ResolveBuiltIosAppBundle(
        ResolvedRunProject project,
        string configuration,
        string tfm,
        string rid,
        string buildStdOut)
    {
        if (!string.IsNullOrWhiteSpace(buildStdOut))
        {
            string[] lines = buildStdOut.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                int idx = line.IndexOf(".app", StringComparison.OrdinalIgnoreCase);
                if (idx <= 0)
                {
                    continue;
                }

                // Extract candidate path ending at `.app` (e.g., `MyApp -> /path/to/MyApp.app` or quoted path).
                int end = idx + 4;
                int arrow = line.IndexOf("->", StringComparison.Ordinal);
                int start = arrow >= 0 && arrow + 2 < end ? arrow + 2 : 0;
                string candidate = line[start..end].Trim().Trim('"', '\'');
                if (candidate.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        string defaultDir = Path.Combine(project.ProjectDirectory, "bin", configuration, tfm, rid);
        if (Directory.Exists(defaultDir))
        {
            string[] apps = Directory.GetDirectories(defaultDir, "*.app", SearchOption.TopDirectoryOnly);
            if (apps.Length > 0)
            {
                return apps[0];
            }
        }

        // Check <UseArtifactsOutput>true</UseArtifactsOutput> layout walking up to workspace root.
        string? cur = project.ProjectDirectory;
        for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(cur); depth++)
        {
            string artDir = Path.Combine(cur, "artifacts", "bin", project.AssemblyName);
            if (Directory.Exists(artDir))
            {
                string[] apps = Directory.GetDirectories(artDir, "*.app", SearchOption.AllDirectories);
                if (apps.Length > 0)
                {
                    string? matched = SelectBestMatchingAppBundle(artDir, apps, configuration, tfm, rid);
                    if (matched is not null)
                    {
                        return matched;
                    }
                }
            }

            cur = Directory.GetParent(cur)?.FullName;
        }

        return null;
    }

    private static string? SelectBestMatchingAppBundle(string artDir, string[] apps, string configuration, string tfm, string rid)
    {
        string? best = null;
        int bestScore = -1;
        DateTime bestTime = DateTime.MinValue;

        for (int i = 0; i < apps.Length; i++)
        {
            string path = apps[i];
            string rel = Path.GetRelativePath(artDir, path).Replace('\\', '/');
            string[] tokens = rel.Split(['/', '_'], StringSplitOptions.RemoveEmptyEntries);
            bool hasConfig = ContainsTokenIgnoreCase(tokens, configuration);
            bool hasRid = ContainsTokenIgnoreCase(tokens, rid);
            bool hasTfm = ContainsTokenIgnoreCase(tokens, tfm);
            if (!hasConfig || !hasRid)
            {
                continue;
            }

            int score = (hasTfm ? 4 : 0) + 2;
            DateTime writeTime = Directory.GetLastWriteTimeUtc(path);
            if (score > bestScore || (score == bestScore && writeTime > bestTime))
            {
                bestScore = score;
                bestTime = writeTime;
                best = path;
            }
        }

        return best;
    }

    private static bool ContainsTokenIgnoreCase(string[] tokens, string expected)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Equals(tokens[i], expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string ResolveIosBundleId(string? appBundlePath, string fallbackId)
    {
        if (!string.IsNullOrWhiteSpace(appBundlePath))
        {
            string plistPath = Path.Combine(appBundlePath, "Info.plist");
            if (File.Exists(plistPath))
            {
                try
                {
                    XDocument doc = AssetsGenerator.LoadPlistXmlSafe(plistPath);
                    XElement? dict = doc.Root?.Element("dict");
                    if (dict is not null)
                    {
                        bool nextIsBundleId = false;
                        foreach (XElement child in dict.Elements())
                        {
                            if (child.Name.LocalName == "key")
                            {
                                nextIsBundleId = string.Equals(child.Value.Trim(), "CFBundleIdentifier", StringComparison.Ordinal);
                            }
                            else if (nextIsBundleId && child.Name.LocalName == "string" && !string.IsNullOrWhiteSpace(child.Value))
                            {
                                return child.Value.Trim();
                            }
                            else
                            {
                                nextIsBundleId = false;
                            }
                        }
                    }
                }
                catch
                {
                    // Fall back to project ApplicationId when Info.plist is binary or unreadable.
                }
            }
        }

        return fallbackId;
    }

    internal static string? ResolveApplicationId(ResolvedRunProject project)
    {
        if (project.Target == RunTarget.Android)
        {
            string[] trackedManifests =
            [
                Path.Combine(project.ProjectDirectory, "AndroidManifest.xml"),
                Path.Combine(project.ProjectDirectory, "Platforms", "Android", "AndroidManifest.xml"),
                Path.Combine(project.ProjectDirectory, "Properties", "AndroidManifest.xml"),
            ];
            if (TryReadAndroidManifestPackage(trackedManifests, out string? trackedPkg))
            {
                return trackedPkg;
            }

            if (!string.IsNullOrWhiteSpace(project.ApplicationId))
            {
                return RaviaPermissionCatalog.TryNormalizeAndroidPackageName(project.ApplicationId, out string normalizedPkg, out _)
                    ? normalizedPkg
                    : project.ApplicationId;
            }

            var cngManifests = new List<string>();
            AddCngIntermediateManifestCandidates(project, "AndroidManifest.xml", cngManifests);
            if (TryReadAndroidManifestPackage(cngManifests, out string? cngPkg))
            {
                return cngPkg;
            }

            if (File.Exists(Path.Combine(project.ProjectDirectory, "App.cs")))
            {
                return RaviaPermissionCatalog.ResolveFallbackApplicationId(project.AssemblyName);
            }

            return project.AssemblyName;
        }

        if (!string.IsNullOrWhiteSpace(project.ApplicationId))
        {
            return project.ApplicationId;
        }

        if (project.Target == RunTarget.Ios)
        {
            var plistCandidates = new List<string>
            {
                Path.Combine(project.ProjectDirectory, "Info.plist"),
                Path.Combine(project.ProjectDirectory, "Platforms", "iOS", "Info.plist"),
            };
            AddCngIntermediateManifestCandidates(project, "Info.plist", plistCandidates);

            for (int i = 0; i < plistCandidates.Count; i++)
            {
                if (File.Exists(plistCandidates[i]))
                {
                    string id = ResolveIosBundleId(Path.GetDirectoryName(plistCandidates[i]), string.Empty);
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        return id;
                    }
                }
            }
        }

        if (File.Exists(Path.Combine(project.ProjectDirectory, "App.cs")))
        {
            return RaviaPermissionCatalog.ResolveFallbackApplicationId(project.AssemblyName);
        }

        return project.AssemblyName;
    }

    private static void AddCngIntermediateManifestCandidates(
        ResolvedRunProject project,
        string fileName,
        List<string> candidates)
    {
        var discovered = new List<string>();
        CollectCngManifestsUnder(Path.Combine(project.ProjectDirectory, "obj"), fileName, discovered);
        string projStem = Path.GetFileNameWithoutExtension(project.ProjectPath);
        string? cur = project.ProjectDirectory;
        for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(cur); depth++)
        {
            string artifactsObj = Path.Combine(cur, "artifacts", "obj");
            if (Directory.Exists(artifactsObj))
            {
                CollectCngManifestsUnder(Path.Combine(artifactsObj, project.AssemblyName), fileName, discovered);
                if (!string.Equals(projStem, project.AssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    CollectCngManifestsUnder(Path.Combine(artifactsObj, projStem), fileName, discovered);
                }
            }

            cur = Directory.GetParent(cur)?.FullName;
        }

        discovered.Sort(static (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
        for (int i = 0; i < discovered.Count; i++)
        {
            if (!candidates.Contains(discovered[i], StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(discovered[i]);
            }
        }
    }

    private static IReadOnlyList<RunPlannedCommand> BuildPlannedCommands(
        ResolvedRunProject project,
        SelectedRunDevice device,
        RunCommandOptions options,
        string tunnelMode,
        int? hostPort,
        int? devicePort,
        string? appId,
        string? simRid,
        bool hotReloadEnabled,
        bool lanEnabled,
        string? authToken,
        bool launchBrowser)
    {
        var cmds = new List<RunPlannedCommand>();
        string tfm = project.TargetFramework ?? "net11.0";

        switch (project.Target)
        {
            case RunTarget.MacOs:
                {
                    var args = new List<string>();
                    var env = new Dictionary<string, string>(StringComparer.Ordinal);
                    if (hotReloadEnabled)
                    {
                        args.AddRange(["watch", "--non-interactive", "run", "--project", project.ProjectPath, "-f", tfm, "-c", options.Configuration]);
                        env["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"] = "true";
                    }
                    else
                    {
                        args.AddRange(["run", "--project", project.ProjectPath, "-f", tfm, "-c", options.Configuration]);
                    }

                    DesktopTargetResolver.AppendPlannedBuildProperties(args, project, options);

                    if (!string.IsNullOrEmpty(options.Renderer) || options.AppArgs.Count > 0)
                    {
                        args.Add("--");
                        if (!string.IsNullOrEmpty(options.Renderer))
                        {
                            args.Add($"--renderer={options.Renderer}");
                            env["RAVIA_RENDERER"] = options.Renderer;
                        }

                        args.AddRange(options.AppArgs);
                    }

                    if ((hostPort ?? devicePort) is { } hp)
                    {
                        env["RAVIA_DIAGNOSTICS_PORT"] = hp.ToString(CultureInfo.InvariantCulture);
                    }

                    AppendLanEnvironment(lanEnabled, authToken, string.Empty, env);

                    cmds.Add(new RunPlannedCommand("dotnet", args, env.Count > 0 ? env : null));
                    break;
                }

            case RunTarget.Web:
                cmds.Add(BuildWebPlannedCommand(project, options, tfm, tunnelMode, launchBrowser));
                break;

            case RunTarget.Ios when device.IosKind == IosLaunchKind.Simulator:
                {
                    string rid = simRid ?? "iossimulator-arm64";
                    string bundlePath = BuildDefaultIosAppBundlePath(project, options.Configuration, tfm, rid);
                    string bundleId = appId ?? project.AssemblyName;

                    cmds.Add(new RunPlannedCommand("dotnet", CreateIosBuildArguments(project, options, tfm, rid, isSimulator: true)));
                    if (device.NeedsSimulatorBoot)
                    {
                        cmds.Add(new RunPlannedCommand("xcrun", ["simctl", "boot", device.DeviceId]));
                    }

                    if (device.NeedsSimulatorBootStatusWait)
                    {
                        cmds.Add(new RunPlannedCommand("xcrun", ["simctl", "bootstatus", device.DeviceId, "-b"]));
                    }

                    cmds.Add(new RunPlannedCommand("xcrun", ["simctl", "install", device.DeviceId, bundlePath]));

                    var launchArgs = new List<string> { "simctl", "launch", "--terminate-running-process" };
                    if (!options.NoLogs)
                    {
                        launchArgs.Add("--console-pty");
                    }

                    launchArgs.Add(device.DeviceId);
                    launchArgs.Add(bundleId);
                    if (options.AppArgs.Count > 0)
                    {
                        launchArgs.Add("--");
                        launchArgs.AddRange(options.AppArgs);
                    }

                    var launchEnv = new Dictionary<string, string>(StringComparer.Ordinal);
                    if ((hostPort ?? devicePort) is { } hp)
                    {
                        launchEnv["SIMCTL_CHILD_RAVIA_DIAGNOSTICS_PORT"] = hp.ToString(CultureInfo.InvariantCulture);
                    }

                    AppendLanEnvironment(lanEnabled, authToken, "SIMCTL_CHILD_", launchEnv);
                    cmds.Add(new RunPlannedCommand("xcrun", launchArgs, launchEnv.Count > 0 ? launchEnv : null));
                    break;
                }

            case RunTarget.Ios when device.IosKind == IosLaunchKind.PhysicalUsb:
                {
                    string bundlePath = BuildDefaultIosAppBundlePath(project, options.Configuration, tfm, "ios-arm64");
                    string bundleId = appId ?? project.AssemblyName;

                    cmds.Add(new RunPlannedCommand("dotnet", CreateIosBuildArguments(project, options, tfm, "ios-arm64", isSimulator: false)));
                    cmds.Add(new RunPlannedCommand("xcrun", ["devicectl", "device", "install", "app", "--device", device.DeviceId, bundlePath]));

                    if (string.Equals(tunnelMode, "iproxy", StringComparison.OrdinalIgnoreCase) &&
                        hostPort is { } hp &&
                        devicePort is { } dp)
                    {
                        cmds.Add(new RunPlannedCommand("iproxy", [$"{hp.ToString(CultureInfo.InvariantCulture)}:{dp.ToString(CultureInfo.InvariantCulture)}", "-u", device.DeviceId]));
                    }

                    var launchArgs = new List<string> { "devicectl", "device", "process", "launch", "--device", device.DeviceId, "--terminate-existing" };
                    if (!options.NoLogs)
                    {
                        launchArgs.Add("--console");
                    }

                    launchArgs.Add(bundleId);
                    if (options.AppArgs.Count > 0)
                    {
                        launchArgs.Add("--");
                        launchArgs.AddRange(options.AppArgs);
                    }

                    var launchEnv = new Dictionary<string, string>(StringComparer.Ordinal);
                    if (devicePort is { } devPort)
                    {
                        launchEnv["DEVICECTL_CHILD_RAVIA_DIAGNOSTICS_PORT"] = devPort.ToString(CultureInfo.InvariantCulture);
                    }

                    AppendLanEnvironment(lanEnabled, authToken, "DEVICECTL_CHILD_", launchEnv);
                    cmds.Add(new RunPlannedCommand("xcrun", launchArgs, launchEnv.Count > 0 ? launchEnv : null));
                    break;
                }

            case RunTarget.Android:
                {
                    string packageId = appId ?? project.AssemblyName;
                    var androidBuildArgs = new List<string> { "build", project.ProjectPath, "-f", tfm, "-c", options.Configuration, "-t:Install", $"-p:AdbTarget=-s {device.DeviceId}" };
                    DesktopTargetResolver.AppendPlannedBuildProperties(androidBuildArgs, project, options);
                    cmds.Add(new RunPlannedCommand("dotnet", androidBuildArgs));
                    if (string.Equals(tunnelMode, "adb-forward", StringComparison.OrdinalIgnoreCase) &&
                        hostPort is { } hp &&
                        devicePort is { } dp)
                    {
                        cmds.Add(new RunPlannedCommand("adb", ["-s", device.DeviceId, "forward", $"tcp:{hp.ToString(CultureInfo.InvariantCulture)}", $"tcp:{dp.ToString(CultureInfo.InvariantCulture)}"]));
                    }

                    if (lanEnabled)
                    {
                        cmds.Add(BuildAndroidLanStagingPlannedCommand(device, packageId));
                    }

                    cmds.Add(new RunPlannedCommand("adb", ["-s", device.DeviceId, "shell", "monkey", "-p", packageId, "-c", "android.intent.category.LAUNCHER", "1"]));
                    if (!options.NoLogs)
                    {
                        cmds.Add(new RunPlannedCommand("adb", ["-s", device.DeviceId, "logcat", "-T", "1"]));
                    }

                    break;
                }
        }

        return cmds;
    }

    private static string BuildDefaultIosAppBundlePath(ResolvedRunProject project, string configuration, string tfm, string rid) =>
        Path.Combine(project.ProjectDirectory, "bin", configuration, tfm, rid, project.AssemblyName + ".app");

    private static string? FirstNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a.Trim() : !string.IsNullOrWhiteSpace(b) ? b.Trim() : null;
}
