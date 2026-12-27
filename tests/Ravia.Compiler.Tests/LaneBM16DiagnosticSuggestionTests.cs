using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Regression tests for Wave <c>9E</c> Cluster 2 compiler fixes (<c>M8</c>, <c>M14</c>, <c>L1</c>):
/// unknown property &amp; target <c>did you mean</c> suggestions, compiler token validation helpers,
/// and distinct declaration spans for multiple reserved colors in <c>ravia.theme.css</c>.
/// </summary>
public sealed class LaneBM16DiagnosticSuggestionTests
{
    private static readonly MetadataReference RaviaCoreRef =
        MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location);

    [Fact]
    public void M14_UnknownStyleProperty_SuggestsClosestSchemaProperty()
    {
        var doc = ComponentStyleParser.Parse(new StylesheetSourceFile(
            "/virtual/Styles/Default.ravia.css",
            "Default",
            "Button {\n    pading: 8px;\n    bordr-radius: 6px;\n}\n"));

        Assert.Contains(
            doc.Diagnostics.AsImmutableArray(),
            d => d.DiagnosticId == "RAV091" &&
                 d.Subject == "pading" &&
                 d.Message.Contains("did you mean 'padding'", StringComparison.Ordinal));
        Assert.Contains(
            doc.Diagnostics.AsImmutableArray(),
            d => d.DiagnosticId == "RAV091" &&
                 d.Subject == "bordr-radius" &&
                 d.Message.Contains("did you mean 'border-radius'", StringComparison.Ordinal));
    }

    [Fact]
    public void M14_UnknownStyleTarget_SuggestsClosestPrimitiveAndLibraryTarget()
    {
        MetadataReference acmeRef = BuildAcmeManifestReference();
        CSharpCompilation comp = CreateCompilation("App", [RaviaCoreRef, acmeRef]);
        StyleManifestBuildResult manifest = StyleManifestTable.Build(
            comp,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            hashFunc: null,
            CancellationToken.None);

        Assert.False(manifest.Table.TryResolveTarget(null, "Buton", out _, out _, out _, out string? bareErr));
        Assert.NotNull(bareErr);
        Assert.Contains("did you mean 'Button'", bareErr!, StringComparison.Ordinal);

        Assert.False(manifest.Table.TryResolveTarget("ravia", "Buton", out _, out _, out _, out string? primErr));
        Assert.NotNull(primErr);
        Assert.Contains("did you mean 'ravia/Button'", primErr!, StringComparison.Ordinal);

        Assert.False(manifest.Table.TryResolveTarget("Acme", "Metr", out _, out _, out _, out string? qualErr));
        Assert.NotNull(qualErr);
        Assert.Contains("did you mean 'Acme/Meter'", qualErr!, StringComparison.Ordinal);
    }

    [Fact]
    public void L1_CustomThemeCss_TwoReservedColors_PreserveDistinctSpansAndEmitTwoDiagnostics()
    {
        const string css = "@theme {\n    --color-white: #ffffff;\n    --color-black: #000000;\n}\n";
        CustomThemeModel model = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(
            new List<ThemeSourceFile> { new("/virtual/ravia.theme.css", css, isCss: true) }));

        ImmutableArray<CustomThemeDiagnostic> diags = model.Diagnostics.AsImmutableArray();
        Assert.Equal(2, diags.Length);
        CustomThemeDiagnostic whiteDiag = Assert.Single(diags, d => d.Subject == "white");
        CustomThemeDiagnostic blackDiag = Assert.Single(diags, d => d.Subject == "black");
        Assert.Equal(2, whiteDiag.Span.Line);
        Assert.Equal(3, blackDiag.Span.Line);
        Assert.NotEqual(whiteDiag.Span.StartOffset, blackDiag.Span.StartOffset);
    }

    [Fact]
    public void M8_CustomThemeParser_ValidationHelpers_MatchCompilerTokenRules()
    {
        Assert.True(CustomThemeParser.IsValidThemeTokenName("brand"));
        Assert.True(CustomThemeParser.IsValidThemeTokenName("brand-primary-2"));
        Assert.False(CustomThemeParser.IsValidThemeTokenName("9Bad_"));
        Assert.False(CustomThemeParser.IsValidThemeTokenName("Brand"));
        Assert.False(CustomThemeParser.IsValidThemeTokenName("foo_bar"));
        Assert.False(CustomThemeParser.IsValidThemeTokenName("foo-"));
        Assert.False(CustomThemeParser.IsValidThemeTokenName(string.Empty));

        Assert.True(CustomThemeParser.IsReservedColorTokenName("white"));
        Assert.True(CustomThemeParser.IsReservedColorTokenName("black"));
        Assert.True(CustomThemeParser.IsReservedColorTokenName("transparent"));
        Assert.True(CustomThemeParser.IsReservedColorTokenName("badge"));
        Assert.False(CustomThemeParser.IsReservedColorTokenName("brand"));
    }

    [Theory]
    [InlineData("@theme {\n    --color-brand: #3b82f6;\n    --color-brand-slot: #1d4ed8;\n}\n")]
    [InlineData("@theme {\n    --color-brand-slot: #1d4ed8;\n    --color-brand: #3b82f6;\n}\n")]
    public void M26_ThemeTokensEmitter_DirectBrandAndBrandSlot_EmitsUniqueCompilingCSharp(string themeCss)
    {
        CustomThemeModel model = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(
            new List<ThemeSourceFile> { new("/virtual/ravia.theme.css", themeCss, isCss: true) }));

        Assert.Empty(model.Diagnostics.AsImmutableArray());

        string? emitted = RaviaThemeTokensEmitter.Emit("DemoApp", model);
        Assert.NotNull(emitted);
        Assert.Contains("public const ushort BrandSlot =", emitted!, StringComparison.Ordinal);
        Assert.Contains("public static global::Ravia.ColorToken Brand =>", emitted!, StringComparison.Ordinal);
        Assert.Contains("public const ushort BrandSlot2Slot =", emitted!, StringComparison.Ordinal);
        Assert.Contains("public static global::Ravia.ColorToken BrandSlot2 =>", emitted!, StringComparison.Ordinal);

        CSharpCompilation comp = CreateCompilation("DemoApp", [RaviaCoreRef], emitted);
        ImmutableArray<Diagnostic> errors = comp.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.True(errors.IsEmpty, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
    }

    [Fact]
    public void L10_AmbiguousQualifiedTarget_ExcludedFromSpellingSuggestions()
    {
        MetadataReference acmeRefA = BuildManifestReference("Acme.LibA", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter", parts: "fill")]
            [assembly: RaviaStyleManifest("Acme/Badge")]
            """);
        MetadataReference acmeRefB = BuildManifestReference("Acme.LibB", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter", parts: "fill")]
            """);

        CSharpCompilation comp = CreateCompilation("App", [RaviaCoreRef, acmeRefA, acmeRefB]);
        StyleManifestBuildResult manifest = StyleManifestTable.Build(
            comp,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            hashFunc: null,
            CancellationToken.None);

        // Qualified typo `Acme/Metr` MUST NOT suggest ambiguous `Acme/Meter`!
        Assert.False(manifest.Table.TryResolveTarget("Acme", "Metr", out _, out _, out _, out string? qualErr));
        Assert.NotNull(qualErr);
        Assert.DoesNotContain("Acme/Meter", qualErr!, StringComparison.Ordinal);

        // Bare typo `Metr` MUST NOT suggest ambiguous `Acme/Meter`!
        Assert.False(manifest.Table.TryResolveTarget(null, "Metr", out _, out _, out _, out string? bareErr));
        Assert.NotNull(bareErr);
        Assert.DoesNotContain("Acme/Meter", bareErr!, StringComparison.Ordinal);

        // Unambiguous `Acme/Badge` is still suggested for `Acme/Badg`!
        Assert.False(manifest.Table.TryResolveTarget("Acme", "Badg", out _, out _, out _, out string? badgeErr));
        Assert.NotNull(badgeErr);
        Assert.Contains("did you mean 'Acme/Badge'", badgeErr!, StringComparison.Ordinal);
    }

    [Fact]
    public void L13_LargeManifestWithMultipleAmbiguousTargets_ExcludesAllAmbiguousInSinglePass()
    {
        MetadataReference refA = BuildManifestReference("Lib.L13A", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Shared")]
            [assembly: RaviaStyleManifest("Shared/Alpha")]
            [assembly: RaviaStyleManifest("Shared/Beta")]
            [assembly: RaviaStyleManifest("Shared/Gamma")]
            [assembly: RaviaStyleManifest("Shared/UniquePanel")]
            """);
        MetadataReference refB = BuildManifestReference("Lib.L13B", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Shared")]
            [assembly: RaviaStyleManifest("Shared/Alpha")]
            [assembly: RaviaStyleManifest("Shared/Beta")]
            [assembly: RaviaStyleManifest("Shared/Gamma")]
            """);

        CSharpCompilation comp = CreateCompilation("App", [RaviaCoreRef, refA, refB]);
        StyleManifestBuildResult manifest = StyleManifestTable.Build(
            comp,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            ImmutableArray<LocalStyleTargetCandidate>.Empty,
            hashFunc: null,
            CancellationToken.None);

        Assert.False(manifest.Table.TryResolveTarget("Shared", "Alph", out _, out _, out _, out string? qualErr));
        Assert.NotNull(qualErr);
        Assert.DoesNotContain("Shared/Alpha", qualErr!, StringComparison.Ordinal);

        Assert.False(manifest.Table.TryResolveTarget(null, "Bet", out _, out _, out _, out string? bareErr));
        Assert.NotNull(bareErr);
        Assert.DoesNotContain("Shared/Beta", bareErr!, StringComparison.Ordinal);

        Assert.False(manifest.Table.TryResolveTarget("Shared", "UniquePane", out _, out _, out _, out string? uniqueErr));
        Assert.NotNull(uniqueErr);
        Assert.Contains("did you mean 'Shared/UniquePanel'", uniqueErr!, StringComparison.Ordinal);
    }

    private static MetadataReference BuildAcmeManifestReference() =>
        BuildManifestReference("Acme.Lib", """
            using Ravia;

            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter", parts: "fill")]
            """);

    private static MetadataReference BuildManifestReference(string assemblyName, string src)
    {
        CSharpCompilation comp = CreateCompilation(assemblyName, [RaviaCoreRef], src);
        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }

    private static CSharpCompilation CreateCompilation(string name, List<MetadataReference> extraRefs, string? source = null)
    {
        var refs = new List<MetadataReference>(extraRefs);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fn = Path.GetFileName(dll);
                if (fn.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    refs.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        SyntaxTree[] trees = source is null
            ? Array.Empty<SyntaxTree>()
            : [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))];
        return CSharpCompilation.Create(name, trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
