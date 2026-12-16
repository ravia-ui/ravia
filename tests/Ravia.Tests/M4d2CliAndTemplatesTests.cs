using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Cli;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M4d2CliAndTemplatesTests
{
    private sealed class MockProcessRunner(Func<string, IReadOnlyList<string>, ProcessCommandResult> handler) : IProcessCommandRunner
    {
        public List<(string FileName, string[] Args)> Calls { get; } = new();

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Calls.Add((fileName, [.. arguments]));
            return Task.FromResult(handler(fileName, arguments));
        }
    }

    [Fact]
    public async Task CliRouter_HandlesHelpVersionAndUnknownCommand()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        Assert.Equal(0, await RaviaCliApp.RunAsync(["--help"], stdout, stderr));
        Assert.Contains("preview", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("schema", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("mcp", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("devices", stdout.ToString(), StringComparison.Ordinal);

        stdout.GetStringBuilder().Clear();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["--version"], stdout, stderr));
        Assert.Contains("ravia ", stdout.ToString(), StringComparison.Ordinal);

        Assert.Equal(2, await RaviaCliApp.RunAsync(["does-not-exist"], stdout, stderr));
        Assert.Contains("Unknown command", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SchemaCommand_ExportsTokensPrimitivesControlsVideoAndProjectExcludingBinObj()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m4d2_schema_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "bin"));
            Directory.CreateDirectory(Path.Combine(tempDir, "obj"));

            File.WriteAllText(Path.Combine(tempDir, "SampleView.ravia"), """
                @namespace Demo.App
                <Box Class="p-4"><Text>Hi</Text></Box>
                @code {
                    [Parameter] public string Title { get; set; } = string.Empty;
                    [Parameter] public StyleOverride Style { get; set; }
                    [CascadingParameter] public ViewportInfo Viewport { get; set; }
                }
                """);

            File.WriteAllText(Path.Combine(tempDir, "PureComponent.cs"), """
                using Ravia;
                namespace Demo.App;
                public sealed class PureComponent : RaviaComponent
                {
                    [Parameter] public int Count { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
                """);

            // Must be ignored by bin/obj exclusion:
            File.WriteAllText(Path.Combine(tempDir, "obj", "GeneratedNoise.cs"), """
                using Ravia;
                namespace Demo.App;
                public sealed class GeneratedNoise : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
                """);

            // Symlink pointing back to the ancestor root must be skipped without infinite traversal.
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateSymbolicLink(Path.Combine(tempDir, "ancestor-loop"), tempDir);
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            string outFile = Path.Combine(tempDir, "out", "schema.json");

            int code = await RaviaCliApp.RunAsync(
                ["schema", "--format", "json", "--project", tempDir, "--out", outFile],
                stdout,
                stderr);

            Assert.Equal(0, code);
            Assert.Empty(stderr.ToString());
            Assert.True(File.Exists(outFile));

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(outFile));
            JsonElement root = doc.RootElement;
            Assert.True(root.GetProperty("responsiveBreakpoints").GetArrayLength() == 4);
            Assert.True(root.GetProperty("semanticColors").GetArrayLength() >= 20);
            Assert.True(root.GetProperty("utilityTokens").GetArrayLength() >= 80);
            Assert.True(root.GetProperty("primitives").GetArrayLength() >= 18);

            string builtInText = root.GetProperty("builtInComponents").GetRawText();
            Assert.Contains("AdaptiveScaffold", builtInText, StringComparison.Ordinal);
            Assert.Contains("NavHost", builtInText, StringComparison.Ordinal);
            Assert.Contains("\"Video\"", builtInText, StringComparison.Ordinal);

            string projText = root.GetProperty("projectComponents").GetRawText();
            Assert.Contains("SampleView", projText, StringComparison.Ordinal);
            Assert.Contains("PureComponent", projText, StringComparison.Ordinal);
            Assert.DoesNotContain("GeneratedNoise", projText, StringComparison.Ordinal);

            // Markdown export & validation errors.
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--format", "markdown", "--section", "all", "--project", tempDir], stdout, stderr));
            Assert.Contains("# Ravia UI Schema", stdout.ToString(), StringComparison.Ordinal);
            Assert.Contains("AdaptiveScaffold", stdout.ToString(), StringComparison.Ordinal);

            Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--format", "xml"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--section", "project"], stdout, stderr));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task McpCommand_RunsBomFreeStdioBridgeAndValidatesArgs()
    {
        byte[] request = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}\n");
        using var input = new MemoryStream(request);
        using var output = new MemoryStream();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = await RaviaCliApp.RunAsync(["mcp", "--port", "5921"], stdout, stderr, input, output);
        Assert.Equal(0, code);

        byte[] raw = output.ToArray();
        Assert.True(raw.Length > 3);
        Assert.False(raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF);
        string reply = Encoding.UTF8.GetString(raw);
        Assert.Contains("ravia-diagnostics-mcp", reply, StringComparison.Ordinal);

        Assert.Equal(2, await RaviaCliApp.RunAsync(["mcp", "--port", "99999"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["mcp", "--url", "not-a-uri"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["mcp", "--help"], stdout, stderr));
    }

    [Fact]
    public async Task DevicesCommand_ListsDegradesGracefullyWhenToolsMissingAndForwardsOrGrants()
    {
        var okRunner = new MockProcessRunner((exe, args) =>
        {
            if (exe == "adb" && args.Count >= 2 && args[0] == "devices")
            {
                return new ProcessCommandResult(
                    0,
                    "List of devices attached\nemulator-5554 device product:sdk_gphone64 model:Pixel_9 transport_id:1\n",
                    string.Empty);
            }

            if (exe == "xcrun" && args.Count >= 3 && args[0] == "simctl" && args[1] == "list")
            {
                return new ProcessCommandResult(
                    0,
                    """{"devices":{"com.apple.CoreSimulator.SimRuntime.iOS-18-0":[{"udid":"SIM-1","name":"iPhone 16","state":"Booted","isAvailable":true}]}}""",
                    string.Empty);
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        });

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "list", "--json"], stdout, stderr, runner: okRunner));
        using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
        {
            Assert.Equal("SIM-1", doc.RootElement.GetProperty("iosSimulators")[0].GetProperty("udid").GetString());
            Assert.Equal("emulator-5554", doc.RootElement.GetProperty("androidDevices")[0].GetProperty("serial").GetString());
        }

        stdout.GetStringBuilder().Clear();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices"], stdout, stderr, runner: okRunner));
        Assert.Contains("iPhone 16", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("emulator-5554", stdout.ToString(), StringComparison.Ordinal);

        // Missing host binaries must not throw Win32Exception.
        var missingRunner = new MockProcessRunner((_, _) => throw new Win32Exception(2, "No such file"));
        stdout.GetStringBuilder().Clear();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "list", "--json"], stdout, stderr, runner: missingRunner));
        using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
        {
            Assert.False(doc.RootElement.GetProperty("iosAvailable").GetBoolean());
            Assert.False(doc.RootElement.GetProperty("androidAvailable").GetBoolean());
        }

        // Forward, remove, grant-android, grant-ios, and option-injection rejection.
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "forward", "--port", "5921", "--device-port", "5921", "--serial", "emulator-5554"], stdout, stderr, runner: okRunner));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "forward", "--port", "5921", "--remove"], stdout, stderr, runner: okRunner));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package", "com.demo.app", "--permissions", "android.permission.POST_NOTIFICATIONS"], stdout, stderr, runner: okRunner));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle", "com.demo.app", "--services", "photos,camera"], stdout, stderr, runner: okRunner));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package", "-bad", "--permissions", "android.permission.CAMERA"], stdout, stderr, runner: okRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "bogus"], stdout, stderr, runner: okRunner));
    }

    [Fact]
    public async Task PreviewCommand_DiscoversSplitSharedProviderFromExeAndLibraryViaCollectibleAlc()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m4d2_alc_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string sharedDll = Path.Combine(tempDir, "SplitDemo.Shared.dll");
            string headDll = Path.Combine(tempDir, "SplitDemo.Desktop.dll");

            MetadataReference[] refs =
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Console).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Collections").Location),
                MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            ];

            const string sharedCode = """
                using System.Collections.Generic;
                using System.Runtime.CompilerServices;
                using Ravia;
                [assembly: RaviaPreviewProvider(typeof(SplitDemo.Shared.GeneratedProvider))]
                namespace SplitDemo.Shared;

                public sealed class SharedCard : RaviaComponent
                {
                    public bool Tiny { get; init; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                    {
                        Style root = Style.Default with
                        {
                            Direction = FlexDirection.Column,
                            Width = Dimension.Percent(100f),
                            Height = Dimension.Percent(100f),
                            Padding = Edges.All(16f),
                            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                        };
                        uint r = b.OpenCol(in root, selfId.Value, 1u);
                        b.SetTestId(r, selfId.Value, 1u, "shared-root");
                        Style btn = FrameBuilder.ButtonDefaultStyle with
                        {
                            Width = Dimension.Px(Tiny ? 16f : 120f),
                            Height = Dimension.Px(Tiny ? 16f : 48f),
                            Background = ColorToken.FromTheme(ThemeColorId.Accent),
                        };
                        uint bn = b.OpenButton(in btn, selfId.Value, 2u, eventSlotId: 0);
                        b.SetTestId(bn, selfId.Value, 2u, "shared-btn");
                        Style txt = Style.Default with { TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), FontSize = 14f };
                        _ = b.Text(in txt, "Shared"u8, selfId.Value, 3u);
                        b.CloseButton();
                        b.CloseCol();
                    }
                }

                public sealed class GeneratedProvider : IRaviaPreviewProvider
                {
                    private static readonly GeneratedProvider Instance = new();

                    [ModuleInitializer]
                    internal static void RegisterAll() => RaviaPreviewRegistry.RegisterProvider(Instance);

                    public void Collect(ICollection<RaviaPreviewDescriptor> target)
                    {
                        target.Add(new RaviaPreviewDescriptor(
                            "SharedCardPreview",
                            "Split",
                            typeof(SharedCard).FullName!,
                            null,
                            ["320x240@1:touch"],
                            ["dark"],
                            static () => new SharedCard { Tiny = true },
                            typeof(SharedCard).Assembly));
                    }
                }
                """;

            EmitAssembly("SplitDemo.Shared", sharedCode, refs, sharedDll);

            const string headCode = """
                namespace SplitDemo.Desktop;
                public static class HeadAnchor
                {
                    public static object CreateRef() => new SplitDemo.Shared.SharedCard();
                }
                """;

            MetadataReference[] headRefs = [.. refs, MetadataReference.CreateFromFile(sharedDll)];
            EmitAssembly("SplitDemo.Desktop", headCode, headRefs, headDll);

            // 1. Point ravia preview directly at the Exe head assembly -> must automatically discover SharedCardPreview
            // and unregister any [ModuleInitializer]-registered entries so the collectible ALC can unload!
            RaviaPreviewRegistry.ClearForTests();
            string outHead = Path.Combine(tempDir, "out-head");
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int headCodeExit = await RaviaCliApp.RunAsync(
                ["preview", "--assembly", headDll, "--out", outHead],
                stdout,
                stderr);

            Assert.Equal(0, headCodeExit);
            Assert.Contains("Rendered 1 preview artifact(s)", stdout.ToString(), StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(outHead, "index.json")));
            Assert.Empty(RaviaPreviewRegistry.GetAll());

            // Verify collectible ALC actually unloads when ModuleInitializer ran.
            (_, int countFromAlc, WeakReference alcRef) = await Ravia.Cli.Commands.PreviewCommand.ExecuteInCollectibleAlcAsync(
                sharedDll,
                new Ravia.Testing.PreviewRunOptions
                {
                    OutputDirectory = Path.Combine(tempDir, "out-unload"),
                    EmitRedlines = false,
                    RunVisualLinter = false,
                },
                CancellationToken.None);
            Assert.Equal(1, countFromAlc);
            Assert.Empty(RaviaPreviewRegistry.GetAll());
            for (int g = 0; g < 5 && alcRef.IsAlive; g++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(alcRef.IsAlive, "Collectible PreviewAssemblyLoadContext remained rooted after unload.");

            // 2. Point ravia preview at the Shared library with --fail-on-lint -> must return 1 due to tiny touch target!
            string outLib = Path.Combine(tempDir, "out-lib");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int lintExit = await RaviaCliApp.RunAsync(
                ["preview", "--assembly", sharedDll, "--out", outLib, "--fail-on-lint"],
                stdout,
                stderr);

            Assert.Equal(1, lintExit);
            Assert.Contains("--fail-on-lint", stderr.ToString(), StringComparison.Ordinal);

            // 3. Verify --project invokes dotnet build -p:EnableRaviaPreview=true and dotnet msbuild -getProperty:TargetPath.
            string fakeCsproj = Path.Combine(tempDir, "SplitDemo.Shared.csproj");
            File.WriteAllText(fakeCsproj, "<Project />");
            var mockRunner = new MockProcessRunner((_, args) =>
                args.Contains("-getProperty:TargetPath")
                    ? new ProcessCommandResult(0, sharedDll + "\n", string.Empty)
                    : new ProcessCommandResult(0, string.Empty, string.Empty));

            string outProj = Path.Combine(tempDir, "out-proj");
            int projExit = await RaviaCliApp.RunAsync(
                ["preview", "--project", fakeCsproj, "--out", outProj, "--no-redline", "--no-lint"],
                stdout,
                stderr,
                runner: mockRunner);

            Assert.Equal(0, projExit);
            Assert.Contains(mockRunner.Calls, static c => c.FileName == "dotnet" && c.Args.Contains("-p:EnableRaviaPreview=true"));
            Assert.Contains(mockRunner.Calls, static c => c.FileName == "dotnet" && c.Args.Contains("-getProperty:TargetPath"));

            // 4. Filter + explicit --viewports + --themes + -c + --no-build.
            string outFiltered = Path.Combine(tempDir, "out-filtered");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int filtExit = await RaviaCliApp.RunAsync(
                ["preview", "--project", fakeCsproj, "--no-build", "-c", "Release", "-f", "*Shared*", "--viewports", "300x200@1:pointer", "--themes", "light,light", "--out", outFiltered, "--no-redline", "--no-lint"],
                stdout,
                stderr,
                runner: mockRunner);
            Assert.Equal(0, filtExit);
            Assert.Contains("Rendered 1 preview artifact(s)", stdout.ToString(), StringComparison.Ordinal);

            // 5. Build failure, msbuild failure, empty TargetPath, missing built dll, and 0 previews.
            var failBuildRunner = new MockProcessRunner((_, _) => new ProcessCommandResult(1, "build out", "build err"));
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--project", fakeCsproj], stdout, stderr, runner: failBuildRunner));

            var failMsbuildRunner = new MockProcessRunner((_, args) =>
                args.Contains("-getProperty:TargetPath")
                    ? new ProcessCommandResult(1, string.Empty, "msbuild err")
                    : new ProcessCommandResult(0, string.Empty, string.Empty));
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--project", fakeCsproj], stdout, stderr, runner: failMsbuildRunner));

            var emptyTargetRunner = new MockProcessRunner((_, args) =>
                args.Contains("-getProperty:TargetPath")
                    ? new ProcessCommandResult(0, "   \n", string.Empty)
                    : new ProcessCommandResult(0, string.Empty, string.Empty));
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--project", fakeCsproj], stdout, stderr, runner: emptyTargetRunner));

            var missingDllRunner = new MockProcessRunner((_, args) =>
                args.Contains("-getProperty:TargetPath")
                    ? new ProcessCommandResult(0, Path.Combine(tempDir, "DoesNotExist.dll"), string.Empty)
                    : new ProcessCommandResult(0, string.Empty, string.Empty));
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--project", fakeCsproj], stdout, stderr, runner: missingDllRunner));

            // 6. Assembly with zero previews returns 0 with helpful message.
            string emptyDll = Path.Combine(tempDir, "NoPreviews.dll");
            EmitAssembly("NoPreviews", "namespace Empty; public sealed class Marker { }", refs, emptyDll);
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["preview", "--assembly", emptyDll, "--out", Path.Combine(tempDir, "out-empty")], stdout, stderr));
            Assert.Contains("No [RaviaPreview] entries found", stdout.ToString(), StringComparison.Ordinal);

            // 7. Assembly whose preview throws returns exit code 1 and prints error details.
            string throwingDll = Path.Combine(tempDir, "ThrowingPreview.dll");
            const string throwingCode = """
                using System;
                using System.Collections.Generic;
                using Ravia;
                [assembly: RaviaPreviewProvider(typeof(ThrowingDemo.BoomProvider))]
                namespace ThrowingDemo;
                public sealed class BoomProvider : IRaviaPreviewProvider
                {
                    public void Collect(ICollection<RaviaPreviewDescriptor> target)
                    {
                        target.Add(new RaviaPreviewDescriptor(
                            "BoomPreview", null, "ThrowingDemo.Boom", null, ["phone"], ["dark"],
                            static () => throw new InvalidOperationException("kaboom"),
                            typeof(BoomProvider).Assembly));
                    }
                }
                """;
            EmitAssembly("ThrowingPreview", throwingCode, refs, throwingDll);
            stderr.GetStringBuilder().Clear();
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--assembly", throwingDll, "--out", Path.Combine(tempDir, "out-boom")], stdout, stderr));
            Assert.Contains("BoomPreview", stderr.ToString(), StringComparison.Ordinal);
            Assert.Contains("kaboom", stderr.ToString(), StringComparison.Ordinal);

            // 8. Directory resolution & CLI option validation errors.
            Assert.Equal(0, await RaviaCliApp.RunAsync(["preview", "--help"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--unknown"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--project"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--assembly"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--filter"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--viewports"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--themes"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--out"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "-c"], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--viewports", "not-a-viewport", "--assembly", sharedDll], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "--themes", "sepia", "--assembly", sharedDll], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", Path.Combine(tempDir, "missing.csproj")], stdout, stderr));
            Assert.Equal(2, await RaviaCliApp.RunAsync(["preview", "-c", "Debug;Target=Evil", "--assembly", sharedDll], stdout, stderr));

            // 9. Corrupt assembly file returns exit code 1 cleanly without crashing.
            string corruptDll = Path.Combine(tempDir, "Corrupt.dll");
            File.WriteAllText(corruptDll, "not a valid PE binary");
            stderr.GetStringBuilder().Clear();
            Assert.Equal(1, await RaviaCliApp.RunAsync(["preview", "--assembly", corruptDll, "--out", Path.Combine(tempDir, "out-corrupt")], stdout, stderr));
            Assert.Contains("Failed to load preview assembly", stderr.ToString(), StringComparison.Ordinal);

            Assert.Equal(0, await RaviaCliApp.RunAsync(["preview", tempDir, "--no-build", "--out", Path.Combine(tempDir, "out-dir"), "--no-redline", "--no-lint"], stdout, stderr, runner: mockRunner));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CliCommands_ValidateOptionErrorsAndEdgeCasesAcrossSchemaMcpAndDevices()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        // Schema help, sections, and invalid args.
        Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "tokens"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "primitives"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "controls"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--format"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--section"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--project"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--out"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--section", "bogus"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--unknown"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", "/nonexistent/ravia-path-xyz"], stdout, stderr));

        // MCP --url + --token and invalid options.
        byte[] req = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"initialize\",\"params\":{}}\n");
        using (var input = new MemoryStream(req))
        using (var output = new MemoryStream())
        {
            Assert.Equal(0, await RaviaCliApp.RunAsync(["mcp", "--url", "ws://127.0.0.1:5999/", "--token", "secret-tok"], stdout, stderr, input, output));
        }

        Assert.Equal(2, await RaviaCliApp.RunAsync(["mcp", "--token"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["mcp", "--unknown"], stdout, stderr));

        // Devices help, option validation, non-zero exit codes, invalid simctl JSON, and unavailable simulators.
        var badExitRunner = new MockProcessRunner((exe, _) =>
            exe == "adb"
                ? new ProcessCommandResult(1, string.Empty, "adb server down")
                : new ProcessCommandResult(1, string.Empty, "simctl unavailable"));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "--help"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "list", "--help"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "list", "--unknown"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["devices", "list"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "forward", "--port", "5921"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle", "com.demo.app", "--services", "photos", "--udid", "booted"], stdout, stderr, runner: badExitRunner));

        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "forward", "--port", "abc"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "forward", "--device-port", "abc"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "forward", "--serial"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "forward", "--unknown"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--permissions"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--serial"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--unknown"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package", "com.demo.app"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--services"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--udid"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--unknown"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle", "com.demo.app"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package", "com.demo.app", "--permissions", ",,,"], stdout, stderr, runner: badExitRunner));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle", "com.demo.app", "--services", ",,,"], stdout, stderr, runner: badExitRunner));

        // Missing adb/xcrun on forward, grant-android, grant-ios must degrade to exit code 1 (no unhandled Win32Exception).
        var missingToolRunner = new MockProcessRunner((_, _) => throw new Win32Exception(2, "No such file"));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "forward", "--port", "5921"], stdout, stderr, runner: missingToolRunner));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "grant-android", "--package", "com.demo.app", "--permissions", "android.permission.CAMERA"], stdout, stderr, runner: missingToolRunner));
        Assert.Equal(1, await RaviaCliApp.RunAsync(["devices", "grant-ios", "--bundle", "com.demo.app", "--services", "photos"], stdout, stderr, runner: missingToolRunner));

        // MobileDiagnosticsHelper parsing edge cases (daemon header, malformed simctl JSON, unavailable simulator).
        var edgeRunner = new MockProcessRunner((exe, _) =>
            exe == "adb"
                ? new ProcessCommandResult(0, "* daemon not running; starting now\nList of devices attached\n\nser-1 unauthorized\n", string.Empty)
                : new ProcessCommandResult(0, "{ not valid json", string.Empty));
        DeviceProbeResult<AndroidDeviceInfo> adbRes = await MobileDiagnosticsHelper.ListAndroidDevicesAsync(edgeRunner);
        Assert.True(adbRes.IsToolAvailable);
        Assert.Single(adbRes.Items);
        Assert.Equal("ser-1", adbRes.Items[0].Serial);
        Assert.Equal("unauthorized", adbRes.Items[0].State);

        DeviceProbeResult<IosSimulatorInfo> badJsonRes = await MobileDiagnosticsHelper.ListIosSimulatorsAsync(edgeRunner);
        Assert.True(badJsonRes.IsToolAvailable);
        Assert.Contains("Failed to parse", badJsonRes.Warning!, StringComparison.Ordinal);

        var mixedAvailRunner = new MockProcessRunner((_, _) => new ProcessCommandResult(
            0,
            """{"devices":{"iOS-18":[{"udid":"U1","name":"Old","state":"Shutdown","isAvailable":false},{"udid":"U2","name":"New","state":"Booted","isAvailable":true}]}}""",
            string.Empty));
        DeviceProbeResult<IosSimulatorInfo> filteredSims = await MobileDiagnosticsHelper.ListIosSimulatorsAsync(mixedAvailRunner, availableOnly: true);
        Assert.Single(filteredSims.Items);
        Assert.Equal("U2", filteredSims.Items[0].Udid);
    }

    [Fact]
    public async Task RaviaTemplates_AndAppTargets_ConformToZeroMauiControlsAndZeroGcStarterInvariants()
    {
        string repoRoot = LocateRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        Assert.True(File.Exists(templateJsonPath), $"Missing {templateJsonPath}");

        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            Assert.Equal("ravia", doc.RootElement.GetProperty("shortName").GetString());
            JsonElement symbols = doc.RootElement.GetProperty("symbols");
            Assert.True(symbols.TryGetProperty("split", out _));
            Assert.True(symbols.TryGetProperty("desktop-only", out _));
            Assert.True(symbols.TryGetProperty("ravia-repo", out _));
            Assert.True(symbols.TryGetProperty("app-id", out _));

            // Verify the --split source mapping into RaviaStarterApp.Shared excludes RaviaStarterApp.csproj while keeping shared App.cs (M12 --split --web CNG).
            JsonElement splitSharedSource = doc.RootElement.GetProperty("sources")
                .EnumerateArray()
                .Single(static s =>
                    s.TryGetProperty("condition", out JsonElement cond) &&
                    cond.GetString() == "(split)" &&
                    s.TryGetProperty("target", out JsonElement target) &&
                    target.GetString() == "./RaviaStarterApp.Shared");
            string[] splitExcludes = splitSharedSource.GetProperty("exclude")
                .EnumerateArray()
                .Select(static e => e.GetString() ?? string.Empty)
                .ToArray();
            Assert.Contains("RaviaStarterApp.csproj", splitExcludes);
            Assert.DoesNotContain("App.cs", splitExcludes);
        }

        Assert.False(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared", "App.cs")));

        // Verify zero Microsoft.Maui.Controls references across src/Ravia.App and templates/Ravia.Templates.
        string[] checkDirs = [Path.Combine(repoRoot, "src", "Ravia.App"), Path.Combine(repoRoot, "templates", "Ravia.Templates")];
        foreach (string dir in checkDirs)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                string ext = Path.GetExtension(file);
                if (ext is ".cs" or ".ravia" or ".csproj" or ".props" or ".targets" or ".xml" or ".plist")
                {
                    string text = File.ReadAllText(file);
                    Assert.DoesNotContain("Include=\"Microsoft.Maui.Controls", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("using Microsoft.Maui.Controls", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("<UseMaui>", text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Verify starter template uses zero-GC List<NoteItem> and cached RowTestId (no per-frame interpolated TestId).
        string notesPage = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "NotesPage.ravia"));
        Assert.Contains("TestId=\"@item.RowTestId\"", notesPage, StringComparison.Ordinal);
        Assert.DoesNotContain("TestId=\"@($\"", notesPage, StringComparison.Ordinal);
        string notesStore = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "Models", "NotesStore.cs"));
        Assert.Contains("public List<NoteItem> Items => _items;", notesStore, StringComparison.Ordinal);

        // Verify default single-project zero-Platforms layout (App.cs), Split layout, and Ravia.App props/targets/CNG exist.
        Assert.False(Directory.Exists(Path.Combine(templateRoot, "RaviaStarterApp", "Platforms")));
        string appCsPath = Path.Combine(templateRoot, "RaviaStarterApp", "App.cs");
        Assert.True(File.Exists(appCsPath));
        string appCsText = File.ReadAllText(appCsPath);
        Assert.Contains("public static void Configure(RaviaAppBuilder builder)", appCsText, StringComparison.Ordinal);
        Assert.DoesNotContain("using Ravia.Host;", appCsText, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Split.slnx")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop", "Program.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop", "AppIcon.icns")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "AppDelegate.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "Info.plist")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android", "MainActivity.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android", "AndroidManifest.xml")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Cng.targets")));

        // Materialize --split template in an isolated custom hive and verify App.cs is absent from SplitApp.Shared.
        string splitTemp = Path.Combine(Path.GetTempPath(), "ravia_m4d2_split_" + Guid.NewGuid().ToString("N"));
        try
        {
            string hiveDir = Path.Combine(splitTemp, "hive");
            string splitOut = Path.Combine(splitTemp, "SplitApp");
            ProcessCommandResult installRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["new", "install", templateRoot, "--debug:custom-hive", hiveDir]);
            Assert.True(installRes.ExitCode == 0, installRes.StandardOutput + "\n" + installRes.StandardError);

            ProcessCommandResult createRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["new", "ravia", "-n", "SplitApp", "--split", "-o", splitOut, "--debug:custom-hive", hiveDir]);
            Assert.True(createRes.ExitCode == 0, createRes.StandardOutput + "\n" + createRes.StandardError);

            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "SplitApp.Shared.csproj")));
            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "AppShell.ravia")));
            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "App.cs")));
        }
        finally
        {
            if (Directory.Exists(splitTemp))
            {
                Directory.Delete(splitTemp, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SystemProcessCommandRunner_KillsAndReapsChildProcessOnCancellation()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m4d2_proc_cancel_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string pidFile = Path.Combine(tempDir, "child.pid");
        try
        {
            using var cts = new CancellationTokenSource();
            Task<ProcessCommandResult> runTask = MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "/bin/sh",
                ["-c", $"echo $$ > \"{pidFile}\"; exec sleep 30"],
                cts.Token);

            // Wait until the child process has written its PID.
            int childPid = 0;
            for (int i = 0; i < 100; i++)
            {
                if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out childPid) && childPid > 0)
                {
                    break;
                }

                await Task.Delay(20);
            }

            Assert.True(childPid > 0, "Child process did not write its PID before cancellation.");

            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);

            // Verify the child process is actually terminated and reaped (not orphaned).
            bool stillAlive = false;
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById(childPid);
                stillAlive = !proc.HasExited;
            }
            catch (ArgumentException)
            {
                stillAlive = false;
            }

            Assert.False(stillAlive, $"Child process {childPid} survived cancellation.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static string LocateRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(Path.Combine(cur, "RaviaUi.slnx")))
            {
                return cur;
            }

            cur = Path.GetDirectoryName(cur);
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test base directory.");
    }

    private static void EmitAssembly(string name, string code, MetadataReference[] refs, string outputPath)
    {
        CSharpCompilation comp = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(code, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var res = comp.Emit(outputPath);
        Assert.True(res.Success, string.Join('\n', res.Diagnostics.Select(static d => d.ToString())));
    }
}
