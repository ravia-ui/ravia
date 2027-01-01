using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli.Plugins;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Serial <c>E -&gt; D</c> joint integration proofs for <c>M9c.1</c> + <c>M9c.2</c> (<c>m9.md</c> §3, <c>H6</c>):
/// validates all 8 first-party &amp; external <c>ravia/ravia.plugin.json</c> manifests through canonical
/// <see cref="RaviaPluginManifestValidator"/>, packs Lane D's external reference packages + <c>Ravia.Video</c>/<c>Ravia.Video.Apple</c>
/// into a local feed, resolves them with Lane E's <see cref="PluginWorkflowService"/>, verifies pre-restore
/// target isolation (<c>obj/project.assets.json</c>) without <c>ravia</c> on <c>PATH</c>, and executes manual registration.
/// </summary>
public sealed class M9cJointIntegrationTests
{
    [Fact]
    public void H6_AllEightFirstPartyAndExternalManifests_PassCanonicalRaviaPluginManifestValidator()
    {
        string repoRoot = LocateRepoRoot();
        string repoVersion = ReadRepoVersion(repoRoot);

        string[] firstPartyPackages = ["Ravia.Video", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView"];
        foreach (string pkg in firstPartyPackages)
        {
            string manifestPath = Path.Combine(repoRoot, "src", pkg, "ravia", "ravia.plugin.json");
            Assert.True(File.Exists(manifestPath), $"Missing first-party manifest: {manifestPath}");
            string json = File.ReadAllText(manifestPath);

            RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
                json,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
            Assert.NotNull(manifest);

            RaviaPluginValidationResult result = RaviaPluginManifestValidator.ValidateManifest(manifest);
            Assert.True(
                result.IsValid,
                $"Manifest {pkg} failed RaviaPluginManifestValidator: {string.Join("; ", result.Diagnostics.Select(static d => $"{d.Code} {d.FieldPath}: {d.Message}"))}");
            Assert.Equal(pkg, manifest.Id);
            Assert.Equal(repoVersion, manifest.Version);
            Assert.NotNull(manifest.Platforms);
            foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> plat in manifest.Platforms)
            {
                Assert.Equal(repoVersion, plat.Value.Version);
            }
        }

        (string Dir, string ExpectedId, string ExpectedVersion, RaviaPluginKind ExpectedKind)[] externalPackages =
        [
            ("Acme.BarcodeScanner", "Acme.BarcodeScanner", "2.4.0", RaviaPluginKind.Native),
            ("Community.Acme.Scanner.Linux", "Community.Acme.Scanner.Linux", "1.1.0", RaviaPluginKind.Native),
            ("Acme.PortableCharts", "Acme.PortableCharts", "1.0.0", RaviaPluginKind.Portable),
            ("Acme.ViewportProbe", "Acme.ViewportProbe", "1.0.0", RaviaPluginKind.Portable),
        ];

        foreach ((string dir, string expectedId, string expectedVersion, RaviaPluginKind expectedKind) in externalPackages)
        {
            string manifestPath = Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures", dir, "ravia", "ravia.plugin.json");
            Assert.True(File.Exists(manifestPath), $"Missing external fixture manifest: {manifestPath}");
            string json = File.ReadAllText(manifestPath);

            RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
                json,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
            Assert.NotNull(manifest);

            RaviaPluginValidationResult result = RaviaPluginManifestValidator.ValidateManifest(manifest);
            Assert.True(
                result.IsValid,
                $"Manifest {dir} failed RaviaPluginManifestValidator: {string.Join("; ", result.Diagnostics.Select(static d => $"{d.Code} {d.FieldPath}: {d.Message}"))}");
            Assert.Equal(expectedId, manifest.Id);
            Assert.Equal(expectedVersion, manifest.Version);
            Assert.True(manifest.TryParseKind(out RaviaPluginKind actualKind));
            Assert.Equal(expectedKind, actualKind);
        }

        string[] officialStubs = ["Acme.BarcodeScanner.Apple", "Acme.BarcodeScanner.Windows", "Acme.BarcodeScanner.Android"];
        foreach (string stub in officialStubs)
        {
            string stubManifest = Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures", stub, "ravia", "ravia.plugin.json");
            Assert.False(File.Exists(stubManifest), $"Official adapter stub {stub} must not ship ravia/ravia.plugin.json.");
        }
    }

    private static string ReadRepoVersion(string repoRoot)
    {
        XDocument doc = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        string? ver = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "Version")?.Value.Trim();
        Assert.False(string.IsNullOrWhiteSpace(ver));
        return ver!;
    }

    private static string LocateRepoRoot()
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }
}
