using Xunit;
using static Ravia.Tests.PreWave9M16SyncTestsSupport;

namespace Ravia.Tools.Tests;

/// <summary>
/// <c>M16.0</c> serial coordinator sync must-fail verification covering runtime contracts,
/// <c>Ravia.Controls</c> <c>Variant</c> preservation (<c>MF5</c>), modularity LOC gates (<c>MF6</c>),
/// and <c>Ravia.Samples.M16</c> smoke verifier positive + negative checks (<c>MF8</c>).
/// </summary>
public sealed class PreWave9M16SyncTests
{
    [Fact]
    public void MF6_AllM16TouchedNonTestFilesStayWithin1000Loc()
    {
        string repoRoot = FindRepoRoot();
        string[] filesToCheck =
        [
            "src/Ravia/Styling/StyleIdentity.cs",
            "src/Ravia/Styling/StyleProvider.cs",
            "src/Ravia/Styling/ComponentStyleContext.cs",
            "src/Ravia/Styling/Appearance.cs",
            "src/Ravia/Styling/StyleScope.cs",
            "src/Ravia/Components/RaviaComponent.Styles.cs",
            "src/Ravia/Components/ComponentHost.Styles.cs",
            "src/Ravia/Components/IComponentHost.cs",
            "src/Ravia/Arena/FrameArena.cs",
            "src/Ravia/Arena/FrameArena.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Styles.cs",
            "src/Ravia/Arena/FrameBuilderState.cs",
            "src/Ravia/Arena/FrameBuilderState.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Ownership.cs",
            "src/Ravia.Compiler/Styling/StyleIdentityHash.cs",
            "src/Ravia.Compiler/Styling/StylePropertySchema.cs",
            "src/Ravia.Compiler/Styling/CustomThemeModel.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.NonColorTokens.cs",
            "src/Ravia.Compiler/RaviaRazorGenerator.cs",
            "src/Ravia.Compiler/Diagnostics/RaviaDiagnostics.cs",
            "src/Ravia.Compiler/WebCss/WebCssStylesheetEmitter.cs",
        ];

        foreach (string rel in filesToCheck)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected M16.0 file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC gate).");
        }
    }
}
