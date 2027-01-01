using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2CoreBridgesTests
{
    [Fact]
    public void MobileProjects_HaveZeroMauiControls_ZeroAndroidX_AndIdempotentAndroidLifecycleAttachment()
    {
        string repoRoot = LocateRepoRoot();
        string[] projectPaths =
        [
            Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "Ravia.Bridge.MauiEssentials.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.iOS", "Ravia.Host.iOS.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android", "Ravia.Host.Android.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android.Core", "Ravia.Host.Android.Core.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Video.Android", "Ravia.Video.Android.csproj"),
        ];

        foreach (string csproj in projectPaths)
        {
            Assert.True(File.Exists(csproj), $"Expected project file at {csproj}");
            XDocument doc = XDocument.Load(csproj);
            IEnumerable<string> refs = doc.Descendants()
                .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
                .Select(e => (string?)e.Attribute("Include") ?? string.Empty);

            foreach (string reference in refs)
            {
                Assert.DoesNotContain("Microsoft.Maui.Controls", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Xamarin.AndroidX", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("AndroidX.", reference, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify per-capability Maui.Essentials builder extensions guard Android Platform.Init idempotently via ConditionalWeakTable.
        string adaptersPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsAdapters.M6a1.cs");
        string adaptersText = File.ReadAllText(adaptersPath);
        Assert.Contains("ConditionalWeakTable<RaviaAppBuilder, object>", adaptersText, StringComparison.Ordinal);
        Assert.Contains("internal sealed class MauiEssentialsAndroidLifecyclePlugin", adaptersText, StringComparison.Ordinal);

        string builderExtPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsBuilderExtensions.cs");
        string builderExtText = File.ReadAllText(builderExtPath);
        Assert.Contains("UseMauiEssentialsBiometrics", builderExtText, StringComparison.Ordinal);
        Assert.Contains("AttachAndroidLifecycleIfNeeded(builder);", builderExtText, StringComparison.Ordinal);
    }

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        DirectoryInfo? dir = Directory.GetParent(callerPath);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
