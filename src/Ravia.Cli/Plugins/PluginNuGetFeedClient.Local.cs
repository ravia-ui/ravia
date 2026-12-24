using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Ravia.Cli.Plugins;

public sealed partial class LocalAndHttpPluginFeedClient
{
    /// <summary>
    /// Safely inspects a <c>.nupkg</c> file on disk with a 1 MB entry decompression cap and XXE-safe <c>.nuspec</c> parsing.
    /// </summary>
    public static RaviaPluginResolvedPackage InspectNupkgFile(
        string nupkgPath,
        string sourceName,
        string sourceDisplayLocation)
    {
        byte[] bytes = File.ReadAllBytes(nupkgPath);
        return InspectNupkgBytes(bytes, sourceName, sourceDisplayLocation);
    }

    /// <summary>
    /// Safely inspects raw <c>.nupkg</c> bytes with SHA-256 hashing, 1 MB entry caps, and <c>ravia/ravia.plugin.json</c> parsing.
    /// </summary>
    public static RaviaPluginResolvedPackage InspectNupkgBytes(
        byte[] bytes,
        string sourceName,
        string sourceDisplayLocation)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string contentHash = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

        using var ms = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        ZipArchiveEntry? nuspecEntry = null;
        ZipArchiveEntry? manifestEntry = null;

        for (int i = 0; i < zip.Entries.Count; i++)
        {
            ZipArchiveEntry entry = zip.Entries[i];
            string rawName = entry.FullName;
            string normalized = rawName.Replace('\\', '/');
            if (!IsSafeArchiveEntryPath(rawName, normalized))
            {
                return new RaviaPluginResolvedPackage(
                    string.Empty,
                    string.Empty,
                    contentHash,
                    sourceName,
                    sourceDisplayLocation,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    null,
                    $"Package archive contains unsafe entry path '{rawName}'.");
            }

            if (!normalized.Contains('/', StringComparison.Ordinal) &&
                normalized.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            {
                if (nuspecEntry is not null)
                {
                    return new RaviaPluginResolvedPackage(
                        string.Empty,
                        string.Empty,
                        contentHash,
                        sourceName,
                        sourceDisplayLocation,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        null,
                        "Package archive contains multiple root .nuspec entries.");
                }

                nuspecEntry = entry;
            }
            else if (string.Equals(normalized, "ravia/ravia.plugin.json", StringComparison.OrdinalIgnoreCase))
            {
                if (manifestEntry is not null)
                {
                    return new RaviaPluginResolvedPackage(
                        string.Empty,
                        string.Empty,
                        contentHash,
                        sourceName,
                        sourceDisplayLocation,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        null,
                        "Package archive contains duplicate 'ravia/ravia.plugin.json' entries.");
                }

                manifestEntry = entry;
            }
        }

        if (nuspecEntry is null)
        {
            return new RaviaPluginResolvedPackage(
                string.Empty,
                string.Empty,
                contentHash,
                sourceName,
                sourceDisplayLocation,
                Array.Empty<string>(),
                Array.Empty<string>(),
                null,
                "Package archive does not contain a root .nuspec file.");
        }

        if (!TryReadZipEntryUtf8Bounded(nuspecEntry, out string? nuspecXml, out string? nuspecReadError) ||
            nuspecXml is null)
        {
            return new RaviaPluginResolvedPackage(
                string.Empty,
                string.Empty,
                contentHash,
                sourceName,
                sourceDisplayLocation,
                Array.Empty<string>(),
                Array.Empty<string>(),
                null,
                nuspecReadError);
        }

        if (!TryParseNuspec(
            nuspecXml,
            out string pkgId,
            out string pkgVersion,
            out List<string> publishers,
            out _,
            out List<string> dependencyIds,
            out string? nuspecParseError))
        {
            return new RaviaPluginResolvedPackage(
                pkgId,
                pkgVersion,
                contentHash,
                sourceName,
                sourceDisplayLocation,
                publishers,
                dependencyIds,
                null,
                nuspecParseError);
        }

        RaviaPluginManifestV1? manifest = null;
        string? manifestError = null;
        if (manifestEntry is not null)
        {
            if (!TryReadZipEntryUtf8Bounded(manifestEntry, out string? manifestJson, out string? readErr) ||
                manifestJson is null)
            {
                manifestError = readErr;
            }
            else
            {
                try
                {
                    manifest = JsonSerializer.Deserialize(
                        manifestJson,
                        RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
                    if (manifest is null)
                    {
                        manifestError = "ravia/ravia.plugin.json deserialized to null.";
                    }
                }
                catch (JsonException ex)
                {
                    manifestError = $"Invalid JSON in ravia/ravia.plugin.json: {PluginCredentialRedactor.RedactSecrets(ex.Message)}";
                }
            }
        }

        return new RaviaPluginResolvedPackage(
            pkgId,
            pkgVersion,
            contentHash,
            sourceName,
            sourceDisplayLocation,
            publishers,
            dependencyIds,
            manifest,
            manifestError);
    }


    private static List<RaviaPluginPackageIdentity> ListLocalVersions(string packageId, RaviaPluginFeedSource source)
    {
        var results = new List<RaviaPluginPackageIdentity>();
        if (!Directory.Exists(source.Location))
        {
            return results;
        }

        var candidateFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string idLower = packageId.ToLowerInvariant();
        string hierDir = Path.Combine(source.Location, idLower);
        if (Directory.Exists(hierDir))
        {
            foreach (string file in Directory.EnumerateFiles(hierDir, "*.nupkg", SearchOption.AllDirectories))
            {
                candidateFiles.Add(file);
            }
        }

        foreach (string file in Directory.EnumerateFiles(source.Location, "*.nupkg", SearchOption.TopDirectoryOnly))
        {
            string fileName = Path.GetFileName(file);
            if (fileName.StartsWith(packageId + ".", StringComparison.OrdinalIgnoreCase))
            {
                candidateFiles.Add(file);
            }
        }

        foreach (string nupkgPath in candidateFiles.OrderBy(static p => p, StringComparer.Ordinal))
        {
            if (TryReadLocalIdentity(nupkgPath, source, out RaviaPluginPackageIdentity? identity) &&
                identity is not null &&
                string.Equals(identity.Id, packageId, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(identity);
            }
        }

        return results;
    }

    private static List<RaviaPluginPackageIdentity> FindLocalCandidates(string query, RaviaPluginFeedSource source)
    {
        var results = new List<RaviaPluginPackageIdentity>();
        if (!Directory.Exists(source.Location))
        {
            return results;
        }

        IEnumerable<string> files = Directory.EnumerateFiles(source.Location, "*.nupkg", SearchOption.AllDirectories);
        foreach (string nupkgPath in files)
        {
            if (!TryReadLocalIdentity(nupkgPath, source, out RaviaPluginPackageIdentity? identity) ||
                identity is null)
            {
                continue;
            }

            if (identity.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(identity.Description) &&
                 identity.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add(identity);
            }
        }

        return results;
    }

    private static RaviaPluginResolvedPackage? FetchLocalPackage(
        string packageId,
        string exactVersion,
        RaviaPluginFeedSource source)
    {
        if (!Directory.Exists(source.Location))
        {
            return null;
        }

        string idLower = packageId.ToLowerInvariant();
        string verLower = exactVersion.ToLowerInvariant();
        string expectedFlatName = $"{packageId}.{exactVersion}.nupkg";

        string hierCandidate = Path.Combine(source.Location, idLower, verLower, $"{idLower}.{verLower}.nupkg");
        if (File.Exists(hierCandidate))
        {
            RaviaPluginResolvedPackage pkg = InspectNupkgFileSafe(hierCandidate, source.Name, source.DisplayLocation);
            if (IsMatchingPackageIdentity(pkg, packageId, exactVersion, filenameMatchesExact: true))
            {
                return pkg;
            }
        }

        // Check exact flat filename first so an exact corrupt archive reports its parse error cleanly without sibling hijacking.
        string exactFlatPath = Path.Combine(source.Location, expectedFlatName);
        if (File.Exists(exactFlatPath))
        {
            RaviaPluginResolvedPackage pkg = InspectNupkgFileSafe(exactFlatPath, source.Name, source.DisplayLocation);
            if (IsMatchingPackageIdentity(pkg, packageId, exactVersion, filenameMatchesExact: true))
            {
                return pkg;
            }
        }

        foreach (string file in Directory.EnumerateFiles(source.Location, "*.nupkg", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.Ordinal))
        {
            string fileName = Path.GetFileName(file);
            if (!fileName.StartsWith(packageId + ".", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool exactNameMatch = string.Equals(fileName, expectedFlatName, StringComparison.OrdinalIgnoreCase);
            RaviaPluginResolvedPackage pkg = InspectNupkgFileSafe(file, source.Name, source.DisplayLocation);
            if (IsMatchingPackageIdentity(pkg, packageId, exactVersion, filenameMatchesExact: exactNameMatch))
            {
                return pkg;
            }
        }

        return null;
    }

    private static RaviaPluginResolvedPackage InspectNupkgFileSafe(
        string nupkgPath,
        string sourceName,
        string sourceDisplayLocation)
    {
        try
        {
            return InspectNupkgFile(nupkgPath, sourceName, sourceDisplayLocation);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return new RaviaPluginResolvedPackage(
                string.Empty,
                string.Empty,
                string.Empty,
                sourceName,
                sourceDisplayLocation,
                Array.Empty<string>(),
                Array.Empty<string>(),
                null,
                $"Corrupt or unreadable .nupkg archive '{Path.GetFileName(nupkgPath)}': {ex.Message}");
        }
    }

    private static bool IsMatchingPackageIdentity(
        RaviaPluginResolvedPackage pkg,
        string expectedId,
        string expectedVersion,
        bool filenameMatchesExact)
    {
        if (!string.IsNullOrEmpty(pkg.ManifestParseError) && string.IsNullOrEmpty(pkg.Id))
        {
            return filenameMatchesExact;
        }

        return string.Equals(pkg.Id, expectedId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(pkg.Version, expectedVersion, StringComparison.Ordinal);
    }

    private static bool IsSafeArchiveEntryPath(string rawName, string normalized)
    {
        if (string.IsNullOrEmpty(rawName) ||
            rawName.StartsWith('/') ||
            rawName.StartsWith('\\') ||
            (rawName.Length >= 2 && rawName[1] == ':'))
        {
            return false;
        }

        string[] segments = normalized.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            if (string.Equals(segments[i], "..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadLocalIdentity(
        string nupkgPath,
        RaviaPluginFeedSource source,
        out RaviaPluginPackageIdentity? identity)
    {
        identity = null;
        try
        {
            using FileStream fs = File.OpenRead(nupkgPath);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
            ZipArchiveEntry? nuspec = null;
            for (int i = 0; i < zip.Entries.Count; i++)
            {
                string norm = zip.Entries[i].FullName.Replace('\\', '/');
                if (!norm.Contains('/', StringComparison.Ordinal) &&
                    norm.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
                {
                    nuspec = zip.Entries[i];
                    break;
                }
            }

            if (nuspec is null ||
                !TryReadZipEntryUtf8Bounded(nuspec, out string? xml, out _) ||
                xml is null ||
                !TryParseNuspec(xml, out string id, out string version, out List<string> publishers, out string? description, out _, out _))
            {
                return false;
            }

            identity = new RaviaPluginPackageIdentity(
                id,
                version,
                source.Name,
                source.DisplayLocation,
                publishers,
                description);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }


    private static bool TryReadZipEntryUtf8Bounded(ZipArchiveEntry entry, out string? content, out string? error)
    {
        content = null;
        error = null;

        if (entry.Length > MaxZipEntryBytes)
        {
            error = $"Archive entry '{entry.FullName}' declares {entry.Length} bytes, exceeding the 1 MB ({MaxZipEntryBytes} bytes) safety cap.";
            return false;
        }

        using Stream stream = entry.Open();
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int totalRead = 0;
        while (true)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > MaxZipEntryBytes)
            {
                error = $"Archive entry '{entry.FullName}' exceeds the 1 MB ({MaxZipEntryBytes} bytes) decompression safety cap.";
                return false;
            }

            ms.Write(buffer, 0, read);
        }

        string text = Encoding.UTF8.GetString(ms.ToArray());
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        content = text;
        return true;
    }

    private static bool TryParseNuspec(
        string nuspecXml,
        out string id,
        out string version,
        out List<string> publishers,
        out string? description,
        out List<string> dependencyIds,
        out string? error)
    {
        id = string.Empty;
        version = string.Empty;
        publishers = new List<string>();
        description = null;
        dependencyIds = new List<string>();
        error = null;

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };

            using var sr = new StringReader(nuspecXml);
            using var xr = XmlReader.Create(sr, settings);
            XDocument doc = XDocument.Load(xr);

            XElement? metadata = doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "metadata", StringComparison.OrdinalIgnoreCase));
            if (metadata is null)
            {
                error = ".nuspec is missing a <metadata> element.";
                return false;
            }

            id = metadata.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "id", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? string.Empty;
            version = metadata.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "version", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? string.Empty;
            description = metadata.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "description", StringComparison.OrdinalIgnoreCase))?.Value.Trim();

            string? authors = metadata.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "authors", StringComparison.OrdinalIgnoreCase))?.Value;
            string? owners = metadata.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "owners", StringComparison.OrdinalIgnoreCase))?.Value;
            AddSplitPublishers(authors, publishers);
            AddSplitPublishers(owners, publishers);

            var depSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement dep in metadata.Descendants().Where(e => string.Equals(e.Name.LocalName, "dependency", StringComparison.OrdinalIgnoreCase)))
            {
                string? depId = dep.Attribute("id")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(depId) && depSeen.Add(depId))
                {
                    dependencyIds.Add(depId);
                }
            }

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(version))
            {
                error = ".nuspec is missing required <id> or <version>.";
                return false;
            }

            return true;
        }
        catch (XmlException ex)
        {
            error = $"Invalid XML in .nuspec: {ex.Message}";
            return false;
        }
    }

    private static void AddSplitPublishers(string? raw, List<string> target)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        string[] parts = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!target.Contains(parts[i], StringComparer.OrdinalIgnoreCase))
            {
                target.Add(parts[i]);
            }
        }
    }

}
