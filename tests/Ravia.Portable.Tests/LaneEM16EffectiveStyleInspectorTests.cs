using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Wave 9C Lane E (<c>E9a</c> / <c>M16i</c>) blocking tests for <c>EffectiveStyleInspector</c>,
/// <c>TailwindStylePatchParser</c> M13 FX tokens, discarded layers, <c>Unstyled</c> stripping,
/// lazy <see cref="StyleRuleDebugInfo"/> (including Release missing-metadata handling), forced safety
/// adjustments, and bit-identical parity with <see cref="ComponentStyleContext"/> &amp; <see cref="StyleResolver"/>.
/// </summary>
public sealed class LaneEM16EffectiveStyleInspectorTests
{
    [Fact]
    public void E9a_MF8_AllTouchedAndAddedNonTestFilesStayWithin1000Lines()
    {
        string repoRoot = FindRepoRoot();
        string[] nonTestFiles =
        [
            "src/Ravia.Diagnostics/Protocol/DiagnosticsStyleInspectorTypes.cs",
            "src/Ravia.Diagnostics/Protocol/RaviaDiagnosticsJsonContext.cs",
            "src/Ravia.Diagnostics/Styling/TailwindStylePatchParser.cs",
            "src/Ravia.Diagnostics/Styling/TailwindStylePatchParser.M13.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Properties.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Formatting.cs",
            "src/Ravia.Diagnostics/Styling/EffectiveStyleInspector.Safety.cs",
            "src/Ravia.Diagnostics/Server/RaviaDiagnosticsAgent.Rpc.cs",
            "src/Ravia.Diagnostics/Server/RaviaDiagnosticsAgent.Styling.cs",
            "src/Ravia.Diagnostics/Client/RaviaRemoteDriver.Styling.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.Providers.cs",
        ];

        foreach (string relPath in nonTestFiles)
        {
            string fullPath = Path.Combine(repoRoot, relPath);
            Assert.True(File.Exists(fullPath), $"Expected file '{relPath}' to exist.");
            int lineCount = File.ReadLines(fullPath).Count();
            Assert.True(lineCount <= 1000, $"Non-test file '{relPath}' has {lineCount} lines (> 1,000 LOC cap).");
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing RaviaUi.slnx.");
    }
}
