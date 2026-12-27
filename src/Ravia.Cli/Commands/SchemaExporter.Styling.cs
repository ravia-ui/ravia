using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Cli.Commands;

internal static partial class SchemaExporter
{
    private const string StylesheetSuffix = ".ravia.css";

    private static string ResolveStylingRootDir(string projectPath)
    {
        if (AddCommand.TryResolveWorkspace(projectPath, Environment.CurrentDirectory, out AddCommand.AddWorkspace? ws, out _) &&
            ws is not null)
        {
            string? coreDir = Path.GetDirectoryName(ws.CoreProjectPath);
            if (!string.IsNullOrEmpty(coreDir) && Directory.Exists(coreDir))
            {
                return coreDir;
            }
        }

        string full = Path.GetFullPath(projectPath);
        return File.Exists(full)
            ? (Path.GetDirectoryName(full) ?? Environment.CurrentDirectory)
            : full;
    }

    private static CustomThemeModel LoadProjectCustomTheme(string stylingRootDir)
    {
        if (!Directory.Exists(stylingRootDir))
        {
            return CustomThemeModel.Empty;
        }

        try
        {
            StylesProjectConfig config = StylesProjectConfig.Load(
                StylesProjectConfig.FindPrimaryCsproj(stylingRootDir),
                stylingRootDir);

            var files = new List<ThemeSourceFile>(2);
            string jsonPath = Path.Combine(stylingRootDir, "ravia.theme.json");
            if (File.Exists(jsonPath) && config.IsThemeFileIncluded("ravia.theme.json"))
            {
                files.Add(new ThemeSourceFile(jsonPath, File.ReadAllText(jsonPath), isCss: false));
            }

            string cssPath = Path.Combine(stylingRootDir, "ravia.theme.css");
            if (File.Exists(cssPath) && config.IsThemeFileIncluded("ravia.theme.css"))
            {
                files.Add(new ThemeSourceFile(cssPath, File.ReadAllText(cssPath), isCss: true));
            }

            if (files.Count == 0)
            {
                return CustomThemeModel.Empty;
            }

            return CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(files));
        }
        catch
        {
            return CustomThemeModel.Empty;
        }
    }

    private static List<SchemaStylePropertyEntry> BuildStyleProperties()
    {
        StylePropertySchemaEntry[] entries = StylePropertySchema.Entries;
        var list = new List<SchemaStylePropertyEntry>(entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            StylePropertySchemaEntry e = entries[i];
            list.Add(new SchemaStylePropertyEntry(
                CanonicalName: e.CanonicalName,
                Alias: e.Alias,
                Family: e.Family.ToString(),
                ValueKind: e.ValueKind.ToString(),
                LegalTargets: e.LegalTargets.ToString(),
                ResetKind: e.ResetKind.ToString(),
                Capability: e.Capability.ToString(),
                Impact: e.Impact.ToString(),
                WebCssProperty: e.WebCssProperty));
        }

        return list;
    }

    private static List<SchemaCustomThemeTokenEntry>? ExtractCustomThemeTokens(CustomThemeModel parsed)
    {
        if (!parsed.HasNonColorTokens)
        {
            return null;
        }

        return ConvertThemeTokens(parsed.NonColorTokens);
    }

    private static List<SchemaDesignSystemEntry>? ScanProjectDesignSystems(
        string stylingRootDir,
        CustomThemeModel theme)
    {
        if (!Directory.Exists(stylingRootDir))
        {
            return null;
        }

        StylesProjectConfig config = StylesProjectConfig.Load(
            StylesProjectConfig.FindPrimaryCsproj(stylingRootDir),
            stylingRootDir);

        List<string> stylesheetPaths = config.EnumerateEffectiveStylesheets(stylingRootDir);
        if (stylesheetPaths.Count == 0)
        {
            return null;
        }

        var parsedDocs = new List<ParsedStylesheetDocument>(stylesheetPaths.Count);
        for (int i = 0; i < stylesheetPaths.Count; i++)
        {
            string filePath = stylesheetPaths[i];
            string fileName = Path.GetFileName(filePath);
            if (!fileName.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase) ||
                fileName.Length <= StylesheetSuffix.Length)
            {
                continue;
            }

            string systemName = fileName[..^StylesheetSuffix.Length];
            try
            {
                string content = File.ReadAllText(filePath);
                parsedDocs.Add(ComponentStyleParser.Parse(new StylesheetSourceFile(filePath, systemName, content)));
            }
            catch
            {
                // Error-tolerant: skip unreadable stylesheet files without crashing schema export.
            }
        }

        if (parsedDocs.Count == 0)
        {
            return null;
        }

        ResolvedStylesheetCatalog catalog;
        try
        {
            catalog = ComponentStyleResolver.Resolve(
                EquatableArray<ParsedStylesheetDocument>.FromList(parsedDocs),
                theme);
        }
        catch
        {
            return null;
        }

        if (catalog.Systems.IsEmpty)
        {
            return null;
        }

        var publicSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < catalog.PublicClassNames.Length; i++)
        {
            publicSet.Add(catalog.PublicClassNames[i]);
        }

        var result = new List<SchemaDesignSystemEntry>(catalog.Systems.Length);
        for (int i = 0; i < catalog.Systems.Length; i++)
        {
            ResolvedStyleSystem sys = catalog.Systems[i];
            string relPath = Path.GetRelativePath(stylingRootDir, sys.FilePath).Replace('\\', '/');

            var publicClasses = new List<string>();
            for (int c = 0; c < sys.Classes.Length; c++)
            {
                string className = sys.Classes[c].TargetName;
                if (publicSet.Contains(className) && !publicClasses.Contains(className, StringComparer.Ordinal))
                {
                    publicClasses.Add(className);
                }
            }

            publicClasses.Sort(StringComparer.Ordinal);

            var scopes = new List<string>(sys.DeclaredScopes.Length);
            for (int s = 0; s < sys.DeclaredScopes.Length; s++)
            {
                scopes.Add(sys.DeclaredScopes[s]);
            }

            scopes.Sort(StringComparer.Ordinal);

            var variants = new List<string>();
            for (int r = 0; r < sys.Rules.Length; r++)
            {
                string? variant = sys.Rules[r].VariantName;
                if (!string.IsNullOrEmpty(variant) && !variants.Contains(variant, StringComparer.Ordinal))
                {
                    variants.Add(variant);
                }
            }

            variants.Sort(StringComparer.Ordinal);

            result.Add(new SchemaDesignSystemEntry(
                Name: sys.Name,
                NormalizedName: sys.NormalizedName,
                RelativePath: relPath,
                PublicClasses: publicClasses,
                DeclaredScopes: scopes,
                DeclaredVariants: variants,
                ResolvedTokens: ConvertThemeTokens(sys.ResolvedTokens)));
        }

        result.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.NormalizedName, b.NormalizedName));
        return result;
    }

    private static List<SchemaCustomThemeTokenEntry> ConvertThemeTokens(EquatableArray<CustomThemeTokenEntry> tokens)
    {
        var list = new List<SchemaCustomThemeTokenEntry>(tokens.Length);
        for (int i = 0; i < tokens.Length; i++)
        {
            CustomThemeTokenEntry token = tokens[i];
            string cssName = StylePropertySchema.GetThemeTokenPrefix(token.Kind) + token.TokenName;
            list.Add(new SchemaCustomThemeTokenEntry(
                Kind: token.Kind.ToString(),
                TokenName: token.TokenName,
                CssName: cssName,
                ValuePx: token.ValuePx));
        }

        list.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Kind, b.Kind);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.TokenName, b.TokenName);
        });
        return list;
    }

    private static void AppendStylingMarkdown(StringBuilder sb, RaviaSchemaDocument schema)
    {
        if (schema.StyleProperties is { Count: > 0 })
        {
            sb.AppendLine("## Stylesheet Properties");
            foreach (SchemaStylePropertyEntry p in schema.StyleProperties)
            {
                sb.Append("- `").Append(p.CanonicalName).Append('`');
                if (!string.IsNullOrEmpty(p.Alias))
                {
                    sb.Append(" (alias `").Append(p.Alias).Append("`)");
                }

                sb.Append(" — ").Append(p.Family).Append(" / ").Append(p.ValueKind)
                    .Append(" [impact: `").Append(p.Impact).Append("`, web: `").Append(p.WebCssProperty).AppendLine("`]");
            }

            sb.AppendLine();
        }

        if (schema.CustomThemeTokens is { Count: > 0 })
        {
            sb.AppendLine("## Project Custom Theme Tokens");
            foreach (SchemaCustomThemeTokenEntry t in schema.CustomThemeTokens)
            {
                sb.Append("- `").Append(t.CssName).Append("` (`").Append(t.Kind).Append("`): ")
                    .Append(t.ValuePx.ToString(CultureInfo.InvariantCulture)).AppendLine("px");
            }

            sb.AppendLine();
        }

        if (schema.DesignSystems is { Count: > 0 })
        {
            sb.AppendLine("## Project Design Systems");
            foreach (SchemaDesignSystemEntry sys in schema.DesignSystems)
            {
                sb.Append("- **").Append(sys.Name).Append("** (`").Append(sys.RelativePath).AppendLine("`)");
                if (sys.PublicClasses.Count > 0)
                {
                    sb.Append("  - Public classes: ").AppendLine(string.Join(", ", sys.PublicClasses.Select(static c => "`." + c + "`")));
                }

                if (sys.DeclaredScopes.Count > 0)
                {
                    sb.Append("  - Scopes: ").AppendLine(string.Join(", ", sys.DeclaredScopes.Select(static s => "`" + s + "`")));
                }

                if (sys.DeclaredVariants.Count > 0)
                {
                    sb.Append("  - Variants: ").AppendLine(string.Join(", ", sys.DeclaredVariants.Select(static v => "`" + v + "`")));
                }

                if (sys.ResolvedTokens.Count > 0)
                {
                    sb.Append("  - Resolved tokens: ")
                        .AppendLine(string.Join(", ", sys.ResolvedTokens.Select(static t => $"`{t.CssName}={t.ValuePx.ToString(CultureInfo.InvariantCulture)}px`")));
                }
            }

            sb.AppendLine();
        }
    }
}
