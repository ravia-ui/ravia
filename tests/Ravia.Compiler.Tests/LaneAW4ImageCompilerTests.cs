using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneAW4ImageCompilerTests
{
    [Fact]
    public void Compiler_ImageThumbHashBlurHashTransitionMs_EmitsValidCode_AndDiagnostics()
    {
        const string razor = """
            @namespace Demo.LaneAW4
            @using Ravia

            <Col Class="w-full h-full gap-2">
                <Image Src="https://example.com/hero.jpg"
                       ThumbHash="4CcGbJaAh4dyiIh4eHeGgKcHiA=="
                       BlurHash="LEHV6nWB2yk8pyo0adR*.7kCMdnj"
                       TransitionMs="180"
                       Gapless="true"
                       Fit="ImageFit.Cover"
                       Placeholder="bg-surface-elevated"
                       Alt="Alpine Sunset"
                       OnLoad="@HandleLoaded"
                       Class="w-full h-48 rounded-xl border border-subtle" />

                <Image Src="@_dynamicSrc"
                       ThumbHash="@_thumb"
                       BlurHash="@_blur"
                       TransitionMs="@_fadeMs"
                       DecodeWidth="512"
                       Class="w-32 h-32 rounded-lg" />

                <Image Src="https://example.com/zero.jpg"
                       TransitionMs="0"
                       Class="w-12 h-12" />

                <Image Src="https://example.com/max.jpg"
                       TransitionMs="10000"
                       Class="w-12 h-12" />
            </Col>

            @code {
                private ImageSource _dynamicSrc = ImageSource.FromUri("https://example.com/dyn.jpg");
                private string? _thumb = "4CcGbJaAh4dyiIh4eHeGgKcHiA==";
                private string? _blur = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";
                private int _fadeMs = 240;
                private void HandleLoaded() { }
            }
            """;

        (string? generated, Diagnostic[] diagnostics) = RunGenerator("ThumbHashGallery.ravia", razor);
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("thumbHash: \"4CcGbJaAh4dyiIh4eHeGgKcHiA==\"", generated, StringComparison.Ordinal);
        Assert.Contains("blurHash: \"LEHV6nWB2yk8pyo0adR*.7kCMdnj\"", generated, StringComparison.Ordinal);
        Assert.Contains("transitionMs: 180", generated, StringComparison.Ordinal);
        Assert.Contains("gapless: true", generated, StringComparison.Ordinal);
        Assert.Contains("thumbHash: (_thumb)", generated, StringComparison.Ordinal);
        Assert.Contains("blurHash: (_blur)", generated, StringComparison.Ordinal);
        Assert.Contains("transitionMs: (int)(_fadeMs)", generated, StringComparison.Ordinal);
        Assert.Contains("transitionMs: 0", generated, StringComparison.Ordinal);
        Assert.Contains("transitionMs: 10000", generated, StringComparison.Ordinal);

        // RaviaEmitWeb=true compatibility: unknown GPU-only attributes are ignored cleanly without errors.
        (string? webGenerated, Diagnostic[] webDiagnostics) = RunGenerator("ThumbHashGalleryWeb.ravia", razor, emitWeb: true);
        Assert.Empty(webDiagnostics);
        Assert.NotNull(webGenerated);
        Assert.Contains("RenderWeb", webGenerated, StringComparison.Ordinal);

        // RAV004 diagnostics on negative, out-of-range, non-integer, and empty TransitionMs values.
        const string badRazor = """
            @namespace Demo.LaneAW4
            @using Ravia

            <Col>
                <Image Src="https://example.com/a.jpg" TransitionMs="-5" Class="w-10 h-10" />
                <Image Src="https://example.com/b.jpg" TransitionMs="10001" Class="w-10 h-10" />
                <Image Src="https://example.com/c.jpg" TransitionMs="abc" Class="w-10 h-10" />
                <Image Src="https://example.com/d.jpg" TransitionMs="@( )" Class="w-10 h-10" />
            </Col>
            """;

        (_, Diagnostic[] badDiags) = RunGenerator("BadTransitionMs.ravia", badRazor);
        Assert.Equal(4, badDiags.Count(d => d.Id == "RAV004" && d.GetMessage().Contains("TransitionMs", StringComparison.Ordinal)));

        // Forbidden IJSRuntime in ThumbHash / BlurHash / TransitionMs expressions reports RAV002.
        const string jsInteropRazor = """
            @namespace Demo.LaneAW4
            @using Ravia

            <Col>
                <Image Src="https://example.com/a.jpg"
                       ThumbHash="@IJSRuntime.GetHash()"
                       BlurHash="@JSRuntime.GetBlur()"
                       TransitionMs="@IJSRuntime.GetMs()"
                       Class="w-10 h-10" />
            </Col>
            """;

        (_, Diagnostic[] jsDiags) = RunGenerator("JsInteropImage.ravia", jsInteropRazor);
        Assert.True(jsDiags.Count(d => d.Id == "RAV002") >= 3);
    }

    private static (string? Generated, Diagnostic[] Diagnostics) RunGenerator(
        string fileName,
        string razorContent,
        bool emitWeb = false)
    {
        var compilation = CSharpCompilation.Create(
            "LaneAW4ImageCompilerTestAssembly",
            syntaxTrees: [],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new RaviaRazorGenerator();
        var additional = new InMemoryAdditionalText($"/proj/{fileName}", razorContent);
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider? optionsProvider =
            emitWeb ? new WebEmitOptionsProvider() : null;
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [additional],
            optionsProvider: optionsProvider);
        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        SyntaxTree? compTree = result.GeneratedTrees
            .FirstOrDefault(static t => !t.FilePath.EndsWith("RaviaAssetPackage.g.cs", StringComparison.Ordinal));
        return (compTree?.GetText().ToString(), result.Diagnostics.ToArray());
    }

    private sealed class WebEmitOptionsProvider : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private readonly WebEmitGlobalOptions _global = new();

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions => _global;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) => EmptyOptions.Instance;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) => EmptyOptions.Instance;

        private sealed class WebEmitGlobalOptions : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                if (string.Equals(key, "build_property.RaviaEmitWeb", StringComparison.Ordinal))
                {
                    value = "true";
                    return true;
                }

                value = string.Empty;
                return false;
            }
        }

        private sealed class EmptyOptions : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
        {
            public static readonly EmptyOptions Instance = new();
            public override bool TryGetValue(string key, out string value)
            {
                value = string.Empty;
                return false;
            }
        }
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText _text = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        public override string Path { get; } = path;
        public override Microsoft.CodeAnalysis.Text.SourceText? GetText(CancellationToken cancellationToken = default) => _text;
    }
}
