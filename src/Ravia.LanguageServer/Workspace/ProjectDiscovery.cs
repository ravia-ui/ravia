using System.Collections.Concurrent;
using System.Xml.Linq;
using Ravia.Compiler;

namespace Ravia.LanguageServer.Workspace;

internal sealed class DiscoveredProjectInfo
{
    public required string? ProjectFilePath { get; init; }
    public required string ProjectDirectory { get; init; }
    public required string? RootNamespace { get; init; }
    public required string? PreferredTargetFramework { get; init; }
    public bool IsMultiTargeted { get; init; }
    public required IReadOnlyList<string> SiblingCSharpFiles { get; init; }
    public required IReadOnlyDictionary<string, string> PeerRaviaFilesByComponent { get; init; }
    public required IReadOnlySet<string> ReferencedProjectDirectories { get; init; }
    public bool HasUnresolvedProjectGraph { get; init; }
}

internal static class ProjectDiscovery
{
    private static readonly ConcurrentDictionary<string, DiscoveredProjectInfo> CacheByProjectDir = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> DirToProjectDir = new(StringComparer.OrdinalIgnoreCase);

    public static DiscoveredProjectInfo DiscoverForFile(string filePath)
    {
        string projectDir = ResolveProjectDirectory(filePath);
        return CacheByProjectDir.GetOrAdd(projectDir, static dir => DiscoverUncached(dir));
    }

    public static string ResolveProjectDirectory(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Directory.GetCurrentDirectory();
        }

        string full = Path.GetFullPath(filePath!);
        string startDir = Path.GetDirectoryName(full) ?? full;
        return DirToProjectDir.GetOrAdd(startDir, static dir =>
        {
            string? projectFile = FindOwningCsproj(dir);
            return projectFile is not null ? (Path.GetDirectoryName(projectFile) ?? dir) : dir;
        });
    }

    public static bool IsMsBuildProjectOrImportFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        (path!.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase));

    public static bool IsGeneratedBuildOutputPath(string? path, string? projectDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = Path.GetFullPath(path!);
        string projDir = !string.IsNullOrWhiteSpace(projectDirectory)
            ? Path.GetFullPath(projectDirectory!)
            : ResolveProjectDirectory(full);
        string relative = Path.GetRelativePath(projDir, full);
        if (relative.StartsWith("..", StringComparison.Ordinal))
        {
            return false;
        }

        // Match actual project-root output directories (`<ProjectDir>/obj/...`, `<ProjectDir>/bin/...`),
        // not nested source folders such as `<ProjectDir>/src/bin/State.cs`.
        string[] segments = relative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        return string.Equals(segments[0], "obj", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(segments[0], "bin", StringComparison.OrdinalIgnoreCase);
    }

    public static void Invalidate(string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            CacheByProjectDir.Clear();
            DirToProjectDir.Clear();
            return;
        }

        string full = Path.GetFullPath(filePath);
        if (IsMsBuildProjectOrImportFile(full) && !IsGeneratedBuildOutputPath(full))
        {
            CacheByProjectDir.Clear();
            DirToProjectDir.Clear();
            return;
        }

        string projectDir = ResolveProjectDirectory(full);
        _ = ((IDictionary<string, DiscoveredProjectInfo>)CacheByProjectDir).Remove(projectDir);
    }

    private static DiscoveredProjectInfo DiscoverUncached(string projectDir)
    {
        string? projectFile = FindOwningCsproj(projectDir);
        string resolvedProjectDir = projectFile is not null
            ? (Path.GetDirectoryName(projectFile) ?? projectDir)
            : projectDir;

        (string? rootNs, string? tfm, bool isMultiTargeted) = FallbackMsBuildEvaluator.EvaluateProjectProperties(projectFile, resolvedProjectDir);
        (HashSet<string> referencedDirs, bool hasUnresolvedGraph) = CollectTransitiveReferencedProjectDirs(projectFile);
        (List<string> csFiles, List<string> markupFiles) = CollectProjectFilesSinglePass(resolvedProjectDir);

        var peerMap = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < markupFiles.Count; i++)
        {
            string p = markupFiles[i];
            string stem = Path.GetFileNameWithoutExtension(p);
            if (stem.Length > 0 && !peerMap.ContainsKey(stem))
            {
                peerMap[stem] = p;
            }
        }

        return new DiscoveredProjectInfo
        {
            ProjectFilePath = projectFile,
            ProjectDirectory = resolvedProjectDir,
            RootNamespace = rootNs,
            PreferredTargetFramework = tfm,
            IsMultiTargeted = isMultiTargeted,
            SiblingCSharpFiles = csFiles,
            PeerRaviaFilesByComponent = peerMap,
            ReferencedProjectDirectories = referencedDirs,
            HasUnresolvedProjectGraph = hasUnresolvedGraph,
        };
    }

    private static (HashSet<string> Dirs, bool HasUnresolvedGraph) CollectTransitiveReferencedProjectDirs(string? rootProjectFile)
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasUnresolved = false;
        if (rootProjectFile is null || !File.Exists(rootProjectFile))
        {
            return (dirs, false);
        }

        var visitedProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(rootProjectFile) };
        var queue = new Queue<string>();
        queue.Enqueue(Path.GetFullPath(rootProjectFile));

        while (queue.Count > 0)
        {
            string currentProj = queue.Dequeue();
            string? currentDir = Path.GetDirectoryName(currentProj);
            if (currentDir is null)
            {
                continue;
            }

            try
            {
                if (HasImplicitImportContributingReferences(currentDir))
                {
                    hasUnresolved = true;
                }

                XDocument doc = XDocument.Load(currentProj);
                if (doc.Descendants().Any(e => e.Name.LocalName == "Import"))
                {
                    hasUnresolved = true;
                }

                foreach (XElement pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    string? include = pr.Attribute("Include")?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(include))
                    {
                        continue;
                    }

                    if (include!.IndexOf("$(", StringComparison.Ordinal) >= 0 ||
                        include.IndexOf("@(", StringComparison.Ordinal) >= 0)
                    {
                        hasUnresolved = true;
                        continue;
                    }

                    string normalizedInclude = include.Replace('\\', Path.DirectorySeparatorChar);
                    string refPath = Path.GetFullPath(Path.Combine(currentDir, normalizedInclude));
                    string? refDir = Path.GetDirectoryName(refPath);
                    if (!string.IsNullOrEmpty(refDir))
                    {
                        dirs.Add(refDir!);
                    }

                    if (!File.Exists(refPath))
                    {
                        hasUnresolved = true;
                        continue;
                    }

                    if (visitedProjects.Add(refPath))
                    {
                        queue.Enqueue(refPath);
                    }
                }
            }
            catch
            {
                hasUnresolved = true;
            }
        }

        return (dirs, hasUnresolved);
    }

    private static bool HasImplicitImportContributingReferences(string startDir)
    {
        foreach (string implicitName in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            string? dir = startDir;
            while (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                string candidate = Path.Combine(dir, implicitName);
                if (File.Exists(candidate))
                {
                    try
                    {
                        XDocument doc = XDocument.Load(candidate);
                        if (doc.Descendants().Any(e => e.Name.LocalName is "ProjectReference" or "Import"))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        return true;
                    }

                    // MSBuild stops at the nearest Directory.Build.props/.targets unless it explicitly imports another.
                    break;
                }

                dir = Directory.GetParent(dir)?.FullName;
            }
        }

        return false;
    }

    public static string? FindOwningCsproj(string? startDirectory)
    {
        string? dir = startDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(dir))
            {
                string[] matches = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
                if (matches.Length > 0)
                {
                    Array.Sort(matches, StringComparer.Ordinal);
                    return matches[0];
                }
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    public static string? SelectPreferredTargetFramework(string? singleTfm, string? multiTfms)
    {
        if (!string.IsNullOrWhiteSpace(singleTfm))
        {
            return singleTfm!.Trim();
        }

        if (string.IsNullOrWhiteSpace(multiTfms))
        {
            return null;
        }

        string[] tfms = multiTfms!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Prefer desktop/shared `net11.0` (or plain `netX.0` without mobile platform suffix) first.
        for (int i = 0; i < tfms.Length; i++)
        {
            if (string.Equals(tfms[i], "net11.0", StringComparison.OrdinalIgnoreCase))
            {
                return tfms[i];
            }
        }

        for (int i = 0; i < tfms.Length; i++)
        {
            if (tfms[i].IndexOf('-') < 0)
            {
                return tfms[i];
            }
        }

        return tfms.Length > 0 ? tfms[0] : null;
    }

    private static (List<string> CSharpFiles, List<string> MarkupFiles) CollectProjectFilesSinglePass(string projectDir)
    {
        var csFiles = new List<string>();
        var markupFiles = new List<string>();
        if (!Directory.Exists(projectDir))
        {
            return (csFiles, markupFiles);
        }

        var stack = new Stack<string>();
        stack.Push(projectDir);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    {
                        csFiles.Add(file);
                    }
                    else if (RaviaRazorGenerator.IsRaviaMarkupFile(file))
                    {
                        markupFiles.Add(file);
                    }
                }

                bool isProjectBoundary = string.Equals(dir, projectDir, StringComparison.OrdinalIgnoreCase) ||
                    Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).Any();
                foreach (string sub in Directory.EnumerateDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (name.StartsWith(".", StringComparison.Ordinal) ||
                        (isProjectBoundary &&
                         (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    stack.Push(sub);
                }
            }
            catch
            {
                // Ignore transient IO/permission errors while enumerating workspace folders.
            }
        }

        csFiles.Sort(StringComparer.Ordinal);
        markupFiles.Sort(StringComparer.Ordinal);
        return (csFiles, markupFiles);
    }
}
