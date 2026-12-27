using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal enum MsBuildConditionResult : byte
{
    True = 0,
    False = 1,
    Unknown = 2,
}

/// <summary>
/// Evaluates <c>.csproj</c> item membership (<c>EnableDefault*Items</c>, <c>DefaultItemExcludes</c>,
/// <c>Condition</c>, distinct <c>RaviaStylesheet</c>/<c>AdditionalFiles</c> groups matching
/// <c>Ravia.Compiler.props</c>, MSBuild globs, symlink containment, and nested project directory
/// boundaries) for stylesheets (<c>M10</c>/<c>M15</c>), themes, and cross-file rename markup (<c>H3</c>/<c>H8</c>).
/// </summary>
internal static class StylesheetProjectItemFilter
{
    public static ProjectItemMembership EvaluateStylesheetMembership(
        string? projectFile,
        string projectDir,
        bool throwOnIoError = false) =>
        Evaluate(ProjectItemKind.Stylesheet, projectFile, projectDir, throwOnIoError);

    public static ProjectItemMembership EvaluateMarkupMembership(
        string? projectFile,
        string projectDir,
        bool throwOnIoError = false) =>
        Evaluate(ProjectItemKind.Markup, projectFile, projectDir, throwOnIoError);

    public static ProjectItemMembership EvaluateThemeMembership(
        string? projectFile,
        string projectDir,
        bool throwOnIoError = false) =>
        Evaluate(ProjectItemKind.Theme, projectFile, projectDir, throwOnIoError);

    private static ProjectItemMembership Evaluate(
        ProjectItemKind kind,
        string? projectFile,
        string projectDir,
        bool throwOnIoError)
    {
        string normDir = string.IsNullOrWhiteSpace(projectDir)
            ? string.Empty
            : ProjectItemMembership.NormalizeFullPath(projectDir);
        bool enableDefaults = true;
        var defaultExcludes = new List<Regex>();
        var primaryRules = new List<ProjectItemMembership.ItemRule>();
        var secondaryRules = new List<ProjectItemMembership.ItemRule>();
        var literalIncludes = new List<string>();
        bool hasProjectFile = !string.IsNullOrWhiteSpace(projectFile) && File.Exists(projectFile);

        if (!hasProjectFile)
        {
            return new ProjectItemMembership(
                kind,
                normDir,
                enableDefaults,
                hasProjectFile: false,
                defaultExcludes,
                primaryRules,
                secondaryRules,
                literalIncludes);
        }

        XDocument doc;
        try
        {
            doc = XDocument.Load(projectFile!);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            if (throwOnIoError)
            {
                throw new LspRequestException(
                    -32603,
                    $"Cannot complete rename because project file '{projectFile}' could not be loaded: {ex.Message}");
            }

            return new ProjectItemMembership(
                kind,
                normDir,
                enableDefaults,
                hasProjectFile: true,
                defaultExcludes,
                primaryRules,
                secondaryRules,
                literalIncludes);
        }
        catch (Exception ex)
        {
            if (throwOnIoError)
            {
                throw new LspRequestException(
                    -32603,
                    $"Cannot complete rename because project file '{projectFile}' could not be parsed: {ex.Message}");
            }

            // Ignore malformed .csproj XML while browsing; keep conservative defaults.
            return new ProjectItemMembership(
                kind,
                normDir,
                enableDefaults,
                hasProjectFile: true,
                defaultExcludes,
                primaryRules,
                secondaryRules,
                literalIncludes);
        }

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(normDir))
        {
            string dirWithSlash = normDir.EndsWith(Path.DirectorySeparatorChar)
                ? normDir
                : normDir + Path.DirectorySeparatorChar;
            properties["MSBuildProjectDirectory"] = normDir;
            properties["MSBuildThisFileDirectory"] = dirWithSlash;
            properties["ProjectDir"] = dirWithSlash;
        }

        if (!string.IsNullOrWhiteSpace(projectFile))
        {
            string fullProjectFile = ProjectItemMembership.NormalizeFullPath(projectFile!);
            properties["MSBuildProjectFullPath"] = fullProjectFile;
            properties["MSBuildProjectFile"] = Path.GetFileName(fullProjectFile);
            properties["MSBuildProjectName"] = Path.GetFileNameWithoutExtension(fullProjectFile);
            properties["MSBuildProjectExtension"] = Path.GetExtension(fullProjectFile);
        }

        if (doc.Root is not null)
        {
            // Strict two-pass MSBuild evaluation:
            // Pass 1: evaluate ALL <PropertyGroup> and <Choose> property branches across the project first,
            // locking the chosen branch for every <Choose> so Pass 2 never re-evaluates after property mutations.
            var selectedChooseBranches = new Dictionary<XElement, XElement?>(ReferenceEqualityComparer.Instance);
            WalkPropertyElements(doc.Root, normDir, properties, selectedChooseBranches);

            // Align default membership 100% with Ravia.Compiler.props:
            // - EnableDefaultItems=false and EnableDefaultAdditionalFiles=false NEVER disable .ravia,
            //   .razor, ravia.theme.*, or Styles/*.ravia.css (Ravia.Compiler.props includes them directly).
            // - ONLY EnableDefaultRaviaStylesheetItems=false disables default Styles/*.ravia.css.
            if (kind == ProjectItemKind.Stylesheet &&
                properties.TryGetValue("EnableDefaultRaviaStylesheetItems", out string? enableDefaultStylesheets) &&
                string.Equals(enableDefaultStylesheets, "false", StringComparison.OrdinalIgnoreCase))
            {
                enableDefaults = false;
            }

            if (kind is ProjectItemKind.Stylesheet or ProjectItemKind.Markup)
            {
                if (properties.TryGetValue("DefaultItemExcludes", out string? defaultItemExcludes) &&
                    !string.IsNullOrWhiteSpace(defaultItemExcludes))
                {
                    AddGlobPatterns(defaultItemExcludes, defaultExcludes, literalOutput: null, normDir);
                }

                if (properties.TryGetValue("DefaultExcludesInProjectFolder", out string? defaultExcludesInProject) &&
                    !string.IsNullOrWhiteSpace(defaultExcludesInProject))
                {
                    AddGlobPatterns(defaultExcludesInProject, defaultExcludes, literalOutput: null, normDir);
                }

                if (properties.TryGetValue("BaseOutputPath", out string? baseOutputPath) &&
                    !string.IsNullOrWhiteSpace(baseOutputPath))
                {
                    string normalizedPrefix = baseOutputPath.Replace('\\', '/').TrimEnd('/') + "/**";
                    AddGlobPatterns(normalizedPrefix, defaultExcludes, literalOutput: null, normDir);
                }

                if (properties.TryGetValue("BaseIntermediateOutputPath", out string? baseIntermediatePath) &&
                    !string.IsNullOrWhiteSpace(baseIntermediatePath))
                {
                    string normalizedPrefix = baseIntermediatePath.Replace('\\', '/').TrimEnd('/') + "/**";
                    AddGlobPatterns(normalizedPrefix, defaultExcludes, literalOutput: null, normDir);
                }
            }

            // Pass 2: evaluate ALL <ItemGroup> and <Choose> item branches using the completed property dictionary
            // and the <Choose> branches locked in Pass 1.
            WalkItemElements(
                doc.Root,
                kind,
                normDir,
                properties,
                selectedChooseBranches,
                primaryRules,
                secondaryRules,
                literalIncludes);
        }

        return new ProjectItemMembership(
            kind,
            normDir,
            enableDefaults,
            hasProjectFile: true,
            defaultExcludes,
            primaryRules,
            secondaryRules,
            literalIncludes);
    }

    private static void WalkPropertyElements(
        XElement container,
        string normDir,
        Dictionary<string, string> properties,
        Dictionary<XElement, XElement?> selectedChooseBranches)
    {
        foreach (XElement child in container.Elements())
        {
            string local = child.Name.LocalName;
            if (string.Equals(local, "Target", StringComparison.Ordinal) ||
                string.Equals(local, "ItemGroup", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(local, "Choose", StringComparison.Ordinal))
            {
                XElement? selectedBranch = null;
                foreach (XElement branch in child.Elements())
                {
                    string branchName = branch.Name.LocalName;
                    if (string.Equals(branchName, "When", StringComparison.Ordinal))
                    {
                        MsBuildConditionResult whenResult = EvaluateCondition(
                            branch.Attribute("Condition")?.Value,
                            properties,
                            normDir);
                        if (whenResult == MsBuildConditionResult.True)
                        {
                            selectedBranch = branch;
                            break;
                        }

                        if (whenResult == MsBuildConditionResult.Unknown)
                        {
                            selectedBranch = null;
                            break;
                        }
                    }
                    else if (string.Equals(branchName, "Otherwise", StringComparison.Ordinal))
                    {
                        selectedBranch = branch;
                        break;
                    }
                }

                selectedChooseBranches[child] = selectedBranch;
                if (selectedBranch is not null)
                {
                    WalkPropertyElements(selectedBranch, normDir, properties, selectedChooseBranches);
                }

                continue;
            }

            if (!string.Equals(local, "PropertyGroup", StringComparison.Ordinal))
            {
                continue;
            }

            MsBuildConditionResult containerCond = EvaluateCondition(child.Attribute("Condition")?.Value, properties, normDir);
            if (containerCond != MsBuildConditionResult.True)
            {
                continue;
            }

            foreach (XElement propEl in child.Elements())
            {
                MsBuildConditionResult propCond = EvaluateCondition(propEl.Attribute("Condition")?.Value, properties, normDir);
                if (propCond != MsBuildConditionResult.True)
                {
                    continue;
                }

                string propName = propEl.Name.LocalName;
                string propVal = ExpandProperties(propEl.Value.Trim(), properties);
                properties[propName] = propVal;
            }
        }
    }

    private static void WalkItemElements(
        XElement container,
        ProjectItemKind kind,
        string normDir,
        Dictionary<string, string> properties,
        Dictionary<XElement, XElement?> selectedChooseBranches,
        List<ProjectItemMembership.ItemRule> primaryRules,
        List<ProjectItemMembership.ItemRule> secondaryRules,
        List<string> literalIncludes)
    {
        foreach (XElement child in container.Elements())
        {
            string local = child.Name.LocalName;
            if (string.Equals(local, "Target", StringComparison.Ordinal) ||
                string.Equals(local, "PropertyGroup", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(local, "Choose", StringComparison.Ordinal))
            {
                if (selectedChooseBranches.TryGetValue(child, out XElement? selectedBranch) &&
                    selectedBranch is not null)
                {
                    WalkItemElements(
                        selectedBranch,
                        kind,
                        normDir,
                        properties,
                        selectedChooseBranches,
                        primaryRules,
                        secondaryRules,
                        literalIncludes);
                }

                continue;
            }

            if (!string.Equals(local, "ItemGroup", StringComparison.Ordinal))
            {
                continue;
            }

            MsBuildConditionResult containerCond = EvaluateCondition(child.Attribute("Condition")?.Value, properties, normDir);
            if (containerCond != MsBuildConditionResult.True)
            {
                continue;
            }

            foreach (XElement itemEl in child.Elements())
            {
                MsBuildConditionResult itemCond = EvaluateCondition(itemEl.Attribute("Condition")?.Value, properties, normDir);
                if (itemCond != MsBuildConditionResult.True)
                {
                    continue;
                }

                string itemName = itemEl.Name.LocalName;
                List<ProjectItemMembership.ItemRule>? targetRuleList = ResolveRuleList(kind, itemName, primaryRules, secondaryRules);
                if (targetRuleList is null)
                {
                    continue;
                }

                string? removeAttr = itemEl.Attribute("Remove")?.Value;
                if (!string.IsNullOrWhiteSpace(removeAttr))
                {
                    string expandedRemove = ExpandProperties(removeAttr!, properties);
                    var removePatterns = new List<Regex>();
                    AddGlobPatterns(expandedRemove, removePatterns, literalOutput: null, normDir);
                    if (removePatterns.Count > 0)
                    {
                        targetRuleList.Add(new ProjectItemMembership.ItemRule(
                            isRemove: true,
                            removePatterns,
                            new List<Regex>()));
                    }
                }

                string? includeAttr = itemEl.Attribute("Include")?.Value;
                if (!string.IsNullOrWhiteSpace(includeAttr))
                {
                    string expandedInclude = ExpandProperties(includeAttr!, properties);
                    var incPatterns = new List<Regex>();
                    AddGlobPatterns(expandedInclude, incPatterns, literalIncludes, normDir);
                    if (incPatterns.Count > 0)
                    {
                        var excPatterns = new List<Regex>();
                        string? excludeAttr = itemEl.Attribute("Exclude")?.Value;
                        if (!string.IsNullOrWhiteSpace(excludeAttr))
                        {
                            string expandedExclude = ExpandProperties(excludeAttr!, properties);
                            AddGlobPatterns(expandedExclude, excPatterns, literalOutput: null, normDir);
                        }

                        targetRuleList.Add(new ProjectItemMembership.ItemRule(
                            isRemove: false,
                            incPatterns,
                            excPatterns));
                    }
                }
            }
        }
    }

    private static List<ProjectItemMembership.ItemRule>? ResolveRuleList(
        ProjectItemKind kind,
        string itemName,
        List<ProjectItemMembership.ItemRule> primaryRules,
        List<ProjectItemMembership.ItemRule> secondaryRules)
    {
        if (kind == ProjectItemKind.Stylesheet)
        {
            if (string.Equals(itemName, "RaviaStylesheet", StringComparison.Ordinal))
            {
                return primaryRules;
            }

            if (string.Equals(itemName, "AdditionalFiles", StringComparison.Ordinal))
            {
                return secondaryRules;
            }

            return null;
        }

        // Markup (.ravia / .razor) and Theme (ravia.theme.{css,json}) are AdditionalFiles in Ravia.Compiler.props,
        // NEVER controlled by <Compile Remove="..." />.
        return string.Equals(itemName, "AdditionalFiles", StringComparison.Ordinal)
            ? primaryRules
            : null;
    }

    internal static MsBuildConditionResult EvaluateCondition(
        string? rawCondition,
        Dictionary<string, string> properties,
        string projectDirNormalized)
    {
        if (string.IsNullOrWhiteSpace(rawCondition))
        {
            return MsBuildConditionResult.True;
        }

        var parser = new MsBuildConditionParser(rawCondition!, properties, projectDirNormalized);
        return parser.Parse();
    }

    private static string ExpandProperties(string text, Dictionary<string, string> properties)
    {
        if (text.IndexOf("$(", StringComparison.Ordinal) < 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '$' && i + 1 < text.Length && text[i + 1] == '(')
            {
                int close = text.IndexOf(')', i + 2);
                if (close > i + 2)
                {
                    string expr = text.Substring(i + 2, close - (i + 2)).Trim();
                    if (IsSimplePropertyName(expr))
                    {
                        if (properties.TryGetValue(expr, out string? val))
                        {
                            sb.Append(val);
                        }

                        i = close + 1;
                        continue;
                    }
                }
            }

            sb.Append(text[i++]);
        }

        return sb.ToString();
    }

    private static bool IsSimplePropertyName(string expr)
    {
        if (expr.Length == 0 || (!char.IsLetter(expr[0]) && expr[0] != '_'))
        {
            return false;
        }

        for (int i = 1; i < expr.Length; i++)
        {
            char c = expr[i];
            if (!char.IsLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }

    private ref struct MsBuildConditionParser
    {
        private readonly string _text;
        private readonly Dictionary<string, string> _properties;
        private readonly string _projectDir;
        private int _pos;

        public MsBuildConditionParser(string text, Dictionary<string, string> properties, string projectDir)
        {
            _text = text;
            _properties = properties;
            _projectDir = projectDir;
            _pos = 0;
        }

        public MsBuildConditionResult Parse()
        {
            MsBuildConditionResult res = ParseOr();
            SkipWs();
            return _pos == _text.Length ? res : MsBuildConditionResult.Unknown;
        }

        private MsBuildConditionResult ParseOr()
        {
            MsBuildConditionResult left = ParseAnd();
            while (TryConsumeKeyword("or"))
            {
                MsBuildConditionResult right = ParseAnd();
                if (left == MsBuildConditionResult.True || right == MsBuildConditionResult.True)
                {
                    left = MsBuildConditionResult.True;
                }
                else if (left == MsBuildConditionResult.Unknown || right == MsBuildConditionResult.Unknown)
                {
                    left = MsBuildConditionResult.Unknown;
                }
                else
                {
                    left = MsBuildConditionResult.False;
                }
            }

            return left;
        }

        private MsBuildConditionResult ParseAnd()
        {
            MsBuildConditionResult left = ParseNot();
            while (TryConsumeKeyword("and"))
            {
                MsBuildConditionResult right = ParseNot();
                if (left == MsBuildConditionResult.False || right == MsBuildConditionResult.False)
                {
                    left = MsBuildConditionResult.False;
                }
                else if (left == MsBuildConditionResult.Unknown || right == MsBuildConditionResult.Unknown)
                {
                    left = MsBuildConditionResult.Unknown;
                }
                else
                {
                    left = MsBuildConditionResult.True;
                }
            }

            return left;
        }

        private MsBuildConditionResult ParseNot()
        {
            SkipWs();
            if (_pos < _text.Length && _text[_pos] == '!')
            {
                _pos++;
                MsBuildConditionResult inner = ParseNot();
                return inner switch
                {
                    MsBuildConditionResult.True => MsBuildConditionResult.False,
                    MsBuildConditionResult.False => MsBuildConditionResult.True,
                    _ => MsBuildConditionResult.Unknown,
                };
            }

            return ParsePrimary();
        }

        private MsBuildConditionResult ParsePrimary()
        {
            SkipWs();
            if (_pos >= _text.Length)
            {
                return MsBuildConditionResult.Unknown;
            }

            if (_text[_pos] == '(')
            {
                _pos++;
                MsBuildConditionResult inner = ParseOr();
                SkipWs();
                if (_pos < _text.Length && _text[_pos] == ')')
                {
                    _pos++;
                    return inner;
                }

                return MsBuildConditionResult.Unknown;
            }

            if (TryConsumeKeyword("Exists"))
            {
                SkipWs();
                if (_pos >= _text.Length || _text[_pos] != '(')
                {
                    return MsBuildConditionResult.Unknown;
                }

                _pos++;
                if (!TryReadOperand(out string pathArg, out bool hasUnresolvedExpr))
                {
                    return MsBuildConditionResult.Unknown;
                }

                SkipWs();
                if (_pos >= _text.Length || _text[_pos] != ')')
                {
                    return MsBuildConditionResult.Unknown;
                }

                _pos++;
                if (hasUnresolvedExpr)
                {
                    return MsBuildConditionResult.Unknown;
                }

                string candidate = pathArg.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                if (!Path.IsPathRooted(candidate) && !string.IsNullOrEmpty(_projectDir))
                {
                    candidate = Path.Combine(_projectDir, candidate);
                }

                return (File.Exists(candidate) || Directory.Exists(candidate))
                    ? MsBuildConditionResult.True
                    : MsBuildConditionResult.False;
            }

            if (!TryReadOperand(out string lhs, out bool lhsUnresolved))
            {
                return MsBuildConditionResult.Unknown;
            }

            SkipWs();
            if (_pos + 1 < _text.Length &&
                ((_text[_pos] == '=' && _text[_pos + 1] == '=') ||
                 (_text[_pos] == '!' && _text[_pos + 1] == '=')))
            {
                bool isEq = _text[_pos] == '=';
                _pos += 2;
                if (!TryReadOperand(out string rhs, out bool rhsUnresolved))
                {
                    return MsBuildConditionResult.Unknown;
                }

                if (lhsUnresolved || rhsUnresolved)
                {
                    return MsBuildConditionResult.Unknown;
                }

                bool equal = string.Equals(lhs, rhs, StringComparison.OrdinalIgnoreCase);
                return (isEq ? equal : !equal) ? MsBuildConditionResult.True : MsBuildConditionResult.False;
            }

            if (lhsUnresolved)
            {
                return MsBuildConditionResult.Unknown;
            }

            if (string.Equals(lhs, "true", StringComparison.OrdinalIgnoreCase))
            {
                return MsBuildConditionResult.True;
            }

            if (string.Equals(lhs, "false", StringComparison.OrdinalIgnoreCase))
            {
                return MsBuildConditionResult.False;
            }

            return MsBuildConditionResult.Unknown;
        }

        private bool TryReadOperand(out string value, out bool hasUnresolvedExpr)
        {
            value = string.Empty;
            hasUnresolvedExpr = false;
            SkipWs();
            if (_pos >= _text.Length)
            {
                return false;
            }

            string raw;
            if (_text[_pos] == '\'')
            {
                int start = ++_pos;
                int close = _text.IndexOf('\'', start);
                if (close < 0)
                {
                    return false;
                }

                raw = _text.Substring(start, close - start);
                _pos = close + 1;
            }
            else
            {
                int start = _pos;
                while (_pos < _text.Length &&
                       !char.IsWhiteSpace(_text[_pos]) &&
                       _text[_pos] is not ('(' or ')' or '=' or '!'))
                {
                    if ((_text[_pos] == '$' || _text[_pos] == '@') &&
                        _pos + 1 < _text.Length &&
                        _text[_pos + 1] == '(')
                    {
                        _pos += 2;
                        int parenDepth = 1;
                        while (_pos < _text.Length && parenDepth > 0)
                        {
                            char ch = _text[_pos++];
                            if (ch == '\'')
                            {
                                int closeQuote = _text.IndexOf('\'', _pos);
                                if (closeQuote < 0)
                                {
                                    return false;
                                }

                                _pos = closeQuote + 1;
                            }
                            else if (ch == '(')
                            {
                                parenDepth++;
                            }
                            else if (ch == ')')
                            {
                                parenDepth--;
                            }
                        }

                        if (parenDepth != 0)
                        {
                            return false;
                        }

                        continue;
                    }

                    _pos++;
                }

                if (_pos == start)
                {
                    return false;
                }

                raw = _text.Substring(start, _pos - start);
            }

            string expanded = ExpandProperties(raw, _properties);
            hasUnresolvedExpr = expanded.IndexOf("$(", StringComparison.Ordinal) >= 0 ||
                                expanded.IndexOf("@(", StringComparison.Ordinal) >= 0;
            value = expanded;
            return true;
        }

        private bool TryConsumeKeyword(string kw)
        {
            SkipWs();
            if (_pos + kw.Length > _text.Length)
            {
                return false;
            }

            if (string.Compare(_text, _pos, kw, 0, kw.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                return false;
            }

            int end = _pos + kw.Length;
            if (end < _text.Length && (char.IsLetterOrDigit(_text[end]) || _text[end] == '_'))
            {
                return false;
            }

            _pos = end;
            return true;
        }

        private void SkipWs()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
            {
                _pos++;
            }
        }
    }

    private static void AddGlobPatterns(
        string rawList,
        List<Regex> output,
        List<string>? literalOutput,
        string projectDirNormalized)
    {
        string normDirForwardPrefix = string.IsNullOrWhiteSpace(projectDirNormalized)
            ? string.Empty
            : projectDirNormalized.Replace('\\', '/').TrimEnd('/') + "/";
        foreach (string raw in rawList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string item = raw.Replace('\\', '/');
            if (item.StartsWith("$(MSBuildProjectDirectory)/", StringComparison.OrdinalIgnoreCase))
            {
                item = item.Substring("$(MSBuildProjectDirectory)/".Length);
            }
            else if (normDirForwardPrefix.Length > 1 &&
                     item.StartsWith(normDirForwardPrefix, StringComparison.OrdinalIgnoreCase))
            {
                item = item.Substring(normDirForwardPrefix.Length);
            }

            if (item.IndexOf("$(", StringComparison.Ordinal) >= 0 ||
                item.IndexOf("@(", StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            while (item.StartsWith("./", StringComparison.Ordinal))
            {
                item = item.Substring(2);
            }

            item = item.TrimStart('/');
            if (item.Length == 0)
            {
                continue;
            }

            if (literalOutput is not null &&
                item.IndexOf('*') < 0 &&
                item.IndexOf('?') < 0 &&
                !string.IsNullOrWhiteSpace(projectDirNormalized))
            {
                try
                {
                    literalOutput.Add(Path.GetFullPath(Path.Combine(projectDirNormalized, item.Replace('/', Path.DirectorySeparatorChar))));
                }
                catch
                {
                    // Ignore invalid path characters.
                }
            }

            output.Add(CompileMsBuildGlob(item));
        }
    }

    internal static Regex CompileMsBuildGlob(string normalizedForwardPattern)
    {
        var sb = new StringBuilder(normalizedForwardPattern.Length * 2 + 8);
        sb.Append('^');
        int i = 0;
        int len = normalizedForwardPattern.Length;
        while (i < len)
        {
            if (normalizedForwardPattern[i] == '*' && i + 1 < len && normalizedForwardPattern[i + 1] == '*')
            {
                if (i + 2 < len && normalizedForwardPattern[i + 2] == '/')
                {
                    sb.Append("(?:.+/)?");
                    i += 3;
                    continue;
                }

                sb.Append(".*");
                i += 2;
                continue;
            }

            char c = normalizedForwardPattern[i++];
            if (c == '*')
            {
                sb.Append("[^/]*");
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
