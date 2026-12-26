using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Where one <c>ravia setup</c> step stands.</summary>
internal enum SetupStepState
{
    /// <summary>Nothing to do.</summary>
    Ready,

    /// <summary>Setup can install it.</summary>
    Missing,

    /// <summary>Can only be checked or installed after the workload step.</summary>
    Waiting,

    /// <summary>Only the developer can do it; <see cref="SetupStep.Detail"/> says how.</summary>
    Manual,
}

/// <summary>The child process that installs a step.</summary>
internal sealed record SetupCommandLine(string FileName, IReadOnlyList<string> Arguments)
{
    public override string ToString() =>
        string.Join(' ', Arguments.Prepend(FileName).Select(static a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));
}

/// <summary>One line of the <c>ravia setup</c> list.</summary>
internal sealed record SetupStep(
    string Id,
    string Title,
    SetupStepState State,
    string? Detail = null,
    SetupCommandLine? Command = null,
    bool NeedsAndroidLicense = false);

/// <summary>Finds out what is missing. Uses the checks of <c>ravia doctor</c>, so both commands agree on what "ready" means.</summary>
internal sealed class SetupPlanner(
    IDoctorEnvironment env,
    IProcessCommandRunner runner,
    IReadOnlyCollection<string> targets,
    SetupWorkspace workspace)
{
    internal const string WorkloadsId = "workloads";
    internal const string AndroidSdkId = "android.sdk";

    // "dotnet workload list" and a restore can take many seconds on a cold computer.
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The engine for desktop apps exists only for this platform (<c>Ravia.Native.osx-arm64</c>).</summary>
    private bool IsAppleSiliconMac => env.IsMacOS && env.ProcessArchitecture == Architecture.Arm64;

    /// <summary>Unknown is not the same as missing, so a check without a result never leads to an installation.</summary>
    private static SetupStep NoAnswer(string id, string title, string command) =>
        new(id, title, SetupStepState.Manual, $"'{command}' did not answer. Check that it works, then run 'ravia setup' again.");

    public async Task<IReadOnlyList<SetupStep>> CreatePlanAsync(CancellationToken ct)
    {
        DoctorCheckResult sdk = (await DoctorProbes.ProbeDotNetAsync(env, runner, "portable", nativeMode: null, CheckTimeout, ct).ConfigureAwait(false))[0];
        if (sdk.Status != DoctorCheckStatus.Pass)
        {
            // Every other check runs "dotnet".
            return [new SetupStep("dotnet.sdk", ".NET SDK", SetupStepState.Manual, $"{sdk.Summary}. {sdk.FixCommand}")];
        }

        if (await DoctorProbes.FindDotNetRootAsync(runner, CheckTimeout, ct).ConfigureAwait(false) is not { } dotnetRoot)
        {
            return [NoAnswer("dotnet.sdk", ".NET SDK", "dotnet --list-sdks")];
        }

        bool android = targets.Contains("android");
        bool ios = targets.Contains("ios") && env.IsMacOS;
        bool desktop = targets.Contains("desktop") && IsAppleSiliconMac;
        var steps = new List<SetupStep> { new("dotnet.sdk", sdk.Summary.Replace(" detected", string.Empty, StringComparison.Ordinal), SetupStepState.Ready) };

        if (targets.Contains("ios"))
        {
            steps.AddRange(await CheckAppleAsync(dotnetRoot, ct).ConfigureAwait(false));
        }

        SetupStep? workloads = null;
        if (android || ios || targets.Contains("web"))
        {
            workloads = await CheckWorkloadsAsync(android, ios, targets.Contains("web"), dotnetRoot, ct).ConfigureAwait(false);
            steps.Add(workloads);
        }

        bool workloadsReady = workloads is null or { State: SetupStepState.Ready };
        if (android)
        {
            steps.Add(await CheckAndroidSdkAsync(workloadsReady, dotnetRoot, ct).ConfigureAwait(false));
        }

        if (desktop)
        {
            steps.Add(await CheckDesktopLinkerAsync(ct).ConfigureAwait(false));
        }
        else if (targets.Contains("desktop"))
        {
            steps.Add(new SetupStep("desktop", "Desktop apps", SetupStepState.Manual, "They run only on Macs with Apple silicon so far. Windows and Linux are planned."));
        }

        string[] platforms = [.. new[] { (android, "android"), (ios, "ios"), (desktop, "desktop") }.Where(static p => p.Item1).Select(static p => p.Item2)];
        foreach (string platform in platforms)
        {
            steps.Add(await CheckNativeAotPackagesAsync(platform, workloadsReady || platform == "desktop", ct).ConfigureAwait(false));
        }

        return steps;
    }

    private async Task<IReadOnlyList<SetupStep>> CheckAppleAsync(string dotnetRoot, CancellationToken ct)
    {
        if (!env.IsMacOS)
        {
            return [new SetupStep("ios", "iPhone apps", SetupStepState.Manual, "They can only be built on a Mac with Xcode.")];
        }

        IReadOnlyList<DoctorCheckResult> checks = await DoctorProbes.ProbeAppleAsync(env, runner, "ios", nativeMode: null, CheckTimeout, ct).ConfigureAwait(false);
        string sudo = await CanWriteWorkloadsAsync(dotnetRoot, ct).ConfigureAwait(false) ? string.Empty : "sudo ";
        return
        [
            .. checks.Where(static c => c.Id is "apple.xcode" or "ios.simulators").Select(c => c.Status == DoctorCheckStatus.Pass
                ? new SetupStep(c.Id, c.Summary, SetupStepState.Ready)
                : new SetupStep(c.Id, c.Name, SetupStepState.Manual, $"{c.Summary}. Do this yourself: {(c.FixCommand == DoctorProbes.WorkloadUpdateFix ? sudo : string.Empty)}{c.FixCommand}")),
        ];
    }

    private async Task<SetupStep> CheckWorkloadsAsync(bool android, bool ios, bool web, string dotnetRoot, CancellationToken ct)
    {
        const string title = ".NET workloads";
        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "dotnet", ["workload", "list"], CheckTimeout, ct).ConfigureAwait(false);
        if (outcome.Kind != ProbeOutcomeKind.Exited || outcome.Result.ExitCode != 0)
        {
            return NoAnswer(WorkloadsId, title, "dotnet workload list");
        }

        HashSet<string> installed = DoctorProbes.ParseInstalledWorkloads(outcome.Result.StandardOutput);
        List<string> missing = DoctorProbes.FindMissingWorkloads(installed, android, ios, web);
        if (missing.Count == 0)
        {
            return new SetupStep(WorkloadsId, title, SetupStepState.Ready);
        }

        bool webMissing = missing.Contains("wasm-tools");
        List<string> ids = DoctorProbes.GetWorkloadIdsToInstall(env, mobile: missing.Count > (webMissing ? 1 : 0), webMissing);
        var command = new SetupCommandLine("dotnet", ["workload", "install", .. ids]);
        return await CanWriteWorkloadsAsync(dotnetRoot, ct).ConfigureAwait(false)
            ? new SetupStep(WorkloadsId, title, SetupStepState.Missing, "Microsoft's installer. It can also update workloads that you already have.", command)
            : new SetupStep(WorkloadsId, title, SetupStepState.Manual, $"Your .NET folder needs administrator rights, so run this yourself: sudo {command}");
    }

    /// <summary>Windows asks for administrator rights itself. Elsewhere <c>dotnet workload install</c> stops without them.</summary>
    private async Task<bool> CanWriteWorkloadsAsync(string root, CancellationToken ct)
    {
        if (env.IsWindows)
        {
            return true;
        }

        // Linux distributions mark their .NET so that workloads go into the home folder.
        if (env.EnumerateDirectories(Path.Combine(root, "metadata", "workloads")).Any(band => env.FileExists(Path.Combine(band, "userlocal"))))
        {
            return true;
        }

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "test", ["-w", root], CheckTimeout, ct).ConfigureAwait(false);
        return outcome.Kind == ProbeOutcomeKind.Exited && outcome.Result.ExitCode == 0;
    }

    private async Task<SetupStep> CheckAndroidSdkAsync(bool workloadsReady, string dotnetRoot, CancellationToken ct)
    {
        IReadOnlyList<DoctorCheckResult> checks = await DoctorProbes.ProbeAndroidAsync(env, runner, "android", nativeMode: null, CheckTimeout, ct, dotnetRoot).ConfigureAwait(false);
        DoctorCheckResult sdk = checks.First(static c => c.Id == "android.sdk");
        DoctorCheckResult jdk = checks.First(static c => c.Id == "android.jdk");
        bool sdkReady = sdk.Status == DoctorCheckStatus.Pass;
        bool jdkReady = jdk.Status == DoctorCheckStatus.Pass;
        if (sdkReady && jdkReady)
        {
            return new SetupStep(AndroidSdkId, "Android SDK and JDK", SetupStepState.Ready);
        }

        if (jdk.Summary == DoctorProbes.AndroidJdkTimedOut)
        {
            return NoAnswer(AndroidSdkId, "JDK for Android", "java -version");
        }

        string title = sdkReady ? "JDK for Android" : jdkReady ? "Android SDK" : "Android SDK and JDK";
        string sdkFolder = DoctorProbes.ResolveAndroidSdkRoot(env) ??
            (env.GetEnvironmentVariable("ANDROID_HOME") is { Length: > 0 } androidHome ? androidHome : DoctorProbes.GetDefaultAndroidSdkRoot(env));
        string newJdkFolder = DoctorProbes.GetDefaultAndroidJdkRoot(env);

        // Microsoft's installer deletes an unsuitable JDK in the folder that it is given, and uses JAVA_HOME when it is
        // given none. So it gets either a JDK that already works, with the JDK part switched off, or a new folder. An installer
        // that was interrupted leaves an empty folder, which counts as new.
        if (!jdkReady && env.DirectoryExists(newJdkFolder) && !env.IsEmptyDirectory(newJdkFolder))
        {
            return new SetupStep(
                AndroidSdkId,
                title,
                SetupStepState.Manual,
                env.IsLinux && env.FileExists(Path.Combine(newJdkFolder, "bin", "javac"))
                    ? $"The JDK is installed. Add this to your shell profile and open a new terminal: export JAVA_HOME=\"{newJdkFolder}\""
                    : $"{newJdkFolder} exists but holds no usable JDK {DoctorProbes.MinAndroidJdkMajor} to {DoctorProbes.MaxAndroidJdkMajor}. Move or delete that folder, then run 'ravia setup' again.");
        }

        if (!workloadsReady)
        {
            return new SetupStep(AndroidSdkId, title, SetupStepState.Waiting, NeedsAndroidLicense: true);
        }

        string? jdkFolder = jdkReady ? await FindJavaHomeAsync(jdk, ct).ConfigureAwait(false) : newJdkFolder;
        if (jdkFolder is null)
        {
            return new SetupStep(AndroidSdkId, title, SetupStepState.Manual, $"The folder of your JDK is unknown ({jdk.Summary}). Set JAVA_HOME to it, then run 'ravia setup' again.");
        }

        return new SetupStep(
            AndroidSdkId,
            title,
            SetupStepState.Missing,
            $"Microsoft's installer. SDK folder: {sdkFolder}" +
            (jdkReady ? string.Empty : $", JDK folder: {jdkFolder}") +
            (env.GetEnvironmentVariable("ANDROID_HOME") is { Length: > 0 } home && home.TrimEnd('/', '\\') != sdkFolder.TrimEnd('/', '\\')
                ? $". Android builds on this computer use that SDK folder, not ANDROID_HOME ({home})."
                : string.Empty) +
            (env.IsWindows && env.GetEnvironmentVariable("ProgramFiles") is { Length: > 0 } programs && sdkFolder.StartsWith(programs, StringComparison.OrdinalIgnoreCase)
                ? " (That folder needs administrator rights: open the terminal with 'Run as administrator'.)"
                : string.Empty),
            workspace.InstallAndroidDependencies(sdkFolder, jdkFolder, installJdk: !jdkReady),
            NeedsAndroidLicense: true);
    }

    /// <summary>Asks the JDK itself, because <c>java</c> on <c>PATH</c> is often a link or a launcher.</summary>
    private async Task<string?> FindJavaHomeAsync(DoctorCheckResult jdk, CancellationToken ct)
    {
        int open = jdk.Summary.IndexOf('(', StringComparison.Ordinal);
        string java = jdk.Summary[(open + 1)..].TrimEnd(')');
        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, java, ["-XshowSettings:properties", "-version"], CheckTimeout, ct).ConfigureAwait(false);
        if (outcome.Kind != ProbeOutcomeKind.Exited)
        {
            return null;
        }

        const string key = "java.home = ";
        return string.Concat(outcome.Result.StandardError, "\n", outcome.Result.StandardOutput)
            .Split('\n', StringSplitOptions.TrimEntries)
            .FirstOrDefault(static line => line.StartsWith(key, StringComparison.Ordinal))?[key.Length..];
    }

    private async Task<SetupStep> CheckDesktopLinkerAsync(CancellationToken ct)
    {
        const string title = "Apple's command line tools";
        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "xcode-select", ["-p"], CheckTimeout, ct).ConfigureAwait(false);
        return outcome.Kind == ProbeOutcomeKind.Exited && outcome.Result.ExitCode == 0
            ? new SetupStep("desktop.linker", title, SetupStepState.Ready)
            : new SetupStep("desktop.linker", title, SetupStepState.Manual, "Do this yourself: xcode-select --install");
    }

    private async Task<SetupStep> CheckNativeAotPackagesAsync(string platform, bool canCheck, CancellationToken ct)
    {
        string id = "nativeaot." + platform;
        string title = "NativeAOT packages for " + platform;
        if (!canCheck)
        {
            return new SetupStep(id, title, SetupStepState.Waiting);
        }

        // The same restore without a package source succeeds only when every package is already in the NuGet folder.
        SetupCommandLine offline = workspace.RestoreNativeAot(platform, offline: true);
        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, offline.FileName, offline.Arguments, CheckTimeout, ct).ConfigureAwait(false);
        if (outcome.Kind != ProbeOutcomeKind.Exited)
        {
            return NoAnswer(id, title, "dotnet restore");
        }

        return outcome.Result.ExitCode == 0
            ? new SetupStep(id, title, SetupStepState.Ready)
            : new SetupStep(
                id,
                title,
                SetupStepState.Missing,
                $"From NuGet, about {(platform switch { "android" => 64, "ios" => 49, _ => 92 }).ToString(CultureInfo.InvariantCulture)} MB",
                workspace.RestoreNativeAot(platform, offline: false));
    }
}

/// <summary>
/// A temporary folder with one empty project per platform. Microsoft's Android installer and the NuGet restore both need
/// a project to run in. The packages end up in the normal NuGet folder, and the projects are deleted.
/// </summary>
internal sealed class SetupWorkspace : IDisposable
{
    private readonly string _root;
    private readonly string _userDirectory;

    public SetupWorkspace(string userDirectory)
    {
        _userDirectory = userDirectory;
        _root = Directory.CreateTempSubdirectory("ravia-setup-").FullName;
        Directory.CreateDirectory(EmptySource);

        // Stop the search for such files in parent folders.
        foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
        {
            File.WriteAllText(Path.Combine(_root, name), "<Project />\n");
        }

        WriteProject("android", "net11.0-android", "<ApplicationId>dev.ravia.setup</ApplicationId><SupportedOSPlatformVersion>28.0</SupportedOSPlatformVersion>");
        WriteProject("ios", "net11.0-ios", "<ApplicationId>dev.ravia.setup</ApplicationId>");
        WriteProject("desktop", "net11.0", string.Empty);
    }

    public string Root => _root;

    private string EmptySource => Path.Combine(_root, "no-packages");

    private void WriteProject(string platform, string targetFramework, string properties)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, platform)).FullName;
        var text = new StringBuilder("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>")
            .Append(targetFramework).Append("</TargetFramework>").Append(properties).Append("</PropertyGroup></Project>\n");
        File.WriteAllText(Path.Combine(folder, "RaviaSetup.csproj"), text.ToString());
    }

    /// <summary>
    /// Microsoft's own installer target. The project must not set <c>PublishAot</c>, or it also asks for the NDK. Without
    /// <c>AndroidInstallJavaDependencies=false</c>, the installer replaces a JDK whose version it cannot read, such as 25-ea.
    /// </summary>
    public SetupCommandLine InstallAndroidDependencies(string sdkFolder, string jdkFolder, bool installJdk) => Build(
        "build",
        "android",
        "-t:InstallAndroidDependencies",
        $"-p:AndroidSdkDirectory={Escape(sdkFolder)}",
        $"-p:JavaSdkDirectory={Escape(jdkFolder)}",
        $"-p:AndroidInstallJavaDependencies={(installJdk ? "true" : "false")}",
        "-p:AcceptAndroidSDKLicenses=true",
        "-p:AndroidDependencyInstallationTimeout=60");

    /// <summary>Restores with the properties of a Release publish, because they decide which runtime package NuGet fetches.</summary>
    public SetupCommandLine RestoreNativeAot(string platform, bool offline)
    {
        string[] runtime = platform switch
        {
            "android" => ["-p:RuntimeIdentifiers=android-arm64"],
            "ios" => ["-p:RuntimeIdentifier=ios-arm64", "-p:_IsPublishing=true"],
            _ => ["-p:RuntimeIdentifier=osx-arm64"],
        };
        string[] source = offline ? [$"-p:RestoreSources={Escape(EmptySource)}"] : [];
        return Build("restore", platform, ["-p:PublishAot=true", .. runtime, .. source]);
    }

    private SetupCommandLine Build(string verb, string platform, params string[] arguments) => new(
        "dotnet",
        [
            verb,
            Path.Combine(_root, platform, "RaviaSetup.csproj"),
            "-nologo",
            "-nodeReuse:false",
            "-p:Configuration=Release",
            "-p:NuGetAudit=false",
            $"-p:RestoreRootConfigDirectory={Escape(_userDirectory)}",
            .. arguments,
        ]);

    /// <summary>MSBuild splits property values at commas and semicolons and decodes %xx.</summary>
    private static string Escape(string path) => path
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace(";", "%3B", StringComparison.Ordinal)
        .Replace(",", "%2C", StringComparison.Ordinal);

    public void Dispose()
    {
        // A child process that was just stopped can still hold a file for a moment.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }
}
