using System.Text.RegularExpressions;
using Ravia.Compiler;
using Ravia.Compiler.Styling;

namespace Ravia.LanguageServer.Workspace;

internal enum ProjectItemKind : byte
{
    Stylesheet = 0,
    Markup = 1,
    Theme = 2,
}

internal sealed class ProjectItemMembership
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private readonly ProjectItemKind _kind;
    private readonly string _projectDirNormalized;
    private readonly bool _enableDefaults;
    private readonly List<Regex> _defaultExcludeRegexes;
    private readonly List<ItemRule> _primaryRules;
    private readonly List<ItemRule> _secondaryRules;
    private readonly List<string> _literalIncludePaths;
    private readonly bool _hasProjectFile;

    internal readonly struct ItemRule
    {
        public readonly bool IsRemove;
        public readonly List<Regex> Patterns;
        public readonly List<Regex> Excludes;

        public ItemRule(bool isRemove, List<Regex> patterns, List<Regex> excludes)
        {
            IsRemove = isRemove;
            Patterns = patterns;
            Excludes = excludes;
        }
    }

    internal ProjectItemMembership(
        ProjectItemKind kind,
        string projectDirNormalized,
        bool enableDefaults,
        bool hasProjectFile,
        List<Regex> defaultExcludeRegexes,
        List<ItemRule> primaryRules,
        List<ItemRule> secondaryRules,
        List<string> literalIncludePaths)
    {
        _kind = kind;
        _projectDirNormalized = projectDirNormalized;
        _enableDefaults = enableDefaults;
        _hasProjectFile = hasProjectFile;
        _defaultExcludeRegexes = defaultExcludeRegexes;
        _primaryRules = primaryRules;
        _secondaryRules = secondaryRules;
        _literalIncludePaths = literalIncludePaths;
    }

    public bool HasProjectFile => _hasProjectFile;

    public bool IsIncluded(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (_kind == ProjectItemKind.Stylesheet)
        {
            if (!RaviaStylesheetGenerator.IsProjectRootStylesheetFile(filePath, _projectDirNormalized))
            {
                return false;
            }
        }
        else if (_kind == ProjectItemKind.Markup)
        {
            if (!RaviaRazorGenerator.IsRaviaMarkupFile(filePath))
            {
                return false;
            }
        }
        else
        {
            string fileName = Path.GetFileName(filePath.Replace('\\', '/'));
            if (!string.Equals(fileName, "ravia.theme.css", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(fileName, "ravia.theme.json", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!TryGetRelativeForwardPath(filePath, _projectDirNormalized, out string relPath))
        {
            return false;
        }

        if (EscapesProjectViaSymlink(filePath, _projectDirNormalized))
        {
            return false;
        }

        bool defaultIncluded = false;
        if (_enableDefaults &&
            !IsDefaultOutputOrHiddenPath(relPath) &&
            !IsInsideNestedProjectDirectory(filePath, _projectDirNormalized) &&
            (_kind == ProjectItemKind.Theme || !MatchesAny(_defaultExcludeRegexes, relPath)))
        {
            defaultIncluded = _kind switch
            {
                ProjectItemKind.Stylesheet => IsRootStylesRelativePath(relPath),
                ProjectItemKind.Theme => IsRootThemeRelativePath(relPath),
                _ => true,
            };
        }

        bool inPrimary = ApplyRules(defaultIncluded, _primaryRules, relPath);
        if (_kind == ProjectItemKind.Stylesheet)
        {
            // Mirror Ravia.Compiler.props target-time projection (_RaviaPrepareStylesheets):
            // RaviaStylesheet and AdditionalFiles remain distinct item groups until target time,
            // when remaining @(RaviaStylesheet) items are projected into AdditionalFiles.
            bool inAdditional = ApplyRules(initial: false, _secondaryRules, relPath);
            return inPrimary || inAdditional;
        }

        return inPrimary;
    }

    public List<string> EnumerateIncludedFilesOnDisk(bool throwOnIoError)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var seenByIgnoreCase = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string canonicalRoot = string.IsNullOrWhiteSpace(_projectDirNormalized)
            ? string.Empty
            : ResolveCanonicalPath(_projectDirNormalized);

        void TryAdd(string path)
        {
            string exactKey = path.Replace('\\', '/');
            if (!seen.Add(exactKey))
            {
                return;
            }

            if (!IsIncluded(path))
            {
                return;
            }

            string fullKey = StylesheetPathComparer.NormalizeFullForFileComparison(path);
            if (seenByIgnoreCase.TryGetValue(fullKey, out List<string>? sameIgnoreCase))
            {
                for (int i = 0; i < sameIgnoreCase.Count; i++)
                {
                    if (StylesheetPathComparer.AreSameFilePath(sameIgnoreCase[i], path))
                    {
                        return;
                    }
                }

                sameIgnoreCase.Add(path);
            }
            else
            {
                seenByIgnoreCase[fullKey] = new List<string>(1) { path };
            }

            results.Add(path);
        }

        for (int i = 0; i < _literalIncludePaths.Count; i++)
        {
            string p = _literalIncludePaths[i];
            if (File.Exists(p))
            {
                TryAdd(p);
            }
        }

        if (string.IsNullOrWhiteSpace(_projectDirNormalized) || !Directory.Exists(_projectDirNormalized))
        {
            return results;
        }

        if (_kind == ProjectItemKind.Theme)
        {
            string cssPath = Path.Combine(_projectDirNormalized, "ravia.theme.css");
            string jsonPath = Path.Combine(_projectDirNormalized, "ravia.theme.json");
            if (File.Exists(cssPath)) TryAdd(cssPath);
            if (File.Exists(jsonPath)) TryAdd(jsonPath);
            return results;
        }

        if (_kind == ProjectItemKind.Stylesheet)
        {
            string stylesDir = Path.Combine(_projectDirNormalized, "Styles");
            if (Directory.Exists(stylesDir) &&
                !IsReparsePointOrSymlink(stylesDir) &&
                IsWithinDirectory(ResolveCanonicalPath(stylesDir), canonicalRoot))
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(stylesDir, "*.ravia.css", SearchOption.TopDirectoryOnly))
                    {
                        if (IsReparsePointOrSymlink(file) &&
                            !IsWithinDirectory(ResolveCanonicalPath(file), canonicalRoot))
                        {
                            continue;
                        }

                        TryAdd(file);
                    }
                }
                catch when (!throwOnIoError)
                {
                    // Ignore transient IO failures when browsing diagnostics/completions.
                }
            }

            return results;
        }

        // Markup: walk projectDir manually, skipping bin/obj/hidden dirs, symlinks/reparse points,
        // canonical cycles, paths escaping project root, and nested project directories containing *.csproj.
        var visitedCanonicalDirs = new HashSet<string>(StringComparer.Ordinal) { canonicalRoot };
        var stack = new Stack<string>();
        stack.Push(_projectDirNormalized);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            string[] files;
            string[] subDirs;
            try
            {
                files = Directory.GetFiles(dir);
                subDirs = Directory.GetDirectories(dir);
            }
            catch when (!throwOnIoError)
            {
                continue;
            }

            foreach (string file in files)
            {
                if (!RaviaRazorGenerator.IsRaviaMarkupFile(file))
                {
                    continue;
                }

                if (IsReparsePointOrSymlink(file) &&
                    !IsWithinDirectory(ResolveCanonicalPath(file), canonicalRoot))
                {
                    continue;
                }

                TryAdd(file);
            }

            bool isRootDir = StylesheetPathComparer.DirectoryPathsEqual(dir, _projectDirNormalized);

            foreach (string sub in subDirs)
            {
                string name = Path.GetFileName(sub);
                if (name.StartsWith(".", StringComparison.Ordinal))
                {
                    continue;
                }

                if (isRootDir &&
                    (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                // Never traverse symlinked/junctioned directories during default project discovery.
                if (IsReparsePointOrSymlink(sub))
                {
                    continue;
                }

                string canonicalSub = ResolveCanonicalPath(sub);
                if (!IsWithinDirectory(canonicalSub, canonicalRoot) ||
                    !visitedCanonicalDirs.Add(canonicalSub))
                {
                    continue;
                }

                if (ContainsNestedProjectFile(sub, throwOnIoError))
                {
                    continue;
                }

                stack.Push(sub);
            }
        }

        return results;
    }

    private static bool ApplyRules(bool initial, List<ItemRule> rules, string relPath)
    {
        bool included = initial;
        for (int i = 0; i < rules.Count; i++)
        {
            ItemRule rule = rules[i];
            if (rule.IsRemove)
            {
                if (included && MatchesAny(rule.Patterns, relPath))
                {
                    included = false;
                }
            }
            else
            {
                if (MatchesAny(rule.Patterns, relPath) && !MatchesAny(rule.Excludes, relPath))
                {
                    included = true;
                }
            }
        }

        return included;
    }

    private static bool ContainsNestedProjectFile(string dir, bool throwOnIoError)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).Any();
        }
        catch when (!throwOnIoError)
        {
            return false;
        }
    }

    private static bool IsInsideNestedProjectDirectory(string filePath, string projectDirNormalized)
    {
        if (string.IsNullOrWhiteSpace(projectDirNormalized))
        {
            return false;
        }

        string? cur = Path.GetDirectoryName(NormalizeFullPath(filePath));
        while (!string.IsNullOrEmpty(cur))
        {
            string normCur = NormalizeFullPath(cur!);
            if (StylesheetPathComparer.DirectoryPathsEqual(normCur, projectDirNormalized))
            {
                return false;
            }

            if (Directory.Exists(normCur))
            {
                try
                {
                    if (Directory.EnumerateFiles(normCur, "*.csproj", SearchOption.TopDirectoryOnly).Any())
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignore transient IO failures during nested project boundary checks.
                }
            }

            string? parent = Path.GetDirectoryName(normCur);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, normCur, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            cur = parent;
        }

        return false;
    }

    private static bool IsRootStylesRelativePath(string relForwardPath)
    {
        if (!relForwardPath.StartsWith("Styles/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = relForwardPath.Substring("Styles/".Length);
        return rest.IndexOf('/') < 0 && rest.EndsWith(".ravia.css", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRootThemeRelativePath(string relForwardPath) =>
        relForwardPath.IndexOf('/') < 0 &&
        (string.Equals(relForwardPath, "ravia.theme.css", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(relForwardPath, "ravia.theme.json", StringComparison.OrdinalIgnoreCase));

    private static bool IsDefaultOutputOrHiddenPath(string relForwardPath)
    {
        string[] segments = relForwardPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        if (segments.Length >= 2 &&
            (string.Equals(segments[0], "bin", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(segments[0], "obj", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (segments[i].StartsWith(".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAny(List<Regex> regexes, string relForwardPath)
    {
        for (int i = 0; i < regexes.Count; i++)
        {
            if (regexes[i].IsMatch(relForwardPath))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetRelativeForwardPath(string filePath, string projectDirNormalized, out string relForwardPath)
    {
        relForwardPath = string.Empty;
        if (string.IsNullOrWhiteSpace(projectDirNormalized))
        {
            relForwardPath = filePath.Replace('\\', '/').TrimStart('/');
            return relForwardPath.Length > 0;
        }

        string fullFile = NormalizeFullPath(filePath);
        if (!IsWithinDirectory(fullFile, projectDirNormalized))
        {
            return false;
        }

        string rel = Path.GetRelativePath(projectDirNormalized, fullFile).Replace('\\', '/');
        if (string.IsNullOrEmpty(rel) ||
            rel.StartsWith("../", StringComparison.Ordinal) ||
            string.Equals(rel, "..", StringComparison.Ordinal) ||
            Path.IsPathRooted(rel))
        {
            return false;
        }

        relForwardPath = rel;
        return true;
    }

    private static bool EscapesProjectViaSymlink(string filePath, string projectDirNormalized)
    {
        if (string.IsNullOrWhiteSpace(projectDirNormalized) || !Directory.Exists(projectDirNormalized))
        {
            return false;
        }

        if (!TryGetRelativeForwardPath(filePath, projectDirNormalized, out string rel))
        {
            return true;
        }

        string[] parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string current = projectDirNormalized;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = Path.Combine(current, parts[i]);
            if (Directory.Exists(current) && IsReparsePointOrSymlink(current))
            {
                return true;
            }
        }

        if (File.Exists(filePath) && IsReparsePointOrSymlink(filePath))
        {
            string canonicalRoot = ResolveCanonicalPath(projectDirNormalized);
            string canonicalFile = ResolveCanonicalPath(filePath);
            if (!IsWithinDirectory(canonicalFile, canonicalRoot))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsReparsePointOrSymlink(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            if ((attrs & FileAttributes.Directory) != 0)
            {
                return new DirectoryInfo(path).LinkTarget is not null;
            }

            return new FileInfo(path).LinkTarget is not null;
        }
        catch
        {
            return false;
        }
    }

    internal static string ResolveCanonicalPath(string path) => ResolveCanonicalPathCore(path, depth: 0);

    private static string ResolveCanonicalPathCore(string path, int depth)
    {
        string full = NormalizeFullPath(path);
        if (depth >= 8 || string.IsNullOrEmpty(full))
        {
            return full;
        }

        string? root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root))
        {
            return full;
        }

        string remainder = full.Substring(root!.Length);
        if (string.IsNullOrEmpty(remainder))
        {
            return full;
        }

        string[] parts = remainder.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        string current = root;
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            try
            {
                FileSystemInfo? target = null;
                if (Directory.Exists(current))
                {
                    target = new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true);
                }
                else if (File.Exists(current))
                {
                    target = new FileInfo(current).ResolveLinkTarget(returnFinalTarget: true);
                }

                if (target is not null)
                {
                    string resolved = NormalizeFullPath(target.FullName);
                    if (!string.Equals(resolved, NormalizeFullPath(current), PathComparison))
                    {
                        current = ResolveCanonicalPathCore(resolved, depth + 1);
                    }
                }
            }
            catch
            {
                // Keep best-effort normalized path when filesystem metadata cannot be queried.
            }
        }

        return NormalizeFullPath(current);
    }

    internal static bool IsWithinDirectory(string candidatePath, string rootPath)
    {
        string normCandidate = NormalizeFullPath(candidatePath);
        string normRoot = NormalizeFullPath(rootPath);
        if (string.Equals(normCandidate, normRoot, StringComparison.Ordinal))
        {
            return true;
        }

        string prefix = normRoot.EndsWith(Path.DirectorySeparatorChar)
            ? normRoot
            : normRoot + Path.DirectorySeparatorChar;
        if (normCandidate.StartsWith(prefix, StringComparison.Ordinal))
        {
            return true;
        }

        if (string.Equals(normCandidate, normRoot, StringComparison.OrdinalIgnoreCase))
        {
            return StylesheetPathComparer.DirectoryPathsEqual(normCandidate, normRoot);
        }

        if (!normCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string candidateRootPrefix = normCandidate.Substring(0, normRoot.Length);
        return StylesheetPathComparer.DirectoryPathsEqual(candidateRootPrefix, normRoot);
    }

    internal static string NormalizeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.TrimEnd('/', '\\');
        }
    }
}
