using System.Xml.Linq;
using Ravia.Cli.Cng;

namespace Ravia.Cli.Commands;

internal static partial class PackageMacOsCommand
{
    private static bool TryResolveProjectMetadata(
        string? projectArg,
        string? publishDir,
        out ResolvedProjectMeta meta,
        out string? error)
    {
        meta = ResolvedProjectMeta.Empty;
        error = null;

        string? targetPath = null;
        if (!string.IsNullOrWhiteSpace(projectArg))
        {
            string full = Path.GetFullPath(projectArg);
            if (File.Exists(full))
            {
                targetPath = full;
            }
            else if (Directory.Exists(full))
            {
                string[] csprojs = Directory.GetFiles(full, "*.csproj", SearchOption.TopDirectoryOnly);
                string[] slnxs = Directory.GetFiles(full, "*.slnx", SearchOption.TopDirectoryOnly);
                if (csprojs.Length == 1) targetPath = csprojs[0];
                else if (slnxs.Length == 1) targetPath = slnxs[0];
                else
                {
                    error = $"Directory '{projectArg}' does not contain a single .csproj or .slnx file.";
                    return false;
                }
            }
            else
            {
                error = $"Project or solution path not found: '{projectArg}'.";
                return false;
            }
        }
        else if (string.IsNullOrWhiteSpace(publishDir))
        {
            string cwd = Environment.CurrentDirectory;
            string[] csprojs = Directory.GetFiles(cwd, "*.csproj", SearchOption.TopDirectoryOnly);
            string[] slnxs = Directory.GetFiles(cwd, "*.slnx", SearchOption.TopDirectoryOnly);
            if (csprojs.Length == 1) targetPath = csprojs[0];
            else if (slnxs.Length == 1) targetPath = slnxs[0];
            else
            {
                error = "Specify --project <path.csproj|path.slnx> or --publish-dir <dir>.";
                return false;
            }
        }
        else
        {
            return true;
        }

        List<string> candidateCsprojs;
        if (targetPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            string slnDir = Path.GetDirectoryName(targetPath) ?? Environment.CurrentDirectory;
            XDocument slnDoc;
            try
            {
                slnDoc = AssetsGenerator.LoadXmlSafe(targetPath);
            }
            catch (Exception ex)
            {
                error = $"Failed to parse solution '{targetPath}': {ex.Message}";
                return false;
            }

            candidateCsprojs = new List<string>();
            foreach (XElement pEl in slnDoc.Descendants().Where(static e => e.Name.LocalName == "Project"))
            {
                string? rel = (string?)pEl.Attribute("Path");
                if (string.IsNullOrWhiteSpace(rel) || !rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string full = Path.GetFullPath(Path.Combine(slnDir, rel.Replace('\\', Path.DirectorySeparatorChar)));
                if (!MacOsBundleBuilder.IsPathWithinBoundary(full, slnDir))
                {
                    error = $"Solution '{targetPath}' references project '{rel}' outside workspace boundary.";
                    return false;
                }

                if (File.Exists(full) && !IsTestProject(full))
                {
                    candidateCsprojs.Add(full);
                }
            }

            if (candidateCsprojs.Count == 0)
            {
                error = $"No non-test .csproj entries found in '{targetPath}'.";
                return false;
            }
        }
        else if (targetPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            candidateCsprojs = DiscoverSiblingSplitProjects(targetPath);
        }
        else
        {
            error = $"Unsupported project file '{targetPath}' (expected .csproj or .slnx).";
            return false;
        }

        var parsedList = new List<ParsedProjectFile>(candidateCsprojs.Count);
        for (int i = 0; i < candidateCsprojs.Count; i++)
        {
            if (!TryParseProjectFile(candidateCsprojs[i], out ParsedProjectFile? parsed, out error))
            {
                return false;
            }

            parsedList.Add(parsed!);
        }

        ParsedProjectFile? desktop = parsedList.FirstOrDefault(static p =>
            p.HasDesktopTfm && !p.IsSharedLibrary && p.Path.EndsWith(".Desktop.csproj", StringComparison.OrdinalIgnoreCase))
            ?? parsedList.FirstOrDefault(static p =>
                p.HasDesktopTfm && !p.IsSharedLibrary && string.Equals(p.OutputType, "Exe", StringComparison.OrdinalIgnoreCase))
            ?? parsedList.FirstOrDefault(static p => p.HasDesktopTfm && !p.IsSharedLibrary)
            ?? parsedList[0];

        ParsedProjectFile? shared = parsedList.FirstOrDefault(p =>
            !string.Equals(p.Path, desktop.Path, StringComparison.OrdinalIgnoreCase) && p.IsSharedLibrary);

        string? desktopDir = Path.GetDirectoryName(desktop.Path);
        string? sharedDir = shared is not null ? Path.GetDirectoryName(shared.Path) : null;

        var mergedSchemes = new List<string>(desktop.UrlSchemes);
        var mergedUsages = new Dictionary<string, string>(StringComparer.Ordinal);
        var mergedFrameworks = new List<string>(desktop.Frameworks);

        // Precedence: shared <RaviaPermission> < desktop <RaviaPermission> < shared <RaviaUsageDescription> < desktop <RaviaUsageDescription>.
        if (shared is not null)
        {
            foreach (KeyValuePair<string, string> kv in shared.PermissionUsageDescriptions)
            {
                mergedUsages[kv.Key] = kv.Value;
            }
        }

        foreach (KeyValuePair<string, string> kv in desktop.PermissionUsageDescriptions)
        {
            mergedUsages[kv.Key] = kv.Value;
        }

        if (shared is not null)
        {
            foreach (string s in shared.UrlSchemes)
            {
                if (!mergedSchemes.Contains(s, StringComparer.OrdinalIgnoreCase)) mergedSchemes.Add(s);
            }

            foreach (KeyValuePair<string, string> kv in shared.UsageDescriptions)
            {
                mergedUsages[kv.Key] = kv.Value;
            }

            foreach (string fw in shared.Frameworks)
            {
                if (!mergedFrameworks.Contains(fw, StringComparer.OrdinalIgnoreCase)) mergedFrameworks.Add(fw);
            }
        }

        foreach (KeyValuePair<string, string> kv in desktop.UsageDescriptions)
        {
            mergedUsages[kv.Key] = kv.Value;
        }

        meta = new ResolvedProjectMeta(
            DesktopCsprojPath: desktop.Path,
            DesktopProjectDir: desktopDir,
            SharedProjectDir: sharedDir,
            PublishTargetFramework: desktop.DesktopTfm,
            ApplicationTitle: FirstNonEmpty(desktop.ApplicationTitle, shared?.ApplicationTitle),
            ApplicationId: FirstNonEmpty(desktop.ApplicationId, shared?.ApplicationId),
            ApplicationDisplayVersion: FirstNonEmpty(desktop.ApplicationDisplayVersion, shared?.ApplicationDisplayVersion),
            ApplicationVersion: FirstNonEmpty(desktop.ApplicationVersion, shared?.ApplicationVersion),
            Version: FirstNonEmpty(desktop.Version, shared?.Version),
            AssemblyName: desktop.AssemblyName,
            IconPath: FirstNonEmpty(desktop.IconPath, shared?.IconPath),
            IconBackgroundHex: FirstNonEmpty(desktop.IconBackgroundHex, shared?.IconBackgroundHex),
            IconPaddingRaw: FirstNonEmpty(desktop.IconPaddingRaw, shared?.IconPaddingRaw),
            EntitlementsPath: FirstNonEmpty(desktop.EntitlementsPath, shared?.EntitlementsPath),
            CategoryType: FirstNonEmpty(desktop.CategoryType, shared?.CategoryType),
            UrlSchemes: mergedSchemes,
            UsageDescriptions: mergedUsages,
            Frameworks: mergedFrameworks);
        return true;
    }

    private static List<string> DiscoverSiblingSplitProjects(string csprojPath)
    {
        var result = new List<string> { csprojPath };
        string? projDir = Path.GetDirectoryName(csprojPath);
        string? parentDir = projDir is not null ? Directory.GetParent(projDir)?.FullName : null;
        if (parentDir is null)
        {
            return result;
        }

        bool looksSplit = csprojPath.EndsWith(".Desktop.csproj", StringComparison.OrdinalIgnoreCase) ||
            csprojPath.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase);
        if (!looksSplit)
        {
            try
            {
                string raw = File.ReadAllText(csprojPath);
                looksSplit = raw.Contains("RaviaSingleProject", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains(".Shared.csproj", StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return result;
            }
        }

        if (!looksSplit)
        {
            return result;
        }

        foreach (string subDir in Directory.GetDirectories(parentDir))
        {
            foreach (string candidate in Directory.GetFiles(subDir, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                string full = Path.GetFullPath(candidate);
                if (!IsTestProject(full) && !result.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(full);
                }
            }
        }

        return result;
    }

    private static bool TryParseProjectFile(string csprojPath, out ParsedProjectFile? parsed, out string? error)
    {
        parsed = null;
        error = null;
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

        string projDir = Path.GetDirectoryName(csprojPath) ?? Environment.CurrentDirectory;
        string? appTitle = null;
        string? appId = null;
        string? appDisplayVersion = null;
        string? appVersion = null;
        string? version = null;
        string? assemblyName = null;
        string? outputType = null;
        string? appRole = null;
        string? entitlements = null;
        string? categoryType = null;
        string? desktopTfm = null;
        bool hasDesktop = false;
        bool sawAnyTfm = false;
        bool isMultiTarget = false;

        foreach (XElement el in doc.Descendants())
        {
            string local = el.Name.LocalName;
            string val = el.Value.Trim();
            if (string.IsNullOrEmpty(val)) continue;

            switch (local)
            {
                case "ApplicationTitle": appTitle ??= val; break;
                case "ApplicationId": appId ??= val; break;
                case "ApplicationDisplayVersion": appDisplayVersion ??= val; break;
                case "ApplicationVersion": appVersion ??= val; break;
                case "Version": version ??= val; break;
                case "AssemblyName": assemblyName ??= val; break;
                case "OutputType": outputType ??= val; break;
                case "RaviaAppRole": appRole ??= val; break;
                case "RaviaMacOsEntitlements": entitlements ??= ResolveProjectRelative(projDir, val); break;
                case "LSApplicationCategoryType": categoryType ??= val; break;
                case "TargetFramework":
                case "TargetFrameworks":
                    sawAnyTfm = true;
                    string[] tfms = val.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (tfms.Length > 1) isMultiTarget = true;
                    foreach (string tfm in tfms)
                    {
                        if (IsDesktopMacOsTfm(tfm))
                        {
                            hasDesktop = true;
                            desktopTfm ??= tfm;
                        }
                    }

                    break;
            }
        }

        if (!sawAnyTfm)
        {
            hasDesktop = true;
        }

        string? iconPath = null;
        string? iconBg = null;
        string? iconPad = null;
        XElement? iconEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "RaviaIcon");
        if (iconEl is not null)
        {
            string? inc = ReadAttrOrChild(iconEl, "Include");
            if (!string.IsNullOrWhiteSpace(inc))
            {
                iconPath = ResolveProjectRelative(projDir, inc);
            }

            iconBg = ReadAttrOrChild(iconEl, "Background");
            iconPad = ReadAttrOrChild(iconEl, "Padding");
        }

        var schemes = new List<string>();
        foreach (XElement sEl in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaUrlScheme"))
        {
            string? inc = ReadAttrOrChild(sEl, "Include");
            if (!string.IsNullOrWhiteSpace(inc) && !schemes.Contains(inc, StringComparer.OrdinalIgnoreCase))
            {
                schemes.Add(inc);
            }
        }

        foreach (XElement dlEl in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaDeepLink"))
        {
            string? scheme = ReadAttrOrChild(dlEl, "Scheme") ?? ReadAttrOrChild(dlEl, "Include");
            if (string.IsNullOrWhiteSpace(scheme) ||
                string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (RaviaPermissionCatalog.IsValidUrlScheme(scheme) &&
                !schemes.Contains(scheme, StringComparer.OrdinalIgnoreCase))
            {
                schemes.Add(scheme);
            }
        }

        var permissionUsages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement pEl in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaPermission"))
        {
            string? name = ReadAttrOrChild(pEl, "Include");
            string? usage = ReadAttrOrChild(pEl, "UsageDescription");
            if (string.IsNullOrWhiteSpace(usage))
            {
                continue;
            }

            if (RaviaPermissionCatalog.TryGetStandard(name, out RaviaPermissionDefinition? def))
            {
                for (int k = 0; k < def.ApplePlistKeys.Count; k++)
                {
                    permissionUsages[def.ApplePlistKeys[k]] = usage;
                }
            }

            string? customKey = ReadAttrOrChild(pEl, "IosPlistKey");
            if (!string.IsNullOrWhiteSpace(customKey) && RaviaPermissionCatalog.IsValidApplePlistKey(customKey))
            {
                permissionUsages[customKey] = usage;
            }
        }

        var usages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement uEl in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaUsageDescription"))
        {
            string? key = ReadAttrOrChild(uEl, "Include");
            string? text = ReadAttrOrChild(uEl, "Text");
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(text))
            {
                usages[key] = text;
            }
        }

        var frameworks = new List<string>();
        foreach (XElement fEl in doc.Descendants().Where(static e => e.Name.LocalName == "RaviaMacOsFramework"))
        {
            string? inc = ReadAttrOrChild(fEl, "Include");
            if (!string.IsNullOrWhiteSpace(inc)) frameworks.Add(ResolveProjectRelative(projDir, inc));
        }

        bool isShared = string.Equals(appRole, "Library", StringComparison.OrdinalIgnoreCase) ||
            csprojPath.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase);

        parsed = new ParsedProjectFile(
            Path: csprojPath,
            HasDesktopTfm: hasDesktop,
            DesktopTfm: isMultiTarget ? (desktopTfm ?? "net11.0") : desktopTfm,
            IsSharedLibrary: isShared,
            OutputType: outputType,
            ApplicationTitle: appTitle,
            ApplicationId: appId,
            ApplicationDisplayVersion: appDisplayVersion,
            ApplicationVersion: appVersion,
            Version: version,
            AssemblyName: assemblyName,
            IconPath: iconPath,
            IconBackgroundHex: iconBg,
            IconPaddingRaw: iconPad,
            EntitlementsPath: entitlements,
            CategoryType: categoryType,
            UrlSchemes: schemes,
            PermissionUsageDescriptions: permissionUsages,
            UsageDescriptions: usages,
            Frameworks: frameworks);
        return true;
    }

    private static bool IsDesktopMacOsTfm(string tfm)
    {
        if (!tfm.StartsWith("net", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int dashIdx = tfm.IndexOf('-');
        if (dashIdx < 0)
        {
            return true;
        }

        string platform = tfm[(dashIdx + 1)..];
        return platform.StartsWith("macos", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveProjectRelative(string projDir, string raw) =>
        Path.GetFullPath(Path.Combine(projDir, raw.Replace('\\', Path.DirectorySeparatorChar)));

    private static string? ReadAttrOrChild(XElement el, string name)
    {
        XAttribute? attr = el.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
        if (attr is not null && !string.IsNullOrWhiteSpace(attr.Value)) return attr.Value.Trim();
        XElement? child = el.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
        return child is not null && !string.IsNullOrWhiteSpace(child.Value) ? child.Value.Trim() : null;
    }

    private static bool IsTestProject(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        return stem.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) || stem.EndsWith(".Test", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record ParsedProjectFile(
        string Path,
        bool HasDesktopTfm,
        string? DesktopTfm,
        bool IsSharedLibrary,
        string? OutputType,
        string? ApplicationTitle,
        string? ApplicationId,
        string? ApplicationDisplayVersion,
        string? ApplicationVersion,
        string? Version,
        string? AssemblyName,
        string? IconPath,
        string? IconBackgroundHex,
        string? IconPaddingRaw,
        string? EntitlementsPath,
        string? CategoryType,
        IReadOnlyList<string> UrlSchemes,
        IReadOnlyDictionary<string, string> PermissionUsageDescriptions,
        IReadOnlyDictionary<string, string> UsageDescriptions,
        IReadOnlyList<string> Frameworks);

    private sealed record ResolvedProjectMeta(
        string? DesktopCsprojPath,
        string? DesktopProjectDir,
        string? SharedProjectDir,
        string? PublishTargetFramework,
        string? ApplicationTitle,
        string? ApplicationId,
        string? ApplicationDisplayVersion,
        string? ApplicationVersion,
        string? Version,
        string? AssemblyName,
        string? IconPath,
        string? IconBackgroundHex,
        string? IconPaddingRaw,
        string? EntitlementsPath,
        string? CategoryType,
        IReadOnlyList<string> UrlSchemes,
        IReadOnlyDictionary<string, string> UsageDescriptions,
        IReadOnlyList<string> Frameworks)
    {
        public static ResolvedProjectMeta Empty { get; } = new(
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            Array.Empty<string>(), new Dictionary<string, string>(StringComparer.Ordinal), Array.Empty<string>());
    }
}
