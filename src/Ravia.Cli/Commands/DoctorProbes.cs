using System.Globalization;
using System.Text.Json;
using Ravia.Diagnostics;
using Ravia.Gpu;

namespace Ravia.Cli.Commands;

/// <summary>
/// Deterministic, side-effect-free toolchain probes for <c>ravia doctor</c> covering
/// <c>.NET 11</c>, Apple/Xcode/iOS/macOS packaging, Android SDK/NDK/JDK/Vulkan AVD, and optional Rust/UniFFI.
/// </summary>
internal static partial class DoctorProbes
{
    internal const string ExpectedUniffiPinnedTag = "v0.12.1+v0.32.2";
    internal const string ExpectedUniffiSemVer = "0.12.1";
    internal const string WorkloadUpdateFix = "dotnet workload update";
    internal const string DefaultFastAvdName = "Ravia_Fast_API35";

    private static readonly string[] RequiredRustMobileTargets =
    [
        "aarch64-apple-ios",
        "aarch64-apple-ios-sim",
        "aarch64-linux-android",
    ];

    private static readonly string[] RequiredMacOsPackagingTools =
    [
        "codesign",
        "otool",
        "install_name_tool",
        "hdiutil",
        "pkgbuild",
        "xcrun",
    ];

    public static async Task<IReadOnlyList<DoctorCheckResult>> ProbeDotNetAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        string? nativeMode,
        TimeSpan timeout,
        CancellationToken ct)
    {
        Task<DoctorCheckResult> sdkTask = ProbeDotNetSdkAsync(runner, timeout, ct);
        if (target is "portable" or "windows" or "linux" ||
            (string.Equals(nativeMode, "managed-only", StringComparison.Ordinal) && target is not ("ios" or "android" or "web")))
        {
            await sdkTask.ConfigureAwait(false);
            string reason = target == "portable"
                ? "Skipped for --target portable (mobile workloads not required for portable libraries)"
                : $"Skipped for --target {target}{(nativeMode is not null ? $" --native-mode {nativeMode}" : string.Empty)}";
            return
            [
                sdkTask.Result,
                new DoctorCheckResult("dotnet.workloads", "dotnet", ".NET Mobile Workloads", DoctorCheckStatus.Skipped, false, reason),
            ];
        }

        Task<DoctorCheckResult> workloadsTask = ProbeDotNetWorkloadsAsync(env, runner, target, timeout, ct);
        await Task.WhenAll(sdkTask, workloadsTask).ConfigureAwait(false);
        return [sdkTask.Result, workloadsTask.Result];
    }

    public static async Task<IReadOnlyList<DoctorCheckResult>> ProbeAppleAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        string? nativeMode,
        TimeSpan timeout,
        CancellationToken ct)
    {
        if (target is "portable" or "windows" or "linux" or "web" ||
            (string.Equals(nativeMode, "managed-only", StringComparison.Ordinal) && target is not ("macos" or "ios")))
        {
            string reason = $"Skipped for --target {target}{(nativeMode is not null ? $" --native-mode {nativeMode}" : string.Empty)}";
            return
            [
                new DoctorCheckResult("apple.xcode", "macos", "Xcode Developer Directory", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("macos.packaging", "macos", "macOS Packaging & Signing Tools", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("ios.simulators", "ios", "iOS Simulator Runtimes", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("ios.iproxy", "ios", "iOS USB Tunnel (iproxy)", DoctorCheckStatus.Skipped, false, reason),
            ];
        }

        if (!env.IsMacOS)
        {
            bool failMacOs = target is "macos" or "ios";
            bool failPackaging = target == "macos";
            bool failIos = target == "ios";
            return
            [
                MakeNonMacOsResult("apple.xcode", "macos", "Xcode Developer Directory", failMacOs, target),
                MakeNonMacOsResult("macos.packaging", "macos", "macOS Packaging & Signing Tools", failPackaging, target),
                MakeNonMacOsResult("ios.simulators", "ios", "iOS Simulator Runtimes", failIos, target),
                MakeNonMacOsResult("ios.iproxy", "ios", "iOS USB Tunnel (iproxy)", failIos, target),
            ];
        }

        Task<DoctorCheckResult> xcodeTask = ProbeXcodeAsync(env, runner, target, timeout, ct);
        DoctorCheckResult packagingResult = ProbeMacOsPackagingTools(env, target);
        Task<DoctorCheckResult> simTask = ProbeIosSimulatorsAsync(runner, target, timeout, ct);
        Task<DoctorCheckResult> iproxyTask = ProbeIproxyAsync(env, runner, timeout, ct);
        await Task.WhenAll(xcodeTask, simTask, iproxyTask).ConfigureAwait(false);
        return [xcodeTask.Result, packagingResult, simTask.Result, iproxyTask.Result];
    }

    public static DoctorCheckResult ProbeSoftwareRenderer(IDoctorEnvironment env, string target, string? nativeMode = null) =>
        ProbeSoftwareRenderer(env, target, nativeMode, RaviaSoftwareRendererPolicy.Current);

    internal static DoctorCheckResult ProbeSoftwareRenderer(
        IDoctorEnvironment env,
        string target,
        string? nativeMode,
        RaviaSoftwareRendererPolicyState cliPolicy)
    {
        if (target is "ios" or "android" or "web" or "rust" or "portable" ||
            string.Equals(nativeMode, "managed-only", StringComparison.Ordinal))
        {
            string reason = string.Equals(nativeMode, "managed-only", StringComparison.Ordinal)
                ? "Skipped for --native-mode managed-only (no native renderer loaded)"
                : $"Skipped for --target {target} (desktop CPU fallback applies to desktop native targets)";
            return new DoctorCheckResult(
                Id: "desktop.software-renderer",
                Category: "desktop",
                Name: "Desktop Built-In CPU Software Renderer",
                Status: DoctorCheckStatus.Skipped,
                Required: false,
                Summary: reason);
        }

        string cliPolicyLabel = RaviaSoftwareRendererPolicy.FormatPolicyLabel(cliPolicy);
        const string processScopeDetail =
            "Reflects this CLI process only; cannot infer another app process's RaviaEnableSoftwareRenderer configuration.";

        if (!env.TryQueryNativeRendererCapabilities(out RaviaNativeRendererCapabilities caps, out string? error))
        {
            return new DoctorCheckResult(
                Id: "desktop.software-renderer",
                Category: "desktop",
                Name: "Desktop Built-In CPU Software Renderer",
                Status: DoctorCheckStatus.Warn,
                Required: false,
                Summary: string.IsNullOrWhiteSpace(error)
                    ? $"Native renderer capability probe unavailable on this host (CLI policy: {cliPolicyLabel})"
                    : $"Native renderer capability probe unavailable: {error} (CLI policy: {cliPolicyLabel})",
                Detail: processScopeDetail,
                FixCommand: "Ensure Ravia native runtime assets for this RID are built or installed.");
        }

        if (!caps.IsSoftwareCompiled)
        {
            return new DoctorCheckResult(
                Id: "desktop.software-renderer",
                Category: "desktop",
                Name: "Desktop Built-In CPU Software Renderer",
                Status: DoctorCheckStatus.Warn,
                Required: false,
                Summary: $"Built-in CPU software renderer is not compiled in this CLI process's native binary (ABI v{caps.AbiVersion}; CLI policy: {cliPolicyLabel})",
                Detail: processScopeDetail,
                FixCommand: "Use a unified Ravia native library with software support compiled in; per-app software rendering is controlled via RaviaEnableSoftwareRenderer app configuration (no native rebuild).");
        }

        if (!cliPolicy.IsDirectCreationAllowed)
        {
            return new DoctorCheckResult(
                Id: "desktop.software-renderer",
                Category: "desktop",
                Name: "Desktop Built-In CPU Software Renderer",
                Status: DoctorCheckStatus.Warn,
                Required: false,
                Summary: $"ABI v{caps.AbiVersion}, tiny-skia compiled, but disabled by CLI process managed policy ({cliPolicyLabel})",
                Detail: processScopeDetail,
                FixCommand: "Remove -p:RaviaEnableSoftwareRenderer=false (or set -p:RaviaEnableSoftwareRenderer=true where supported) in app configuration (no native rebuild required).");
        }

        return new DoctorCheckResult(
            Id: "desktop.software-renderer",
            Category: "desktop",
            Name: "Desktop Built-In CPU Software Renderer",
            Status: DoctorCheckStatus.Pass,
            Required: false,
            Summary: string.Create(
                CultureInfo.InvariantCulture,
                $"ABI v{caps.AbiVersion}, tiny-skia compiled; CLI policy: {cliPolicyLabel} (max {caps.MaxCpuBufferMiB} MiB buffer, {caps.DefaultCpuImageCacheMiB} MiB image cache)"),
            Detail: processScopeDetail);
    }

    private static DoctorCheckResult MakeNonMacOsResult(
        string id,
        string category,
        string name,
        bool failForTarget,
        string target)
    {
        if (failForTarget)
        {
            return new DoctorCheckResult(
                id,
                category,
                name,
                DoctorCheckStatus.Fail,
                Required: true,
                Summary: $"macOS host required for target '{target}'",
                FixCommand: "Run on a macOS host with Xcode installed.");
        }

        return new DoctorCheckResult(
            id,
            category,
            name,
            DoctorCheckStatus.Skipped,
            Required: false,
            Summary: "macOS host required");
    }

    private static async Task<DoctorCheckResult> ProbeDotNetSdkAsync(
        IProcessCommandRunner runner,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string fix = "Install .NET 11 SDK from https://dot.net/download";
        ProbeOutcome listOutcome = await DoctorProbeRunner.RunProbeAsync(runner, "dotnet", ["--list-sdks"], timeout, ct).ConfigureAwait(false);
        if (listOutcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("dotnet.sdk", "dotnet", ".NET 11 SDK", DoctorCheckStatus.Fail, true, "dotnet CLI not found on PATH", FixCommand: fix);
        }

        if (listOutcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("dotnet.sdk", "dotnet", ".NET 11 SDK", DoctorCheckStatus.Fail, true, "Timed out running 'dotnet --list-sdks'", FixCommand: fix);
        }

        if (listOutcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("dotnet.sdk", "dotnet", ".NET 11 SDK", DoctorCheckStatus.Fail, true, $"'dotnet --list-sdks' exited with code {listOutcome.Result.ExitCode}", Detail: FirstNonEmptyLine(listOutcome.Result.StandardError, listOutcome.Result.StandardOutput), FixCommand: fix);
        }

        (Version? bestVer, string? bestToken, string? bestLine) = ParseHighestDotNetSdk(listOutcome.Result.StandardOutput);
        if (bestVer is null || bestVer.Major < 11)
        {
            string found = bestToken is null ? "none" : bestToken;
            return new DoctorCheckResult("dotnet.sdk", "dotnet", ".NET 11 SDK", DoctorCheckStatus.Fail, true, $".NET 11+ SDK not found (highest detected: {found})", FixCommand: fix);
        }

        ProbeOutcome activeOutcome = await DoctorProbeRunner.RunProbeAsync(runner, "dotnet", ["--version"], timeout, ct).ConfigureAwait(false);
        if (activeOutcome.Kind == ProbeOutcomeKind.Exited && activeOutcome.Result.ExitCode == 0)
        {
            string activeLine = FirstNonEmptyLine(activeOutcome.Result.StandardOutput, string.Empty) ?? string.Empty;
            if (TryParseLeadingVersion(activeLine, out Version? activeVer) && activeVer is not null && activeVer.Major < 11)
            {
                return new DoctorCheckResult(
                    "dotnet.sdk",
                    "dotnet",
                    ".NET 11 SDK",
                    DoctorCheckStatus.Warn,
                    Required: true,
                    Summary: $".NET SDK {bestToken} installed, but active 'dotnet --version' is pinned to {activeLine} (check global.json)",
                    Detail: bestLine,
                    FixCommand: "Update global.json to select .NET 11 SDK (or remove stale sdk.version pin)");
            }
        }

        return new DoctorCheckResult("dotnet.sdk", "dotnet", ".NET 11 SDK", DoctorCheckStatus.Pass, true, $".NET SDK {bestToken} detected", Detail: bestLine);
    }

    private static async Task<DoctorCheckResult> ProbeDotNetWorkloadsAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool needsWeb = target == "web";
        bool needsIos = target == "ios" || (!needsWeb && target != "android" && !env.IsLinux); // Linux has no iOS workload.
        bool needsAndroid = !needsWeb && target != "ios";
        bool required = target is "ios" or "android" or "web";
        string name = needsWeb ? ".NET WebAssembly Workload" : ".NET Mobile Workloads";
        string fix = required
            ? $"ravia setup --target {target}"
            : "dotnet workload install " + string.Join(' ', GetWorkloadIdsToInstall(env, mobile: true, web: false));

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "dotnet", ["workload", "list"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("dotnet.workloads", "dotnet", name, StatusForMissing(required), required, "dotnet CLI not found on PATH", FixCommand: fix);
        }

        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("dotnet.workloads", "dotnet", name, StatusForMissing(required), required, "Timed out running 'dotnet workload list'", FixCommand: fix);
        }

        if (outcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("dotnet.workloads", "dotnet", name, StatusForMissing(required), required, $"'dotnet workload list' exited with code {outcome.Result.ExitCode}", Detail: FirstNonEmptyLine(outcome.Result.StandardError, outcome.Result.StandardOutput), FixCommand: fix);
        }

        HashSet<string> workloads = ParseInstalledWorkloads(outcome.Result.StandardOutput);
        List<string> missing = FindMissingWorkloads(workloads, needsAndroid, needsIos, needsWeb);
        if (missing.Count == 0)
        {
            string summary = !needsWeb && (workloads.Contains("maui-mobile") || workloads.Contains("maui"))
                ? "maui-mobile workload installed (covers iOS & Android)"
                : $"Installed workloads: {string.Join(", ", workloads.OrderBy(static w => w, StringComparer.Ordinal))}";
            return new DoctorCheckResult("dotnet.workloads", "dotnet", name, DoctorCheckStatus.Pass, required, summary);
        }

        return new DoctorCheckResult(
            "dotnet.workloads",
            "dotnet",
            name,
            StatusForMissing(required),
            required,
            $"Missing .NET workload(s): {string.Join(", ", missing)}",
            FixCommand: fix);
    }

    /// <summary>Returns the platforms (<c>ios</c>, <c>android</c>, <c>wasm-tools</c>) that no installed workload covers.</summary>
    internal static List<string> FindMissingWorkloads(HashSet<string> installed, bool android, bool ios, bool web)
    {
        bool hasMaui = installed.Contains("maui-mobile") || installed.Contains("maui");
        var missing = new List<string>(3);
        if (ios && !hasMaui && !installed.Contains("maui-ios") && !installed.Contains("ios"))
        {
            missing.Add("ios");
        }

        if (android && !hasMaui && !installed.Contains("maui-android") && !installed.Contains("android"))
        {
            missing.Add("android");
        }

        if (web && !installed.Contains("wasm-tools"))
        {
            missing.Add("wasm-tools");
        }

        return missing;
    }

    /// <summary>Workload ids for <c>dotnet workload install</c>. Linux has no iOS workload, so <c>maui-mobile</c> does not apply there.</summary>
    internal static List<string> GetWorkloadIdsToInstall(IDoctorEnvironment env, bool mobile, bool web)
    {
        var ids = new List<string>(2);
        if (mobile)
        {
            ids.Add(env.IsLinux ? "maui-android" : "maui-mobile");
        }

        if (web)
        {
            ids.Add("wasm-tools");
        }

        return ids;
    }

    /// <summary>Returns the folder that holds <c>sdk/</c>, <c>packs/</c> and the workloads, from <c>dotnet --list-sdks</c>.</summary>
    internal static async Task<string?> FindDotNetRootAsync(IProcessCommandRunner runner, TimeSpan timeout, CancellationToken ct)
    {
        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "dotnet", ["--list-sdks"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind != ProbeOutcomeKind.Exited || outcome.Result.ExitCode != 0)
        {
            return null;
        }

        // "11.0.100 [/usr/local/share/dotnet/sdk]"
        string line = ParseHighestDotNetSdk(outcome.Result.StandardOutput).BestLine ?? string.Empty;
        int open = line.IndexOf('[', StringComparison.Ordinal);
        int close = line.LastIndexOf(']');
        return open >= 0 && close > open + 1 ? Path.GetDirectoryName(line[(open + 1)..close]) : null;
    }

    /// <summary>
    /// The Xcode version that the installed iOS workload for .NET 11 was built for, from pack folders such as
    /// <c>Microsoft.iOS.Sdk.net11.0_27.2</c>; <see langword="null"/> without an iOS workload.
    /// </summary>
    internal static Version? FindExpectedXcodeVersion(IDoctorEnvironment env, string? dotnetRoot)
    {
        const string prefix = "Microsoft.iOS.Sdk.net";
        Version? best = null;
        foreach (string folder in dotnetRoot is null ? [] : env.EnumerateDirectories(Path.Combine(dotnetRoot, "packs")))
        {
            string pack = Path.GetFileName(folder);
            int separator = pack.IndexOf('_', StringComparison.Ordinal);
            if (separator > prefix.Length &&
                pack.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Version.TryParse(pack[prefix.Length..separator], out Version? net) &&
                net.Major == 11 &&
                Version.TryParse(pack[(separator + 1)..], out Version? xcode) &&
                (best is null || xcode > best))
            {
                best = xcode;
            }
        }

        return best;
    }

    private static async Task<DoctorCheckResult> ProbeXcodeAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool required = target is "macos" or "ios";
        const string name = "Xcode Developer Directory";

        ProbeOutcome selectOutcome = await DoctorProbeRunner.RunProbeAsync(runner, "xcode-select", ["-p"], timeout, ct).ConfigureAwait(false);
        if (selectOutcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("apple.xcode", "macos", name, StatusForMissing(required), required, "xcode-select not found", FixCommand: BuildXcodeSelectFixCommand(env));
        }

        if (selectOutcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("apple.xcode", "macos", name, StatusForMissing(required), required, "Timed out running 'xcode-select -p'", FixCommand: BuildXcodeSelectFixCommand(env));
        }

        string devDir = FirstNonEmptyLine(selectOutcome.Result.StandardOutput, string.Empty) ?? string.Empty;
        bool isFullXcode = selectOutcome.Result.ExitCode == 0 &&
            devDir.Contains(".app/Contents/Developer", StringComparison.OrdinalIgnoreCase) &&
            !devDir.Contains("CommandLineTools", StringComparison.OrdinalIgnoreCase);

        if (!isFullXcode)
        {
            string summary = string.IsNullOrEmpty(devDir)
                ? "Active Xcode developer directory not configured"
                : $"xcode-select points to '{devDir}' instead of a full Xcode.app bundle";
            return new DoctorCheckResult("apple.xcode", "macos", name, StatusForMissing(required), required, summary, FixCommand: BuildXcodeSelectFixCommand(env));
        }

        ProbeOutcome verOutcome = await DoctorProbeRunner.RunProbeAsync(runner, "xcodebuild", ["-version"], timeout, ct).ConfigureAwait(false);
        if (verOutcome.Kind == ProbeOutcomeKind.Exited && verOutcome.Result.ExitCode == 0)
        {
            string? firstLine = FirstNonEmptyLine(verOutcome.Result.StandardOutput, string.Empty);
            string summary = string.IsNullOrEmpty(firstLine) ? $"Xcode configured ({devDir})" : $"{firstLine} ({devDir})";
            if (target is "ios" or "all" &&
                TryParseLeadingVersion((firstLine ?? string.Empty).Replace("Xcode", string.Empty, StringComparison.OrdinalIgnoreCase), out Version? xcode) &&
                FindExpectedXcodeVersion(env, await FindDotNetRootAsync(runner, timeout, ct).ConfigureAwait(false)) is { } expected &&
                (xcode!.Major, xcode.Minor) != (expected.Major, expected.Minor))
            {
                // The iOS SDK compares major.minor and stops the build with E0191.
                return new DoctorCheckResult(
                    "apple.xcode",
                    "macos",
                    name,
                    StatusForMissing(required),
                    required,
                    $"{firstLine} is selected, but the installed .NET iOS workload needs Xcode {expected.Major}.{expected.Minor}",
                    Detail: devDir,
                    FixCommand: xcode < expected
                        ? $"Install Xcode {expected.Major}.{expected.Minor} and select it with 'sudo xcode-select -s <Xcode.app>/Contents/Developer'"
                        : WorkloadUpdateFix);
            }

            return new DoctorCheckResult("apple.xcode", "macos", name, DoctorCheckStatus.Pass, required, summary, Detail: verOutcome.Result.StandardOutput.Trim());
        }

        return new DoctorCheckResult("apple.xcode", "macos", name, DoctorCheckStatus.Warn, required, $"Xcode directory selected ({devDir}), but 'xcodebuild -version' did not succeed", FixCommand: "sudo xcodebuild -license accept");
    }

    private static DoctorCheckResult ProbeMacOsPackagingTools(IDoctorEnvironment env, string target)
    {
        bool required = target == "macos";
        const string name = "macOS Packaging & Signing Tools";
        var missing = new List<string>();
        for (int i = 0; i < RequiredMacOsPackagingTools.Length; i++)
        {
            string tool = RequiredMacOsPackagingTools[i];
            bool found = env.FindExecutableOnPath(tool) is not null || env.FileExists("/usr/bin/" + tool);
            if (!found)
            {
                missing.Add(tool);
            }
        }

        if (missing.Count == 0)
        {
            return new DoctorCheckResult("macos.packaging", "macos", name, DoctorCheckStatus.Pass, required, "codesign, otool, install_name_tool, hdiutil, pkgbuild, and xcrun available");
        }

        return new DoctorCheckResult(
            "macos.packaging",
            "macos",
            name,
            StatusForMissing(required),
            required,
            $"Missing macOS packaging tool(s): {string.Join(", ", missing)}",
            FixCommand: "xcode-select --install");
    }

    private static async Task<DoctorCheckResult> ProbeIosSimulatorsAsync(
        IProcessCommandRunner runner,
        string target,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool required = target == "ios";
        const string name = "iOS Simulator Runtimes";
        const string fix = "xcodebuild -downloadPlatform iOS";

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "xcrun", ["simctl", "list", "runtimes", "--json"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("ios.simulators", "ios", name, StatusForMissing(required), required, "xcrun not found", FixCommand: fix);
        }

        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("ios.simulators", "ios", name, StatusForMissing(required), required, "Timed out querying 'xcrun simctl list runtimes --json'", FixCommand: fix);
        }

        if (outcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("ios.simulators", "ios", name, StatusForMissing(required), required, "'xcrun simctl list runtimes' failed", Detail: FirstNonEmptyLine(outcome.Result.StandardError, outcome.Result.StandardOutput), FixCommand: fix);
        }

        (int count, List<string> names) = ParseAvailableIosRuntimes(outcome.Result.StandardOutput);
        if (count == 0)
        {
            return new DoctorCheckResult("ios.simulators", "ios", name, StatusForMissing(required), required, "No available iOS Simulator runtimes detected", FixCommand: fix);
        }

        return new DoctorCheckResult("ios.simulators", "ios", name, DoctorCheckStatus.Pass, required, $"{count} available iOS Simulator runtime(s)", Detail: string.Join(", ", names));
    }

    private static async Task<DoctorCheckResult> ProbeIproxyAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = "iOS USB Tunnel (iproxy)";
        const string fix = "brew install libimobiledevice";
        string? bin = env.FindExecutableOnPath("iproxy");
        if (bin is null)
        {
            return new DoctorCheckResult("ios.iproxy", "ios", name, DoctorCheckStatus.Warn, Required: false, "iproxy not found on PATH (needed only for physical USB iOS debugging)", FixCommand: fix);
        }

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, bin, ["--version"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.Exited && outcome.Result.ExitCode != 0)
        {
            outcome = await DoctorProbeRunner.RunProbeAsync(runner, bin, ["-h"], timeout, ct).ConfigureAwait(false);
        }

        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("ios.iproxy", "ios", name, DoctorCheckStatus.Warn, Required: false, "Timed out probing iproxy", FixCommand: fix);
        }

        if (outcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("ios.iproxy", "ios", name, DoctorCheckStatus.Warn, Required: false, "iproxy executable could not be launched", FixCommand: fix);
        }

        string? ver = FirstNonEmptyLine(outcome.Result.StandardOutput, outcome.Result.StandardError);
        return new DoctorCheckResult("ios.iproxy", "ios", name, DoctorCheckStatus.Pass, Required: false, $"iproxy available ({bin})", Detail: ver);
    }

    internal static (Version? BestVersion, string? BestToken, string? BestLine) ParseHighestDotNetSdk(string stdout)
    {
        Version? bestVer = null;
        string? bestToken = null;
        string? bestLine = null;
        string[] lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int spaceIdx = line.IndexOf(' ');
            string token = spaceIdx > 0 ? line[..spaceIdx] : line;
            if (TryParseLeadingVersion(token, out Version? parsed) && parsed is not null)
            {
                if (bestVer is null || parsed > bestVer)
                {
                    bestVer = parsed;
                    bestToken = token;
                    bestLine = line;
                }
            }
        }

        return (bestVer, bestToken, bestLine);
    }

    internal static HashSet<string> ParseInstalledWorkloads(string stdout)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(stdout);
        bool inTable = false;
        while (reader.ReadLine() is { } line)
        {
            if (!inTable)
            {
                if (line.TrimStart().StartsWith("-----", StringComparison.Ordinal))
                {
                    inTable = true;
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                break;
            }

            string[] cols = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2 && char.IsAsciiDigit(cols[1][0]))
            {
                ids.Add(cols[0].ToLowerInvariant());
            }
        }

        return ids;
    }

    private static string BuildXcodeSelectFixCommand(IDoctorEnvironment env)
    {
        IReadOnlyList<string> apps = env.EnumerateDirectories("/Applications");
        string? discovered = null;
        for (int i = apps.Count - 1; i >= 0; i--)
        {
            string name = Path.GetFileName(apps[i]);
            if (name.StartsWith("Xcode", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                discovered = apps[i];
                break;
            }
        }

        string devPath = (discovered ?? "/Applications/Xcode.app") + "/Contents/Developer";
        return devPath.Contains(' ')
            ? $"sudo xcode-select -s \"{devPath}\""
            : $"sudo xcode-select -s {devPath}";
    }

    private static (int Count, List<string> Names) ParseAvailableIosRuntimes(string json)
    {
        var names = new List<string>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("runtimes", out JsonElement runtimes) ||
                runtimes.ValueKind != JsonValueKind.Array)
            {
                return (0, names);
            }

            foreach (JsonElement rt in runtimes.EnumerateArray())
            {
                bool available = rt.TryGetProperty("isAvailable", out JsonElement availEl) && availEl.ValueKind == JsonValueKind.True;
                if (!available)
                {
                    continue;
                }

                string rtName = rt.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
                string rtId = rt.TryGetProperty("identifier", out JsonElement idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                if (rtName.Contains("iOS", StringComparison.OrdinalIgnoreCase) ||
                    rtId.Contains("iOS", StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(string.IsNullOrEmpty(rtName) ? rtId : rtName);
                }
            }
        }
        catch (JsonException)
        {
            return (0, names);
        }

        return (names.Count, names);
    }

    private static bool TryParseLeadingVersion(string text, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        int end = 0;
        while (end < trimmed.Length && (char.IsAsciiDigit(trimmed[end]) || trimmed[end] == '.'))
        {
            end++;
        }

        if (end == 0)
        {
            return false;
        }

        string core = trimmed[..end].TrimEnd('.');
        if (!core.Contains('.'))
        {
            if (int.TryParse(core, NumberStyles.Integer, CultureInfo.InvariantCulture, out int majorOnly))
            {
                version = new Version(majorOnly, 0);
                return true;
            }

            return false;
        }

        return Version.TryParse(core, out version);
    }

    private static DoctorCheckStatus StatusForMissing(bool required) =>
        required ? DoctorCheckStatus.Fail : DoctorCheckStatus.Warn;

    private static string? FirstNonEmptyLine(string primary, string fallback)
    {
        foreach (string source in new[] { primary, fallback })
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                continue;
            }

            string[] lines = source.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length > 0)
            {
                return lines[0];
            }
        }

        return null;
    }
}
