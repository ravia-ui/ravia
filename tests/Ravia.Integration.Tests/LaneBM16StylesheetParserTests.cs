using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Ravia.Compiler;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Wave <c>9A</c> Slice <c>B9a</c> (<c>M16b</c> — Stylesheet Parser) blocking Must-Fail verification
/// (<c>B9a-MF1</c>–<c>B9a-MF7</c>).
/// </summary>
[Trait("Group", "msbuild")]
public sealed class LaneBM16StylesheetParserTests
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

    private sealed class ProjectOptionsProvider(string rootNamespace, string? projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = BuildOptions(rootNamespace, projectDir);

        private static AnalyzerConfigOptions BuildOptions(string rootNamespace, string? projectDir)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RootNamespace"] = rootNamespace,
            };
            if (projectDir is not null)
            {
                dict["build_property.ProjectDir"] = projectDir;
            }

            return new DictOptions(dict);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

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

    private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, GeneratorDriverRunResult RunResult) RunStylesheetGenerator(
        (string Path, string Content)[] files,
        string? projectDir = "/app",
        bool includeRazorGenerator = false,
        string? extraCSharpSource = null)
    {
        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] csTrees = extraCSharpSource is null ? [] : [CSharpSyntaxTree.ParseText(extraCSharpSource, parseOpts)];
        CSharpCompilation compilation = RazorTestCompilation.Create(csTrees);
        ISourceGenerator[] generators = includeRazorGenerator
            ? [new RaviaRazorGenerator().AsSourceGenerator(), new RaviaStylesheetGenerator().AsSourceGenerator()]
            : [new RaviaStylesheetGenerator().AsSourceGenerator()];

        var options = new ProjectOptionsProvider("M16B9aApp", projectDir);
        AdditionalText[] additional = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            additional[i] = new InMemoryAdditionalText(files[i].Path, files[i].Content);
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: generators,
            additionalTexts: additional,
            parseOptions: parseOpts,
            optionsProvider: options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out ImmutableArray<Diagnostic> diags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return (result.GeneratedTrees, diags, result);
    }

    [Fact]
    public void B9a_Finding1_MsBuildStylesheetDiscoveryPreservesCaseDistinctPathsAndSupportsOptOut()
    {
        // 1. Generator-level exact-case dedup vs case-distinct RAV093 collision.
        (_, ImmutableArray<Diagnostic> exactDupDiags, _) = RunStylesheetGenerator([
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
        ]);
        Assert.Empty(exactDupDiags);

        (_, ImmutableArray<Diagnostic> caseDistinctDiags, _) = RunStylesheetGenerator([
            ("/app/Styles/Glass.ravia.css", "Button { padding: 4px; }"),
            ("/app/Styles/glass.ravia.css", "Button { padding: 8px; }"),
        ]);
        Assert.Contains(caseDistinctDiags, d => d.Id == "RAV093");

        // 2. Real MSBuild target evaluation of _RaviaPrepareStylesheets in Ravia.Compiler.props.
        string repoRoot = FindRepoRoot();
        string propsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-b9a-msbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "Styles"));
            Directory.CreateDirectory(Path.Combine(tempDir, "Fixtures", "Styles"));
            File.WriteAllText(Path.Combine(tempDir, "Styles", "Default.ravia.css"), "Button { padding: 4px; }");
            File.WriteAllText(Path.Combine(tempDir, "Fixtures", "Styles", "Ignored.ravia.css"), "Panel > Button { bogus: 1em; }");

            string projPath = Path.Combine(tempDir, "Probe.csproj");
            File.WriteAllText(projPath, $"""
                <Project>
                  <Import Project="{propsPath}" />
                  <ItemGroup Condition="'$(AddExplicitCaseDistinct)' == 'true'">
                    <RaviaStylesheet Include="Styles/Glass.ravia.css" />
                    <RaviaStylesheet Include="Styles/glass.ravia.css" />
                  </ItemGroup>
                  <ItemGroup Condition="'$(AddExplicitDefault)' == 'true'">
                    <RaviaStylesheet Include="Styles/Default.ravia.css" />
                  </ItemGroup>
                  <Target Name="PrintAdditionalFiles" DependsOnTargets="_RaviaPrepareStylesheets">
                    <Message Importance="high" Text="ADDFILES:@(AdditionalFiles, '|')" Condition="'@(AdditionalFiles)' != ''" />
                  </Target>
                </Project>
                """);

            static string RunMsBuildProbe(string projectFile, string extraArgs)
            {
                var psi = new System.Diagnostics.ProcessStartInfo("dotnet", $"msbuild \"{projectFile}\" -nologo -v:m -t:PrintAdditionalFiles {extraArgs}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using System.Diagnostics.Process proc = System.Diagnostics.Process.Start(psi)!;
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                Assert.True(proc.ExitCode == 0, $"dotnet msbuild failed (rc={proc.ExitCode}):\n{stdout}\n{stderr}");
                return stdout;
            }

            // (a) Implicit discovery includes project-root Styles/Default.ravia.css and excludes Fixtures/Styles/Ignored.ravia.css.
            string implicitOut = RunMsBuildProbe(projPath, string.Empty);
            Assert.Contains("Default.ravia.css", implicitOut, StringComparison.Ordinal);
            Assert.DoesNotContain("Ignored.ravia.css", implicitOut, StringComparison.Ordinal);

            // (b) Case-distinct explicit entries Glass.ravia.css and glass.ravia.css are BOTH preserved (never collapsed by RemoveDuplicates).
            string caseOut = RunMsBuildProbe(projPath, "-p:AddExplicitCaseDistinct=true");
            Assert.Contains("Glass.ravia.css", caseOut, StringComparison.Ordinal);
            Assert.Contains("glass.ravia.css", caseOut, StringComparison.Ordinal);

            // (c) EnableDefaultRaviaStylesheetItems=false suppresses implicit Styles/Default.ravia.css while keeping explicit items.
            string optOut = RunMsBuildProbe(projPath, "-p:EnableDefaultRaviaStylesheetItems=false -p:AddExplicitCaseDistinct=true");
            Assert.DoesNotContain("Default.ravia.css", optOut, StringComparison.Ordinal);
            Assert.Contains("Glass.ravia.css", optOut, StringComparison.Ordinal);
            Assert.Contains("glass.ravia.css", optOut, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
