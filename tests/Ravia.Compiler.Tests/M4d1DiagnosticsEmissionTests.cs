using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M4d1DiagnosticsEmissionTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static (string? Generated, ImmutableArray<Diagnostic> Diagnostics, CSharpCompilation UpdatedCompilation) RunGenerator(
        string razorPath,
        string razorSource,
        string? extraCSharp = null)
    {
        SyntaxTree[] syntaxTrees = extraCSharp is null
            ? []
            : [CSharpSyntaxTree.ParseText(extraCSharp, path: "/app/Views/Extra.cs")];

        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(syntaxTrees);

        var generator = new RaviaRazorGenerator().AsSourceGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("App.Views", "/app");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: [new InMemoryAdditionalText(razorPath, razorSource)],
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> genDiags);
        GeneratorDriverRunResult result = driver.GetRunResult();
        string? generated = result.GeneratedTrees.Length > 0 ? result.GeneratedTrees[0].GetText().ToString() : null;
        return (generated, genDiags, (CSharpCompilation)updated);
    }

    [Fact]
    public void RazorCompiler_EmitsPreprocessorGuardedSourceMapForPrimitivesLoopsAndChildCallSites()
    {
        const string extraCs = """
            using Ravia;
            namespace App.Views;
            public sealed class MockChildControl : RaviaComponent
            {
                [Parameter] public string? Label { get; set; }
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        const string razor = """
            @namespace App.Views
            <Col Class="p-4 gap-3 bg-app" TestId="root-col">
                <Button Class="px-4 py-2 bg-accent" TestId="static-btn" OnClick="OnTap">Save</Button>
                <MockChildControl Label="Pick" Class="mt-2">
                    <Text Class="text-sm">Inside fragment</Text>
                </MockChildControl>
                @foreach (string item in _items)
                {
                    <Row Class="gap-2">
                        <Text>@item</Text>
                    </Row>
                }
            </Col>
            @code {
                private readonly System.Collections.Generic.List<string> _items = new() { "A", "B" };
                private void OnTap() { }
            }
            """;

        (string? code, ImmutableArray<Diagnostic> diags, _) = RunGenerator("/app/Views/ProfilePage.ravia", razor, extraCs);
        Assert.Empty(diags);
        Assert.NotNull(code);

        // Preprocessor guard wraps diagnostics members and loop base-key registration:
        Assert.Contains("#if DEBUG || RAVIA_DIAGNOSTICS", code, StringComparison.Ordinal);
        Assert.Contains("public override bool TryResolveSourceLocation(uint key, out global::Ravia.RaviaSourceLocation location)", code, StringComparison.Ordinal);

        // Static <Col> and <Button> have switch cases in TryResolveSourceLocation without runtime RecordDiagnosticsBaseKey:
        Assert.Contains("new global::Ravia.RaviaSourceLocation(\"/app/Views/ProfilePage.ravia\", 2, 1, \"Col\", \"p-4 gap-3 bg-app\")", code, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.RaviaSourceLocation(\"/app/Views/ProfilePage.ravia\", 3, 5, \"Button\", \"px-4 py-2 bg-accent\")", code, StringComparison.Ordinal);

        // Child component call-site uses 0x8000_0000u | 1u == 2147483649u:
        Assert.Contains("case 2147483649u:", code, StringComparison.Ordinal);
        Assert.Contains("\"MockChildControl\", \"mt-2\"", code, StringComparison.Ordinal);

        // Loop & fragment elements emit runtime RecordDiagnosticsBaseKey gated on b.IsDiagnosticsAttached:
        Assert.Contains("if (b.IsDiagnosticsAttached) { b.RecordDiagnosticsBaseKey(selfId,", code, StringComparison.Ordinal);
    }

    [Fact]
    public void RazorCompiler_InspectState_MasksSecretsSkipsRefStructsAndCompilesCleanlyWithDebugAndRelease()
    {
        const string extraCs = """
            using System;
            using System.Collections.Generic;
            using Ravia;

            namespace App.Views;

            public interface IExplicitProbe
            {
                int ExplicitHiddenValue { get; }
            }

            public abstract class BaseInspectableComponent : RaviaComponent
            {
                private int _hiddenBasePrivate = 99;
                protected string BaseProtectedTag { get; set; } = "base-ok";
                public int ReadHidden() => _hiddenBasePrivate;
            }

            public partial class SecurityForm : BaseInspectableComponent, IExplicitProbe
            {
                int IExplicitProbe.ExplicitHiddenValue => 777;
                [Parameter] public int MaxRetries { get; set; } = 3;
                [CascadingParameter] public string? ThemeName { get; set; }
                [Obsolete("Legacy field kept for migration")]
                public string LegacyMode = "v1";
                private string _apiSecretKey = "super-secret";
                public string AccessToken => throw new InvalidOperationException("Should never be invoked when masked!");
                public int ThrowingComputed => throw new InvalidOperationException("Boom");
                public ReadOnlySpan<char> UnboxableSpan => "skip".AsSpan();
                public string WriteOnlyProp { set { _ = value; } }
                public int this[int idx] => idx;
                public static int SharedCounter = 7;
                public const string Version = "1.0";
                public RenderFragment HeaderSlot { get; set; }
                public RaviaCallback OnSaved { get; set; }
                private int @event = 42;
                private int[] _scores = new[] { 10, 20, 30 };
                private List<string>? _tags = new() { "gpu", "aot" };
                private IReadOnlyList<string> _readOnlyNames = new[] { "x", "y" };
                private ISet<int> _uniqueIds = new HashSet<int> { 1, 2, 3 };

                public string ReadSecretInternal() => _apiSecretKey + @event;
            }
            """;

        const string razor = """
            @namespace App.Views
            <Col Class="p-2">
                <Text>@BaseProtectedTag</Text>
                <Text>@MaxRetries</Text>
            </Col>
            @code {
                private string _userPassword = "pw-value";
                public int PasswordLengthForAuth() => _userPassword.Length;
            }
            """;

        (string? code, ImmutableArray<Diagnostic> genDiags, CSharpCompilation releaseLikeComp) =
            RunGenerator("/app/Views/SecurityForm.ravia", razor, extraCs);
        Assert.Empty(genDiags);
        Assert.NotNull(code);

        // Verify secret members use WriteMasked and NEVER evaluate this._userPassword / this._apiSecretKey / this.AccessToken in InspectState:
        int inspectIdx = code.IndexOf("public override void InspectState", StringComparison.Ordinal);
        Assert.True(inspectIdx > 0);
        string inspectSlice = code[inspectIdx..];

        Assert.Contains("WriteMasked(sink, \"_userPassword\"", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteMasked(sink, \"_apiSecretKey\"", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteMasked(sink, \"AccessToken\"", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("this._userPassword", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("this._apiSecretKey", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("this.AccessToken", inspectSlice, StringComparison.Ordinal);

        // Verify skipped members do not appear in InspectState (including explicit interface properties!):
        Assert.DoesNotContain("ExplicitHiddenValue", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("UnboxableSpan", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("WriteOnlyProp", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("_hiddenBasePrivate", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("SharedCounter", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("HeaderSlot", inspectSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("OnSaved", inspectSlice, StringComparison.Ordinal);

        // Verify included members (keyword escaping, base protected, inherited Count collections, obsolete pragma):
        Assert.Contains("#pragma warning disable CS0612, CS0618", code, StringComparison.Ordinal);
        Assert.Contains("#pragma warning restore CS0612, CS0618", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("this.@event", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("this.BaseProtectedTag", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteCollectionCount(sink, \"_scores\"", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteCollectionCount(sink, \"_tags\"", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteCollectionCount(sink, \"_readOnlyNames\"", inspectSlice, StringComparison.Ordinal);
        Assert.Contains("WriteCollectionCount(sink, \"_uniqueIds\"", inspectSlice, StringComparison.Ordinal);

        // Compile BOTH without RAVIA_DIAGNOSTICS (Release) and WITH RAVIA_DIAGNOSTICS (Debug/E2E) with warnings-as-errors:
        var strictOpts = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            generalDiagnosticOption: ReportDiagnostic.Error,
            nullableContextOptions: NullableContextOptions.Enable);

        CSharpCompilation releaseComp = releaseLikeComp.WithOptions(strictOpts);
        Assert.Empty(releaseComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var debugParseOpts = CSharpParseOptions.Default.WithPreprocessorSymbols("RAVIA_DIAGNOSTICS");
        SyntaxTree[] debugTrees = releaseLikeComp.SyntaxTrees
            .Select(t => CSharpSyntaxTree.ParseText(t.GetText(), debugParseOpts, t.FilePath))
            .ToArray();
        var debugComp = CSharpCompilation.Create(
            "Ravia.DiagnosticsGenTest.Debug",
            debugTrees,
            releaseLikeComp.References,
            strictOpts);
        ImmutableArray<Diagnostic> debugErrors = [.. debugComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];
        Assert.Empty(debugErrors);
    }
}
