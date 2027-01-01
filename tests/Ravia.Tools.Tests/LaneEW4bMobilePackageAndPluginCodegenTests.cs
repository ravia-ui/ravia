using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class LaneEW4bMobilePackageAndPluginCodegenTests
{
    // MF-2a: Android packaging rejects raw secret flags (exit 2), writes atomic 0600
    // CustomAfterMicrosoftCommonProps with MSBuild-escaped $/%/@/;/?/*, passes -o <tempPublishDir>,
    // leaves zero secrets in child process argv, deletes temp .props in finally, and verifies via jarsigner/apksigner.
    [Fact]
    public async Task Mf2_PackageAndroid_ZeroArgvSecret_Atomic0600Props_MsBuildEscaping_AndVerify()
    {
        using var temp = new TempDir();
        string csproj = Path.Combine(temp.Path, "MyMobileApp.csproj");
        string keystore = Path.Combine(temp.Path, "upload.keystore");
        string outAab = Path.Combine(temp.Path, "dist", "MyMobileApp.aab");

        File.WriteAllText(csproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-android</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <AssemblyName>MyMobileApp</AssemblyName>
                <UseArtifactsOutput>true</UseArtifactsOutput>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(keystore, "keystore-bytes");

        // 1. Raw secret flags (both space-separated and '=' inline forms) must exit 2 without echoing the secret.
        foreach (string badFlag in new[] { "--keystore-pass", "--key-pass", "--password" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int badExit = await RaviaCliApp.RunAsync(
                ["package", "android", "--project", csproj, badFlag, "secret123"],
                stdout,
                stderr);
            Assert.Equal(2, badExit);
            Assert.Contains("Refusing raw secret option", stderr.ToString(), StringComparison.Ordinal);

            using var inlineErr = new StringWriter();
            int inlineExit = await RaviaCliApp.RunAsync(
                ["package", "android", "--project", csproj, $"{badFlag}=SuperSecret99"],
                stdout,
                inlineErr);
            Assert.Equal(2, inlineExit);
            Assert.Contains("Refusing raw secret option", inlineErr.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("SuperSecret99", inlineErr.ToString(), StringComparison.Ordinal);
        }

        // 2. Signed build with tricky MSBuild chars in password: $, %, @, ;, ?, *.
        const string trickySecret = "P@ss$100%;?*";
        string? observedPropsPath = null;
        string? observedPropsContent = null;
        UnixFileMode? observedPropsMode = null;
        var recordedCalls = new List<(string FileName, IReadOnlyList<string> Args)>();

        var runner = new RecordingEnvCommandRunner((file, args, _) =>
        {
            recordedCalls.Add((file, args.ToArray()));
            // Zero secrets on child process argv.
            foreach (string a in args)
            {
                Assert.DoesNotContain(trickySecret, a, StringComparison.Ordinal);
            }

            if (file == "dotnet" && args.Count > 0 && args[0] == "publish")
            {
                string propsArg = Assert.Single(args, a => a.StartsWith("-p:CustomAfterMicrosoftCommonProps=", StringComparison.Ordinal));
                observedPropsPath = propsArg["-p:CustomAfterMicrosoftCommonProps=".Length..];
                Assert.True(File.Exists(observedPropsPath));
                observedPropsContent = File.ReadAllText(observedPropsPath);
                if (!OperatingSystem.IsWindows())
                {
                    observedPropsMode = File.GetUnixFileMode(observedPropsPath);
                }

                // Locate explicit -o <tempPublishDir> and write a fake signed AAB there.
                int oIdx = args.ToList().IndexOf("-o");
                Assert.True(oIdx >= 0 && oIdx + 1 < args.Count, "Expected explicit -o <tempPublishDir>.");
                string pubDir = args[oIdx + 1];
                File.WriteAllText(Path.Combine(pubDir, "MyMobileApp-Signed.aab"), "fake-aab-bytes");
                return new ProcessCommandResult(0, "publish ok", string.Empty);
            }

            if (file == "jarsigner")
            {
                Assert.Contains("-verify", args);
                Assert.EndsWith("-Signed.aab", args[^1], StringComparison.Ordinal);
                Assert.False(File.Exists(outAab), "Verification must occur before copying artifact to --output.");
                return new ProcessCommandResult(0, "jar verified.", string.Empty);
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        });

        var env = new FakeDoctorEnv(new Dictionary<string, string>
        {
            ["ANDROID_KS_PASS"] = trickySecret,
        });

        using var okOut = new StringWriter();
        using var okErr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(
            [
                "package", "android",
                "--project", csproj,
                "--format", "aab",
                "--keystore", keystore,
                "--key-alias", "upload",
                "--keystore-pass-env", "ANDROID_KS_PASS",
                "--output", outAab,
                "--json",
            ],
            okOut,
            okErr,
            mcpInput: null,
            mcpOutput: null,
            runner: runner,
            doctorEnvironment: env,
            rasterizerFactory: null);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(outAab));
        Assert.NotNull(observedPropsPath);
        Assert.False(File.Exists(observedPropsPath!), "Ephemeral signing .props must be deleted in finally.");

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, observedPropsMode);
        }

        // Verify MSBuild-escaped characters inside the ephemeral .props XML.
        XDocument propsDoc = XDocument.Parse(observedPropsContent!);
        string? escapedStorePass = propsDoc.Descendants("AndroidSigningStorePass").Single().Value;
        Assert.Equal("P%40ss%24100%25%3B%3F%2A", escapedStorePass);

        using JsonDocument report = JsonDocument.Parse(okOut.ToString());
        Assert.True(report.RootElement.GetProperty("signed").GetBoolean());
        Assert.True(report.RootElement.GetProperty("verified").GetBoolean());
        Assert.Equal(outAab, report.RootElement.GetProperty("aabPath").GetString());
        Assert.Contains(recordedCalls, c => c.FileName == "jarsigner");

        // Regression #4: Failed verification must NOT leave an unverified artifact at --output.
        string failedAab = Path.Combine(temp.Path, "dist", "FailedVerify.aab");
        var failingVerifyRunner = new RecordingEnvCommandRunner((file, args, _) =>
        {
            if (file == "dotnet" && args.Count > 0 && args[0] == "publish")
            {
                int oIdx = args.ToList().IndexOf("-o");
                File.WriteAllText(Path.Combine(args[oIdx + 1], "MyMobileApp-Signed.aab"), "corrupt-aab");
                return new ProcessCommandResult(0, "ok", string.Empty);
            }

            return new ProcessCommandResult(1, string.Empty, "jarsigner: signature invalid");
        });

        using var failOut = new StringWriter();
        using var failErr = new StringWriter();
        int failExit = await RaviaCliApp.RunAsync(
            [
                "package", "android", "--project", csproj, "--format", "aab",
                "--keystore", keystore, "--key-alias", "upload",
                "--keystore-pass-env", "ANDROID_KS_PASS", "--output", failedAab,
            ],
            failOut,
            failErr,
            mcpInput: null,
            mcpOutput: null,
            runner: failingVerifyRunner,
            doctorEnvironment: env,
            rasterizerFactory: null);
        Assert.Equal(1, failExit);
        Assert.False(File.Exists(failedAab));
    }

    // MF-2b: iOS packaging uses Microsoft.iOS.Sdk BuildIpa=true + CodesignKey/CodesignProvision,
    // rejects raw --password/--apple-password, rejects Zip-Slip IPAs, extracts Payload/<App>.app for
    // codesign --verify --deep --strict, and stages API_PRIVATE_KEYS_DIR (0700) for altool --validate-app.
    [Fact]
    public async Task Mf2_PackageIos_BuildIpa_ExtractedAppCodesignVerify_ZipSlipGuard_AndAltoolApiKeyDir()
    {
        using var temp = new TempDir();
        string csproj = Path.Combine(temp.Path, "MyIosApp.csproj");
        string p8Key = Path.Combine(temp.Path, "AuthKey.p8");
        string outIpa = Path.Combine(temp.Path, "dist", "MyIosApp.ipa");

        File.WriteAllText(csproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <AssemblyName>MyIosApp</AssemblyName>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(p8Key, "-----BEGIN PRIVATE KEY-----\nFAKE\n-----END PRIVATE KEY-----\n");

        // 1. Raw password flags (space & '=') and invalid --api-key-id exit 2 without echoing secrets.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int badExit = await RaviaCliApp.RunAsync(
                ["package", "ios", "--project", csproj, "--apple-password", "leaked"],
                stdout,
                stderr);
            Assert.Equal(2, badExit);

            using var inlineErr = new StringWriter();
            int inlineExit = await RaviaCliApp.RunAsync(
                ["package", "ios", "--project", csproj, "--apple-password=TopSecretApple"],
                stdout,
                inlineErr);
            Assert.Equal(2, inlineExit);
            Assert.DoesNotContain("TopSecretApple", inlineErr.ToString(), StringComparison.Ordinal);

            using var keyIdErr = new StringWriter();
            int badKeyIdExit = await RaviaCliApp.RunAsync(
                ["package", "ios", "--project", csproj, "--unsigned", "--validate", "--api-key-id", "../evil", "--api-issuer", "11111111-2222-3333-4444-555555555555"],
                stdout,
                keyIdErr);
            Assert.Equal(2, badKeyIdExit);
            Assert.Contains("--api-key-id", keyIdErr.ToString(), StringComparison.Ordinal);
        }

        // 2. Zip-Slip IPA rejection unit check.
        {
            string badIpa = Path.Combine(temp.Path, "evil.ipa");
            using (ZipArchive zip = ZipFile.Open(badIpa, ZipArchiveMode.Create))
            {
                ZipArchiveEntry evil = zip.CreateEntry("../../escape.txt");
                using var sw = new StreamWriter(evil.Open());
                sw.Write("pwn");
            }

            string extractDir = Path.Combine(temp.Path, "extract-bad");
            Directory.CreateDirectory(extractDir);
            bool ok = PackageIosCommand.TryExtractPayloadAppSafe(badIpa, extractDir, out _, out string? err);
            Assert.False(ok);
            Assert.Contains("Zip-Slip", err, StringComparison.OrdinalIgnoreCase);
        }

        // 3. Full signed iOS package + codesign verify on extracted Payload/MyIosApp.app + altool --validate-app.
        bool sawCodesignAppVerify = false;
        string? observedApiKeyDir = null;
        bool observedStagedP8 = false;
        UnixFileMode? observedApiKeyDirMode = null;

        var runner = new RecordingEnvCommandRunner((file, args, envVars) =>
        {
            if (file == "dotnet" && args.Count > 0 && args[0] == "publish")
            {
                Assert.Contains("-p:BuildIpa=true", args);
                Assert.Contains("-p:RaviaTargets=ios", args);
                Assert.Contains("-p:CodesignKey=Apple Distribution: Acme Inc (ABCDE12345)", args);
                Assert.Contains("-p:CodesignProvision=Acme AppStore", args);
                Assert.DoesNotContain(args, a => a.Contains("ArchiveOnBuild", StringComparison.OrdinalIgnoreCase));

                string ipaDirArg = Assert.Single(args, a => a.StartsWith("-p:IpaPackageDir=", StringComparison.Ordinal));
                string ipaDir = ipaDirArg["-p:IpaPackageDir=".Length..];
                string builtIpa = Path.Combine(ipaDir, "MyIosApp.ipa");
                using (ZipArchive zip = ZipFile.Open(builtIpa, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry plist = zip.CreateEntry("Payload/MyIosApp.app/Info.plist");
                    using var sw = new StreamWriter(plist.Open());
                    sw.Write("<plist></plist>");
                }

                return new ProcessCommandResult(0, "ios publish ok", string.Empty);
            }

            if (file == "codesign")
            {
                Assert.Contains("--verify", args);
                Assert.Contains("--deep", args);
                Assert.Contains("--strict", args);
                string appTarget = args[^1];
                Assert.EndsWith("MyIosApp.app", appTarget, StringComparison.Ordinal);
                Assert.True(Directory.Exists(appTarget));
                Assert.False(File.Exists(outIpa), "codesign verification must run before copying IPA to --output.");
                sawCodesignAppVerify = true;
                return new ProcessCommandResult(0, string.Empty, string.Empty);
            }

            if (file == "xcrun" && args.Count > 0 && args[0] == "altool")
            {
                Assert.Contains("--validate-app", args);
                Assert.Contains("--apiKey", args);
                Assert.Contains("KEY1234567", args);
                Assert.Contains("--apiIssuer", args);
                Assert.NotNull(envVars);
                Assert.True(envVars!.TryGetValue("API_PRIVATE_KEYS_DIR", out observedApiKeyDir));
                Assert.True(Directory.Exists(observedApiKeyDir));
                observedStagedP8 = File.Exists(Path.Combine(observedApiKeyDir!, "AuthKey_KEY1234567.p8"));
                if (!OperatingSystem.IsWindows())
                {
                    observedApiKeyDirMode = File.GetUnixFileMode(observedApiKeyDir!);
                }

                return new ProcessCommandResult(0, "No errors validating archive", string.Empty);
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        });

        using var okOut = new StringWriter();
        using var okErr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(
            [
                "package", "ios",
                "--project", csproj,
                "--codesign-identity", "Apple Distribution: Acme Inc (ABCDE12345)",
                "--provisioning-profile", "Acme AppStore",
                "--validate",
                "--api-key-id", "KEY1234567",
                "--api-issuer", "11111111-2222-3333-4444-555555555555",
                "--api-key", p8Key,
                "--output", outIpa,
                "--json",
            ],
            okOut,
            okErr,
            mcpInput: null,
            mcpOutput: null,
            runner: runner,
            doctorEnvironment: new FakeDoctorEnv(new Dictionary<string, string>()),
            rasterizerFactory: null);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(outIpa));
        Assert.True(sawCodesignAppVerify);
        Assert.True(observedStagedP8);
        Assert.False(Directory.Exists(observedApiKeyDir!), "API_PRIVATE_KEYS_DIR temp directory must be deleted in finally.");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, observedApiKeyDirMode);
        }

        using JsonDocument doc = JsonDocument.Parse(okOut.ToString());
        Assert.True(doc.RootElement.GetProperty("verified").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("validatedWithAppStore").GetBoolean());
    }

    // MF-4: ravia plugin codegen runs per-project discovery, honors <RaviaNativeModuleTarget>,
    // verifies SHA-256 strictly on OverwriteExisting==true + existence-only on OverwriteExisting==false,
    // and surfaces RAV070-RAV076 diagnostics with exit 1.
    [Fact]
    public async Task Mf4_PluginCodegen_CheckPolicy_UserImplEditsAllowed_GeneratedDriftAndDiagnosticsFail()
    {
        using var temp = new TempDir();
        string appleDir = Path.Combine(temp.Path, "Haptics.Apple");
        string androidDir = Path.Combine(temp.Path, "Haptics.Android");
        Directory.CreateDirectory(appleDir);
        Directory.CreateDirectory(androidDir);

        File.WriteAllText(Path.Combine(appleDir, "Haptics.Apple.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaNativeModuleTarget>Apple</RaviaNativeModuleTarget>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(appleDir, "AppleHaptics.cs"), """
            using Ravia;
            namespace Haptics.Apple;

            [RaviaNativeModule(Name = "Haptics", AppleLibrary = "HapticsApple")]
            internal sealed partial class HapticsAppleNativeModule
            {
                [RaviaNativeMethod]
                internal partial int Ping(int seed);
            }
            """);

        File.WriteAllText(Path.Combine(androidDir, "Haptics.Android.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaNativeModuleTarget>Android</RaviaNativeModuleTarget>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(androidDir, "AndroidHaptics.cs"), """
            using Ravia;
            namespace Haptics.Android;

            [RaviaNativeModule(Name = "Haptics", AndroidClass = "dev/raviaui/plugin/HapticsFacade")]
            internal sealed partial class HapticsAndroidNativeModule
            {
                [RaviaNativeMethod]
                internal partial int Ping(int seed);
            }
            """);

        // 1. Generate all stubs.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int genExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path, "--json"], stdout, stderr);
            Assert.Equal(0, genExit);
            Assert.Equal(string.Empty, stderr.ToString());
        }

        string swiftBridge = Path.Combine(appleDir, "native", "Sources", "HapticsApple", "HapticsBridge.generated.swift");
        string swiftImpl = Path.Combine(appleDir, "native", "Sources", "HapticsApple", "HapticsImpl.swift");
        string ktFacade = Path.Combine(androidDir, "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "HapticsFacade.generated.kt");
        string ktImpl = Path.Combine(androidDir, "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "DefaultHapticsImpl.kt");
        string proguard = Path.Combine(androidDir, "native", "consumer-rules-haptics.generated.pro");

        Assert.True(File.Exists(swiftBridge));
        Assert.True(File.Exists(swiftImpl));
        Assert.True(File.Exists(ktFacade));
        Assert.True(File.Exists(ktImpl));
        Assert.True(File.Exists(proguard));

        // 2. Customize user-owned impl files -> --check must STILL pass (exit 0)!
        File.AppendAllText(swiftImpl, "\n// custom user implementation edit\n");
        File.AppendAllText(ktImpl, "\n// custom user implementation edit\n");
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int checkExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path, "--check"], stdout, stderr);
            Assert.Equal(0, checkExit);
        }

        // 3. Corrupt a generated file -> --check must fail (exit 1).
        File.AppendAllText(swiftBridge, "\n// drifted\n");
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int driftExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path, "--check", "--json"], stdout, stderr);
            Assert.Equal(1, driftExit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.True(doc.RootElement.GetProperty("driftCount").GetInt32() >= 1);
        }

        // Restore generated file, then delete user-owned impl file -> --check must fail (exit 1).
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path], stdout, stderr));
        }

        File.Delete(ktImpl);
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int missingExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path, "--check"], stdout, stderr);
            Assert.Equal(1, missingExit);
        }

        // 4. Invalid [RaviaNativeModule] (non-partial class -> RAV070) must surface diagnostic and exit 1.
        string badProjDir = Path.Combine(temp.Path, "BadPlugin");
        Directory.CreateDirectory(badProjDir);
        File.WriteAllText(Path.Combine(badProjDir, "BadPlugin.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(badProjDir, "BadModule.cs"), """
            using Ravia;
            namespace BadPlugin;

            [RaviaNativeModule(Name = "Broken")]
            internal sealed class BrokenNotPartial
            {
            }
            """);

        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int diagExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", badProjDir, "--json"], stdout, stderr);
            Assert.Equal(1, diagExit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            string[] ids = doc.RootElement.GetProperty("diagnostics").EnumerateArray()
                .Select(static d => d.GetProperty("id").GetString()!)
                .ToArray();
            Assert.Contains("RAV070", ids);
            string firstMsg = doc.RootElement.GetProperty("diagnostics")[0].GetProperty("message").GetString()!;
            Assert.Contains("partial", firstMsg, StringComparison.OrdinalIgnoreCase);
        }

        // Regression #7: Multi-plugin workspace routes each plugin's stubs into its OWN project dir.
        string multiRoot = Path.Combine(temp.Path, "MultiPlugins");
        string audioApple = Path.Combine(multiRoot, "Audio.Apple");
        string cameraApple = Path.Combine(multiRoot, "Camera.Apple");
        Directory.CreateDirectory(audioApple);
        Directory.CreateDirectory(cameraApple);
        File.WriteAllText(Path.Combine(audioApple, "Audio.Apple.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><RaviaNativeModuleTarget>Apple</RaviaNativeModuleTarget></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(audioApple, "AudioMod.cs"), "using Ravia; [RaviaNativeModule(Name = \"AudioMod\", AppleLibrary = \"AudioModApple\", Target = NativeModuleTarget.Apple)] internal sealed partial class AudioMod { [RaviaNativeMethod] internal partial int Ping(int x); }");
        File.WriteAllText(Path.Combine(cameraApple, "Camera.Apple.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><RaviaNativeModuleTarget>Apple</RaviaNativeModuleTarget></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(cameraApple, "CameraMod.cs"), "using Ravia; [RaviaNativeModule(Name = \"CameraMod\", AppleLibrary = \"CameraModApple\", Target = NativeModuleTarget.Apple)] internal sealed partial class CameraMod { [RaviaNativeMethod] internal partial int Ping(int x); }");

        using (var mOut = new StringWriter())
        using (var mErr = new StringWriter())
        {
            Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", multiRoot], mOut, mErr));
            Assert.True(File.Exists(Path.Combine(audioApple, "native", "Sources", "AudioModApple", "AudioModBridge.generated.swift")));
            Assert.True(File.Exists(Path.Combine(cameraApple, "native", "Sources", "CameraModApple", "CameraModBridge.generated.swift")));
            Assert.False(File.Exists(Path.Combine(audioApple, "native", "Sources", "CameraModApple", "CameraModBridge.generated.swift")));
            Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", multiRoot, "--check"], mOut, mErr));
        }
    }

    // MF-5: dotnet new raviaplugin template.json substitutions (MyHaptics -> my_haptics) yield
    // zero hand-written unsafe C-ABI/JNI and pass ravia plugin codegen --check with exit 0!
    [Fact]
    public async Task Mf5_RaviaPluginTemplate_MyHaptics_ZeroUnsafe_AndPassesPluginCodegenCheck()
    {
        string repoRoot = FindRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin");
        Assert.True(Directory.Exists(templateRoot), $"Template not found at {templateRoot}");

        // Verify template.json defines chained stripNonIdent-first toSnakeCase replacing plugin_ident.
        string templateJson = File.ReadAllText(Path.Combine(templateRoot, ".template.config", "template.json"));
        using (JsonDocument tplDoc = JsonDocument.Parse(templateJson))
        {
            JsonElement toSnake = tplDoc.RootElement.GetProperty("forms").GetProperty("toSnakeCase");
            Assert.Equal("chain", toSnake.GetProperty("identifier").GetString());
            string[] steps = toSnake.GetProperty("steps").EnumerateArray().Select(static s => s.GetString()!).ToArray();
            Assert.Equal("stripNonIdent", steps[0]);

            JsonElement snakeSym = tplDoc.RootElement.GetProperty("symbols").GetProperty("pluginSnakeId");
            Assert.Equal("plugin_ident", snakeSym.GetProperty("replaces").GetString());
            Assert.Equal("plugin_ident", snakeSym.GetProperty("fileRename").GetString());
        }

        // Materialize template substitutions for "-n MyHaptics" -> PluginIdent=MyHaptics, plugin_ident=my_haptics.
        using var temp = new TempDir();
        MaterializePluginTemplate(templateRoot, temp.Path, rawName: "MyHaptics", pluginIdent: "MyHaptics", pluginSnake: "my_haptics");

        string appleCs = File.ReadAllText(Path.Combine(temp.Path, "MyHaptics.Apple", "AppleMyHapticsService.cs"));
        string androidCs = File.ReadAllText(Path.Combine(temp.Path, "MyHaptics.Android", "AndroidMyHapticsService.cs"));
        string swiftBridge = File.ReadAllText(Path.Combine(temp.Path, "MyHaptics.Apple", "native", "Sources", "MyHapticsApple", "MyHapticsBridge.generated.swift"));
        string proguardPath = Path.Combine(temp.Path, "MyHaptics.Android", "native", "consumer-rules-my_haptics.generated.pro");
        string gradleKts = File.ReadAllText(Path.Combine(temp.Path, "MyHaptics.Android", "native", "build.gradle.kts"));
        string xcframeworkSh = File.ReadAllText(Path.Combine(temp.Path, "MyHaptics.Apple", "native", "build-xcframework.sh"));

        Assert.DoesNotContain("unsafe ", appleCs, StringComparison.Ordinal);
        Assert.DoesNotContain("LibraryImport", appleCs, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe ", androidCs, StringComparison.Ordinal);
        Assert.DoesNotContain("JNIEnv", androidCs, StringComparison.Ordinal);
        Assert.Contains("@_cdecl(\"ravia_my_haptics_ping\")", swiftBridge, StringComparison.Ordinal);
        Assert.True(File.Exists(proguardPath));
        Assert.Contains("consumerProguardFiles(\"consumer-rules-my_haptics.generated.pro\")", gradleKts, StringComparison.Ordinal);
        Assert.Contains("\"Sources/MyHapticsApple\"/*.swift", xcframeworkSh.Replace("${SCRIPT_DIR}/", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        // Must pass `ravia plugin codegen --check` with exit 0!
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int checkExit = await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", temp.Path, "--check", "--json"], stdout, stderr);
        Assert.True(checkExit == 0, $"ravia plugin codegen --check failed ({checkExit}):\nOUT:\n{stdout}\nERR:\n{stderr}");
    }

    [Fact]
    public async Task PackageAndPlugin_HelpDryRunUnsignedAndValidationEdges_BehaveCleanly()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "ios", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "android", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--help"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["plugin"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["plugin", "unknown"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["plugin", "codegen", "--target", "bogus"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package", "android", "--format", "bogus"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["package", "ios", "--unknown-flag=secret"], stdout, stderr));
        Assert.DoesNotContain("secret", stderr.ToString(), StringComparison.Ordinal);

        using var temp = new TempDir();
        string appProj = Path.Combine(temp.Path, "EdgeApp.csproj");
        File.WriteAllText(appProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <ApplicationId>com.acme.edge</ApplicationId>
              </PropertyGroup>
            </Project>
            """);

        // Unsigned iOS (.ipa) and Android (--format both -> .aab + .apk) via injectable runner
        var mockRunner = new RecordingEnvCommandRunner((file, args, _) =>
        {
            if (file == "dotnet" && args.Count > 0 && args[0] == "publish")
            {
                string? ipaDirArg = args.FirstOrDefault(a => a.StartsWith("-p:IpaPackageDir=", StringComparison.Ordinal));
                if (ipaDirArg is not null)
                {
                    string ipaDir = ipaDirArg["-p:IpaPackageDir=".Length..];
                    Directory.CreateDirectory(ipaDir);
                    string ipaPath = Path.Combine(ipaDir, "EdgeApp.ipa");
                    using var z = ZipFile.Open(ipaPath, ZipArchiveMode.Create);
                    ZipArchiveEntry entry = z.CreateEntry("Payload/EdgeApp.app/Info.plist");
                    using var sw = new StreamWriter(entry.Open());
                    sw.Write("<plist/>");
                }

                int oIdx = args.ToList().IndexOf("-o");
                if (oIdx >= 0 && oIdx + 1 < args.Count)
                {
                    string outDir = args[oIdx + 1];
                    Directory.CreateDirectory(outDir);
                    string fmt = args.FirstOrDefault(a => a.StartsWith("-p:AndroidPackageFormat=", StringComparison.Ordinal)) ?? string.Empty;
                    if (fmt.EndsWith("apk", StringComparison.Ordinal))
                    {
                        File.WriteAllText(Path.Combine(outDir, "EdgeApp.apk"), "unsigned-apk");
                    }
                    else
                    {
                        File.WriteAllText(Path.Combine(outDir, "EdgeApp.aab"), "unsigned-aab");
                    }
                }
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        });
        string outIpa = Path.Combine(temp.Path, "dist", "EdgeApp.ipa");
        string outAndroidDir = Path.Combine(temp.Path, "dist-android");
        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "ios", "--project", appProj, "--unsigned", "--no-verify", "--output", outIpa, "--json"], stdout, stderr, runner: mockRunner));
        Assert.True(File.Exists(outIpa));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["package", "android", "--project", appProj, "--unsigned", "--no-verify", "--format", "both", "--output", outAndroidDir, "--json"], stdout, stderr, runner: mockRunner));

        // Password-file validation + missing file returns exit 2
        Assert.Equal(2, await RaviaCliApp.RunAsync(
            ["package", "android", "--project", appProj, "--keystore", Path.Combine(temp.Path, "missing.jks"), "--key-alias", "k", "--keystore-pass-file", Path.Combine(temp.Path, "missing.pass")],
            stdout, stderr, runner: mockRunner));

        // Plugin codegen --dry-run (human + JSON) and --output override
        string modDir = Path.Combine(temp.Path, "ModPlugin");
        Directory.CreateDirectory(modDir);
        File.WriteAllText(Path.Combine(modDir, "ModPlugin.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(modDir, "Mod.cs"), """
            using Ravia;
            namespace ModPlugin;
            [RaviaNativeModule(Name = "Mod", AppleLibrary = "ModApple", AndroidClass = "dev/raviaui/ModFacade", Target = NativeModuleTarget.Both)]
            internal sealed partial class ModNative
            {
                [RaviaNativeMethod]
                internal partial int Echo(int v);
            }
            """);
        Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", modDir, "--dry-run"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["plugin", "codegen", "--project", modDir, "--output", modDir, "--dry-run", "--json"], stdout, stderr));
    }

    private static void MaterializePluginTemplate(
        string templateRoot,
        string destRoot,
        string rawName,
        string pluginIdent,
        string pluginSnake)
    {
        foreach (string srcFile in Directory.EnumerateFiles(templateRoot, "*.*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(templateRoot, srcFile).Replace('\\', '/');
            if (rel.StartsWith(".template.config/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string destRel = rel
                .Replace("RaviaNativePlugin", rawName, StringComparison.Ordinal)
                .Replace("PluginIdent", pluginIdent, StringComparison.Ordinal)
                .Replace("plugin_ident", pluginSnake, StringComparison.Ordinal);
            string destPath = Path.Combine(destRoot, destRel);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            string content = File.ReadAllText(srcFile)
                .Replace("RaviaNativePlugin", rawName, StringComparison.Ordinal)
                .Replace("PluginIdent", pluginIdent, StringComparison.Ordinal)
                .Replace("plugin_ident", pluginSnake, StringComparison.Ordinal)
                .Replace("__RAVIA_PACKAGE_ID__", rawName, StringComparison.Ordinal)
                .Replace("__RAVIA_VERSION__", "0.1.0-alpha.3", StringComparison.Ordinal)
                .Replace("__RAVIA_REPO_ROOT__", string.Empty, StringComparison.Ordinal);
            File.WriteAllText(destPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")) ||
                Directory.Exists(Path.Combine(dir, "templates", "Ravia.Templates")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Unable to locate RaviaUi repository root.");
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"ravia-e4b-pkg-plugin-{Guid.NewGuid():N}");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed class RecordingEnvCommandRunner(
        Func<string, IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, ProcessCommandResult> handler)
        : IProcessCommandRunner, IEnvProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(handler(fileName, arguments, null));

        public Task<ProcessCommandResult> RunWithEnvironmentAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct = default) =>
            Task.FromResult(handler(fileName, arguments, environment));
    }

    private sealed class FakeDoctorEnv(IReadOnlyDictionary<string, string> envVars) : IDoctorEnvironment
    {
        public bool IsMacOS => true;
        public bool IsLinux => false;
        public bool IsWindows => false;
        public string OsDisplayName => "macOS";
        public System.Runtime.InteropServices.Architecture ProcessArchitecture => System.Runtime.InteropServices.Architecture.Arm64;
        public string HomeDirectory => System.IO.Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => envVars.TryGetValue(name, out string? v) ? v : null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }
}
