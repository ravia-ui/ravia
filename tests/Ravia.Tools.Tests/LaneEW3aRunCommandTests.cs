using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class LaneEW3aRunCommandTests
{
    // -----------------------------------------------------------------------
    // Must-Fail #1: Single-project, split-project, .slnx, WebAssembly-first & arg guards
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_ProjectResolver_SingleSplitAndWebTargets()
    {
        using var tmp = new TempWorkspace();

        // 1. Single-project multi-TFM
        string singleDir = tmp.CreateDir("SingleApp");
        string singleCsproj = tmp.WriteFile(
            "SingleApp/SingleApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <ApplicationId>dev.raviaui.single</ApplicationId>
              </PropertyGroup>
            </Project>
            """);

        var macEnv = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);
        Assert.True(RunProjectResolver.TryResolve(singleCsproj, RunTarget.Auto, macEnv, tmp.Root, out ResolvedRunProject? autoSingle, out _));
        Assert.Equal(RunTarget.MacOs, autoSingle!.Target);
        Assert.Equal("net11.0", autoSingle.TargetFramework);
        Assert.Equal("dev.raviaui.single", autoSingle.ApplicationId);

        Assert.True(RunProjectResolver.TryResolve(singleDir, RunTarget.Ios, macEnv, tmp.Root, out ResolvedRunProject? iosSingle, out _));
        Assert.Equal("net11.0-ios", iosSingle!.TargetFramework);

        Assert.True(RunProjectResolver.TryResolve(singleDir, RunTarget.Android, macEnv, tmp.Root, out ResolvedRunProject? androidSingle, out _));
        Assert.Equal("net11.0-android", androidSingle!.TargetFramework);

        // 2. Split-project (.Desktop / .iOS / .Android / .Web / .Shared) + .slnx + transitive <ProjectReference>
        string libCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.Core/MyApp.Core.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        _ = libCsproj;
        string sharedCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.Shared/MyApp.Shared.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Library</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <ApplicationId>dev.raviaui.split</ApplicationId>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../MyApp.Core/MyApp.Core.csproj" />
              </ItemGroup>
            </Project>
            """);
        string desktopCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.Desktop/MyApp.Desktop.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" /></ItemGroup>
            </Project>
            """);
        string iosCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.iOS/MyApp.iOS.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0-ios</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" /></ItemGroup>
            </Project>
            """);
        string androidCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.Android/MyApp.Android.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0-android</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" /></ItemGroup>
            </Project>
            """);
        string webCsproj = tmp.WriteFile(
            "SplitRoot/MyApp.Web/MyApp.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
              <ItemGroup><ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" /></ItemGroup>
            </Project>
            """);
        string slnxPath = tmp.WriteFile(
            "SplitRoot/MyApp.slnx",
            """
            <Solution>
              <Project Path="MyApp.Desktop/MyApp.Desktop.csproj" />
              <Project Path="MyApp.iOS/MyApp.iOS.csproj" />
              <Project Path="MyApp.Android/MyApp.Android.csproj" />
              <Project Path="MyApp.Web/MyApp.Web.csproj" />
              <Project Path="MyApp.Shared/MyApp.Shared.csproj" />
            </Solution>
            """);

        Assert.True(RunProjectResolver.TryResolve(slnxPath, RunTarget.Ios, macEnv, tmp.Root, out ResolvedRunProject? splitIos, out _));
        Assert.Equal(Path.GetFullPath(iosCsproj), splitIos!.ProjectPath);
        Assert.Equal("dev.raviaui.split", splitIos.ApplicationId);
        // Transitive watch roots must include .iOS, .Shared, AND .Core!
        Assert.Contains(Path.GetDirectoryName(iosCsproj)!, splitIos.WatchRoots);
        Assert.Contains(Path.GetDirectoryName(sharedCsproj)!, splitIos.WatchRoots);
        Assert.Contains(Path.Combine(tmp.Root, "SplitRoot", "MyApp.Core"), splitIos.WatchRoots);

        Assert.True(RunProjectResolver.TryResolve(slnxPath, RunTarget.Android, macEnv, tmp.Root, out ResolvedRunProject? splitAndroid, out _));
        Assert.Equal(Path.GetFullPath(androidCsproj), splitAndroid!.ProjectPath);

        Assert.True(RunProjectResolver.TryResolve(slnxPath, RunTarget.Web, macEnv, tmp.Root, out ResolvedRunProject? splitWeb, out _));
        Assert.Equal(Path.GetFullPath(webCsproj), splitWeb!.ProjectPath);
        Assert.True(splitWeb.IsWebAssembly);

        // Resolving from sibling .Desktop csproj also finds sibling .Web project
        Assert.True(RunProjectResolver.TryResolve(desktopCsproj, RunTarget.Web, macEnv, tmp.Root, out ResolvedRunProject? splitWebFromDesktop, out _));
        Assert.Equal(Path.GetFullPath(webCsproj), splitWebFromDesktop!.ProjectPath);

        // 3. Standalone Browser WASM (TargetFramework=net11.0 + Microsoft.NET.Sdk.WebAssembly) MUST classify as web, NEVER macos!
        string standaloneWasm = tmp.WriteFile(
            "WasmOnly/WasmOnly.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);
        Assert.True(RunProjectResolver.TryResolve(standaloneWasm, RunTarget.Auto, macEnv, tmp.Root, out ResolvedRunProject? wasmAuto, out _));
        Assert.Equal(RunTarget.Web, wasmAuto!.Target);
        Assert.True(wasmAuto.IsWebAssembly);
        Assert.False(RunProjectResolver.TryResolve(standaloneWasm, RunTarget.MacOs, macEnv, tmp.Root, out _, out string? macErr));
        Assert.Contains("No macOS/desktop target", macErr, StringComparison.OrdinalIgnoreCase);

        // 4. Reject missing project (exit 2) and `-- <args>` on android/web (exit 2)
        var runner = new ScriptedProcessRunner();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int missingCode = await RaviaCliApp.RunAsync(
            ["run", Path.Combine(tmp.Root, "DoesNotExist.csproj"), "--dry-run"],
            stdout,
            stderr,
            mcpInput: null,
            mcpOutput: null,
            runner,
            macEnv,
            rasterizerFactory: null);
        Assert.Equal(2, missingCode);

        stderr.GetStringBuilder().Clear();
        int androidArgCode = await RaviaCliApp.RunAsync(
            ["run", singleCsproj, "-t", "android", "--dry-run", "--", "--flag"],
            stdout,
            stderr,
            mcpInput: null,
            mcpOutput: null,
            runner,
            macEnv,
            rasterizerFactory: null);
        Assert.Equal(2, androidArgCode);
        Assert.Contains("not supported for target 'android'", stderr.ToString(), StringComparison.Ordinal);

        stderr.GetStringBuilder().Clear();
        int webArgCode = await RaviaCliApp.RunAsync(
            ["run", standaloneWasm, "-t", "web", "--dry-run", "--", "--flag"],
            stdout,
            stderr,
            mcpInput: null,
            mcpOutput: null,
            runner,
            macEnv,
            rasterizerFactory: null);
        Assert.Equal(2, webArgCode);
        Assert.Contains("not supported for target 'web'", stderr.ToString(), StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Must-Fail #2: --dry-run --json schema for all 4 targets + Release --no-tunnel
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_DryRunJson_AllFourTargets_ValidSchema()
    {
        using var tmp = new TempWorkspace();
        string multiCsproj = tmp.WriteFile(
            "App/App.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <ApplicationId>dev.raviaui.demo</ApplicationId>
              </PropertyGroup>
            </Project>
            """);
        string wasmCsproj = tmp.WriteFile(
            "Web/Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);
        var portProbe = new FakePortProbe(busyPorts: []);
        var streaming = new FakeStreamingProcessRunner();
        var runner = CreateMobileDiscoveryRunner();
        var deps = new RunCommandDependencies(StreamingRunner: streaming, PortProbe: portProbe);

        // macOS Debug --watch
        JsonDocument macDoc = await RunDryJsonAsync(["run", multiCsproj, "-t", "macos", "--watch", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("macos", macDoc.RootElement.GetProperty("target").GetString());
        Assert.Equal("loopback", macDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(5921, macDoc.RootElement.GetProperty("diagnosticsPort").GetInt32());
        Assert.True(macDoc.RootElement.GetProperty("hotReloadEnabled").GetBoolean());

        // macOS Release -> automatically implies --no-tunnel
        JsonDocument relDoc = await RunDryJsonAsync(["run", multiCsproj, "-t", "macos", "-c", "Release", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("Release", relDoc.RootElement.GetProperty("configuration").GetString());
        Assert.Equal("none", relDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(JsonValueKind.Null, relDoc.RootElement.GetProperty("diagnosticsPort").ValueKind);
        Assert.False(relDoc.RootElement.GetProperty("hotReloadEnabled").GetBoolean());

        // iOS Simulator
        JsonDocument simDoc = await RunDryJsonAsync(["run", multiCsproj, "-t", "ios", "--device", "iPhone 16 Pro", "--watch", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("ios", simDoc.RootElement.GetProperty("target").GetString());
        Assert.Equal("simulator", simDoc.RootElement.GetProperty("iosLaunchMode").GetString());
        Assert.Equal("loopback", simDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(5921, simDoc.RootElement.GetProperty("diagnosticsPort").GetInt32());

        // iOS Physical USB
        JsonDocument usbDoc = await RunDryJsonAsync(["run", multiCsproj, "-t", "ios", "--device", "usb", "--watch", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("ios", usbDoc.RootElement.GetProperty("target").GetString());
        Assert.Equal("usb", usbDoc.RootElement.GetProperty("iosLaunchMode").GetString());
        Assert.Equal("iproxy", usbDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(5921, usbDoc.RootElement.GetProperty("deviceDiagnosticsPort").GetInt32());

        // Android
        JsonDocument andDoc = await RunDryJsonAsync(["run", multiCsproj, "-t", "android", "--watch", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("android", andDoc.RootElement.GetProperty("target").GetString());
        Assert.Equal("adb-forward", andDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(5921, andDoc.RootElement.GetProperty("diagnosticsPort").GetInt32());
        Assert.Equal(5921, andDoc.RootElement.GetProperty("deviceDiagnosticsPort").GetInt32());

        // Web Debug -> tunnelMode: "web-relay", diagnosticsPort: 5921; --no-tunnel -> "none", null
        JsonDocument webDoc = await RunDryJsonAsync(["run", wasmCsproj, "-t", "web", "--watch", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("web", webDoc.RootElement.GetProperty("target").GetString());
        Assert.Equal("web-relay", webDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(5921, webDoc.RootElement.GetProperty("diagnosticsPort").GetInt32());

        JsonDocument webNoTunnelDoc = await RunDryJsonAsync(["run", wasmCsproj, "-t", "web", "--no-tunnel", "--dry-run", "--json"], runner, env, deps);
        Assert.Equal("none", webNoTunnelDoc.RootElement.GetProperty("tunnelMode").GetString());
        Assert.Equal(JsonValueKind.Null, webNoTunnelDoc.RootElement.GetProperty("diagnosticsPort").ValueKind);

        // iPhone NativeAOT needs `dotnet publish`: a physical iPhone in Release publishes, everything else builds.
        Assert.Contains("-p:BuildIpa=false", await PlannedDotNetAsync("usb", "Release", "publish"));
        Assert.DoesNotContain("-p:BuildIpa=false", await PlannedDotNetAsync("usb", "Debug", "build"));
        Assert.DoesNotContain("-p:BuildIpa=false", await PlannedDotNetAsync("iPhone 16 Pro", "Release", "build"));

        async Task<string[]> PlannedDotNetAsync(string device, string configuration, string verb)
        {
            using JsonDocument doc = await RunDryJsonAsync(["run", multiCsproj, "-t", "ios", "--device", device, "-c", configuration, "--dry-run", "--json"], runner, env, deps);
            JsonElement dotnet = Assert.Single(
                doc.RootElement.GetProperty("commands").EnumerateArray(),
                static c => c.GetProperty("fileName").GetString() == "dotnet");
            string[] args = [.. dotnet.GetProperty("arguments").EnumerateArray().Select(static a => a.GetString()!)];
            Assert.Equal(verb, args[0]);
            return args;
        }

        // Zero streaming build/launch processes spawned in --dry-run!
        Assert.Empty(streaming.Started);
        Assert.DoesNotContain(runner.Invocations, static c => c.FileName == "dotnet");
    }

    // -----------------------------------------------------------------------
    // Must-Fail #3: macOS port probing, dotnet watch vs dotnet run, stdin redirect & cancel
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_MacOs_PortProbe_WatchAndLogStream()
    {
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "MacApp/MacApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);
        var runner = new ScriptedProcessRunner();

        // 1. Busy 5921 -> auto-probes 5922; --watch uses `dotnet watch --non-interactive run` with RedirectStandardInput=true
        var busyProbe = new FakePortProbe(busyPorts: [5921]);
        var streamingWatch = new FakeStreamingProcessRunner(
            stdoutLines: ["[app] started on 5922"],
            waitUntilCanceled: true);
        using var watchCts = new CancellationTokenSource();
        var watchDeps = new RunCommandDependencies(StreamingRunner: streamingWatch, PortProbe: busyProbe);

        using var watchOut = new StringWriter();
        using var watchErr = new StringWriter();
        Task<int> watchTask = RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "macos", "--watch", "--non-interactive", "--", "--demo"],
            watchOut,
            watchErr,
            null,
            null,
            runner,
            env,
            null,
            watchCts.Token,
            watchDeps);

        await streamingWatch.FirstStartedTask.WaitAsync(TimeSpan.FromSeconds(5));
        watchCts.Cancel();
        int watchExit = await watchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, watchExit);
        Assert.Single(streamingWatch.Started);
        StreamingProcessStartInfo psi = streamingWatch.Started[0].StartInfo;
        Assert.Equal("dotnet", psi.FileName);
        Assert.True(psi.RedirectStandardInput);
        Assert.Equal("watch", psi.Arguments[0]);
        Assert.Equal("--non-interactive", psi.Arguments[1]);
        Assert.Equal("run", psi.Arguments[2]);
        Assert.Contains("--", psi.Arguments);
        Assert.Contains("--demo", psi.Arguments);
        Assert.Equal("5922", psi.Environment!["RAVIA_DIAGNOSTICS_PORT"]);
        Assert.Equal("true", psi.Environment["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"]);
        Assert.Contains("[app] started on 5922", watchOut.ToString(), StringComparison.Ordinal);
        Assert.True(streamingWatch.Started[0].Terminated);

        // 2. --no-watch uses `dotnet run`
        var streamingOneShot = new FakeStreamingProcessRunner(exitCode: 0, stdoutLines: ["one-shot-ok"]);
        var oneShotDeps = new RunCommandDependencies(StreamingRunner: streamingOneShot, PortProbe: new FakePortProbe([]));
        using var oneOut = new StringWriter();
        using var oneErr = new StringWriter();
        int oneExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "macos", "--no-watch", "--non-interactive"],
            oneOut,
            oneErr,
            null,
            null,
            runner,
            env,
            null,
            CancellationToken.None,
            oneShotDeps);
        Assert.Equal(0, oneExit);
        Assert.Equal("run", streamingOneShot.Started[0].StartInfo.Arguments[0]);
        Assert.Contains("one-shot-ok", oneOut.ToString(), StringComparison.Ordinal);

        // 3. Explicit --port busy -> fails fast with exit code 1
        using var failOut = new StringWriter();
        using var failErr = new StringWriter();
        int busyExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "macos", "--port", "5921", "--non-interactive"],
            failOut,
            failErr,
            null,
            null,
            runner,
            env,
            null,
            CancellationToken.None,
            new RunCommandDependencies(StreamingRunner: streamingOneShot, PortProbe: new FakePortProbe([5921])));
        Assert.Equal(1, busyExit);
        Assert.Contains("5921", failErr.ToString(), StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Must-Fail #4: Android State=="device", unquoted AdbTarget, forward hostPort->5921, logcat -T 1 & finally removal
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_Android_DeployForwardLogcat_And_UnauthorizedGuard()
    {
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "AndApp/AndApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-android</TargetFramework>
                <ApplicationId>dev.raviaui.andapp</ApplicationId>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);

        // 1. Unauthorized device surfaces explicit actionable error
        var unauthRunner = new ScriptedProcessRunner();
        unauthRunner.When("adb", "devices", new ProcessCommandResult(0, "List of devices attached\nemulator-5554 unauthorized\n", string.Empty));
        using var unauthOut = new StringWriter();
        using var unauthErr = new StringWriter();
        int unauthExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "android", "--device", "emulator-5554", "--non-interactive"],
            unauthOut,
            unauthErr,
            null,
            null,
            unauthRunner,
            env,
            null);
        Assert.Equal(1, unauthExit);
        Assert.Contains("unauthorized", unauthErr.ToString(), StringComparison.OrdinalIgnoreCase);

        // 2. Offline device surfaces explicit error
        var offlineRunner = new ScriptedProcessRunner();
        offlineRunner.When("adb", "devices", new ProcessCommandResult(0, "List of devices attached\nemulator-5556 offline\n", string.Empty));
        using var offOut = new StringWriter();
        using var offErr = new StringWriter();
        int offExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "android", "--non-interactive"],
            offOut,
            offErr,
            null,
            null,
            offlineRunner,
            env,
            null);
        Assert.Equal(1, offExit);
        Assert.Contains("offline", offErr.ToString(), StringComparison.OrdinalIgnoreCase);

        // 3. Full Android run with busy 5921 -> forwards 5922->5921, unquoted -p:AdbTarget=-s emulator-5554, logcat -T 1, ALWAYS removes forward in finally on cancel
        var runner = new ScriptedProcessRunner();
        runner.When("adb", "devices", new ProcessCommandResult(
            0,
            "List of devices attached\nemulator-9999 offline\nemulator-5554 device product:sdk_gphone model:Pixel_9 transport_id:2\n",
            string.Empty));
        runner.DefaultResult = new ProcessCommandResult(0, "Build succeeded.", string.Empty);

        var streaming = new FakeStreamingProcessRunner(stdoutLines: ["I/Ravia: frame ok"], waitUntilCanceled: true);
        using var cts = new CancellationTokenSource();
        var deps = new RunCommandDependencies(
            StreamingRunner: streaming,
            PortProbe: new FakePortProbe(busyPorts: [5921]));

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Task<int> runTask = RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "android", "--non-interactive"],
            stdout,
            stderr,
            null,
            null,
            runner,
            env,
            null,
            cts.Token,
            deps);

        await streaming.FirstStartedTask.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        int exit = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, exit);

        // Verify unquoted -p:AdbTarget=-s emulator-5554
        RecordedInvocation buildCall = Assert.Single(runner.Invocations, static c => c.FileName == "dotnet");
        Assert.Contains("-t:Install", buildCall.Arguments);
        Assert.Contains("-p:AdbTarget=-s emulator-5554", buildCall.Arguments);
        Assert.DoesNotContain(buildCall.Arguments, static a => a.Contains('"', StringComparison.Ordinal));

        // Verify hostPort(5922) -> devicePort(5921) forward
        RecordedInvocation forwardCall = Assert.Single(
            runner.Invocations,
            static c => c.FileName == "adb" && c.Arguments.Contains("forward") && !c.Arguments.Contains("--remove"));
        Assert.Equal(["-s", "emulator-5554", "forward", "tcp:5922", "tcp:5921"], forwardCall.Arguments);

        // Verify monkey launch
        RecordedInvocation monkeyCall = Assert.Single(runner.Invocations, static c => c.FileName == "adb" && c.Arguments.Contains("monkey"));
        Assert.Equal(["-s", "emulator-5554", "shell", "monkey", "-p", "dev.raviaui.andapp", "-c", "android.intent.category.LAUNCHER", "1"], monkeyCall.Arguments);

        // Verify bounded logcat -T 1
        Assert.Single(streaming.Started);
        Assert.Equal("adb", streaming.Started[0].StartInfo.FileName);
        Assert.Equal(["-s", "emulator-5554", "logcat", "-T", "1"], streaming.Started[0].StartInfo.Arguments);

        // Verify guaranteed finally removal of tcp:5922 even after cancellation!
        RecordedInvocation removeCall = Assert.Single(
            runner.Invocations,
            static c => c.FileName == "adb" && c.Arguments.Contains("--remove"));
        Assert.Equal(["-s", "emulator-5554", "forward", "--remove", "tcp:5922"], removeCall.Arguments);
    }

    // -----------------------------------------------------------------------
    // Must-Fail #5: iOS Simulator bootstatus -b + host-arch RID + --no-logs, Physical USB + iproxy, & non-macOS OS guard
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_Ios_SimulatorBootStatus_PhysicalUsb_And_OsGuard()
    {
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "IosApp/IosApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <ApplicationId>dev.raviaui.iosapp</ApplicationId>
              </PropertyGroup>
            </Project>
            """);

        // Create built .app + Info.plist under bin/Debug/net11.0-ios/iossimulator-x64 to verify Info.plist CFBundleIdentifier discovery
        string appDir = tmp.CreateDir("IosApp/bin/Debug/net11.0-ios/iossimulator-x64/IosApp.app");
        tmp.WriteFile(
            "IosApp/bin/Debug/net11.0-ios/iossimulator-x64/IosApp.app/Info.plist",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0">
            <dict>
              <key>CFBundleIdentifier</key>
              <string>dev.raviaui.iosapp.plist</string>
            </dict>
            </plist>
            """);

        // 1. Non-macOS host MUST reject -t ios and -t macos with exit code 1
        var linuxEnv = new FakeDoctorEnv(isMacOs: false, isLinux: true, arch: Architecture.X64);
        using var osOut = new StringWriter();
        using var osErr = new StringWriter();
        int linuxIosCode = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "ios", "--dry-run"],
            osOut, osErr, null, null, new ScriptedProcessRunner(), linuxEnv, null);
        Assert.Equal(1, linuxIosCode);
        Assert.Contains("macOS", osErr.ToString(), StringComparison.OrdinalIgnoreCase);

        osErr.GetStringBuilder().Clear();
        int linuxMacCode = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "macos", "--dry-run"],
            osOut, osErr, null, null, new ScriptedProcessRunner(), linuxEnv, null);
        Assert.Equal(1, linuxMacCode);

        // 2. iOS Simulator (Shutdown) on x64 macOS -> iossimulator-x64, simctl boot + bootstatus -b, --terminate-running-process, --no-logs omits --console-pty
        var x64MacEnv = new FakeDoctorEnv(isMacOs: true, arch: Architecture.X64);
        var simRunner = CreateMobileDiscoveryRunner(simState: "Shutdown");
        var simStreaming = new FakeStreamingProcessRunner(exitCode: 0);
        var simDeps = new RunCommandDependencies(StreamingRunner: simStreaming, PortProbe: new FakePortProbe([]));
        using var simOut = new StringWriter();
        using var simErr = new StringWriter();
        int simExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "ios", "--device", "iPhone 16 Pro", "--no-logs", "--non-interactive", "--", "--extra"],
            simOut, simErr, null, null, simRunner, x64MacEnv, null, CancellationToken.None, simDeps);
        Assert.Equal(0, simExit);

        RecordedInvocation simBuild = Assert.Single(simRunner.Invocations, static c => c.FileName == "dotnet");
        Assert.Contains("iossimulator-x64", simBuild.Arguments);
        Assert.Contains(simRunner.Invocations, static c => c.FileName == "xcrun" && c.Arguments.SequenceEqual(["simctl", "boot", "SIM-UDID-1"]));
        Assert.Contains(simRunner.Invocations, static c => c.FileName == "xcrun" && c.Arguments.SequenceEqual(["simctl", "bootstatus", "SIM-UDID-1", "-b"]));
        Assert.Contains(simRunner.Invocations, c => c.FileName == "xcrun" && c.Arguments[0] == "simctl" && c.Arguments[1] == "install" && c.Arguments[3] == appDir);

        StreamingProcessStartInfo simLaunch = Assert.Single(simStreaming.Started).StartInfo;
        Assert.Equal("xcrun", simLaunch.FileName);
        Assert.Contains("--terminate-running-process", simLaunch.Arguments);
        Assert.DoesNotContain("--console-pty", simLaunch.Arguments);
        Assert.Contains("dev.raviaui.iosapp.plist", simLaunch.Arguments);
        Assert.Contains("--extra", simLaunch.Arguments);
        Assert.Equal("5921", simLaunch.Environment!["SIMCTL_CHILD_RAVIA_DIAGNOSTICS_PORT"]);

        // 3. Physical iOS USB -> ios-arm64, devicectl install/launch with DEVICECTL_CHILD_RAVIA_DIAGNOSTICS_PORT=5921, iproxy hostPort(5922):5921 disposed cleanly
        var armMacEnv = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);
        var usbRunner = CreateMobileDiscoveryRunner();
        var usbStreaming = new FakeStreamingProcessRunner(exitCode: 0);
        bool iproxyCanceled = false;
        int iproxyLocal = 0;
        int iproxyDevice = 0;
        string? iproxyUdid = null;

        var usbDeps = new RunCommandDependencies(
            StreamingRunner: usbStreaming,
            PortProbe: new FakePortProbe(busyPorts: [5921]),
            IosUsbTunnelStarter: (localPort, devicePort, udid, _, token) =>
            {
                iproxyLocal = localPort;
                iproxyDevice = devicePort;
                iproxyUdid = udid;
                var tunnelRunner = new LongLivedTunnelRunner(() => iproxyCanceled = true);
                return IosTunnelHelper.StartIosUsbTunnelAsync(localPort, devicePort, udid, tunnelRunner, token);
            });

        using var usbOut = new StringWriter();
        using var usbErr = new StringWriter();
        int usbExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "ios", "--device", "usb", "--non-interactive"],
            usbOut, usbErr, null, null, usbRunner, armMacEnv, null, CancellationToken.None, usbDeps);
        Assert.Equal(0, usbExit);

        RecordedInvocation usbBuild = Assert.Single(usbRunner.Invocations, static c => c.FileName == "dotnet");
        Assert.Contains("ios-arm64", usbBuild.Arguments);
        Assert.Contains(usbRunner.Invocations, static c => c.FileName == "xcrun" && c.Arguments[0] == "devicectl" && c.Arguments[2] == "install");

        Assert.Equal(5922, iproxyLocal);
        Assert.Equal(5921, iproxyDevice);
        Assert.Equal("00008130-00123456", iproxyUdid);
        Assert.True(iproxyCanceled);

        StreamingProcessStartInfo usbLaunch = Assert.Single(usbStreaming.Started).StartInfo;
        Assert.Equal("xcrun", usbLaunch.FileName);
        Assert.Contains("--terminate-existing", usbLaunch.Arguments);
        Assert.Contains("--console", usbLaunch.Arguments);
        Assert.Equal("5921", usbLaunch.Environment!["DEVICECTL_CHILD_RAVIA_DIAGNOSTICS_PORT"]);
        Assert.Equal("build", usbBuild.Arguments[0]);

        // 4. Release on a physical iPhone publishes, because `dotnet build` never uses NativeAOT there.
        var releaseRunner = CreateMobileDiscoveryRunner();
        int releaseExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "ios", "--device", "usb", "-c", "Release", "--non-interactive"],
            usbOut, usbErr, null, null, releaseRunner, armMacEnv, null, CancellationToken.None,
            new RunCommandDependencies(StreamingRunner: new FakeStreamingProcessRunner(exitCode: 0), PortProbe: new FakePortProbe(busyPorts: [])));
        Assert.Equal(0, releaseExit);
        RecordedInvocation release = Assert.Single(releaseRunner.Invocations, static c => c.FileName == "dotnet");
        Assert.Equal("publish", release.Arguments[0]);
        Assert.Contains("-p:BuildIpa=false", release.Arguments);
        Assert.Contains("-p:RaviaTargets=ios", release.Arguments);
        Assert.DoesNotContain("-p:EnableCodeSigning=false", release.Arguments);
    }

    // -----------------------------------------------------------------------
    // Edge-case coverage: Options validation, help, ValidateSafeIdentifier, AndroidManifest fallback
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW3a_OptionsValidation_Help_And_PublicSafeIdentifierGuard()
    {
        // Public MobileDiagnosticsHelper.ValidateSafeIdentifier checks
        MobileDiagnosticsHelper.ValidateSafeIdentifier("emulator-5554", "serial", allowColon: true);
        MobileDiagnosticsHelper.ValidateSafeIdentifier("127.0.0.1:5555", "serial", allowColon: true);
        Assert.Throws<ArgumentException>(() => MobileDiagnosticsHelper.ValidateSafeIdentifier("-rf", "serial"));
        Assert.Throws<ArgumentException>(() => MobileDiagnosticsHelper.ValidateSafeIdentifier("bad value", "serial"));

        // Option parser edge cases
        Assert.False(RunOptionsParser.TryParse(["--port", "0"], out _, out string? portErr));
        Assert.Contains("1 and 65535", portErr, StringComparison.Ordinal);
        Assert.False(RunOptionsParser.TryParse(["-t", "palm-os"], out _, out string? targetErr));
        Assert.Contains("Unsupported --target", targetErr, StringComparison.Ordinal);
        Assert.False(RunOptionsParser.TryParse(["-c", "Staging"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["--device", "-evil"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["--device", "bad\0name"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["--unknown-flag"], out _, out _));
        Assert.False(RunOptionsParser.TryParse(["projA", "projB"], out _, out _));

        // --help exits 0
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int helpExit = await RaviaCliApp.RunAsync(["run", "--help"], stdout, stderr);
        Assert.Equal(0, helpExit);
        Assert.Contains("ravia run [project]", stdout.ToString(), StringComparison.Ordinal);

        // Human-readable --dry-run (without --json)
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "HumanApp/HumanApp.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        stdout.GetStringBuilder().Clear();
        int humanExit = await RaviaCliApp.RunAsync(
            ["run", csproj, "-t", "macos", "--dry-run"],
            stdout, stderr, null, null, new ScriptedProcessRunner(),
            new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64),
            null, CancellationToken.None,
            new RunCommandDependencies(PortProbe: new FakePortProbe([])));
        Assert.Equal(0, humanExit);
        Assert.Contains("Commands:", stdout.ToString(), StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Helpers & Test Doubles
    // -----------------------------------------------------------------------

    private static async Task<JsonDocument> RunDryJsonAsync(
        string[] args,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        RunCommandDependencies deps)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(args, stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
        Assert.True(exit == 0, $"Expected exit 0 but got {exit}. stderr: {stderr}");
        return JsonDocument.Parse(stdout.ToString());
    }

    private static ScriptedProcessRunner CreateMobileDiscoveryRunner(string simState = "Booted")
    {
        var runner = new ScriptedProcessRunner { DefaultResult = new ProcessCommandResult(0, string.Empty, string.Empty) };
        runner.When("adb", "devices", new ProcessCommandResult(
            0,
            "List of devices attached\nemulator-5554 device product:sdk_gphone model:Pixel_9 transport_id:1\n",
            string.Empty));
        runner.When("xcrun", "simctl", new ProcessCommandResult(
            0,
            $$"""
            {
              "devices": {
                "com.apple.CoreSimulator.SimRuntime.iOS-18-2": [
                  { "udid": "SIM-UDID-1", "name": "iPhone 16 Pro", "state": "{{simState}}", "isAvailable": true }
                ]
              }
            }
            """,
            string.Empty),
            argContains: "list");
        runner.When("xcrun", "devicectl", new ProcessCommandResult(
            0,
            """
            {
              "result": {
                "devices": [
                  {
                    "properties": {
                      "udid": "00008130-00123456",
                      "name": "Pawel iPhone",
                      "marketingName": "iPhone 16 Pro",
                      "platform": "iOS",
                      "transportType": "wired"
                    }
                  }
                ]
              }
            }
            """,
            string.Empty),
            argContains: "list");
        return runner;
    }

    private sealed record RecordedInvocation(string FileName, IReadOnlyList<string> Arguments);

    private sealed class ScriptedProcessRunner : IProcessCommandRunner
    {
        private readonly List<(string FileName, string FirstArg, string? ArgContains, ProcessCommandResult Result)> _rules = new();

        public List<RecordedInvocation> Invocations { get; } = new();
        public ProcessCommandResult DefaultResult { get; set; } = new(0, string.Empty, string.Empty);

        public void When(string fileName, string firstArg, ProcessCommandResult result, string? argContains = null) =>
            _rules.Add((fileName, firstArg, argContains, result));

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Invocations.Add(new RecordedInvocation(fileName, arguments.ToArray()));
            for (int i = 0; i < _rules.Count; i++)
            {
                var r = _rules[i];
                if (string.Equals(r.FileName, fileName, StringComparison.OrdinalIgnoreCase) &&
                    arguments.Count > 0 &&
                    string.Equals(arguments[0], r.FirstArg, StringComparison.OrdinalIgnoreCase) &&
                    (r.ArgContains is null || arguments.Contains(r.ArgContains, StringComparer.OrdinalIgnoreCase)))
                {
                    return Task.FromResult(r.Result);
                }
            }

            return Task.FromResult(DefaultResult);
        }
    }

    private sealed class LongLivedTunnelRunner(Action onCancel) : IProcessCommandRunner
    {
        public async Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                onCancel();
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        }
    }

    private sealed class FakeStreamingProcessRunner(
        int exitCode = 0,
        string[]? stdoutLines = null,
        bool waitUntilCanceled = false) : IStreamingProcessRunner
    {
        private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<FakeStreamingHandle> Started { get; } = new();
        public Task FirstStartedTask => _firstStarted.Task;

        public IStreamingProcessHandle Start(StreamingProcessStartInfo startInfo, Action<string>? onStdOut = null, Action<string>? onStdErr = null)
        {
            var handle = new FakeStreamingHandle(startInfo, exitCode, waitUntilCanceled);
            Started.Add(handle);
            if (stdoutLines is not null)
            {
                for (int i = 0; i < stdoutLines.Length; i++)
                {
                    onStdOut?.Invoke(stdoutLines[i]);
                }
            }

            _firstStarted.TrySetResult();
            return handle;
        }
    }

    private sealed class FakeStreamingHandle(
        StreamingProcessStartInfo startInfo,
        int exitCode,
        bool waitUntilCanceled) : IStreamingProcessHandle
    {
        public StreamingProcessStartInfo StartInfo { get; } = startInfo;
        public int ProcessId => 4242;
        public bool HasExited { get; private set; }
        public bool Terminated { get; private set; }

        public async Task<int> WaitForExitAsync(CancellationToken ct = default)
        {
            if (waitUntilCanceled)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Terminate();
                    throw;
                }
            }

            HasExited = true;
            return exitCode;
        }

        public void Terminate()
        {
            Terminated = true;
            HasExited = true;
        }

        public ValueTask DisposeAsync()
        {
            Terminate();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakePortProbe(int[] busyPorts) : ILoopbackPortProbe
    {
        private readonly HashSet<int> _busy = new(busyPorts);

        public bool IsPortAvailable(int port) => !_busy.Contains(port);

        public int? FindAvailablePort(int startPort = RaviaDiagnosticsAgent.DefaultPort, int endPort = RaviaDiagnosticsAgent.DefaultPort + 9)
        {
            for (int p = startPort; p <= endPort; p++)
            {
                if (IsPortAvailable(p))
                {
                    return p;
                }
            }

            return null;
        }
    }

    private sealed class FakeDoctorEnv(
        bool isMacOs,
        bool isLinux = false,
        bool isWindows = false,
        Architecture arch = Architecture.Arm64) : IDoctorEnvironment
    {
        public bool IsMacOS => isMacOs;
        public bool IsLinux => isLinux;
        public bool IsWindows => isWindows;
        public string OsDisplayName => isMacOs ? "macOS" : isLinux ? "Linux" : "Windows";
        public Architecture ProcessArchitecture => arch;
        public string HomeDirectory => "/tmp";
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }

    private sealed class TempWorkspace : IDisposable
    {
        public string Root { get; }

        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "ravia-e3a-" + Guid.NewGuid().ToString("N")[..10]);
            Directory.CreateDirectory(Root);
        }

        public string CreateDir(string relative)
        {
            string full = Path.Combine(Root, relative);
            Directory.CreateDirectory(full);
            return full;
        }

        public string WriteFile(string relative, string content)
        {
            string full = Path.Combine(Root, relative);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(full, content);
            return full;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup races.
            }
        }
    }

    [Fact]
    public async Task LaneEW3a_CliFlags_FallbackManifests_And_HotReloadTokens()
    {
        using var tmp = new TempWorkspace();
        string andProj = tmp.WriteFile(
            "FallbackAnd/FallbackAnd.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-android</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        _ = tmp.WriteFile(
            "FallbackAnd/AndroidManifest.xml",
            """<manifest package="dev.raviaui.fallback.and" />""");

        string iosProj = tmp.WriteFile(
            "FallbackIos/FallbackIos.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-ios</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        _ = tmp.WriteFile(
            "FallbackIos/Info.plist",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict><key>CFBundleIdentifier</key><string>dev.raviaui.fallback.ios</string></dict></plist>
            """);

        var env = new FakeDoctorEnv(isMacOs: true, arch: Architecture.Arm64);

        // 1. --help, unknown option, and human-readable --dry-run / --list-devices
        using var helpOut = new StringWriter();
        using var helpErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["run", "--help"], helpOut, helpErr, null, null, new ScriptedProcessRunner(), env, null));
        Assert.Contains("--watch", helpOut.ToString(), StringComparison.Ordinal);

        using var badOut = new StringWriter();
        using var badErr = new StringWriter();
        Assert.Equal(2, await RaviaCliApp.RunAsync(["run", "--bogus-flag"], badOut, badErr, null, null, new ScriptedProcessRunner(), env, null));

        var listRunner = new ScriptedProcessRunner();
        listRunner.When("adb", "devices", new ProcessCommandResult(0, "List of devices attached\nemulator-5554 device model:Pixel_9\n", string.Empty));
        listRunner.When("xcrun", "simctl", new ProcessCommandResult(0, "{\"devices\":{\"com.apple.CoreSimulator.SimRuntime.iOS-18-0\":[{\"udid\":\"SIM-1\",\"name\":\"iPhone 16\",\"state\":\"Booted\",\"isAvailable\":true}]}}", string.Empty));
        using var dryIosOut = new StringWriter();
        using var dryIosErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["run", iosProj, "-t", "ios", "--dry-run"], dryIosOut, dryIosErr, null, null, listRunner, env, null));
        Assert.Contains("SIM-1", dryIosOut.ToString(), StringComparison.Ordinal);

        using var emptyDevOut = new StringWriter();
        using var emptyDevErr = new StringWriter();
        Assert.Equal(2, await RaviaCliApp.RunAsync(["run", andProj, "-t", "android", "--device", ""], emptyDevOut, emptyDevErr, null, null, listRunner, env, null));

        using var dryAndOut = new StringWriter();
        using var dryAndErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["run", andProj, "-t", "android", "--dry-run"], dryAndOut, dryAndErr, null, null, listRunner, env, null));
        Assert.Contains("android", dryAndOut.ToString(), StringComparison.OrdinalIgnoreCase);

        // 2. Android fallback manifest + failing dotnet build surfaces exit code 1
        var failAndRunner = new ScriptedProcessRunner();
        failAndRunner.When("adb", "devices", new ProcessCommandResult(0, "List of devices attached\nemulator-5554 device model:Pixel_9\n", string.Empty));
        failAndRunner.When("dotnet", "build", new ProcessCommandResult(1, string.Empty, "build error"));
        using var failAndOut = new StringWriter();
        using var failAndErr = new StringWriter();
        Assert.Equal(1, await RaviaCliApp.RunAsync(["run", andProj, "-t", "android", "--non-interactive"], failAndOut, failAndErr, null, null, failAndRunner, env, null));

        // 3. iOS Info.plist fallback + failing build surfaces exit code 1
        var failIosRunner = new ScriptedProcessRunner();
        failIosRunner.When("xcrun", "simctl", new ProcessCommandResult(0, "{\"devices\":{\"com.apple.CoreSimulator.SimRuntime.iOS-18-0\":[{\"udid\":\"SIM-1\",\"name\":\"iPhone 16\",\"state\":\"Booted\",\"isAvailable\":true}]}}", string.Empty));
        failIosRunner.When("dotnet", "build", new ProcessCommandResult(1, string.Empty, "ios build error"));
        using var failIosOut = new StringWriter();
        using var failIosErr = new StringWriter();
        Assert.Equal(1, await RaviaCliApp.RunAsync(["run", iosProj, "-t", "ios", "--non-interactive"], failIosOut, failIosErr, null, null, failIosRunner, env, null));

        // 4. RaviaDiagnosticsAgent.TryBuildResettableSourcePatch scalar family reset coverage
        string[] resettablePairs =
        [
            "p-4|p-2",
            "px-4 py-2|px-1",
            "pt-2 pr-2 pb-2 pl-2|p-0",
            "m-4 mx-2 my-1|m-1",
            "gap-4 gap-x-2 gap-y-1|gap-2",
            "rounded-lg|rounded-none",
            "opacity-50|opacity-100",
            "w-32 h-16|w-40",
            "bg-surface text-accent border-2 border-accent|bg-accent text-primary border",
        ];
        foreach (string pair in resettablePairs)
        {
            string[] parts = pair.Split('|');
            Assert.True(
                RaviaDiagnosticsAgent.TryBuildResettableSourcePatch(parts[0], parts[1], out _, out StyleOverridePatch? patch, out _, out string? reason),
                $"Expected resettable patch for '{pair}', got reason: {reason}");
            Assert.NotNull(patch);
        }

        // Removing a variant or unsupported token rejects fast-patch
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("hover:bg-accent p-2", "p-2", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2", "p-2 hover:bg-accent", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("flex-row p-2", "p-2", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("p-2", "p-2 flex-row", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("bg-gradient-to-r p-2", "p-2", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("border-solid p-2", "p-2", out _, out _, out _, out _));
        Assert.False(RaviaDiagnosticsAgent.TryBuildResettableSourcePatch("text-clip p-2", "p-2", out _, out _, out _, out _));

        // 5. RunDeviceSelector iOS + Android selector branches (usb, booted, udid, unknown, empty, physical fallback)
        var simJson = """
            {"devices":{"com.apple.CoreSimulator.SimRuntime.iOS-18-0":[
              {"udid":"SIM-BOOT","name":"iPhone 16 Pro","state":"Booted","isAvailable":true},
              {"udid":"SIM-SHUT","name":"iPhone 16","state":"Shutdown","isAvailable":true}
            ]}}
            """;
        var usbJson = """
            {"result":{"devices":[
              {"identifier":"USB-1","deviceProperties":{"name":"Pawel iPhone"},"hardwareProperties":{"udid":"USB-UDID-1","productType":"iPhone17,1"},"connectionProperties":{"transportType":"wired"}}
            ]}}
            """;
        var iosDevRunner = new ScriptedProcessRunner();
        iosDevRunner.When("xcrun", "simctl", new ProcessCommandResult(0, simJson, string.Empty));
        iosDevRunner.When("xcrun", "devicectl", new ProcessCommandResult(0, usbJson, string.Empty));

        foreach (string q in new[] { "booted", "SIM-SHUT", "iPhone 16", "usb", "USB-UDID-1", "missing-dev" })
        {
            using var o = new StringWriter();
            using var e = new StringWriter();
            int code = await RaviaCliApp.RunAsync(["run", iosProj, "-t", "ios", "--device", q, "--dry-run"], o, e, null, null, iosDevRunner, env, null);
            if (q == "missing-dev") Assert.Equal(1, code);
            else Assert.Equal(0, code);
        }

        // Empty iOS device list -> exit 1
        var emptyIosRunner = new ScriptedProcessRunner();
        emptyIosRunner.When("xcrun", "simctl", new ProcessCommandResult(0, "{\"devices\":{}}", string.Empty));
        emptyIosRunner.When("xcrun", "devicectl", new ProcessCommandResult(0, "{\"result\":{\"devices\":[]}}", string.Empty));
        using var noIosOut = new StringWriter();
        using var noIosErr = new StringWriter();
        Assert.Equal(1, await RaviaCliApp.RunAsync(["run", iosProj, "-t", "ios", "--dry-run"], noIosOut, noIosErr, null, null, emptyIosRunner, env, null));

        // Empty Android device list & multi-device query branches (serial, model, emulator, missing)
        var emptyAndRunner = new ScriptedProcessRunner();
        emptyAndRunner.When("adb", "devices", new ProcessCommandResult(0, "List of devices attached\n\n", string.Empty));
        using var noAndOut = new StringWriter();
        using var noAndErr = new StringWriter();
        Assert.Equal(1, await RaviaCliApp.RunAsync(["run", andProj, "-t", "android", "--dry-run"], noAndOut, noAndErr, null, null, emptyAndRunner, env, null));

        var multiAndRunner = new ScriptedProcessRunner();
        multiAndRunner.When("adb", "devices", new ProcessCommandResult(
            0,
            "List of devices attached\nemulator-5554 device product:sdk model:Pixel_9\nR5CT1234 device product:dm1q model:SM_S911B\n",
            string.Empty));
        foreach (string q in new[] { "R5CT1234", "SM_S911B", "emulator-5554", "no-such-device" })
        {
            using var ao = new StringWriter();
            using var ae = new StringWriter();
            int code = await RaviaCliApp.RunAsync(["run", andProj, "-t", "android", "--device", q, "--dry-run"], ao, ae, null, null, multiAndRunner, env, null);
            if (q == "no-such-device") Assert.Equal(1, code);
            else Assert.Equal(0, code);
        }

        // 6. RunProjectResolver: Directory.Build.props TFM inheritance, auto-target inference, and error paths
        string libProj = tmp.WriteFile(
            "MyLib/MyLib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Library</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        using var libOut = new StringWriter();
        using var libErr = new StringWriter();
        Assert.Equal(2, await RaviaCliApp.RunAsync(["run", Path.GetDirectoryName(libProj)!, "--dry-run"], libOut, libErr, null, null, listRunner, env, null));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["run", Path.Combine(tmp.Root, "Missing.csproj"), "--dry-run"], libOut, libErr, null, null, listRunner, env, null));

        // Inherited TargetFramework from Directory.Build.props + auto-target inference for Android-only & iOS-only dirs
        _ = tmp.WriteFile("Inherited/Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net11.0-android</TargetFramework></PropertyGroup></Project>");
        string inheritedProj = tmp.WriteFile("Inherited/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>");
        using var inhOut = new StringWriter();
        using var inhErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["run", inheritedProj, "--dry-run"], inhOut, inhErr, null, null, listRunner, env, null));
        Assert.Contains("android", inhOut.ToString(), StringComparison.OrdinalIgnoreCase);

        using var autoIosOut = new StringWriter();
        using var autoIosErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["run", Path.GetDirectoryName(iosProj)!, "--dry-run"], autoIosOut, autoIosErr, null, null, iosDevRunner, env, null));
        Assert.Contains("ios", autoIosOut.ToString(), StringComparison.OrdinalIgnoreCase);

        // 7. RunWatchCoordinator interactive keys: tunnelMode=none, null client, RPC failure invalidation, 'h'/'c'/'t'/'o'/'r'/'q'
        using var keyOut = new StringWriter();
        using var keyErr = new StringWriter();
        int invalidatedCount = 0;
        await using (var noneCoord = new RunWatchCoordinator(
            Array.Empty<string>(),
            new NoopWatcherFactory(),
            TimeSpan.FromMilliseconds(20),
            _ => Task.FromResult<IRunDiagnosticsClient?>(null),
            null,
            _ => Task.CompletedTask,
            keyOut,
            keyErr,
            tunnelMode: "none",
            hotReloadEnabled: true))
        {
            _ = await noneCoord.HandleInteractiveKeyAsync('h', CancellationToken.None);
            _ = await noneCoord.HandleInteractiveKeyAsync('c', CancellationToken.None);
            _ = await noneCoord.HandleInteractiveKeyAsync('r', CancellationToken.None);
            _ = await noneCoord.HandleInteractiveKeyAsync('t', CancellationToken.None);
            _ = await noneCoord.HandleInteractiveKeyAsync('o', CancellationToken.None);
        }

        Assert.Contains("tunnelMode=none", keyOut.ToString(), StringComparison.Ordinal);

        var throwingClient = new ThrowingDiagnosticsClient();
        await using (var errCoord = new RunWatchCoordinator(
            Array.Empty<string>(),
            new NoopWatcherFactory(),
            TimeSpan.FromMilliseconds(20),
            _ => Task.FromResult<IRunDiagnosticsClient?>(throwingClient),
            () => { invalidatedCount++; return Task.CompletedTask; },
            _ => Task.CompletedTask,
            keyOut,
            keyErr,
            tunnelMode: "direct",
            hotReloadEnabled: true))
        {
            _ = await errCoord.HandleInteractiveKeyAsync('r', CancellationToken.None);
            _ = await errCoord.HandleInteractiveKeyAsync('t', CancellationToken.None);
            _ = await errCoord.HandleInteractiveKeyAsync('o', CancellationToken.None);
        }

        Assert.Equal(3, invalidatedCount);

        // 8. iOS UseArtifactsOutput bundle discovery (ResolveBuiltIosAppBundle + SelectBestMatchingAppBundle) + live --no-logs launch!
        string artIosProj = tmp.WriteFile(
            "ArtIos/ArtIos.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-ios</TargetFramework>
                <UseArtifactsOutput>true</UseArtifactsOutput>
                <ApplicationId>dev.raviaui.artios</ApplicationId>
              </PropertyGroup>
            </Project>
            """);
        _ = tmp.WriteFile(
            "ArtIos/artifacts/bin/ArtIos/debug_net11.0-ios_iossimulator-arm64/ArtIos.app/Info.plist",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict><key>CFBundleIdentifier</key><string>dev.raviaui.artios.plist</string></dict></plist>
            """);
        var artRunner = new ScriptedProcessRunner();
        artRunner.When("xcrun", "simctl", new ProcessCommandResult(0, simJson, string.Empty));
        artRunner.When("dotnet", "build", new ProcessCommandResult(0, "ok\n", string.Empty));
        var artStreaming = new FakeStreamingProcessRunner();
        using var artOut = new StringWriter();
        using var artErr = new StringWriter();
        using var artCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        int artExit = await RaviaCliApp.RunAsync(
            ["run", artIosProj, "-t", "ios", "--device", "booted", "--no-logs", "--no-tunnel", "--non-interactive"],
            artOut,
            artErr,
            null,
            null,
            artRunner,
            env,
            null,
            artCts.Token,
            new RunCommandDependencies(StreamingRunner: artStreaming));
        Assert.Equal(0, artExit);

        // 9. WebAssembly target live one-shot run + build failure coverage
        string webProj = tmp.WriteFile(
            "WebDemo/WebDemo.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        var webRunner = new ScriptedProcessRunner();
        webRunner.When("dotnet", "build", new ProcessCommandResult(0, "ok\n", string.Empty));
        var webStreaming = new FakeStreamingProcessRunner(exitCode: 0, stdoutLines: ["Now listening on: http://localhost:5000"]);
        using var webOut = new StringWriter();
        using var webErr = new StringWriter();
        int webExit = await RaviaCliApp.RunAsync(
            ["run", webProj, "-t", "web", "--non-interactive"],
            webOut,
            webErr,
            null,
            null,
            webRunner,
            env,
            null,
            CancellationToken.None,
            new RunCommandDependencies(StreamingRunner: webStreaming));
        Assert.Equal(0, webExit);
        Assert.Contains("5000", webOut.ToString(), StringComparison.Ordinal);
    }

    private sealed class NoopWatcherFactory : IFileChangeWatcherFactory
    {
        public IFileChangeWatcher Create(string directoryPath) => new NoopWatcher();
        private sealed class NoopWatcher : IFileChangeWatcher
        {
            public event Action<string>? FileChanged { add { } remove { } }
            public void Dispose() { }
        }
    }

    private sealed class ThrowingDiagnosticsClient : IRunDiagnosticsClient
    {
        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) => throw new IOException("conn lost");
        public Task<Ravia.Testing.FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) => throw new IOException("conn lost");
        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) => throw new IOException("conn lost");
        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(string filePath, int line, string newClasses, string? baselineClasses = null, CancellationToken ct = default) => throw new IOException("conn lost");
        public Task SetThemeAsync(Ravia.Testing.RaviaThemeMode mode, CancellationToken ct = default) => throw new IOException("conn lost");
        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default) => throw new IOException("conn lost");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
