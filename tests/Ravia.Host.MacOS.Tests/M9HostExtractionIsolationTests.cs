using Xunit;

namespace Ravia.Host.MacOS.Tests;

[Collection("MacOsHostRegistry")]
public sealed class M9HostExtractionIsolationTests
{

    [Fact]
    public void MF1_ZeroMacOsInSharedHostAndIos_AndModularLocGate()
    {
        string repoRoot = FindRepoRoot();

        // 1. Old src/Ravia.Host/MacOS directory must be completely gone.
        Assert.False(Directory.Exists(Path.Combine(repoRoot, "src", "Ravia.Host", "MacOS")));

        // 2. Zero AppKit / ObjCRuntime / MacOs concrete references in src/Ravia.Host/** code lines.
        string[] forbiddenInSharedHost =
        [
            "using Ravia.Host.MacOS",
            "ObjCRuntime.",
            "MacOsWindowBackend",
            "MacOsWindowManager",
            "MacOsWindowHost",
            "MacOsMaterialPolicy",
            "MacOsCpuBitmapPresenter",
            "MacOsRendererFailureDialog",
            "MacOsRendererStartupProbe",
            "MacOsBridge.ConfigureDefaults",
        ];

        string hostDir = Path.Combine(repoRoot, "src", "Ravia.Host");
        foreach (string file in EnumerateSourceFiles(hostDir))
        {
            int lineCount = 0;
            foreach (string rawLine in File.ReadLines(file))
            {
                lineCount++;
                string trimmed = rawLine.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (string forbidden in forbiddenInSharedHost)
                {
                    Assert.DoesNotContain(forbidden, trimmed, StringComparison.Ordinal);
                }
            }

            Assert.True(lineCount <= 1000, $"File '{file}' has {lineCount} lines (exceeds 1,000 LOC limit).");
        }

        // 3. Zero Ravia.Host.MacOS references anywhere in src/Ravia.Host.iOS/** (.cs and .csproj).
        string iosDir = Path.Combine(repoRoot, "src", "Ravia.Host.iOS");
        string iosCsproj = File.ReadAllText(Path.Combine(iosDir, "Ravia.Host.iOS.csproj"));
        Assert.DoesNotContain("Ravia.Host.MacOS", iosCsproj, StringComparison.OrdinalIgnoreCase);

        foreach (string file in EnumerateSourceFiles(iosDir))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("Ravia.Host.MacOS", text, StringComparison.Ordinal);
            Assert.DoesNotContain("MacOsMaterialPolicy", text, StringComparison.Ordinal);
            int lines = File.ReadLines(file).Count();
            Assert.True(lines <= 1000, $"File '{file}' has {lines} lines (exceeds 1,000 LOC limit).");
        }

        // 4. Every non-test .cs file in src/Ravia.Bridge/ and src/Ravia.Host.MacOS/ stays <= 1,000 LOC.
        foreach (string dir in new[]
        {
            Path.Combine(repoRoot, "src", "Ravia.Bridge"),
            Path.Combine(repoRoot, "src", "Ravia.Host.MacOS"),
        })
        {
            foreach (string file in EnumerateSourceFiles(dir))
            {
                int lines = File.ReadLines(file).Count();
                Assert.True(lines <= 1000, $"File '{file}' has {lines} lines (exceeds 1,000 LOC limit).");
            }
        }

        // 5. Verify buildTransitive/Ravia.Host.MacOS.targets enforces Exe/WinExe, desktop-only, browser-wasm exclusion, and %3B escaping.
        string targetsPath = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "buildTransitive", "Ravia.Host.MacOS.targets");
        Assert.True(File.Exists(targetsPath));
        string targetsXml = File.ReadAllText(targetsPath);
        Assert.Contains("'$(OutputType)' == 'WinExe'", targetsXml, StringComparison.Ordinal);
        Assert.Contains("'$(RaviaTargetPlatform)' == ''", targetsXml, StringComparison.Ordinal);
        Assert.Contains("_RaviaHostMacOsTargetsImported", targetsXml, StringComparison.Ordinal);
        Assert.Contains("'$(RuntimeIdentifier)' != 'browser-wasm'", targetsXml, StringComparison.Ordinal);
        Assert.Contains("'$(UsingMicrosoftNETSdkWebAssembly)' != 'true'", targetsXml, StringComparison.Ordinal);
        Assert.Contains("RAVHOST001", targetsXml, StringComparison.Ordinal);
        Assert.Contains("auto-generated", targetsXml, StringComparison.Ordinal);
        Assert.Contains("%3B", targetsXml, StringComparison.Ordinal);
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }

    private static IEnumerable<string> EnumerateSourceFiles(string rootDir)
    {
        foreach (string file in Directory.EnumerateFiles(rootDir, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
                || relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                || relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return file;
        }
    }
}
