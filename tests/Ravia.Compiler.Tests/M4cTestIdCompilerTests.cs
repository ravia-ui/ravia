using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4cTestIdCompilerTests
{
    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly SourceText _text;
        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }

        public override string Path { get; }
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static (string? Generated, ImmutableArray<Diagnostic> Diagnostics) RunGenerator(string razorSource)
    {
        var compilation = CSharpCompilation.Create(
            "Ravia.TestIdGenTest",
            syntaxTrees: Array.Empty<SyntaxTree>(),
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: [new InMemoryAdditionalText("/app/Views/TestIdView.ravia", razorSource)]);

        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string? generated = result.GeneratedTrees.Length > 0 ? result.GeneratedTrees[0].GetText().ToString() : null;
        return (generated, result.Diagnostics);
    }

    [Fact]
    public void RazorCompiler_EmitsSetTestIdAcrossAllPrimitives_LiteralAndExpression()
    {
        const string razor = """
            @namespace App.Views
            <Col Class="p-4" TestId="col-root">
                <Row TestId="@_rowId">
                    <Box Class="w-4 h-4" TestId="box-dot" />
                    <Text TestId="title-text">Hello</Text>
                    <Button TestId="save-btn" AriaLabel="Save" OnClick="OnSave">Save</Button>
                    <Icon Name="Check" TestId="check-icon" />
                </Row>
                <ScrollView TestId="feed-scroll">
                    <TextInput TestId="email-input" Placeholder="Email" />
                    <TextArea TestId="notes-area" Rows="3" />
                </ScrollView>
                <Image Src="/tmp/icon.png" TestId="logo-img" />
                <VideoSurface Source="/tmp/clip.mp4" TestId="promo-video" />
                <GpuViewport Viewport="@_vp" TestId="shader-vp" />
                <NativeHost Host="@_nh" TestId="drm-host" />
                <LayoutBox TestId="measured-box" Context="b">
                    <Text>@b.Width</Text>
                </LayoutBox>
                <Popover Open="@_open" TestId="actions-pop">
                    <Text>Menu</Text>
                </Popover>
                <Box Class="w-8 h-8">
                    <Tooltip TestId="hint-tip" AriaLabel="Hint"><Text>Tip</Text></Tooltip>
                </Box>
            </Col>
            @code {
                private string _rowId = "row-dynamic";
                private bool _open = true;
                private object? _vp;
                private object? _nh;
                private void OnSave() { }
            }
            """;

        (string? code, ImmutableArray<Diagnostic> diags) = RunGenerator(razor);
        Assert.Empty(diags);
        Assert.NotNull(code);

        string[] expectedTestIds =
        [
            "\"col-root\"",
            "(_rowId)",
            "\"box-dot\"",
            "\"title-text\"",
            "\"save-btn\"",
            "\"check-icon\"",
            "\"feed-scroll\"",
            "\"email-input\"",
            "\"notes-area\"",
            "\"logo-img\"",
            "\"promo-video\"",
            "\"shader-vp\"",
            "\"drm-host\"",
            "\"measured-box\"",
            "\"actions-pop\"",
            "\"hint-tip\"",
        ];

        Assert.Contains("b.SetTestId(", code, StringComparison.Ordinal);
        foreach (string id in expectedTestIds)
        {
            Assert.Contains(id, code, StringComparison.Ordinal);
        }

        // Combined AriaLabel + TestId on <Button> and <Tooltip> emits both setters on the captured nodeVar.
        Assert.Contains("b.SetAccessibilityLabel(", code, StringComparison.Ordinal);
        Assert.Contains("\"Hint\"", code, StringComparison.Ordinal);
    }

    [Fact]
    public void RazorCompiler_RejectsJsInteropInsideTestId_WithRAV002()
    {
        const string razor = """
            @namespace App.Views
            <Col>
                <Button TestId="@IJSRuntime.InvokeAsync()">Bad</Button>
                <TextInput TestId="@IJSRuntime.InvokeAsync()" />
            </Col>
            """;

        (_, ImmutableArray<Diagnostic> diags) = RunGenerator(razor);
        Assert.True(diags.Length >= 2);
        Assert.All(diags, d => Assert.Equal("RAV002", d.Id));
    }
}
