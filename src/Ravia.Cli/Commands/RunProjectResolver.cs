using System.Xml.Linq;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Resolved project, target framework, application metadata, and deduplicated watch roots for <c>ravia run</c>.</summary>
internal sealed record ResolvedRunProject(
    RunTarget Target,
    string ProjectPath,
    string ProjectDirectory,
    string? TargetFramework,
    string AssemblyName,
    string? ApplicationId,
    string? ApplicationTitle,
    bool IsWebAssembly,
    bool UseArtifactsOutput,
    IReadOnlyList<string> WatchRoots,
    string? DefaultWebRenderer = null,
    bool IsMultiTargetSingleProject = false,
    string? DeclaredDesktopHost = null);

/// <summary>
/// Resolves single-project multi-TFM, split-project (<c>.Desktop</c>/<c>.iOS</c>/<c>.Android</c>/<c>.Web</c>/<c>.Shared</c>),
/// standalone macOS, and <c>Microsoft.NET.Sdk.WebAssembly</c> Browser WASM workspaces for <c>ravia run</c>.
/// </summary>
internal static class RunProjectResolver
{
    private static readonly string[] SplitSuffixes =
    [
        ".Desktop.csproj",
        ".MacOS.csproj",
        ".Windows.csproj",
        ".Linux.csproj",
        ".iOS.csproj",
        ".Android.csproj",
        ".Web.csproj",
        ".Shared.csproj",
    ];

    public static bool TryResolve(
        string? projectArg,
        RunTarget requestedTarget,
        IDoctorEnvironment env,
        string? workingDirectory,
        out ResolvedRunProject? resolved,
        out string? error)
    {
        resolved = null;
        error = null;

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        if (!TryLocateEntryPath(projectArg, baseDir, out string? entryPath, out bool isExplicitProject, out error))
        {
            return false;
        }

        if (!TryDiscoverCandidateProjects(entryPath!, out List<string> candidateCsprojs, out error))
        {
            return false;
        }

        var parsed = new List<ParsedRunProject>(candidateCsprojs.Count);
        for (int i = 0; i < candidateCsprojs.Count; i++)
        {
            if (!TryParseCsproj(candidateCsprojs[i], out ParsedRunProject? proj, out error))
            {
                return false;
            }

            parsed.Add(proj!);
        }

        RunTarget effectiveTarget = requestedTarget == RunTarget.Auto
            ? InferAutoTarget(parsed, env)
            : requestedTarget;

        string? explicitEntryCsproj = isExplicitProject
            ? Path.GetFullPath(entryPath!)
            : null;

        if (!TrySelectProjectForTarget(parsed, effectiveTarget, explicitEntryCsproj, out ParsedRunProject? selected, out string? tfm, out error))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(tfm))
        {
            try
            {
                MobileDiagnosticsHelper.ValidateSafeIdentifier(tfm, nameof(tfm));
            }
            catch (ArgumentException ex)
            {
                error = $"Invalid target framework '{tfm}' in '{selected!.Path}': {ex.Message}";
                return false;
            }
        }

        ParsedRunProject? shared = parsed.FirstOrDefault(p =>
            !string.Equals(p.Path, selected!.Path, StringComparison.OrdinalIgnoreCase) && p.IsSharedLibrary);

        string? appId = FirstNonEmpty(selected!.ApplicationId, shared?.ApplicationId, ReadInheritedProperty(selected.Directory, "ApplicationId"));
        string? appTitle = FirstNonEmpty(selected.ApplicationTitle, shared?.ApplicationTitle, ReadInheritedProperty(selected.Directory, "ApplicationTitle"));
        string assemblyName = FirstNonEmpty(selected.AssemblyName, Path.GetFileNameWithoutExtension(selected.Path))!;
        bool useArtifacts = selected.UseArtifactsOutput ||
            string.Equals(ReadInheritedProperty(selected.Directory, "UseArtifactsOutput"), "true", StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<string> watchRoots = BuildWatchRoots(selected.Path, parsed);

        resolved = new ResolvedRunProject(
            Target: effectiveTarget,
            ProjectPath: selected.Path,
            ProjectDirectory: selected.Directory,
            TargetFramework: tfm,
            AssemblyName: assemblyName,
            ApplicationId: appId,
            ApplicationTitle: appTitle,
            IsWebAssembly: selected.IsWebAssembly,
            UseArtifactsOutput: useArtifacts,
            WatchRoots: watchRoots,
            DefaultWebRenderer: selected.DefaultWebRenderer,
            IsMultiTargetSingleProject: selected.IsMultiTargetSingleProject,
            DeclaredDesktopHost: selected.DeclaredDesktopHost);
        return true;
    }

    private static bool TryLocateEntryPath(string? projectArg, string baseDir, out string? entryPath, out bool isExplicitProject, out string? error)
    {
        entryPath = null;
        isExplicitProject = false;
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
                entryPath = candidate;
                isExplicitProject = true;
                return true;
            }

            if (candidate.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                entryPath = candidate;
                return true;
            }

            error = $"Unsupported project file '{projectArg}'. Expected a .csproj, .slnx, or directory.";
            return false;
        }

        if (Directory.Exists(candidate))
        {
            string[] csprojs = Directory.GetFiles(candidate, "*.csproj", SearchOption.TopDirectoryOnly);
            if (csprojs.Length == 1)
            {
                entryPath = csprojs[0];
                isExplicitProject = true;
                return true;
            }

            string[] slnxs = Directory.GetFiles(candidate, "*.slnx", SearchOption.TopDirectoryOnly);
            if (slnxs.Length == 1)
            {
                entryPath = slnxs[0];
                return true;
            }

            // Look for split-project subfolders (<Dir>/*.Desktop/*.csproj, *.iOS/*.csproj, etc.).
            string[] subCsprojs = Directory.GetFiles(candidate, "*.csproj", SearchOption.AllDirectories)
                .Where(p => !IsIgnoredBuildPath(p, candidate) && !IsTestProjectPath(p))
                .ToArray();
            if (subCsprojs.Length > 0)
            {
                Array.Sort(subCsprojs, StringComparer.OrdinalIgnoreCase);
                entryPath = subCsprojs.FirstOrDefault(HasSplitSuffix) ?? subCsprojs[0];
                return true;
            }

            error = $"Directory '{candidate}' does not contain a .csproj or .slnx file.";
            return false;
        }

        error = $"Project or solution path not found: '{projectArg ?? candidate}'.";
        return false;
    }

    private static bool TryDiscoverCandidateProjects(string entryPath, out List<string> candidates, out string? error)
    {
        candidates = new List<string>();
        error = null;

        if (entryPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            string slnDir = Path.GetDirectoryName(entryPath) ?? Environment.CurrentDirectory;
            XDocument doc;
            try
            {
                doc = AssetsGenerator.LoadXmlSafe(entryPath);
            }
            catch (Exception ex)
            {
                error = $"Failed to parse solution '{entryPath}': {ex.Message}";
                return false;
            }

            foreach (XElement projEl in doc.Descendants().Where(static e => e.Name.LocalName == "Project"))
            {
                string? rel = (string?)projEl.Attribute("Path");
                if (string.IsNullOrWhiteSpace(rel) || !rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string full = Path.GetFullPath(Path.Combine(slnDir, rel.Replace('\\', Path.DirectorySeparatorChar)));
                if (!MacOsBundleBuilder.IsPathWithinBoundary(full, slnDir))
                {
                    error = $"Solution '{entryPath}' references project '{rel}' outside workspace boundary.";
                    return false;
                }

                if (File.Exists(full) && !IsTestProjectPath(full))
                {
                    candidates.Add(full);
                }
            }

            if (candidates.Count == 0)
            {
                error = $"Solution '{entryPath}' contains no runnable non-test .csproj entries.";
                return false;
            }

            return true;
        }

        candidates.Add(entryPath);
        DiscoverSiblingSplitProjects(entryPath, candidates);
        DiscoverCompanionWebSiblings(entryPath, candidates);
        return true;
    }

    private static void DiscoverSiblingSplitProjects(string csprojPath, List<string> candidates)
    {
        string? projDir = Path.GetDirectoryName(csprojPath);
        string? parentDir = projDir is not null ? Directory.GetParent(projDir)?.FullName : null;
        if (parentDir is null || !Directory.Exists(parentDir))
        {
            return;
        }

        bool looksSplit = HasSplitSuffix(csprojPath);
        if (!looksSplit)
        {
            try
            {
                string raw = File.ReadAllText(csprojPath);
                looksSplit = raw.Contains(".Shared.csproj", StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return;
            }
        }

        if (!looksSplit)
        {
            return;
        }

        string prefix = ExtractSplitPrefix(Path.GetFileName(csprojPath));
        foreach (string subDir in Directory.EnumerateDirectories(parentDir))
        {
            if (IsIgnoredBuildPath(subDir, parentDir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(subDir, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                if (IsTestProjectPath(file))
                {
                    continue;
                }

                string fileName = Path.GetFileName(file);
                if (!HasSplitSuffix(fileName))
                {
                    continue;
                }

                if (prefix.Length > 0 && !ExtractSplitPrefix(fileName).Equals(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!candidates.Any(c => string.Equals(c, file, StringComparison.OrdinalIgnoreCase)))
                {
                    candidates.Add(file);
                }
            }
        }

        candidates.Sort(StringComparer.OrdinalIgnoreCase);
    }

    private static void DiscoverCompanionWebSiblings(string csprojPath, List<string> candidates)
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
            string mainCandidate = Path.Combine(parentDir, mainStem, mainStem + ".csproj");
            if (File.Exists(mainCandidate) && !candidates.Any(c => string.Equals(c, mainCandidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(mainCandidate);
                candidates.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }
        else if (!HasSplitSuffix(csprojPath))
        {
            string webStem = stem + ".Web";
            string webCandidate = Path.Combine(parentDir, webStem, webStem + ".csproj");
            if (File.Exists(webCandidate) && !candidates.Any(c => string.Equals(c, webCandidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(webCandidate);
                candidates.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private static bool TryParseCsproj(string csprojPath, out ParsedRunProject? parsed, out string? error)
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

        XElement? root = doc.Root;
        string rootSdk = ((string?)root?.Attribute("Sdk") ?? string.Empty).Trim();
        bool hasWasmSdk = rootSdk.Contains("Microsoft.NET.Sdk.WebAssembly", StringComparison.OrdinalIgnoreCase) ||
            doc.Descendants().Any(static e =>
                e.Name.LocalName == "Sdk" &&
                ((string?)e.Attribute("Name") ?? string.Empty).Contains("Microsoft.NET.Sdk.WebAssembly", StringComparison.OrdinalIgnoreCase));

        string? rid = ReadFirstElementValue(doc, "RuntimeIdentifier");
        string? rids = ReadFirstElementValue(doc, "RuntimeIdentifiers");
        bool hasBrowserWasmRid =
            string.Equals(rid, "browser-wasm", StringComparison.OrdinalIgnoreCase) ||
            (rids is not null && rids.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(static r => string.Equals(r, "browser-wasm", StringComparison.OrdinalIgnoreCase)));

        // Web-first classification: Browser WASM apps use TargetFramework=net11.0 and must never misclassify as macos.
        bool isWebAssembly = hasWasmSdk || hasBrowserWasmRid;

        var tfms = new List<string>();
        foreach (XElement el in doc.Descendants())
        {
            if (el.Name.LocalName is "TargetFramework" or "TargetFrameworks")
            {
                string[] parts = el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i];
                    if (t.StartsWith("$(", StringComparison.Ordinal) || t.Length == 0)
                    {
                        continue;
                    }

                    if (!tfms.Any(existing => string.Equals(existing, t, StringComparison.OrdinalIgnoreCase)))
                    {
                        tfms.Add(t);
                    }
                }
            }
        }

        if (tfms.Count == 0)
        {
            string? inheritedTfm = ReadInheritedProperty(Path.GetDirectoryName(csprojPath) ?? string.Empty, "TargetFramework");
            if (!string.IsNullOrWhiteSpace(inheritedTfm))
            {
                tfms.Add(inheritedTfm.Trim());
            }
        }

        string? iosTfm = tfms.FirstOrDefault(IsIosTfm);
        string? androidTfm = tfms.FirstOrDefault(IsAndroidTfm);
        string? webTfm = isWebAssembly ? (tfms.FirstOrDefault() ?? "net11.0") : null;
        string? desktopTfm = isWebAssembly ? null : tfms.FirstOrDefault(IsDesktopTfm);

        string? outputType = ReadFirstElementValue(doc, "OutputType");
        bool isSharedLibrary = csprojPath.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(outputType, "Library", StringComparison.OrdinalIgnoreCase) && !isWebAssembly);

        bool useArtifacts = string.Equals(ReadFirstElementValue(doc, "UseArtifactsOutput"), "true", StringComparison.OrdinalIgnoreCase);

        var projRefs = new List<string>();
        string dir = Path.GetDirectoryName(csprojPath) ?? Environment.CurrentDirectory;
        foreach (XElement pr in doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
        {
            string? inc = (string?)pr.Attribute("Include");
            if (string.IsNullOrWhiteSpace(inc))
            {
                continue;
            }

            string refFull = Path.GetFullPath(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar)));
            if (File.Exists(refFull))
            {
                projRefs.Add(refFull);
            }
        }

        bool isMultiTargetSingleProject = !isWebAssembly &&
            !isSharedLibrary &&
            (iosTfm is not null || androidTfm is not null ||
             doc.Descendants().Any(static e => e.Name.LocalName == "TargetFrameworks"));

        string? declaredDesktopHost = ReadFirstElementValue(doc, "RaviaDesktopHost")
            ?? (csprojPath.EndsWith(".MacOS.csproj", StringComparison.OrdinalIgnoreCase) ? "MacOS"
                : csprojPath.EndsWith(".Windows.csproj", StringComparison.OrdinalIgnoreCase) ? "Windows"
                : csprojPath.EndsWith(".Linux.csproj", StringComparison.OrdinalIgnoreCase) ? "Linux"
                : null);

        parsed = new ParsedRunProject(
            Path: csprojPath,
            Directory: dir,
            IsWebAssembly: isWebAssembly,
            IsSharedLibrary: isSharedLibrary,
            OutputType: outputType,
            DesktopTfm: desktopTfm,
            IosTfm: iosTfm,
            AndroidTfm: androidTfm,
            WebTfm: webTfm,
            AssemblyName: ReadFirstElementValue(doc, "AssemblyName"),
            ApplicationId: ReadFirstElementValue(doc, "ApplicationId"),
            ApplicationTitle: ReadFirstElementValue(doc, "ApplicationTitle"),
            UseArtifactsOutput: useArtifacts,
            ProjectReferences: projRefs,
            DefaultWebRenderer: ReadFirstElementValue(doc, "RaviaWebRenderer"),
            IsMultiTargetSingleProject: isMultiTargetSingleProject,
            DeclaredDesktopHost: declaredDesktopHost);
        return true;
    }

    private static RunTarget InferAutoTarget(IReadOnlyList<ParsedRunProject> projects, IDoctorEnvironment env)
    {
        bool hasDesktop = projects.Any(static p => !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null);
        bool hasWeb = projects.Any(static p => p.IsWebAssembly);
        bool hasIos = projects.Any(static p => !p.IsSharedLibrary && p.IosTfm is not null);
        bool hasAndroid = projects.Any(static p => !p.IsSharedLibrary && p.AndroidTfm is not null);

        if (env.IsMacOS && hasDesktop)
        {
            return RunTarget.MacOs;
        }

        if (hasWeb && !hasDesktop && !hasIos && !hasAndroid)
        {
            return RunTarget.Web;
        }

        if (env.IsMacOS && hasIos)
        {
            return RunTarget.Ios;
        }

        if (hasAndroid)
        {
            return RunTarget.Android;
        }

        if (hasWeb)
        {
            return RunTarget.Web;
        }

        return RunTarget.MacOs;
    }

    private static bool TrySelectProjectForTarget(
        IReadOnlyList<ParsedRunProject> projects,
        RunTarget target,
        string? explicitEntryCsproj,
        out ParsedRunProject? selected,
        out string? tfm,
        out string? error)
    {
        selected = null;
        tfm = null;
        error = null;

        switch (target)
        {
            case RunTarget.Web:
                selected = projects.FirstOrDefault(static p => p.IsWebAssembly && p.Path.EndsWith(".Web.csproj", StringComparison.OrdinalIgnoreCase))
                    ?? projects.FirstOrDefault(static p => p.IsWebAssembly);
                if (selected is null)
                {
                    error = "No Browser WebAssembly project (Microsoft.NET.Sdk.WebAssembly / browser-wasm) found in workspace.";
                    return false;
                }

                tfm = selected.WebTfm;
                return true;

            case RunTarget.Ios:
                selected = projects.FirstOrDefault(static p => !p.IsSharedLibrary && p.IosTfm is not null && p.Path.EndsWith(".iOS.csproj", StringComparison.OrdinalIgnoreCase))
                    ?? projects.FirstOrDefault(static p => !p.IsSharedLibrary && p.IosTfm is not null);
                if (selected is null)
                {
                    error = "No iOS target framework (net11.0-ios) found in workspace.";
                    return false;
                }

                tfm = selected.IosTfm;
                return true;

            case RunTarget.Android:
                selected = projects.FirstOrDefault(static p => !p.IsSharedLibrary && p.AndroidTfm is not null && p.Path.EndsWith(".Android.csproj", StringComparison.OrdinalIgnoreCase))
                    ?? projects.FirstOrDefault(static p => !p.IsSharedLibrary && p.AndroidTfm is not null);
                if (selected is null)
                {
                    error = "No Android target framework (net11.0-android) found in workspace.";
                    return false;
                }

                tfm = selected.AndroidTfm;
                return true;

            case RunTarget.MacOs:
            default:
                if (explicitEntryCsproj is not null)
                {
                    ParsedRunProject? explicitProject = projects.FirstOrDefault(p =>
                        string.Equals(Path.GetFullPath(p.Path), explicitEntryCsproj, StringComparison.OrdinalIgnoreCase));
                    if (explicitProject is not null && IsNonMacOsDesktopHost(explicitProject))
                    {
                        error = $"Project '{Path.GetFileName(explicitProject.Path)}' targets desktop host '{explicitProject.DeclaredDesktopHost}', which is incompatible with macOS target '-t macos'. Run this head on {explicitProject.DeclaredDesktopHost} or select a macOS/unified desktop head.";
                        return false;
                    }
                }

                selected = projects.FirstOrDefault(static p => !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null && p.Path.EndsWith(".MacOS.csproj", StringComparison.OrdinalIgnoreCase))
                    ?? projects.FirstOrDefault(static p => !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null && p.Path.EndsWith(".Desktop.csproj", StringComparison.OrdinalIgnoreCase) && !IsNonMacOsDesktopHost(p))
                    ?? projects.FirstOrDefault(static p => !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null && string.Equals(p.OutputType, "Exe", StringComparison.OrdinalIgnoreCase) && !IsNonMacOsDesktopHost(p))
                    ?? projects.FirstOrDefault(static p => !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null && !IsNonMacOsDesktopHost(p));
                if (selected is null)
                {
                    ParsedRunProject? otherDesktopHead = projects.FirstOrDefault(static p =>
                        !p.IsSharedLibrary && !p.IsWebAssembly && p.DesktopTfm is not null && IsNonMacOsDesktopHost(p));
                    error = otherDesktopHead is not null
                        ? $"Found only non-macOS desktop head '{Path.GetFileName(otherDesktopHead.Path)}' (RaviaDesktopHost={otherDesktopHead.DeclaredDesktopHost}); cannot run on macOS target '-t macos'. Select a macOS or unified desktop head."
                        : "No macOS/desktop target framework (net11.0 / net11.0-macos) found in workspace.";
                    return false;
                }

                tfm = selected.DesktopTfm;
                return true;
        }
    }

    private static bool IsNonMacOsDesktopHost(ParsedRunProject project) =>
        string.Equals(project.DeclaredDesktopHost, "Windows", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(project.DeclaredDesktopHost, "Linux", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> BuildWatchRoots(string entryProjectPath, IReadOnlyList<ParsedRunProject> workspaceProjects)
    {
        var visitedProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        queue.Enqueue(Path.GetFullPath(entryProjectPath));
        for (int i = 0; i < workspaceProjects.Count; i++)
        {
            if (workspaceProjects[i].IsSharedLibrary)
            {
                queue.Enqueue(Path.GetFullPath(workspaceProjects[i].Path));
            }
        }

        while (queue.Count > 0)
        {
            string projPath = queue.Dequeue();
            if (!visitedProjects.Add(projPath) || !File.Exists(projPath))
            {
                continue;
            }

            string? dir = Path.GetDirectoryName(projPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                roots.Add(Path.GetFullPath(dir));
            }

            try
            {
                XDocument doc = AssetsGenerator.LoadXmlSafe(projPath);
                foreach (XElement pr in doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
                {
                    string? inc = (string?)pr.Attribute("Include");
                    if (string.IsNullOrWhiteSpace(inc) || dir is null)
                    {
                        continue;
                    }

                    string refFull = Path.GetFullPath(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                    if (File.Exists(refFull) && !visitedProjects.Contains(refFull))
                    {
                        queue.Enqueue(refFull);
                    }
                }

                // Include linked shared source directories for single-project companion .Web.csproj heads.
                string? workspaceBoundary = dir is not null ? Directory.GetParent(dir)?.FullName : null;
                if (dir is not null && workspaceBoundary is not null)
                {
                    foreach (XElement item in doc.Descendants().Where(static e => e.Name.LocalName is "Compile" or "AdditionalFiles"))
                    {
                        string? inc = (string?)item.Attribute("Include");
                        if (string.IsNullOrWhiteSpace(inc) || !inc.Contains("..", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string firstGlob = inc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
                        int wildIdx = firstGlob.IndexOfAny(['*', '?']);
                        string baseSpec = wildIdx >= 0 ? firstGlob[..wildIdx] : firstGlob;
                        string candidateDir = Path.GetFullPath(Path.Combine(dir, baseSpec.Replace('\\', Path.DirectorySeparatorChar)))
                            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        if (!Directory.Exists(candidateDir))
                        {
                            string? parent = Path.GetDirectoryName(candidateDir);
                            if (!string.IsNullOrWhiteSpace(parent))
                            {
                                candidateDir = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                            }
                        }

                        if (Directory.Exists(candidateDir) &&
                            MacOsBundleBuilder.IsPathWithinBoundary(candidateDir, workspaceBoundary) &&
                            !IsIgnoredBuildPath(candidateDir, workspaceBoundary))
                        {
                            roots.Add(candidateDir);
                        }
                    }
                }
            }
            catch
            {
                // Ignore unreadable transitive references when collecting watch roots.
            }
        }

        var list = roots.ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    internal static bool IsIgnoredBuildPath(string path, string? relativeRoot = null)
    {
        string target = string.IsNullOrWhiteSpace(relativeRoot)
            ? path
            : Path.GetRelativePath(Path.GetFullPath(relativeRoot), Path.GetFullPath(path));

        string normalized = target.Replace('\\', '/');
        string[] segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length; i++)
        {
            string seg = segments[i];
            if (seg.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals(".worktrees", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTestProjectPath(string csprojPath)
    {
        string name = Path.GetFileNameWithoutExtension(csprojPath);
        return name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("Tests", StringComparison.OrdinalIgnoreCase) ||
            name.Contains(".Benchmarks", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSplitSuffix(string path)
    {
        for (int i = 0; i < SplitSuffixes.Length; i++)
        {
            if (path.EndsWith(SplitSuffixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractSplitPrefix(string fileName)
    {
        for (int i = 0; i < SplitSuffixes.Length; i++)
        {
            if (fileName.EndsWith(SplitSuffixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^SplitSuffixes[i].Length];
            }
        }

        return string.Empty;
    }

    private static bool IsIosTfm(string tfm) =>
        tfm.Contains("-ios", StringComparison.OrdinalIgnoreCase);

    private static bool IsAndroidTfm(string tfm) =>
        tfm.Contains("-android", StringComparison.OrdinalIgnoreCase);

    private static bool IsDesktopTfm(string tfm) =>
        !IsIosTfm(tfm) &&
        !IsAndroidTfm(tfm) &&
        !tfm.Contains("-browser", StringComparison.OrdinalIgnoreCase) &&
        !tfm.Contains("-tizen", StringComparison.OrdinalIgnoreCase);

    private static string? ReadFirstElementValue(XDocument doc, string localName)
    {
        foreach (XElement el in doc.Descendants())
        {
            if (el.Name.LocalName == localName && !string.IsNullOrWhiteSpace(el.Value))
            {
                string trimmed = el.Value.Trim();
                if (!trimmed.StartsWith("$(", StringComparison.Ordinal))
                {
                    return trimmed;
                }
            }
        }

        return null;
    }

    private static string? ReadInheritedProperty(string startDir, string propertyName)
    {
        string? cur = startDir;
        for (int depth = 0; depth < 8 && !string.IsNullOrWhiteSpace(cur); depth++)
        {
            string propsPath = Path.Combine(cur, "Directory.Build.props");
            if (File.Exists(propsPath))
            {
                try
                {
                    XDocument doc = AssetsGenerator.LoadXmlSafe(propsPath);
                    string? val = ReadFirstElementValue(doc, propertyName);
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        return val;
                    }
                }
                catch
                {
                    // Ignore malformed ancestor props while walking upwards.
                }
            }

            DirectoryInfo? parent = Directory.GetParent(cur);
            if (parent is null)
            {
                break;
            }

            cur = parent.FullName;
        }

        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(values[i]))
            {
                return values[i]!.Trim();
            }
        }

        return null;
    }

    private sealed record ParsedRunProject(
        string Path,
        string Directory,
        bool IsWebAssembly,
        bool IsSharedLibrary,
        string? OutputType,
        string? DesktopTfm,
        string? IosTfm,
        string? AndroidTfm,
        string? WebTfm,
        string? AssemblyName,
        string? ApplicationId,
        string? ApplicationTitle,
        bool UseArtifactsOutput,
        IReadOnlyList<string> ProjectReferences,
        string? DefaultWebRenderer = null,
        bool IsMultiTargetSingleProject = false,
        string? DeclaredDesktopHost = null);
}
