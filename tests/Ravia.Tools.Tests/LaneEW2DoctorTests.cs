using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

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
        //    Software-GPU AVD (swiftshader_indirect) warns; the make target is offered only inside this repository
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
                Assert.Contains("Device Manager", avd.GetProperty("fixCommand").GetString(), StringComparison.Ordinal);
            }

            // Under --strict, warnings exit 1
            (int strictCode, JsonDocument strictDoc) = await RunDoctorJsonAsync(["doctor", "--strict", "--json"], env, runner);
            using (strictDoc)
            {
                Assert.Equal(1, strictCode);
            }

            // Under --target android, a missing JDK/adb/workload exits 1; an emulator is optional because a phone works too
            (int androidCode, JsonDocument androidDoc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, runner);
            using (androidDoc)
            {
                Assert.Equal(1, androidCode);
                Assert.Equal("warn", FindCheck(androidDoc, "android.avd").GetProperty("status").GetString());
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

            env.Files.Add(Path.Combine("tools", "android-emu.sh"));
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

    // ── What an app developer needs (not what this repository needs) ──────────────────────────────

    [Fact]
    public async Task DoctorCommand_TargetAndroid_NeedsNeitherNdkNorEmulatorUnlessRustIsBuilt()
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        const string sdk = "/Users/dev/Library/Android/sdk";
        env.SubDirectories.Remove(sdk + "/ndk");
        env.Files.Remove(sdk + "/emulator/emulator");
        IProcessCommandRunner runner = CreateHealthyMacOsRunner(env);

        (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, runner);
        using (doc)
        {
            Assert.Equal(0, code);
            Assert.Equal("skipped", FindCheck(doc, "android.ndk").GetProperty("status").GetString());
            Assert.Equal("skipped", FindCheck(doc, "rust.cargo").GetProperty("status").GetString());
            Assert.Equal("warn", FindCheck(doc, "android.avd").GetProperty("status").GetString());
        }

        (int sourceCode, JsonDocument sourceDoc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--native-mode", "source", "--json"], env, runner);
        using (sourceDoc)
        {
            Assert.Equal(1, sourceCode);
            Assert.Equal("fail", FindCheck(sourceDoc, "android.ndk").GetProperty("status").GetString());
        }

        (_, JsonDocument rustDoc) = await RunDoctorJsonAsync(["doctor", "--target", "rust", "--json"], env, runner);
        using (rustDoc)
        {
            Assert.Equal("warn", FindCheck(rustDoc, "android.ndk").GetProperty("status").GetString());
        }
    }

    [Theory]
    [InlineData(17, true, false)]
    [InlineData(21, true, true)]
    [InlineData(25, true, true)]
    [InlineData(26, true, false)]
    [InlineData(21, false, false)] // A runtime without javac cannot build an app.
    public async Task DoctorCommand_AndroidJdk_AcceptsWhatTheAndroidBuildAccepts(int major, bool hasCompiler, bool expected)
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        if (!hasCompiler)
        {
            env.Files.Remove("/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home/bin/javac");
        }

        // The build does not search inside Android Studio, so this JDK must not count.
        env.Files.Add("/Applications/Android Studio.app/Contents/jbr/Contents/Home/bin/java");
        env.Files.Add("/Applications/Android Studio.app/Contents/jbr/Contents/Home/bin/javac");
        IProcessCommandRunner healthy = CreateHealthyMacOsRunner(env);
        var runner = new DelegateProcessRunner((file, args, ct) => file.EndsWith("/bin/java", StringComparison.Ordinal)
            ? Task.FromResult(new ProcessCommandResult(0, "", $"openjdk version \"{(file.Contains("Studio", StringComparison.Ordinal) ? 21 : major)}.0.1\" 2026-01-01\n"))
            : healthy.RunAsync(file, args, ct));

        (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, runner);
        using (doc)
        {
            Assert.Equal(expected ? 0 : 1, code);
            JsonElement jdk = FindCheck(doc, "android.jdk");
            Assert.Equal(expected ? "pass" : "fail", jdk.GetProperty("status").GetString());
            if (!expected)
            {
                Assert.Equal("ravia setup --target android", jdk.GetProperty("fixCommand").GetString());
            }
        }
    }

    [Theory]
    [InlineData("android-37.0", true)]
    [InlineData("android-37", true)]
    [InlineData("android-36", false)]
    [InlineData("android-370", false)]
    public async Task DoctorCommand_AndroidSdk_NeedsThePlatformOfTheInstalledWorkload(string platform, bool expected)
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        const string manifests = "/usr/local/share/dotnet/sdk-manifests";
        env.SubDirectories[manifests] = [manifests + "/10.0.100", manifests + "/11.0.100", manifests + "/12.0.100-preview.1"];
        env.SubDirectories[manifests + "/11.0.100/microsoft.net.sdk.android"] = [manifests + "/11.0.100/microsoft.net.sdk.android/37.2.65"];
        env.SubDirectories[manifests + "/12.0.100-preview.1/microsoft.net.sdk.android"] = [manifests + "/12.0.100-preview.1/microsoft.net.sdk.android/38.0.1"];
        const string sdk = "/Users/dev/Library/Android/sdk";
        env.SubDirectories[sdk + "/platforms"] = [sdk + "/platforms/" + platform];

        (_, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, CreateHealthyMacOsRunner(env));
        using (doc)
        {
            JsonElement check = FindCheck(doc, "android.sdk");
            Assert.Equal(expected ? "pass" : "fail", check.GetProperty("status").GetString());
            if (!expected)
            {
                Assert.Contains("platforms/android-37", check.GetProperty("summary").GetString(), StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("27.2", "ios", "pass", null)]
    [InlineData("27.2.1", "ios", "pass", null)] // Only major.minor counts, as in the iOS SDK.
    [InlineData("26.4", "ios", "fail", "Install Xcode 27.2")]
    [InlineData("28.0", "ios", "fail", "dotnet workload update")]
    [InlineData("26.4", "all", "warn", "Install Xcode 27.2")]
    [InlineData("26.4", "macos", "pass", null)] // Desktop apps do not use the iOS workload.
    public async Task DoctorCommand_Xcode_IsComparedWithTheInstalledIosWorkload(string xcode, string target, string expected, string? fix)
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        const string packs = "/usr/local/share/dotnet/packs";
        env.SubDirectories[packs] = [packs + "/Microsoft.iOS.Sdk", packs + "/Microsoft.iOS.Sdk.net11.0_27.2", packs + "/Microsoft.iOS.Sdk.net9.0_28.5", packs + "/Microsoft.iOS.Sdk.net12.0_28.5"];
        IProcessCommandRunner healthy = CreateHealthyMacOsRunner(env);
        var runner = new DelegateProcessRunner((file, args, ct) => file == "xcodebuild"
            ? Task.FromResult(new ProcessCommandResult(0, $"Xcode {xcode}\nBuild version 1\n", ""))
            : healthy.RunAsync(file, args, ct));

        (_, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", target, "--json"], env, runner);
        using (doc)
        {
            JsonElement check = FindCheck(doc, "apple.xcode");
            Assert.Equal(expected, check.GetProperty("status").GetString());
            if (fix is not null)
            {
                Assert.StartsWith(fix, check.GetProperty("fixCommand").GetString(), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task DoctorCommand_TargetWeb_ChecksOnlyTheSdkAndTheWebAssemblyWorkload()
    {
        var env = FakeDoctorEnvironment.CreateHealthyMacOsArm64();
        (int code, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", "web", "--json"], env, CreateHealthyMacOsRunner(env));
        using (doc)
        {
            Assert.Equal(1, code);
            JsonElement workload = FindCheck(doc, "dotnet.workloads");
            Assert.Equal("fail", workload.GetProperty("status").GetString());
            Assert.Equal("ravia setup --target web", workload.GetProperty("fixCommand").GetString());
            Assert.All(
                doc.RootElement.GetProperty("checks").EnumerateArray().Where(static c => !c.GetProperty("id").GetString()!.StartsWith("dotnet.", StringComparison.Ordinal)),
                static c => Assert.Equal("skipped", c.GetProperty("status").GetString()));
        }
    }

    [Fact]
    public void ResolveAndroidSdkRoot_UsesTheOrderOfTheBuild()
    {
        const string standard = "/Users/dev/Library/Android/sdk";
        var env = FakeDoctorEnvironment.CreateMinimalMacOsArm64();
        void Add(string sdk)
        {
            env.Directories.Add(sdk);
            env.Files.Add(sdk + "/platform-tools/adb");
        }

        Assert.Null(DoctorProbes.ResolveAndroidSdkRoot(env));
        env.EnvVars["ANDROID_SDK_ROOT"] = "/from-sdk-root";
        Add("/from-sdk-root");
        Assert.Equal("/from-sdk-root", DoctorProbes.ResolveAndroidSdkRoot(env));
        env.FileContents["/Users/dev/.config/xbuild/monodroid-config.xml"] = "<monodroid><android-sdk path=\"/from-config\" /></monodroid>";
        Add("/from-config");
        Assert.Equal("/from-config", DoctorProbes.ResolveAndroidSdkRoot(env));

        // Ravia.App.props selects the standard folder, but only while ANDROID_HOME is empty.
        Add(standard);
        Assert.Equal(standard, DoctorProbes.ResolveAndroidSdkRoot(env));
        env.EnvVars["ANDROID_HOME"] = "/from-home";
        Add("/from-home");
        Assert.Equal("/from-config", DoctorProbes.ResolveAndroidSdkRoot(env));
        env.FileContents["/Users/dev/.config/xbuild/monodroid-config.xml"] = "not xml";
        Assert.Equal("/from-home", DoctorProbes.ResolveAndroidSdkRoot(env));

        // A folder without adb is only used when there is no complete one.
        env.Files.Remove("/from-home/platform-tools/adb");
        Assert.Equal("/from-sdk-root", DoctorProbes.ResolveAndroidSdkRoot(env));

        var windows = new FakeDoctorEnvironment { IsWindows = true, HomeDirectory = "/c/dev" };
        windows.EnvVars["ProgramFiles(x86)"] = "/c/x86";
        windows.EnvVars["LOCALAPPDATA"] = "/c/local";
        windows.Directories.UnionWith(["/c/x86/Android/android-sdk", "/c/local/Android/Sdk"]);
        windows.Files.UnionWith(["/c/x86/Android/android-sdk/platform-tools/adb.exe", "/c/local/Android/Sdk/platform-tools/adb.exe"]);
        Assert.Equal("/c/x86/Android/android-sdk", DoctorProbes.ResolveAndroidSdkRoot(windows));
    }

    [Theory]
    [InlineData("macOS", "/Users/dev/Library/Java/JavaVirtualMachines", "temurin-21.jdk/Contents/Home")]
    [InlineData("macOS", "/Users/dev/Library/Android", "openjdk-21")]
    [InlineData("macOS", "/Users/dev/Library/Developer/Xamarin/jdk", "microsoft_dist_openjdk_21")]
    [InlineData("Windows", "/c/pf/Microsoft", "jdk-21.0.5")]
    [InlineData("Windows", "/c/pf/Android/openjdk", "jdk-21.0.5")]
    [InlineData("Windows", "/c/pf/Eclipse Foundation", "jdk-21.0.5")]
    public async Task DoctorCommand_AndroidJdk_IsFoundWhereTheAndroidBuildSearches(string os, string parent, string jdk)
    {
        bool windows = os == "Windows";
        var env = new FakeDoctorEnvironment { IsWindows = windows, IsMacOS = !windows, OsDisplayName = os, HomeDirectory = windows ? "/c/dev" : "/Users/dev" };
        env.EnvVars["ProgramFiles"] = "/c/pf";
        string exe = windows ? ".exe" : string.Empty;
        env.SubDirectories[parent] = [$"{parent}/{jdk.Split('/')[0]}"];
        env.Files.UnionWith([$"{parent}/{jdk}/bin/java{exe}", $"{parent}/{jdk}/bin/javac{exe}"]);
        var runner = new DelegateProcessRunner((file, _, _) => file.StartsWith(parent, StringComparison.Ordinal)
            ? Task.FromResult(new ProcessCommandResult(0, "", "openjdk version \"21.0.5\" 2024-10-15\n"))
            : throw new Win32Exception("not found"));

        (_, JsonDocument doc) = await RunDoctorJsonAsync(["doctor", "--target", "android", "--json"], env, runner);
        using (doc)
        {
            Assert.Equal("pass", FindCheck(doc, "android.jdk").GetProperty("status").GetString());
        }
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

    internal static IProcessCommandRunner CreateHealthyMacOsRunner(FakeDoctorEnvironment env) =>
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
            e.SubDirectories[sdk + "/platforms"] = [sdk + "/platforms/android-37.0"];
            e.SubDirectories[sdk + "/build-tools"] = [sdk + "/build-tools/36.1.0"];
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
            e.Files.Add("/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home/bin/javac");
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
