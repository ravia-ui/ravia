using System.Diagnostics;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Comprehensive behavioral unit tests for Wave 5C Lane E CLI &amp; Web diagnostics relay paths:
/// <see cref="PackageWebCommand"/>, <see cref="RunTargetAdapters"/> (Web), <see cref="WebDiagnosticsRelayServer"/>,
/// and <see cref="AddCommand"/> (Web).
/// </summary>
public sealed class Wave5CCliWebCoverageTests
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // =========================================================================
    // 1. PackageWebCommand
    // =========================================================================

    [Fact]
    public async Task PackageWeb_HelpAndArgumentValidation_RejectsInvalidAndMissingOptions()
    {
        // --help and -h return 0 and print usage.
        foreach (string helpFlag in new[] { "--help", "-h" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["package", "web", helpFlag], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Contains("Usage: ravia package web [options]", stdout.ToString(), StringComparison.Ordinal);
            Assert.Contains("--pwa-name", stdout.ToString(), StringComparison.Ordinal);
            Assert.Equal(string.Empty, stderr.ToString());
        }

        // Unknown option -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["package", "web", "--bogus-flag"], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("Unknown option '--bogus-flag'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Missing value for every option that expects an argument -> exit 2.
        string[] valueFlags =
        [
            "-p", "--project",
            "-o", "--output",
            "--publish-dir",
            "-c", "--configuration",
            "--web-renderer",
            "--base-href",
            "--pwa-name",
            "--pwa-short-name",
            "--pwa-theme-color",
            "--pwa-background-color",
            "--coep",
            "--host-preset",
        ];

        for (int i = 0; i < valueFlags.Length; i++)
        {
            string flag = valueFlags[i];
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["package", "web", flag], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains($"Missing value for '{flag}'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Invalid --configuration, --web-renderer, --coep, --host-preset, and conflicting presets.
        (string[] Args, string ExpectedError)[] invalidCases =
        [
            (["package", "web", "-c", "Staging"], "Unsupported --configuration 'Staging'"),
            (["package", "web", "--web-renderer", "vulkan"], "Unsupported --web-renderer 'vulkan'"),
            (["package", "web", "--coep", "unsafe-none"], "Unsupported --coep value 'unsafe-none'"),
            (["package", "web", "--host-preset", "heroku"], "Unknown --host-preset value 'heroku'"),
            (["package", "web", "--host-preset", "none", "--host-preset", "vercel"], "Cannot combine '--host-preset none'"),
            (["package", "web", "--base-href", "app/"], "Invalid --base-href 'app/'"),
            (["package", "web", "--base-href", "/app"], "Invalid --base-href '/app'"),
            (["package", "web", "--base-href", "/../app/"], "Invalid --base-href '/../app/'"),
            (["package", "web", "--base-href", "/a\\b/"], "Invalid --base-href"),
            (["package", "web", "--base-href", "/a b/"], "Invalid --base-href"),
            (["package", "web", "--base-href", "/<x>/"], "Invalid --base-href"),
        ];

        for (int i = 0; i < invalidCases.Length; i++)
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(invalidCases[i].Args, stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains(invalidCases[i].ExpectedError, stderr.ToString(), StringComparison.Ordinal);
        }

        // Direct IsValidBaseHref coverage including control characters & quotes.
        Assert.True(PackageWebCommand.IsValidBaseHref("/"));
        Assert.True(PackageWebCommand.IsValidBaseHref("/my-app/v2/"));
        Assert.False(PackageWebCommand.IsValidBaseHref(string.Empty));
        Assert.False(PackageWebCommand.IsValidBaseHref("/a\nb/"));
        Assert.False(PackageWebCommand.IsValidBaseHref("/a\"b/"));
        Assert.False(PackageWebCommand.IsValidBaseHref("/a'b/"));
        Assert.False(PackageWebCommand.IsValidBaseHref("/a>b/"));
    }

    [Fact]
    public async Task PackageWeb_DryRun_HumanAndJson_AndProjectResolutionErrors()
    {
        using var tmp = new TempWorkspace();
        string desktopProj = tmp.WriteFile(
            "DesktopOnly/DesktopOnly.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        string webProj = tmp.WriteFile(
            "Shop/Shop.Web/Shop.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <ApplicationTitle>Shop Web</ApplicationTitle>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv();
        var runner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(0, string.Empty, string.Empty));

        // Non-existent --project -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", Path.Combine(tmp.Root, "missing.csproj")],
                stdout, stderr, null, null, runner, env, null);
            Assert.Equal(2, exit);
            Assert.Contains("not found", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // Desktop-only --project (no WebAssembly project) -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", desktopProj],
                stdout, stderr, null, null, runner, env, null);
            Assert.Equal(2, exit);
            Assert.Contains("No Browser WebAssembly project", stderr.ToString(), StringComparison.Ordinal);
        }

        // Human --dry-run report with Debug, --web-renderer, --coop-coep, --coep require-corp, --pwa, presets.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                [
                    "package", "web",
                    "--project", webProj,
                    "-c", "Debug",
                    "--web-renderer", "webgpu",
                    "--base-href", "/shop/",
                    "--pwa",
                    "--coop-coep",
                    "--coep", "require-corp",
                    "--host-preset", "cloudflare,vercel,azure,nginx",
                    "--dry-run",
                ],
                stdout, stderr, null, null, runner, env, null);
            Assert.Equal(0, exit);
            Assert.Empty(runner.Invocations);
            string text = stdout.ToString();
            Assert.Contains("[dry-run] Ravia Web Package (Debug)", text, StringComparison.Ordinal);
            Assert.Contains("Source:", text, StringComparison.Ordinal);
            Assert.Contains("baseHref=/shop/", text, StringComparison.Ordinal);
            Assert.Contains("Options: precompress=True, pwa=True, coopCoep=True (require-corp)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Assets:", text, StringComparison.Ordinal);
        }

        // JSON --dry-run report with --no-compress & --host-preset netlify (alias for cloudflare).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                [
                    "package", "web",
                    "--project", webProj,
                    "--web-renderer", "both",
                    "--no-compress",
                    "--host-preset", "netlify",
                    "--dry-run",
                    "--json",
                ],
                stdout, stderr, null, null, runner, env, null);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.True(root.GetProperty("dryRun").GetBoolean());
            Assert.False(root.GetProperty("precompressed").GetBoolean());
            Assert.Equal("Release", root.GetProperty("configuration").GetString());
            Assert.False(root.TryGetProperty("coepPolicy", out JsonElement coepEl));
            Assert.Equal(JsonValueKind.Undefined, coepEl.ValueKind);

            string[] configs = root.GetProperty("generatedConfigFiles").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Equal(["_headers", "_redirects"], configs);

            JsonElement planned = root.GetProperty("plannedCommands")[0];
            Assert.Equal("dotnet", planned.GetProperty("fileName").GetString());
            string[] pubArgs = planned.GetProperty("arguments").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains("publish", pubArgs);
            Assert.Contains("-p:RaviaWebRenderer=both", pubArgs);
            Assert.Contains("-p:CompressionEnabled=false", pubArgs);
        }

        // --host-preset none produces empty generatedConfigFiles even with --coop-coep.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--coop-coep", "--host-preset", "none", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Empty(doc.RootElement.GetProperty("generatedConfigFiles").EnumerateArray());
        }
    }

    [Fact]
    public async Task PackageWeb_PublishRunner_SuccessFailureAndMissingFramework()
    {
        using var tmp = new TempWorkspace();
        string webProj = tmp.WriteFile(
            "App/App.Web/App.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <ApplicationTitle>RunnerApp</ApplicationTitle>
              </PropertyGroup>
            </Project>
            """);
        var env = new FakeDoctorEnv();

        // 1. Publish runner returns non-zero with stderr message -> exit 1.
        {
            var failingRunner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(1, "ignored stdout", "MSBuild fatal error"));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--output", Path.Combine(tmp.Root, "dist-fail1")],
                stdout, stderr, null, null, failingRunner, env, null);
            Assert.Equal(1, exit);
            Assert.Contains("dotnet publish failed (exit 1): MSBuild fatal error", stderr.ToString(), StringComparison.Ordinal);
        }

        // 2. Publish runner returns non-zero with empty stderr -> falls back to stdout detail.
        {
            var failingStdoutRunner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(3, "Build failed on stdout", "   "));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--output", Path.Combine(tmp.Root, "dist-fail2")],
                stdout, stderr, null, null, failingStdoutRunner, env, null);
            Assert.Equal(1, exit);
            Assert.Contains("dotnet publish failed (exit 3): Build failed on stdout", stderr.ToString(), StringComparison.Ordinal);
        }

        // 3. Publish runner succeeds and populates temp publish dir -> bundles & cleans temp dir!
        {
            string? capturedTempPublishRoot = null;
            var okRunner = new ScriptedProcessRunner((_, args) =>
            {
                int outIdx = -1;
                for (int i = 0; i < args.Count; i++)
                {
                    if (string.Equals(args[i], "-o", StringComparison.Ordinal) && i + 1 < args.Count)
                    {
                        outIdx = i + 1;
                        break;
                    }
                }

                Assert.True(outIdx > 0, "Expected -o <tempPublishRoot> argument in dotnet publish invocation.");
                capturedTempPublishRoot = args[outIdx];
                SeedSyntheticWwwroot(Path.Combine(capturedTempPublishRoot, "wwwroot"), includeLargeAsset: false);
                return new ProcessCommandResult(0, "Published ok", string.Empty);
            });

            string outDir = Path.Combine(tmp.Root, "dist-ok");
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--web-renderer", "html", "--output", outDir],
                stdout, stderr, null, null, okRunner, env, null);
            Assert.Equal(0, exit);
            Assert.Single(okRunner.Invocations);
            Assert.Equal("dotnet", okRunner.Invocations[0].FileName);
            Assert.Contains("-p:RaviaWebRenderer=html", okRunner.Invocations[0].Arguments);
            Assert.True(File.Exists(Path.Combine(outDir, "ravia-web-manifest.json")));
            Assert.True(File.Exists(Path.Combine(outDir, "main.js.br")));
            Assert.NotNull(capturedTempPublishRoot);
            Assert.False(Directory.Exists(capturedTempPublishRoot));
        }

        // 4. --publish-dir missing _framework/ (and missing wwwroot/_framework/) -> exit 1.
        {
            string emptyPub = Path.Combine(tmp.Root, "empty-pub");
            Directory.CreateDirectory(emptyPub);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", emptyPub, "--output", Path.Combine(tmp.Root, "dist-missing-fw")],
                stdout, stderr);
            Assert.Equal(1, exit);
            Assert.Contains("[ravia package web]", stderr.ToString(), StringComparison.Ordinal);
            Assert.Contains("_framework/", stderr.ToString(), StringComparison.Ordinal);
        }

        // 5. --publish-dir pointing to parent dir containing wwwroot/_framework/ resolves nested wwwroot cleanly.
        {
            string parentPub = Path.Combine(tmp.Root, "nested-pub");
            SeedSyntheticWwwroot(Path.Combine(parentPub, "wwwroot"), includeLargeAsset: false);
            string nestedOut = Path.Combine(tmp.Root, "dist-nested");
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", parentPub, "--output", nestedOut, "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);
            Assert.True(File.Exists(Path.Combine(nestedOut, "ravia-web-manifest.json")));
        }
    }

    [Fact]
    public async Task PackageWeb_UnsafeOutputPaths_RejectedAtInitialAndResolvedChecks()
    {
        using var tmp = new TempWorkspace();
        string webProj = tmp.WriteFile(
            "SafeWs/Site.Web/Site.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);
        string projDir = Path.GetDirectoryName(webProj)!;
        string workspaceParent = Directory.GetParent(projDir)!.FullName;

        string pubParent = Path.Combine(tmp.Root, "pub-parent");
        string pubWwwroot = Path.Combine(pubParent, "wwwroot");
        SeedSyntheticWwwroot(pubWwwroot, includeLargeAsset: false);

        // 1. Filesystem root -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", Path.GetPathRoot(tmp.Root)!],
                stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("filesystem roots", stderr.ToString(), StringComparison.Ordinal);
        }

        // 2. Output equals project directory -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--output", projDir, "--dry-run"],
                stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("project directory", stderr.ToString(), StringComparison.Ordinal);
        }

        // 3. Output is ancestor containing project directory -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", webProj, "--output", workspaceParent, "--dry-run"],
                stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("project directory", stderr.ToString(), StringComparison.Ordinal);
        }

        // 4. Output is strict ancestor of --publish-dir -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", pubParent],
                stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("strict ancestor", stderr.ToString(), StringComparison.Ordinal);
        }

        // 5. Output equals --publish-dir when --publish-dir resolves to nested wwwroot/ -> caught by second ValidateSafeOutputDirectory!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubParent, "--output", pubParent],
                stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("strict ancestor", stderr.ToString(), StringComparison.Ordinal);
        }

        // Direct unit assertion on ValidateSafeOutputDirectory.
        bool validDist = PackageWebCommand.ValidateSafeOutputDirectory(
            Path.Combine(projDir, "dist", "web"),
            projDir,
            pubWwwroot,
            out string? validErr);
        Assert.True(validDist);
        Assert.Null(validErr);
    }

    [Fact]
    public async Task PackageWeb_PwaMetadata_NoCompress_AndHumanReportFormatting()
    {
        using var tmp = new TempWorkspace();
        string pubWwwroot = Path.Combine(tmp.Root, "pub-pwa", "wwwroot");
        SeedSyntheticWwwroot(pubWwwroot, includeLargeAsset: true, omitBaseTag: true);
        File.WriteAllBytes(Path.Combine(pubWwwroot, "icon-512.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // 1. Full PWA options + host presets + human report formatting (covers MiB & KiB formatting, PWA SW, Configs lines).
        string pwaOut = Path.Combine(tmp.Root, "dist-pwa-human");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                [
                    "package", "web",
                    "--publish-dir", pubWwwroot,
                    "--output", pwaOut,
                    "--pwa",
                    "--pwa-name", "Ravia Studio",
                    "--pwa-short-name", "Ravia",
                    "--pwa-theme-color", "#112233",
                    "--pwa-background-color", "#445566",
                    "--coop-coep",
                    "--coep", "require-corp",
                    "--host-preset", "cloudflare,nginx",
                ],
                stdout, stderr);
            Assert.Equal(0, exit);
            string reportText = stdout.ToString();
            Assert.Contains("Ravia Web Package (Release)", reportText, StringComparison.Ordinal);
            Assert.Contains("Options: precompress=True, pwa=True, coopCoep=True (require-corp)", reportText, StringComparison.Ordinal);
            Assert.Contains("Assets:", reportText, StringComparison.Ordinal);
            Assert.Contains("MiB", reportText, StringComparison.Ordinal);
            Assert.Contains("PWA SW:  ravia-precache-", reportText, StringComparison.Ordinal);
            Assert.Contains("Configs: _headers, _redirects, nginx-ravia-web.conf", reportText, StringComparison.Ordinal);

            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(pwaOut, "manifest.webmanifest")));
            Assert.Equal("Ravia Studio", manifest.RootElement.GetProperty("name").GetString());
            Assert.Equal("Ravia", manifest.RootElement.GetProperty("short_name").GetString());
            Assert.Equal("#112233", manifest.RootElement.GetProperty("theme_color").GetString());
            Assert.Equal("#445566", manifest.RootElement.GetProperty("background_color").GetString());
            string[] iconTypes = manifest.RootElement.GetProperty("icons").EnumerateArray()
                .Select(static e => e.GetProperty("type").GetString()!).ToArray();
            Assert.Contains("image/svg+xml", iconTypes);
            Assert.Contains("image/png", iconTypes);

            string html = File.ReadAllText(Path.Combine(pwaOut, "index.html"));
            Assert.Contains("<base href=\"/\" />", html, StringComparison.Ordinal);
            Assert.Contains("<meta name=\"theme-color\" content=\"#112233\" />", html, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(pwaOut, "sw.js")));
        }

        // 2. --no-compress human report (small bundle -> KiB formatting, zero .br/.gz sidecars).
        string smallWwwroot = Path.Combine(tmp.Root, "pub-small", "wwwroot");
        SeedSyntheticWwwroot(smallWwwroot, includeLargeAsset: false);
        string noCompOut = Path.Combine(tmp.Root, "dist-small-nocomp");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", smallWwwroot, "--output", noCompOut, "--no-compress"],
                stdout, stderr);
            Assert.Equal(0, exit);
            string reportText = stdout.ToString();
            Assert.Contains("precompress=False, pwa=False, coopCoep=False", reportText, StringComparison.Ordinal);
            Assert.Contains("KiB", reportText, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(noCompOut, "*.br", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(noCompOut, "*.gz", SearchOption.AllDirectories));
        }

        // 3. Published wwwroot lacking index.html emits warning; ApplyBaseHref without <head> returns HTML unchanged.
        string noIndexWwwroot = Path.Combine(tmp.Root, "pub-noindex", "wwwroot");
        Directory.CreateDirectory(Path.Combine(noIndexWwwroot, "_framework"));
        File.WriteAllText(Path.Combine(noIndexWwwroot, "_framework", "dotnet.js"), "console.log('ok');", s_utf8NoBom);
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", noIndexWwwroot, "--output", Path.Combine(tmp.Root, "dist-noindex"), "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            string[] warnings = doc.RootElement.GetProperty("warnings").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains(warnings, static w => w.Contains("does not contain 'index.html'", StringComparison.Ordinal));
        }

        Assert.Equal("<div>no head</div>", PackageWebBundler.ApplyBaseHref("<div>no head</div>", "/app/"));
    }

    // =========================================================================
    // 2. RunTargetAdapters.Web
    // =========================================================================

    [Fact]
    public async Task RunWeb_OptionsRenderersPortsAndMissingWebProject()
    {
        using var tmp = new TempWorkspace();
        string desktopOnlyProj = tmp.WriteFile(
            "DesktopOnly/App.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        string webProjDefaultHtml = tmp.WriteFile(
            "WebDefault/App.Web/App.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);
        string webProjPresetGpu = tmp.WriteFile(
            "WebGpuDefault/GpuApp.Web/GpuApp.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <RaviaWebRenderer>webgpu</RaviaWebRenderer>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv();
        var runner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(0, string.Empty, string.Empty));
        var deps = new RunCommandDependencies(PortProbe: new FixedPortProbe(5921));

        // Explicit --web-renderer html | webgpu | both.
        foreach (string renderer in new[] { "html", "webgpu", "both" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--web-renderer", renderer, "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(renderer, doc.RootElement.GetProperty("webRenderer").GetString());
            string[] args = doc.RootElement.GetProperty("commands")[0].GetProperty("arguments").EnumerateArray()
                .Select(static e => e.GetString()!).ToArray();
            Assert.Contains($"-p:RaviaWebRenderer={renderer}", args);
        }

        // Omitting --web-renderer inherits <RaviaWebRenderer>webgpu</RaviaWebRenderer> without overriding MSBuild arg.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjPresetGpu, "-t", "web", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("webgpu", doc.RootElement.GetProperty("webRenderer").GetString());
            string[] args = doc.RootElement.GetProperty("commands")[0].GetProperty("arguments").EnumerateArray()
                .Select(static e => e.GetString()!).ToArray();
            Assert.DoesNotContain(args, static a => a.StartsWith("-p:RaviaWebRenderer=", StringComparison.Ordinal));
        }

        // Omitting --web-renderer when project has no <RaviaWebRenderer> defaults to "html".
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("html", doc.RootElement.GetProperty("webRenderer").GetString());
        }

        // Invalid --web-renderer -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--web-renderer", "opengl", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(2, exit);
            Assert.Contains("Unsupported --web-renderer 'opengl'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Missing .Web.csproj -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", desktopOnlyProj, "-t", "web", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(2, exit);
            Assert.Contains("No Browser WebAssembly project", stderr.ToString(), StringComparison.Ordinal);
        }

        // Forwarding app args after '--' is rejected on web -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--dry-run", "--", "--flag"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(2, exit);
            Assert.Contains("not supported for target 'web'", stderr.ToString(), StringComparison.Ordinal);
        }

        // Explicit --port available -> binds explicit port.
        {
            var portDeps = new RunCommandDependencies(PortProbe: new FixedPortProbe(6123));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--port", "6123", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, portDeps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(6123, doc.RootElement.GetProperty("diagnosticsPort").GetInt32());
            Assert.Equal(6123, doc.RootElement.GetProperty("deviceDiagnosticsPort").GetInt32());
            Assert.Equal("web-relay", doc.RootElement.GetProperty("tunnelMode").GetString());
        }

        // Explicit --port busy -> exit 1.
        {
            var busyDeps = new RunCommandDependencies(PortProbe: new FixedPortProbe(null));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--port", "6123", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, busyDeps);
            Assert.Equal(1, exit);
            Assert.Contains("already bound on 127.0.0.1", stderr.ToString(), StringComparison.Ordinal);
        }

        // Auto port probe exhausted -> exit 1.
        {
            var busyDeps = new RunCommandDependencies(PortProbe: new FixedPortProbe(null));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProjDefaultHtml, "-t", "web", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, busyDeps);
            Assert.Equal(1, exit);
            Assert.Contains("No free loopback diagnostics port available", stderr.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RunWeb_WatchNoBrowserNoTunnelRelease_AndDryRunOutput()
    {
        using var tmp = new TempWorkspace();
        string webProj = tmp.WriteFile(
            "Portal/Portal.Web/Portal.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv();
        var runner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(0, string.Empty, string.Empty));
        var deps = new RunCommandDependencies(PortProbe: new FixedPortProbe(5924));

        // 1. Debug non-watch with relay: `dotnet run`, RAVIA_NO_BROWSER=1, -p:RaviaLaunchBrowser=false, no watch env vars.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.False(root.GetProperty("watch").GetBoolean());
            Assert.False(root.GetProperty("hotReloadEnabled").GetBoolean());
            Assert.True(root.GetProperty("launchBrowser").GetBoolean());
            Assert.Equal("web-relay", root.GetProperty("tunnelMode").GetString());
            Assert.Equal(5924, root.GetProperty("diagnosticsPort").GetInt32());

            JsonElement cmd0 = root.GetProperty("commands")[0];
            string[] args = cmd0.GetProperty("arguments").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Equal("run", args[0]);
            Assert.Contains("-p:RaviaLaunchBrowser=false", args);

            JsonElement cmdEnv = cmd0.GetProperty("environment");
            Assert.Equal("1", cmdEnv.GetProperty("RAVIA_NO_BROWSER").GetString());
            Assert.False(cmdEnv.TryGetProperty("DOTNET_WATCH_RESTART_ON_RUDE_EDIT", out JsonElement watchRestartProp));
            Assert.Equal(JsonValueKind.Undefined, watchRestartProp.ValueKind);
        }

        // 2. --no-tunnel (Debug, interactive): tunnelMode=none, launchBrowser=true, DevHost owns browser (no -p:RaviaLaunchBrowser=false, null env).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "--no-tunnel", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Equal("none", root.GetProperty("tunnelMode").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("diagnosticsPort").ValueKind);
            Assert.True(root.GetProperty("launchBrowser").GetBoolean());

            JsonElement cmd0 = root.GetProperty("commands")[0];
            string[] args = cmd0.GetProperty("arguments").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.DoesNotContain("-p:RaviaLaunchBrowser=false", args);
            Assert.False(cmd0.TryGetProperty("environment", out JsonElement envEl));
            Assert.Equal(JsonValueKind.Undefined, envEl.ValueKind);
        }

        // 3. --no-tunnel --no-browser --watch: launchBrowser=false, suppresses watch & DevHost browser launch.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "--no-tunnel", "--no-browser", "--watch", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.False(root.GetProperty("launchBrowser").GetBoolean());
            Assert.True(root.GetProperty("watch").GetBoolean());
            Assert.True(root.GetProperty("hotReloadEnabled").GetBoolean());

            JsonElement cmd0 = root.GetProperty("commands")[0];
            string[] args = cmd0.GetProperty("arguments").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Equal("watch", args[0]);
            Assert.Contains("-p:RaviaLaunchBrowser=false", args);
            JsonElement cmdEnv = cmd0.GetProperty("environment");
            Assert.Equal("1", cmdEnv.GetProperty("RAVIA_NO_BROWSER").GetString());
            Assert.Equal("1", cmdEnv.GetProperty("DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER").GetString());
            Assert.Equal("true", cmdEnv.GetProperty("DOTNET_WATCH_RESTART_ON_RUDE_EDIT").GetString());
        }

        // 4. --configuration Release --watch (without --no-tunnel): emits Release relay warning, disables watch & hotReload.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "--configuration", "Release", "--watch", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Equal("Release", root.GetProperty("configuration").GetString());
            Assert.Equal("none", root.GetProperty("tunnelMode").GetString());
            Assert.False(root.GetProperty("hotReloadEnabled").GetBoolean());
            string[] args = root.GetProperty("commands")[0].GetProperty("arguments").EnumerateArray()
                .Select(static e => e.GetString()!).ToArray();
            Assert.Equal("run", args[0]);
            string[] warnings = root.GetProperty("warnings").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains(warnings, static w => w.Contains("automatically disables the Web diagnostics relay", StringComparison.Ordinal));
        }

        // 5. --configuration Release --no-tunnel: does NOT emit duplicate Release relay warning.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "-c", "Release", "--no-tunnel", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Empty(doc.RootElement.GetProperty("warnings").EnumerateArray());
        }

        // 6. Human --dry-run output (no --json).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            string text = stdout.ToString();
            Assert.Contains("Target:      web (Browser (WebAssembly))", text, StringComparison.Ordinal);
            Assert.Contains("Tunnel:      web-relay (port=5924)", text, StringComparison.Ordinal);
            Assert.Contains("Commands:", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RunWeb_Helpers_AutoLaunchListeningUrlBrowserUrlAndSafeStartInfo()
    {
        // ShouldAutoLaunchWebBrowser matrix.
        var defaultOpts = new RunCommandOptions();
        Assert.True(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv()));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(new RunCommandOptions { NoBrowser = true }, new FakeDoctorEnv()));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(new RunCommandOptions { NonInteractive = true }, new FakeDoctorEnv()));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["CI"] = "1" })));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["CI"] = "true" })));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["CI"] = "yes" })));
        Assert.True(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["CI"] = "false" })));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["RAVIA_NO_BROWSER"] = "1" })));
        Assert.False(RunTargetAdapters.ShouldAutoLaunchWebBrowser(defaultOpts, new FakeDoctorEnv(envVars: new() { ["RAVIA_NO_BROWSER"] = "TRUE" })));

        // TryExtractWebListeningUrl matrix.
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl(null, out Uri? nullUri));
        Assert.Null(nullUri);
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl("   ", out Uri? wsUri));
        Assert.Null(wsUri);
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl("Building project...", out Uri? logUri));
        Assert.Null(logUri);
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl("Now listening on: ftp://127.0.0.1:21", out Uri? ftpUri));
        Assert.Null(ftpUri);
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl("Now listening on: ws://127.0.0.1:5177", out Uri? wsSchemeUri));
        Assert.Null(wsSchemeUri);
        Assert.False(RunTargetAdapters.TryExtractWebListeningUrl("Now listening on: not-a-uri", out Uri? badUri));
        Assert.Null(badUri);

        Assert.True(RunTargetAdapters.TryExtractWebListeningUrl("Now listening on: http://127.0.0.1:5177", out Uri? httpUri));
        Assert.Equal("http://127.0.0.1:5177/", httpUri?.AbsoluteUri);

        Assert.True(RunTargetAdapters.TryExtractWebListeningUrl("  now listening on: https://localhost:7042 (Press Ctrl+C)", out Uri? httpsUri));
        Assert.Equal("https://localhost:7042/", httpsUri?.AbsoluteUri);

        Assert.True(RunTargetAdapters.TryExtractWebListeningUrl("App url: http://localhost:5000\tready", out Uri? appUri));
        Assert.Equal("http://localhost:5000/", appUri?.AbsoluteUri);

        // BuildDiagnosticsBrowserUrl matrix.
        Assert.Throws<ArgumentNullException>(() => RunTargetAdapters.BuildDiagnosticsBrowserUrl(null!, 5921));
        var baseUri = new Uri("http://127.0.0.1:5177/");
        Assert.Equal("http://127.0.0.1:5177/", RunTargetAdapters.BuildDiagnosticsBrowserUrl(baseUri, null));
        Assert.Equal("http://127.0.0.1:5177/", RunTargetAdapters.BuildDiagnosticsBrowserUrl(baseUri, 0));
        Assert.Equal("http://127.0.0.1:5177/", RunTargetAdapters.BuildDiagnosticsBrowserUrl(baseUri, 65536));
        Assert.Equal("http://127.0.0.1:5177/#ravia-diag-port=5921", RunTargetAdapters.BuildDiagnosticsBrowserUrl(baseUri, 5921));
        Assert.Equal(
            "http://127.0.0.1:5177/app#ravia-diag-port=5922",
            RunTargetAdapters.BuildDiagnosticsBrowserUrl(new Uri("http://127.0.0.1:5177/app#existing"), 5922));

        // CreateSafeBrowserLaunchStartInfo across macOS, Windows, Linux, unknown OS, and unsafe URLs.
        var macEnv = new FakeDoctorEnv(isMacOS: true, isWindows: false, isLinux: false);
        var winEnv = new FakeDoctorEnv(isMacOS: false, isWindows: true, isLinux: false);
        var linuxEnv = new FakeDoctorEnv(isMacOS: false, isWindows: false, isLinux: true);
        var unknownOsEnv = new FakeDoctorEnv(isMacOS: false, isWindows: false, isLinux: false);

        Assert.Null(RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("javascript:alert(1)", macEnv));
        Assert.Null(RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("file:///etc/passwd", macEnv));
        Assert.Null(RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("not-a-uri", macEnv));
        Assert.Null(RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("http://127.0.0.1:5177/", unknownOsEnv));

        ProcessStartInfo? macPsi = RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("http://127.0.0.1:5177/#ravia-diag-port=5921", macEnv);
        Assert.NotNull(macPsi);
        Assert.Equal("open", macPsi!.FileName);
        Assert.False(macPsi.UseShellExecute);
        Assert.True(macPsi.CreateNoWindow);
        Assert.Equal(["http://127.0.0.1:5177/#ravia-diag-port=5921"], macPsi.ArgumentList);

        ProcessStartInfo? winPsi = RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("https://localhost:5177/", winEnv);
        Assert.NotNull(winPsi);
        Assert.Equal("https://localhost:5177/", winPsi!.FileName);
        Assert.True(winPsi.UseShellExecute);

        ProcessStartInfo? linuxPsi = RunTargetAdapters.CreateSafeBrowserLaunchStartInfo("http://127.0.0.1:5177/", linuxEnv);
        Assert.NotNull(linuxPsi);
        Assert.Equal("xdg-open", linuxPsi!.FileName);
        Assert.False(linuxPsi.UseShellExecute);
        Assert.True(linuxPsi.CreateNoWindow);
        Assert.Equal(["http://127.0.0.1:5177/"], linuxPsi.ArgumentList);
    }

    [Fact]
    public async Task RunWeb_LiveSession_PinsOriginAndLaunchesBrowserOnceOnListeningUrl()
    {
        using var tmp = new TempWorkspace();
        string webProj = tmp.WriteFile(
            "LiveWeb/LiveApp.Web/LiveApp.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
              </PropertyGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv();
        var runner = new ScriptedProcessRunner((_, _) => new ProcessCommandResult(0, string.Empty, string.Empty));
        var launchedUrls = new List<string>();
        FakeWebRelay? createdRelay = null;

        var streamingRunner = new ScriptedStreamingProcessRunner((startInfo, onStdOut, _) =>
        {
            Assert.Equal("dotnet", startInfo.FileName);
            onStdOut?.Invoke("Now listening on: http://127.0.0.1:5177");
            onStdOut?.Invoke("Now listening on: http://0.0.0.0:5177");
            onStdOut?.Invoke("App url: http://127.0.0.1:5177");
            return new CompletedStreamingProcessHandle(exitCode: 0);
        });

        var deps = new RunCommandDependencies(
            StreamingRunner: streamingRunner,
            PortProbe: new FixedPortProbe(5921),
            KeySource: new NonInteractiveKeySource(),
            BrowserLauncher: url => launchedUrls.Add(url),
            WebDiagnosticsRelayFactory: port =>
            {
                createdRelay = new FakeWebRelay(port);
                return createdRelay;
            });

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(
            ["run", webProj, "-t", "web"],
            stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);

        Assert.Equal(0, exit);
        Assert.NotNull(createdRelay);
        Assert.True(createdRelay!.Disposed);
        Assert.Contains(new Uri("http://127.0.0.1:5177/"), createdRelay.PinnedOrigins);
        Assert.Single(launchedUrls);
        Assert.Equal("http://127.0.0.1:5177/#ravia-diag-port=5921", launchedUrls[0]);
    }

    // =========================================================================
    // 3. WebDiagnosticsRelayServer
    // =========================================================================

    [Fact]
    public async Task WebDiagnosticsRelay_StartValidation_AndOriginValidationMatrix()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WebDiagnosticsRelayServer.Start(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WebDiagnosticsRelayServer.Start(65536));

        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(0);
        Assert.Throws<ArgumentNullException>(() => relay.PinAllowedBrowserOrigin(null!));
        Assert.Throws<ArgumentException>(() => relay.PinAllowedBrowserOrigin(new Uri("/relative", UriKind.Relative)));
        Assert.Throws<ArgumentException>(() => relay.PinAllowedBrowserOrigin(new Uri("ws://127.0.0.1:5177/")));
        Assert.Throws<ArgumentException>(() => relay.PinAllowedBrowserOrigin(new Uri("http://example.com:5177/")));
        Assert.Throws<ArgumentException>(() => relay.PinAllowedBrowserOrigin(new Uri("http://192.168.1.10:5177/")));

        var pinnedHttp = new Uri("http://127.0.0.1:5177/");
        var pinnedHttps = new Uri("https://localhost:8443/");

        // Null / invalid inputs.
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5177", null));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer(null, pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("   ", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5177", new Uri("/rel", UriKind.Relative)));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5177", new Uri("ws://127.0.0.1:5177/")));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5177", new Uri("http://example.com:5177/")));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("not a valid uri", pinnedHttp));

        // Malformed / mismatched origins.
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://user@localhost:5177", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://user:pass@127.0.0.1:5177", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5177/app", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5177/?q=1", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5177/#frag", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("https://localhost:5177", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5178", pinnedHttp));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://evil.example:5177", pinnedHttp));

        // Valid loopback origins.
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5177", pinnedHttp));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5177", pinnedHttp));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://[::1]:5177", pinnedHttp));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("https://127.0.0.1:8443", pinnedHttps));
    }

    [Fact]
    public async Task WebDiagnosticsRelay_HttpHandshakeErrors_404_400_And403()
    {
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(0);
        int port = relay.BoundPort;

        // 404 on unknown paths.
        Assert.Equal(404, await ProbeRawRequestStatusAsync(port, BuildUpgradeRequest(port, "/does-not-exist", origin: null)));
        Assert.Equal(404, await ProbeRawRequestStatusAsync(port, BuildUpgradeRequest(port, "/api/v1", origin: null)));

        // 400 on missing WebSocket upgrade headers, missing Sec-WebSocket-Key, and non-GET method.
        string plainGet = $"GET / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n";
        Assert.Equal(400, await ProbeRawRequestStatusAsync(port, plainGet));

        string missingKey =
            $"GET / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n";
        Assert.Equal(400, await ProbeRawRequestStatusAsync(port, missingKey));

        string postReq = $"POST / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n";
        Assert.Equal(400, await ProbeRawRequestStatusAsync(port, postReq));

        // 403 on /ravia-web-agent before pin.
        Assert.Equal(403, await ProbeRawRequestStatusAsync(port, BuildUpgradeRequest(port, WebDiagnosticsRelayServer.AgentPath, "http://127.0.0.1:5177")));

        // Pin origin and verify 403 on every mismatched / malformed Origin.
        relay.PinAllowedBrowserOrigin(new Uri("http://127.0.0.1:5177/"));

        string[] rejectedOrigins =
        [
            "http://user@localhost:5177",
            "http://localhost:5177/path",
            "http://localhost:5177/?query=1",
            "http://localhost:5177/#frag",
            "http://localhost:9999",
            "https://localhost:5177",
            "http://evil.example:5177",
        ];

        for (int i = 0; i < rejectedOrigins.Length; i++)
        {
            int status = await ProbeRawRequestStatusAsync(
                port,
                BuildUpgradeRequest(port, WebDiagnosticsRelayServer.AgentPath, rejectedOrigins[i]));
            Assert.Equal(403, status);
        }

        // 403 on '/' when any Origin header is present (CSWSH protection).
        Assert.Equal(403, await ProbeRawRequestStatusAsync(port, BuildUpgradeRequest(port, "/", "http://127.0.0.1:5177")));
    }

    [Fact]
    public async Task WebDiagnosticsRelay_JsonRpcErrors_NoAgent_ParseAndInvalidRequest_AndNotifications()
    {
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(0);
        int port = relay.BoundPort;
        relay.PinAllowedBrowserOrigin(new Uri("http://127.0.0.1:5177/"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new ClientWebSocket();
        await client.ConnectAsync(relay.BoundEndpoint, cts.Token);

        // 1. No browser agent connected -> request with numeric id receives -32003 preserving id.
        await SendTextAsync(client, "{\"jsonrpc\":\"2.0\",\"id\":42,\"method\":\"driver.getFrameMetrics\"}", cts.Token);
        using (JsonDocument resp = JsonDocument.Parse(await ReceiveTextAsync(client, cts.Token)))
        {
            Assert.Equal(42, resp.RootElement.GetProperty("id").GetInt32());
            Assert.Equal(DiagnosticsRpcErrorCodes.SurfaceUnavailable, resp.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        // 2. No browser agent connected -> request with string id receives -32003 preserving string id.
        await SendTextAsync(client, "{\"jsonrpc\":\"2.0\",\"id\":\"req-str\",\"method\":\"driver.getFrameMetrics\"}", cts.Token);
        using (JsonDocument resp = JsonDocument.Parse(await ReceiveTextAsync(client, cts.Token)))
        {
            Assert.Equal("req-str", resp.RootElement.GetProperty("id").GetString());
            Assert.Equal(DiagnosticsRpcErrorCodes.SurfaceUnavailable, resp.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        // 3. Notification (no id) when no agent connected is dropped cleanly; binary & empty text frames ignored.
        await SendTextAsync(client, "{\"jsonrpc\":\"2.0\",\"method\":\"events.noop\"}", cts.Token);
        await client.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, endOfMessage: true, cts.Token);
        await client.SendAsync(Array.Empty<byte>(), WebSocketMessageType.Text, endOfMessage: true, cts.Token);

        // 4. Malformed JSON -> -32700 ParseError with id: null.
        await SendTextAsync(client, "{broken json", cts.Token);
        using (JsonDocument resp = JsonDocument.Parse(await ReceiveTextAsync(client, cts.Token)))
        {
            Assert.Equal(JsonValueKind.Null, resp.RootElement.GetProperty("id").ValueKind);
            Assert.Equal(DiagnosticsRpcErrorCodes.ParseError, resp.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        // 5. Non-object JSON array & primitive -> -32600 InvalidRequest with id: null.
        foreach (string nonObject in new[] { "[1,2,3]", "123" })
        {
            await SendTextAsync(client, nonObject, cts.Token);
            using JsonDocument resp = JsonDocument.Parse(await ReceiveTextAsync(client, cts.Token));
            Assert.Equal(JsonValueKind.Null, resp.RootElement.GetProperty("id").ValueKind);
            Assert.Equal(DiagnosticsRpcErrorCodes.InvalidRequest, resp.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        // 6. Connect browser agent -> notification forwarded verbatim, malformed agent payloads ignored, fragmented frame reassembled.
        using var agent = new ClientWebSocket();
        agent.Options.SetRequestHeader("Origin", "http://localhost:5177");
        await agent.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{WebDiagnosticsRelayServer.AgentPath}"), cts.Token);
        await WaitUntilAsync(() => relay.IsBrowserAgentConnected, TimeSpan.FromSeconds(2));
        Assert.True(relay.IsBrowserAgentConnected);

        // Notification without id reaches agent verbatim.
        string notification = "{\"jsonrpc\":\"2.0\",\"method\":\"notify.ping\"}";
        await SendTextAsync(client, notification, cts.Token);
        Assert.Equal(notification, await ReceiveTextAsync(agent, cts.Token));

        // Agent sends invalid/unmatched payloads -> relay ignores them without dropping agent.
        await SendTextAsync(agent, "not-json", cts.Token);
        await SendTextAsync(agent, "[]", cts.Token);
        await SendTextAsync(agent, "{\"jsonrpc\":\"2.0\",\"id\":\"non-numeric\",\"result\":{}}", cts.Token);
        await SendTextAsync(agent, "{\"jsonrpc\":\"2.0\",\"id\":999999,\"result\":{}}", cts.Token);

        // Fragmented multi-frame client request is reassembled and round-tripped cleanly.
        byte[] part1 = s_utf8NoBom.GetBytes("{\"jsonrpc\":\"2.0\",");
        byte[] part2 = s_utf8NoBom.GetBytes("\"id\":\"frag-1\",\"method\":\"echo\"}");
        await client.SendAsync(part1, WebSocketMessageType.Text, endOfMessage: false, cts.Token);
        await client.SendAsync(part2, WebSocketMessageType.Text, endOfMessage: true, cts.Token);

        string forwarded = await ReceiveTextAsync(agent, cts.Token);
        using (JsonDocument fwdDoc = JsonDocument.Parse(forwarded))
        {
            long relayId = fwdDoc.RootElement.GetProperty("id").GetInt64();
            Assert.Equal("echo", fwdDoc.RootElement.GetProperty("method").GetString());
            await SendTextAsync(agent, $"{{\"jsonrpc\":\"2.0\",\"id\":{relayId},\"result\":{{\"ok\":true}}}}", cts.Token);
        }

        using (JsonDocument clientReply = JsonDocument.Parse(await ReceiveTextAsync(client, cts.Token)))
        {
            Assert.Equal("frag-1", clientReply.RootElement.GetProperty("id").GetString());
            Assert.True(clientReply.RootElement.GetProperty("result").GetProperty("ok").GetBoolean());
        }
    }

    [Fact]
    public async Task WebDiagnosticsRelay_ClientDisconnectCleanup_AgentPingPongClose_AndDisposeIdempotency()
    {
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(0);
        int port = relay.BoundPort;
        relay.PinAllowedBrowserOrigin(new Uri("http://127.0.0.1:5177/"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // 1. Raw RFC 6455 browser agent: verify Ping -> Pong, client disconnect cleanup, and Close -> Close.
        using (var agentTcp = new TcpClient())
        {
            await agentTcp.ConnectAsync("127.0.0.1", port, cts.Token);
            using NetworkStream agentStream = agentTcp.GetStream();

            byte[] upgradeBytes = Encoding.ASCII.GetBytes(
                BuildUpgradeRequest(port, WebDiagnosticsRelayServer.AgentPath, "http://localhost:5177"));
            await agentStream.WriteAsync(upgradeBytes, cts.Token);
            await agentStream.FlushAsync(cts.Token);

            string handshakeHeader = await ReadHttpHeaderUntilCrlfCrlfAsync(agentStream, cts.Token);
            Assert.StartsWith("HTTP/1.1 101 ", handshakeHeader, StringComparison.Ordinal);

            await WaitUntilAsync(() => relay.IsBrowserAgentConnected, TimeSpan.FromSeconds(2));
            Assert.True(relay.IsBrowserAgentConnected);

            // Send masked RFC 6455 Ping frame ("ping") -> expect unmasked Pong frame ("ping").
            byte[] pingPayload = Encoding.ASCII.GetBytes("ping");
            await SendMaskedClientFrameAsync(agentStream, opcode: 0x09, pingPayload, cts.Token);
            (byte pongOpcode, byte[] pongPayload) = await ReadServerFrameAsync(agentStream, cts.Token);
            Assert.Equal(0x0A, pongOpcode);
            Assert.Equal("ping", Encoding.ASCII.GetString(pongPayload));

            // Connect local client, send a request so it is pending in relay, then gracefully close the client.
            using (var client = new ClientWebSocket())
            {
                await client.ConnectAsync(relay.BoundEndpoint, cts.Token);
                await SendTextAsync(client, "{\"jsonrpc\":\"2.0\",\"id\":\"c1\",\"method\":\"pending.cleanup\"}", cts.Token);

                (byte textOpcode, byte[] reqBytes) = await ReadServerFrameAsync(agentStream, cts.Token);
                Assert.Equal(0x01, textOpcode);
                using JsonDocument reqDoc = JsonDocument.Parse(reqBytes);
                long relayId = reqDoc.RootElement.GetProperty("id").GetInt64();
                Assert.Equal("pending.cleanup", reqDoc.RootElement.GetProperty("method").GetString());

                // Client closes cleanly while request is still pending -> relay cleans up pending map.
                await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "client bye", cts.Token);

                // Late reply from agent for the disconnected client is safely ignored by relay.
                byte[] lateReply = s_utf8NoBom.GetBytes($"{{\"jsonrpc\":\"2.0\",\"id\":{relayId},\"result\":{{}}}}");
                await SendMaskedClientFrameAsync(agentStream, opcode: 0x01, lateReply, cts.Token);
            }

            // Send masked RFC 6455 Close frame (status 1000) -> relay responds with Close frame and disconnects agent.
            byte[] closeBody = [0x03, 0xE8];
            await SendMaskedClientFrameAsync(agentStream, opcode: 0x08, closeBody, cts.Token);
            (byte closeOpcode, byte[] closePayload) = await ReadServerFrameAsync(agentStream, cts.Token);
            Assert.Equal(0x08, closeOpcode);
            Assert.True(closePayload.Length >= 2);
        }

        await WaitUntilAsync(() => !relay.IsBrowserAgentConnected, TimeSpan.FromSeconds(2));
        Assert.False(relay.IsBrowserAgentConnected);

        // 2. Connect fresh client + agent, then verify DisposeAsync is idempotent even with active sockets.
        using var liveAgent = new ClientWebSocket();
        liveAgent.Options.SetRequestHeader("Origin", "http://127.0.0.1:5177");
        await liveAgent.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{WebDiagnosticsRelayServer.AgentPath}"), cts.Token);
        using var liveClient = new ClientWebSocket();
        await liveClient.ConnectAsync(relay.BoundEndpoint, cts.Token);
        await WaitUntilAsync(() => relay.IsBrowserAgentConnected, TimeSpan.FromSeconds(2));

        await relay.DisposeAsync();
        await relay.DisposeAsync();
        Assert.False(relay.IsBrowserAgentConnected);
    }

    // =========================================================================
    // 4. AddCommand.Web
    // =========================================================================

    [Fact]
    public async Task AddWeb_InvalidRenderer_DryRunHumanAndJson_AndFromScratchModes()
    {
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "SingleWeb/Acme/Acme.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <RootNamespace>Acme</RootNamespace>
                <ApplicationTitle>Acme</ApplicationTitle>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
                <RaviaAsset Include="../outside/secret.png" />
                <RaviaFont Include="../outside/bad.ttf" />
                <RaviaFont Include="Fonts/Inter.ttf" Family="Inter" />
              </ItemGroup>
            </Project>
            """);

        // 1. Invalid --renderer value -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--renderer", "vulkan", "--project", csproj], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("Unsupported --renderer value 'vulkan'", stderr.ToString(), StringComparison.Ordinal);
        }

        // 2. --renderer on non-web feature -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "camera", "--renderer", "webgpu", "--project", csproj], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("only supported with 'ravia add web' or 'ravia add webgpu'", stderr.ToString(), StringComparison.Ordinal);
        }

        // 3. Missing value for --renderer and --web-renderer -> exit 2.
        foreach (string flag in new[] { "--renderer", "--web-renderer" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", flag], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains($"Missing value for '{flag}'", stderr.ToString(), StringComparison.Ordinal);
        }

        // 4. --dry-run human output (writes zero files).
        string webCsprojPath = Path.Combine(tmp.Root, "SingleWeb", "Acme.Web", "Acme.Web.csproj");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", csproj, "--dry-run"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.False(File.Exists(webCsprojPath));
            string text = stdout.ToString();
            Assert.Contains("[dry-run] Created companion WebAssembly project (html)", text, StringComparison.Ordinal);
            Assert.Contains("Note: Run 'ravia run -t web --watch'", text, StringComparison.Ordinal);
        }

        // 5. --dry-run --json for webgpu (writes zero files).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--project", csproj, "--dry-run", "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.False(File.Exists(webCsprojPath));
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());
            Assert.Equal("Ravia.WebGpu", doc.RootElement.GetProperty("corePackage").GetString());
        }

        // 6. From-scratch `ravia add webgpu`: default Assets fallback, traversal items skipped, exact font forwarded, webgpu index.html.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--project", csproj], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.True(File.Exists(webCsprojPath));

            string webXml = File.ReadAllText(webCsprojPath);
            Assert.Contains("<RaviaWebRenderer>webgpu</RaviaWebRenderer>", webXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"../Acme/Assets/**\"", webXml, StringComparison.Ordinal);
            Assert.Contains("<RaviaFont Include=\"../Acme/Fonts/Inter.ttf\" Link=\"Fonts/Inter.ttf\" Family=\"Inter\" />", webXml, StringComparison.Ordinal);
            Assert.DoesNotContain("secret.png", webXml, StringComparison.Ordinal);
            Assert.DoesNotContain("bad.ttf", webXml, StringComparison.Ordinal);

            string indexHtml = File.ReadAllText(Path.Combine(tmp.Root, "SingleWeb", "Acme.Web", "wwwroot", "index.html"));
            Assert.Contains("<canvas id=\"ravia-webgpu-canvas\"></canvas>", indexHtml, StringComparison.Ordinal);
            Assert.Contains("<div id=\"app\" hidden></div>", indexHtml, StringComparison.Ordinal);
            Assert.Contains("ravia run -t web --watch --web-renderer webgpu", stdout.ToString(), StringComparison.Ordinal);
        }

        // 7. From-scratch `ravia add web --renderer both` generates dual-grid HTML shell.
        string dualCsproj = tmp.WriteFile(
            "DualWs/DualApp/DualApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--renderer", "both", "--project", dualCsproj], stdout, stderr);
            Assert.Equal(0, exit);
            string html = File.ReadAllText(Path.Combine(tmp.Root, "DualWs", "DualApp.Web", "wwwroot", "index.html"));
            Assert.Contains("class=\"ravia-dual-grid\"", html, StringComparison.Ordinal);
            Assert.Contains("<div id=\"app\"></div>", html, StringComparison.Ordinal);
            Assert.Contains("<canvas id=\"ravia-webgpu-canvas\"></canvas>", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AddWeb_UpgradeExistingWebToWebGpu_Idempotency_AndNonRaviaAppRepoGate()
    {
        using var tmp = new TempWorkspace();
        // Single-line <Solution></Solution> without trailing newline tests RegisterProjectInSlnx else branch.
        string slnxPath = tmp.WriteFile("UpgradeWs/Demo.slnx", "<Solution><Project Path=\"Demo/Demo.csproj\" /></Solution>");
        string coreCsproj = tmp.WriteFile(
            "UpgradeWs/Demo/Demo.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
            </Project>
            """);

        // 1. Add web (human output).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", coreCsproj], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Contains("Demo.Web/Demo.Web.csproj", File.ReadAllText(slnxPath), StringComparison.Ordinal);
        }

        // 2. Upgrade existing web project to webgpu (default renderer becomes webgpu) -> updates csproj + injects canvas.
        string webCsproj = Path.Combine(tmp.Root, "UpgradeWs", "Demo.Web", "Demo.Web.csproj");
        string indexHtmlPath = Path.Combine(tmp.Root, "UpgradeWs", "Demo.Web", "wwwroot", "index.html");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--project", coreCsproj], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Contains("<RaviaWebRenderer>webgpu</RaviaWebRenderer>", File.ReadAllText(webCsproj), StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.WebGpu\"", File.ReadAllText(webCsproj), StringComparison.Ordinal);
            Assert.Contains("<canvas id=\"ravia-webgpu-canvas\"></canvas>", File.ReadAllText(indexHtmlPath), StringComparison.Ordinal);
        }

        // 3. Re-running `ravia add webgpu` is idempotent (human message, modified == false, no duplicate slnx entry).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--project", coreCsproj], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Contains("already installed and wired (no changes made)", stdout.ToString(), StringComparison.Ordinal);
            string slnxText = File.ReadAllText(slnxPath);
            int firstIdx = slnxText.IndexOf("Demo.Web/Demo.Web.csproj", StringComparison.Ordinal);
            int lastIdx = slnxText.LastIndexOf("Demo.Web/Demo.Web.csproj", StringComparison.Ordinal);
            Assert.Equal(firstIdx, lastIdx);
        }

        // 4. Pre-existing repo-gated .Web.csproj WITHOUT Ravia.App + body-less index.html -> exercises direct repo ref path.
        string manualCore = tmp.WriteFile(
            "ManualWs/Custom/Custom.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/fake/repo</RaviaRepoRoot>
              </PropertyGroup>
            </Project>
            """);
        string manualWeb = tmp.WriteFile(
            "ManualWs/Custom.Web/Custom.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/fake/repo</RaviaRepoRoot>
              </PropertyGroup>
            </Project>
            """);
        string bodylessHtml = tmp.WriteFile("ManualWs/Custom.Web/wwwroot/index.html", "<html><div id=\"app\"></div></html>");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--project", manualCore, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string webXml = File.ReadAllText(manualWeb);
            Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Web/Ravia.Web.csproj", webXml, StringComparison.Ordinal);
            Assert.Contains("$(RaviaRepoRoot)/src/Ravia.WebGpu/Ravia.WebGpu.csproj", webXml, StringComparison.Ordinal);
            Assert.Equal("<html><div id=\"app\"></div></html>", File.ReadAllText(bodylessHtml));
        }
    }

    [Fact]
    public async Task AddWeb_SplitWorkspace_RepoGated_FallbackAppCs_FeatureSync_AndSanitizeNamespace()
    {
        using var tmp = new TempWorkspace();
        string fakeRepoRoot = Path.Combine(tmp.Root, "FakeRaviaRepo");
        tmp.WriteFile("FakeRaviaRepo/src/Ravia.Camera.Web/Ravia.Camera.Web.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        // 1. Repo-gated --split workspace WITHOUT AppBootstrap -> exercises ApplySplitSharedWebSupport repo branch
        //    and EnsureSplitSharedAppCs generic TODO App.cs fallback.
        string sharedCsproj = tmp.WriteFile(
            "SplitRepo/Suite.Shared/Suite.Shared.csproj",
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RootNamespace>Suite</RootNamespace>
                <ApplicationTitle>Suite "App"</ApplicationTitle>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">{fakeRepoRoot}</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        tmp.WriteFile(
            "SplitRepo/Suite.Desktop/Suite.Desktop.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Suite.Shared/Suite.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        string splitWebCsproj = Path.Combine(tmp.Root, "SplitRepo", "Suite.Web", "Suite.Web.csproj");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", sharedCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string sharedXml = File.ReadAllText(sharedCsproj);
            Assert.Contains("<RaviaEnableWebLibrary>true</RaviaEnableWebLibrary>", sharedXml, StringComparison.Ordinal);
            Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Web/Ravia.Web.csproj", sharedXml, StringComparison.Ordinal);

            string appCs = File.ReadAllText(Path.Combine(tmp.Root, "SplitRepo", "Suite.Shared", "App.cs"));
            Assert.Contains("// TODO: Register your root component", appCs, StringComparison.Ordinal);
            Assert.Contains("UseWindowTitle(\"Suite \\\"App\\\"\")", appCs, StringComparison.Ordinal);
            Assert.True(File.Exists(splitWebCsproj));

            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            string[] notes = doc.RootElement.GetProperty("notes").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains(notes, static n => n.Contains("Scaffolded 'App.cs'", StringComparison.Ordinal));
        }

        // 2. Adding `camera` (local Ravia.Camera.Web.csproj exists) wires local ProjectReference & targets Import into Suite.Web.csproj.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "camera", "--project", sharedCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string webXml = File.ReadAllText(splitWebCsproj);
            Assert.Contains("Include=\"Ravia.Camera.Web\"", webXml, StringComparison.Ordinal);
            Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Web/Ravia.Camera.Web.csproj", webXml, StringComparison.Ordinal);
            Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Web/buildTransitive/Ravia.Camera.Web.targets", webXml, StringComparison.Ordinal);
        }

        // 3. Adding `audio` (local Ravia.Audio.Web.csproj does NOT exist) adds NuGet ref and emits fallback note.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "audio", "--project", sharedCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string webXml = File.ReadAllText(splitWebCsproj);
            Assert.Contains("Include=\"Ravia.Audio.Web\"", webXml, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Audio.Web.csproj", webXml, StringComparison.Ordinal);

            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            string[] notes = doc.RootElement.GetProperty("notes").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains(notes, static n => n.Contains("Ravia.Audio.Web", StringComparison.Ordinal) && n.Contains("skipped", StringComparison.Ordinal));
        }

        // 4. Adding non-web feature (`rust`, SupportsWeb == false) leaves Suite.Web.csproj unmodified.
        string webBeforeRust = File.ReadAllText(splitWebCsproj);
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "rust", "--project", sharedCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Equal(webBeforeRust, File.ReadAllText(splitWebCsproj));
        }

        // 5. Single-project repo-gated app with pre-installed `sqlite` syncs Ravia.Sqlite + Ravia.Sqlite.Generators analyzer!
        string sqlCore = tmp.WriteFile(
            "SqlWs/Notes/Notes.csproj",
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">{fakeRepoRoot}</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
                <PackageReference Include="Ravia.Sqlite" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", sqlCore, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string webXml = File.ReadAllText(Path.Combine(tmp.Root, "SqlWs", "Notes.Web", "Notes.Web.csproj"));
            Assert.Contains("Include=\"Ravia.Sqlite\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Ravia.Sqlite.Generators.csproj", webXml, StringComparison.Ordinal);
        }

        // 6. SanitizeCSharpNamespace edge cases.
        Assert.Equal("RaviaApp", AddCommand.SanitizeCSharpNamespace(string.Empty));
        Assert.Equal("RaviaApp", AddCommand.SanitizeCSharpNamespace("   "));
        Assert.Equal("RaviaApp", AddCommand.SanitizeCSharpNamespace("..."));
        Assert.Equal("_123app", AddCommand.SanitizeCSharpNamespace("123app"));
        Assert.Equal("Foo._2Bar.Baz_Qux", AddCommand.SanitizeCSharpNamespace("Foo.2Bar.Baz-Qux"));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static void SeedSyntheticWwwroot(string wwwrootDir, bool includeLargeAsset, bool omitBaseTag = false)
    {
        string fwDir = Path.Combine(wwwrootDir, "_framework");
        Directory.CreateDirectory(fwDir);

        string baseLine = omitBaseTag ? string.Empty : "    <base href=\"/\" />\n";
        string indexHtml =
            "<!DOCTYPE html>\n" +
            "<html lang=\"en\">\n" +
            "<head>\n" +
            "    <meta charset=\"utf-8\" />\n" +
            baseLine +
            "    <title>Synthetic</title>\n" +
            "</head>\n" +
            "<body>\n" +
            "    <div id=\"app\"></div>\n" +
            "    <script type=\"module\" src=\"./main.js\"></script>\n" +
            "</body>\n" +
            "</html>\n";
        File.WriteAllText(Path.Combine(wwwrootDir, "index.html"), indexHtml, s_utf8NoBom);
        File.WriteAllText(Path.Combine(wwwrootDir, "main.js"), new string('m', 1024), s_utf8NoBom);
        File.WriteAllText(Path.Combine(wwwrootDir, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>", s_utf8NoBom);

        int wasmSize = includeLargeAsset ? (1024 * 1024) + 8192 : 2048;
        byte[] wasm = new byte[wasmSize];
        for (int i = 0; i < wasm.Length; i++)
        {
            wasm[i] = (byte)((i * 31) & 0xFF);
        }

        File.WriteAllBytes(Path.Combine(fwDir, "dotnet.native.wasm"), wasm);
    }

    private static string BuildUpgradeRequest(int port, string path, string? origin) =>
        $"GET {path} HTTP/1.1\r\n" +
        $"Host: 127.0.0.1:{port}\r\n" +
        "Upgrade: websocket\r\n" +
        "Connection: Upgrade\r\n" +
        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
        "Sec-WebSocket-Version: 13\r\n" +
        (origin is not null ? $"Origin: {origin}\r\n" : string.Empty) +
        "\r\n";

    private static async Task<int> ProbeRawRequestStatusAsync(int port, string rawHttpRequest)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        using NetworkStream stream = tcp.GetStream();
        byte[] reqBytes = Encoding.ASCII.GetBytes(rawHttpRequest);
        await stream.WriteAsync(reqBytes);
        await stream.FlushAsync();

        byte[] respBuf = new byte[512];
        int read = await stream.ReadAsync(respBuf);
        string statusLine = Encoding.ASCII.GetString(respBuf, 0, read).Split("\r\n")[0];
        string[] parts = statusLine.Split(' ');
        return parts.Length >= 2 && int.TryParse(parts[1], out int code) ? code : 0;
    }

    private static async Task<string> ReadHttpHeaderUntilCrlfCrlfAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(256);
        byte[] one = new byte[1];
        while (bytes.Count < 4096)
        {
            int read = await stream.ReadAsync(one, ct);
            if (read <= 0)
            {
                break;
            }

            bytes.Add(one[0]);
            int n = bytes.Count;
            if (n >= 4 &&
                bytes[n - 4] == (byte)'\r' &&
                bytes[n - 3] == (byte)'\n' &&
                bytes[n - 2] == (byte)'\r' &&
                bytes[n - 1] == (byte)'\n')
            {
                break;
            }
        }

        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static async Task SendMaskedClientFrameAsync(Stream stream, byte opcode, byte[] payload, CancellationToken ct)
    {
        if (payload.Length >= 126)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "Test helper supports payloads under 126 bytes.");
        }

        byte[] mask = [0x13, 0x37, 0x5A, 0xA5];
        byte[] frame = new byte[2 + 4 + payload.Length];
        frame[0] = (byte)(0x80 | (opcode & 0x0F));
        frame[1] = (byte)(0x80 | payload.Length);
        Buffer.BlockCopy(mask, 0, frame, 2, 4);
        for (int i = 0; i < payload.Length; i++)
        {
            frame[6 + i] = (byte)(payload[i] ^ mask[i & 3]);
        }

        await stream.WriteAsync(frame, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<(byte Opcode, byte[] Payload)> ReadServerFrameAsync(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[2];
        await stream.ReadExactlyAsync(header, ct);
        byte opcode = (byte)(header[0] & 0x0F);
        int len = header[1] & 0x7F;
        if (len == 126)
        {
            byte[] ext = new byte[2];
            await stream.ReadExactlyAsync(ext, ct);
            len = (ext[0] << 8) | ext[1];
        }

        byte[] payload = new byte[len];
        if (len > 0)
        {
            await stream.ReadExactlyAsync(payload, ct);
        }

        return (opcode, payload);
    }

    private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        byte[] bytes = s_utf8NoBom.GetBytes(text);
        return ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buf = new byte[8192];
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await ws.ReceiveAsync(buf, ct);
            ms.Write(buf, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"ravia-w5c-cli-{Guid.NewGuid():N}");

        public TempWorkspace() => Directory.CreateDirectory(Root);

        public string WriteFile(string relativePath, string content)
        {
            string full = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content, s_utf8NoBom);
            return full;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                try
                {
                    Directory.Delete(Root, recursive: true);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private sealed class FakeDoctorEnv(
        bool isMacOS = true,
        bool isWindows = false,
        bool isLinux = false,
        Dictionary<string, string>? envVars = null) : IDoctorEnvironment
    {
        public bool IsMacOS { get; } = isMacOS;
        public bool IsWindows { get; } = isWindows;
        public bool IsLinux { get; } = isLinux;
        public string OsDisplayName => IsMacOS ? "macOS" : IsWindows ? "Windows" : IsLinux ? "Linux" : "Unknown";
        public Architecture ProcessArchitecture => Architecture.Arm64;
        public string HomeDirectory => Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => envVars is not null && envVars.TryGetValue(name, out string? v) ? v : null;
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public bool FileExists(string path) => File.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }

    private sealed class ScriptedProcessRunner(
        Func<string, IReadOnlyList<string>, ProcessCommandResult> handler) : IProcessCommandRunner
    {
        public List<(string FileName, IReadOnlyList<string> Arguments)> Invocations { get; } = new();

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments.ToArray()));
            return Task.FromResult(handler(fileName, arguments));
        }
    }

    private sealed class FixedPortProbe(int? port) : ILoopbackPortProbe
    {
        public bool IsPortAvailable(int p) => port is { } available && p == available;
        public int? FindAvailablePort(int startPort, int endPort) => port;
    }

    private sealed class ScriptedStreamingProcessRunner(
        Func<StreamingProcessStartInfo, Action<string>?, Action<string>?, IStreamingProcessHandle> starter) : IStreamingProcessRunner
    {
        public IStreamingProcessHandle Start(
            StreamingProcessStartInfo startInfo,
            Action<string>? onStdOut = null,
            Action<string>? onStdErr = null) =>
            starter(startInfo, onStdOut, onStdErr);
    }

    private sealed class CompletedStreamingProcessHandle(int exitCode) : IStreamingProcessHandle
    {
        public int ProcessId => 12345;
        public bool HasExited => true;
        public Task<int> WaitForExitAsync(CancellationToken ct = default) => Task.FromResult(exitCode);
        public void Terminate() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NonInteractiveKeySource : IInteractiveKeySource
    {
        public bool IsInteractive => false;
        public Task<char?> ReadKeyAsync(CancellationToken ct) => Task.FromResult<char?>(null);
    }

    private sealed class FakeWebRelay(int port) : IWebDiagnosticsRelay
    {
        public Uri BoundEndpoint { get; } = new($"ws://127.0.0.1:{port}/");
        public int BoundPort { get; } = port;
        public bool IsBrowserAgentConnected => false;
        public List<Uri> PinnedOrigins { get; } = new();
        public bool Disposed { get; private set; }

        public void PinAllowedBrowserOrigin(Uri devServerListeningUri)
        {
            if (!devServerListeningUri.IsAbsoluteUri ||
                (!string.Equals(devServerListeningUri.Host, "127.0.0.1", StringComparison.Ordinal) &&
                 !string.Equals(devServerListeningUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Non-loopback listening URI.", nameof(devServerListeningUri));
            }

            PinnedOrigins.Add(devServerListeningUri);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
