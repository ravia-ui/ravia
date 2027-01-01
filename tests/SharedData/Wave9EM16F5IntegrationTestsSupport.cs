using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>Wave9EM16F5IntegrationTests</c> cases, used by more than one suite.</summary>
internal static class Wave9EM16F5IntegrationTestsSupport
{
    internal const string ThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --spacing-toolbar: var(--spacing-control);
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    internal const string DefaultCss = """
        .surface { border-width: 1px; border-radius: var(--radius-control); }
        Button { padding: 8px 16px; border-radius: var(--radius-control); text-color: var(--color-content); }
        TextInput { padding: 6px 10px; border-width: 1px; border-radius: var(--radius-control); text-color: var(--color-content); }
        """;

    internal const string GlassCss = """
        @theme {
            --spacing-control: 10px;
            --radius-control: 12px;
        }
        .surface { border-width: 2px; border-radius: var(--radius-control); }
        Button { padding: 10px 18px; min-width: 96px; border-radius: var(--radius-control); text-color: var(--color-content); }
        TextInput { padding: 8px 12px; border-width: 1px; border-radius: var(--radius-control); text-color: var(--color-content); }
        """;

    internal const string CompactCss = """
        @theme {
            --spacing-control: 4px;
            --radius-control: 4px;
            --font-size-body: 13px;
        }
        .surface { border-width: 0px; border-radius: var(--radius-control); }
        Button { padding: 4px 8px; width: 120px; border-radius: var(--radius-control); text-color: var(--color-content); }
        TextInput { padding: 4px 6px; border-width: 1px; border-radius: var(--radius-control); text-color: var(--color-content); }
        """;

    internal static Assembly CompileDebugConsumerAssembly(
        AssemblyLoadContext alc,
        string assemblyName = "Wave9EF5Consumer",
        string rootNamespace = "F5App")
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG"]);
        SyntaxTree dummyTree = CSharpSyntaxTree.ParseText($"namespace {rootNamespace} {{ public static class Marker {{ }} }}", parseOptions, path: "/f5/Marker.cs");

        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!loaded.IsDynamic && !string.IsNullOrWhiteSpace(loaded.Location) && seen.Add(loaded.Location))
            {
                refs.Add(MetadataReference.CreateFromFile(loaded.Location));
            }
        }

        var compilation = CSharpCompilation.Create(
            assemblyName,
            [dummyTree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        ImmutableArray<AdditionalText> additionalFiles =
        [
            new InMemoryAdditionalText("/f5/ravia.theme.css", ThemeCss),
            new InMemoryAdditionalText("/f5/Styles/Default.ravia.css", DefaultCss),
            new InMemoryAdditionalText("/f5/Styles/Glass.ravia.css", GlassCss),
            new InMemoryAdditionalText("/f5/Styles/Compact.ravia.css", CompactCss),
        ];

        var optionsProvider = new F5AnalyzerConfigOptionsProvider("/f5", rootNamespace);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new Ravia.Compiler.RaviaRazorGenerator().AsSourceGenerator(), new RaviaStylesheetGenerator().AsSourceGenerator()],
            additionalTexts: additionalFiles,
            parseOptions: parseOptions,
            optionsProvider: optionsProvider);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedCompilation, out ImmutableArray<Diagnostic> genDiagnostics);
        Assert.DoesNotContain(genDiagnostics, static d => d.Severity == DiagnosticSeverity.Error);

        using var peStream = new MemoryStream();
        var emitResult = updatedCompilation.Emit(peStream);
        Assert.True(
            emitResult.Success,
            string.Join("\n", emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        peStream.Position = 0;
        return alc.LoadFromStream(peStream);
    }

    internal static ImmutableStyleProvider BuildCustomGlassProvider(
        DesignSystemId id,
        uint version,
        float paddingTop,
        float paddingLeft,
        float minWidth)
    {
        var key = new StyleRuleLookupKey(StyleTargetId.ForPrimitive("Button"));
        StyleOverride patch = StyleOverride.Empty
            .WithPadding(new Edges(paddingTop, paddingLeft, paddingTop, paddingLeft))
            .WithMinWidth(Dimension.Px(minWidth))
            .WithBorderRadius(Corners.All(12f))
            .WithTextColor(ColorToken.FromTheme((ThemeColorId)25));

        return ImmutableStyleProvider.Create(
            id,
            "Glass",
            version,
            rules: [new StyleRuleEntry(key, patch)]);
    }

    internal sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content, Encoding.UTF8);
    }

    internal sealed class F5AnalyzerConfigOptionsProvider(string projectDir, string rootNamespace) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private readonly F5AnalyzerConfigOptions _global = new(projectDir, rootNamespace);
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions => _global;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    internal sealed class F5AnalyzerConfigOptions(string projectDir, string rootNamespace) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            if (key == "build_property.ProjectDir")
            {
                value = projectDir;
                return true;
            }

            if (key == "build_property.RootNamespace")
            {
                value = rootNamespace;
                return true;
            }

            value = string.Empty;
            return false;
        }
    }
}
