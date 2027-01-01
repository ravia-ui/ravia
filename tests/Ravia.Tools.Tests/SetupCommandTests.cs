using System.ComponentModel;
using System.Runtime.InteropServices;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;
using FakeDoctorEnvironment = Ravia.Tools.Tests.LaneEW2DoctorTests.FakeDoctorEnvironment;

namespace Ravia.Tools.Tests;

/// <summary><c>ravia setup</c> against a simulated computer. No test starts a real installer.</summary>
public sealed class SetupCommandTests
{
    private const string DotNetRoot = "/usr/local/share/dotnet";
    private const string Sdk = "/Users/dev/Library/Android/sdk";
    private const string NewJdk = "/Users/dev/Library/Android/microsoft-21.jdk";

    [Fact]
    public async Task EverythingReady_StartsNothingAsksNothingAndExitsZero()
    {
        var computer = Computer.Ready();
        Result result = await computer.SetupAsync("", "--target", "android", "--target", "ios", "--target", "desktop,web");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(computer.Started);
        Assert.Contains("Everything is ready.", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("[y/N]", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FreshComputer_InstallsInOrderAfterTwoQuestionsAndDoctorAgrees()
    {
        var computer = new Computer();
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["workload install maui-mobile", "build android", "restore android"], computer.StartedNames);
        Assert.Contains("Install these 3? [y/N]", result.Output, StringComparison.Ordinal);
        Assert.Contains("Do you accept Google's licence? [y/N]", result.Output, StringComparison.Ordinal);
        Assert.Contains("Waiting   2. Android SDK and JDK (after step 1)", result.Output, StringComparison.Ordinal);

        // The simulated installer creates exactly the folders of Microsoft's installer. Doctor must accept them.
        Assert.Equal(0, await DoctorCommand.RunAsync(["--target", "android"], new StringWriter(), new StringWriter(), computer.Runner, computer.Env));

        // A second run finds nothing to do.
        computer.Started.Clear();
        Assert.Equal(0, (await computer.SetupAsync("", "--target", "android")).ExitCode);
        Assert.Empty(computer.Started);
    }

    [Fact]
    public async Task AndroidInstaller_NeverGetsTheOldJdkAndNeverAsksForTheNdk()
    {
        // Microsoft's installer deletes an old JDK in the folder that it is given, and uses JAVA_HOME when it gets none.
        var computer = new Computer { JavaMajor = { ["/opt/jdk-17/bin/java"] = 17 } };
        computer.Env.EnvVars["JAVA_HOME"] = "/opt/jdk-17";
        computer.Env.Files.UnionWith(["/opt/jdk-17/bin/java", "/opt/jdk-17/bin/javac"]);

        Assert.Equal(0, (await computer.SetupAsync("", "--target", "android", "--yes", "--accept-android-licenses")).ExitCode);

        IReadOnlyList<string> arguments = computer.Started.Single(static a => a[0] == "build");
        Assert.Contains("-p:JavaSdkDirectory=" + NewJdk, arguments);
        Assert.Contains("-p:AndroidSdkDirectory=" + Sdk, arguments);
        Assert.Contains("-p:AndroidInstallJavaDependencies=true", arguments);
        Assert.Contains("-p:AcceptAndroidSDKLicenses=true", arguments);
        Assert.Contains("-p:Configuration=Release", arguments);
        Assert.DoesNotContain(arguments, static a => a.Contains("PublishAot", StringComparison.Ordinal));
        Assert.DoesNotContain(computer.ProjectTexts.Values, static text => text.Contains("PublishAot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AndroidInstaller_KeepsAWorkingJdkAndUsesItsRealFolder()
    {
        var computer = Computer.Ready();
        computer.Env.SubDirectories.Remove(Sdk + "/platforms");
        Assert.Equal(0, (await computer.SetupAsync("y\ny\n", "--target", "android")).ExitCode);
        IReadOnlyList<string> arguments = Assert.Single(computer.Started);
        Assert.Contains("-p:JavaSdkDirectory=" + NewJdk + "/real", arguments);

        // Without this, the installer deletes a JDK whose version it cannot read, such as 25-ea.
        Assert.Contains("-p:AndroidInstallJavaDependencies=false", arguments);
    }

    [Fact]
    public async Task AndroidInstaller_IsNotStartedWhenTheNewJdkFolderIsInUse()
    {
        var computer = new Computer { Workloads = { "maui-mobile" } };
        computer.Env.Directories.Add(NewJdk);
        computer.Env.SubDirectories[NewJdk] = [NewJdk + "/bin"];
        Result result = await computer.SetupAsync("", "--target", "android", "--yes", "--accept-android-licenses");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["restore android"], computer.StartedNames);
        Assert.Contains($"{NewJdk} exists but holds no usable JDK 21 to 25", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoAdministratorRights_PrintsTheCommandAndStartsNothing()
    {
        var computer = new Computer { CanWriteDotNet = false };
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(computer.Started);
        Assert.Contains("run this yourself: sudo dotnet workload install maui-mobile", result.Output, StringComparison.Ordinal);
        Assert.Contains("(after step 1)", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("[y/N]", result.Output, StringComparison.Ordinal);

        // Some Linux distributions keep workloads in the home folder. Then no rights are needed.
        computer.Env.SubDirectories[DotNetRoot + "/metadata/workloads"] = [DotNetRoot + "/metadata/workloads/11.0.100"];
        computer.Env.Files.Add(DotNetRoot + "/metadata/workloads/11.0.100/userlocal");
        Assert.Equal(0, (await computer.SetupAsync("y\ny\n", "--target", "android")).ExitCode);
    }

    [Theory]
    [InlineData("", "--yes")] // --yes does not accept a licence.
    [InlineData("y\nn\n")]
    public async Task LicenceNotAccepted_SkipsOnlyTheAndroidSdk(string answers, params string[] options)
    {
        var computer = new Computer();
        Result result = await computer.SetupAsync(answers, ["--target", "android", .. options]);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["workload install maui-mobile", "restore android"], computer.StartedNames);
        if (options.Length > 0)
        {
            Assert.Contains("--accept-android-licenses", result.Error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnswerNoOrDryRun_StartsNothing()
    {
        var computer = new Computer();
        Assert.Equal(1, (await computer.SetupAsync("\n", "--target", "android")).ExitCode);
        Assert.Empty(computer.Started);

        computer.Workloads.Add("maui-mobile");
        Result dryRun = await computer.SetupAsync("", "--target", "android", "--dry-run", "--yes", "--accept-android-licenses");
        Assert.Equal(1, dryRun.ExitCode);
        Assert.Empty(computer.Started);
        Assert.Contains("-t:InstallAndroidDependencies", dryRun.Output, StringComparison.Ordinal);
        Assert.Contains("Nothing was installed (--dry-run).", dryRun.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutATerminal_StopsInsteadOfWaitingForAnAnswer()
    {
        var computer = new Computer();
        Result noTarget = await computer.SetupAsync(null);
        Assert.Equal(2, noTarget.ExitCode);
        Assert.Contains("--target", noTarget.Error, StringComparison.Ordinal);

        Result noYes = await computer.SetupAsync(null, "--target", "desktop");
        Assert.Equal(1, noYes.ExitCode);
        Assert.Contains("--yes", noYes.Error, StringComparison.Ordinal);
        Assert.Empty(computer.Started);
    }

    [Fact]
    public async Task WithoutATarget_AsksWhatToPrepare()
    {
        var computer = new Computer();
        Assert.Equal(0, (await computer.SetupAsync("desktop, web\ny\n")).ExitCode);
        Assert.Equal(["workload install wasm-tools", "restore desktop"], computer.StartedNames);
        Assert.Equal(2, (await computer.SetupAsync("toaster\n")).ExitCode);
        Assert.Equal(2, (await computer.SetupAsync("\n")).ExitCode);
    }

    [Theory]
    [InlineData("--target")]
    [InlineData("--target", "toaster")]
    [InlineData("--sudo")]
    public async Task WrongOptions_ExitTwo(params string[] options) =>
        Assert.Equal(2, (await new Computer().SetupAsync("", options)).ExitCode);

    [Fact]
    public async Task Help_ListsTheOptionsAndTheCommandIsInTheRootHelp()
    {
        Result help = await new Computer().SetupAsync("", "--help");
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("--accept-android-licenses", help.Output, StringComparison.Ordinal);

        var root = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["--help"], root, new StringWriter()));
        Assert.Contains("  setup ", root.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedInstaller_IsTriedOnceAndTheOtherStepsStillRun()
    {
        var computer = new Computer { Workloads = { "maui-mobile" }, FailingVerb = "build" };
        computer.Env.Directories.Add(NewJdk); // Microsoft's installer creates it before the download, so a failure leaves it empty.
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["build android", "restore android"], computer.StartedNames);
        Assert.Contains("Failed: Android SDK and JDK (exit code 3)", result.Error, StringComparison.Ordinal);
        Assert.Contains("    output of build", result.Output, StringComparison.Ordinal);
        computer.AssertTemporaryProjectsAreGone();

        computer.FailingVerb = null;
        Assert.Equal(0, (await computer.SetupAsync("y\ny\n", "--target", "android")).ExitCode);

        var noDotNet = new Computer { FailingVerb = "start" };
        Assert.Equal(1, (await noDotNet.SetupAsync("y\n", "--target", "desktop")).ExitCode);
    }

    [Fact]
    public async Task CtrlC_StopsTheInstallerRemovesTheProjectsAndExitsOne()
    {
        using var cts = new CancellationTokenSource();
        var computer = new Computer { OnInstall = cts.Cancel };
        Result result = await computer.SetupAsync("y\n", cts.Token, "--target", "desktop");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Stopped.", result.Error, StringComparison.Ordinal);
        Assert.True(computer.Disposed);
        computer.AssertTemporaryProjectsAreGone();
    }

    [Fact]
    public async Task CtrlC_WorksWhileAQuestionIsOpen()
    {
        using var cts = new CancellationTokenSource();
        using var input = new BlockingReader(cts.Cancel);
        var computer = new Computer { Input = input };
        Assert.Equal(1, (await computer.SetupAsync(null, cts.Token, "--target", "desktop").WaitAsync(TimeSpan.FromSeconds(30))).ExitCode);
        Assert.Empty(computer.Started);
    }

    [Fact]
    public async Task UnansweredWorkloadCheck_NeverLeadsToAnInstallation()
    {
        var computer = new Computer { WorkloadListFails = true };
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");
        Assert.Equal(1, result.ExitCode);
        Assert.Empty(computer.Started);
        Assert.Contains("did not answer", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnansweredJavaOrRestoreCheck_NeverLeadsToAnInstallation()
    {
        var computer = Computer.Ready();
        computer.HangingCommand = "java";
        Result java = await computer.SetupAsync("y\ny\n", "--target", "android");
        Assert.Equal(1, java.ExitCode);
        Assert.Contains("'java -version' did not answer", java.Output, StringComparison.Ordinal);

        computer.HangingCommand = "restore";
        Assert.Equal(1, (await computer.SetupAsync("y\ny\n", "--target", "android")).ExitCode);
        Assert.Empty(computer.Started);
    }

    [Fact]
    public async Task IgnoredAndroidHome_IsNamed()
    {
        var computer = new Computer { Workloads = { "maui-mobile" } };
        computer.Env.EnvVars["ANDROID_HOME"] = "/mine";
        computer.Env.Directories.UnionWith(["/mine", "/configured"]);
        computer.Env.Files.UnionWith(["/mine/platform-tools/adb", "/configured/platform-tools/adb"]);
        computer.Env.FileContents["/Users/dev/.config/xbuild/monodroid-config.xml"] = "<monodroid><android-sdk path=\"/configured\" /></monodroid>";
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");
        Assert.Contains("use that SDK folder, not ANDROID_HOME (/mine)", result.Output, StringComparison.Ordinal);
        Assert.Contains("-p:AndroidSdkDirectory=/configured", computer.Started[0]);
    }

    [Fact]
    public async Task PathsWithCommas_AreEscapedForMSBuild()
    {
        var computer = new Computer { Workloads = { "maui-mobile" } };
        computer.Env.EnvVars["ANDROID_HOME"] = "/Acme, Inc;50%/sdk";
        await computer.SetupAsync("y\ny\n", "--target", "android");
        Assert.Contains("-p:AndroidSdkDirectory=/Acme%2C Inc%3B50%25/sdk", computer.Started[0]);
    }

    [Fact]
    public async Task WithoutTheSdk_OnlyThatIsReported()
    {
        var computer = new Computer { SdkVersion = "10.0.100" };
        Result result = await computer.SetupAsync("y\n", "--target", "android");
        Assert.Equal(1, result.ExitCode);
        Assert.Empty(computer.Started);
        Assert.Contains("dot.net/download", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("workload", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Iphone_ExplainsWhatOnlyTheDeveloperCanInstall()
    {
        var computer = new Computer { DeveloperDirectory = "/Library/Developer/CommandLineTools" };
        Result result = await computer.SetupAsync("y\n", "--target", "ios");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("sudo xcode-select -s", result.Output, StringComparison.Ordinal);
        Assert.Contains("xcodebuild -downloadPlatform iOS", result.Output, StringComparison.Ordinal);
        Assert.Equal(["workload install maui-mobile", "restore ios"], computer.StartedNames);
    }

    [Fact]
    public async Task DesktopOnAMacWithoutCommandLineTools_AsksForThem()
    {
        var computer = new Computer { DeveloperDirectory = null, Restored = { "desktop" } };
        Result result = await computer.SetupAsync("", "--target", "desktop");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("xcode-select --install", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Linux_UsesItsOwnWorkloadAndExplainsJavaHome()
    {
        var computer = new Computer(FakeDoctorEnvironment.CreateLinuxX64WithDotNet11());
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android", "--target", "ios", "--target", "desktop");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["workload install maui-android", "build android", "restore android"], computer.StartedNames);
        Assert.Contains("can only be built on a Mac", result.Output, StringComparison.Ordinal);
        Assert.Contains("They run only on Macs with Apple silicon so far", result.Output, StringComparison.Ordinal);
        Assert.Contains("export JAVA_HOME=\"/home/ci/Android/jdk-21\"", result.Output, StringComparison.Ordinal);

        // With JAVA_HOME, everything that Linux can build is ready.
        computer.Env.EnvVars["JAVA_HOME"] = "/home/ci/Android/jdk-21";
        Assert.Equal(0, (await computer.SetupAsync("", "--target", "android")).ExitCode);
    }

    [Fact]
    public async Task Windows_LetsTheInstallerAskForRights()
    {
        var env = new FakeDoctorEnvironment { IsWindows = true, OsDisplayName = "Windows", ProcessArchitecture = Architecture.X64, HomeDirectory = "/c/dev" };
        env.EnvVars["LOCALAPPDATA"] = "/c/local";
        var computer = new Computer(env) { CanWriteDotNet = false };
        Result result = await computer.SetupAsync("y\ny\n", "--target", "android");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("-p:JavaSdkDirectory=" + Path.Combine("/c/local", "Android", "jdk-21"), computer.Started.Single(static a => a[0] == "build"));
    }

    [Fact]
    public async Task Windows_SaysWhenTheSdkFolderNeedsAdministratorRights()
    {
        var env = new FakeDoctorEnvironment { IsWindows = true, OsDisplayName = "Windows", ProcessArchitecture = Architecture.X64, HomeDirectory = "/c/dev" };
        env.EnvVars["LOCALAPPDATA"] = "/c/local";
        env.EnvVars["ProgramFiles"] = "/c/Program Files";
        env.EnvVars["ProgramFiles(x86)"] = "/c/Program Files (x86)";
        env.Directories.Add("/c/Program Files (x86)/Android/android-sdk");
        var computer = new Computer(env) { Workloads = { "maui-mobile" } };
        Assert.Contains("Run as administrator", (await computer.SetupAsync("", "--target", "android", "--dry-run")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeAotRestore_UsesThePropertiesOfAReleasePublish()
    {
        var computer = new Computer { Workloads = { "maui-mobile" } };
        await computer.SetupAsync("y\nn\n", "--target", "android", "--target", "ios", "--target", "desktop");

        IReadOnlyList<string> Restore(string platform) => computer.Started.Single(a => a[0] == "restore" && Computer.PlatformOf(a) == platform);
        Assert.Contains("-p:RuntimeIdentifiers=android-arm64", Restore("android"));
        Assert.Contains("-p:RuntimeIdentifier=ios-arm64", Restore("ios"));
        Assert.Contains("-p:_IsPublishing=true", Restore("ios"));
        Assert.Contains("-p:RuntimeIdentifier=osx-arm64", Restore("desktop"));
        Assert.All(
            computer.Started.Where(static a => a[0] == "restore"),
            static a =>
            {
                Assert.Contains("-p:PublishAot=true", a);
                Assert.Contains("-p:RestoreRootConfigDirectory=/work", a);
                Assert.DoesNotContain(a, static x => x.StartsWith("-p:RestoreSources=", StringComparison.Ordinal));
            });
    }

    private sealed record Result(int ExitCode, string Output, string Error);

    /// <summary>A console read that never returns, like a terminal nobody types in.</summary>
    private sealed class BlockingReader(Action onRead) : TextReader
    {
        private readonly ManualResetEventSlim _never = new();

        public override string? ReadLine()
        {
            onRead();
            _never.Wait();
            return null;
        }

        protected override void Dispose(bool disposing)
        {
            _never.Set();
            base.Dispose(disposing);
        }
    }

    /// <summary>A computer whose state changes when an installer runs.</summary>
    private sealed class Computer : IStreamingProcessRunner
    {
        public Computer(FakeDoctorEnvironment? env = null)
        {
            Env = env ?? FakeDoctorEnvironment.CreateMinimalMacOsArm64();
            Runner = new LaneEW2DoctorTests.DelegateProcessRunner((file, args, _) => Task.FromResult(Probe(file, args)));
        }

        public FakeDoctorEnvironment Env { get; }
        public IProcessCommandRunner Runner { get; }
        public HashSet<string> Workloads { get; } = [];
        public HashSet<string> Restored { get; } = [];
        public Dictionary<string, int> JavaMajor { get; } = [];
        public string? HangingCommand { get; set; }
        public bool CanWriteDotNet { get; init; } = true;
        public bool WorkloadListFails { get; init; }
        public string SdkVersion { get; init; } = "11.0.100";
        public string? DeveloperDirectory { get; init; } = "/Applications/Xcode.app/Contents/Developer";
        public bool HasSimulators { get; set; }
        public string? FailingVerb { get; set; }
        public Action? OnInstall { get; init; }
        public TextReader? Input { get; init; }
        public bool Disposed { get; private set; }
        public List<IReadOnlyList<string>> Started { get; } = [];
        public Dictionary<string, string> ProjectTexts { get; } = [];

        public IEnumerable<string> StartedNames => Started.Select(static a => a[0] == "workload" ? string.Join(' ', a) : $"{a[0]} {PlatformOf(a)}");

        public static string PlatformOf(IReadOnlyList<string> arguments) => Path.GetFileName(Path.GetDirectoryName(arguments[1])!);

        public static Computer Ready()
        {
            var computer = new Computer { Workloads = { "maui-mobile", "wasm-tools" }, Restored = { "android", "ios", "desktop" }, HasSimulators = true };
            computer.InstallAndroid(Sdk, NewJdk);
            return computer;
        }

        public Task<Result> SetupAsync(string? answers, params string[] options) => SetupAsync(answers, CancellationToken.None, options);

        public async Task<Result> SetupAsync(string? answers, CancellationToken ct, params string[] options)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var dependencies = new RunCommandDependencies(
                StreamingRunner: this,
                WorkingDirectory: "/work",
                InteractiveInput: Input ?? (answers is null ? null : new StringReader(answers)));
            int exitCode = await RaviaCliApp.RunAsync(["setup", .. options], output, error, null, null, Runner, Env, null, ct, dependencies);
            string all = output.ToString() + error;
            Assert.DoesNotContain(Started, static a => a.Contains("sudo"));
            Assert.DoesNotContain("Unexpected", all, StringComparison.Ordinal);
            return new Result(exitCode, output.ToString(), error.ToString());
        }

        public void AssertTemporaryProjectsAreGone()
        {
            Assert.NotEmpty(ProjectTexts);
            Assert.All(ProjectTexts.Keys, static project => Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(project)))));
        }

        private void InstallAndroid(string sdk, string jdk)
        {
            // What GetAndroidDependencies of the .NET Android SDK 37.2 lists for a Release build.
            Env.Directories.UnionWith([sdk, sdk + "/platform-tools", sdk + "/cmdline-tools", jdk]);
            Env.Files.Add(sdk + "/platform-tools/" + (Env.IsWindows ? "adb.exe" : "adb"));
            Env.SubDirectories[sdk + "/platforms"] = [sdk + "/platforms/android-37.0"];
            Env.SubDirectories[sdk + "/build-tools"] = [sdk + "/build-tools/37.0.0"];
            string exe = Env.IsWindows ? ".exe" : string.Empty;
            if (!jdk.EndsWith("/real", StringComparison.Ordinal))
            {
                Env.SubDirectories[Path.GetDirectoryName(jdk)!] = [jdk];
                Env.SubDirectories[jdk] = [jdk + "/bin"];
                Env.Files.UnionWith([$"{jdk}/bin/java{exe}", $"{jdk}/bin/javac{exe}"]);
                JavaMajor[$"{jdk}/bin/java{exe}"] = 21;
            }
        }

        private ProcessCommandResult Probe(string file, IReadOnlyList<string> args)
        {
            static ProcessCommandResult Ok(string text) => new(0, text, string.Empty);
            static ProcessCommandResult Failed() => new(1, string.Empty, "failed");
            if (HangingCommand is not null && (args[0] == HangingCommand || Path.GetFileName(file) == HangingCommand))
            {
                throw new OperationCanceledException(); // What the runner does when the time limit is over.
            }

            if (JavaMajor.TryGetValue(file, out int major))
            {
                string home = Path.GetDirectoryName(Path.GetDirectoryName(file))! + "/real";
                return new ProcessCommandResult(0, string.Empty, (args.Count > 1 ? $"    java.home = {home}\n" : string.Empty) + $"openjdk version \"{major}.0.1\" 2026-01-01\n");
            }

            switch (file, args.Count > 0 ? args[0] : string.Empty)
            {
                case ("dotnet", "--list-sdks"):
                    return Ok($"{SdkVersion} [{DotNetRoot}/sdk]\n");
                case ("dotnet", "--version"):
                    return Ok(SdkVersion + "\n");
                case ("dotnet", "workload"):
                    return WorkloadListFails ? Failed() : Ok("Installed Workload Id\n-----\n" + string.Concat(Workloads.Select(static w => $"{w}  11.0.100/11.0.100  SDK\n")));
                case ("dotnet", "restore"):
                    Assert.Contains(args, static a => a.StartsWith("-p:RestoreSources=", StringComparison.Ordinal));
                    Remember(args);
                    return Restored.Contains(PlatformOf(args)) ? Ok(string.Empty) : Failed();
                case ("test", "-w"):
                    Assert.Equal(DotNetRoot, args[1]);
                    return CanWriteDotNet ? Ok(string.Empty) : Failed();
                case ("xcode-select", _):
                    return DeveloperDirectory is null ? Failed() : Ok(DeveloperDirectory + "\n");
                case ("xcodebuild", _):
                    return Ok("Xcode 27.2\n");
                case ("xcrun", _):
                    return Ok(HasSimulators ? """{"runtimes":[{"name":"iOS 27.2","identifier":"iOS-27-2","isAvailable":true}]}""" : """{"runtimes":[]}""");
                default:
                    return file.Contains("adb", StringComparison.Ordinal) ? Ok("Android Debug Bridge version 1.0.41\n") : throw new Win32Exception("not found: " + file);
            }
        }

        private void Remember(IReadOnlyList<string> args) => ProjectTexts[args[1]] = File.ReadAllText(args[1]);

        public IStreamingProcessHandle Start(StreamingProcessStartInfo startInfo, Action<string>? onStdOut = null, Action<string>? onStdErr = null)
        {
            Assert.Equal("dotnet", startInfo.FileName);
            Assert.Equal("/work", startInfo.WorkingDirectory);
            if (FailingVerb == "start")
            {
                throw new Win32Exception("no dotnet");
            }

            IReadOnlyList<string> args = startInfo.Arguments;
            Started.Add(args);
            onStdOut!("output of " + args[0]);
            OnInstall?.Invoke();
            if (args[0] == FailingVerb)
            {
                return new Handle(this, 3);
            }

            switch (args[0])
            {
                case "workload":
                    Workloads.UnionWith(args.Skip(2));
                    break;
                case "restore":
                    Remember(args);
                    Restored.Add(PlatformOf(args));
                    break;
                case "build":
                    Remember(args);
                    string Value(string key) => Uri.UnescapeDataString(args.Single(a => a.StartsWith(key, StringComparison.Ordinal))[key.Length..]);
                    InstallAndroid(Value("-p:AndroidSdkDirectory="), Value("-p:JavaSdkDirectory="));
                    break;
            }

            return new Handle(this, 0);
        }

        private sealed class Handle(Computer computer, int exitCode) : IStreamingProcessHandle
        {
            public int ProcessId => 1;
            public bool HasExited => true;

            public Task<int> WaitForExitAsync(CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(exitCode);
            }

            public void Terminate()
            {
            }

            public ValueTask DisposeAsync()
            {
                computer.Disposed = true;
                return ValueTask.CompletedTask;
            }
        }
    }
}
