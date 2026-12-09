using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.Controls;
using Ravia.Navigation;

namespace Ravia.Cli.Commands;

/// <summary>
/// Exports a single-source-of-truth machine-readable schema directly from <c>Ravia.Compiler</c>'s Tailwind
/// token/primitive tables, shipped <c>Ravia.Controls</c>/<c>Ravia.Navigation</c>/<c>Ravia.Video</c> components,
/// and optional project-local <c>.ravia</c>/C# components.
/// </summary>
internal static class SchemaExporter
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    public static RaviaSchemaDocument BuildSchema(string section, string? projectPath)
    {
        bool includeAll = string.Equals(section, "all", StringComparison.OrdinalIgnoreCase);
        bool includeTokens = includeAll || string.Equals(section, "tokens", StringComparison.OrdinalIgnoreCase);
        bool includePrimitives = includeAll || string.Equals(section, "primitives", StringComparison.OrdinalIgnoreCase);
        bool includeControls = includeAll || string.Equals(section, "controls", StringComparison.OrdinalIgnoreCase);
        bool includeProject = (includeAll || string.Equals(section, "project", StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(projectPath);

        return new RaviaSchemaDocument
        {
            SchemaVersion = "1.0",
            ResponsiveBreakpoints = includeTokens ? BuildBreakpoints() : null,
            WindowSizeClasses = includeTokens ? BuildWindowSizeClasses() : null,
            WindowHeightClasses = includeTokens ? BuildWindowHeightClasses() : null,
            StateVariants = includeTokens ? ["hover:", "focus:", "active:"] : null,
            SpacingScale = includeTokens ? new SortedDictionary<string, float>(TailwindTokenTables.SpacingScale, StringComparer.Ordinal) : null,
            RadiusScale = includeTokens ? new SortedDictionary<string, float>(TailwindTokenTables.RadiusScale, StringComparer.Ordinal) : null,
            FontSizes = includeTokens ? new SortedDictionary<string, float>(TailwindTokenTables.FontSizes, StringComparer.Ordinal) : null,
            FontWeights = includeTokens ? new SortedDictionary<string, ushort>(TailwindTokenTables.FontWeights, StringComparer.Ordinal) : null,
            ShadowPresets = includeTokens ? BuildShadowPresets() : null,
            SemanticColors = includeTokens ? BuildSemanticColors() : null,
            NamedColors = includeTokens ? BuildNamedColors() : null,
            UtilityTokens = includeTokens ? BuildUtilityTokens() : null,
            Primitives = includePrimitives ? BuildPrimitives() : null,
            BuiltInComponents = includeControls ? BuildBuiltInComponents() : null,
            ProjectComponents = includeProject ? ScanProjectComponents(projectPath!) : null,
            CustomThemeColors = includeProject ? ScanProjectCustomThemeColors(projectPath!) : null,
        };
    }

    public static string FormatMarkdown(RaviaSchemaDocument schema)
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("# Ravia UI Schema");
        sb.AppendLine();

        if (schema.ResponsiveBreakpoints is not null)
        {
            sb.AppendLine("## Responsive Breakpoints");
            foreach (SchemaBreakpointEntry bp in schema.ResponsiveBreakpoints)
            {
                sb.Append("- `").Append(bp.Prefix).Append("` >= ").Append(bp.MinWidthPoints.ToString(CultureInfo.InvariantCulture)).AppendLine(" pt");
            }

            sb.AppendLine();
        }

        if (schema.SemanticColors is not null)
        {
            sb.AppendLine("## Semantic Theme Colors");
            foreach (SchemaSemanticColorEntry color in schema.SemanticColors)
            {
                sb.Append("- `").Append(color.Token).Append("` -> `ThemeColorId.").Append(color.ThemeColorId).AppendLine("`");
            }

            sb.AppendLine();
        }

        if (schema.Primitives is not null)
        {
            sb.AppendLine("## Built-in Primitives");
            foreach (SchemaPrimitiveEntry prim in schema.Primitives)
            {
                sb.Append("- `<").Append(prim.Name).Append(">` — ").AppendLine(prim.Summary);
                sb.Append("  - Attributes: ").AppendLine(string.Join(", ", prim.Attributes.Select(static a => "`" + a + "`")));
            }

            sb.AppendLine();
        }

        if (schema.BuiltInComponents is not null)
        {
            sb.AppendLine("## Built-in Controls & Navigation Components");
            AppendComponentListMarkdown(sb, schema.BuiltInComponents);
        }

        if (schema.ProjectComponents is not null)
        {
            sb.AppendLine("## Project Components");
            AppendComponentListMarkdown(sb, schema.ProjectComponents);
        }

        if (schema.CustomThemeColors is { Count: > 0 })
        {
            sb.AppendLine("## Project Custom Theme Colors");
            foreach (SchemaCustomThemeColorEntry c in schema.CustomThemeColors)
            {
                sb.Append("- `").Append(c.Token).Append("` (slot `")
                    .Append(c.SlotIndex.ToString(CultureInfo.InvariantCulture))
                    .Append("`, light `").Append(c.LightHexRgba)
                    .Append("`, dark `").Append(c.DarkHexRgba).AppendLine("`)");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendComponentListMarkdown(StringBuilder sb, IReadOnlyList<SchemaComponentEntry> components)
    {
        foreach (SchemaComponentEntry comp in components)
        {
            sb.Append("- `<").Append(comp.Name).Append(">` (`").Append(comp.Namespace).Append("`, `").Append(comp.Assembly).Append("`)");
            if (comp.AcceptsClass)
            {
                sb.Append(" [accepts `Class`]");
            }

            sb.AppendLine();
            if (comp.Parameters.Count > 0)
            {
                string paramSummary = string.Join(
                    ", ",
                    comp.Parameters.Select(static p => $"`{p.Name}: {p.Type}`" + (p.IsCascading ? " (cascading)" : string.Empty)));
                sb.Append("  - Parameters: ").AppendLine(paramSummary);
            }
        }

        sb.AppendLine();
    }

    private static List<SchemaBreakpointEntry> BuildBreakpoints()
    {
        (string Prefix, float MinWidthPoints)[] bps = TailwindParser.GetResponsiveBreakpoints();
        var list = new List<SchemaBreakpointEntry>(bps.Length);
        for (int i = 0; i < bps.Length; i++)
        {
            list.Add(new SchemaBreakpointEntry(bps[i].Prefix, bps[i].MinWidthPoints));
        }

        return list;
    }

    private static List<SchemaWindowSizeClassEntry> BuildWindowSizeClasses() =>
    [
        new("Compact", 0f, 599.99f),
        new("Medium", 600f, 839.99f),
        new("Expanded", 840f, null),
    ];

    private static List<SchemaWindowHeightClassEntry> BuildWindowHeightClasses() =>
    [
        new("Compact", 0f, 599.99f),
        new("Standard", 600f, null),
    ];

    private static List<SchemaShadowPresetEntry> BuildShadowPresets()
    {
        var list = new List<SchemaShadowPresetEntry>(TailwindTokenTables.ShadowPresets.Count);
        foreach (KeyValuePair<string, (float OffsetY, float Blur, float Spread)> kv in TailwindTokenTables.ShadowPresets)
        {
            list.Add(new SchemaShadowPresetEntry(kv.Key, kv.Value.OffsetY, kv.Value.Blur, kv.Value.Spread));
        }

        list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Token, b.Token));
        return list;
    }

    private static List<SchemaSemanticColorEntry> BuildSemanticColors()
    {
        var list = new List<SchemaSemanticColorEntry>();
        foreach (KeyValuePair<string, string> kv in TailwindColorTable.GetSemanticColorEntries())
        {
            list.Add(new SchemaSemanticColorEntry(kv.Key, kv.Value));
        }

        list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Token, b.Token));
        return list;
    }

    private static List<SchemaNamedColorEntry> BuildNamedColors()
    {
        var list = new List<SchemaNamedColorEntry>();
        foreach (KeyValuePair<string, uint> kv in TailwindColorTable.GetNamedLiteralColorEntries())
        {
            list.Add(new SchemaNamedColorEntry(kv.Key, "#" + kv.Value.ToString("X8", CultureInfo.InvariantCulture)));
        }

        list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Token, b.Token));
        return list;
    }

    private static List<SchemaTokenEntry> BuildUtilityTokens()
    {
        var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in TailwindTokenDescriptions.GetExactTokenDescriptions())
        {
            seen[kv.Key] = kv.Value;
        }

        foreach (string token in TailwindTokenTables.KnownSuggestionVocabulary)
        {
            if (!seen.ContainsKey(token))
            {
                seen[token] = TailwindTokenDescriptions.DescribeToken(token);
            }
        }

        var list = new List<SchemaTokenEntry>(seen.Count);
        foreach (KeyValuePair<string, string> kv in seen)
        {
            list.Add(new SchemaTokenEntry(kv.Key, kv.Value));
        }

        return list;
    }

    private static List<SchemaPrimitiveEntry> BuildPrimitives()
    {
        RaviaPrimitiveMetadata[] prims = TailwindTokenDescriptions.Primitives;
        var list = new List<SchemaPrimitiveEntry>(prims.Length);
        for (int i = 0; i < prims.Length; i++)
        {
            list.Add(new SchemaPrimitiveEntry(prims[i].Name, prims[i].Summary, prims[i].Attributes));
        }

        return list;
    }

    private static List<SchemaComponentEntry> BuildBuiltInComponents()
    {
        Assembly[] assemblies =
        [
            typeof(RaviaComponent).Assembly,
            typeof(NavHost).Assembly,
            typeof(AdaptiveScaffold).Assembly,
            typeof(Ravia.Video.Video).Assembly,
        ];

        var list = new List<SchemaComponentEntry>();
        foreach (Assembly asm in assemblies)
        {
            string asmName = asm.GetName().Name ?? string.Empty;
            foreach (Type type in asm.GetExportedTypes())
            {
                if (type.IsAbstract || !typeof(RaviaComponent).IsAssignableFrom(type))
                {
                    continue;
                }

                var parameters = new List<SchemaParameterEntry>();
                bool acceptsClass = false;
                foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    bool isParam = prop.IsDefined(typeof(ParameterAttribute), inherit: true);
                    bool isCascading = prop.IsDefined(typeof(CascadingParameterAttribute), inherit: true);
                    if (!isParam && !isCascading)
                    {
                        continue;
                    }

                    if (isParam && string.Equals(prop.Name, "Style", StringComparison.Ordinal) && prop.PropertyType == typeof(StyleOverride))
                    {
                        acceptsClass = true;
                    }

                    parameters.Add(new SchemaParameterEntry(prop.Name, FormatTypeName(prop.PropertyType), isCascading));
                }

                parameters.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
                list.Add(new SchemaComponentEntry(
                    type.Name,
                    type.Namespace ?? string.Empty,
                    asmName,
                    acceptsClass,
                    parameters));
            }
        }

        list.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Assembly, b.Assembly);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Name, b.Name);
        });
        return list;
    }

    private static List<SchemaComponentEntry> ScanProjectComponents(string projectOrDir)
    {
        string full = Path.GetFullPath(projectOrDir);
        string rootDir = File.Exists(full) ? Path.GetDirectoryName(full) ?? Environment.CurrentDirectory : full;
        if (!Directory.Exists(rootDir))
        {
            return new List<SchemaComponentEntry>();
        }

        string projectName = File.Exists(full)
            ? Path.GetFileNameWithoutExtension(full)
            : Path.GetFileName(rootDir);

        var byKey = new Dictionary<string, (string Name, string Ns, bool AcceptsClass, List<SchemaParameterEntry> Params)>(StringComparer.Ordinal);

        // 1. Scan .ravia / .razor files (excluding bin/, obj/, .git/).
        foreach (string file in EnumerateProjectSourceFiles(rootDir, "*.ravia", "*.razor"))
        {
            string source = File.ReadAllText(file);
            RazorDocumentModel parsed = RazorParser.Parse(file, source, projectName, rootDir);
            if (parsed.IsImportsFile)
            {
                continue;
            }

            string key = parsed.Namespace + "." + parsed.ComponentName;
            var paramList = new List<SchemaParameterEntry>();
            bool acceptsClass = false;
            for (int b = 0; b < parsed.CodeBlocks.Length; b++)
            {
                ExtractSyntaxParameters("partial class " + parsed.ComponentName + " {\n" + parsed.CodeBlocks[b].Code + "\n}", paramList, ref acceptsClass);
            }

            byKey[key] = (parsed.ComponentName, parsed.Namespace, acceptsClass, paramList);
        }

        // 2. Scan .cs files (excluding bin/, obj/, .git/) for C# RaviaComponent subclasses and .ravia.cs code-behind.
        foreach (string file in EnumerateProjectSourceFiles(rootDir, "*.cs"))
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), ParseOptions, file);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            foreach (ClassDeclarationSyntax cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                string ns = GetEnclosingNamespace(cls);
                string name = cls.Identifier.Text;
                string key = string.IsNullOrEmpty(ns) ? name : ns + "." + name;

                bool isExistingRavia = byKey.TryGetValue(key, out var existing);
                bool declaresRaviaBase = cls.BaseList is not null && cls.BaseList.Types.Any(static t =>
                    t.Type.ToString().Contains("RaviaComponent", StringComparison.Ordinal));

                if (!isExistingRavia && !declaresRaviaBase)
                {
                    continue;
                }

                List<SchemaParameterEntry> paramList = isExistingRavia ? existing.Params : new List<SchemaParameterEntry>();
                bool acceptsClass = isExistingRavia && existing.AcceptsClass;
                ExtractClassParameters(cls, paramList, ref acceptsClass);
                byKey[key] = (name, ns, acceptsClass, paramList);
            }
        }

        var result = new List<SchemaComponentEntry>(byKey.Count);
        foreach (var entry in byKey.Values)
        {
            List<SchemaParameterEntry> dedup = entry.Params
                .GroupBy(static p => p.Name, StringComparer.Ordinal)
                .Select(static g => g.First())
                .OrderBy(static p => p.Name, StringComparer.Ordinal)
                .ToList();
            result.Add(new SchemaComponentEntry(entry.Name, entry.Ns, projectName, entry.AcceptsClass, dedup));
        }

        result.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
        return result;
    }

    private static List<SchemaCustomThemeColorEntry>? ScanProjectCustomThemeColors(string projectPath)
    {
        string full = Path.GetFullPath(projectPath);
        string rootDir = File.Exists(full) ? (Path.GetDirectoryName(full) ?? Directory.GetCurrentDirectory()) : full;
        if (!Directory.Exists(rootDir))
        {
            return null;
        }

        var files = new List<ThemeSourceFile>(2);
        string jsonPath = Path.Combine(rootDir, "ravia.theme.json");
        if (File.Exists(jsonPath))
        {
            files.Add(new ThemeSourceFile(jsonPath, File.ReadAllText(jsonPath), isCss: false));
        }

        string cssPath = Path.Combine(rootDir, "ravia.theme.css");
        if (File.Exists(cssPath))
        {
            files.Add(new ThemeSourceFile(cssPath, File.ReadAllText(cssPath), isCss: true));
        }

        if (files.Count == 0)
        {
            return null;
        }

        CustomThemeModel parsed = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(files));
        if (!parsed.HasColors)
        {
            return null;
        }

        var list = new List<SchemaCustomThemeColorEntry>(parsed.Colors.Length);
        for (int i = 0; i < parsed.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = parsed.Colors[i];
            list.Add(new SchemaCustomThemeColorEntry(
                entry.TokenName,
                entry.SlotIndex,
                entry.IsBuiltInOverride,
                "#" + entry.LightRgba8.ToString("X8", CultureInfo.InvariantCulture),
                "#" + entry.DarkRgba8.ToString("X8", CultureInfo.InvariantCulture)));
        }

        return list;
    }

    private static IEnumerable<string> EnumerateProjectSourceFiles(string rootDir, params string[] patterns)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                string name = Path.GetFileName(sub);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                stack.Push(sub);
            }

            for (int p = 0; p < patterns.Length; p++)
            {
                foreach (string file in Directory.EnumerateFiles(dir, patterns[p], SearchOption.TopDirectoryOnly))
                {
                    yield return file;
                }
            }
        }
    }

    private static void ExtractSyntaxParameters(string codeWrapper, List<SchemaParameterEntry> list, ref bool acceptsClass)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(codeWrapper, ParseOptions);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
        if (root.Members.Count > 0 && root.Members[0] is ClassDeclarationSyntax cls)
        {
            ExtractClassParameters(cls, list, ref acceptsClass);
        }
    }

    private static void ExtractClassParameters(ClassDeclarationSyntax cls, List<SchemaParameterEntry> list, ref bool acceptsClass)
    {
        foreach (PropertyDeclarationSyntax prop in cls.Members.OfType<PropertyDeclarationSyntax>())
        {
            bool isParam = false;
            bool isCascading = false;
            foreach (AttributeListSyntax attrList in prop.AttributeLists)
            {
                foreach (AttributeSyntax attr in attrList.Attributes)
                {
                    string name = attr.Name.ToString();
                    if (name is "Parameter" or "ParameterAttribute" or "Ravia.Parameter" or "Ravia.ParameterAttribute")
                    {
                        isParam = true;
                    }
                    else if (name is "CascadingParameter" or "CascadingParameterAttribute" or "Ravia.CascadingParameter" or "Ravia.CascadingParameterAttribute")
                    {
                        isCascading = true;
                    }
                }
            }

            if (!isParam && !isCascading)
            {
                continue;
            }

            string typeName = prop.Type.ToString().Trim();
            if (isParam && string.Equals(prop.Identifier.Text, "Style", StringComparison.Ordinal) &&
                typeName.Contains("StyleOverride", StringComparison.Ordinal))
            {
                acceptsClass = true;
            }

            list.Add(new SchemaParameterEntry(prop.Identifier.Text, typeName, isCascading));
        }
    }

    private static string GetEnclosingNamespace(SyntaxNode node)
    {
        SyntaxNode? cur = node.Parent;
        while (cur is not null)
        {
            if (cur is BaseNamespaceDeclarationSyntax ns)
            {
                return ns.Name.ToString();
            }

            cur = cur.Parent;
        }

        return string.Empty;
    }

    private static string FormatTypeName(Type type)
    {
        Type? nullableUnderlying = Nullable.GetUnderlyingType(type);
        if (nullableUnderlying is not null)
        {
            return FormatTypeName(nullableUnderlying) + "?";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        string baseName = type.Name;
        int tick = baseName.IndexOf('`');
        if (tick >= 0)
        {
            baseName = baseName.Substring(0, tick);
        }

        Type[] genericArgs = type.GetGenericArguments();
        return baseName + "<" + string.Join(", ", genericArgs.Select(FormatTypeName)) + ">";
    }
}
