using System.Text;
using System.Xml.Linq;

namespace Ravia.Cli.Commands;

/// <summary>
/// Evaluates <c>&lt;EnableDefaultRaviaStylesheetItems&gt;</c>, <c>&lt;RaviaStylesheet&gt;</c>, and
/// <c>&lt;AdditionalFiles&gt;</c> <c>Include</c>/<c>Exclude</c>/<c>Remove</c> directives using two-pass MSBuild
/// property-then-item evaluation (including <c>&lt;Choose&gt;</c>/<c>&lt;When&gt;</c>/<c>&lt;Otherwise&gt;</c>,
/// <c>$(Prop)</c> expansion, <c>Exists(...)</c>, boolean/comparison <c>Condition</c> attributes, and separate
/// <c>RaviaStylesheet</c> target-time projection into <c>AdditionalFiles</c>) so <c>ravia styles init</c> and
/// <c>ravia schema</c> match <c>Ravia.Compiler.props</c>.
/// </summary>
internal sealed class StylesProjectConfig
{
    private enum ConditionResult : byte
    {
        True = 0,
        False = 1,
        Unknown = 2,
    }

    private readonly record struct ItemRule(bool IsRemove, string Pattern, string[]? Excludes);

    private sealed class EvalState
    {
        public readonly string ProjectDir;
        public readonly Dictionary<string, string> Properties = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> UnknownProperties = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<XElement, XElement?> SelectedChooseBranches = new(ReferenceEqualityComparer.Instance);
        public readonly HashSet<string> AssumedExistingFiles;
        public readonly HashSet<string> AssumedExistingDirectories;
        public readonly List<ItemRule> RaviaStylesheetRules = new();
        public readonly List<ItemRule> AdditionalFilesRules = new();
        public bool EnableDefaultsEverSetFalse;

        public EvalState(
            string csprojPath,
            string projectDir,
            IReadOnlySet<string>? assumedExistingFiles,
            IReadOnlySet<string>? assumedExistingDirectories,
            bool? forceCaseSensitive)
        {
            ProjectDir = Path.GetFullPath(projectDir);
            bool isCaseSensitive = forceCaseSensitive ?? DetectDirectoryCaseSensitivity(ProjectDir, csprojPath);
            StringComparer pathComparer = isCaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            AssumedExistingFiles = NormalizeAssumedPaths(assumedExistingFiles, ProjectDir, pathComparer);
            AssumedExistingDirectories = NormalizeAssumedPaths(assumedExistingDirectories, ProjectDir, pathComparer);
            string projectDirNoSlash = ProjectDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string csprojFull = Path.GetFullPath(csprojPath);
            string thisFileDir = (Path.GetDirectoryName(csprojFull) ?? projectDirNoSlash)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            Properties["MSBuildProjectDirectory"] = projectDirNoSlash;
            Properties["MSBuildThisFileDirectory"] = thisFileDir;
            Properties["MSBuildProjectFullPath"] = csprojFull;
            Properties["MSBuildProjectFile"] = Path.GetFileName(csprojFull);
            Properties["MSBuildProjectName"] = Path.GetFileNameWithoutExtension(csprojFull);
            Properties["MSBuildProjectExtension"] = Path.GetExtension(csprojFull);
            Properties["ProjectDir"] = projectDirNoSlash + Path.DirectorySeparatorChar;
        }

        public void MarkPropertyUnknown(string propName)
        {
            Properties.Remove(propName);
            UnknownProperties.Add(propName);
        }

        private static HashSet<string> NormalizeAssumedPaths(
            IReadOnlySet<string>? paths,
            string projectDir,
            StringComparer comparer)
        {
            var set = new HashSet<string>(comparer);
            if (paths is null || paths.Count == 0) return set;
            foreach (string raw in paths)
            {
                if (TryNormalizeFsPath(raw, projectDir, out string normalized)) set.Add(normalized);
            }
            return set;
        }
    }

    public static StylesProjectConfig Default { get; } = new(true, [], []);

    private readonly List<ItemRule> _raviaStylesheetRules;
    private readonly List<ItemRule> _additionalFilesRules;

    private StylesProjectConfig(bool enableDefaultStylesheetItems, List<ItemRule> raviaStylesheetRules, List<ItemRule> additionalFilesRules)
    {
        EnableDefaultStylesheetItems = enableDefaultStylesheetItems;
        _raviaStylesheetRules = raviaStylesheetRules;
        _additionalFilesRules = additionalFilesRules;
    }

    public bool EnableDefaultStylesheetItems { get; }

    internal static bool DetectDirectoryCaseSensitivity(string projectDir, string? knownExistingFilePath = null)
    {
        bool osDefault = !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS();
        try
        {
            string? probePath = !string.IsNullOrWhiteSpace(knownExistingFilePath) && File.Exists(knownExistingFilePath)
                ? Path.GetFullPath(knownExistingFilePath)
                : null;
            string? dir = probePath is not null ? Path.GetDirectoryName(probePath) : null;
            string? fileName = probePath is not null ? Path.GetFileName(probePath) : null;
            string? toggledName = null;

            if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(fileName) && TryToggleOneAsciiLetter(fileName, out string initialToggled))
            {
                toggledName = initialToggled;
            }
            else if (!string.IsNullOrWhiteSpace(projectDir) && Directory.Exists(projectDir))
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(projectDir))
                {
                    string entryName = Path.GetFileName(entry);
                    if (TryToggleOneAsciiLetter(entryName, out string entryToggled))
                    {
                        dir = Path.GetDirectoryName(entry);
                        fileName = entryName;
                        toggledName = entryToggled;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(toggledName)) return osDefault;

            string toggledPath = Path.Combine(dir, toggledName);
            if (!File.Exists(toggledPath) && !Directory.Exists(toggledPath)) return true;

            int ciMatches = 0;
            foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
            {
                if (string.Equals(Path.GetFileName(entry), fileName, StringComparison.OrdinalIgnoreCase) && ++ciMatches >= 2)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return osDefault;
        }
    }

    private static bool TryToggleOneAsciiLetter(string name, out string toggled)
    {
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
            {
                char[] chars = name.ToCharArray();
                chars[i] = c is >= 'a' and <= 'z' ? (char)(c - 32) : (char)(c + 32);
                toggled = new string(chars);
                return true;
            }
        }

        toggled = string.Empty;
        return false;
    }

    public static string? FindPrimaryCsproj(string projectDir)
    {
        if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir)) return null;
        string[] csprojs;
        try { csprojs = Directory.GetFiles(projectDir, "*.csproj", SearchOption.TopDirectoryOnly); }
        catch { return null; }

        if (csprojs.Length <= 1) return csprojs.Length == 1 ? csprojs[0] : null;
        Array.Sort(csprojs, StringComparer.OrdinalIgnoreCase);
        return csprojs.FirstOrDefault(static p =>
                   !p.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase) &&
                   !p.EndsWith(".Web.csproj", StringComparison.OrdinalIgnoreCase))
               ?? csprojs[0];
    }

    public static StylesProjectConfig Load(
        string? csprojPath,
        string projectDir,
        IReadOnlySet<string>? assumedExistingFiles = null,
        IReadOnlySet<string>? assumedExistingDirectories = null,
        bool? forceCaseSensitive = null)
    {
        if (string.IsNullOrWhiteSpace(csprojPath) || !File.Exists(csprojPath)) return Default;
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            if (doc.Root is null) return Default;

            var state = new EvalState(csprojPath, projectDir, assumedExistingFiles, assumedExistingDirectories, forceCaseSensitive);
            EvaluatePass(doc.Root, state, isPropertiesPass: true);
            EvaluatePass(doc.Root, state, isPropertiesPass: false);

            bool enableDefaults = true;
            if (state.Properties.TryGetValue("EnableDefaultRaviaStylesheetItems", out string? rawEnable))
            {
                if (string.Equals(rawEnable, "false", StringComparison.OrdinalIgnoreCase)) enableDefaults = false;
            }
            else if (state.EnableDefaultsEverSetFalse && state.UnknownProperties.Contains("EnableDefaultRaviaStylesheetItems"))
            {
                enableDefaults = false;
            }

            return new StylesProjectConfig(enableDefaults, state.RaviaStylesheetRules, state.AdditionalFilesRules);
        }
        catch { return Default; }
    }

    private static bool IsElement(XElement el, string localName) =>
        string.Equals(el.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase);

    private static void EvaluatePass(XElement container, EvalState state, bool isPropertiesPass)
    {
        foreach (XElement child in container.Elements())
        {
            if (IsElement(child, "Target"))
            {
                continue;
            }

            if (IsElement(child, "Choose"))
            {
                EvaluateChoose(child, state, isPropertiesPass);
                continue;
            }

            if (isPropertiesPass && IsElement(child, "PropertyGroup"))
            {
                ConditionResult groupCond = EvaluateSingleCondition((string?)child.Attribute("Condition"), state);
                if (groupCond == ConditionResult.True)
                {
                    foreach (XElement propEl in child.Elements())
                    {
                        EvaluatePropertyElement(propEl, state);
                    }
                }
                else if (groupCond == ConditionResult.Unknown)
                {
                    MarkSubtreePropertiesUnknown(child, state);
                }
            }
            else if (!isPropertiesPass && IsElement(child, "ItemGroup"))
            {
                if (EvaluateSingleCondition((string?)child.Attribute("Condition"), state) == ConditionResult.True)
                {
                    foreach (XElement itemEl in child.Elements())
                    {
                        EvaluateItemElement(itemEl, state);
                    }
                }
            }
        }
    }

    private static void EvaluateChoose(XElement chooseEl, EvalState state, bool isPropertiesPass)
    {
        if (!isPropertiesPass)
        {
            if (state.SelectedChooseBranches.TryGetValue(chooseEl, out XElement? selectedBranch) &&
                selectedBranch is not null)
            {
                EvaluatePass(selectedBranch, state, isPropertiesPass: false);
            }

            return;
        }

        state.SelectedChooseBranches[chooseEl] = null;
        bool taken = false;
        bool unknownEncountered = false;

        foreach (XElement branch in chooseEl.Elements())
        {
            bool isWhen = IsElement(branch, "When");
            bool isOtherwise = !isWhen && IsElement(branch, "Otherwise");
            if (!isWhen && !isOtherwise)
            {
                continue;
            }

            if (taken)
            {
                continue;
            }

            if (unknownEncountered)
            {
                MarkSubtreePropertiesUnknown(branch, state);
                continue;
            }

            ConditionResult cond = isWhen
                ? EvaluateSingleCondition((string?)branch.Attribute("Condition"), state)
                : ConditionResult.True;

            if (cond == ConditionResult.True)
            {
                state.SelectedChooseBranches[chooseEl] = branch;
                EvaluatePass(branch, state, isPropertiesPass: true);
                taken = true;
            }
            else if (cond == ConditionResult.Unknown)
            {
                MarkSubtreePropertiesUnknown(branch, state);
                unknownEncountered = true;
            }
        }
    }

    private static void EvaluatePropertyElement(XElement propEl, EvalState state)
    {
        string propName = propEl.Name.LocalName;
        string? rawCond = (string?)propEl.Attribute("Condition");
        ConditionResult cond = EvaluateSingleCondition(rawCond, state);
        if (cond == ConditionResult.False)
        {
            return;
        }

        bool isSelfDefaultGuard =
            cond == ConditionResult.Unknown &&
            !state.Properties.ContainsKey(propName) &&
            !state.UnknownProperties.Contains(propName) &&
            IsEmptyPropertyDefaultGuard(rawCond, propName);

        if (cond != ConditionResult.True && !isSelfDefaultGuard)
        {
            state.MarkPropertyUnknown(propName);
            return;
        }

        if (TryExpandProperties(propEl.Value.Trim().AsSpan(), state, out string expandedValue))
        {
            state.UnknownProperties.Remove(propName);
            state.Properties[propName] = expandedValue;
            if (string.Equals(propName, "EnableDefaultRaviaStylesheetItems", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(expandedValue, "false", StringComparison.OrdinalIgnoreCase))
                {
                    state.EnableDefaultsEverSetFalse = true;
                }
                else if (string.Equals(expandedValue, "true", StringComparison.OrdinalIgnoreCase))
                {
                    state.EnableDefaultsEverSetFalse = false;
                }
            }
        }
        else
        {
            state.MarkPropertyUnknown(propName);
        }
    }

    private static void MarkSubtreePropertiesUnknown(XElement container, EvalState state)
    {
        if (IsElement(container, "PropertyGroup"))
        {
            foreach (XElement propEl in container.Elements())
            {
                state.MarkPropertyUnknown(propEl.Name.LocalName);
            }

            return;
        }

        foreach (XElement child in container.Elements())
        {
            if (IsElement(child, "PropertyGroup") ||
                IsElement(child, "Choose") ||
                IsElement(child, "When") ||
                IsElement(child, "Otherwise"))
            {
                MarkSubtreePropertiesUnknown(child, state);
            }
        }
    }

    private static void EvaluateItemElement(XElement el, EvalState state)
    {
        bool isRaviaStylesheet = IsElement(el, "RaviaStylesheet");
        bool isAdditionalFiles = !isRaviaStylesheet && IsElement(el, "AdditionalFiles");
        if ((!isRaviaStylesheet && !isAdditionalFiles) ||
            EvaluateSingleCondition((string?)el.Attribute("Condition"), state) != ConditionResult.True)
        {
            return;
        }

        List<ItemRule> targetRules = isRaviaStylesheet ? state.RaviaStylesheetRules : state.AdditionalFilesRules;

        string? removeSpec = (string?)el.Attribute("Remove");
        if (!string.IsNullOrWhiteSpace(removeSpec))
        {
            foreach (string pat in SplitSpecs(removeSpec, state))
            {
                targetRules.Add(new ItemRule(IsRemove: true, Pattern: pat, Excludes: null));
            }
        }

        string? includeSpec = (string?)el.Attribute("Include");
        if (!string.IsNullOrWhiteSpace(includeSpec))
        {
            string? excludeSpec = (string?)el.Attribute("Exclude");
            string[]? excludes = !string.IsNullOrWhiteSpace(excludeSpec)
                ? SplitSpecs(excludeSpec, state).ToArray()
                : null;

            foreach (string pat in SplitSpecs(includeSpec, state))
            {
                targetRules.Add(new ItemRule(IsRemove: false, Pattern: pat, Excludes: excludes));
            }
        }
    }

    /// <summary>
    /// Returns <c>true</c> when a project-root <c>Styles/*.ravia.css</c> relative path (forward slashes)
    /// is effectively included for <c>RaviaStylesheetGenerator</c>, matching <c>Ravia.Compiler.props</c>:
    /// remaining <c>RaviaStylesheet</c> items are projected into <c>AdditionalFiles</c> at target time,
    /// so <c>&lt;AdditionalFiles Remove="..." /&gt;</c> alone does not exclude a default <c>RaviaStylesheet</c>.
    /// </summary>
    public bool IsStylesheetIncluded(string relativePath)
    {
        string norm = NormalizeRelativePath(relativePath);
        if (EvaluateRules(_raviaStylesheetRules, norm, EnableDefaultStylesheetItems && IsTopLevelStylesheetPath(norm)))
        {
            return true;
        }

        return EvaluateRules(_additionalFilesRules, norm, initialIncluded: false);
    }

    /// <summary>
    /// Returns <c>true</c> when a project-root theme file (e.g. <c>ravia.theme.css</c> or <c>ravia.theme.json</c>)
    /// is not explicitly removed via <c>&lt;AdditionalFiles Remove="..." /&gt;</c>.
    /// </summary>
    public bool IsThemeFileIncluded(string fileName) =>
        EvaluateRules(_additionalFilesRules, NormalizeRelativePath(fileName), initialIncluded: true);

    public List<string> EnumerateEffectiveStylesheets(string projectDir)
    {
        var result = new List<string>();
        string stylesDir = Path.Combine(projectDir, "Styles");
        if (!Directory.Exists(stylesDir))
        {
            return result;
        }

        string[] candidates;
        try
        {
            candidates = Directory.GetFiles(stylesDir, "*.ravia.css", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return result;
        }

        Array.Sort(candidates, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < candidates.Length; i++)
        {
            string filePath = candidates[i];
            if (IsStylesheetIncluded("Styles/" + Path.GetFileName(filePath)))
            {
                result.Add(filePath);
            }
        }

        return result;
    }

    private static bool EvaluateRules(List<ItemRule> rules, string normalizedPath, bool initialIncluded)
    {
        bool included = initialIncluded;
        for (int i = 0; i < rules.Count; i++)
        {
            ItemRule rule = rules[i];
            if (!MatchesMsBuildGlob(normalizedPath, rule.Pattern))
            {
                continue;
            }

            if (rule.IsRemove)
            {
                included = false;
            }
            else if (!MatchesAnyExclude(normalizedPath, rule.Excludes))
            {
                included = true;
            }
        }

        return included;
    }

    private static bool IsEmptyPropertyDefaultGuard(string? rawCondition, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(rawCondition))
        {
            return false;
        }

        string trimmed = rawCondition.Trim();
        return string.Equals(trimmed, $"'$({propertyName})' == ''", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, $"'$({propertyName})'==''", StringComparison.OrdinalIgnoreCase);
    }

    private static ConditionResult EvaluateSingleCondition(string? rawCondition, EvalState state) =>
        string.IsNullOrWhiteSpace(rawCondition)
            ? ConditionResult.True
            : EvaluateConditionSpan(rawCondition.AsSpan().Trim(), state);

    private static ConditionResult EvaluateConditionSpan(ReadOnlySpan<char> expr, EvalState state)
    {
        expr = UnwrapOuterParens(expr.Trim());
        if (expr.IsEmpty)
        {
            return ConditionResult.True;
        }

        if (TrySplitTopLevelLogical(expr, "or", out ReadOnlySpan<char> orLeft, out ReadOnlySpan<char> orRight))
        {
            return CombineOr(EvaluateConditionSpan(orLeft, state), EvaluateConditionSpan(orRight, state));
        }

        if (TrySplitTopLevelLogical(expr, "and", out ReadOnlySpan<char> andLeft, out ReadOnlySpan<char> andRight))
        {
            return CombineAnd(EvaluateConditionSpan(andLeft, state), EvaluateConditionSpan(andRight, state));
        }

        if (expr[0] == '!')
        {
            return Negate(EvaluateConditionSpan(expr[1..], state));
        }

        if (TrySplitComparison(expr, out ReadOnlySpan<char> lhs, out ReadOnlySpan<char> rhs, out bool isEquals))
        {
            if (!TryResolveAtom(lhs, state, out string leftVal) || !TryResolveAtom(rhs, state, out string rightVal))
            {
                return ConditionResult.Unknown;
            }

            bool equal = string.Equals(leftVal, rightVal, StringComparison.OrdinalIgnoreCase);
            return (isEquals ? equal : !equal) ? ConditionResult.True : ConditionResult.False;
        }

        if (TryEvaluateExists(expr, state, out ConditionResult existsResult))
        {
            return existsResult;
        }

        if (!TryResolveAtom(expr, state, out string lit))
        {
            return ConditionResult.Unknown;
        }

        if (string.Equals(lit, "true", StringComparison.OrdinalIgnoreCase))
        {
            return ConditionResult.True;
        }

        return string.Equals(lit, "false", StringComparison.OrdinalIgnoreCase)
            ? ConditionResult.False
            : ConditionResult.Unknown;
    }

    private static bool TryEvaluateExists(ReadOnlySpan<char> expr, EvalState state, out ConditionResult result)
    {
        result = ConditionResult.Unknown;
        if (expr.Length < 8 ||
            !expr.StartsWith("Exists(", StringComparison.OrdinalIgnoreCase) ||
            expr[^1] != ')' ||
            !ParensWrapToEnd(expr, openIdx: 6))
        {
            return false;
        }

        if (!TryResolveAtom(expr[7..^1].Trim(), state, out string expandedPath))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(expandedPath))
        {
            result = ConditionResult.False;
            return true;
        }

        string nativePath = expandedPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        string candidate = Path.IsPathRooted(nativePath) ? nativePath : Path.Combine(state.ProjectDir, nativePath);
        bool assumedExists = TryNormalizeFsPath(candidate, state.ProjectDir, out string normalizedCandidate) &&
            (state.AssumedExistingFiles.Contains(normalizedCandidate) ||
             state.AssumedExistingDirectories.Contains(normalizedCandidate));
        result = (File.Exists(candidate) || Directory.Exists(candidate) || assumedExists)
            ? ConditionResult.True
            : ConditionResult.False;
        return true;
    }

    private static bool TryNormalizeFsPath(string rawPath, string projectDir, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        try
        {
            string native = rawPath.Trim()
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.IsPathRooted(native) ? native : Path.Combine(projectDir, native));
            string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            normalized = trimmed.Length > 0 ? trimmed : full;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryResolveAtom(ReadOnlySpan<char> rawAtom, EvalState state, out string resolved)
    {
        rawAtom = rawAtom.Trim();
        bool wasQuoted = rawAtom.Length >= 2 && rawAtom[0] == '\'' && rawAtom[^1] == '\'';
        ReadOnlySpan<char> unquoted = wasQuoted ? rawAtom[1..^1] : rawAtom;

        if (!TryExpandProperties(unquoted, state, out resolved))
        {
            return false;
        }

        if (!wasQuoted && resolved.Contains('(', StringComparison.Ordinal))
        {
            resolved = string.Empty;
            return false;
        }

        return true;
    }

    private static bool TryExpandProperties(ReadOnlySpan<char> input, EvalState state, out string expanded)
    {
        if (input.IndexOf("@(".AsSpan(), StringComparison.Ordinal) >= 0 ||
            input.IndexOf("%(".AsSpan(), StringComparison.Ordinal) >= 0)
        {
            expanded = string.Empty;
            return false;
        }

        if (input.IndexOf("$(".AsSpan(), StringComparison.Ordinal) < 0)
        {
            expanded = input.ToString();
            return true;
        }

        var sb = new StringBuilder(input.Length);
        int i = 0;
        while (i < input.Length)
        {
            if (i + 1 < input.Length && input[i] == '$' && input[i + 1] == '(')
            {
                int nameStart = i + 2;
                int closeIdx = -1;
                for (int j = nameStart; j < input.Length; j++)
                {
                    if (input[j] == '(')
                    {
                        expanded = string.Empty;
                        return false;
                    }

                    if (input[j] == ')')
                    {
                        closeIdx = j;
                        break;
                    }
                }

                if (closeIdx < 0)
                {
                    expanded = string.Empty;
                    return false;
                }

                string propName = input.Slice(nameStart, closeIdx - nameStart).Trim().ToString();
                if (propName.Length == 0 ||
                    state.UnknownProperties.Contains(propName) ||
                    !state.Properties.TryGetValue(propName, out string? propVal))
                {
                    expanded = string.Empty;
                    return false;
                }

                sb.Append(propVal);
                i = closeIdx + 1;
            }
            else
            {
                sb.Append(input[i]);
                i++;
            }
        }

        expanded = sb.ToString();
        return true;
    }

    private static bool ParensWrapToEnd(ReadOnlySpan<char> expr, int openIdx)
    {
        int depth = 0;
        bool inQuote = false;
        for (int i = openIdx; i < expr.Length; i++)
        {
            char c = expr[i];
            if (c == '\'')
            {
                inQuote = !inQuote;
            }
            else if (!inQuote)
            {
                if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0 && i < expr.Length - 1)
                    {
                        return false;
                    }
                }
            }
        }

        return depth == 0;
    }

    private static ReadOnlySpan<char> UnwrapOuterParens(ReadOnlySpan<char> expr)
    {
        while (expr.Length >= 2 && expr[0] == '(' && expr[^1] == ')' && ParensWrapToEnd(expr, openIdx: 0))
        {
            expr = expr[1..^1].Trim();
        }

        return expr;
    }

    private static bool AdvanceTopLevelScan(char c, ref int depth, ref bool inQuote)
    {
        if (c == '\'') { inQuote = !inQuote; return false; }
        if (inQuote) return false;
        if (c == '(') { depth++; return false; }
        if (c == ')') { depth--; return false; }
        return depth == 0;
    }

    private static bool TrySplitTopLevelLogical(
        ReadOnlySpan<char> expr,
        string keyword,
        out ReadOnlySpan<char> left,
        out ReadOnlySpan<char> right)
    {
        int depth = 0;
        bool inQuote = false;
        int kLen = keyword.Length;
        for (int i = 0; i <= expr.Length - kLen; i++)
        {
            if (!AdvanceTopLevelScan(expr[i], ref depth, ref inQuote))
            {
                continue;
            }

            if (i > 0 && (char.IsWhiteSpace(expr[i - 1]) || expr[i - 1] is ')' or '\'') &&
                i + kLen < expr.Length && (char.IsWhiteSpace(expr[i + kLen]) || expr[i + kLen] is '(' or '!' or '\'') &&
                expr.Slice(i, kLen).Equals(keyword.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                left = expr[..i].Trim();
                right = expr[(i + kLen)..].Trim();
                return true;
            }
        }

        left = default;
        right = default;
        return false;
    }

    private static bool TrySplitComparison(
        ReadOnlySpan<char> expr,
        out ReadOnlySpan<char> lhs,
        out ReadOnlySpan<char> rhs,
        out bool isEquals)
    {
        int depth = 0;
        bool inQuote = false;
        for (int i = 0; i < expr.Length - 1; i++)
        {
            char c = expr[i];
            if (!AdvanceTopLevelScan(c, ref depth, ref inQuote))
            {
                continue;
            }

            if ((c == '=' || c == '!') && expr[i + 1] == '=')
            {
                lhs = expr[..i].Trim();
                rhs = expr[(i + 2)..].Trim();
                isEquals = c == '=';
                return true;
            }
        }

        lhs = default;
        rhs = default;
        isEquals = false;
        return false;
    }

    private static ConditionResult CombineAnd(ConditionResult a, ConditionResult b) => (a, b) switch
    {
        (ConditionResult.False, _) or (_, ConditionResult.False) => ConditionResult.False,
        (ConditionResult.True, ConditionResult.True) => ConditionResult.True,
        _ => ConditionResult.Unknown,
    };

    private static ConditionResult CombineOr(ConditionResult a, ConditionResult b) => (a, b) switch
    {
        (ConditionResult.True, _) or (_, ConditionResult.True) => ConditionResult.True,
        (ConditionResult.False, ConditionResult.False) => ConditionResult.False,
        _ => ConditionResult.Unknown,
    };

    private static ConditionResult Negate(ConditionResult r) => r switch
    {
        ConditionResult.True => ConditionResult.False,
        ConditionResult.False => ConditionResult.True,
        _ => ConditionResult.Unknown,
    };

    private static bool IsTopLevelStylesheetPath(string normalizedPath) =>
        normalizedPath.StartsWith("Styles/", StringComparison.OrdinalIgnoreCase) &&
        normalizedPath.EndsWith(".ravia.css", StringComparison.OrdinalIgnoreCase) &&
        normalizedPath.IndexOf('/', "Styles/".Length) < 0 &&
        normalizedPath.Length > "Styles/".Length + ".ravia.css".Length;

    private static bool MatchesAnyExclude(string normalizedPath, string[]? excludes)
    {
        if (excludes is null || excludes.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < excludes.Length; i++)
        {
            if (MatchesMsBuildGlob(normalizedPath, excludes[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> SplitSpecs(string rawSpec, EvalState state)
    {
        string normalizedProjectDir = state.ProjectDir.Replace('\\', '/').TrimEnd('/');
        bool allExpanded = TryExpandProperties(rawSpec.AsSpan(), state, out string expandedSpec);
        string[] rawParts = allExpanded
            ? [expandedSpec]
            : rawSpec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (int i = 0; i < rawParts.Length; i++)
        {
            string expanded = allExpanded
                ? expandedSpec
                : (TryExpandProperties(rawParts[i].AsSpan(), state, out string exp) ? exp : string.Empty);
            if (expanded.Length == 0)
            {
                continue;
            }

            foreach (string token in expanded.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryNormalizeSpecToken(token, normalizedProjectDir, out string normalized))
                {
                    yield return normalized;
                }
            }
        }
    }

    private static bool TryNormalizeSpecToken(string expandedToken, string normalizedProjectDir, out string normalized)
    {
        normalized = string.Empty;
        string slash = expandedToken.Replace('\\', '/');
        if (Path.IsPathRooted(slash))
        {
            string fullSlash = Path.GetFullPath(expandedToken).Replace('\\', '/');
            if (!fullSlash.StartsWith(normalizedProjectDir + "/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            slash = fullSlash[(normalizedProjectDir.Length + 1)..];
        }

        normalized = NormalizeRelativePath(slash);
        return normalized.Length > 0;
    }

    private static string NormalizeRelativePath(string path)
    {
        string s = path.Trim().Replace('\\', '/');
        while (s.StartsWith("./", StringComparison.Ordinal))
        {
            s = s[2..];
        }

        return s.TrimStart('/');
    }

    internal static bool MatchesMsBuildGlob(string normalizedPath, string normalizedPattern)
    {
        string[] pathSegs = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string[] patSegs = normalizedPattern.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return MatchSegments(pathSegs, 0, patSegs, 0);
    }

    private static bool MatchSegments(string[] path, int pi, string[] pat, int qi)
    {
        while (qi < pat.Length)
        {
            if (string.Equals(pat[qi], "**", StringComparison.Ordinal))
            {
                while (qi + 1 < pat.Length && string.Equals(pat[qi + 1], "**", StringComparison.Ordinal)) qi++;
                if (qi + 1 == pat.Length) return true;
                for (int k = pi; k <= path.Length; k++)
                {
                    if (MatchSegments(path, k, pat, qi + 1)) return true;
                }
                return false;
            }

            if (pi >= path.Length || !MatchSegmentWildcard(path[pi], pat[qi])) return false;
            pi++;
            qi++;
        }

        return pi == path.Length;
    }

    private static bool MatchSegmentWildcard(string text, string pattern)
    {
        int ti = 0, pi = 0, starIdx = -1, matchIdx = 0;
        while (ti < text.Length)
        {
            if (pi < pattern.Length && (pattern[pi] == '?' || char.ToUpperInvariant(pattern[pi]) == char.ToUpperInvariant(text[ti])))
            {
                ti++;
                pi++;
            }
            else if (pi < pattern.Length && pattern[pi] == '*')
            {
                starIdx = pi++;
                matchIdx = ti;
            }
            else if (starIdx >= 0)
            {
                pi = starIdx + 1;
                ti = ++matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (pi < pattern.Length && pattern[pi] == '*') pi++;
        return pi == pattern.Length;
    }
}
