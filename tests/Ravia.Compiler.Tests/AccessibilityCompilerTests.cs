using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class AccessibilityCompilerTests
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
            "Ravia.A11yGenTest",
            syntaxTrees: Array.Empty<SyntaxTree>(),
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: [new InMemoryAdditionalText("/app/Views/A11yPanel.razor", razorSource)]);

        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string? generated = result.GeneratedTrees.Length > 0 ? result.GeneratedTrees[0].GetText().ToString() : null;
        return (generated, result.Diagnostics);
    }

    [Fact]
    public void RazorCompiler_EmitsAriaLabelAcrossPrimitivesAndImageAlt()
    {
        const string razor = """
            @namespace App.Views
            <Col Class="p-4 gap-2" AriaLabel="Root Region">
                <Row AriaLabel="@_rowLabel">
                    <Box Class="w-4 h-4" AriaLabel="Status Dot" />
                    <Text AriaLabel="Heading Label">Hello</Text>
                    <Button OnClick="@OnSave" AriaLabel="Save Document">Save</Button>
                </Row>
                <ScrollView AriaLabel="Feed Scroller">
                    <TextInput Placeholder="Search..." AriaLabel="Search Input" />
                </ScrollView>
                <Image Src="/tmp/icon.png" Alt="App Emblem" Class="w-8 h-8" />
                <Image Src="/tmp/hero.png" Alt="Fallback Alt" AriaLabel="Override Label" Class="w-16 h-16" />
                <Popover Open="@_open" AriaLabel="Actions Menu">
                    <Text>Menu Item</Text>
                </Popover>
                <Box Class="w-8 h-8">
                    <Tooltip AriaLabel="Helpful Hint"><Text>Tip</Text></Tooltip>
                </Box>
            </Col>
            @code {
                private string _rowLabel = "Toolbar";
                private bool _open = true;
                private void OnSave() { }
            }
            """;

        (string? code, ImmutableArray<Diagnostic> diags) = RunGenerator(razor);
        Assert.Empty(diags);
        Assert.NotNull(code);

        Assert.Contains("b.SetAccessibilityLabel(", code, StringComparison.Ordinal);
        Assert.Contains("\"Root Region\"", code, StringComparison.Ordinal);
        Assert.Contains("(_rowLabel)", code, StringComparison.Ordinal);
        Assert.Contains("\"Status Dot\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Heading Label\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Save Document\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Feed Scroller\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Search Input\"", code, StringComparison.Ordinal);
        Assert.Contains("altText: \"App Emblem\"", code, StringComparison.Ordinal);
        // AriaLabel overrides Alt when both are specified on <Image>.
        Assert.Contains("altText: \"Override Label\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Actions Menu\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Helpful Hint\"", code, StringComparison.Ordinal);
    }

    [Fact]
    public void RazorCompiler_RejectsJsInteropInsideAriaLabelAndAlt_WithRAV002()
    {
        const string razor = """
            @namespace App.Views
            <Col>
                <Button AriaLabel="@IJSRuntime.InvokeAsync()">Bad</Button>
                <Image Src="/tmp/a.png" Alt="@IJSRuntime.InvokeAsync()" />
            </Col>
            """;

        (_, ImmutableArray<Diagnostic> diags) = RunGenerator(razor);
        Assert.True(diags.Length >= 2);
        Assert.All(diags, d => Assert.Equal("RAV002", d.Id));
    }
}
