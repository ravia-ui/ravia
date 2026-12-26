using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal static partial class DoctorProbes
{
    // MinimumSupportedJavaVersion and LatestSupportedJavaVersion in the .NET Android SDK (Xamarin.Android.Common.props).
    internal const int MinAndroidJdkMajor = 21;
    internal const int MaxAndroidJdkMajor = 25;
    internal const string AndroidJdkCheckName = "JDK 21-25 (Android)";
    internal const string AndroidJdkTimedOut = "A JDK was found, but 'java -version' did not answer in time";
    private const string AndroidSetupFix = "ravia setup --target android";

    public static async Task<IReadOnlyList<DoctorCheckResult>> ProbeAndroidAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        string? nativeMode,
        TimeSpan timeout,
        CancellationToken ct,
        string? dotnetRoot = null)
    {
        if (target is "portable" or "windows" or "linux" or "web" ||
            (string.Equals(nativeMode, "managed-only", StringComparison.Ordinal) && target != "android"))
        {
            string reason = $"Skipped for --target {target}{(nativeMode is not null ? $" --native-mode {nativeMode}" : string.Empty)}";
            return
            [
                new DoctorCheckResult("android.sdk", "android", "Android SDK", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("android.ndk", "android", "Android NDK", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("android.jdk", "android", AndroidJdkCheckName, DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("android.adb", "android", "Android Debug Bridge (adb)", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("android.avd", "android", "Android Vulkan AVD", DoctorCheckStatus.Skipped, false, reason),
            ];
        }

        bool required = target == "android";
        string? sdkRoot = ResolveAndroidSdkRoot(env);
        int? apiLevel = FindAndroidApiLevel(env, dotnetRoot ?? await FindDotNetRootAsync(runner, timeout, ct).ConfigureAwait(false));
        DoctorCheckResult sdkResult = EvaluateAndroidSdk(env, sdkRoot, apiLevel, required);
        DoctorCheckResult ndkResult = EvaluateAndroidNdk(env, sdkRoot, target, nativeMode);

        Task<DoctorCheckResult> jdkTask = ProbeAndroidJdkAsync(env, runner, required, timeout, ct);
        Task<DoctorCheckResult> adbTask = ProbeAndroidAdbAsync(env, runner, sdkRoot, required, timeout, ct);
        Task<DoctorCheckResult> avdTask = ProbeAndroidAvdAsync(env, runner, sdkRoot, timeout, ct);
        await Task.WhenAll(jdkTask, adbTask, avdTask).ConfigureAwait(false);
        return [sdkResult, ndkResult, jdkTask.Result, adbTask.Result, avdTask.Result];
    }

    public static async Task<IReadOnlyList<DoctorCheckResult>> ProbeRustAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string target,
        string? nativeMode,
        TimeSpan timeout,
        CancellationToken ct)
    {
        if (target is "portable" or "web" ||
            (target is "ios" or "android" && nativeMode != "source") ||
            (nativeMode is "managed-only" or "prebuilt" && target != "rust"))
        {
            string reason = nativeMode is not null
                ? $"Skipped for --native-mode {nativeMode} (Rust toolchain not required)"
                : $"Skipped for --target {target} (Rust toolchain not required)";
            return
            [
                new DoctorCheckResult("rust.cargo", "rust", "Rust / Cargo", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("rust.targets", "rust", "Rust Mobile Targets", DoctorCheckStatus.Skipped, false, reason),
                new DoctorCheckResult("rust.uniffi", "rust", "uniffi-bindgen-cs", DoctorCheckStatus.Skipped, false, reason),
            ];
        }

        bool cargoRequired = target == "rust" || string.Equals(nativeMode, "source", StringComparison.Ordinal);
        bool mobileTargetsRequired = target == "rust";
        bool uniffiRequired = target == "rust";
        bool skipDesktopOptionalRustChecks = target is "desktop" or "macos" or "windows" or "linux";
        Task<DoctorCheckResult> cargoTask = ProbeRustCargoAsync(runner, cargoRequired, timeout, ct);
        Task<DoctorCheckResult> targetsTask = skipDesktopOptionalRustChecks
            ? Task.FromResult(new DoctorCheckResult("rust.targets", "rust", "Rust Mobile Targets", DoctorCheckStatus.Skipped, false, $"Skipped for desktop --target {target} (mobile Rust targets not required)"))
            : ProbeRustTargetsAsync(runner, mobileTargetsRequired, timeout, ct);
        Task<DoctorCheckResult> uniffiTask = skipDesktopOptionalRustChecks
            ? Task.FromResult(new DoctorCheckResult("rust.uniffi", "rust", "uniffi-bindgen-cs", DoctorCheckStatus.Skipped, false, $"Skipped for desktop --target {target} (uniffi-bindgen-cs not required)"))
            : ProbeUniffiBindgenAsync(env, runner, uniffiRequired, timeout, ct);
        await Task.WhenAll(cargoTask, targetsTask, uniffiTask).ConfigureAwait(false);
        return [cargoTask.Result, targetsTask.Result, uniffiTask.Result];
    }

    /// <summary>
    /// Finds the Android SDK that a build uses. <c>Ravia.App.props</c> selects the macOS default folder when <c>ANDROID_HOME</c>
    /// is empty. Otherwise the .NET Android SDK searches its own configuration file, then the variables, then known folders,
    /// and takes the first folder with <c>adb</c>. (Its Windows registry entries are not read here.)
    /// </summary>
    internal static string? ResolveAndroidSdkRoot(IDoctorEnvironment env)
    {
        string? androidHome = env.GetEnvironmentVariable("ANDROID_HOME");
        string?[] candidates =
        [
            env.IsMacOS && string.IsNullOrEmpty(androidHome) ? GetDefaultAndroidSdkRoot(env) : null,
            ReadAndroidConfigPath(env, "android-sdk"),
            androidHome,
            env.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            env.IsWindows ? JoinIfSet(env.GetEnvironmentVariable("ProgramFiles(x86)"), "Android", "android-sdk") : null,
            env.IsWindows ? JoinIfSet(env.GetEnvironmentVariable("ProgramFiles"), "Android", "android-sdk") : null,
            GetDefaultAndroidSdkRoot(env),
        ];

        string[] existing = [.. candidates.Where(c => !string.IsNullOrWhiteSpace(c) && env.DirectoryExists(c)).Select(static c => c!)];
        return existing.FirstOrDefault(c => HasAdb(env, c)) ?? existing.FirstOrDefault();
    }

    private static bool HasAdb(IDoctorEnvironment env, string sdkRoot) =>
        env.FileExists(Path.Combine(sdkRoot, "platform-tools", env.IsWindows ? "adb.exe" : "adb"));

    private static string? JoinIfSet(string? root, params string[] parts) =>
        string.IsNullOrWhiteSpace(root) ? null : Path.Combine([root, .. parts]);

    /// <summary>Reads a folder from the .NET Android SDK's own configuration file. It wins over the environment variables.</summary>
    private static string? ReadAndroidConfigPath(IDoctorEnvironment env, string element)
    {
        string? text = env.IsWindows ? null : env.TryReadAllText(Path.Combine(env.HomeDirectory, ".config", "xbuild", "monodroid-config.xml"));
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return XDocument.Parse(text).Root?.Element(element)?.Attribute("path")?.Value;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>The folder that Android Studio and Microsoft's installer use when nothing else is configured.</summary>
    internal static string GetDefaultAndroidSdkRoot(IDoctorEnvironment env) =>
        env.IsMacOS ? Path.Combine(env.HomeDirectory, "Library", "Android", "sdk")
        : env.IsWindows ? Path.Combine(GetLocalAppData(env), "Android", "Sdk")
        : Path.Combine(env.HomeDirectory, "Android", "Sdk");

    /// <summary>The folder for a new JDK. The Android build searches it on macOS and Windows; Linux needs <c>JAVA_HOME</c>.</summary>
    internal static string GetDefaultAndroidJdkRoot(IDoctorEnvironment env) =>
        env.IsMacOS ? Path.Combine(env.HomeDirectory, "Library", "Android", "microsoft-21.jdk")
        : env.IsWindows ? Path.Combine(GetLocalAppData(env), "Android", "jdk-21")
        : Path.Combine(env.HomeDirectory, "Android", "jdk-21");

    private static string GetLocalAppData(IDoctorEnvironment env) =>
        env.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local
            ? local
            : Path.Combine(env.HomeDirectory, "AppData", "Local");

    /// <summary>
    /// The API level that <c>net11.0-android</c> compiles for. The Android workload has the same major version, for example
    /// <c>sdk-manifests/11.0.100/microsoft.net.sdk.android/37.2.65</c>.
    /// </summary>
    internal static int? FindAndroidApiLevel(IDoctorEnvironment env, string? dotnetRoot)
    {
        int? highest = null;
        foreach (string band in dotnetRoot is null ? [] : env.EnumerateDirectories(Path.Combine(dotnetRoot, "sdk-manifests")))
        {
            if (!Path.GetFileName(band).StartsWith("11.0.", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string manifest in env.EnumerateDirectories(Path.Combine(band, "microsoft.net.sdk.android")))
            {
                if (TryParseLeadingVersion(Path.GetFileName(manifest), out Version? version) && (highest is null || version!.Major > highest))
                {
                    highest = version!.Major;
                }
            }
        }

        return highest;
    }

    private static DoctorCheckResult EvaluateAndroidSdk(IDoctorEnvironment env, string? sdkRoot, int? apiLevel, bool required)
    {
        const string name = "Android SDK";
        if (sdkRoot is null)
        {
            return new DoctorCheckResult("android.sdk", "android", name, StatusForMissing(required), required, "Android SDK directory not found", FixCommand: AndroidSetupFix);
        }

        var missing = new List<string>(3);
        if (!HasAdb(env, sdkRoot))
        {
            missing.Add("platform-tools");
        }

        if (env.EnumerateDirectories(Path.Combine(sdkRoot, "build-tools")).Count == 0)
        {
            missing.Add("build-tools");
        }

        // Folder names are "android-37" or, since API 36.1, "android-37.0".
        string platform = apiLevel is null ? "android-" : string.Create(CultureInfo.InvariantCulture, $"android-{apiLevel}");
        bool hasPlatform = env.EnumerateDirectories(Path.Combine(sdkRoot, "platforms")).Any(folder =>
            Path.GetFileName(folder) is { } folderName &&
            (apiLevel is null
                ? folderName.StartsWith(platform, StringComparison.Ordinal)
                : folderName == platform || folderName == platform + ".0"));
        if (!hasPlatform)
        {
            missing.Add(apiLevel is null ? "platforms" : "platforms/" + platform);
        }

        return missing.Count == 0
            ? new DoctorCheckResult("android.sdk", "android", name, DoctorCheckStatus.Pass, required, $"Android SDK detected at {sdkRoot}")
            : new DoctorCheckResult(
                "android.sdk",
                "android",
                name,
                StatusForMissing(required),
                required,
                $"Android SDK at {sdkRoot} is missing: {string.Join(", ", missing)}",
                FixCommand: AndroidSetupFix);
    }

    private static DoctorCheckResult EvaluateAndroidNdk(IDoctorEnvironment env, string? sdkRoot, string target, string? nativeMode)
    {
        const string name = "Android NDK";
        const string fix = "sdkmanager \"ndk;27.2.12479018\"";

        // Apps link with the .NET Android workload's own linker; only Rust code built from source needs the NDK.
        bool buildsRust = target == "rust" || string.Equals(nativeMode, "source", StringComparison.Ordinal);
        bool required = target == "android" && buildsRust;

        string? ndkDir = env.GetEnvironmentVariable("ANDROID_NDK_HOME");
        if (string.IsNullOrWhiteSpace(ndkDir) || !env.DirectoryExists(ndkDir))
        {
            ndkDir = env.GetEnvironmentVariable("ANDROID_NDK_ROOT");
        }

        if (string.IsNullOrWhiteSpace(ndkDir) || !env.DirectoryExists(ndkDir))
        {
            ndkDir = null;
            if (sdkRoot is not null)
            {
                string ndkRoot = Path.Combine(sdkRoot, "ndk");
                IReadOnlyList<string> versions = env.EnumerateDirectories(ndkRoot);
                ndkDir = PickHighestVersionDirectory(versions);
            }
        }

        if (ndkDir is null && !buildsRust)
        {
            return new DoctorCheckResult("android.ndk", "android", name, DoctorCheckStatus.Skipped, false, "Not installed, and not needed: only building Rust code for Android uses it");
        }

        if (ndkDir is null)
        {
            return new DoctorCheckResult("android.ndk", "android", name, StatusForMissing(required), required, "Android NDK not found", FixCommand: fix);
        }

        string prebuiltRoot = Path.Combine(ndkDir, "toolchains", "llvm", "prebuilt");
        IReadOnlyList<string> hosts = env.EnumerateDirectories(prebuiltRoot);
        string? llvmBin = null;
        for (int i = 0; i < hosts.Count; i++)
        {
            string binDir = Path.Combine(hosts[i], "bin");
            if (env.DirectoryExists(binDir))
            {
                llvmBin = binDir;
                break;
            }
        }

        if (llvmBin is null)
        {
            return new DoctorCheckResult("android.ndk", "android", name, StatusForMissing(required), required, $"Android NDK at {ndkDir} is missing toolchains/llvm/prebuilt/*/bin", FixCommand: fix);
        }

        return new DoctorCheckResult("android.ndk", "android", name, DoctorCheckStatus.Pass, required, $"Android NDK {Path.GetFileName(ndkDir)} detected", Detail: llvmBin);
    }

    private static async Task<DoctorCheckResult> ProbeAndroidJdkAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        bool required,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = AndroidJdkCheckName;
        string javaExe = env.IsWindows ? "java.exe" : "java";
        string javacExe = env.IsWindows ? "javac.exe" : "javac";

        // The .NET Android SDK does not search the JDKs inside Android Studio or Rider, so they do not count here either.
        var candidates = new List<string>(8);
        void AddIfExists(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p) && env.FileExists(p) && !candidates.Contains(p, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(p);
            }
        }

        void AddHome(string? home)
        {
            if (!string.IsNullOrWhiteSpace(home))
            {
                AddIfExists(Path.Combine(home, "bin", javaExe));
            }
        }

        void AddHomesIn(string? parent, string nameContains)
        {
            foreach (string folder in string.IsNullOrWhiteSpace(parent) ? [] : env.EnumerateDirectories(parent))
            {
                if (Path.GetFileName(folder).Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                {
                    AddHome(folder);
                    AddHome(Path.Combine(folder, "Contents", "Home"));
                }
            }
        }

        AddHome(ReadAndroidConfigPath(env, "java-sdk"));
        AddHome(env.GetEnvironmentVariable("JI_JAVA_HOME"));
        AddHome(env.GetEnvironmentVariable("JAVA_HOME"));
        if (env.IsWindows)
        {
            string? programFiles = env.GetEnvironmentVariable("ProgramFiles");
            AddHomesIn(Path.Combine(GetLocalAppData(env), "Android"), "jdk");
            AddHomesIn(JoinIfSet(programFiles, "Microsoft"), "jdk-");
            AddHomesIn(JoinIfSet(programFiles, "Android", "openjdk"), "jdk-");
            AddHomesIn(JoinIfSet(programFiles, "Eclipse Foundation"), "jdk-");
            AddHomesIn(JoinIfSet(programFiles, "AdoptOpenJDK"), "jdk-");
            AddHomesIn(JoinIfSet(programFiles, "Zulu"), "zulu-");
        }

        if (env.IsMacOS)
        {
            if (env.FileExists("/usr/libexec/java_home"))
            {
                ProbeOutcome jhOutcome = await DoctorProbeRunner.RunProbeAsync(runner, "/usr/libexec/java_home", Array.Empty<string>(), timeout, ct).ConfigureAwait(false);
                if (jhOutcome.Kind == ProbeOutcomeKind.Exited && jhOutcome.Result.ExitCode == 0)
                {
                    AddHome(FirstNonEmptyLine(jhOutcome.Result.StandardOutput, string.Empty));
                }
            }

            AddHomesIn(Path.Combine(env.HomeDirectory, "Library", "Android"), "jdk");
            AddHomesIn(Path.Combine(env.HomeDirectory, "Library", "Developer", "Xamarin", "jdk"), string.Empty);
            AddHomesIn("/Library/Java/JavaVirtualMachines", string.Empty);
            AddHomesIn(Path.Combine(env.HomeDirectory, "Library", "Java", "JavaVirtualMachines"), string.Empty);
        }

        AddIfExists(env.FindExecutableOnPath("java"));

        string? lastFailureDetail = null;
        int? highestMajorFound = null;
        bool timedOut = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            string candidate = candidates[i];
            ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, candidate, ["-version"], timeout, ct).ConfigureAwait(false);
            if (outcome.Kind == ProbeOutcomeKind.TimedOut)
            {
                timedOut = true;
                lastFailureDetail = $"Timed out running '{candidate} -version'";
                continue;
            }

            if (outcome.Kind != ProbeOutcomeKind.Exited)
            {
                continue;
            }

            string combined = string.Concat(outcome.Result.StandardError, "\n", outcome.Result.StandardOutput);
            if (outcome.Result.ExitCode != 0 || combined.Contains("Unable to locate a Java Runtime", StringComparison.OrdinalIgnoreCase))
            {
                lastFailureDetail = FirstNonEmptyLine(outcome.Result.StandardError, outcome.Result.StandardOutput);
                continue;
            }

            if (TryParseJavaMajorVersion(combined, out int major, out string? versionLine))
            {
                bool hasCompiler = env.FileExists(Path.Combine(Path.GetDirectoryName(candidate)!, javacExe));
                if (major is >= MinAndroidJdkMajor and <= MaxAndroidJdkMajor && !hasCompiler)
                {
                    lastFailureDetail = $"{candidate} is a runtime without the Java compiler";
                    continue;
                }

                if (major is >= MinAndroidJdkMajor and <= MaxAndroidJdkMajor)
                {
                    return new DoctorCheckResult("android.jdk", "android", name, DoctorCheckStatus.Pass, required, $"JDK {major} detected ({candidate})", Detail: versionLine);
                }

                highestMajorFound = highestMajorFound is null ? major : Math.Max(highestMajorFound.Value, major);
                lastFailureDetail = versionLine;
            }
        }

        string summary = timedOut
            ? AndroidJdkTimedOut
            : highestMajorFound is not null
            ? $"JDK {highestMajorFound} detected, but the Android build needs JDK {MinAndroidJdkMajor} to {MaxAndroidJdkMajor}"
            : $"No working JDK {MinAndroidJdkMajor} to {MaxAndroidJdkMajor} detected";
        return new DoctorCheckResult("android.jdk", "android", name, StatusForMissing(required), required, summary, Detail: lastFailureDetail, FixCommand: AndroidSetupFix);
    }

    private static async Task<DoctorCheckResult> ProbeAndroidAdbAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string? sdkRoot,
        bool required,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = "Android Debug Bridge (adb)";
        const string fix = AndroidSetupFix;
        string adbExe = env.IsWindows ? "adb.exe" : "adb";

        string? adbPath = env.FindExecutableOnPath("adb");
        if (adbPath is null && sdkRoot is not null)
        {
            string sdkAdb = Path.Combine(sdkRoot, "platform-tools", adbExe);
            if (env.FileExists(sdkAdb))
            {
                adbPath = sdkAdb;
            }
        }

        if (adbPath is null)
        {
            return new DoctorCheckResult("android.adb", "android", name, StatusForMissing(required), required, "adb not found on PATH or under Android SDK platform-tools", FixCommand: fix);
        }

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, adbPath, ["version"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("android.adb", "android", name, StatusForMissing(required), required, "Timed out running 'adb version'", FixCommand: fix);
        }

        if (outcome.Kind != ProbeOutcomeKind.Exited || outcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("android.adb", "android", name, StatusForMissing(required), required, "'adb version' failed", FixCommand: fix);
        }

        string? ver = FirstNonEmptyLine(outcome.Result.StandardOutput, outcome.Result.StandardError);
        return new DoctorCheckResult("android.adb", "android", name, DoctorCheckStatus.Pass, required, ver ?? $"adb available ({adbPath})", Detail: adbPath);
    }

    /// <summary>Never required: an app developer can use a phone instead of an emulator.</summary>
    private static async Task<DoctorCheckResult> ProbeAndroidAvdAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        string? sdkRoot,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = $"Android Vulkan AVD ({DefaultFastAvdName})";
        string fix = env.FileExists(Path.Combine("tools", "android-emu.sh"))
            ? "make android-emu-create"
            : "Connect a phone, or create a virtual device with hardware graphics in Android Studio's Device Manager";
        string emuExe = env.IsWindows ? "emulator.exe" : "emulator";

        string? emuPath = null;
        if (sdkRoot is not null)
        {
            string candidate = Path.Combine(sdkRoot, "emulator", emuExe);
            if (env.FileExists(candidate))
            {
                emuPath = candidate;
            }
        }

        emuPath ??= env.FindExecutableOnPath("emulator");
        if (emuPath is null)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, "Android emulator binary not found", FixCommand: fix);
        }

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, emuPath, ["-list-avds"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, "Timed out running 'emulator -list-avds'", FixCommand: fix);
        }

        if (outcome.Kind != ProbeOutcomeKind.Exited || outcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, "'emulator -list-avds' failed", FixCommand: fix);
        }

        List<string> avds = ParseAvdList(outcome.Result.StandardOutput);
        if (avds.Count == 0)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, "No Android AVDs configured", FixCommand: fix);
        }

        string avdHome = env.GetEnvironmentVariable("ANDROID_AVD_HOME") is { Length: > 0 } customHome
            ? customHome
            : Path.Combine(env.HomeDirectory, ".android", "avd");
        string preferredAbi = env.ProcessArchitecture == Architecture.Arm64 ? "arm64-v8a" : "x86_64";

        return EvaluateAvdConfigs(env, avds, avdHome, preferredAbi, name, fix);
    }

    private static DoctorCheckResult EvaluateAvdConfigs(
        IDoctorEnvironment env,
        List<string> avds,
        string avdHome,
        string preferredAbi,
        string name,
        string fix)
    {
        bool hasDefaultAvd = avds.Contains(DefaultFastAvdName, StringComparer.Ordinal);
        int softwareCount = 0;
        string? firstSoftwareMode = null;
        string? autoAvd = null;
        string? compliantAvd = null;
        string? warnAvdReason = null;

        for (int i = 0; i < avds.Count; i++)
        {
            string avd = avds[i];
            string cfgPath = Path.Combine(avdHome, avd + ".avd", "config.ini");
            string? cfgText = env.TryReadAllText(cfgPath);
            Dictionary<string, string> ini = ParseIni(cfgText);

            string gpuEnabled = GetIniValue(ini, "hw.gpu.enabled");
            string gpuMode = GetIniValue(ini, "hw.gpu.mode");
            string abi = GetIniValue(ini, "abi.type");
            string playStore = GetIniValue(ini, "PlayStore.enabled");
            int ramMb = ParseRamSizeMb(GetIniValue(ini, "hw.ramSize"));

            bool isSoftware = string.Equals(gpuEnabled, "no", StringComparison.OrdinalIgnoreCase) ||
                gpuMode.StartsWith("swiftshader", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(gpuMode, "software", StringComparison.OrdinalIgnoreCase);
            bool isHostGpu = string.Equals(gpuEnabled, "yes", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(gpuMode, "host", StringComparison.OrdinalIgnoreCase);
            bool isAutoGpu = string.Equals(gpuMode, "auto", StringComparison.OrdinalIgnoreCase);

            if (isSoftware)
            {
                softwareCount++;
                firstSoftwareMode ??= string.Equals(gpuEnabled, "no", StringComparison.OrdinalIgnoreCase)
                    ? "gpu-disabled"
                    : (string.IsNullOrEmpty(gpuMode) ? "gpu-disabled" : gpuMode);
                continue;
            }

            if (isHostGpu)
            {
                bool matchesAbi = string.IsNullOrEmpty(abi) || string.Equals(abi, preferredAbi, StringComparison.OrdinalIgnoreCase);
                bool leanImage = !string.Equals(playStore, "true", StringComparison.OrdinalIgnoreCase);
                bool enoughRam = ramMb == 0 || ramMb >= 3072;
                if (matchesAbi && leanImage && enoughRam)
                {
                    if (compliantAvd is null || string.Equals(avd, DefaultFastAvdName, StringComparison.Ordinal))
                    {
                        compliantAvd = avd;
                    }
                }
                else
                {
                    warnAvdReason ??= $"AVD '{avd}' uses hw.gpu.mode=host but has suboptimal config (abi={abi}, ram={ramMb}MB, PlayStore={playStore})";
                }
            }
            else if (isAutoGpu)
            {
                autoAvd ??= avd;
            }
        }

        if (compliantAvd is not null)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Pass, false, $"Hardware Vulkan AVD '{compliantAvd}' configured (hw.gpu.mode=host)");
        }

        if (autoAvd is not null)
        {
            return new DoctorCheckResult(
                "android.avd",
                "android",
                name,
                DoctorCheckStatus.Warn,
                false,
                $"AVD '{autoAvd}' uses hw.gpu.mode=auto; recommend hw.gpu.mode=host for Vulkan",
                FixCommand: fix);
        }

        if (warnAvdReason is not null)
        {
            return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, warnAvdReason, FixCommand: fix);
        }

        string swSummary;
        if (softwareCount == 0)
        {
            swSummary = !hasDefaultAvd
                ? $"AVD '{DefaultFastAvdName}' not found (no hardware Vulkan AVD config detected)"
                : $"AVD '{DefaultFastAvdName}' is missing a valid hardware Vulkan config (hw.gpu.enabled=yes, hw.gpu.mode=host)";
        }
        else
        {
            swSummary = !hasDefaultAvd
                ? $"AVD '{DefaultFastAvdName}' not found ({softwareCount} other AVD(s) use software GPU mode '{firstSoftwareMode ?? "unknown"}')"
                : $"AVD '{DefaultFastAvdName}' uses software GPU mode '{firstSoftwareMode ?? "unknown"}' instead of hw.gpu.mode=host";
        }

        return new DoctorCheckResult("android.avd", "android", name, DoctorCheckStatus.Warn, false, swSummary, FixCommand: fix);
    }

    private static async Task<DoctorCheckResult> ProbeRustCargoAsync(
        IProcessCommandRunner runner,
        bool required,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = "Rust Toolchain (cargo & rustc)";
        const string fix = "curl --proto '=https' --tlsv1.2 -sSf https://sh.rustup.rs | sh";

        ProbeOutcome cargo = await DoctorProbeRunner.RunProbeAsync(runner, "cargo", ["--version"], timeout, ct).ConfigureAwait(false);
        if (cargo.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("rust.cargo", "rust", name, StatusForMissing(required), required, "cargo not found on PATH", FixCommand: fix);
        }

        if (cargo.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("rust.cargo", "rust", name, StatusForMissing(required), required, "Timed out running 'cargo --version'", FixCommand: fix);
        }

        if (cargo.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("rust.cargo", "rust", name, StatusForMissing(required), required, "'cargo --version' failed", FixCommand: fix);
        }

        ProbeOutcome rustc = await DoctorProbeRunner.RunProbeAsync(runner, "rustc", ["--version"], timeout, ct).ConfigureAwait(false);
        string cargoVer = FirstNonEmptyLine(cargo.Result.StandardOutput, string.Empty) ?? "cargo";
        string? rustcVer = rustc.Kind == ProbeOutcomeKind.Exited && rustc.Result.ExitCode == 0
            ? FirstNonEmptyLine(rustc.Result.StandardOutput, string.Empty)
            : null;
        if (rustcVer is null)
        {
            return new DoctorCheckResult("rust.cargo", "rust", name, StatusForMissing(required), required, $"{cargoVer} found, but rustc is missing", FixCommand: fix);
        }

        return new DoctorCheckResult("rust.cargo", "rust", name, DoctorCheckStatus.Pass, required, $"{cargoVer} / {rustcVer}");
    }

    private static async Task<DoctorCheckResult> ProbeRustTargetsAsync(
        IProcessCommandRunner runner,
        bool required,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = "Rust Mobile Targets (rustup)";
        const string fix = "rustup target add aarch64-apple-ios aarch64-apple-ios-sim aarch64-linux-android";

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, "rustup", ["target", "list", "--installed"], timeout, ct).ConfigureAwait(false);
        if (outcome.Kind == ProbeOutcomeKind.NotFound)
        {
            return new DoctorCheckResult("rust.targets", "rust", name, StatusForMissing(required), required, "rustup not found on PATH", FixCommand: fix);
        }

        if (outcome.Kind == ProbeOutcomeKind.TimedOut)
        {
            return new DoctorCheckResult("rust.targets", "rust", name, StatusForMissing(required), required, "Timed out running 'rustup target list --installed'", FixCommand: fix);
        }

        if (outcome.Result.ExitCode != 0)
        {
            return new DoctorCheckResult("rust.targets", "rust", name, StatusForMissing(required), required, "'rustup target list --installed' failed", FixCommand: fix);
        }

        var installed = new HashSet<string>(
            outcome.Result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.Ordinal);
        var missing = new List<string>(3);
        for (int i = 0; i < RequiredRustMobileTargets.Length; i++)
        {
            if (!installed.Contains(RequiredRustMobileTargets[i]))
            {
                missing.Add(RequiredRustMobileTargets[i]);
            }
        }

        if (missing.Count == 0)
        {
            return new DoctorCheckResult("rust.targets", "rust", name, DoctorCheckStatus.Pass, required, "All mobile Rust targets installed (iOS, iOS Simulator, Android)");
        }

        return new DoctorCheckResult(
            "rust.targets",
            "rust",
            name,
            StatusForMissing(required),
            required,
            $"Missing Rust mobile target(s): {string.Join(", ", missing)}",
            FixCommand: "rustup target add " + string.Join(' ', missing));
    }

    private static async Task<DoctorCheckResult> ProbeUniffiBindgenAsync(
        IDoctorEnvironment env,
        IProcessCommandRunner runner,
        bool required,
        TimeSpan timeout,
        CancellationToken ct)
    {
        const string name = $"UniFFI C# Bindgen ({ExpectedUniffiPinnedTag})";
        const string fix = "make install-rust-tools";
        string exeName = env.IsWindows ? "uniffi-bindgen-cs.exe" : "uniffi-bindgen-cs";

        string? binPath = null;
        string? envOverride = env.GetEnvironmentVariable("RAVIA_UNIFFI_BINDGEN_CS");
        if (!string.IsNullOrWhiteSpace(envOverride) && env.FileExists(envOverride))
        {
            binPath = envOverride;
        }

        if (binPath is null)
        {
            string toolsDir = env.GetEnvironmentVariable("RAVIA_TOOLS_DIR") is { Length: > 0 } customTools
                ? customTools
                : Path.Combine(env.HomeDirectory, ".ravia", "tools");
            string pinned = Path.Combine(toolsDir, "uniffi-bindgen-cs", ExpectedUniffiPinnedTag, "bin", exeName);
            if (env.FileExists(pinned))
            {
                binPath = pinned;
            }
        }

        binPath ??= env.FindExecutableOnPath("uniffi-bindgen-cs");
        if (binPath is null)
        {
            return new DoctorCheckResult("rust.uniffi", "rust", name, StatusForMissing(required), required, "uniffi-bindgen-cs not installed", FixCommand: fix);
        }

        string? binDir = Path.GetDirectoryName(binPath);
        string? installRoot = binDir is not null ? Path.GetDirectoryName(binDir) : null;
        string? stamp = installRoot is not null ? env.TryReadAllText(Path.Combine(installRoot, ".version"))?.Trim() : null;
        if (string.Equals(stamp, ExpectedUniffiPinnedTag, StringComparison.Ordinal))
        {
            return new DoctorCheckResult("rust.uniffi", "rust", name, DoctorCheckStatus.Pass, required, $"uniffi-bindgen-cs {ExpectedUniffiPinnedTag} detected", Detail: binPath);
        }

        ProbeOutcome outcome = await DoctorProbeRunner.RunProbeAsync(runner, binPath, ["--version"], timeout, ct).ConfigureAwait(false);
        string? verOutput = outcome.Kind == ProbeOutcomeKind.Exited && outcome.Result.ExitCode == 0
            ? FirstNonEmptyLine(outcome.Result.StandardOutput, outcome.Result.StandardError)
            : null;
        if (verOutput is not null &&
            (verOutput.Contains(ExpectedUniffiSemVer, StringComparison.Ordinal) ||
             verOutput.Contains(ExpectedUniffiPinnedTag, StringComparison.Ordinal)))
        {
            return new DoctorCheckResult("rust.uniffi", "rust", name, DoctorCheckStatus.Pass, required, $"uniffi-bindgen-cs ({verOutput}) detected", Detail: binPath);
        }

        return new DoctorCheckResult(
            "rust.uniffi",
            "rust",
            name,
            DoctorCheckStatus.Warn,
            required,
            $"Found uniffi-bindgen-cs at '{binPath}' with unpinned/mismatched version ({verOutput ?? "unknown"}); expected {ExpectedUniffiPinnedTag}",
            FixCommand: fix);
    }

    internal static int ParseRamSizeMb(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }

        ReadOnlySpan<char> s = raw.AsSpan().Trim();
        int multiplier = 1;
        if (s.EndsWith("GB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024;
            s = s[..^2].Trim();
        }
        else if (s.EndsWith("G", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024;
            s = s[..^1].Trim();
        }
        else if (s.EndsWith("MB", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^2].Trim();
        }
        else if (s.EndsWith("M", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^1].Trim();
        }

        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
            ? value * multiplier
            : 0;
    }

    internal static bool TryParseJavaMajorVersion(string text, out int major, out string? versionLine)
    {
        major = 0;
        versionLine = FirstNonEmptyLine(text, string.Empty);
        int quoteStart = text.IndexOf('"');
        while (quoteStart >= 0)
        {
            int quoteEnd = text.IndexOf('"', quoteStart + 1);
            if (quoteEnd < 0)
            {
                break;
            }

            if (quoteEnd > quoteStart + 1)
            {
                string inner = text[(quoteStart + 1)..quoteEnd];
                if (TryParseLeadingVersion(inner, out Version? v) && v is not null)
                {
                    major = v.Major == 1 && v.Minor > 0 ? v.Minor : v.Major;
                    return true;
                }
            }

            quoteStart = text.IndexOf('"', quoteEnd + 1);
        }

        return false;
    }

    private static List<string> ParseAvdList(string stdout)
    {
        var avds = new List<string>();
        string[] lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith("INFO", StringComparison.Ordinal) ||
                line.StartsWith("WARNING", StringComparison.Ordinal) ||
                line.StartsWith("ERROR", StringComparison.Ordinal))
            {
                continue;
            }

            avds.Add(line);
        }

        return avds;
    }

    private static Dictionary<string, string> ParseIni(string? content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(content))
        {
            return map;
        }

        string[] lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            int eq = lines[i].IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = lines[i][..eq].Trim();
            string val = lines[i][(eq + 1)..].Trim();
            if (key.Length > 0)
            {
                map[key] = val;
            }
        }

        return map;
    }

    private static string GetIniValue(Dictionary<string, string> ini, string key) =>
        ini.TryGetValue(key, out string? value) ? value : string.Empty;

    private static string? PickHighestVersionDirectory(IReadOnlyList<string> dirs)
    {
        string? best = null;
        Version? bestVer = null;
        for (int i = 0; i < dirs.Count; i++)
        {
            string name = Path.GetFileName(dirs[i]);
            if (TryParseLeadingVersion(name, out Version? v) && v is not null)
            {
                if (bestVer is null || v > bestVer)
                {
                    bestVer = v;
                    best = dirs[i];
                }
            }
            else if (best is null)
            {
                best = dirs[i];
            }
        }

        return best;
    }
}
