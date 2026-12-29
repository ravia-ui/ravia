using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Wave <c>9E</c> Slice <c>B9e</c> (<c>M16g.2</c> — Debug Hot Reload, <c>ClearCache</c>/<c>UpdateApplication</c>
/// Ordering, <c>ManifestShapeHash</c> Sensitivity, Release AOT Emit, and Stale Generated File Cleanup)
/// blocking Must-Fail verification (<c>B9e-MF5</c>–<c>B9e-MF7</c>).
/// </summary>
[Trait("Group", "msbuild")]
public sealed class LaneBM16ReloadAndStaleFilesTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class ProjectOptionsProvider(string rootNamespace, string projectDir, bool emitWeb = false) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.RaviaEmitWeb"] = emitWeb ? "true" : "false",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private static CSharpParseOptions CreateParseOpts(bool isDebug) =>
        CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithPreprocessorSymbols(isDebug ? new[] { "DEBUG" } : Array.Empty<string>());

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    [Fact]
    public void B9e_MF7_StaleGeneratedFiles_RoslynIncrementalAndMsBuildDiskCleanup()
    {
        // Part 1: Roslyn incremental driver drop on delete, rename, and remove-all (restoring zero-style fast path).
        CSharpParseOptions parseOpts = CreateParseOpts(isDebug: true);
        CSharpCompilation comp = RazorTestCompilation.Create([]);
        ISourceGenerator[] gens = [new RaviaStylesheetGenerator().AsSourceGenerator()];
        var optsProvider = new ProjectOptionsProvider("Mf7App", "/app", emitWeb: true);

        AdditionalText defText = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", "Button { padding: 8px; }\n");
        AdditionalText glassText = new InMemoryAdditionalText("/app/Styles/Glass.ravia.css", "Button { padding: 12px; }\n");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(gens, [defText, glassText], parseOpts, optsProvider);
        driver = driver.RunGenerators(comp);
        string step1Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("public static global::Ravia.DesignSystemId Glass", step1Src, StringComparison.Ordinal);
        string step1WebCss = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaWebDesignSystemCss.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("data-ravia-system=\\\"glass\\\"", step1WebCss, StringComparison.Ordinal);

        // Delete Glass.ravia.css -> DesignSystems.Glass AND stale Glass Web CSS rules disappear cleanly.
        driver = driver.RemoveAdditionalTexts([glassText]).RunGenerators(comp);
        string step2Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("DesignSystemId Glass", step2Src, StringComparison.Ordinal);
        string step2WebCss = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaWebDesignSystemCss.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("data-ravia-system=\\\"glass\\\"", step2WebCss, StringComparison.Ordinal);

        // Rename Default.ravia.css -> Compact.ravia.css
        AdditionalText compactText = new InMemoryAdditionalText("/app/Styles/Compact.ravia.css", "Button { padding: 4px; }\n");
        driver = driver.RemoveAdditionalTexts([defText]).AddAdditionalTexts([compactText]).RunGenerators(comp);
        string step3Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("DesignSystemId Compact", step3Src, StringComparison.Ordinal);

        // Remove all stylesheets -> zero-style fast path restored (0 emitted style files!).
        driver = driver.RemoveAdditionalTexts([compactText]).RunGenerators(comp);
        Assert.Empty(driver.GetRunResult().GeneratedTrees);

        // Part 2: Real multi-step MSBuild dotnet build under /tmp/ravia-b9e-* with EmitCompilerGeneratedFiles=true
        // using SDK default $(IntermediateOutputPath)generated (NOT setting CompilerGeneratedFilesOutputPath!).
        string repoRoot = FindRepoRoot();
        string baseTmp = Directory.Exists("/private/tmp") ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : "/tmp";
        string tempDir = Path.Combine(baseTmp, "ravia-b9e-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string raviaCsproj = Path.Combine(repoRoot, "src", "Ravia", "Ravia.csproj");
            string compilerCsproj = Path.Combine(repoRoot, "src", "Ravia.Compiler", "Ravia.Compiler.csproj");
            string compilerProps = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
            string compilerTargets = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.targets");

            string projPath = Path.Combine(tempDir, "StaleTestApp.csproj");
            File.WriteAllText(projPath, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{compilerProps}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{raviaCsproj}" />
                    <ProjectReference Include="{compilerCsproj}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                  </ItemGroup>
                  <Import Project="{compilerTargets}" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(tempDir, "Anchor.cs"), "namespace StaleTestApp; public static class Anchor { }\n");
            string glassFile = Path.Combine(stylesDir, "Glass.ravia.css");
            File.WriteAllText(glassFile, "Button { padding: 10px; }\n");

            string genProvidersPath = Path.Combine(
                tempDir, "obj", "Debug", "net11.0", "generated",
                "Ravia.Compiler", "Ravia.Compiler.Styling.RaviaStylesheetGenerator",
                "RaviaStyleProviders.g.cs");

            // Build 1: generates RaviaStyleProviders.g.cs in default $(IntermediateOutputPath)generated.
            RunDotnetBuild(projPath);
            Assert.True(File.Exists(genProvidersPath), $"Expected generated file at '{genProvidersPath}'.");

            // Build 2: second NO-OP incremental build MUST preserve valid RaviaStyleProviders.g.cs on disk!
            RunDotnetBuild(projPath, noRestore: true);
            Assert.True(File.Exists(genProvidersPath), "No-op incremental rebuild must NOT delete valid RaviaStyleProviders.g.cs on disk.");

            // Build 3: delete Glass.ravia.css -> stale RaviaStyleProviders.g.cs MUST be cleaned from disk!
            File.Delete(glassFile);
            RunDotnetBuild(projPath, noRestore: true);
            Assert.False(File.Exists(genProvidersPath), "Deleting the last stylesheet must clean stale RaviaStyleProviders.g.cs from disk.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void RunDotnetBuild(string csprojPath, bool noRestore = false)
    {
        var psi = new ProcessStartInfo("dotnet", $"build \"{csprojPath}\" -c Debug -nr:false --nologo {(noRestore ? "--no-restore" : string.Empty)}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch dotnet build subprocess.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

        const int timeoutMs = 120_000;
        const int killExitWaitMs = 10_000;
        const int pipeDrainWaitMs = 5_000;
        if (!proc.WaitForExit(timeoutMs))
        {
            string? killError = null;
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                killError = $"{ex.GetType().Name}: {ex.Message}";
            }

            bool exitedAfterKill = proc.WaitForExit(killExitWaitMs);
            bool drained = Task.WhenAll(stdoutTask, stderrTask).Wait(pipeDrainWaitMs);
            if (!drained)
            {
                try { proc.StandardOutput.Close(); } catch { }
                try { proc.StandardError.Close(); } catch { }
            }

            string partialOut = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : "<stdout drain timed out>";
            string partialErr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : "<stderr drain timed out>";
            string killNote = killError is null ? string.Empty : $"\nKill error: {killError}";
            string exitNote = exitedAfterKill ? string.Empty : $"\nProcess did not exit within {killExitWaitMs} ms after Kill.";
            Assert.Fail($"dotnet build timed out after {timeoutMs} ms:{killNote}{exitNote}\n{partialOut}\n{partialErr}");
        }

        if (!Task.WhenAll(stdoutTask, stderrTask).Wait(pipeDrainWaitMs))
        {
            try { proc.StandardOutput.Close(); } catch { }
            try { proc.StandardError.Close(); } catch { }
            Assert.Fail($"dotnet build exited (code {proc.ExitCode}) but stdout/stderr pipes remained open after {pipeDrainWaitMs} ms.");
        }

        string stdout = stdoutTask.Result;
        string stderr = stderrTask.Result;
        Assert.True(proc.ExitCode == 0, $"dotnet build failed (exit {proc.ExitCode}):\n{stdout}\n{stderr}");
    }
}
