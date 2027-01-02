using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class ModelResolverTests
{
    private sealed class Options(string manifest, bool enabled) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = key switch
            {
                "build_property.RaviaModelResolver" => enabled.ToString(),
                "build_property._RaviaAssetManifest" => manifest,
                "build_property._RaviaPackageId" => "Demo",
                _ => string.Empty,
            };
            return value.Length > 0;
        }
    }

    private sealed class Provider(Options options) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => options;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => options;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => options;
    }

    [Theory]
    [InlineData(true, "models/a.glb|models/b.bin", false)]
    [InlineData(true, "models/a.glb|models/a.glb", true)]
    [InlineData(false, "a|a", false)]
    public void Manifest(bool enabled, string manifest, bool duplicate)
    {
        var input = RazorParserTests.CreateBaseCompilation([]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new Provider(new Options(manifest, enabled)));
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Assert.Equal(duplicate, diagnostics.Any(d => d.Id == "RAV080"));
        var result = driver.GetRunResult().GeneratedTrees.SingleOrDefault(t => t.FilePath.EndsWith("ModelAssets.g.cs", StringComparison.Ordinal));
        Assert.Equal(enabled && !duplicate, result is not null);
        if (result is null) return;
        Assert.Contains("models/b.bin", result.ToString());
        Assert.Contains("GetManifestResourceStream", result.ToString());
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == result);
    }
    [Theory]
    [InlineData("Other", "Extras.Anchor", false)]
    [InlineData("Other", "Ravia.GeneratedAssets.ModelAssets.Anchor", true)]
    public void ReferencedOnly(string package, string anchor, bool collision)
    {
        var parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string ns = anchor[..anchor.LastIndexOf('.')];
        string libSource = $$"""
            [assembly: Ravia.RaviaAssetPackage("{{package}}", typeof({{anchor}}), "models/fox.glb")]
            namespace {{ns}} { public static class Anchor { } }
            """;
        var library = RazorParserTests.CreateBaseCompilation(CSharpSyntaxTree.ParseText(libSource, parse))
            .WithAssemblyName("AssetProvider");
        using var buffer = new MemoryStream();
        Assert.True(library.Emit(buffer, manifestResources:
            [new ResourceDescription("models/fox.glb", static () => new MemoryStream([42]), true)]).Success);
        var input = RazorParserTests.CreateBaseCompilation().AddReferences(MetadataReference.CreateFromImage(buffer.ToArray()));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()], parseOptions: parse,
            optionsProvider: new Provider(new Options("", true)));
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Assert.Equal(collision, diagnostics.Any(d => d.Id == "RAV080"));
        if (collision) return;
        var source = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("ModelAssets.g.cs", StringComparison.Ordinal));
        Assert.Contains("typeof(global::Extras.Anchor)", source.ToString());
        Assert.Contains("models/fox.glb", source.ToString());
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == source);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnrelatedCSharpEdit_KeepsModelResolverStepCached(bool enabled)
    {
        var parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree tree1 = CSharpSyntaxTree.ParseText("namespace Demo { public sealed class Helper { public int Value() => 1; } }", parse);
        var comp1 = RazorParserTests.CreateBaseCompilation(tree1);

        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            parseOptions: parse,
            optionsProvider: new Provider(new Options("models/a.glb", enabled)),
            driverOptions: driverOpts);

        driver = driver.RunGenerators(comp1);
        SyntaxTree tree2 = CSharpSyntaxTree.ParseText("namespace Demo { public sealed class Helper { public int Value() => 2; } }", parse);
        var comp2 = comp1.ReplaceSyntaxTree(tree1, tree2);
        driver = driver.RunGenerators(comp2);

        GeneratorRunResult run2 = driver.GetRunResult().Results.Single();
        Assert.True(run2.TrackedSteps.TryGetValue("RaviaModelResolver", out var steps), "Tracked step 'RaviaModelResolver' missing.");
        Assert.NotEmpty(steps);
        foreach (IncrementalGeneratorRunStep step in steps)
        {
            foreach ((_, IncrementalStepRunReason reason) in step.Outputs)
            {
                Assert.True(
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                    $"Expected Cached or Unchanged on unrelated C# edit, got {reason}.");
            }
        }

        // Changing the asset manifest must invalidate and regenerate ModelAssets.g.cs when enabled.
        if (enabled)
        {
            driver = driver.WithUpdatedAnalyzerConfigOptions(new Provider(new Options("models/a.glb|models/b.bin", true)));
            driver = driver.RunGenerators(comp2);
            GeneratorRunResult run3 = driver.GetRunResult().Results.Single();
            Assert.True(run3.TrackedSteps.TryGetValue("RaviaModelResolver", out var steps3));
            Assert.Contains(steps3.SelectMany(static s => s.Outputs), static o => o.Reason is IncrementalStepRunReason.Modified or IncrementalStepRunReason.New);
            var generated = run3.GeneratedSources.Single(s => s.HintName == "ModelAssets.g.cs");
            Assert.Contains("models/b.bin", generated.SourceText.ToString(), StringComparison.Ordinal);
        }
    }
}
