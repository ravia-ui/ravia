using System.Xml;
using System.Xml.Linq;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

public static partial class RaviaPluginWorkspaceDiscovery
{
    private static RaviaPluginWorkspaceProject AnalyzeProject(
        string projPath,
        XDocument doc,
        string generatedPropsPath)
    {
        XElement? root = doc.Root;
        string sdkAttr = root?.Attribute("Sdk")?.Value ?? string.Empty;
        List<string> tfms = CollectConcreteTokens(doc, "TargetFramework", "TargetFrameworks");
        List<string> rids = CollectConcreteTokens(doc, "RuntimeIdentifier", "RuntimeIdentifiers");
        List<string> pluginTargets = CollectConcreteTokens(doc, "RaviaPluginTargets");

        string? declaredRole = GetFirstConcreteProperty(doc, "RaviaAppRole");
        string? outputType = GetFirstConcreteProperty(doc, "OutputType");
        string? androidApp = GetFirstConcreteProperty(doc, "AndroidApplication");
        string? wasmProp = GetFirstConcreteProperty(doc, "UsingMicrosoftNETSdkWebAssembly");
        string? desktopHost = GetFirstConcreteProperty(doc, "RaviaDesktopHost");

        bool hasUnconditionalBrowserOnlyRid = HasUnconditionalBrowserOnlyRid(doc, rids);
        bool isDedicatedWebAssembly =
            sdkAttr.Contains("Microsoft.NET.Sdk.WebAssembly", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(wasmProp, "true", StringComparison.OrdinalIgnoreCase) ||
            (hasUnconditionalBrowserOnlyRid && string.IsNullOrWhiteSpace(desktopHost));

        bool hasBrowserTarget =
            isDedicatedWebAssembly ||
            tfms.Any(static t => t.Contains("-browser", StringComparison.OrdinalIgnoreCase)) ||
            rids.Any(static r => string.Equals(r, "browser-wasm", StringComparison.OrdinalIgnoreCase));

        string role;
        if (string.Equals(declaredRole, "App", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(declaredRole, "Library", StringComparison.OrdinalIgnoreCase))
        {
            role = string.Equals(declaredRole, "App", StringComparison.OrdinalIgnoreCase) ? "App" : "Library";
        }
        else if (hasBrowserTarget ||
                 string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(androidApp, "true", StringComparison.OrdinalIgnoreCase) ||
                 !string.IsNullOrWhiteSpace(desktopHost) ||
                 tfms.Any(static t => t.Contains("-ios", StringComparison.OrdinalIgnoreCase) ||
                                      t.Contains("-android", StringComparison.OrdinalIgnoreCase)))
        {
            role = "App";
        }
        else
        {
            role = "Library";
        }

        string projDir = Path.GetDirectoryName(projPath) ?? Environment.CurrentDirectory;
        string expectedRelPath = Path.GetRelativePath(projDir, generatedPropsPath).Replace('\\', '/');
        bool importsProps = HasExactImportTarget(doc, projDir, generatedPropsPath);

        var targets = new List<RaviaPluginDeclaredTarget>();
        if (string.Equals(role, "App", StringComparison.Ordinal))
        {
            DeriveDeterministicTargets(projPath, tfms, rids, pluginTargets, desktopHost, isDedicatedWebAssembly, hasBrowserTarget, targets);
        }

        var explicitRefs = new List<RaviaPluginExistingPackageRef>();
        foreach (XElement pr in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "PackageReference", StringComparison.OrdinalIgnoreCase)))
        {
            string? inc = pr.Attribute("Include")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(inc))
            {
                continue;
            }

            string? ver = pr.Attribute("Version")?.Value?.Trim()
                ?? pr.Elements().FirstOrDefault(static e => string.Equals(e.Name.LocalName, "Version", StringComparison.OrdinalIgnoreCase))?.Value.Trim();
            explicitRefs.Add(new RaviaPluginExistingPackageRef(inc, ver, projPath, IsCentralVersion: false));
        }

        return new RaviaPluginWorkspaceProject(
            projPath,
            role,
            isDedicatedWebAssembly,
            desktopHost,
            importsProps,
            expectedRelPath,
            targets,
            explicitRefs);
    }

    private static void DeriveDeterministicTargets(
        string projPath,
        List<string> tfms,
        List<string> rids,
        List<string> pluginTargets,
        string? desktopHost,
        bool isDedicatedWebAssembly,
        bool hasBrowserTarget,
        List<RaviaPluginDeclaredTarget> targets)
    {
        var added = new HashSet<(string Os, string Rid)>(ComparerTuple.Instance);
        void AddTarget(string os, string rid)
        {
            string normOs = os.Trim().ToLowerInvariant();
            string normRid = rid.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(normOs) && !string.IsNullOrEmpty(normRid) && added.Add((normOs, normRid)))
            {
                targets.Add(new RaviaPluginDeclaredTarget(normOs, normRid, projPath));
            }
        }

        if (hasBrowserTarget)
        {
            AddTarget("web", "browser-wasm");
        }

        bool hasIosTfm = false;
        bool hasAndroidTfm = false;
        bool hasDesktopTfm = false;
        bool hasBrowserTfm = false;

        for (int i = 0; i < tfms.Count; i++)
        {
            string tfm = tfms[i].ToLowerInvariant();
            if (tfm.Contains("-ios", StringComparison.Ordinal))
            {
                hasIosTfm = true;
            }
            else if (tfm.Contains("-android", StringComparison.Ordinal))
            {
                hasAndroidTfm = true;
            }
            else if (tfm.Contains("-browser", StringComparison.Ordinal))
            {
                hasBrowserTfm = true;
            }
            else if (tfm.StartsWith("net", StringComparison.Ordinal))
            {
                hasDesktopTfm = true;
            }
        }

        if (hasBrowserTfm)
        {
            AddTarget("web", "browser-wasm");
        }

        if (hasIosTfm)
        {
            List<string> iosRids = rids.Where(static r => r.StartsWith("ios-", StringComparison.OrdinalIgnoreCase) ||
                                                          r.StartsWith("iossimulator-", StringComparison.OrdinalIgnoreCase)).ToList();
            if (iosRids.Count > 0)
            {
                foreach (string rid in iosRids)
                {
                    AddTarget("ios", rid);
                }
            }
            else
            {
                // Never infer iossimulator-arm64 from ios-arm64.
                AddTarget("ios", "ios-arm64");
            }
        }

        if (hasAndroidTfm)
        {
            List<string> androidRids = rids.Where(static r => r.StartsWith("android-", StringComparison.OrdinalIgnoreCase)).ToList();
            if (androidRids.Count > 0)
            {
                foreach (string rid in androidRids)
                {
                    AddTarget("android", rid);
                }
            }
            else
            {
                AddTarget("android", "android-arm64");
            }
        }

        if (hasDesktopTfm && !isDedicatedWebAssembly)
        {
            List<string> desktopRids = rids.Where(static r =>
                r.StartsWith("osx-", StringComparison.OrdinalIgnoreCase) ||
                r.StartsWith("win-", StringComparison.OrdinalIgnoreCase) ||
                r.StartsWith("linux-", StringComparison.OrdinalIgnoreCase)).ToList();

            if (desktopRids.Count > 0)
            {
                foreach (string rid in desktopRids)
                {
                    string? os = MapRidToOs(rid);
                    if (os is not null)
                    {
                        AddTarget(os, rid);
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(desktopHost))
            {
                switch (desktopHost.Trim().ToLowerInvariant())
                {
                    case "macos":
                        AddTarget("macos", "osx-arm64");
                        break;
                    case "windows":
                        AddTarget("windows", "win-arm64");
                        AddTarget("windows", "win-x64");
                        break;
                    case "linux":
                        AddTarget("linux", "linux-arm64");
                        AddTarget("linux", "linux-x64");
                        break;
                    case "none":
                        break;
                    default:
                        AddCanonicalDesktopRids(AddTarget);
                        break;
                }
            }
            else if (pluginTargets.Count > 0)
            {
                foreach (string entry in pluginTargets)
                {
                    if (TryParseTargetSpec(entry, out string os, out string rid))
                    {
                        AddTarget(os, rid);
                    }
                }
            }
            else
            {
                AddCanonicalDesktopRids(AddTarget);
            }
        }
    }

    private static void AddCanonicalDesktopRids(Action<string, string> addTarget)
    {
        for (int i = 0; i < DesktopTargetResolver.SupportedDesktopRids.Length; i++)
        {
            string rid = DesktopTargetResolver.SupportedDesktopRids[i];
            string? os = MapRidToOs(rid);
            if (os is not null)
            {
                addTarget(os, rid);
            }
        }
    }

    internal static string? MapRidToOs(string rid)
    {
        if (string.IsNullOrWhiteSpace(rid))
        {
            return null;
        }

        string lower = rid.Trim().ToLowerInvariant();
        if (lower.StartsWith("osx-", StringComparison.Ordinal))
        {
            return "macos";
        }

        if (lower.StartsWith("win-", StringComparison.Ordinal))
        {
            return "windows";
        }

        if (lower.StartsWith("linux-", StringComparison.Ordinal))
        {
            return "linux";
        }

        if (lower.StartsWith("ios-", StringComparison.Ordinal) ||
            lower.StartsWith("iossimulator-", StringComparison.Ordinal))
        {
            return "ios";
        }

        if (lower.StartsWith("android-", StringComparison.Ordinal))
        {
            return "android";
        }

        if (string.Equals(lower, "browser-wasm", StringComparison.Ordinal))
        {
            return "web";
        }

        return null;
    }

    private static bool TryParseTargetSpec(string raw, out string os, out string rid)
    {
        os = string.Empty;
        rid = string.Empty;
        string trimmed = raw.Trim().ToLowerInvariant();
        int slash = trimmed.IndexOf('/');
        if (slash > 0 && slash < trimmed.Length - 1)
        {
            os = trimmed[..slash];
            rid = trimmed[(slash + 1)..];
            return true;
        }

        string? mappedOs = MapRidToOs(trimmed);
        if (mappedOs is not null)
        {
            os = mappedOs;
            rid = trimmed;
            return true;
        }

        return false;
    }

    private static string ResolveFrameworkVersion(
        List<string> projectPaths,
        Dictionary<string, XDocument> loadedDocs,
        List<string> dirBuildPropsPaths,
        List<RaviaPluginExistingPackageRef> allExplicitRefs)
    {
        // 1. Concrete <RaviaVersion> in any workspace .csproj or Directory.Build.props.
        foreach (string projPath in projectPaths)
        {
            string? val = GetFirstConcreteProperty(loadedDocs[projPath], "RaviaVersion");
            if (RaviaSemVer.TryParseNuGetExactOrVersion(val, out RaviaSemVer parsed))
            {
                return parsed.ToString();
            }
        }

        foreach (string propsPath in dirBuildPropsPaths)
        {
            try
            {
                XDocument doc = AssetsGenerator.LoadXmlSafe(propsPath);
                string? val = GetFirstConcreteProperty(doc, "RaviaVersion");
                if (RaviaSemVer.TryParseNuGetExactOrVersion(val, out RaviaSemVer parsed))
                {
                    return parsed.ToString();
                }
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                // Ignore and continue chain.
            }
        }

        // 2. Concrete literal Version on Ravia.App or Ravia <PackageReference> or <PackageVersion>.
        foreach (RaviaPluginExistingPackageRef pkgRef in allExplicitRefs)
        {
            if ((string.Equals(pkgRef.PackageId, "Ravia.App", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(pkgRef.PackageId, "Ravia", StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(pkgRef.Version) &&
                !pkgRef.Version.Contains("$(", StringComparison.Ordinal) &&
                RaviaSemVer.TryParseNuGetExactOrVersion(pkgRef.Version, out RaviaSemVer parsed))
            {
                return parsed.ToString();
            }
        }

        // 3. Embedded CLI fallback constant.
        return AddCommand.DefaultFallbackVersion;
    }

    private static List<string> FindScopedAncestorFiles(List<string> projectPaths, string workspaceRoot, string fileName)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string fullRoot = Path.GetFullPath(workspaceRoot);

        void ProbeDir(string startDir)
        {
            string? current = Path.GetFullPath(startDir);
            while (!string.IsNullOrEmpty(current) && MacOsBundleBuilder.IsPathWithinBoundary(current, fullRoot))
            {
                string candidate = Path.Combine(current, fileName);
                if (File.Exists(candidate) && seen.Add(candidate))
                {
                    found.Add(candidate);
                }

                if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = Directory.GetParent(current)?.FullName;
            }
        }

        foreach (string projPath in projectPaths)
        {
            string? dir = Path.GetDirectoryName(projPath);
            if (!string.IsNullOrEmpty(dir))
            {
                ProbeDir(dir);
            }
        }

        ProbeDir(fullRoot);
        return found;
    }

    private static (bool CpmEnabled, string? NearestDirectoryPackagesProps) ResolveProjectCpmScope(
        string projPath,
        XDocument projDoc,
        string workspaceRoot)
    {
        string projDir = Path.GetDirectoryName(projPath) ?? workspaceRoot;
        string fullRoot = Path.GetFullPath(workspaceRoot);

        string? nearestDirPkg = FindNearestScopedAncestorFile(projDir, fullRoot, "Directory.Packages.props");
        bool? projSetting = TryGetManagePackageVersionsCentrallySetting(projDoc);
        if (projSetting.HasValue)
        {
            return (projSetting.Value, nearestDirPkg);
        }

        if (!string.IsNullOrEmpty(nearestDirPkg))
        {
            bool? dirPkgSetting = TryGetManagePackageVersionsCentrallySettingFromFile(nearestDirPkg);
            if (dirPkgSetting.HasValue)
            {
                return (dirPkgSetting.Value, nearestDirPkg);
            }
        }

        string? current = Path.GetFullPath(projDir);
        while (!string.IsNullOrEmpty(current) && MacOsBundleBuilder.IsPathWithinBoundary(current, fullRoot))
        {
            string buildProps = Path.Combine(current, "Directory.Build.props");
            if (File.Exists(buildProps))
            {
                bool? buildPropsSetting = TryGetManagePackageVersionsCentrallySettingFromFile(buildProps);
                if (buildPropsSetting.HasValue)
                {
                    return (buildPropsSetting.Value, nearestDirPkg);
                }
            }

            if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Directory.GetParent(current)?.FullName;
        }

        return (false, nearestDirPkg);
    }

    private static string? FindNearestScopedAncestorFile(string startDir, string fullRoot, string fileName)
    {
        string? current = Path.GetFullPath(startDir);
        while (!string.IsNullOrEmpty(current) && MacOsBundleBuilder.IsPathWithinBoundary(current, fullRoot))
        {
            string candidate = Path.Combine(current, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Directory.GetParent(current)?.FullName;
        }

        return null;
    }

    private static bool? TryGetManagePackageVersionsCentrallySettingFromFile(string xmlFilePath)
    {
        if (string.IsNullOrEmpty(xmlFilePath) || !File.Exists(xmlFilePath))
        {
            return null;
        }

        try
        {
            return TryGetManagePackageVersionsCentrallySetting(AssetsGenerator.LoadXmlSafe(xmlFilePath));
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool? TryGetManagePackageVersionsCentrallySetting(XDocument doc)
    {
        bool? result = null;
        foreach (XElement el in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "ManagePackageVersionsCentrally", StringComparison.OrdinalIgnoreCase)))
        {
            string trimmed = el.Value.Trim();
            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
            }
            else if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
            }
        }

        return result;
    }

    private static void CollectCentralPackageVersions(string dirPackagesPropsPath, List<RaviaPluginExistingPackageRef> target)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(dirPackagesPropsPath);
            foreach (XElement pv in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "PackageVersion", StringComparison.OrdinalIgnoreCase)))
            {
                string? inc = pv.Attribute("Include")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(inc))
                {
                    continue;
                }

                string? ver = pv.Attribute("Version")?.Value?.Trim()
                    ?? pv.Elements().FirstOrDefault(static e => string.Equals(e.Name.LocalName, "Version", StringComparison.OrdinalIgnoreCase))?.Value.Trim();
                target.Add(new RaviaPluginExistingPackageRef(inc, ver, dirPackagesPropsPath, IsCentralVersion: true));
            }
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            // Ignore malformed file here; surfaced during MSBuild/transaction validation.
        }
    }

    private static List<string> CollectConcreteTokens(XDocument doc, params string[] elementNames)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement el in doc.Descendants())
        {
            bool match = false;
            for (int i = 0; i < elementNames.Length; i++)
            {
                if (string.Equals(el.Name.LocalName, elementNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    match = true;
                    break;
                }
            }

            if (!match)
            {
                continue;
            }

            string[] tokens = el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int t = 0; t < tokens.Length; t++)
            {
                string tok = tokens[t];
                if (!tok.Contains("$(", StringComparison.Ordinal) && seen.Add(tok))
                {
                    result.Add(tok);
                }
            }
        }

        return result;
    }

    private static string? GetFirstConcreteProperty(XDocument doc, string propertyName)
    {
        foreach (XElement el in doc.Descendants())
        {
            if (!string.Equals(el.Name.LocalName, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string val = el.Value.Trim();
            if (!string.IsNullOrEmpty(val) && !val.Contains("$(", StringComparison.Ordinal))
            {
                return val;
            }
        }

        return null;
    }

    internal static bool HasExactImportTarget(XDocument doc, string baseDirectory, string expectedTargetFullPath)
    {
        if (doc.Root is null)
        {
            return false;
        }

        string expectedFull = Path.GetFullPath(expectedTargetFullPath);
        foreach (XElement imp in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "Import", StringComparison.OrdinalIgnoreCase)))
        {
            // Only accept direct children of <Project> or direct children of an unconditionally enabled top-level <ImportGroup>.
            XElement? parent = imp.Parent;
            if (parent is null)
            {
                continue;
            }

            if (!ReferenceEquals(parent, doc.Root))
            {
                bool isValidTopLevelImportGroup =
                    string.Equals(parent.Name.LocalName, "ImportGroup", StringComparison.OrdinalIgnoreCase) &&
                    ReferenceEquals(parent.Parent, doc.Root) &&
                    IsUnconditionallyEnabledCondition(parent.Attribute("Condition")?.Value);
                if (!isValidTopLevelImportGroup)
                {
                    continue;
                }
            }

            string? project = imp.Attribute("Project")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(project) || project.Contains("$(", StringComparison.Ordinal))
            {
                continue;
            }

            if (!IsEffectiveGeneratedImportCondition(imp.Attribute("Condition")?.Value, project))
            {
                continue;
            }

            string normalized = project.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            try
            {
                string resolved = Path.GetFullPath(Path.Combine(baseDirectory, normalized));
                if (string.Equals(resolved, expectedFull, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Ignore malformed paths.
            }
        }

        return false;
    }

    private static bool IsUnconditionallyEnabledCondition(string? condition) =>
        string.IsNullOrWhiteSpace(condition) ||
        string.Equals(condition.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static bool HasUnconditionalBrowserOnlyRid(XDocument doc, List<string> allRids)
    {
        if (allRids.Count == 0 || !allRids.All(static r => string.Equals(r, "browser-wasm", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        bool foundUnconditional = false;
        foreach (XElement el in doc.Descendants())
        {
            if (!string.Equals(el.Name.LocalName, "RuntimeIdentifier", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(el.Name.LocalName, "RuntimeIdentifiers", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] tokens = el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!tokens.Any(static t => string.Equals(t, "browser-wasm", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            bool isConditional = !IsUnconditionallyEnabledCondition(el.Attribute("Condition")?.Value);
            XElement? parent = el.Parent;
            while (!isConditional && parent is not null && !ReferenceEquals(parent, doc.Root))
            {
                if (string.Equals(parent.Name.LocalName, "When", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(parent.Name.LocalName, "Otherwise", StringComparison.OrdinalIgnoreCase) ||
                    !IsUnconditionallyEnabledCondition(parent.Attribute("Condition")?.Value))
                {
                    isConditional = true;
                    break;
                }

                parent = parent.Parent;
            }

            if (!isConditional)
            {
                foundUnconditional = true;
                break;
            }
        }

        return foundUnconditional;
    }

    private static bool IsEffectiveGeneratedImportCondition(string? condition, string projectAttr)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return true;
        }

        string trimmed = condition.Trim();
        if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.StartsWith("Exists(", StringComparison.OrdinalIgnoreCase) &&
            trimmed.EndsWith(")", StringComparison.Ordinal))
        {
            string inner = trimmed[7..^1].Trim();
            if ((inner.Length >= 2 && inner[0] == '\'' && inner[^1] == '\'') ||
                (inner.Length >= 2 && inner[0] == '"' && inner[^1] == '"'))
            {
                inner = inner[1..^1].Trim();
            }

            string normProject = projectAttr.Replace('\\', '/');
            string normInner = inner.Replace('\\', '/');
            return string.Equals(normInner, normProject, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool ImportsParentGeneratedProps(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            foreach (XElement imp in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "Import", StringComparison.OrdinalIgnoreCase)))
            {
                string? project = imp.Attribute("Project")?.Value?.Trim();
                if (!string.IsNullOrEmpty(project) &&
                    project.Replace('\\', '/').StartsWith("../", StringComparison.Ordinal) &&
                    project.Replace('\\', '/').EndsWith("ravia.plugins.generated.props", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }

    private static bool IsTestProject(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            string? val = GetFirstConcreteProperty(doc, "IsTestProject");
            return string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class ComparerTuple : IEqualityComparer<(string Os, string Rid)>
    {
        public static ComparerTuple Instance { get; } = new();

        public bool Equals((string Os, string Rid) x, (string Os, string Rid) y) =>
            string.Equals(x.Os, y.Os, StringComparison.Ordinal) &&
            string.Equals(x.Rid, y.Rid, StringComparison.Ordinal);

        public int GetHashCode((string Os, string Rid) obj) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.Os),
                StringComparer.Ordinal.GetHashCode(obj.Rid));
    }
}
