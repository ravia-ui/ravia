using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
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

internal sealed class RecordingPluginFeedClient : IRaviaPluginFeedClient
{
    private readonly IRaviaPluginFeedClient _inner;

    public RecordingPluginFeedClient(IRaviaPluginFeedClient inner)
    {
        _inner = inner;
    }

    public ConcurrentQueue<(string Id, string Version)> FetchedPackages { get; } = new();
    public ConcurrentQueue<string> ListedPackages { get; } = new();
    public ConcurrentQueue<string> SearchedQueries { get; } = new();

    public Task<IReadOnlyList<RaviaPluginFeedSource>> GetConfiguredSourcesAsync(
        string workspaceRoot,
        IReadOnlyList<string>? explicitSources,
        bool offline,
        CancellationToken ct = default) =>
        _inner.GetConfiguredSourcesAsync(workspaceRoot, explicitSources, offline, ct);

    public IReadOnlyList<RaviaPluginFeedSource> FilterSourcesForPackage(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        out bool blockedBySourceMapping) =>
        _inner.FilterSourcesForPackage(packageId, sources, out blockedBySourceMapping);

    public Task<IReadOnlyList<RaviaPluginPackageIdentity>> ListVersionsAsync(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        ListedPackages.Enqueue(packageId);
        return _inner.ListVersionsAsync(packageId, sources, ct);
    }

    public Task<IReadOnlyList<RaviaPluginPackageIdentity>> FindCandidatesAsync(
        string queryOrAlias,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        SearchedQueries.Enqueue(queryOrAlias);
        return _inner.FindCandidatesAsync(queryOrAlias, sources, ct);
    }

    public Task<RaviaPluginResolvedPackage?> FetchPackageAsync(
        string packageId,
        string exactVersion,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        FetchedPackages.Enqueue((packageId, exactVersion));
        return _inner.FetchPackageAsync(packageId, exactVersion, sources, ct);
    }
}

internal sealed class M9PluginHttpV3TestHandler : HttpMessageHandler
{
    private readonly string _feedDir;
    private readonly Dictionary<string, HttpStatusCode> _forcedStatusByHost = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<HttpResponseMessage>> _forcedResponseByPathContains = new(StringComparer.OrdinalIgnoreCase);

    public M9PluginHttpV3TestHandler(string feedDir)
    {
        _feedDir = feedDir;
    }

    public ConcurrentQueue<Uri> RequestedUris { get; } = new();
    public ConcurrentQueue<string?> AuthorizationHeaders { get; } = new();

    public void ForceStatusForHost(string host, HttpStatusCode status) => _forcedStatusByHost[host] = status;

    public void ForceResponseForPathContaining(string substring, Func<HttpResponseMessage> factory) =>
        _forcedResponseByPathContains[substring] = factory;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uri uri = request.RequestUri!;
        RequestedUris.Enqueue(uri);
        AuthorizationHeaders.Enqueue(request.Headers.Authorization?.ToString());

        if (_forcedStatusByHost.TryGetValue(uri.Host, out HttpStatusCode forced))
        {
            return Task.FromResult(new HttpResponseMessage(forced));
        }

        foreach (KeyValuePair<string, Func<HttpResponseMessage>> kvp in _forcedResponseByPathContains)
        {
            if (uri.AbsoluteUri.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(kvp.Value());
            }
        }

        string baseUrl = $"{uri.Scheme}://{uri.Authority}";
        string path = uri.AbsolutePath;

        if (path.EndsWith("/v3/index.json", StringComparison.OrdinalIgnoreCase))
        {
            string indexJson = $$"""
                {
                  "version": "3.0.0",
                  "resources": [
                    { "@id": "{{baseUrl}}/v3-flatcontainer/", "@type": "PackageBaseAddress/3.0.0" },
                    { "@id": "{{baseUrl}}/v3/search", "@type": "SearchQueryService/3.5.0" }
                  ]
                }
                """;
            return Task.FromResult(JsonResponse(indexJson));
        }

        if (path.Equals("/v3/search", StringComparison.OrdinalIgnoreCase))
        {
            string query = ParseQueryParam(uri.Query, "q") ?? string.Empty;
            using var client = new LocalAndHttpPluginFeedClient();
            var src = new RaviaPluginFeedSource("http-v3", _feedDir, baseUrl, IsLocal: true);
            IReadOnlyList<RaviaPluginPackageIdentity> matches = client.FindCandidatesAsync(query, [src], cancellationToken).GetAwaiter().GetResult();

            var sb = new StringBuilder();
            sb.Append("{\"data\":[");
            for (int i = 0; i < matches.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                RaviaPluginPackageIdentity m = matches[i];
                sb.Append("{\"id\":");
                sb.Append(JsonSerializer.Serialize(m.Id));
                sb.Append(",\"version\":");
                sb.Append(JsonSerializer.Serialize(m.Version));
                sb.Append(",\"authors\":");
                sb.Append(JsonSerializer.Serialize(string.Join(", ", m.Publishers)));
                sb.Append(",\"description\":");
                sb.Append(JsonSerializer.Serialize(m.Description ?? string.Empty));
                sb.Append('}');
            }

            sb.Append("]}");
            return Task.FromResult(JsonResponse(sb.ToString()));
        }

        if (path.StartsWith("/v3-flatcontainer/", StringComparison.OrdinalIgnoreCase))
        {
            string rel = path["/v3-flatcontainer/".Length..];
            string[] parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && string.Equals(parts[1], "index.json", StringComparison.OrdinalIgnoreCase))
            {
                string pkgId = Uri.UnescapeDataString(parts[0]);
                using var client = new LocalAndHttpPluginFeedClient();
                var src = new RaviaPluginFeedSource("http-v3", _feedDir, baseUrl, IsLocal: true);
                IReadOnlyList<RaviaPluginPackageIdentity> versions = client.ListVersionsAsync(pkgId, [src], cancellationToken).GetAwaiter().GetResult();
                if (versions.Count == 0)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                string json = "{\"versions\":[" + string.Join(',', versions.Select(static v => JsonSerializer.Serialize(v.Version))) + "]}";
                return Task.FromResult(JsonResponse(json));
            }

            if (parts.Length == 3 && parts[2].EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
            {
                string pkgId = Uri.UnescapeDataString(parts[0]);
                string pkgVer = Uri.UnescapeDataString(parts[1]);
                foreach (string file in Directory.EnumerateFiles(_feedDir, "*.nupkg", SearchOption.AllDirectories))
                {
                    RaviaPluginResolvedPackage pkg = LocalAndHttpPluginFeedClient.InspectNupkgFile(file, "http-v3", baseUrl);
                    if (string.Equals(pkg.Id, pkgId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(pkg.Version, pkgVer, StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] bytes = File.ReadAllBytes(file);
                        var resp = new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(bytes),
                        };
                        return Task.FromResult(resp);
                    }
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static string? ParseQueryParam(string rawQuery, string key)
    {
        string trimmed = rawQuery.StartsWith('?') ? rawQuery[1..] : rawQuery;
        string[] pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < pairs.Length; i++)
        {
            int eq = pairs[i].IndexOf('=');
            if (eq > 0 && string.Equals(pairs[i][..eq], key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pairs[i][(eq + 1)..]);
            }
        }

        return null;
    }
}
