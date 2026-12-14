using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Ravia.Cli.Cng;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;

namespace Ravia.Cli.Commands;

/// <summary>Single discovered <c>@page</c> route extracted from a <c>.ravia</c> or <c>.razor</c> component.</summary>
internal sealed record DiscoveredPageRoute(
    string ComponentName,
    string RawTemplate,
    string NormalizedPattern,
    string AasaPattern,
    string SourceFile,
    int Line);

/// <summary>Declared <c>&lt;RaviaDeepLink&gt;</c> metadata read from project XML.</summary>
internal sealed record DiscoveredDeepLink(
    string Scheme,
    string? Host,
    string? PathPrefix,
    string? Path,
    bool AutoVerify,
    string SourceProject);

/// <summary>Aggregated project route, deep-link, and platform identifier metadata.</summary>
internal sealed record RouteProjectScanResult(
    string RootProjectPath,
    string AppleBundleId,
    string AndroidPackageName,
    IReadOnlyList<DiscoveredPageRoute> Routes,
    IReadOnlyList<DiscoveredDeepLink> DeepLinks,
    IReadOnlyList<string> ScannedProjects,
    IReadOnlyList<string> Warnings);

/// <summary>Modern Apple App Site Association JSON schema (<c>.well-known/apple-app-site-association</c>).</summary>
internal sealed record AppleAppSiteAssociationDocument(
    [property: JsonPropertyName("applinks")] AasaAppLinks Applinks);

internal sealed record AasaAppLinks(
    [property: JsonPropertyName("details")] IReadOnlyList<AasaDetail> Details);

internal sealed record AasaDetail(
    [property: JsonPropertyName("appIDs")] IReadOnlyList<string> AppIds,
    [property: JsonPropertyName("components")] IReadOnlyList<AasaComponent> Components);

internal sealed record AasaComponent(
    [property: JsonPropertyName("/")] string Path);

/// <summary>Android Digital Asset Links JSON schema (<c>.well-known/assetlinks.json</c>).</summary>
internal sealed record AndroidAssetLinkStatement(
    [property: JsonPropertyName("relation")] IReadOnlyList<string> Relation,
    [property: JsonPropertyName("target")] AndroidAssetLinkTarget Target);

internal sealed record AndroidAssetLinkTarget(
    [property: JsonPropertyName("namespace")] string Namespace,
    [property: JsonPropertyName("package_name")] string PackageName,
    [property: JsonPropertyName("sha256_cert_fingerprints")] IReadOnlyList<string> Sha256CertFingerprints);

/// <summary>
/// Scans Ravia projects and their <c>&lt;ProjectReference&gt;</c>s for <c>@page</c> directives and
/// <c>&lt;RaviaDeepLink&gt;</c> items using <see cref="RazorParser"/> and <see cref="RouteTemplateParser"/>,
/// and builds deterministic <c>apple-app-site-association</c> and <c>assetlinks.json</c> manifests.
/// </summary>
internal static class WellKnownGenerator
{
    public static bool TryScanProject(
        string? projectArg,
        string baseDir,
        out RouteProjectScanResult? result,
        out string? error)
    {
        result = null;
        error = null;

        if (!TryLocateProjectFiles(projectArg, baseDir, out string? rootCsproj, out List<string> seedProjects, out error))
        {
            return false;
        }

        var visitedProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderedProjects = new List<string>();
        var queue = new Queue<string>();

        for (int i = 0; i < seedProjects.Count; i++)
        {
            string full = Path.GetFullPath(seedProjects[i]);
            if (visitedProjects.Add(full))
            {
                queue.Enqueue(full);
            }
        }

        var routes = new List<DiscoveredPageRoute>();
        var deepLinks = new List<DiscoveredDeepLink>();
        var warnings = new List<string>();
        var visitedMarkupFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? iosApplicationId = null;
        string? androidApplicationId = null;
        string? genericApplicationId = null;
        string? assemblyName = null;
        string? androidManifestPackage = null;
        string? iosPlistBundleId = null;

        while (queue.Count > 0)
        {
            string csprojPath = queue.Dequeue();
            if (!File.Exists(csprojPath))
            {
                continue;
            }

            orderedProjects.Add(csprojPath);
            string projDir = Path.GetDirectoryName(csprojPath) ?? baseDir;

            XDocument doc;
            try
            {
                doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            }
            catch (Exception ex)
            {
                error = $"Failed to parse project '{csprojPath}': {ex.Message}";
                return false;
            }

            string projRootNs = ReadFirstProperty(doc, "RootNamespace")
                ?? ReadFirstProperty(doc, "AssemblyName")
                ?? Path.GetFileNameWithoutExtension(csprojPath);

            string? projAppId = ReadFirstProperty(doc, "ApplicationId");
            if (!string.IsNullOrWhiteSpace(projAppId))
            {
                if (csprojPath.EndsWith(".iOS.csproj", StringComparison.OrdinalIgnoreCase))
                {
                    iosApplicationId ??= projAppId;
                }
                else if (csprojPath.EndsWith(".Android.csproj", StringComparison.OrdinalIgnoreCase))
                {
                    androidApplicationId ??= projAppId;
                }
                else
                {
                    genericApplicationId ??= projAppId;
                }
            }

            assemblyName ??= StripSplitProjectSuffix(
                ReadFirstProperty(doc, "AssemblyName") ?? Path.GetFileNameWithoutExtension(csprojPath));

            // Probe ejected AndroidManifest.xml and Info.plist for fallback IDs.
            androidManifestPackage ??= TryReadAndroidManifestPackageFromDir(projDir);
            iosPlistBundleId ??= TryReadIosBundleIdFromDir(projDir);

            // Collect <RaviaDeepLink> items.
            CollectDeepLinks(doc, csprojPath, deepLinks);

            // Enqueue <ProjectReference>s recursively.
            foreach (XElement projRef in doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
            {
                string? include = (string?)projRef.Attribute("Include");
                if (string.IsNullOrWhiteSpace(include) || include.Contains("$(", StringComparison.Ordinal))
                {
                    continue;
                }

                string refFull = Path.GetFullPath(Path.Combine(projDir, include.Replace('\\', Path.DirectorySeparatorChar)));
                if (File.Exists(refFull) && visitedProjects.Add(refFull))
                {
                    queue.Enqueue(refFull);
                }
            }

            // Scan .ravia and .razor files inside this project directory (deduplicated across nested dirs).
            ScanMarkupFilesInDirectory(projDir, projRootNs, visitedMarkupFiles, routes, warnings);
        }

        routes.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.RawTemplate, b.RawTemplate);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.ComponentName, b.ComponentName);
        });

        string fallbackId = RaviaPermissionCatalog.ResolveFallbackApplicationId(assemblyName);
        string? effectiveIosAppId = iosApplicationId ?? genericApplicationId ?? androidApplicationId;
        string? effectiveAndroidAppId = androidApplicationId ?? genericApplicationId ?? iosApplicationId;

        string appleBundleId = !string.IsNullOrWhiteSpace(effectiveIosAppId)
            ? effectiveIosAppId.Trim()
            : !string.IsNullOrWhiteSpace(iosPlistBundleId)
                ? iosPlistBundleId.Trim()
                : fallbackId;

        string androidPackage;
        if (!string.IsNullOrWhiteSpace(androidManifestPackage))
        {
            androidPackage = androidManifestPackage.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(effectiveAndroidAppId))
        {
            if (RaviaPermissionCatalog.TryNormalizeAndroidPackageName(effectiveAndroidAppId, out string normalizedPkg, out string? normErr))
            {
                androidPackage = normalizedPkg;
            }
            else
            {
                error = $"Invalid Android ApplicationId '{effectiveAndroidAppId}': {normErr}";
                return false;
            }
        }
        else
        {
            androidPackage = fallbackId;
        }

        result = new RouteProjectScanResult(
            RootProjectPath: rootCsproj!,
            AppleBundleId: appleBundleId,
            AndroidPackageName: androidPackage,
            Routes: routes,
            DeepLinks: deepLinks,
            ScannedProjects: orderedProjects,
            Warnings: warnings);
        return true;
    }

    public static string ConvertToAasaPattern(ParsedRouteTemplate parsed)
    {
        if (parsed.Segments.Length == 0)
        {
            return "/";
        }

        var sb = new StringBuilder(parsed.RawTemplate.Length);
        for (int i = 0; i < parsed.Segments.Length; i++)
        {
            RouteTemplateSegment seg = parsed.Segments[i];
            sb.Append('/');
            sb.Append(seg.IsParam ? "*" : seg.Text);
        }

        return sb.ToString();
    }

    public static IReadOnlyList<string> GetDistinctHttpsHosts(IReadOnlyList<DiscoveredDeepLink> deepLinks)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < deepLinks.Count; i++)
        {
            DiscoveredDeepLink dl = deepLinks[i];
            if (string.Equals(dl.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(dl.Host))
            {
                hosts.Add(dl.Host.Trim().ToLowerInvariant());
            }
        }

        return hosts.OrderBy(static h => h, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> ResolveAasaPathsForHost(
        string? host,
        IReadOnlyList<DiscoveredPageRoute> routes,
        IReadOnlyList<DiscoveredDeepLink> deepLinks)
    {
        List<DiscoveredDeepLink> matchingLinks = string.IsNullOrWhiteSpace(host)
            ? deepLinks.Where(static d => string.Equals(d.Scheme, "https", StringComparison.OrdinalIgnoreCase)).ToList()
            : deepLinks.Where(d =>
                string.Equals(d.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(d.Host?.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        var pathSet = new HashSet<string>(StringComparer.Ordinal);
        bool hasScopedPrefixes = matchingLinks.Any(static d =>
            !string.IsNullOrWhiteSpace(d.PathPrefix) || !string.IsNullOrWhiteSpace(d.Path));

        if (!hasScopedPrefixes)
        {
            for (int i = 0; i < routes.Count; i++)
            {
                pathSet.Add(routes[i].AasaPattern);
            }

            if (pathSet.Count == 0)
            {
                pathSet.Add("/*");
            }

            return pathSet.OrderBy(static p => p, StringComparer.Ordinal).ToArray();
        }

        for (int i = 0; i < matchingLinks.Count; i++)
        {
            DiscoveredDeepLink link = matchingLinks[i];
            if (!string.IsNullOrWhiteSpace(link.Path))
            {
                string exact = NormalizeLeadingSlash(link.Path.Trim());
                pathSet.Add(exact);
            }

            if (!string.IsNullOrWhiteSpace(link.PathPrefix))
            {
                string prefix = NormalizeLeadingSlash(link.PathPrefix.Trim());
                bool matchedAnyRoute = false;
                for (int r = 0; r < routes.Count; r++)
                {
                    if (RouteMatchesPrefix(routes[r].AasaPattern, prefix))
                    {
                        pathSet.Add(routes[r].AasaPattern);
                        matchedAnyRoute = true;
                    }
                }

                if (!matchedAnyRoute)
                {
                    string wildcard = prefix == "/" ? "/*" : prefix.TrimEnd('/') + "/*";
                    pathSet.Add(wildcard);
                }
            }
        }

        return pathSet.OrderBy(static p => p, StringComparer.Ordinal).ToArray();
    }

    public static AppleAppSiteAssociationDocument BuildAasaDocument(
        string teamId,
        string appleBundleId,
        IReadOnlyList<string> aasaPaths)
    {
        string appId = $"{teamId.ToUpperInvariant()}.{appleBundleId}";
        var components = new AasaComponent[aasaPaths.Count];
        for (int i = 0; i < aasaPaths.Count; i++)
        {
            components[i] = new AasaComponent(aasaPaths[i]);
        }

        return new AppleAppSiteAssociationDocument(
            new AasaAppLinks(
            [
                new AasaDetail([appId], components),
            ]));
    }

    public static IReadOnlyList<AndroidAssetLinkStatement> BuildAssetLinksDocument(
        string androidPackageName,
        IReadOnlyList<string> normalizedSha256Fingerprints) =>
        [
            new AndroidAssetLinkStatement(
                Relation: ["delegate_permission/common.handle_all_urls"],
                Target: new AndroidAssetLinkTarget(
                    Namespace: "android_app",
                    PackageName: androidPackageName,
                    Sha256CertFingerprints: normalizedSha256Fingerprints)),
        ];

    public static bool TryValidateTeamId(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Apple Team ID cannot be empty (expected 10 uppercase alphanumeric characters, e.g. 'ABCDE12345').";
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length != 10)
        {
            error = $"Invalid Apple Team ID '{trimmed}': expected exactly 10 ASCII alphanumeric characters.";
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (!char.IsAsciiLetterOrDigit(c))
            {
                error = $"Invalid Apple Team ID '{trimmed}': contains non-alphanumeric character '{c}'.";
                return false;
            }
        }

        normalized = trimmed.ToUpperInvariant();
        return true;
    }

    public static bool TryNormalizeSha256Fingerprint(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "SHA-256 certificate fingerprint cannot be empty.";
            return false;
        }

        string trimmed = raw.Trim();
        var hex = new StringBuilder(64);
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c == ':')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                error = $"Invalid SHA-256 fingerprint '{trimmed}': unexpected character '{c}'.";
                return false;
            }

            hex.Append(char.ToUpperInvariant(c));
        }

        if (hex.Length != 64)
        {
            error = $"Invalid SHA-256 fingerprint '{trimmed}': expected 64 hex characters (32 colon-separated bytes), found {hex.Length}.";
            return false;
        }

        var formatted = new StringBuilder(95);
        for (int i = 0; i < 64; i += 2)
        {
            if (i > 0)
            {
                formatted.Append(':');
            }

            formatted.Append(hex[i]);
            formatted.Append(hex[i + 1]);
        }

        normalized = formatted.ToString();
        return true;
    }

    private static bool RouteMatchesPrefix(string routePattern, string prefix)
    {
        if (string.Equals(prefix, "/", StringComparison.Ordinal))
        {
            return true;
        }

        string cleanPrefix = prefix.TrimEnd('/');
        if (string.Equals(routePattern, cleanPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        return routePattern.StartsWith(cleanPrefix + "/", StringComparison.Ordinal);
    }

    private static string NormalizeLeadingSlash(string path) =>
        path.StartsWith('/') ? path : "/" + path;

    private static string StripSplitProjectSuffix(string name)
    {
        string[] suffixes = [".Shared", ".Desktop", ".iOS", ".Android"];
        for (int i = 0; i < suffixes.Length; i++)
        {
            if (name.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return name[..^suffixes[i].Length];
            }
        }

        return name;
    }

    private static void ScanMarkupFilesInDirectory(
        string projDir,
        string rootNamespace,
        HashSet<string> visitedFiles,
        List<DiscoveredPageRoute> routes,
        List<string> warnings)
    {
        if (!Directory.Exists(projDir))
        {
            return;
        }

        string[] files = Directory.GetFiles(projDir, "*.*", SearchOption.AllDirectories)
            .Where(f =>
                !RunProjectResolver.IsIgnoredBuildPath(f, projDir) &&
                (f.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase) ||
                 f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        for (int i = 0; i < files.Length; i++)
        {
            string file = Path.GetFullPath(files[i]);
            if (!visitedFiles.Add(file))
            {
                continue;
            }
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            if (!source.Contains("@page", StringComparison.Ordinal))
            {
                continue;
            }

            RazorDocumentModel parsedDoc = RazorParser.Parse(file, source, rootNamespace, projDir);
            for (int p = 0; p < parsedDoc.Pages.Length; p++)
            {
                RazorPageDirective page = parsedDoc.Pages[p];
                if (!RouteTemplateParser.TryParse(page.RawTemplate, out ParsedRouteTemplate? parsedRoute, out string? routeError))
                {
                    warnings.Add($"{Path.GetFileName(file)}:{page.Span.Line.ToString(CultureInfo.InvariantCulture)}: ignored invalid @page '{page.RawTemplate}': {routeError}");
                    continue;
                }

                string aasaPattern = ConvertToAasaPattern(parsedRoute!);
                routes.Add(new DiscoveredPageRoute(
                    ComponentName: string.IsNullOrEmpty(parsedDoc.Namespace)
                        ? parsedDoc.ComponentName
                        : $"{parsedDoc.Namespace}.{parsedDoc.ComponentName}",
                    RawTemplate: parsedRoute!.RawTemplate,
                    NormalizedPattern: parsedRoute.NormalizedRegistryPattern,
                    AasaPattern: aasaPattern,
                    SourceFile: file,
                    Line: page.Span.Line));
            }
        }
    }

    private static void CollectDeepLinks(XDocument doc, string csprojPath, List<DiscoveredDeepLink> output)
    {
        foreach (XElement el in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaDeepLink"))
        {
            string? include = ((string?)el.Attribute("Include"))?.Trim();
            string? scheme = ReadItemMetadata(el, "Scheme") ?? include;
            if (string.IsNullOrWhiteSpace(scheme))
            {
                continue;
            }

            string? host = ReadItemMetadata(el, "Host");
            string? pathPrefix = ReadItemMetadata(el, "PathPrefix");
            string? path = ReadItemMetadata(el, "Path");
            bool autoVerify = string.Equals(ReadItemMetadata(el, "AutoVerify"), "true", StringComparison.OrdinalIgnoreCase);

            output.Add(new DiscoveredDeepLink(
                Scheme: scheme.Trim(),
                Host: host,
                PathPrefix: pathPrefix,
                Path: path,
                AutoVerify: autoVerify,
                SourceProject: csprojPath));
        }
    }

    private static string? ReadItemMetadata(XElement item, string name)
    {
        string? attr = (string?)item.Attribute(name);
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        XElement? child = item.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
        string? val = child?.Value.Trim();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    private static bool TryLocateProjectFiles(
        string? projectArg,
        string baseDir,
        out string? rootProject,
        out List<string> seedProjects,
        out string? error)
    {
        rootProject = null;
        seedProjects = new List<string>();
        error = null;

        string candidate = string.IsNullOrWhiteSpace(projectArg)
            ? baseDir
            : Path.IsPathRooted(projectArg)
                ? Path.GetFullPath(projectArg)
                : Path.GetFullPath(Path.Combine(baseDir, projectArg));

        if (File.Exists(candidate))
        {
            if (candidate.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                rootProject = candidate;
                seedProjects.Add(candidate);
                AddSplitSiblings(candidate, seedProjects);
                return true;
            }

            if (candidate.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryReadSlnxNonTestProjects(candidate, seedProjects, out error))
                {
                    return false;
                }

                rootProject = seedProjects[0];
                return true;
            }

            error = $"Unsupported project file '{projectArg}'. Expected a .csproj, .slnx, or directory.";
            return false;
        }

        if (Directory.Exists(candidate))
        {
            string[] topCsprojs = Directory.GetFiles(candidate, "*.csproj", SearchOption.TopDirectoryOnly);
            if (topCsprojs.Length == 1)
            {
                rootProject = topCsprojs[0];
                seedProjects.Add(topCsprojs[0]);
                AddSplitSiblings(topCsprojs[0], seedProjects);
                return true;
            }

            string[] topSlnx = Directory.GetFiles(candidate, "*.slnx", SearchOption.TopDirectoryOnly);
            if (topSlnx.Length == 1 && TryReadSlnxNonTestProjects(topSlnx[0], seedProjects, out error))
            {
                rootProject = seedProjects[0];
                return true;
            }

            string[] subCsprojs = Directory.GetFiles(candidate, "*.csproj", SearchOption.AllDirectories)
                .Where(p => !RunProjectResolver.IsIgnoredBuildPath(p, candidate) &&
                            !p.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (subCsprojs.Length > 0)
            {
                rootProject = subCsprojs[0];
                seedProjects.AddRange(subCsprojs);
                return true;
            }

            error = $"No .csproj or .slnx found in '{candidate}'.";
            return false;
        }

        error = $"Project or directory not found: '{projectArg ?? candidate}'.";
        return false;
    }

    private static bool TryReadSlnxNonTestProjects(string slnxPath, List<string> output, out string? error)
    {
        error = null;
        string slnDir = Path.GetDirectoryName(slnxPath) ?? Environment.CurrentDirectory;
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(slnxPath);
            foreach (XElement el in doc.Descendants().Where(static e => e.Name.LocalName == "Project"))
            {
                string? rel = (string?)el.Attribute("Path");
                if (string.IsNullOrWhiteSpace(rel) || !rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string full = Path.GetFullPath(Path.Combine(slnDir, rel.Replace('\\', Path.DirectorySeparatorChar)));
                if (!MacOsBundleBuilder.IsPathWithinBoundary(full, slnDir))
                {
                    error = $"Solution '{slnxPath}' references '{rel}' outside workspace boundary.";
                    return false;
                }

                if (File.Exists(full) && !full.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(full);
                }
            }

            if (output.Count == 0)
            {
                error = $"Solution '{slnxPath}' contains no non-test .csproj entries.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse solution '{slnxPath}': {ex.Message}";
            return false;
        }
    }

    private static void AddSplitSiblings(string csprojPath, List<string> output)
    {
        string fileName = Path.GetFileName(csprojPath);
        string[] suffixes = [".Shared.csproj", ".Desktop.csproj", ".iOS.csproj", ".Android.csproj"];
        string? prefix = null;
        for (int i = 0; i < suffixes.Length; i++)
        {
            if (fileName.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
            {
                prefix = fileName[..^suffixes[i].Length];
                break;
            }
        }

        if (string.IsNullOrEmpty(prefix))
        {
            return;
        }

        string? projDir = Path.GetDirectoryName(csprojPath);
        string? parentDir = projDir is not null ? Directory.GetParent(projDir)?.FullName : null;
        if (parentDir is null || !Directory.Exists(parentDir))
        {
            return;
        }

        for (int i = 0; i < suffixes.Length; i++)
        {
            string siblingName = prefix + suffixes[i];
            string siblingDir = Path.GetFileNameWithoutExtension(siblingName);
            string candidate = Path.Combine(parentDir, siblingDir, siblingName);
            if (File.Exists(candidate) && !output.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                output.Add(candidate);
            }
        }
    }

    private static string? ReadFirstProperty(XDocument doc, string propName)
    {
        XElement? el = doc.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, propName, StringComparison.OrdinalIgnoreCase));
        string? value = el?.Value.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string? TryReadAndroidManifestPackageFromDir(string projDir)
    {
        string[] candidates =
        [
            Path.Combine(projDir, "AndroidManifest.xml"),
            Path.Combine(projDir, "Platforms", "Android", "AndroidManifest.xml"),
            Path.Combine(projDir, "Properties", "AndroidManifest.xml"),
        ];
        for (int i = 0; i < candidates.Length; i++)
        {
            if (!File.Exists(candidates[i]))
            {
                continue;
            }

            try
            {
                XDocument doc = AssetsGenerator.LoadXmlSafe(candidates[i]);
                string? pkg = (string?)doc.Root?.Attribute("package");
                if (!string.IsNullOrWhiteSpace(pkg))
                {
                    return pkg.Trim();
                }
            }
            catch
            {
                // Ignore malformed manifest.
            }
        }

        return null;
    }

    private static string? TryReadIosBundleIdFromDir(string projDir)
    {
        string[] dirs = [projDir, Path.Combine(projDir, "Platforms", "iOS")];
        for (int i = 0; i < dirs.Length; i++)
        {
            if (File.Exists(Path.Combine(dirs[i], "Info.plist")))
            {
                string id = RunTargetAdapters.ResolveIosBundleId(dirs[i], string.Empty);
                if (!string.IsNullOrWhiteSpace(id))
                {
                    return id;
                }
            }
        }

        return null;
    }
}
