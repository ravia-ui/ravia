using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneEW2DoctorTests
{
    // ── Must-Fail #1: Offline Healthy Environment & Valid JSON Schema ─────────────────────────────

    [Fact]
    public async Task DoctorCommand_OfflineHealthyEnvironment_ReturnsZeroAndValidJsonSchema()
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        var runner = CreateHealthyMacOsRunner(env);

        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int exitCode = await RaviaCliApp.RunAsync(
            ["doctor", "--json"],
            stdout,
            stderr,
            mcpInput: null,
            mcpOutput: null,
            runner: runner,
            doctorEnvironment: env,
            rasterizerFactory: null);

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());

        string json = stdout.ToString();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
        Assert.Equal("macOS", root.GetProperty("hostOs").GetString());
        Assert.Equal("Arm64", root.GetProperty("hostArchitecture").GetString());
        Assert.Equal("all", root.GetProperty("target").GetString());
        Assert.False(root.GetProperty("strict").GetBoolean());
        // Must serialize DoctorCheckStatus as lowercase string enum (never numeric 0..3)
        Assert.Equal(JsonValueKind.String, root.GetProperty("overallStatus").ValueKind);
        Assert.Equal("pass", root.GetProperty("overallStatus").GetString());
        Assert.Equal(0, root.GetProperty("exitCode").GetInt32());

        JsonElement checks = root.GetProperty("checks");
        Assert.Equal(JsonValueKind.Array, checks.ValueKind);

        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement check in checks.EnumerateArray())
        {
            string id = check.GetProperty("id").GetString()!;
            JsonElement statusEl = check.GetProperty("status");
            Assert.Equal(JsonValueKind.String, statusEl.ValueKind);
            statuses[id] = statusEl.GetString()!;
        }

        string[] expectedIds =
        [
            "dotnet.sdk", "dotnet.workloads",
            "apple.xcode", "macos.packaging", "ios.simulators", "ios.iproxy",
            "android.sdk", "android.ndk", "android.jdk", "android.adb", "android.avd",
            "rust.cargo", "rust.targets", "rust.uniffi",
        ];
        foreach (string id in expectedIds)
        {
            Assert.True(statuses.ContainsKey(id), $"Missing expected doctor check '{id}'.");
            Assert.Equal("pass", statuses[id]);
        }

        // Also verify human-readable report output
        var humanOut = new StringWriter();
        var humanErr = new StringWriter();
        int humanExit = await RaviaCliApp.RunAsync(
            ["doctor"],
            humanOut,
            humanErr,
            null,
            null,
            runner,
            env,
            null);
        Assert.Equal(0, humanExit);
        Assert.Contains("[PASS]", humanOut.ToString(), StringComparison.Ordinal);
        Assert.Contains("0 failed", humanOut.ToString(), StringComparison.Ordinal);
    }

    // ── Must-Fail #2: Missing Tools, Software GPU AVD, Target Scoping, Timeouts & Ctrl+C ──────────

    [Fact]
    public async Task DoctorCommand_MissingToolsSoftwareGpuAvdTargetScopingAndCtrlC_EmitsFixCommandsAndExitCodes()
    {
        // 1. Missing .NET 11 SDK exits 1
        {
            var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
            var runner = new DelegateProcessRunner((file, args, _) =>
            {
                if (file == "dotnet" && args.Count > 0 && args[0] == "--list-sdks")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "10.0.100 [/usr/local/share/dotnet/sdk]\n", ""));
                }

                throw new Win32Exception("not found");
            });

            (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--json"], env, runner);
            using (doc)
            {
                Assert.Equal(1, code);
                JsonElement sdk = FindCheck(doc, "dotnet.sdk");
                Assert.Equal("fail", sdk.GetProperty("status").GetString());
                Assert.Contains("dot.net/download", sdk.GetProperty("fixCommand").GetString(), StringComparison.OrdinalIgnoreCase);
            }
        }

        // 2. Localized workload headers + post-table notice mentioning maui-mobile must NOT cause false positive
        //    CommandLineTools-only xcode-select must discover /Applications/Xcode-27.2.0.app for FixCommand
        //    macOS /usr/bin/java stub exiting non-zero must NOT pass falsely
        //    Software-GPU AVD (swiftshader_indirect) emits make android-emu-create
        {
            var env = FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            env.Directories.Add("/Applications");
            env.SubDirectories["/Applications"] = ["/Applications/Xcode-26.4.app", "/Applications/Xcode-27.2.0.app"];
            env.Files.Add("/usr/bin/java");
            env.PathExecutables["java"] = "/usr/bin/java";
            env.Directories.Add("/Users/dev/Library/Android/sdk");
            env.Directories.Add("/Users/dev/Library/Android/sdk/platform-tools");
            env.Directories.Add("/Users/dev/Library/Android/sdk/emulator");
            env.Files.Add("/Users/dev/Library/Android/sdk/emulator/emulator");
            env.FileContents["/Users/dev/.android/avd/Pixel_Slow.avd/config.ini"] =
                "hw.gpu.enabled=yes\nhw.gpu.mode=swiftshader_indirect\nhw.ramSize=2048M\nabi.type=arm64-v8a\nPlayStore.enabled=true\n";

            var runner = new DelegateProcessRunner((file, args, _) =>
            {
                if (file == "dotnet" && args[0] == "--list-sdks")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "11.0.100 [/usr/local/share/dotnet/sdk]\n", ""));
                }

                if (file == "dotnet" && args[0] == "--version")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "11.0.100\n", ""));
                }

                if (file == "dotnet" && args[0] == "workload")
                {
                    // Localized banner + blank table + post-table advisory mentioning maui-mobile
                    const string localized =
                        "ID de carga de trabajo instalada   Versión de manifiesto\n" +
                        "---------------------------------------------------------\n" +
                        "\n" +
                        "Ejecute 'dotnet workload install maui-mobile' para instalar cargas de trabajo.\n";
                    return Task.FromResult(new ProcessCommandResult(0, localized, ""));
                }

                if (file == "xcode-select")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "/Library/Developer/CommandLineTools\n", ""));
                }

                if (file == "/usr/bin/java")
                {
                    return Task.FromResult(new ProcessCommandResult(
                        1,
                        "",
                        "The operation couldn't be completed. Unable to locate a Java Runtime.\n"));
                }

                if (file.EndsWith("emulator", StringComparison.Ordinal))
                {
                    return Task.FromResult(new ProcessCommandResult(0, "Pixel_Slow\n", ""));
                }

                throw new Win32Exception("missing");
            });

            // Under --target desktop, missing mobile/Rust tools MUST exit 0 (not fail!)
            (int desktopCode, JsonDocument desktopDoc) = await RunDoctorJsonAsync(["doctor", "--target", "desktop", "--json"], env, runner);
            using (desktopDoc)
            {
                Assert.Equal(0, desktopCode);
                Assert.Equal("pass", FindCheck(desktopDoc, "dotnet.sdk").GetProperty("status").GetString());
                Assert.Equal("warn", FindCheck(desktopDoc, "dotnet.workloads").GetProperty("status").GetString());
                JsonElement xcode = FindCheck(desktopDoc, "apple.xcode");
                Assert.Equal("warn", xcode.GetProperty("status").GetString());
                Assert.Equal(
                    "sudo xcode-select -s /Applications/Xcode-27.2.0.app/Contents/Developer",
                    xcode.GetProperty("fixCommand").GetString());
                Assert.Equal("warn", FindCheck(desktopDoc, "android.jdk").GetProperty("status").GetString());
                JsonElement avd = FindCheck(desktopDoc, "android.avd");
                Assert.Equal("warn", avd.GetProperty("status").GetString());
                Assert.Equal("make android-emu-create", avd.GetProperty("fixCommand").GetString());
            }

            // Under --strict, warnings exit 1
            (int strictCode, JsonDocument strictDoc) = await RunDoctorJsonAsync(["doctor", "--strict", "--json"], env, runner);
            using (strictDoc)
            {
                Assert.Equal(1, strictCode);
            }

            // Under --target android, software GPU AVD + missing JDK/NDK/adb/workload exit 1
            (int androidCode, JsonDocument androidDoc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, runner);
            using (androidDoc)
            {
                Assert.Equal(1, androidCode);
                Assert.Equal("fail", FindCheck(androidDoc, "android.avd").GetProperty("status").GetString());
                Assert.Equal("fail", FindCheck(androidDoc, "android.jdk").GetProperty("status").GetString());
                Assert.Equal("fail", FindCheck(androidDoc, "dotnet.workloads").GetProperty("status").GetString());
            }

            // Under --target rust, missing Rust tools exit 1
            (int rustCode, JsonDocument rustDoc) = await RunDoctorJsonAsync(["doctor", "--target", "rust", "--json"], env, runner);
            using (rustDoc)
            {
                Assert.Equal(1, rustCode);
                Assert.Equal("fail", FindCheck(rustDoc, "rust.cargo").GetProperty("status").GetString());
                Assert.Equal("fail", FindCheck(rustDoc, "rust.targets").GetProperty("status").GetString());
                Assert.Equal("fail", FindCheck(rustDoc, "rust.uniffi").GetProperty("status").GetString());
            }

            // hw.gpu.mode=auto emits Warn + make android-emu-create
            env.FileContents["/Users/dev/.android/avd/Pixel_Slow.avd/config.ini"] =
                "hw.gpu.enabled=yes\nhw.gpu.mode=auto\nhw.ramSize=4G\nabi.type=arm64-v8a\nPlayStore.enabled=false\n";
            (_, JsonDocument autoDoc) = await RunDoctorJsonAsync(["doctor", "--target", "all", "--json"], env, runner);
            using (autoDoc)
            {
                JsonElement avd = FindCheck(autoDoc, "android.avd");
                Assert.Equal("warn", avd.GetProperty("status").GetString());
                Assert.Contains("hw.gpu.mode=auto", avd.GetProperty("summary").GetString(), StringComparison.Ordinal);
                Assert.Equal("make android-emu-create", avd.GetProperty("fixCommand").GetString());
            }
        }

        // 3. Non-macOS host target scoping: all|desktop|android|rust -> Skipped; ios|macos -> Fail (exit 1)
        {
            var linuxEnv = FakeDoctorEnvironment.CreateLinuxX64WithDotNet11();
            var runner = new DelegateProcessRunner((file, args, _) =>
            {
                if (file == "dotnet" && args[0] == "--list-sdks")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "11.0.100 [/usr/share/dotnet/sdk]\n", ""));
                }

                if (file == "dotnet" && args[0] == "--version")
                {
                    return Task.FromResult(new ProcessCommandResult(0, "11.0.100\n", ""));
                }

                throw new Win32Exception("not found");
            });

            foreach (string nonAppleTarget in new[] { "all", "desktop", "android", "rust" })
            {
                (_, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", nonAppleTarget, "--json"], linuxEnv, runner);
                using (doc)
                {
                    Assert.Equal("skipped", FindCheck(doc, "apple.xcode").GetProperty("status").GetString());
                    Assert.Equal("skipped", FindCheck(doc, "ios.simulators").GetProperty("status").GetString());
                }
            }

            (int iosCode, JsonDocument iosDoc) = await RunDoctorJsonAsync(["doctor", "--target", "ios", "--json"], linuxEnv, runner);
            using (iosDoc)
            {
                Assert.Equal(1, iosCode);
                JsonElement xcode = FindCheck(iosDoc, "apple.xcode");
                Assert.Equal("fail", xcode.GetProperty("status").GetString());
                Assert.True(xcode.GetProperty("required").GetBoolean());
                Assert.Contains("macOS host required for target 'ios'", xcode.GetProperty("summary").GetString(), StringComparison.Ordinal);
            }

            (int macCode, JsonDocument macDoc) = await RunDoctorJsonAsync(["doctor", "--target", "macos", "--json"], linuxEnv, runner);
            using (macDoc)
            {
                Assert.Equal(1, macCode);
                JsonElement pkg = FindCheck(macDoc, "macos.packaging");
                Assert.Equal("fail", pkg.GetProperty("status").GetString());
                Assert.Contains("macOS host required for target 'macos'", pkg.GetProperty("summary").GetString(), StringComparison.Ordinal);
            }
        }

        // 4. Hung probe times out cleanly under --timeout 1
        {
            var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
            var healthy = CreateHealthyMacOsRunner(env);
            var hangingRunner = new DelegateProcessRunner(async (file, args, ct) =>
            {
                if (file == "xcrun")
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }

                return await healthy.RunAsync(file, args, ct);
            });

            (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--timeout", "1", "--json"], env, hangingRunner);
            using (doc)
            {
                Assert.Equal(0, code);
                JsonElement sim = FindCheck(doc, "ios.simulators");
                Assert.Equal("warn", sim.GetProperty("status").GetString());
                Assert.Contains("Timed out", sim.GetProperty("summary").GetString(), StringComparison.OrdinalIgnoreCase);
            }
        }

        // 5. Outer Ctrl+C cancellation MUST propagate OperationCanceledException (not fake TimedOut!)
        {
            var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
            using var cts = new CancellationTokenSource();
            var runner = new DelegateProcessRunner(async (_, _, ct) =>
            {
                cts.Cancel();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new ProcessCommandResult(0, "", "");
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await DoctorCommand.RunAsync(
                    ["--json"],
                    new StringWriter(),
                    new StringWriter(),
                    runner,
                    env,
                    cts.Token));
        }
    }

    [Fact]
    public async Task DoctorCommand_GlobalJsonPinUnpinnedUniffiRamUnitsAndBadArgs_HandledCleanly()
    {
        // global.json pinning older .NET + unpinned uniffi-bindgen-cs on PATH
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        env.EnvVars.Remove("RAVIA_UNIFFI_BINDGEN_CS");
        env.Files.Remove("/Users/dev/.ravia/tools/uniffi-bindgen-cs/v0.12.1+v0.32.2/bin/uniffi-bindgen-cs");
        env.Files.Add("/usr/local/bin/uniffi-bindgen-cs");
        env.PathExecutables["uniffi-bindgen-cs"] = "/usr/local/bin/uniffi-bindgen-cs";

        var baseRunner = CreateHealthyMacOsRunner(env);
        var runner = new DelegateProcessRunner((file, args, ct) =>
        {
            if (file == "dotnet" && args[0] == "--version")
            {
                return Task.FromResult(new ProcessCommandResult(0, "10.0.100\n", ""));
            }

            if (file == "/usr/local/bin/uniffi-bindgen-cs")
            {
                return Task.FromResult(new ProcessCommandResult(0, "uniffi-bindgen-cs 0.9.0\n", ""));
            }

            return baseRunner.RunAsync(file, args, ct);
        });

        (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--json"], env, runner);
        using (doc)
        {
            Assert.Equal(0, code);
            Assert.Equal("warn", FindCheck(doc, "dotnet.sdk").GetProperty("status").GetString());
            Assert.Contains("global.json", FindCheck(doc, "dotnet.sdk").GetProperty("summary").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("warn", FindCheck(doc, "rust.uniffi").GetProperty("status").GetString());
        }

        // RAM unit parser
        Assert.Equal(4096, DoctorProbes.ParseRamSizeMb("4096"));
        Assert.Equal(4096, DoctorProbes.ParseRamSizeMb("4096M"));
        Assert.Equal(4096, DoctorProbes.ParseRamSizeMb("4096MB"));
        Assert.Equal(4096, DoctorProbes.ParseRamSizeMb("4G"));
        Assert.Equal(4096, DoctorProbes.ParseRamSizeMb("4GB"));
        Assert.Equal(0, DoctorProbes.ParseRamSizeMb("invalid"));

        // CRLF workload list output must parse installed workloads cleanly (never terminate on \r\n empty line)
        const string crlfWorkloads =
            "Installed Workload Id      Manifest Version      Installation Source\r\n" +
            "--------------------------------------------------------------------\r\n" +
            "maui-mobile                11.0.100/11.0.100     SDK 11.0.100\r\n" +
            "android                    35.0.0/11.0.100       SDK 11.0.100\r\n" +
            "\r\n" +
            "Use `dotnet workload search` to find additional workloads.\r\n";
        HashSet<string> parsedCrlf = DoctorProbes.ParseInstalledWorkloads(crlfWorkloads);
        Assert.Contains("maui-mobile", parsedCrlf);
        Assert.Contains("android", parsedCrlf);

        // TryParseJavaMajorVersion must skip empty "" quotes (e.g. JAVA_TOOL_OPTIONS) before version string
        Assert.True(DoctorProbes.TryParseJavaMajorVersion(
            "Picked up JAVA_TOOL_OPTIONS: \"\"\nopenjdk version \"21.0.5\" 2024-10-15\n",
            out int javaMajor,
            out _));
        Assert.Equal(21, javaMajor);

        // AVD with hw.gpu.enabled=no + hw.gpu.mode=host must report gpu-disabled (not 'host'),
        // and missing config.ini must not emit "0 other AVD(s)"
        var avdEnv = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        avdEnv.FileContents["/Users/dev/.android/avd/Ravia_Fast_API35.avd/config.ini"] =
            "hw.gpu.enabled=no\nhw.gpu.mode=host\nhw.ramSize=4096\nabi.type=arm64-v8a\n";
        (_, JsonDocument gpuDisabledDoc) = await RunDoctorJsonAsync(["doctor", "--json"], avdEnv, CreateHealthyMacOsRunner(avdEnv));
        using (gpuDisabledDoc)
        {
            string summary = FindCheck(gpuDisabledDoc, "android.avd").GetProperty("summary").GetString()!;
            Assert.Contains("gpu-disabled", summary, StringComparison.Ordinal);
        }

        avdEnv.FileContents.Remove("/Users/dev/.android/avd/Ravia_Fast_API35.avd/config.ini");
        (_, JsonDocument missingCfgDoc) = await RunDoctorJsonAsync(["doctor", "--json"], avdEnv, CreateHealthyMacOsRunner(avdEnv));
        using (missingCfgDoc)
        {
            string summary = FindCheck(missingCfgDoc, "android.avd").GetProperty("summary").GetString()!;
            Assert.DoesNotContain("0 other AVD", summary, StringComparison.Ordinal);
        }

        // Help & invalid CLI args
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["doctor", "--help"], stdout, stderr));
        Assert.Contains("Usage: ravia doctor", stdout.ToString(), StringComparison.Ordinal);

        Assert.Equal(2, await RaviaCliApp.RunAsync(["doctor", "--target", "bogus"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["doctor", "--timeout", "999"], new StringWriter(), stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["doctor", "--unknown-flag"], new StringWriter(), stderr));
    }

    private static async Task<(int ExitCode, JsonDocument Document)> RunDoctorJsonAsync(
        IReadOnlyList<string> args,
        IDoctorEnvironment env,
        IProcessCommandRunner runner)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exitCode = await RaviaCliApp.RunAsync(args, stdout, stderr, null, null, runner, env, null);
        return (exitCode, JsonDocument.Parse(stdout.ToString()));
    }

    private static JsonElement FindCheck(JsonDocument doc, string id)
    {
        foreach (JsonElement el in doc.RootElement.GetProperty("checks").EnumerateArray())
        {
            if (string.Equals(el.GetProperty("id").GetString(), id, StringComparison.Ordinal))
            {
                return el;
            }
        }

        throw new Xunit.Sdk.XunitException($"Check '{id}' not found in DoctorReport JSON.");
    }

    private static IProcessCommandRunner CreateHealthyMacOsRunner(FakeDoctorEnvironment env) =>
        new DelegateProcessRunner((file, args, _) =>
        {
            if (file == "dotnet" && args.Count > 0 && args[0] == "--list-sdks")
            {
                return Task.FromResult(new ProcessCommandResult(0, "10.0.100 [/usr/local/share/dotnet/sdk]\n11.0.100 [/usr/local/share/dotnet/sdk]\n", ""));
            }

            if (file == "dotnet" && args.Count > 0 && args[0] == "--version")
            {
                return Task.FromResult(new ProcessCommandResult(0, "11.0.100\n", ""));
            }

            if (file == "dotnet" && args.Count > 0 && args[0] == "workload")
            {
                const string wl =
                    "Installed Workload Id      Manifest Version      Installation Source\n" +
                    "--------------------------------------------------------------------\n" +
                    "maui-mobile                11.0.100/11.0.100     SDK 11.0.100\n\n" +
                    "Use `dotnet workload search` to find additional workloads.\n";
                return Task.FromResult(new ProcessCommandResult(0, wl, ""));
            }

            if (file == "xcode-select")
            {
                return Task.FromResult(new ProcessCommandResult(0, "/Applications/Xcode-27.2.0.app/Contents/Developer\n", ""));
            }

            if (file == "xcodebuild")
            {
                return Task.FromResult(new ProcessCommandResult(0, "Xcode 27.2\nBuild version 27C100\n", ""));
            }

            if (file == "xcrun")
            {
                const string simJson = """
                    {
                      "runtimes": [
                        { "name": "iOS 27.2", "identifier": "com.apple.CoreSimulator.SimRuntime.iOS-27-2", "isAvailable": true },
                        { "name": "watchOS 12.0", "identifier": "com.apple.CoreSimulator.SimRuntime.watchOS-12-0", "isAvailable": true }
                      ]
                    }
                    """;
                return Task.FromResult(new ProcessCommandResult(0, simJson, ""));
            }

            if (file.EndsWith("iproxy", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessCommandResult(0, "iproxy 2.0.2\n", ""));
            }

            if (file == "/usr/libexec/java_home")
            {
                return Task.FromResult(new ProcessCommandResult(0, "/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home\n", ""));
            }

            if (file.EndsWith("/bin/java", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessCommandResult(0, "", "openjdk version \"21.0.5\" 2024-10-15 LTS\n"));
            }

            if (file.EndsWith("adb", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessCommandResult(0, "Android Debug Bridge version 1.0.41\n", ""));
            }

            if (file.EndsWith("emulator", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessCommandResult(0, "Ravia_Fast_API35\n", ""));
            }

            if (file == "cargo")
            {
                return Task.FromResult(new ProcessCommandResult(0, "cargo 1.88.0 (abc123 2026-01-01)\n", ""));
            }

            if (file == "rustc")
            {
                return Task.FromResult(new ProcessCommandResult(0, "rustc 1.88.0 (abc123 2026-01-01)\n", ""));
            }

            if (file == "rustup")
            {
                return Task.FromResult(new ProcessCommandResult(
                    0,
                    "aarch64-apple-darwin\naarch64-apple-ios\naarch64-apple-ios-sim\naarch64-linux-android\n",
                    ""));
            }

            if (file.Contains("uniffi-bindgen-cs", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessCommandResult(0, "uniffi-bindgen-cs 0.12.1\n", ""));
            }

            throw new Win32Exception($"Unexpected probe command: {file}");
        });

    internal sealed class FakeDoctorEnvironment : IDoctorEnvironment
    {
        public bool IsMacOS { get; set; }
        public bool IsLinux { get; set; }
        public bool IsWindows { get; set; }
        public string OsDisplayName { get; set; } = "macOS";
        public Architecture ProcessArchitecture { get; set; } = Architecture.Arm64;
        public string HomeDirectory { get; set; } = "/Users/dev";
        public Dictionary<string, string> EnvVars { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Directories { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, IReadOnlyList<string>> SubDirectories { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> FileContents { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> PathExecutables { get; } = new(StringComparer.Ordinal);

        public string? GetEnvironmentVariable(string name) =>
            EnvVars.TryGetValue(name, out string? v) ? v : null;

        public bool FileExists(string path) => Files.Contains(path);
        public bool DirectoryExists(string path) => Directories.Contains(path);

        public IReadOnlyList<string> EnumerateDirectories(string path) =>
            SubDirectories.TryGetValue(path, out IReadOnlyList<string>? list) ? list : Array.Empty<string>();

        public string? TryReadAllText(string path) =>
            FileContents.TryGetValue(path, out string? text) ? text : null;

        public string? FindExecutableOnPath(string toolName) =>
            PathExecutables.TryGetValue(toolName, out string? p) ? p : null;

        public static FakeDoctorEnvironment CreateMinimalMacOsArm64() => new()
        {
            IsMacOS = true,
            OsDisplayName = "macOS",
            ProcessArchitecture = Architecture.Arm64,
            HomeDirectory = "/Users/dev",
        };

        public static FakeDoctorEnvironment CreateLinuxX64WithDotNet11() => new()
        {
            IsLinux = true,
            OsDisplayName = "Linux",
            ProcessArchitecture = Architecture.X64,
            HomeDirectory = "/home/ci",
        };

        public static FakeDoctorEnvironment CreateHealthyMacOsArm64()
        {
            var e = CreateMinimalMacOsArm64();
            foreach (string tool in new[] { "codesign", "otool", "install_name_tool", "hdiutil", "pkgbuild", "xcrun" })
            {
                e.PathExecutables[tool] = "/usr/bin/" + tool;
                e.Files.Add("/usr/bin/" + tool);
            }

            e.PathExecutables["iproxy"] = "/opt/homebrew/bin/iproxy";
            e.Files.Add("/opt/homebrew/bin/iproxy");

            string sdk = "/Users/dev/Library/Android/sdk";
            e.Directories.Add(sdk);
            e.Directories.Add(sdk + "/platform-tools");
            e.Directories.Add(sdk + "/emulator");
            e.Directories.Add(sdk + "/ndk");
            string ndk = sdk + "/ndk/27.2.12479018";
            e.Directories.Add(ndk);
            e.SubDirectories[sdk + "/ndk"] = [ndk];
            string prebuilt = ndk + "/toolchains/llvm/prebuilt";
            e.Directories.Add(prebuilt);
            e.Directories.Add(prebuilt + "/darwin-arm64");
            e.Directories.Add(prebuilt + "/darwin-arm64/bin");
            e.SubDirectories[prebuilt] = [prebuilt + "/darwin-arm64"];

            e.Files.Add("/usr/libexec/java_home");
            e.Files.Add("/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home/bin/java");
            e.Files.Add(sdk + "/platform-tools/adb");
            e.Files.Add(sdk + "/emulator/emulator");
            e.FileContents["/Users/dev/.android/avd/Ravia_Fast_API35.avd/config.ini"] =
                "hw.gpu.enabled=yes\nhw.gpu.mode=host\nhw.ramSize=4G\nabi.type=arm64-v8a\nPlayStore.enabled=false\n";

            string uniffiBin = "/Users/dev/.ravia/tools/uniffi-bindgen-cs/v0.12.1+v0.32.2/bin/uniffi-bindgen-cs";
            e.EnvVars["RAVIA_UNIFFI_BINDGEN_CS"] = uniffiBin;
            e.Files.Add(uniffiBin);
            e.FileContents["/Users/dev/.ravia/tools/uniffi-bindgen-cs/v0.12.1+v0.32.2/.version"] = "v0.12.1+v0.32.2\n";
            return e;
        }
    }

    internal sealed class DelegateProcessRunner(
        Func<string, IReadOnlyList<string>, CancellationToken, Task<ProcessCommandResult>> handler) : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken ct = default) => handler(fileName, arguments, ct);
    }
}
