namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Path comparison and lookup helpers that preserve case-distinct file paths (e.g.
/// <c>Pages/Home.ravia</c> vs <c>Pages/home.ravia</c> on case-sensitive filesystems, unsaved
/// buffers, or virtual test paths) while still resolving differently-cased URIs for the same
/// physical file on case-insensitive filesystems.
/// </summary>
internal static class StylesheetPathComparer
{
    /// <summary>
    /// Exact-case comparer for dictionaries storing file contents, parsed models, or text edits.
    /// Never collapses two case-distinct paths onto a single entry.
    /// </summary>
    public static StringComparer ExactComparer => StringComparer.Ordinal;

    /// <summary>
    /// Normalizes directory separators to <c>'/'</c> while preserving exact path casing.
    /// </summary>
    public static string NormalizeExact(string path) =>
        path.Replace('\\', '/');

    /// <summary>
    /// Resolves to a full path with forward slashes while preserving exact casing.
    /// </summary>
    public static string NormalizeFullExact(string path)
    {
        try
        {
            return NormalizeExact(Path.GetFullPath(path));
        }
        catch
        {
            return NormalizeExact(path);
        }
    }

    /// <summary>
    /// Compares two file paths with exact casing (after normalizing directory separators),
    /// matching drive-letter casing only on Windows.
    /// </summary>
    public static bool FilePathsEqual(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        string na = NormalizeForFileComparison(a!);
        string nb = NormalizeForFileComparison(b!);
        return string.Equals(na, nb, StringComparison.Ordinal);
    }

    /// <summary>
    /// Determines whether two file paths refer to the exact same physical file.
    /// Exact-case matches always return <see langword="true"/>; case-differing paths return
    /// <see langword="true"/> ONLY when both exist on disk and every case-differing component
    /// maps to a single physical directory entry (preventing unsaved case-distinct buffers,
    /// case-sensitive macOS/Linux siblings, and virtual test paths from aliasing).
    /// </summary>
    public static bool AreSameFilePath(string? pathA, string? pathB)
    {
        if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB))
        {
            return string.Equals(pathA, pathB, StringComparison.Ordinal);
        }

        string normA = NormalizeForFileComparison(pathA!);
        string normB = NormalizeForFileComparison(pathB!);
        if (string.Equals(normA, normB, StringComparison.Ordinal))
        {
            return true;
        }

        string fullA = NormalizeFullForFileComparison(pathA!);
        string fullB = NormalizeFullForFileComparison(pathB!);
        if (string.Equals(fullA, fullB, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.Equals(fullA, fullB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!File.Exists(pathA!) || !File.Exists(pathB!))
        {
            return false;
        }

        return HaveUniquePhysicalCaseComponents(pathA!, pathB!);
    }

    /// <summary>
    /// Compares two directory paths using exact physical identity (exact match first; case-insensitive
    /// match only when both directories exist on disk and every case-differing component maps to a
    /// single physical entry).
    /// </summary>
    public static bool DirectoryPathsEqual(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        string na = NormalizeForFileComparison(a!).TrimEnd('/');
        string nb = NormalizeForFileComparison(b!).TrimEnd('/');
        if (string.Equals(na, nb, StringComparison.Ordinal))
        {
            return true;
        }

        string fa = NormalizeFullForFileComparison(a!).TrimEnd('/');
        string fb = NormalizeFullForFileComparison(b!).TrimEnd('/');
        if (string.Equals(fa, fb, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.Equals(fa, fb, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Directory.Exists(a!) || !Directory.Exists(b!))
        {
            return false;
        }

        return HaveUniquePhysicalCaseComponents(a!, b!);
    }

    /// <summary>
    /// Looks up <paramref name="path"/> in <paramref name="map"/> preferring exact-case match first.
    /// Falls back to a case-insensitive match ONLY when <see cref="AreSameFilePath"/> confirms the
    /// candidate refers to the same physical file and the candidate key is not already claimed by
    /// another distinct path in <paramref name="claimedExactKeys"/>.
    /// </summary>
    public static bool TryGetValue<TValue>(
        IReadOnlyDictionary<string, TValue>? map,
        string path,
        out TValue? value,
        out string? matchedKey,
        IReadOnlySet<string>? claimedExactKeys = null)
        where TValue : class
    {
        value = null;
        matchedKey = null;
        if (map is null || map.Count == 0 || string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (map.TryGetValue(path, out TValue? exact))
        {
            value = exact;
            matchedKey = path;
            return true;
        }

        string normExact = NormalizeForFileComparison(path);
        string fullExact = NormalizeFullForFileComparison(path);
        foreach (KeyValuePair<string, TValue> kvp in map)
        {
            string kNorm = NormalizeForFileComparison(kvp.Key);
            if (string.Equals(kNorm, normExact, StringComparison.Ordinal) ||
                string.Equals(NormalizeFullForFileComparison(kvp.Key), fullExact, StringComparison.Ordinal))
            {
                value = kvp.Value;
                matchedKey = kvp.Key;
                return true;
            }
        }

        foreach (KeyValuePair<string, TValue> kvp in map)
        {
            string kFull = NormalizeFullForFileComparison(kvp.Key);
            if (!string.Equals(kFull, fullExact, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (claimedExactKeys is not null &&
                (claimedExactKeys.Contains(kvp.Key) || claimedExactKeys.Contains(kFull)))
            {
                continue;
            }

            if (!AreSameFilePath(path, kvp.Key))
            {
                continue;
            }

            value = kvp.Value;
            matchedKey = kvp.Key;
            return true;
        }

        return false;
    }

    public static bool TryGetValue<TValue>(
        IReadOnlyDictionary<string, TValue>? map,
        string path,
        out TValue? value,
        IReadOnlySet<string>? claimedExactKeys = null)
        where TValue : class
    {
        bool found = TryGetValue(map, path, out value, out string? matchedKey, claimedExactKeys);
        _ = matchedKey;
        return found;
    }

    public static bool ContainsDirectory(IReadOnlyCollection<string> directories, string candidate)
    {
        if (directories.Count == 0 || string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        if (directories is IReadOnlySet<string> set && set.Contains(candidate))
        {
            return true;
        }

        foreach (string dir in directories)
        {
            if (DirectoryPathsEqual(dir, candidate))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsSameFilePath(IReadOnlyCollection<string> paths, string candidate)
    {
        if (paths.Count == 0 || string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        if (paths is IReadOnlySet<string> set && set.Contains(candidate))
        {
            return true;
        }

        foreach (string existing in paths)
        {
            if (AreSameFilePath(existing, candidate))
            {
                return true;
            }
        }

        return false;
    }

    public static string NormalizeForFileComparison(string path)
    {
        string norm = NormalizeExact(path);
        if (OperatingSystem.IsWindows() && norm.Length >= 2 && norm[1] == ':' && char.IsAsciiLetterLower(norm[0]))
        {
            norm = char.ToUpperInvariant(norm[0]) + norm.Substring(1);
        }

        return norm;
    }

    public static string NormalizeFullForFileComparison(string path) =>
        NormalizeForFileComparison(NormalizeFullExact(path));

    private static bool HaveUniquePhysicalCaseComponents(string pathA, string pathB)
    {
        string fullOsA;
        string fullOsB;
        try
        {
            fullOsA = Path.GetFullPath(pathA).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            fullOsB = Path.GetFullPath(pathB).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return false;
        }

        string? rootA = Path.GetPathRoot(fullOsA);
        string? rootB = Path.GetPathRoot(fullOsB);
        if (string.IsNullOrEmpty(rootA) ||
            string.IsNullOrEmpty(rootB) ||
            !string.Equals(rootA, rootB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string remA = fullOsA.Length > rootA!.Length ? fullOsA.Substring(rootA.Length) : string.Empty;
        string remB = fullOsB.Length > rootB!.Length ? fullOsB.Substring(rootB.Length) : string.Empty;
        string[] partsA = remA.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        string[] partsB = remB.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        if (partsA.Length != partsB.Length)
        {
            return false;
        }

        string currentDir = rootA;
        for (int i = 0; i < partsA.Length; i++)
        {
            if (!string.Equals(partsA[i], partsB[i], StringComparison.Ordinal))
            {
                if (!string.Equals(partsA[i], partsB[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                try
                {
                    int matches = 0;
                    foreach (string entry in Directory.EnumerateFileSystemEntries(currentDir))
                    {
                        string name = Path.GetFileName(entry);
                        if (string.Equals(name, partsA[i], StringComparison.OrdinalIgnoreCase))
                        {
                            matches++;
                            if (matches > 1)
                            {
                                return false;
                            }
                        }
                    }

                    if (matches != 1)
                    {
                        return false;
                    }
                }
                catch
                {
                    return false;
                }
            }

            currentDir = Path.Combine(currentDir, partsA[i]);
        }

        return true;
    }

    /// <summary>
    /// Case-insensitive-bucketed set checking physical path aliasing (<see cref="AreSameFilePath"/>)
    /// only within matching buckets (O(1) amortized for unique paths).
    /// </summary>
    internal sealed class PhysicalPathSet
    {
        private readonly Dictionary<string, List<string>> _buckets = new(StringComparer.OrdinalIgnoreCase);

        public bool Contains(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string fullKey = NormalizeFullForFileComparison(path);
            if (!_buckets.TryGetValue(fullKey, out List<string>? bucket))
            {
                return false;
            }

            for (int i = 0; i < bucket.Count; i++)
            {
                if (AreSameFilePath(bucket[i], path))
                {
                    return true;
                }
            }

            return false;
        }

        public bool Add(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string fullKey = NormalizeFullForFileComparison(path);
            if (_buckets.TryGetValue(fullKey, out List<string>? bucket))
            {
                for (int i = 0; i < bucket.Count; i++)
                {
                    if (AreSameFilePath(bucket[i], path))
                    {
                        return false;
                    }
                }

                bucket.Add(path);
                return true;
            }

            _buckets[fullKey] = new List<string>(1) { path };
            return true;
        }
    }
}
