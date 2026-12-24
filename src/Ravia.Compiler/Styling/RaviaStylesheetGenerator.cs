using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Standalone Roslyn <see cref="IIncrementalGenerator"/> for project-root <c>Styles/*.ravia.css</c>
/// design-system stylesheets. Parses, resolves, and validates stylesheets incrementally with read-only
/// project-root <c>ravia.theme.{css,json}</c> context (suppressing duplicate theme diagnostics owned
/// by <see cref="RaviaRazorGenerator"/>).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class RaviaStylesheetGenerator : IIncrementalGenerator
{
    private const string StylesheetSuffix = ".ravia.css";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValueProvider<string?> projectDirProvider = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? projectDir);
                return string.IsNullOrWhiteSpace(projectDir) ? null : projectDir!.Trim();
            })
            .WithTrackingName("RaviaStylesheet.ProjectDir");

        // Filter by filename suffix BEFORE calling GetText(ct) so unrelated .ravia/.razor edits never read stylesheet text.
        IncrementalValuesProvider<ThemeSourceFile> rawThemeFiles = context.AdditionalTextsProvider
            .Where(static text => IsThemeCandidateFile(text.Path))
            .Select(static (text, ct) => new ThemeSourceFile(
                text.Path,
                text.GetText(ct)?.ToString() ?? string.Empty,
                text.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)))
            .WithTrackingName("RaviaStylesheet.RawThemeFiles");

        // Read-only theme context: strips CustomThemeModel.Diagnostics so RaviaRazorGenerator stays sole emitter of RAV034/RAV092 for ravia.theme.*.
        IncrementalValueProvider<CustomThemeModel> themeContext = rawThemeFiles
            .Collect()
            .Combine(projectDirProvider)
            .Select(static (pair, _) =>
            {
                ImmutableArray<ThemeSourceFile> all = pair.Left;
                string? projectDir = pair.Right;
                if (all.IsDefaultOrEmpty)
                {
                    return CustomThemeModel.Empty;
                }

                var rootFiles = new List<ThemeSourceFile>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    if (CustomThemeParser.IsRootThemeFile(all[i].Path, projectDir))
                    {
                        rootFiles.Add(all[i]);
                    }
                }

                return rootFiles.Count == 0
                    ? CustomThemeModel.Empty
                    : CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(rootFiles)).WithoutDiagnostics();
            })
            .WithTrackingName("RaviaStylesheet.ThemeContext");

        IncrementalValuesProvider<StylesheetSourceFile> rawStylesheets = context.AdditionalTextsProvider
            .Where(static text => HasStylesheetSuffix(text.Path))
            .Select(static (text, ct) => new StylesheetSourceFile(
                text.Path,
                ExtractSystemName(text.Path),
                text.GetText(ct)?.ToString() ?? string.Empty))
            .WithTrackingName("RaviaStylesheet.RawStylesheets");

        IncrementalValuesProvider<ParsedStylesheetDocument> parsedDocuments = rawStylesheets
            .Combine(projectDirProvider)
            .Where(static pair => IsProjectRootStylesheetFile(pair.Left.Path, pair.Right))
            .Select(static (pair, _) => ComponentStyleParser.Parse(pair.Left))
            .WithTrackingName("RaviaStylesheet.ParsedDocuments");

        IncrementalValueProvider<ResolvedStylesheetCatalog> resolvedCatalog = parsedDocuments
            .Collect()
            .Combine(themeContext)
            .Select(static (pair, _) =>
            {
                if (pair.Left.IsDefaultOrEmpty)
                {
                    return ResolvedStylesheetCatalog.Empty;
                }

                // Deduplicate identical exact-case (Ordinal) paths while preserving case-distinct files
                // (e.g., Styles/Glass.ravia.css vs Styles/glass.ravia.css) for RAV093 collision detection.
                var seenExactPaths = new HashSet<string>(StringComparer.Ordinal);
                var uniqueDocs = new List<ParsedStylesheetDocument>(pair.Left.Length);
                for (int i = 0; i < pair.Left.Length; i++)
                {
                    ParsedStylesheetDocument doc = pair.Left[i];
                    if (seenExactPaths.Add(doc.FilePath.Replace('\\', '/')))
                    {
                        uniqueDocs.Add(doc);
                    }
                }

                return ComponentStyleResolver.Resolve(
                    EquatableArray<ParsedStylesheetDocument>.FromList(uniqueDocs),
                    pair.Right);
            })
            .WithTrackingName("RaviaStylesheet.ResolvedCatalog");

        // B9a emits zero .g.cs files (preserving no-style apps); B9b emits generated IStyleProvider classes.
        context.RegisterSourceOutput(resolvedCatalog, static (spc, catalog) =>
        {
            for (int i = 0; i < catalog.Diagnostics.Length; i++)
            {
                StylesheetDiagnostic d = catalog.Diagnostics[i];
                Location loc = string.IsNullOrEmpty(d.FilePath)
                    ? Location.None
                    : d.Span.ToLocation(d.FilePath);
                spc.ReportDiagnostic(Diagnostic.Create(
                    RaviaDiagnostics.Resolve(d.DiagnosticId),
                    loc,
                    d.Subject,
                    d.Message));
            }
        });
    }

    internal static bool IsProjectRootStylesheetFile(string path, string? projectDir)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normPath = path.Replace('\\', '/');
        if (!normPath.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int lastSlash = normPath.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return false;
        }

        string fileName = normPath.Substring(lastSlash + 1);
        int stemLength = fileName.Length - StylesheetSuffix.Length;
        if (stemLength <= 0)
        {
            return false;
        }

        string dir = normPath.Substring(0, lastSlash).TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(projectDir))
        {
            string expectedDir = projectDir!.Replace('\\', '/').TrimEnd('/') + "/Styles";
            return string.Equals(dir, expectedDir, StringComparison.OrdinalIgnoreCase);
        }

        if (dir.StartsWith("./", StringComparison.Ordinal))
        {
            dir = dir.Substring(2);
        }

        return string.Equals(dir, "Styles", StringComparison.OrdinalIgnoreCase);
    }

    internal static string ExtractSystemName(string path)
    {
        string normPath = path.Replace('\\', '/');
        int lastSlash = normPath.LastIndexOf('/');
        string fileName = lastSlash >= 0 ? normPath.Substring(lastSlash + 1) : normPath;
        if (fileName.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase) &&
            fileName.Length > StylesheetSuffix.Length)
        {
            return fileName.Substring(0, fileName.Length - StylesheetSuffix.Length);
        }

        return fileName;
    }

    private static bool HasStylesheetSuffix(string path) =>
        !string.IsNullOrEmpty(path) &&
        path.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase);

    private static bool IsThemeCandidateFile(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        string normPath = path.Replace('\\', '/');
        int lastSlash = normPath.LastIndexOf('/');
        string fileName = lastSlash >= 0 ? normPath.Substring(lastSlash + 1) : normPath;
        return string.Equals(fileName, "ravia.theme.json", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "ravia.theme.css", StringComparison.OrdinalIgnoreCase);
    }
}
