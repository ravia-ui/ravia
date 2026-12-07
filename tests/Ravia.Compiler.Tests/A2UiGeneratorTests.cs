using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.A2Ui;
using Ravia.A2Ui.Generators;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class A2UiGeneratorTests
{
    private static CSharpCompilation CreateCompilation(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(A2UiSurface).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Text.Json.Utf8JsonReader).Assembly.Location),
        };

        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        string sysCollections = Path.Combine(runtimeDir, "System.Collections.dll");
        if (File.Exists(sysCollections))
        {
            refs.Add(MetadataReference.CreateFromFile(sysCollections));
        }

        return CSharpCompilation.Create(
            "A2UiGenTestAssembly",
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static (GeneratorDriverRunResult RunResult, ImmutableArray<Diagnostic> Diagnostics, Compilation OutputCompilation) RunGenerator(string source)
    {
        CSharpCompilation compilation = CreateCompilation(source);
        var generator = new A2UiCatalogGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out ImmutableArray<Diagnostic> genDiags);
        return (driver.GetRunResult(), genDiags, outputComp);
    }

    [Fact]
    public void MustFail6_GeneratesReflectionFreeBinder_Catalog_NullableProps_AndStaticJsonSchema()
    {
        const string source = """
        using System.Collections.Generic;
        using Ravia;
        using Ravia.A2Ui;

        namespace Demo;

        public enum PriorityLevel { Low, High }

        [A2UiCatalog("urn:demo:custom", Title = "Demo Catalog", Description = "Test custom catalog")]
        public static partial class DemoCatalog;

        [A2UiCatalogComponent("urn:demo:custom", "StatusBadge", Description = "Displays a status badge.")]
        public sealed partial class StatusBadge : RaviaComponent
        {
            [Parameter, A2UiProp(Required = true, Description = "Main label.")]
            public string Title { get; set; } = "";

            [Parameter, A2UiProp("subtitle")]
            public string? SubTitle { get; set; }

            [Parameter, A2UiProp(TwoWay = true)]
            public bool Pinned { get; set; }

            [Parameter]
            public RaviaCallback<bool> PinnedChanged { get; set; }

            [Parameter]
            public int? RetryCount { get; set; }

            [Parameter]
            public PriorityLevel Priority { get; set; }

            [Parameter]
            public PriorityLevel? OptionalPriority { get; set; }

            [Parameter]
            public IReadOnlyList<string> Tags { get; set; } = [];

            [Parameter]
            public A2UiAction? OnTap { get; set; }

            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """;

        (GeneratorDriverRunResult run, ImmutableArray<Diagnostic> genDiags, Compilation outComp) = RunGenerator(source);

        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string allGenerated = string.Join("\n", run.GeneratedTrees.Select(static t => t.ToString()));
        Assert.Contains("class StatusBadgeA2UiBinder : global::Ravia.A2Ui.IA2UiComponentBinder", allGenerated, StringComparison.Ordinal);
        Assert.Contains("public static StatusBadgeA2UiBinder Instance { get; } = new();", allGenerated, StringComparison.Ordinal);
        Assert.Contains("public static partial class DemoCatalog", allGenerated, StringComparison.Ordinal);
        Assert.Contains("GetTwoWayBoolCallback", allGenerated, StringComparison.Ordinal);
        Assert.Contains("ResolveNullableInt", allGenerated, StringComparison.Ordinal);
        Assert.Contains("WriteJsonSchema", allGenerated, StringComparison.Ordinal);
        Assert.Contains("\"required\"", allGenerated, StringComparison.Ordinal);
        Assert.Contains("\"High\"", allGenerated, StringComparison.Ordinal);
    }

    [Fact]
    public void MustFail6_EmitsDiagnostics_A2UI001_Through_A2UI006()
    {
        // A2UI001: Not inheriting RaviaComponent
        (_, ImmutableArray<Diagnostic> d1, _) = RunGenerator("""
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "Bad")]
        public sealed class BadWidget { }
        """);
        Assert.Contains(d1, static d => d.Id == "A2UI001");

        // A2UI002: Empty catalogId / componentType
        (_, ImmutableArray<Diagnostic> d2, _) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalog("")]
        public static partial class EmptyCat;
        [A2UiCatalogComponent("", "")]
        public sealed class EmptyComp : RaviaComponent { public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { } }
        """);
        Assert.Contains(d2, static d => d.Id == "A2UI002");

        // A2UI003: Unsupported property type
        (_, ImmutableArray<Diagnostic> d3, _) = RunGenerator("""
        using System;
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "BadProp")]
        public sealed class BadPropComp : RaviaComponent
        {
            [Parameter, A2UiProp]
            public Guid RawGuid { get; set; }
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """);
        Assert.Contains(d3, static d => d.Id == "A2UI003");

        // A2UI004: TwoWay = true without matching <Prop>Changed RaviaCallback<T>
        (_, ImmutableArray<Diagnostic> d4, _) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "MissingCb")]
        public sealed class MissingCbComp : RaviaComponent
        {
            [Parameter, A2UiProp(TwoWay = true)]
            public bool Checked { get; set; }
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """);
        Assert.Contains(d4, static d => d.Id == "A2UI004");

        // A2UI005: Duplicate (catalogId, componentType)
        (_, ImmutableArray<Diagnostic> d5, _) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "Dup")]
        public sealed class DupA : RaviaComponent { public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { } }
        [A2UiCatalogComponent("urn:x", "Dup")]
        public sealed class DupB : RaviaComponent { public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { } }
        """);
        Assert.Contains(d5, static d => d.Id == "A2UI005");

        // A2UI006: Duplicate JSON property name
        (_, ImmutableArray<Diagnostic> d6, _) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "DupProp")]
        public sealed class DupPropComp : RaviaComponent
        {
            [Parameter, A2UiProp("title")]
            public string A { get; set; } = "";
            [Parameter, A2UiProp("title")]
            public string B { get; set; } = "";
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """);
        Assert.Contains(d6, static d => d.Id == "A2UI006");

        // A2UI001: Generic component targets (direct or nested inside generic outer type) emit A2UI001 and zero broken generated code
        (_, ImmutableArray<Diagnostic> dGen, Compilation outGen) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        [A2UiCatalogComponent("urn:x", "GenericCard")]
        public sealed class GenericCard<T> : RaviaComponent
        {
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        public sealed class OuterGeneric<T>
        {
            [A2UiCatalogComponent("urn:x", "NestedGenericCard")]
            public sealed class InnerCard : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
        }
        """);
        Assert.Equal(2, dGen.Count(static d => d.Id == "A2UI001"));
        Assert.Empty(outGen.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void GeneratesFallbackAssemblyCatalog_WhenNoExplicitA2UiCatalogAttributeDeclared()
    {
        (GeneratorDriverRunResult run, ImmutableArray<Diagnostic> diags, Compilation outComp) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        namespace FallbackDemo;
        [A2UiCatalogComponent("urn:fb", "SimplePill")]
        public sealed class SimplePill : RaviaComponent
        {
            [Parameter] public string Text { get; set; } = "";
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """);

        Assert.Empty(diags);
        Assert.Empty(outComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains(run.GeneratedTrees, static t => t.FilePath.EndsWith("A2UiGeneratedCatalogs.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void IncrementalCaching_AndAllSupportedPropTypes_GenerateCleanBinders()
    {
        const string source = """
        using System.Collections.Generic;
        using Ravia;
        using Ravia.A2Ui;
        namespace CacheDemo;

        [A2UiCatalog("urn:cache", Title = "Cache Cat", Description = "Desc")]
        public static partial class CacheCatalog;

        [A2UiCatalogComponent("urn:cache", "FullWidget", Description = "Widget")]
        public sealed class FullWidget : RaviaComponent
        {
            [Parameter, A2UiProp("s", Required = true)] public string S { get; set; } = "";
            [Parameter, A2UiProp("ns")] public string? Ns { get; set; }
            [Parameter, A2UiProp("b", TwoWay = true)] public bool B { get; set; }
            [Parameter] public RaviaCallback<bool> BChanged { get; set; }
            [Parameter, A2UiProp("nb")] public bool? Nb { get; set; }
            [Parameter, A2UiProp("i", TwoWay = true)] public int I { get; set; }
            [Parameter] public RaviaCallback<int> IChanged { get; set; }
            [Parameter, A2UiProp("ni")] public int? Ni { get; set; }
            [Parameter, A2UiProp("l", TwoWay = true)] public long L { get; set; }
            [Parameter] public RaviaCallback<long> LChanged { get; set; }
            [Parameter, A2UiProp("nl")] public long? Nl { get; set; }
            [Parameter, A2UiProp("f", TwoWay = true)] public float F { get; set; }
            [Parameter] public RaviaCallback<float> FChanged { get; set; }
            [Parameter, A2UiProp("nf")] public float? Nf { get; set; }
            [Parameter, A2UiProp("d", TwoWay = true)] public double D { get; set; }
            [Parameter] public RaviaCallback<double> DChanged { get; set; }
            [Parameter, A2UiProp("nd")] public double? Nd { get; set; }
            [Parameter, A2UiProp("list")] public IReadOnlyList<string> List { get; set; } = System.Array.Empty<string>();
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """;

        CSharpCompilation comp1 = CreateCompilation(source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new A2UiCatalogGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out Compilation out1, out ImmutableArray<Diagnostic> diags1);
        Assert.Empty(diags1);
        Assert.Empty(out1.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        // Second run with whitespace-only edit exercises model Equals/GetHashCode incremental cache
        CSharpCompilation comp2 = comp1.ReplaceSyntaxTree(
            comp1.SyntaxTrees.First(),
            CSharpSyntaxTree.ParseText(source + "\n// comment\n"));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out Compilation out2, out ImmutableArray<Diagnostic> diags2);
        Assert.Empty(diags2);
        Assert.Empty(out2.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void EnumCaseCollision_AndDynamicValueProp_EmitCleanCompilableBinder()
    {
        (GeneratorDriverRunResult run, ImmutableArray<Diagnostic> diags, Compilation outComp) = RunGenerator("""
        using Ravia;
        using Ravia.A2Ui;
        namespace EnumDemo;

        public enum CaseEnum { Foo, foo, Bar }

        [A2UiCatalogComponent("urn:enum", "EnumAndDyn")]
        public sealed class EnumAndDynWidget : RaviaComponent
        {
            [Parameter, A2UiProp("mode")] public CaseEnum Mode { get; set; }
            [Parameter, A2UiProp("raw")] public A2UiDynamicValue Raw { get; set; }
            public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
        }
        """);

        Assert.Empty(diags);
        Assert.Empty(outComp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string binderSource = run.GeneratedTrees.Single(t => t.FilePath.Contains("EnumAndDynWidget", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("child.Raw = p.P_Raw;", binderSource, StringComparison.Ordinal);
        Assert.Contains("changed = true;", binderSource, StringComparison.Ordinal);
    }
}
