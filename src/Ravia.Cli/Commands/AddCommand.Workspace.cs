using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Ravia.Cli.Commands;

internal static partial class AddCommand
{
    internal sealed record AddWorkspace(
        string CoreProjectPath,
        bool IsSplit,
        bool IsTestProject,
        string ApplicationTitle,
        string? AppCsPath,
        string? DesktopProjectPath,
        string? IosProjectPath,
        string? AndroidProjectPath,
        string? WebProjectPath = null,
        string? SolutionPath = null);

    private static bool UsesRaviaRepoRootGate(XElement root)
    {
        foreach (XElement el in root.Descendants())
        {
            string? cond = (string?)el.Attribute("Condition");
            if (cond is not null && cond.Contains("RaviaRepoRoot", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(el.Name.LocalName, "RaviaRepoRoot", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveVersionExpression(XElement root, string csprojPath)
    {
        if (root.Descendants().Any(static e => string.Equals(e.Name.LocalName, "RaviaVersion", StringComparison.OrdinalIgnoreCase)))
        {
            return "$(RaviaVersion)";
        }

        XElement? existingRaviaPkg = root.Descendants()
            .FirstOrDefault(static e =>
                e.Name.LocalName == "PackageReference" &&
                ((string?)e.Attribute("Include") ?? string.Empty).StartsWith("Ravia.", StringComparison.OrdinalIgnoreCase));
        string? existingVersion = (string?)existingRaviaPkg?.Attribute("Version");
        if (!string.IsNullOrWhiteSpace(existingVersion))
        {
            return existingVersion.Trim();
        }

        // Probe Directory.Build.props up the directory tree for <RaviaVersion>.
        string? dir = Path.GetDirectoryName(csprojPath);
        for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(dir); depth++)
        {
            string propsPath = Path.Combine(dir, "Directory.Build.props");
            if (File.Exists(propsPath))
            {
                try
                {
                    XDocument propsDoc = AssetsGenerator.LoadXmlSafe(propsPath);
                    if (propsDoc.Descendants().Any(static e => string.Equals(e.Name.LocalName, "RaviaVersion", StringComparison.OrdinalIgnoreCase)))
                    {
                        return "$(RaviaVersion)";
                    }
                }
                catch
                {
                    // Ignore malformed ancestor props.
                }
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return DefaultFallbackVersion;
    }

    private static string? CombineConditions(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return second;
        }

        if (string.IsNullOrWhiteSpace(second))
        {
            return first;
        }

        string wrappedSecond = second.Contains(" or ", StringComparison.OrdinalIgnoreCase)
            ? $"({second})"
            : second;
        return $"{first} and {wrappedSecond}";
    }

    private static bool HasItem(XElement root, string itemName, string includeValue)
    {
        foreach (XElement el in root.Descendants())
        {
            if (string.Equals(el.Name.LocalName, itemName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(((string?)el.Attribute("Include"))?.Trim(), includeValue, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly HashSet<string> PackagesWithBuildTransitiveTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ravia.Camera.Apple",
        "Ravia.Camera.Android",
        "Ravia.Camera.Web",
        "Ravia.Audio.Apple",
        "Ravia.Audio.Android",
        "Ravia.Audio.Web",
        "Ravia.WebView.Apple",
        "Ravia.Billing.Apple",
        "Ravia.Billing.Android",
        "Ravia.PushNotifications.Apple",
        "Ravia.PushNotifications.Android",
        "Ravia.MapLibre",
        "Ravia.MapLibre.Web",
        "Ravia.Video.Web",
        "Ravia.Web",
        "Ravia.WebGpu",
        "Ravia.Rust",
        "Ravia.Sqlite",
        "Ravia.Testing",
    };

    private static bool PackageHasBuildTransitiveTargets(string packageId) =>
        PackagesWithBuildTransitiveTargets.Contains(packageId);

    private static bool HasImport(XElement root, string projectPath)
    {
        string normalized = projectPath.Replace('\\', '/');
        foreach (XElement el in root.Elements())
        {
            if (string.Equals(el.Name.LocalName, "Import", StringComparison.OrdinalIgnoreCase))
            {
                string existing = ((string?)el.Attribute("Project"))?.Replace('\\', '/') ?? string.Empty;
                if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasProjectReference(XElement root, string packageId)
    {
        string suffix = $"{packageId}.csproj";
        foreach (XElement el in root.Descendants())
        {
            if (string.Equals(el.Name.LocalName, "ProjectReference", StringComparison.OrdinalIgnoreCase))
            {
                string inc = ((string?)el.Attribute("Include"))?.Replace('\\', '/') ?? string.Empty;
                if (inc.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static XElement FindOrCreateItemGroup(
        XElement root,
        XNamespace ns,
        string? condition,
        string preferExistingChild)
    {
        string normalizedCond = NormalizeCondition(condition);
        List<XElement> matchingGroups = root.Elements()
            .Where(e =>
                e.Name.LocalName == "ItemGroup" &&
                string.Equals(NormalizeCondition((string?)e.Attribute("Condition")), normalizedCond, StringComparison.Ordinal))
            .ToList();

        XElement? preferred = matchingGroups.FirstOrDefault(g =>
            g.Elements().Any(c => string.Equals(c.Name.LocalName, preferExistingChild, StringComparison.OrdinalIgnoreCase)));
        if (preferred is not null)
        {
            return preferred;
        }

        if (matchingGroups.Count > 0)
        {
            return matchingGroups[0];
        }

        var group = new XElement(ns + "ItemGroup");
        if (!string.IsNullOrWhiteSpace(condition))
        {
            group.Add(new XAttribute("Condition", condition));
        }

        // Insert before trailing <Import ... /> elements (such as Ravia.App.targets) when present.
        XElement? trailingImport = root.Elements().LastOrDefault(static e => e.Name.LocalName == "Import");
        if (trailingImport is not null && trailingImport == root.Elements().Last())
        {
            trailingImport.AddBeforeSelf(group, new XText("\n\n  "));
        }
        else
        {
            root.Add(new XText("\n  "), group, new XText("\n"));
        }

        return group;
    }

    private static void AppendElementIndented(XElement parent, XElement child)
    {
        if (parent.LastNode is XText trailing && trailing.Value.Contains('\n', StringComparison.Ordinal))
        {
            trailing.AddBeforeSelf(new XText("\n    "), child);
        }
        else
        {
            parent.Add(new XText("\n    "), child, new XText("\n  "));
        }
    }

    private static string NormalizeCondition(string? cond) =>
        string.IsNullOrWhiteSpace(cond) ? string.Empty : Regex.Replace(cond.Trim(), @"\s+", " ");

    private static XDocument LoadXmlPreservingWhitespace(string path)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = false,
        };
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static void SaveXmlPreservingFormatting(XDocument doc, string path)
    {
        var settings = new XmlWriterSettings
        {
            OmitXmlDeclaration = doc.Declaration is null,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
            NewLineHandling = NewLineHandling.None,
        };
        using var writer = XmlWriter.Create(path, settings);
        doc.Save(writer);
    }

    internal static bool TryResolveWorkspace(
        string? projectArg,
        string baseDir,
        out AddWorkspace? workspace,
        out string? error)
    {
        workspace = null;
        error = null;

        string candidate = string.IsNullOrWhiteSpace(projectArg)
            ? baseDir
            : Path.IsPathRooted(projectArg)
                ? Path.GetFullPath(projectArg)
                : Path.GetFullPath(Path.Combine(baseDir, projectArg));

        string? primaryCsproj = null;
        string? solutionPath = null;
        var discovered = new List<string>();

        if (File.Exists(candidate))
        {
            if (candidate.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                primaryCsproj = candidate;
                discovered.Add(candidate);
            }
            else if (candidate.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                solutionPath = candidate;
                if (!TryReadSlnxProjects(candidate, discovered, out error))
                {
                    return false;
                }
            }
            else
            {
                error = $"Unsupported project path '{projectArg}'. Expected a .csproj, .slnx, or directory.";
                return false;
            }
        }
        else if (Directory.Exists(candidate))
        {
            string[] topCsprojs = Directory.GetFiles(candidate, "*.csproj", SearchOption.TopDirectoryOnly);
            if (topCsprojs.Length == 1)
            {
                primaryCsproj = topCsprojs[0];
                discovered.Add(topCsprojs[0]);
            }
            else
            {
                string[] topSlnx = Directory.GetFiles(candidate, "*.slnx", SearchOption.TopDirectoryOnly);
                if (topSlnx.Length == 1 && TryReadSlnxProjects(topSlnx[0], discovered, out error))
                {
                    solutionPath = topSlnx[0];
                }
                else
                {
                    string[] sub = Directory.GetFiles(candidate, "*.csproj", SearchOption.AllDirectories)
                        .Where(p => !RunProjectResolver.IsIgnoredBuildPath(p, candidate))
                        .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    discovered.AddRange(sub);
                }
            }
        }
        else
        {
            error = $"Project or directory not found: '{projectArg ?? candidate}'.";
            return false;
        }

        if (discovered.Count == 0)
        {
            error = $"No .csproj found at '{projectArg ?? candidate}'.";
            return false;
        }

        // Probe sibling split and companion .Web directories when a single project was passed.
        if (discovered.Count == 1)
        {
            DiscoverSplitSiblings(discovered[0], discovered);
            DiscoverCompanionWebSiblings(discovered[0], discovered);
        }

        string? sharedCsproj = discovered.FirstOrDefault(static p => p.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase));
        string? desktopCsproj = discovered.FirstOrDefault(static p => p.EndsWith(".Desktop.csproj", StringComparison.OrdinalIgnoreCase))
            ?? discovered.FirstOrDefault(static p => p.EndsWith(".MacOS.csproj", StringComparison.OrdinalIgnoreCase))
            ?? discovered.FirstOrDefault(static p => p.EndsWith(".Windows.csproj", StringComparison.OrdinalIgnoreCase))
            ?? discovered.FirstOrDefault(static p => p.EndsWith(".Linux.csproj", StringComparison.OrdinalIgnoreCase));
        string? iosCsproj = discovered.FirstOrDefault(static p => p.EndsWith(".iOS.csproj", StringComparison.OrdinalIgnoreCase));
        string? androidCsproj = discovered.FirstOrDefault(static p => p.EndsWith(".Android.csproj", StringComparison.OrdinalIgnoreCase));
        string? webCsproj = discovered.FirstOrDefault(static p => p.EndsWith(".Web.csproj", StringComparison.OrdinalIgnoreCase))
            ?? discovered.FirstOrDefault(IsWebAssemblyProjectFile);

        bool isSplit = sharedCsproj is not null && (desktopCsproj is not null || iosCsproj is not null || androidCsproj is not null || webCsproj is not null);
        string coreCsproj;
        if (isSplit)
        {
            coreCsproj = sharedCsproj!;
        }
        else if (primaryCsproj is not null && !IsWebProjectPath(primaryCsproj, webCsproj))
        {
            coreCsproj = primaryCsproj;
        }
        else
        {
            coreCsproj = discovered.FirstOrDefault(p =>
                    !p.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase) &&
                    !IsWebProjectPath(p, webCsproj))
                ?? primaryCsproj
                ?? discovered[0];
        }

        solutionPath ??= FindParentSolutionPath(coreCsproj);

        XDocument coreDoc = AssetsGenerator.LoadXmlSafe(coreCsproj);
        bool isTest = coreCsproj.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase) ||
            coreDoc.Descendants().Any(static e =>
                e.Name.LocalName == "IsTestProject" &&
                string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));

        string appTitle = ReadProperty(coreDoc, "ApplicationTitle")
            ?? (iosCsproj is not null ? ReadProperty(AssetsGenerator.LoadXmlSafe(iosCsproj), "ApplicationTitle") : null)
            ?? Path.GetFileNameWithoutExtension(coreCsproj).Replace(".Shared", string.Empty, StringComparison.OrdinalIgnoreCase);

        string coreDir = Path.GetDirectoryName(coreCsproj) ?? baseDir;
        string appCsPath = Path.Combine(coreDir, "App.cs");

        workspace = new AddWorkspace(
            CoreProjectPath: coreCsproj,
            IsSplit: isSplit,
            IsTestProject: isTest,
            ApplicationTitle: appTitle,
            AppCsPath: File.Exists(appCsPath) ? appCsPath : null,
            DesktopProjectPath: desktopCsproj,
            IosProjectPath: iosCsproj,
            AndroidProjectPath: androidCsproj,
            WebProjectPath: webCsproj,
            SolutionPath: solutionPath);
        return true;
    }

    private static bool TryReadSlnxProjects(string slnxPath, List<string> output, out string? error)
    {
        error = null;
        string slnDir = Path.GetDirectoryName(slnxPath) ?? Environment.CurrentDirectory;
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(slnxPath);
            foreach (XElement proj in doc.Descendants().Where(static e => e.Name.LocalName == "Project"))
            {
                string? rel = (string?)proj.Attribute("Path");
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

                if (File.Exists(full))
                {
                    output.Add(full);
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse solution '{slnxPath}': {ex.Message}";
            return false;
        }
    }

    private static void DiscoverSplitSiblings(string csprojPath, List<string> discovered)
    {
        string fileName = Path.GetFileName(csprojPath);
        string[] splitSuffixes = [".Shared.csproj", ".Desktop.csproj", ".MacOS.csproj", ".Windows.csproj", ".Linux.csproj", ".iOS.csproj", ".Android.csproj", ".Web.csproj"];
        string? prefix = null;
        for (int i = 0; i < splitSuffixes.Length; i++)
        {
            if (fileName.EndsWith(splitSuffixes[i], StringComparison.OrdinalIgnoreCase))
            {
                prefix = fileName[..^splitSuffixes[i].Length];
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

        for (int i = 0; i < splitSuffixes.Length; i++)
        {
            string siblingName = prefix + splitSuffixes[i];
            string siblingDirName = Path.GetFileNameWithoutExtension(siblingName);
            string candidate = Path.Combine(parentDir, siblingDirName, siblingName);
            if (File.Exists(candidate) && !discovered.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                discovered.Add(candidate);
            }
        }
    }

    private static void DiscoverCompanionWebSiblings(string csprojPath, List<string> discovered)
    {
        string? projDir = Path.GetDirectoryName(csprojPath);
        string? parentDir = projDir is not null ? Directory.GetParent(projDir)?.FullName : null;
        if (parentDir is null || !Directory.Exists(parentDir))
        {
            return;
        }

        string stem = Path.GetFileNameWithoutExtension(csprojPath);
        if (stem.EndsWith(".Web", StringComparison.OrdinalIgnoreCase))
        {
            string mainStem = stem[..^".Web".Length];
            string siblingMain = Path.Combine(parentDir, mainStem, mainStem + ".csproj");
            if (File.Exists(siblingMain) && !discovered.Contains(siblingMain, StringComparer.OrdinalIgnoreCase))
            {
                discovered.Add(siblingMain);
            }
        }
        else if (!stem.EndsWith(".Shared", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".Desktop", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".MacOS", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".Windows", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".Linux", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".iOS", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".Android", StringComparison.OrdinalIgnoreCase) &&
                 !stem.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
        {
            string webStem = stem + ".Web";
            string siblingWeb = Path.Combine(parentDir, webStem, webStem + ".csproj");
            if (File.Exists(siblingWeb) && !discovered.Contains(siblingWeb, StringComparer.OrdinalIgnoreCase))
            {
                discovered.Add(siblingWeb);
            }
        }
    }

    private static bool IsWebProjectPath(string csprojPath, string? knownWebCsproj) =>
        csprojPath.EndsWith(".Web.csproj", StringComparison.OrdinalIgnoreCase) ||
        (knownWebCsproj is not null && string.Equals(csprojPath, knownWebCsproj, StringComparison.OrdinalIgnoreCase)) ||
        IsWebAssemblyProjectFile(csprojPath);

    private static bool IsWebAssemblyProjectFile(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            string sdk = ((string?)doc.Root?.Attribute("Sdk") ?? string.Empty).Trim();
            if (sdk.Contains("Microsoft.NET.Sdk.WebAssembly", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string? rid = ReadProperty(doc, "RuntimeIdentifier");
            return string.Equals(rid, "browser-wasm", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? FindParentSolutionPath(string csprojPath)
    {
        string? projDir = Path.GetDirectoryName(csprojPath);
        string? parentDir = projDir is not null ? Directory.GetParent(projDir)?.FullName : null;
        if (parentDir is null || !Directory.Exists(parentDir))
        {
            return null;
        }

        string[] slnxs = Directory.GetFiles(parentDir, "*.slnx", SearchOption.TopDirectoryOnly);
        return slnxs.Length == 1 ? slnxs[0] : null;
    }

    private static bool IsNonAppleDesktopHead(string csprojPath)
    {
        if (csprojPath.EndsWith(".Windows.csproj", StringComparison.OrdinalIgnoreCase) ||
            csprojPath.EndsWith(".Linux.csproj", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            string? host = ReadProperty(doc, "RaviaDesktopHost");
            return string.Equals(host, "Windows", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "Linux", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadProperty(XDocument doc, string propertyName)
    {
        XElement? el = doc.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, propertyName, StringComparison.OrdinalIgnoreCase));
        string? val = el?.Value.Trim();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    internal static string ReadRootNamespace(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            string? explicitRoot = ReadProperty(doc, "RootNamespace");
            if (!string.IsNullOrWhiteSpace(explicitRoot) &&
                !explicitRoot.Contains("$(", StringComparison.Ordinal))
            {
                return explicitRoot;
            }
        }
        catch
        {
            // Fall back to sanitized project filename below.
        }

        string stem = Path.GetFileNameWithoutExtension(csprojPath);
        string sanitized = Regex.Replace(stem, @"[^a-zA-Z0-9_.]", "_");
        sanitized = Regex.Replace(sanitized, @"(^|\.)([0-9])", "$1_$2");

        return string.IsNullOrWhiteSpace(sanitized) ? "RaviaApp" : sanitized;
    }
}
