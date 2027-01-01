using System.Xml.Linq;
using Xunit;

namespace Ravia.Tools.Tests.Mobile;

public sealed class MobileScrollPhysicsAndTouchTests
{
    [Fact]
    public void ArchitecturalGuard_ZeroMicrosoftMauiControls_AcrossEntireRepository()
    {
        string repoRoot = FindRepoRoot();
        string[] csprojFiles = Directory.GetFiles(repoRoot, "*.csproj", SearchOption.AllDirectories);
        Assert.NotEmpty(csprojFiles);

        foreach (string path in csprojFiles)
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            XDocument doc = XDocument.Load(path);
            foreach (XElement el in doc.Descendants())
            {
                string localName = el.Name.LocalName;
                if (localName is "PackageReference" or "ProjectReference" or "Reference")
                {
                    string? include = el.Attribute("Include")?.Value;
                    Assert.False(
                        include is not null && include.Contains("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase),
                        $"Forbidden Microsoft.Maui.Controls reference in {path}: {include}");
                }
                else if (string.Equals(localName, "UseMaui", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.False(
                        string.Equals(el.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase),
                        $"Forbidden <UseMaui>true</UseMaui> in {path}");
                }
            }
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
