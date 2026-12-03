using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4b2bCompilerTests
{
    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunM4b2b(
        (string FileName, string Content)[] files,
        string? extraCs = null)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestM4b2b", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        Diagnostic[] errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(errors);

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        ms.Position = 0;
        return Assembly.Load(ms.ToArray());
    }

    [Fact]
    public void TypedLiterals_OnCustomComponent_LowerAllPrimitivesNullablesAndEnums()
    {
        const string extraCs = """
            namespace TestM4b2b
            {
                public enum SampleMode
                {
                    Auto = 0,
                    Popover = 1,
                    Sheet = 2,
                }

                public sealed class TypedWidget : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public bool Enabled { get; set; }
                    [Ravia.Parameter] public int Count { get; set; }
                    [Ravia.Parameter] public long BigCount { get; set; }
                    [Ravia.Parameter] public float Ratio { get; set; }
                    [Ravia.Parameter] public double Min { get; set; }
                    [Ravia.Parameter] public decimal Price { get; set; }
                    [Ravia.Parameter] public int? OptionalLimit { get; set; }
                    [Ravia.Parameter] public bool? OptionalFlag { get; set; }
                    [Ravia.Parameter] public SampleMode Mode { get; set; }
                    [Ravia.Parameter] public SampleMode? OptionalMode { get; set; }
                    [Ravia.Parameter] public string? Label { get; set; }

                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }
            }
            """;

        const string markup = """
            @namespace TestM4b2b
            @using Ravia

            <TypedWidget Enabled="true"
                         Count="-42"
                         BigCount="9000000000"
                         Ratio="0.75"
                         Min="-12.5"
                         Price="19.95"
                         OptionalLimit="7"
                         OptionalFlag="false"
                         Mode="Sheet"
                         OptionalMode="SampleMode.Popover"
                         Label="42" />
            """;

        var (result, output) = RunM4b2b([("HostView.ravia", markup)], extraCs);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single(t => t.FilePath.Contains("HostView", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains(".Enabled).HasChanged(true, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Count).HasChanged(-42, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".BigCount).HasChanged(9000000000L, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Ratio).HasChanged(0.75f, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Min).HasChanged(-12.5d, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Price).HasChanged(19.95m, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".OptionalLimit).HasChanged(7, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".OptionalFlag).HasChanged(false, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Mode).HasChanged(global::TestM4b2b.SampleMode.Sheet, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".OptionalMode).HasChanged(global::TestM4b2b.SampleMode.Popover, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Label).HasChanged(\"42\", out var", generated, StringComparison.Ordinal);

        _ = EmitAssembly(output);
    }

    [Fact]
    public void TypedLiterals_OnRaviaDefinedComponent_AndAtCodeEnum_ResolveCleanly()
    {
        const string extraCs = """
            namespace TestM4b2b
            {
                public enum LocalTier
                {
                    Free = 0,
                    Pro = 1,
                }
            }
            """;

        const string childMarkup = """
            @namespace TestM4b2b
            @using Ravia

            <Box />

            @code {
                [Parameter] public bool Active { get; set; }
                [Parameter] public double Step { get; set; }
                [Parameter] public LocalTier Tier { get; set; }
                [Parameter] public int? MaxItems { get; set; }
            }
            """;

        const string parentMarkup = """
            @namespace TestM4b2b
            @using Ravia

            <RaviaWidget Active="true" Step="2.5" Tier="Pro" MaxItems="10" />
            """;

        var (result, output) = RunM4b2b([("RaviaWidget.ravia", childMarkup), ("ParentView.ravia", parentMarkup)], extraCs);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single(t => t.FilePath.Contains("ParentView", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains(".Active).HasChanged(true, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Step).HasChanged(2.5d, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".Tier).HasChanged(global::TestM4b2b.LocalTier.Pro, out var", generated, StringComparison.Ordinal);
        Assert.Contains(".MaxItems).HasChanged(10, out var", generated, StringComparison.Ordinal);

        _ = EmitAssembly(output);
    }

    [Fact]
    public void TypedLiterals_InvalidValues_EmitRAV004_InsteadOfBadCSharp()
    {
        const string extraCs = """
            namespace TestM4b2b
            {
                public enum PickerStyle
                {
                    Auto = 0,
                    Popover = 1,
                }

                public sealed class StrictControl : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public bool Loop { get; set; }
                    [Ravia.Parameter] public double Min { get; set; }
                    [Ravia.Parameter] public int Size { get; set; }
                    [Ravia.Parameter] public PickerStyle StyleMode { get; set; }

                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }
            }
            """;

        const string markup = """
            @namespace TestM4b2b
            @using Ravia

            <StrictControl Loop="maybe" Min="not-a-number" Size="3.5" StyleMode="123-bad" />
            """;

        var (result, _) = RunM4b2b([("BadHost.ravia", markup)], extraCs);
        Diagnostic[] rav004 = result.Diagnostics.Where(d => d.Id == "RAV004").ToArray();
        Assert.Equal(4, rav004.Length);
    }

    [Fact]
    public void TypedLiterals_AtCodeNonEnumOrUnresolvedIdentifier_IsNotTreatedAsEnum()
    {
        const string extraCs = """
            namespace TestM4b2b
            {
                public sealed class CustomModel { }
            }
            """;

        const string childMarkup = """
            @namespace TestM4b2b
            @using Ravia

            <Box />

            @code {
                [Parameter] public CustomModel? Model { get; set; }
                [Parameter] public string? Title { get; set; }
            }
            """;

        const string parentMarkup = """
            @namespace TestM4b2b
            @using Ravia

            <NonEnumChild Title="Auto" />
            """;

        var (result, output) = RunM4b2b([("NonEnumChild.ravia", childMarkup), ("ParentNonEnum.ravia", parentMarkup)], extraCs);
        Assert.Empty(result.Diagnostics);

        string generated = result.GeneratedTrees.Single(t => t.FilePath.Contains("ParentNonEnum", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains(".Title).HasChanged(\"Auto\", out var", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("CustomModel.", generated, StringComparison.Ordinal);
        _ = EmitAssembly(output);

        // Also ensure passing a string literal to a non-enum class parameter is NOT lowered as an enum member!
        const string badParent = """
            @namespace TestM4b2b
            @using Ravia

            <NonEnumChild Model="Something" />
            """;
        var (badResult, _) = RunM4b2b([("NonEnumChild.ravia", childMarkup), ("BadParentNonEnum.ravia", badParent)], extraCs);
        string badGen = badResult.GeneratedTrees.Single(t => t.FilePath.Contains("BadParentNonEnum", StringComparison.Ordinal)).GetText().ToString();
        Assert.DoesNotContain("CustomModel.Something", badGen, StringComparison.Ordinal);
        Assert.Contains("\"Something\"", badGen, StringComparison.Ordinal);
    }
}
