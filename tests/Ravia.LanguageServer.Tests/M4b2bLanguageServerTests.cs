using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Projection;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4b2bLanguageServerTests
{
    [Fact]
    public void Projector_LowersTypedLiteralsAndEnums_WithoutFalseCS0029_AndPreservesSpanMap()
    {
        const string extraCs = """
            namespace M4b2bLsp
            {
                public enum DemoPresentation
                {
                    Auto = 0,
                    Popover = 1,
                    Sheet = 2,
                }

                public sealed class DemoSlider : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public double Value { get; set; }
                    [Ravia.Parameter] public Ravia.RaviaCallback<double> ValueChanged { get; set; }
                    [Ravia.Parameter] public double Min { get; set; }
                    [Ravia.Parameter] public double Max { get; set; }
                    [Ravia.Parameter] public double Step { get; set; }
                    [Ravia.Parameter] public bool ShowValueLabel { get; set; }
                    [Ravia.Parameter] public DemoPresentation Presentation { get; set; }
                    [Ravia.Parameter] public string? Label { get; set; }

                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }
            }
            """;

        const string source = """
            @namespace M4b2bLsp
            @using Ravia

            <DemoSlider @bind-Value="_val"
                        Min="0"
                        Max="100"
                        Step="2.5"
                        ShowValueLabel="true"
                        Presentation="Sheet"
                        Label="Volume" />

            @code {
                private double _val = 50.0;
            }
            """;

        string root = Path.Combine(Path.GetTempPath(), "ravia_m4b2b_lsp_tests");
        string filePath = Path.Combine(root, "FormView.ravia");
        RazorDocumentModel parsed = RazorParser.Parse(filePath, source, "M4b2bLsp", root);

        CSharpCompilation comp = CSharpCompilation.Create(
            "M4b2bLspTest",
            [CSharpSyntaxTree.ParseText(extraCs)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        ComponentMetadataTable table = ComponentMetadataTable.Build(comp, [parsed], CancellationToken.None);
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source, components: table);

        Assert.Contains(".Min = 0d;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".Max = 100d;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".Step = 2.5d;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".ShowValueLabel = true;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".Presentation = global::M4b2bLsp.DemoPresentation.Sheet;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".Label = \"Volume\";", projected.ProjectedCode, StringComparison.Ordinal);

        // Compile the projected C# against the same compilation and verify zero CS0029 conversion errors.
        CSharpCompilation withProjected = comp.AddSyntaxTrees(CSharpSyntaxTree.ParseText(projected.ProjectedCode));
        Diagnostic[] cs0029 = withProjected.GetDiagnostics()
            .Where(d => d.Id == "CS0029")
            .ToArray();
        Assert.Empty(cs0029);

        // Bidirectional span mapping must still locate bound symbols cleanly.
        int valIdx = source.IndexOf("_val", StringComparison.Ordinal);
        Assert.True(valIdx >= 0);
        Assert.True(projected.SpanMap.TryMapRaviaToProjected(valIdx, out int projIdx));
        Assert.Equal("_val", projected.ProjectedCode.Substring(projIdx, 4));

        // Leading whitespace in enum literal must map exact member span, and malformed enum syntax must not emit broken C#.
        const string edgeSource = """
            @namespace M4b2bLsp
            @using Ravia

            <DemoSlider Presentation="  Sheet" />
            <DemoSlider Presentation="Auto Foo" />
            """;
        RazorDocumentModel edgeParsed = RazorParser.Parse(filePath, edgeSource, "M4b2bLsp", root);
        ProjectedDocument edgeProj = VirtualCSharpProjector.Project(edgeParsed, edgeSource, components: table);
        int sheetIdx = edgeSource.IndexOf("Sheet", StringComparison.Ordinal);
        Assert.True(edgeProj.SpanMap.TryMapRaviaToProjected(sheetIdx, out int projSheetIdx));
        Assert.Equal("Sheet", edgeProj.ProjectedCode.Substring(projSheetIdx, 5));
        Assert.DoesNotContain("DemoPresentation.Auto Foo", edgeProj.ProjectedCode, StringComparison.Ordinal);
    }
}
