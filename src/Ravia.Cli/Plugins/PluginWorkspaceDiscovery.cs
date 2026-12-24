using System.Xml;
using System.Xml.Linq;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

/// <summary>A single concrete <c>(os, rid)</c> target declared by a workspace head project.</summary>
public sealed record RaviaPluginDeclaredTarget(string Os, string Rid, string ProjectPath);

/// <summary>An explicit user-authored <c>&lt;PackageReference&gt;</c> or <c>&lt;PackageVersion&gt;</c> discovered in the workspace.</summary>
public sealed record RaviaPluginExistingPackageRef(
    string PackageId,
    string? Version,
    string OriginPath,
    bool IsCentralVersion);

/// <summary>Discovered project metadata inside a Ravia workspace.</summary>
public sealed record RaviaPluginWorkspaceProject(
    string ProjectPath,
    string Role,
    bool IsWebAssembly,
    string? DeclaredDesktopHost,
    bool ImportsGeneratedProps,
    string ExpectedGeneratedPropsRelativePath,
    IReadOnlyList<RaviaPluginDeclaredTarget> Targets,
    IReadOnlyList<RaviaPluginExistingPackageRef> ExplicitReferences);

/// <summary>Discovered Ravia workspace topology, deterministic declared targets, CPM status, and existing package refs.</summary>
public sealed record RaviaPluginWorkspace(
    string WorkspaceRoot,
    string? SolutionPath,
    bool IsSplit,
    bool IsCentralPackageManagement,
    string? DirectoryPackagesPropsPath,
    string RaviaFrameworkVersion,
    IReadOnlyList<RaviaPluginWorkspaceProject> Projects,
    IReadOnlyList<RaviaPluginDeclaredTarget> AllDeclaredTargets,
    IReadOnlyList<RaviaPluginExistingPackageRef> AllExplicitReferences,
    IReadOnlyList<string>? DirectoryPackagesPropsPaths = null)
{
    /// <summary>Returns all governing <c>Directory.Packages.props</c> paths for this workspace.</summary>
    public IReadOnlyList<string> EffectiveDirectoryPackagesPropsPaths =>
        DirectoryPackagesPropsPaths is { Count: > 0 }
            ? DirectoryPackagesPropsPaths
            : !string.IsNullOrEmpty(DirectoryPackagesPropsPath)
                ? [DirectoryPackagesPropsPath]
                : Array.Empty<string>();
}

/// <summary>
/// Discovers single-project, split unified, split per-OS, and companion-Web Ravia workspaces purely via safe XML
/// inspection (zero workload evaluation) and derives deterministic cross-machine declared targets.
/// </summary>
public static partial class RaviaPluginWorkspaceDiscovery
{
    private static readonly string[] SplitRoleSuffixes =
    [
        ".Shared",
        ".Desktop",
        ".MacOS",
        ".Windows",
        ".Linux",
        ".iOS",
        ".Android",
        ".Web",
    ];

    /// <summary>
    /// Discovers the Ravia workspace rooted at or containing <paramref name="projectArg"/> (or <paramref name="baseDir"/>).
    /// Note: <paramref name="env"/> is retained for caller compatibility and never influences
    /// <see cref="RaviaPluginWorkspace.AllDeclaredTargets"/>.
    /// </summary>
    internal static bool TryDiscover(
        string? projectArg,
        string baseDir,
        IDoctorEnvironment env,
        out RaviaPluginWorkspace? workspace,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(env);
        workspace = null;
        error = null;

        string resolvedBase = string.IsNullOrWhiteSpace(baseDir)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(baseDir);

        string targetPath = string.IsNullOrWhiteSpace(projectArg)
            ? resolvedBase
            : Path.IsPathRooted(projectArg)
                ? Path.GetFullPath(projectArg)
                : Path.GetFullPath(Path.Combine(resolvedBase, projectArg));

        if (!TryLocateProjectSet(targetPath, out string? workspaceRoot, out string? solutionPath, out List<string>? projectPaths, out error) ||
            workspaceRoot is null ||
            projectPaths is null)
        {
            return false;
        }

        projectPaths.Sort(StringComparer.OrdinalIgnoreCase);
        string generatedPropsPath = Path.Combine(workspaceRoot, "ravia.plugins.generated.props");

        var loadedDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (string projPath in projectPaths)
        {
            try
            {
                loadedDocs[projPath] = AssetsGenerator.LoadXmlSafe(projPath);
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                error = $"Failed to parse project file '{projPath}': {ex.Message}";
                return false;
            }
        }

        // Scan all Directory.Build.props and Directory.Packages.props strictly inside workspaceRoot
        // and resolve each project's effective CPM scope so multi-scope / mixed-CPM setups are handled accurately.
        List<string> dirBuildPropsPaths = FindScopedAncestorFiles(projectPaths, workspaceRoot, "Directory.Build.props");
        List<string> dirPackagesPropsPaths = FindScopedAncestorFiles(projectPaths, workspaceRoot, "Directory.Packages.props");

        var governingDirPackagesPaths = new List<string>();
        var governingDirPackagesSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int cpmEnabledProjects = 0;
        int cpmDisabledProjects = 0;

        string rootDirPackagesPath = Path.Combine(workspaceRoot, "Directory.Packages.props");
        for (int i = 0; i < projectPaths.Count; i++)
        {
            string projPath = projectPaths[i];
            (bool projCpmEnabled, string? nearestDirPkg) = ResolveProjectCpmScope(
                projPath,
                loadedDocs[projPath],
                workspaceRoot);

            if (projCpmEnabled)
            {
                cpmEnabledProjects++;
                string effectiveDirPkg = !string.IsNullOrEmpty(nearestDirPkg)
                    ? nearestDirPkg
                    : rootDirPackagesPath;
                if (governingDirPackagesSet.Add(effectiveDirPkg))
                {
                    governingDirPackagesPaths.Add(effectiveDirPkg);
                }
            }
            else
            {
                cpmDisabledProjects++;
            }
        }

        if (cpmEnabledProjects > 0 && cpmDisabledProjects > 0)
        {
            error = "Mixed Central Package Management configuration detected across workspace projects " +
                    "(some projects enable ManagePackageVersionsCentrally while others do not). " +
                    "Align ManagePackageVersionsCentrally across all projects in the workspace before running plugin commands.";
            return false;
        }

        bool isCpm = cpmEnabledProjects > 0;
        governingDirPackagesPaths.Sort(StringComparer.OrdinalIgnoreCase);
        string? dirPackagesPropsPath = governingDirPackagesPaths.FirstOrDefault(p =>
            string.Equals(Path.GetFullPath(p), Path.GetFullPath(rootDirPackagesPath), StringComparison.OrdinalIgnoreCase))
            ?? governingDirPackagesPaths.FirstOrDefault();

        var allExplicitRefs = new List<RaviaPluginExistingPackageRef>();
        for (int i = 0; i < governingDirPackagesPaths.Count; i++)
        {
            if (File.Exists(governingDirPackagesPaths[i]))
            {
                CollectCentralPackageVersions(governingDirPackagesPaths[i], allExplicitRefs);
            }
        }

        var projects = new List<RaviaPluginWorkspaceProject>(projectPaths.Count);
        var allTargets = new List<RaviaPluginDeclaredTarget>();

        foreach (string projPath in projectPaths)
        {
            XDocument doc = loadedDocs[projPath];
            RaviaPluginWorkspaceProject analyzed = AnalyzeProject(projPath, doc, generatedPropsPath);
            projects.Add(analyzed);
            allTargets.AddRange(analyzed.Targets);
            allExplicitRefs.AddRange(analyzed.ExplicitReferences);
        }

        bool hasLibrary = projects.Any(static p => string.Equals(p.Role, "Library", StringComparison.OrdinalIgnoreCase));
        int appCount = projects.Count(static p => string.Equals(p.Role, "App", StringComparison.OrdinalIgnoreCase));
        bool isSplit = (hasLibrary && appCount >= 1) || appCount > 1;

        List<RaviaPluginDeclaredTarget> canonicalTargets = allTargets
            .GroupBy(static t => (t.Os, t.Rid), ComparerTuple.Instance)
            .Select(static g => g.OrderBy(static x => x.ProjectPath, StringComparer.Ordinal).First())
            .OrderBy(static t => t.Os, StringComparer.Ordinal)
            .ThenBy(static t => t.Rid, StringComparer.Ordinal)
            .ToList();

        string frameworkVersion = ResolveFrameworkVersion(
            projectPaths,
            loadedDocs,
            dirBuildPropsPaths,
            allExplicitRefs);

        workspace = new RaviaPluginWorkspace(
            workspaceRoot,
            solutionPath,
            isSplit,
            isCpm,
            dirPackagesPropsPath,
            frameworkVersion,
            projects,
            canonicalTargets,
            allExplicitRefs,
            governingDirPackagesPaths);
        return true;
    }

    private static bool TryLocateProjectSet(
        string targetPath,
        out string? workspaceRoot,
        out string? solutionPath,
        out List<string>? projectPaths,
        out string? error)
    {
        workspaceRoot = null;
        solutionPath = null;
        projectPaths = null;
        error = null;

        if (File.Exists(targetPath))
        {
            if (targetPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                return TryDiscoverFromSlnx(targetPath, out workspaceRoot, out solutionPath, out projectPaths, out error);
            }

            if (targetPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                return TryDiscoverFromCsproj(targetPath, out workspaceRoot, out solutionPath, out projectPaths, out error);
            }

            error = $"Unsupported project target '{targetPath}'. Pass a .csproj, .slnx, or workspace directory.";
            return false;
        }

        if (!Directory.Exists(targetPath))
        {
            error = $"Project or workspace path '{targetPath}' does not exist.";
            return false;
        }

        string[] slnxFiles = Directory.GetFiles(targetPath, "*.slnx", SearchOption.TopDirectoryOnly);
        Array.Sort(slnxFiles, StringComparer.OrdinalIgnoreCase);
        if (slnxFiles.Length == 1)
        {
            return TryDiscoverFromSlnx(slnxFiles[0], out workspaceRoot, out solutionPath, out projectPaths, out error);
        }

        if (slnxFiles.Length > 1)
        {
            string names = string.Join(", ", slnxFiles.Select(Path.GetFileName));
            error = $"Multiple solution files found in '{targetPath}': {names}. Specify --project <path> to disambiguate.";
            return false;
        }

        List<string> discovered = FindNonTestProjectsShallow(targetPath);
        if (discovered.Count == 0)
        {
            error = $"No non-test .csproj files were found in '{targetPath}'. Specify --project <path>.";
            return false;
        }

        List<List<string>> families = GroupIntoAppFamilies(discovered);
        if (families.Count > 1)
        {
            string names = string.Join(", ", families.Select(static f => Path.GetFileNameWithoutExtension(f[0])));
            error = $"Multiple unrelated Ravia apps found in '{targetPath}': {names}. Specify --project <path> to select one.";
            return false;
        }

        projectPaths = families[0];
        if (projectPaths.Count == 1)
        {
            return TryDiscoverFromCsproj(
                projectPaths[0],
                out workspaceRoot,
                out solutionPath,
                out projectPaths,
                out error);
        }

        workspaceRoot = targetPath;
        return true;
    }

    private static bool TryDiscoverFromSlnx(
        string slnxPath,
        out string? workspaceRoot,
        out string? solutionPath,
        out List<string>? projectPaths,
        out string? error)
    {
        workspaceRoot = Path.GetDirectoryName(slnxPath);
        solutionPath = slnxPath;
        projectPaths = null;
        error = null;

        if (string.IsNullOrEmpty(workspaceRoot))
        {
            error = $"Could not determine directory for solution '{slnxPath}'.";
            return false;
        }

        XDocument doc;
        try
        {
            doc = AssetsGenerator.LoadXmlSafe(slnxPath);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            error = $"Failed to parse solution '{slnxPath}': {ex.Message}";
            return false;
        }

        var list = new List<string>();
        foreach (XElement projElem in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "Project", StringComparison.OrdinalIgnoreCase)))
        {
            string? rel = projElem.Attribute("Path")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(rel) || !rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalized = rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(workspaceRoot, normalized));
            if (!MacOsBundleBuilder.IsPathWithinBoundary(full, workspaceRoot) ||
                RunProjectResolver.IsIgnoredBuildPath(full, workspaceRoot) ||
                !File.Exists(full) ||
                IsTestProject(full))
            {
                continue;
            }

            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(full);
            }
        }

        if (list.Count == 0)
        {
            error = $"Solution '{slnxPath}' contains no non-test .csproj projects.";
            return false;
        }

        projectPaths = list;
        return true;
    }

    private static bool TryDiscoverFromCsproj(
        string csprojPath,
        out string? workspaceRoot,
        out string? solutionPath,
        out List<string>? projectPaths,
        out string? error)
    {
        workspaceRoot = null;
        solutionPath = null;
        projectPaths = null;
        error = null;

        string projDir = Path.GetDirectoryName(csprojPath) ?? Environment.CurrentDirectory;
        DirectoryInfo? parentDirInfo = Directory.GetParent(projDir);
        string? parentDir = parentDirInfo?.FullName;

        // 1. Check for a .slnx in projDir or parentDir that references this .csproj.
        foreach (string candidateDir in new[] { projDir, parentDir }.Where(static d => !string.IsNullOrEmpty(d))!)
        {
            string[] slnxFiles = Directory.GetFiles(candidateDir, "*.slnx", SearchOption.TopDirectoryOnly);
            Array.Sort(slnxFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string slnx in slnxFiles)
            {
                if (TryDiscoverFromSlnx(slnx, out string? slnRoot, out string? slnPath, out List<string>? slnProjects, out _) &&
                    slnRoot is not null &&
                    slnProjects is not null &&
                    slnProjects.Contains(csprojPath, StringComparer.OrdinalIgnoreCase))
                {
                    workspaceRoot = slnRoot;
                    solutionPath = slnPath;
                    projectPaths = slnProjects;
                    return true;
                }
            }
        }

        // 2. Check for split sibling projects under parentDir only when this project participates in a split layout
        //    (uses a split suffix or declares a parent-relative <ProjectReference>), avoiding scanning unrelated parent dirs like /tmp.
        if (!string.IsNullOrEmpty(parentDir) &&
            !IsSystemRootOrTempDirectory(parentDir) &&
            (HasSplitSuffix(Path.GetFileNameWithoutExtension(csprojPath)) || HasParentRelativeProjectReference(csprojPath)))
        {
            List<string> siblingProjects = FindNonTestProjectsShallow(parentDir);
            List<List<string>> families = GroupIntoAppFamilies(siblingProjects);
            List<string>? matchingFamily = families.FirstOrDefault(f => f.Contains(csprojPath, StringComparer.OrdinalIgnoreCase));
            if (matchingFamily is { Count: > 1 })
            {
                workspaceRoot = parentDir;
                projectPaths = matchingFamily;
                return true;
            }
        }

        // 3. Single-project workspace (nested if parent has workspace markers or project imports ../ravia.plugins.generated.props).
        bool parentIsRoot = !string.IsNullOrEmpty(parentDir) &&
                            (File.Exists(Path.Combine(parentDir, "ravia.plugins.json")) ||
                             File.Exists(Path.Combine(parentDir, "ravia.plugins.lock.json")) ||
                             File.Exists(Path.Combine(parentDir, "ravia.plugins.generated.props")) ||
                             ImportsParentGeneratedProps(csprojPath));
        workspaceRoot = parentIsRoot ? parentDir! : projDir;
        projectPaths = [csprojPath];
        return true;
    }

    private static List<string> FindNonTestProjectsShallow(string rootDir)
    {
        var results = new List<string>();
        try
        {
            foreach (string file in Directory.GetFiles(rootDir, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                if (!RunProjectResolver.IsIgnoredBuildPath(file, rootDir) && !IsTestProject(file))
                {
                    results.Add(Path.GetFullPath(file));
                }
            }

            foreach (string subDir in Directory.GetDirectories(rootDir))
            {
                if (RunProjectResolver.IsIgnoredBuildPath(subDir, rootDir))
                {
                    continue;
                }

                string[] subFiles;
                try
                {
                    subFiles = Directory.GetFiles(subDir, "*.csproj", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                for (int i = 0; i < subFiles.Length; i++)
                {
                    string file = subFiles[i];
                    if (!RunProjectResolver.IsIgnoredBuildPath(file, rootDir) && !IsTestProject(file))
                    {
                        results.Add(Path.GetFullPath(file));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            // Ignore transient/inaccessible directories during shallow scan.
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static bool IsSystemRootOrTempDirectory(string dirPath)
    {
        string full = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(full, temp, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSplitSuffix(string projectName)
    {
        for (int i = 0; i < SplitRoleSuffixes.Length; i++)
        {
            if (projectName.EndsWith(SplitRoleSuffixes[i], StringComparison.OrdinalIgnoreCase) &&
                projectName.Length > SplitRoleSuffixes[i].Length)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasParentRelativeProjectReference(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            foreach (XElement pr in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "ProjectReference", StringComparison.OrdinalIgnoreCase)))
            {
                string? inc = pr.Attribute("Include")?.Value?.Trim();
                if (!string.IsNullOrEmpty(inc) && inc.Replace('\\', '/').StartsWith("../", StringComparison.Ordinal))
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

    private static List<List<string>> GroupIntoAppFamilies(List<string> projects)
    {
        if (projects.Count <= 1)
        {
            return projects.Count == 0 ? new List<List<string>>() : [new List<string>(projects)];
        }

        var parent = new int[projects.Count];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            int ra = Find(a);
            int rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        var indexByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var baseNames = new string[projects.Count];
        for (int i = 0; i < projects.Count; i++)
        {
            indexByPath[projects[i]] = i;
            baseNames[i] = ExtractSplitFamilyBaseName(Path.GetFileNameWithoutExtension(projects[i]));
        }

        // Union projects sharing a split family prefix (when at least one uses a split suffix).
        for (int i = 0; i < projects.Count; i++)
        {
            for (int j = i + 1; j < projects.Count; j++)
            {
                if (string.Equals(baseNames[i], baseNames[j], StringComparison.OrdinalIgnoreCase))
                {
                    Union(i, j);
                }
            }
        }

        // Union projects connected via <ProjectReference>.
        for (int i = 0; i < projects.Count; i++)
        {
            string projDir = Path.GetDirectoryName(projects[i]) ?? string.Empty;
            try
            {
                XDocument doc = AssetsGenerator.LoadXmlSafe(projects[i]);
                foreach (XElement pr in doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "ProjectReference", StringComparison.OrdinalIgnoreCase)))
                {
                    string? inc = pr.Attribute("Include")?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(inc) || inc.Contains("$(", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string normalized = inc.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                    string target = Path.GetFullPath(Path.Combine(projDir, normalized));
                    if (indexByPath.TryGetValue(target, out int targetIdx))
                    {
                        Union(i, targetIdx);
                    }
                }
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                // Ignore unparseable files during family grouping; surfaced later if selected.
            }
        }

        var groups = new Dictionary<int, List<string>>();
        for (int i = 0; i < projects.Count; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out List<string>? list))
            {
                list = new List<string>();
                groups[root] = list;
            }

            list.Add(projects[i]);
        }

        return groups.Values.OrderBy(static g => g[0], StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ExtractSplitFamilyBaseName(string projectName)
    {
        for (int i = 0; i < SplitRoleSuffixes.Length; i++)
        {
            string suffix = SplitRoleSuffixes[i];
            if (projectName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                projectName.Length > suffix.Length)
            {
                return projectName[..^suffix.Length];
            }
        }

        return projectName;
    }

}
