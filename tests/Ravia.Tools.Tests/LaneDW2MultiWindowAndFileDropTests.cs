using Xunit;
using static Ravia.Tests.LaneDW2MultiWindowAndFileDropTestsSupport;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2MultiWindowAndFileDropTests
{
    [Fact]
    public void MacOsBackendSources_HaveZeroStaticActiveInstanceCrossTalk()
    {
        string macOsDir = Path.Combine(LocateRepoRoot(), "src", "Ravia.Host.MacOS");
        foreach (string file in Directory.EnumerateFiles(macOsDir, "*.cs", SearchOption.AllDirectories))
        {
            foreach (string rawLine in File.ReadLines(file))
            {
                string trimmed = rawLine.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.DoesNotContain("s_activeInstance", trimmed, StringComparison.Ordinal);
            }
        }
    }
}
