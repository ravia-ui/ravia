using System.Collections;
using System.IO.Enumeration;
using System.Text;
using System.Xml.Linq;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Lightweight, condition- and import-aware MSBuild property evaluator used when MSBuild evaluation
/// is unavailable (<c>--no-msbuild</c> or pre-load discovery). Seeds valid environment-backed properties,
/// evaluates nearest implicit <c>Directory.Build.props</c> / <c>Directory.Build.targets</c>, explicit and
/// wildcard <c>&lt;Import&gt;</c> / <c>&lt;ImportGroup&gt;</c> chains (including
/// <c>$([MSBuild]::GetPathOfFileAbove(...))</c>), <c>&lt;PropertyGroup&gt;</c>, and
/// <c>&lt;Choose&gt;/&lt;When&gt;/&lt;Otherwise&gt;</c> in MSBuild document order under Debug defaults.
/// </summary>
internal static class FallbackMsBuildEvaluator
{
    public static (string? RootNamespace, string? PreferredTfm, bool IsMultiTargeted) EvaluateProjectProperties(
        string? projectFile,
        string projectDir)
    {
        string projectName = projectFile is not null
            ? Path.GetFileNameWithoutExtension(projectFile)
            : Path.GetFileName(projectDir);

        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        SeedEnvironmentProperties(props);

        // Reserved and design-time MSBuild properties take precedence over environment variables.
        props["MSBuildProjectName"] = projectName;
        props["MSBuildProjectDirectory"] = projectDir;
        props["MSBuildProjectFullPath"] = projectFile ?? Path.Combine(projectDir, projectName + ".csproj");
        if (!props.TryGetValue("OS", out string? existingOs) || string.IsNullOrWhiteSpace(existingOs))
        {
            props["OS"] = OperatingSystem.IsWindows() ? "Windows_NT" : "Unix";
        }

        props["DesignTimeBuild"] = "true";
        props["BuildingInsideVisualStudio"] = "true";

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Implicit nearest Directory.Build.props (MSBuild stops at the nearest file unless it explicitly imports another).
        string? nearestProps = FindNearestImplicitFile(projectDir, "Directory.Build.props");
        if (nearestProps is not null)
        {
            EvaluateXmlFile(nearestProps, props, visited);
        }

        // 2. Microsoft.NET.Sdk.props defaults Configuration, Platform, AssemblyName, and RootNamespace
        //    only when unset/empty, before the project body runs and preserving environment/props values.
        if (!props.TryGetValue("Configuration", out string? cfg) || string.IsNullOrWhiteSpace(cfg))
        {
            props["Configuration"] = "Debug";
        }

        if (!props.TryGetValue("Platform", out string? plat) || string.IsNullOrWhiteSpace(plat))
        {
            props["Platform"] = "AnyCPU";
        }

        string defaultRootNs = projectName.Replace(' ', '_');
        if (!props.TryGetValue("AssemblyName", out string? asm) || string.IsNullOrWhiteSpace(asm))
        {
            props["AssemblyName"] = projectName;
        }

        if (!props.TryGetValue("RootNamespace", out string? rns) || string.IsNullOrWhiteSpace(rns))
        {
            props["RootNamespace"] = defaultRootNs;
        }

        // 3. Project file body (and any explicit imports in document order).
        if (projectFile is not null && File.Exists(projectFile))
        {
            EvaluateXmlFile(projectFile, props, visited);
        }

        // 4. Implicit nearest Directory.Build.targets (evaluated after the project body).
        string? nearestTargets = FindNearestImplicitFile(projectDir, "Directory.Build.targets");
        if (nearestTargets is not null)
        {
            EvaluateXmlFile(nearestTargets, props, visited);
        }

        string? evaluatedRootNs = SanitizeEvaluatedValue(props.GetValueOrDefault("RootNamespace"));
        string? evaluatedTfm = SanitizeEvaluatedValue(props.GetValueOrDefault("TargetFramework"));
        string? evaluatedTfms = SanitizeEvaluatedValue(props.GetValueOrDefault("TargetFrameworks"));

        bool isMultiTargeted = string.IsNullOrWhiteSpace(evaluatedTfm) &&
            !string.IsNullOrWhiteSpace(evaluatedTfms);

        return (
            !string.IsNullOrWhiteSpace(evaluatedRootNs) ? evaluatedRootNs : defaultRootNs,
            ProjectDiscovery.SelectPreferredTargetFramework(evaluatedTfm, evaluatedTfms),
            isMultiTargeted);
    }

    internal static string? FindNearestImplicitFile(string startDir, string fileName)
    {
        string? dir = startDir;
        while (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            string candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    private static void SeedEnvironmentProperties(Dictionary<string, string> props)
    {
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key &&
                entry.Value is string value &&
                IsSimplePropertyName(key))
            {
                props[key] = value;
            }
        }
    }

    private static void EvaluateXmlFile(
        string xmlPath,
        Dictionary<string, string> props,
        HashSet<string> visited)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(xmlPath);
        }
        catch
        {
            return;
        }

        if (!File.Exists(fullPath) || !visited.Add(fullPath))
        {
            return;
        }

        string currentDir = Path.GetDirectoryName(fullPath) ?? string.Empty;
        string? prevDir = props.GetValueOrDefault("MSBuildThisFileDirectory");
        string? prevFull = props.GetValueOrDefault("MSBuildThisFileFullPath");
        string? prevFile = props.GetValueOrDefault("MSBuildThisFile");
        string? prevName = props.GetValueOrDefault("MSBuildThisFileName");
        string? prevExt = props.GetValueOrDefault("MSBuildThisFileExtension");

        props["MSBuildThisFileDirectory"] = EnsureTrailingSeparator(currentDir);
        props["MSBuildThisFileFullPath"] = fullPath;
        props["MSBuildThisFile"] = Path.GetFileName(fullPath);
        props["MSBuildThisFileName"] = Path.GetFileNameWithoutExtension(fullPath);
        props["MSBuildThisFileExtension"] = Path.GetExtension(fullPath);

        try
        {
            XDocument doc = XDocument.Load(fullPath);
            if (doc.Root is not null)
            {
                EvaluateContainerChildren(doc.Root, currentDir, props, visited);
            }
        }
        catch
        {
            // Ignore malformed or unreadable XML files.
        }
        finally
        {
            RestoreProperty(props, "MSBuildThisFileDirectory", prevDir);
            RestoreProperty(props, "MSBuildThisFileFullPath", prevFull);
            RestoreProperty(props, "MSBuildThisFile", prevFile);
            RestoreProperty(props, "MSBuildThisFileName", prevName);
            RestoreProperty(props, "MSBuildThisFileExtension", prevExt);
        }
    }

    private static void EvaluateContainerChildren(
        XElement container,
        string currentDir,
        Dictionary<string, string> props,
        HashSet<string> visited)
    {
        foreach (XElement child in container.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "PropertyGroup":
                    if (EvaluateConditionAttribute(child, currentDir, props))
                    {
                        EvaluatePropertyGroup(child, currentDir, props);
                    }

                    break;

                case "Import":
                    if (EvaluateConditionAttribute(child, currentDir, props))
                    {
                        EvaluateImport(child, currentDir, props, visited);
                    }

                    break;

                case "ImportGroup":
                    if (EvaluateConditionAttribute(child, currentDir, props))
                    {
                        foreach (XElement importChild in child.Elements())
                        {
                            if (importChild.Name.LocalName == "Import" &&
                                EvaluateConditionAttribute(importChild, currentDir, props))
                            {
                                EvaluateImport(importChild, currentDir, props, visited);
                            }
                        }
                    }

                    break;

                case "Choose":
                    EvaluateChoose(child, currentDir, props, visited);
                    break;
            }
        }
    }

    private static void EvaluatePropertyGroup(
        XElement group,
        string currentDir,
        Dictionary<string, string> props)
    {
        foreach (XElement el in group.Elements())
        {
            if (!EvaluateConditionAttribute(el, currentDir, props))
            {
                continue;
            }

            string propName = el.Name.LocalName;
            string rawValue = el.Value.Trim();
            string expanded = ExpandProperties(rawValue, props, currentDir, out _);
            props[propName] = expanded;
        }
    }

    private static void EvaluateImport(
        XElement importElement,
        string currentDir,
        Dictionary<string, string> props,
        HashSet<string> visited)
    {
        string? rawProject = importElement.Attribute("Project")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(rawProject))
        {
            return;
        }

        string expanded = ExpandProperties(rawProject!, props, currentDir, out bool hasUnknown);
        if (hasUnknown || string.IsNullOrWhiteSpace(expanded) || expanded.IndexOf("$(", StringComparison.Ordinal) >= 0)
        {
            return;
        }

        string[] specs = expanded.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < specs.Length; i++)
        {
            List<string> matches = ExpandImportPaths(specs[i], currentDir);
            for (int j = 0; j < matches.Count; j++)
            {
                EvaluateXmlFile(matches[j], props, visited);
            }
        }
    }

    private static List<string> ExpandImportPaths(string spec, string currentDir)
    {
        var results = new List<string>();
        string normalized = spec.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (normalized.IndexOf('*') < 0 && normalized.IndexOf('?') < 0)
        {
            try
            {
                string resolved = Path.GetFullPath(Path.Combine(currentDir, normalized));
                if (File.Exists(resolved))
                {
                    results.Add(resolved);
                }
            }
            catch
            {
                // Ignore malformed paths.
            }

            return results;
        }

        string root = Path.IsPathRooted(normalized) ? (Path.GetPathRoot(normalized) ?? string.Empty) : string.Empty;
        string remainder = normalized.Substring(root.Length);
        string[] segments = remainder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return results;
        }

        int firstWild = 0;
        while (firstWild < segments.Length &&
               segments[firstWild].IndexOf('*') < 0 &&
               segments[firstWild].IndexOf('?') < 0)
        {
            firstWild++;
        }

        string baseDir;
        try
        {
            string prefix = firstWild > 0 ? Path.Combine(segments[..firstWild]) : string.Empty;
            baseDir = root.Length > 0
                ? Path.GetFullPath(Path.Combine(root, prefix))
                : Path.GetFullPath(Path.Combine(currentDir, prefix));
        }
        catch
        {
            return results;
        }

        if (!Directory.Exists(baseDir))
        {
            return results;
        }

        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectWildcardMatches(baseDir, segments, firstWild, unique);
        results.AddRange(unique);
        results.Sort(static (a, b) =>
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a, b);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a, b);
        });
        return results;
    }

    private static void CollectWildcardMatches(
        string directory,
        string[] segments,
        int segmentIndex,
        HashSet<string> matches)
    {
        if (segmentIndex >= segments.Length)
        {
            return;
        }

        string seg = segments[segmentIndex];
        bool isLast = segmentIndex == segments.Length - 1;
        bool ignoreCase = !OperatingSystem.IsLinux();

        try
        {
            if (seg == "**")
            {
                if (isLast)
                {
                    foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        matches.Add(Path.GetFullPath(file));
                    }

                    return;
                }

                // `**` matches zero or more directory levels.
                CollectWildcardMatches(directory, segments, segmentIndex + 1, matches);
                foreach (string sub in Directory.EnumerateDirectories(directory))
                {
                    CollectWildcardMatches(sub, segments, segmentIndex, matches);
                }

                return;
            }

            if (isLast)
            {
                if (seg.IndexOf('*') < 0 && seg.IndexOf('?') < 0)
                {
                    string candidate = Path.GetFullPath(Path.Combine(directory, seg));
                    if (File.Exists(candidate))
                    {
                        matches.Add(candidate);
                    }
                }
                else
                {
                    foreach (string file in Directory.EnumerateFiles(directory))
                    {
                        if (FileSystemName.MatchesSimpleExpression(seg, Path.GetFileName(file), ignoreCase))
                        {
                            matches.Add(Path.GetFullPath(file));
                        }
                    }
                }

                return;
            }

            if (seg.IndexOf('*') < 0 && seg.IndexOf('?') < 0)
            {
                string next = Path.GetFullPath(Path.Combine(directory, seg));
                if (Directory.Exists(next))
                {
                    CollectWildcardMatches(next, segments, segmentIndex + 1, matches);
                }
            }
            else
            {
                foreach (string sub in Directory.EnumerateDirectories(directory))
                {
                    if (FileSystemName.MatchesSimpleExpression(seg, Path.GetFileName(sub), ignoreCase))
                    {
                        CollectWildcardMatches(sub, segments, segmentIndex + 1, matches);
                    }
                }
            }
        }
        catch
        {
            // Ignore unreadable directories during wildcard expansion.
        }
    }

    private static void EvaluateChoose(
        XElement chooseElement,
        string currentDir,
        Dictionary<string, string> props,
        HashSet<string> visited)
    {
        foreach (XElement branch in chooseElement.Elements())
        {
            if (branch.Name.LocalName == "When")
            {
                if (EvaluateConditionAttribute(branch, currentDir, props))
                {
                    EvaluateContainerChildren(branch, currentDir, props, visited);
                    return;
                }
            }
            else if (branch.Name.LocalName == "Otherwise")
            {
                EvaluateContainerChildren(branch, currentDir, props, visited);
                return;
            }
        }
    }

    internal static bool EvaluateConditionAttribute(
        XElement element,
        string currentDir,
        IReadOnlyDictionary<string, string> props)
    {
        string? condition = element.Attribute("Condition")?.Value;
        if (string.IsNullOrWhiteSpace(condition))
        {
            return true;
        }

        return EvaluateCondition(condition!, currentDir, props) == true;
    }

    internal static bool? EvaluateCondition(
        string condition,
        string currentDir,
        IReadOnlyDictionary<string, string> props)
    {
        var parser = new FallbackMsBuildConditionParser(condition, currentDir, props);
        return parser.Parse();
    }

    internal static string ExpandProperties(
        string input,
        IReadOnlyDictionary<string, string> props,
        string currentDir,
        out bool hasUnknownFunction)
    {
        hasUnknownFunction = false;
        if (input.IndexOf("$(", StringComparison.Ordinal) < 0)
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        int i = 0;
        while (i < input.Length)
        {
            if (i + 1 < input.Length && input[i] == '$' && input[i + 1] == '(')
            {
                int close = FindMatchingCloseParen(input, i + 2);
                if (close < 0)
                {
                    sb.Append(input, i, input.Length - i);
                    break;
                }

                string innerRaw = input.Substring(i + 2, close - (i + 2));
                string inner = ExpandProperties(innerRaw, props, currentDir, out bool nestedUnknown);
                if (nestedUnknown)
                {
                    hasUnknownFunction = true;
                }

                if (inner.StartsWith("[", StringComparison.Ordinal))
                {
                    if (TryEvaluatePropertyFunction(inner, currentDir, out string? fnResult))
                    {
                        sb.Append(fnResult);
                    }
                    else
                    {
                        hasUnknownFunction = true;
                        sb.Append("$(").Append(inner).Append(')');
                    }
                }
                else
                {
                    string propName = inner.Trim();
                    if (IsSimplePropertyName(propName))
                    {
                        if (props.TryGetValue(propName, out string? val))
                        {
                            sb.Append(val);
                        }

                        // Per MSBuild semantics, undefined simple properties expand to empty string.
                    }
                    else
                    {
                        hasUnknownFunction = true;
                        sb.Append("$(").Append(inner).Append(')');
                    }
                }

                i = close + 1;
            }
            else
            {
                sb.Append(input[i]);
                i++;
            }
        }

        return sb.ToString();
    }

    internal static int FindMatchingCloseParen(string text, int startAfterOpen)
    {
        int depth = 1;
        bool inSingleQuote = false;
        for (int i = startAfterOpen; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'')
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }

            if (inSingleQuote) continue;

            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }

        return -1;
    }

    private static bool TryEvaluatePropertyFunction(string expr, string currentDir, out string? result)
    {
        result = null;
        string trimmed = expr.Trim();
        if (!trimmed.StartsWith("[MSBuild]::", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = trimmed.Substring("[MSBuild]::".Length);
        int open = rest.IndexOf('(');
        if (open <= 0 || !rest.EndsWith(")", StringComparison.Ordinal))
        {
            return false;
        }

        string methodName = rest.Substring(0, open).Trim();
        string argText = rest.Substring(open + 1, rest.Length - open - 2);
        List<string>? args = ParseFunctionArgs(argText);
        if (args is null)
        {
            return false;
        }

        if (string.Equals(methodName, "IsOSPlatform", StringComparison.OrdinalIgnoreCase) && args.Count == 1)
        {
            string os = args[0];
            bool match =
                (string.Equals(os, "Windows", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows()) ||
                (string.Equals(os, "OSX", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsMacOS()) ||
                (string.Equals(os, "Linux", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsLinux()) ||
                (string.Equals(os, "FreeBSD", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsFreeBSD());
            result = match ? "true" : "false";
            return true;
        }

        if (string.Equals(methodName, "GetPathOfFileAbove", StringComparison.OrdinalIgnoreCase) && args.Count is 1 or 2)
        {
            string fileName = args[0];
            if (string.IsNullOrWhiteSpace(fileName))
            {
                result = string.Empty;
                return true;
            }

            string startDir = currentDir;
            if (args.Count == 2 && !string.IsNullOrWhiteSpace(args[1]))
            {
                string rawStart = args[1].Replace('\\', Path.DirectorySeparatorChar);
                try
                {
                    startDir = Path.GetFullPath(Path.Combine(currentDir, rawStart));
                }
                catch
                {
                    result = string.Empty;
                    return true;
                }
            }

            result = FindNearestImplicitFile(startDir, fileName) ?? string.Empty;
            return true;
        }

        return false;
    }

    private static List<string>? ParseFunctionArgs(string argText)
    {
        var args = new List<string>();
        int i = 0;
        while (i < argText.Length)
        {
            while (i < argText.Length && char.IsWhiteSpace(argText[i])) i++;
            if (i >= argText.Length) break;

            if (argText[i] is '\'' or '"')
            {
                char quote = argText[i++];
                int start = i;
                while (i < argText.Length && argText[i] != quote) i++;
                if (i >= argText.Length) return null;
                args.Add(argText.Substring(start, i - start));
                i++;
            }
            else
            {
                int start = i;
                while (i < argText.Length && argText[i] != ',') i++;
                args.Add(argText.Substring(start, i - start).Trim());
            }

            while (i < argText.Length && char.IsWhiteSpace(argText[i])) i++;
            if (i < argText.Length)
            {
                if (argText[i] != ',') return null;
                i++;
            }
        }

        return args;
    }

    private static bool IsSimplePropertyName(string name)
    {
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string? SanitizeEvaluatedValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value!.IndexOf("$(", StringComparison.Ordinal) < 0 ? value.Trim() : null;
    }

    private static string EnsureTrailingSeparator(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return string.Empty;
        char sep = Path.DirectorySeparatorChar;
        return dir.EndsWith(sep) || dir.EndsWith('/') || dir.EndsWith('\\') ? dir : dir + sep;
    }

    private static void RestoreProperty(Dictionary<string, string> props, string key, string? previousValue)
    {
        if (previousValue is null)
        {
            props.Remove(key);
        }
        else
        {
            props[key] = previousValue;
        }
    }
}
