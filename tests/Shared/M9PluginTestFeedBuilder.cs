using System.IO.Compression;
using System.Text;
using Ravia.Cli.Plugins;

namespace Ravia.Tests.Fixtures;

internal sealed class TempM9c1Dir : IDisposable
{
    public TempM9c1Dir(string? leafSubdirName = null)
    {
        RootPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ravia-m9c1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootPath);
        if (!string.IsNullOrEmpty(leafSubdirName))
        {
            Path = System.IO.Path.Combine(RootPath, leafSubdirName);
            Directory.CreateDirectory(Path);
        }
        else
        {
            Path = RootPath;
        }
    }

    public string RootPath { get; }
    public string Path { get; }

    public void Dispose()
    {
        TryDeleteFile(PluginWorkspaceTransaction.GetWorkspaceLockFilePath(Path));
        if (!string.Equals(Path, RootPath, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(PluginWorkspaceTransaction.GetWorkspaceLockFilePath(RootPath));
        }

        try
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort lock cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort lock cleanup.
        }
    }
}

internal static class M9PluginTestFeedBuilder
{
    public const string AcmeBarcodeScanner240Manifest = """
        {
          "schemaVersion": 1,
          "id": "Acme.BarcodeScanner",
          "version": "2.4.0",
          "kind": "native",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
          "platforms": {
            "macos": {
              "package": "Acme.BarcodeScanner.Apple",
              "version": "2.4.0",
              "rids": ["osx-arm64"],
              "minOsVersion": "14.0",
              "nativeAssetKinds": ["dylib"],
              "entryPoint": "Acme.Scanner.AppleScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"],
              "optionsSchema": "ravia.plugin.options/v1"
            },
            "ios": {
              "package": "Acme.BarcodeScanner.Apple",
              "version": "2.4.0",
              "rids": ["ios-arm64"],
              "minOsVersion": "16.0",
              "nativeAssetKinds": ["xcframework"],
              "entryPoint": "Acme.Scanner.AppleScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"]
            },
            "windows": {
              "package": "Acme.BarcodeScanner.Windows",
              "version": "2.4.0",
              "rids": ["win-arm64", "win-x64"],
              "nativeAssetKinds": ["dll"],
              "entryPoint": "Acme.Scanner.WindowsScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"],
              "optionsSchema": "ravia.plugin.options/v1"
            },
            "android": {
              "package": "Acme.BarcodeScanner.Android",
              "version": "2.4.0",
              "rids": ["android-arm64"],
              "minOsVersion": "28.0",
              "nativeAssetKinds": ["aar"],
              "entryPoint": "Acme.Scanner.AndroidScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"]
            }
          }
        }
        """;

    public const string CommunityLinux110Manifest = """
        {
          "schemaVersion": 1,
          "id": "Community.Acme.Scanner.Linux",
          "version": "1.1.0",
          "kind": "native",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
          "platforms": {
            "linux": {
              "package": "Community.Acme.Scanner.Linux",
              "version": "1.1.0",
              "rids": ["linux-arm64", "linux-x64"],
              "nativeAssetKinds": ["so"],
              "entryPoint": "Community.Acme.LinuxScannerPlugin",
              "requiredCapabilities": ["scanner.service"]
            }
          }
        }
        """;

    public const string PortableCharts100Manifest = """
        {
          "schemaVersion": 1,
          "id": "Acme.PortableCharts",
          "version": "1.0.0",
          "kind": "portable",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0"
        }
        """;

    public const string ViewportProbe100Manifest = """
        {
          "schemaVersion": 1,
          "id": "Acme.ViewportProbe",
          "version": "1.0.0",
          "kind": "portable",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0"
        }
        """;

    public static void PopulateStandardFeed(string feedDir, bool include250And260 = false)
    {
        Directory.CreateDirectory(feedDir);

        CreateNupkg(
            feedDir,
            "Acme.BarcodeScanner",
            "2.4.0",
            authors: "Acme Corp",
            description: "Barcode scanner plugin for Ravia UI",
            manifestJson: AcmeBarcodeScanner240Manifest);
        CreateNupkg(
            feedDir,
            "Acme.BarcodeScanner.Apple",
            "2.4.0",
            authors: "Acme Corp",
            dependencies: [("Acme.BarcodeScanner", "2.4.0")]);
        CreateNupkg(
            feedDir,
            "Acme.BarcodeScanner.Windows",
            "2.4.0",
            authors: "Acme Corp",
            dependencies: [("Acme.BarcodeScanner", "2.4.0")]);
        CreateNupkg(
            feedDir,
            "Acme.BarcodeScanner.Android",
            "2.4.0",
            authors: "Acme Corp",
            dependencies: [("Acme.BarcodeScanner", "2.4.0")]);

        CreateNupkg(
            feedDir,
            "Community.Acme.Scanner.Linux",
            "1.1.0",
            authors: "Linux Community Maintainers",
            description: "Service-only community Linux scanner adapter",
            dependencies: [("Acme.BarcodeScanner", "2.4.0")],
            manifestJson: CommunityLinux110Manifest);

        CreateNupkg(
            feedDir,
            "Acme.PortableCharts",
            "1.0.0",
            authors: "Acme Corp",
            description: "Portable charting controls",
            manifestJson: PortableCharts100Manifest);

        CreateNupkg(
            feedDir,
            "Acme.ViewportProbe",
            "1.0.0",
            authors: "Acme Corp",
            description: "Portable GpuViewport probe",
            manifestJson: ViewportProbe100Manifest);

        CreateNupkg(
            feedDir,
            "Contoso.BarcodeScanner",
            "1.0.0",
            authors: "Contoso Labs",
            description: "Contoso barcode scanner",
            manifestJson: """
                {
                  "schemaVersion": 1,
                  "id": "Contoso.BarcodeScanner",
                  "version": "1.0.0",
                  "kind": "portable",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0"
                }
                """);

        if (include250And260)
        {
            string manifest250 = AcmeBarcodeScanner240Manifest.Replace("2.4.0", "2.5.0", StringComparison.Ordinal);
            CreateNupkg(feedDir, "Acme.BarcodeScanner", "2.5.0", authors: "Acme Corp", manifestJson: manifest250);
            CreateNupkg(feedDir, "Acme.BarcodeScanner.Apple", "2.5.0", authors: "Acme Corp", dependencies: [("Acme.BarcodeScanner", "2.5.0")]);
            CreateNupkg(feedDir, "Acme.BarcodeScanner.Windows", "2.5.0", authors: "Acme Corp", dependencies: [("Acme.BarcodeScanner", "2.5.0")]);
            CreateNupkg(feedDir, "Acme.BarcodeScanner.Android", "2.5.0", authors: "Acme Corp", dependencies: [("Acme.BarcodeScanner", "2.5.0")]);

            // 2.6.0 drops Windows support (used to verify failed-update safety in MF7).
            string manifest260 = """
                {
                  "schemaVersion": 1,
                  "id": "Acme.BarcodeScanner",
                  "version": "2.6.0",
                  "kind": "native",
                  "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
                  "platforms": {
                    "macos": {
                      "package": "Acme.BarcodeScanner.Apple",
                      "version": "2.6.0",
                      "rids": ["osx-arm64"],
                      "entryPoint": "Acme.Scanner.AppleScannerPlugin",
                      "permissions": ["Camera"]
                    }
                  }
                }
                """;
            CreateNupkg(feedDir, "Acme.BarcodeScanner", "2.6.0", authors: "Acme Corp", manifestJson: manifest260);
        }
    }

    public static string CreateNupkg(
        string outputDir,
        string packageId,
        string version,
        string authors = "Test Author",
        string description = "Test package",
        IReadOnlyList<(string Id, string Version)>? dependencies = null,
        string? manifestJson = null,
        string? nuspecIdOverride = null,
        string? nuspecVersionOverride = null,
        string? fileNameOverride = null,
        bool hierarchical = false)
    {
        string targetPath;
        if (hierarchical)
        {
            string idLow = packageId.ToLowerInvariant();
            string verLow = version.ToLowerInvariant();
            string dir = Path.Combine(outputDir, idLow, verLow);
            Directory.CreateDirectory(dir);
            targetPath = Path.Combine(dir, fileNameOverride ?? $"{idLow}.{verLow}.nupkg");
        }
        else
        {
            Directory.CreateDirectory(outputDir);
            targetPath = Path.Combine(outputDir, fileNameOverride ?? $"{packageId}.{version}.nupkg");
        }

        string nuspecId = nuspecIdOverride ?? packageId;
        string nuspecVer = nuspecVersionOverride ?? version;

        var depsXml = new StringBuilder();
        if (dependencies is { Count: > 0 })
        {
            depsXml.Append("\n    <dependencies>\n      <group targetFramework=\"net11.0\">\n");
            for (int i = 0; i < dependencies.Count; i++)
            {
                depsXml.Append($"        <dependency id=\"{dependencies[i].Id}\" version=\"{dependencies[i].Version}\" />\n");
            }

            depsXml.Append("      </group>\n    </dependencies>");
        }

        string nuspec = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{nuspecId}</id>
                <version>{nuspecVer}</version>
                <authors>{authors}</authors>
                <description>{description}</description>{depsXml}
              </metadata>
            </package>
            """;

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipText(zip, $"{nuspecId}.nuspec", nuspec);
            WriteZipText(zip, "lib/net11.0/_._", string.Empty);
            if (manifestJson is not null)
            {
                WriteZipText(zip, "ravia/ravia.plugin.json", manifestJson);
            }
        }

        File.WriteAllBytes(targetPath, ms.ToArray());
        return targetPath;
    }

    public static void WriteIsolatedNuGetConfig(string workspaceRoot, string localFeedPath, string? globalPackagesFolder = null)
    {
        string globalCfg = string.IsNullOrWhiteSpace(globalPackagesFolder)
            ? string.Empty
            : $"""
                <config>
                  <add key="globalPackagesFolder" value="{globalPackagesFolder}" />
                </config>
              """;

        string xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
            {globalCfg}
              <packageSources>
                <clear />
                <add key="local-test" value="{localFeedPath}" />
              </packageSources>
            </configuration>
            """;
        File.WriteAllText(Path.Combine(workspaceRoot, "NuGet.Config"), xml);
    }

    private static void WriteZipText(ZipArchive zip, string entryName, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }
}
