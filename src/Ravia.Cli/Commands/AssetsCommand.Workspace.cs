using System.Xml.Linq;

namespace Ravia.Cli.Commands;

internal static partial class AssetsCommand
{
    private static bool TryResolveWorkspaceProjects(
        string? projectArg,
        out WorkspaceLayout? workspace,
        out string? error)
    {
        workspace = null;
        error = null;

        string targetPath;
        if (!string.IsNullOrWhiteSpace(projectArg))
        {
            string full = Path.GetFullPath(projectArg);
            if (File.Exists(full))
            {
                targetPath = full;
            }
            else if (Directory.Exists(full))
            {
                string[] slnx = Directory.GetFiles(full, "*.slnx", SearchOption.TopDirectoryOnly);
                string[] csprojs = Directory.GetFiles(full, "*.csproj", SearchOption.TopDirectoryOnly);
                if (csprojs.Length == 1)
                {
                    targetPath = csprojs[0];
                }
                else if (slnx.Length == 1)
                {
                    targetPath = slnx[0];
                }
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
        else
        {
            string cwd = Environment.CurrentDirectory;
            string[] csprojs = Directory.GetFiles(cwd, "*.csproj", SearchOption.TopDirectoryOnly);
            string[] slnx = Directory.GetFiles(cwd, "*.slnx", SearchOption.TopDirectoryOnly);
            if (csprojs.Length == 1)
            {
                targetPath = csprojs[0];
            }
            else if (slnx.Length == 1)
            {
                targetPath = slnx[0];
            }
            else
            {
                error = "Specify --project <path.csproj|path.slnx> or --icon <path.svg> --out <dir>.";
                return false;
            }
        }

        if (targetPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            return TryInspectSlnxWorkspace(targetPath, out workspace, out error);
        }

        if (!targetPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            error = $"Unsupported project file '{targetPath}' (expected .csproj or .slnx).";
            return false;
        }

        return TryInspectCsprojWorkspace(targetPath, out workspace, out error);
    }

    private static bool TryInspectSlnxWorkspace(
        string slnxPath,
        out WorkspaceLayout? workspace,
        out string? error)
    {
        workspace = null;
        error = null;
        string slnDir = Path.GetDirectoryName(slnxPath) ?? Environment.CurrentDirectory;

        XDocument doc;
        try
        {
            doc = AssetsGenerator.LoadXmlSafe(slnxPath);
        }
        catch (Exception ex)
        {
            error = $"Failed to parse '{slnxPath}': {ex.Message}";
            return false;
        }

        var csprojs = new List<string>();
        foreach (XElement projEl in doc.Descendants().Where(static e => e.Name.LocalName == "Project"))
        {
            string? rel = (string?)projEl.Attribute("Path");
            if (!string.IsNullOrWhiteSpace(rel))
            {
                string full = Path.GetFullPath(Path.Combine(slnDir, rel.Replace('\\', Path.DirectorySeparatorChar)));
                if (!IsPathWithinBoundary(full, slnDir))
                {
                    error = $"Solution '{slnxPath}' references project '{rel}' outside workspace boundary '{slnDir}'.";
                    return false;
                }

                if (rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(full) &&
                    !IsTestProjectName(full))
                {
                    csprojs.Add(full);
                }
            }
        }

        if (csprojs.Count == 0)
        {
            error = $"No non-test .csproj entries found in '{slnxPath}'.";
            return false;
        }

        if (csprojs.Count == 1)
        {
            return TryInspectCsprojWorkspace(csprojs[0], out workspace, out error);
        }

        return BuildSplitWorkspaceFromProjects(slnxPath, slnDir, csprojs, out workspace, out error);
    }

    private static bool TryInspectCsprojWorkspace(
        string csprojPath,
        out WorkspaceLayout? workspace,
        out string? error)
    {
        workspace = null;
        error = null;

        if (!TryParseCsprojInfo(csprojPath, out ParsedCsproj? info, out error))
        {
            return false;
        }

        ParsedCsproj parsed = info!;
        string projDir = Path.GetDirectoryName(csprojPath) ?? Environment.CurrentDirectory;
        string? parentDir = Directory.GetParent(projDir)?.FullName;

        bool looksSplitShared = string.Equals(parsed.RaviaAppRole, "Library", StringComparison.OrdinalIgnoreCase) ||
            csprojPath.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase);
        bool looksSplitHead = string.Equals(parsed.RaviaSingleProject, "false", StringComparison.OrdinalIgnoreCase) ||
            parsed.ReferencedCsprojs.Any(static p => p.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase));

        if ((looksSplitShared || looksSplitHead) && parentDir is not null)
        {
            var siblingProjects = new List<string> { csprojPath };
            foreach (string subDir in Directory.GetDirectories(parentDir))
            {
                foreach (string candidate in Directory.GetFiles(subDir, "*.csproj", SearchOption.TopDirectoryOnly))
                {
                    string full = Path.GetFullPath(candidate);
                    if (!IsTestProjectName(full) && !siblingProjects.Contains(full, StringComparer.OrdinalIgnoreCase))
                    {
                        siblingProjects.Add(full);
                    }
                }
            }

            if (siblingProjects.Count > 1)
            {
                return BuildSplitWorkspaceFromProjects(csprojPath, parentDir, siblingProjects, out workspace, out error);
            }
        }

        bool hasPlatformsDir = Directory.Exists(Path.Combine(projDir, "Platforms"));
        var defaultTargets = new HashSet<string>(StringComparer.Ordinal);
        if (parsed.HasIosTfm) defaultTargets.Add("ios");
        if (parsed.HasAndroidTfm) defaultTargets.Add("android");
        if (parsed.HasDesktopTfm || defaultTargets.Count == 0) defaultTargets.Add("macos");

        string detectedLayout = (hasPlatformsDir || parsed.HasIosTfm || parsed.HasAndroidTfm)
            ? "single"
            : "desktop";

        workspace = new WorkspaceLayout(
            DisplayRootPath: csprojPath,
            BoundaryRootDir: projDir,
            PrimaryProjectDir: projDir,
            MetadataProjectPath: csprojPath,
            Metadata: parsed.Assets,
            DetectedLayout: detectedLayout,
            DefaultTargets: defaultTargets,
            SplitIosDir: null,
            SplitAndroidDir: null,
            SplitDesktopDir: null);
        return true;
    }

    private static bool BuildSplitWorkspaceFromProjects(
        string displayRootPath,
        string rootDir,
        List<string> projectPaths,
        out WorkspaceLayout? workspace,
        out string? error)
    {
        workspace = null;
        error = null;

        string? metadataProj = null;
        CsprojAssetMetadata? metadata = null;
        string? iosDir = null;
        string? androidDir = null;
        string? desktopDir = null;

        for (int i = 0; i < projectPaths.Count; i++)
        {
            string p = projectPaths[i];
            if (!TryParseCsprojInfo(p, out ParsedCsproj? parsed, out error))
            {
                return false;
            }

            ParsedCsproj info = parsed!;
            if (!string.IsNullOrEmpty(info.Assets.ParseError))
            {
                error = info.Assets.ParseError;
                return false;
            }

            string dir = Path.GetDirectoryName(p) ?? rootDir;
            if (info.Assets.IconInclude is not null)
            {
                metadataProj = p;
                metadata = info.Assets;
            }
            else if (metadataProj is null &&
                     (string.Equals(info.RaviaAppRole, "Library", StringComparison.OrdinalIgnoreCase) ||
                      p.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase)))
            {
                metadataProj = p;
                metadata = info.Assets;
            }

            if (info.HasIosTfm && !info.HasAndroidTfm && !info.HasDesktopTfm)
            {
                iosDir = dir;
            }
            else if (info.HasAndroidTfm && !info.HasIosTfm && !info.HasDesktopTfm)
            {
                androidDir = dir;
            }
            else if (info.HasDesktopTfm &&
                     !string.Equals(info.RaviaAppRole, "Library", StringComparison.OrdinalIgnoreCase) &&
                     !p.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase))
            {
                desktopDir = dir;
            }
        }

        metadataProj ??= projectPaths[0];
        metadata ??= new CsprojAssetMetadata(null, null, null, null, null, null, null);

        var defaultTargets = new HashSet<string>(StringComparer.Ordinal);
        if (iosDir is not null) defaultTargets.Add("ios");
        if (androidDir is not null) defaultTargets.Add("android");
        if (desktopDir is not null) defaultTargets.Add("macos");

        workspace = new WorkspaceLayout(
            DisplayRootPath: displayRootPath,
            BoundaryRootDir: rootDir,
            PrimaryProjectDir: Path.GetDirectoryName(metadataProj) ?? rootDir,
            MetadataProjectPath: metadataProj,
            Metadata: metadata,
            DetectedLayout: "split",
            DefaultTargets: defaultTargets,
            SplitIosDir: iosDir,
            SplitAndroidDir: androidDir,
            SplitDesktopDir: desktopDir);
        return true;
    }

    private static bool TryParseCsprojInfo(
        string csprojPath,
        out ParsedCsproj? info,
        out string? error)
    {
        info = null;
        error = null;
        XDocument doc;
        try
        {
            doc = AssetsGenerator.LoadXmlSafe(csprojPath);
        }
        catch (Exception ex)
        {
            error = $"Failed to parse '{csprojPath}': {ex.Message}";
            return false;
        }

        bool hasDesktop = false;
        bool hasIos = false;
        bool hasAndroid = false;
        string? appRole = null;
        string? singleProj = null;

        foreach (XElement prop in doc.Descendants())
        {
            string local = prop.Name.LocalName;
            if (local is "TargetFramework" or "TargetFrameworks")
            {
                foreach (string tfm in prop.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (tfm.Contains("-ios", StringComparison.OrdinalIgnoreCase))
                    {
                        hasIos = true;
                    }
                    else if (tfm.Contains("-android", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAndroid = true;
                    }
                    else if (tfm.StartsWith("net", StringComparison.OrdinalIgnoreCase))
                    {
                        hasDesktop = true;
                    }
                }
            }
            else if (local == "RaviaAppRole")
            {
                appRole = prop.Value.Trim();
            }
            else if (local == "RaviaSingleProject")
            {
                singleProj = prop.Value.Trim();
            }
        }

        if (!hasDesktop && !hasIos && !hasAndroid)
        {
            hasDesktop = true;
        }

        var refs = new List<string>();
        foreach (XElement pr in doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
        {
            string? inc = ReadItemAttributeOrElement(pr, "Include");
            if (!string.IsNullOrWhiteSpace(inc))
            {
                refs.Add(inc);
            }
        }

        CsprojAssetMetadata assets = ParseAssetMetadata(doc, csprojPath);
        info = new ParsedCsproj(hasDesktop, hasIos, hasAndroid, appRole, singleProj, refs, assets);
        return true;
    }

    private static CsprojAssetMetadata ParseAssetMetadata(XDocument doc, string csprojPath)
    {
        XElement? iconEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "RaviaIcon");
        XElement? splashEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "RaviaSplashScreen");

        string? iconInc = iconEl is not null ? ReadItemAttributeOrElement(iconEl, "Include") : null;
        string? iconBg = iconEl is not null ? ReadItemAttributeOrElement(iconEl, "Background") : null;
        string? iconPad = iconEl is not null ? ReadItemAttributeOrElement(iconEl, "Padding") : null;

        string? splashInc = splashEl is not null ? ReadItemAttributeOrElement(splashEl, "Include") : null;
        string? splashBg = splashEl is not null ? ReadItemAttributeOrElement(splashEl, "Background") : null;
        string? splashScale = splashEl is not null ? ReadItemAttributeOrElement(splashEl, "Scale") : null;

        string? parseErr = null;
        if (iconEl is not null && string.IsNullOrWhiteSpace(iconInc))
        {
            parseErr = $"<RaviaIcon> in '{csprojPath}' is missing required Include=\"...\" SVG path.";
        }
        else if (ContainsUnresolvedMsBuildToken(iconInc) ||
                 ContainsUnresolvedMsBuildToken(iconBg) ||
                 ContainsUnresolvedMsBuildToken(iconPad) ||
                 ContainsUnresolvedMsBuildToken(splashInc) ||
                 ContainsUnresolvedMsBuildToken(splashBg) ||
                 ContainsUnresolvedMsBuildToken(splashScale))
        {
            parseErr = $"Unresolved MSBuild '$(...)' property token in <RaviaIcon> or <RaviaSplashScreen> inside '{csprojPath}'; use literal paths/values.";
        }

        return new CsprojAssetMetadata(iconInc, iconBg, iconPad, splashInc, splashBg, splashScale, parseErr);
    }

    private static string? ReadItemAttributeOrElement(XElement item, string name)
    {
        XAttribute? attr = item.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
        if (attr is not null && !string.IsNullOrWhiteSpace(attr.Value))
        {
            return attr.Value.Trim();
        }

        XElement? child = item.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
        if (child is not null && !string.IsNullOrWhiteSpace(child.Value))
        {
            return child.Value.Trim();
        }

        return null;
    }

    private static bool ContainsUnresolvedMsBuildToken(string? value) =>
        !string.IsNullOrEmpty(value) && value.Contains("$(", StringComparison.Ordinal);

    private static bool IsPathWithinBoundary(string candidateFullPath, string boundaryDir)
    {
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string normalizedBoundary = Path.GetFullPath(boundaryDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedCandidate = Path.GetFullPath(candidateFullPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(normalizedCandidate, normalizedBoundary, comparison))
        {
            return true;
        }

        return normalizedCandidate.StartsWith(normalizedBoundary + Path.DirectorySeparatorChar, comparison);
    }

    private static bool IsTestProjectName(string path)
    {
        string file = Path.GetFileNameWithoutExtension(path);
        return file.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) ||
            file.EndsWith(".Test", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseRequestedLayout(string? layoutArg, out string layout, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(layoutArg))
        {
            layout = "auto";
            return true;
        }

        string lower = layoutArg.Trim().ToLowerInvariant();
        if (lower is "auto" or "single" or "split" or "desktop")
        {
            layout = lower;
            return true;
        }

        layout = "auto";
        error = $"Invalid --layout '{layoutArg}' (expected: auto, single, split, or desktop).";
        return false;
    }

    private static bool TryParseRequestedTargets(string? targetsArg, out HashSet<string>? targets, out string? error)
    {
        targets = null;
        error = null;
        if (string.IsNullOrWhiteSpace(targetsArg))
        {
            return true;
        }

        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string raw in targetsArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "all":
                    set.Add("ios");
                    set.Add("android");
                    set.Add("macos");
                    break;
                case "ios":
                    set.Add("ios");
                    break;
                case "android":
                    set.Add("android");
                    break;
                case "macos":
                case "osx":
                case "desktop":
                    set.Add("macos");
                    break;
                default:
                    error = $"Unknown --targets entry '{raw}' (expected ios, android, macos, or all).";
                    return false;
            }
        }

        if (set.Count == 0)
        {
            error = "Specify at least one platform in --targets (ios, android, macos, or all).";
            return false;
        }

        targets = set;
        return true;
    }

    private sealed record CsprojAssetMetadata(
        string? IconInclude,
        string? IconBackground,
        string? IconPadding,
        string? SplashInclude,
        string? SplashBackground,
        string? SplashScale,
        string? ParseError);

    private sealed record ParsedCsproj(
        bool HasDesktopTfm,
        bool HasIosTfm,
        bool HasAndroidTfm,
        string? RaviaAppRole,
        string? RaviaSingleProject,
        IReadOnlyList<string> ReferencedCsprojs,
        CsprojAssetMetadata Assets);

    private sealed record WorkspaceLayout(
        string DisplayRootPath,
        string BoundaryRootDir,
        string PrimaryProjectDir,
        string MetadataProjectPath,
        CsprojAssetMetadata Metadata,
        string DetectedLayout,
        HashSet<string> DefaultTargets,
        string? SplitIosDir,
        string? SplitAndroidDir,
        string? SplitDesktopDir);
}
