using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.WebCss;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Standalone Roslyn <see cref="IIncrementalGenerator"/> for project-root <c>Styles/*.ravia.css</c>
/// design-system stylesheets and <c>[RaviaStyleTarget]</c> / <c>[assembly: RaviaStyleManifest]</c>
/// library manifests. Emits NativeAOT-safe, Hot-Reload-friendly <c>RaviaStyleManifest.g.cs</c> and
/// <c>RaviaStyleProviders.g.cs</c> with zero runtime reflection and read-only <c>ravia.theme.*</c> context.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class RaviaStylesheetGenerator : IIncrementalGenerator
{
    private const string StylesheetSuffix = ".ravia.css";

    private readonly StyleHashFunc? _hashFuncOverride;

    /// <summary>Creates the default <see cref="RaviaStylesheetGenerator"/> using canonical 64-bit FNV-1a hashing.</summary>
    public RaviaStylesheetGenerator()
        : this(hashFuncOverride: null)
    {
    }

    /// <summary>Internal test constructor allowing deterministic <c>RAV099</c> hash collision injection.</summary>
    internal RaviaStylesheetGenerator(StyleHashFunc? hashFuncOverride)
    {
        _hashFuncOverride = hashFuncOverride;
    }

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        StyleHashFunc? hashFunc = _hashFuncOverride;

        IncrementalValueProvider<StylesheetProjectOptions> projectOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? projectDir);
                provider.GlobalOptions.TryGetValue("build_property.RootNamespace", out string? rootNs);
                provider.GlobalOptions.TryGetValue("build_property.RaviaStyleSelectorsVisibility", out string? selVis);
                provider.GlobalOptions.TryGetValue("build_property._RaviaPackageId", out string? raviaPkgId);
                provider.GlobalOptions.TryGetValue("build_property.PackageId", out string? pkgId);
                provider.GlobalOptions.TryGetValue("build_property.RaviaEmitWeb", out string? rawEmitWeb);
                string? effectivePkg = !string.IsNullOrWhiteSpace(raviaPkgId)
                    ? raviaPkgId!.Trim()
                    : (!string.IsNullOrWhiteSpace(pkgId) ? pkgId!.Trim() : null);
                bool internalSelectors = string.Equals(selVis?.Trim(), "internal", StringComparison.OrdinalIgnoreCase);
                return new StylesheetProjectOptions(
                    string.IsNullOrWhiteSpace(projectDir) ? null : projectDir!.Trim(),
                    string.IsNullOrWhiteSpace(rootNs) ? null : rootNs!.Trim(),
                    internalSelectors,
                    effectivePkg,
                    string.IsNullOrWhiteSpace(rawEmitWeb) ? null : rawEmitWeb!.Trim());
            })
            .WithTrackingName("RaviaStylesheet.ProjectOptions");

        IncrementalValueProvider<StylesheetWebCapabilities> webCapabilities = projectOptions
            .Select(static (opts, _) => opts.RawEmitWeb)
            .Combine(context.CompilationProvider)
            .Select(static (pair, _) =>
            {
                bool emitWeb = WebCssStylesheetEmitter.ProbeShouldEmitWeb(pair.Left, pair.Right);
                if (!emitWeb)
                {
                    return new StylesheetWebCapabilities(false, false, false, pair.Right.AssemblyName);
                }

                INamedTypeSymbol? cssRegSym = pair.Right.GetTypeByMetadataName("Ravia.Web.RaviaWebCssRegistry");
                bool hasCssReg = cssRegSym is not null;
                bool hasStyleNameReg = cssRegSym is not null &&
                    !cssRegSym.GetMembers("RegisterStyleScopeName").IsEmpty &&
                    !cssRegSym.GetMembers("RegisterStyleVariantName").IsEmpty;
                return new StylesheetWebCapabilities(true, hasCssReg, hasStyleNameReg, pair.Right.AssemblyName);
            })
            .WithTrackingName("RaviaStylesheet.WebCapabilities");

        IncrementalValueProvider<string?> projectDirProvider = projectOptions
            .Select(static (opts, _) => opts.ProjectDir)
            .WithTrackingName("RaviaStylesheet.ProjectDir");

        // Discover local [RaviaStyleTarget] and [RaviaStylePart] classes/records via ForAttributeWithMetadataName.
        IncrementalValuesProvider<LocalStyleTargetCandidate> localTargets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: "Ravia.RaviaStyleTargetAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                transform: static (ctx, _) => StyleManifestTable.ExtractTargetCandidate(ctx))
            .Where(static c => c.HasValue)
            .Select(static (c, _) => c!.Value)
            .WithTrackingName("RaviaStylesheet.LocalTargets");

        IncrementalValuesProvider<LocalStyleTargetCandidate> localPartTargets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: "Ravia.RaviaStylePartAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                transform: static (ctx, _) => StyleManifestTable.ExtractTargetCandidate(ctx))
            .Where(static c => c.HasValue)
            .Select(static (c, _) => c!.Value)
            .WithTrackingName("RaviaStylesheet.LocalParts");

        // Build manifest table + diagnostics; project the span-free Table separately so unrelated C# edits stay Cached!
        IncrementalValueProvider<StyleManifestBuildResult> manifestBuild = context.CompilationProvider
            .Combine(localTargets.Collect().Combine(localPartTargets.Collect()))
            .Select((pair, ct) => StyleManifestTable.Build(
                pair.Left,
                pair.Right.Left,
                pair.Right.Right,
                hashFunc,
                ct))
            .WithTrackingName("RaviaStylesheet.ManifestBuild");

        IncrementalValueProvider<StyleManifestTable> manifestTable = manifestBuild
            .Select(static (res, _) => res.Table)
            .WithTrackingName("RaviaStylesheet.ManifestTable");

        IncrementalValueProvider<bool> hasManifestErrors = manifestBuild
            .Select(static (res, _) => !res.Diagnostics.IsEmpty)
            .WithTrackingName("RaviaStylesheet.HasManifestErrors");

        // Emit current-assembly manifest diagnostics and RaviaStyleManifest.g.cs (0 files when nothing to export).
        context.RegisterSourceOutput(manifestBuild, static (spc, res) =>
        {
            ReportDiagnostics(spc, res.Diagnostics);
            string? manifestSrc = ComponentStyleEmitter.EmitManifest(res.Table, hasDiagnostics: !res.Diagnostics.IsEmpty);
            if (manifestSrc is not null)
            {
                spc.AddSource(ComponentStyleEmitter.ManifestHintName, manifestSrc);
            }
        });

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
            .Combine(themeContext.Combine(manifestTable))
            .Select((pair, _) =>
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
                    pair.Right.Left,
                    hashFunc,
                    pair.Right.Right);
            })
            .WithTrackingName("RaviaStylesheet.ResolvedCatalog");

        IncrementalValueProvider<(((((string? RootNamespace, bool InternalSelectors, string? EffectivePackageId) Opts, bool HasManifestErrors) Meta, StyleManifestTable Manifest) Left, ResolvedStylesheetCatalog Catalog) Core, (StylesheetWebCapabilities WebCaps, CustomThemeModel Theme) Web)> emissionInput = projectOptions
            .Select(static (opts, _) => (opts.RootNamespace, opts.InternalSelectors, opts.EffectivePackageId))
            .Combine(hasManifestErrors)
            .Combine(manifestTable)
            .Combine(resolvedCatalog)
            .Combine(webCapabilities.Combine(themeContext))
            .WithTrackingName("RaviaStylesheet.EmissionInput");

        // Emit stylesheet diagnostics and (when both stylesheet & manifest are error-free, T3)
        // RaviaStyleProviders.g.cs, RaviaStyleSelectors.g.cs, and (when Web is enabled) RaviaWebDesignSystemCss.g.cs.
        context.RegisterSourceOutput(emissionInput, static (spc, pair) =>
        {
            ResolvedStylesheetCatalog catalog = pair.Core.Catalog;
            ReportDiagnostics(spc, catalog.Diagnostics);

            bool hasManifestErrors = pair.Core.Left.Meta.HasManifestErrors;
            if (hasManifestErrors)
            {
                return;
            }

            string? rootNs = pair.Core.Left.Meta.Opts.RootNamespace;
            string? providerSource = ComponentStyleEmitter.EmitProviders(rootNs, catalog, pair.Core.Left.Manifest);
            if (providerSource is not null)
            {
                spc.AddSource(ComponentStyleEmitter.ProvidersHintName, providerSource);
            }

            string? selectorsSource = ComponentStyleEmitter.EmitSelectors(
                rootNs,
                pair.Core.Left.Manifest,
                catalog,
                hasManifestErrors,
                pair.Core.Left.Meta.Opts.InternalSelectors);
            if (selectorsSource is not null)
            {
                spc.AddSource(ComponentStyleEmitter.SelectorsHintName, selectorsSource);
            }

            StylesheetWebCapabilities webCaps = pair.Web.WebCaps;
            if (webCaps.EmitWeb && catalog.Diagnostics.IsEmpty)
            {
                string? effectivePkg = pair.Core.Left.Meta.Opts.EffectivePackageId ?? webCaps.AssemblyName;
                string? webCssSource = WebCssDesignSystemEmitter.EmitSource(
                    rootNs,
                    effectivePkg,
                    webCaps.HasCssRegistry,
                    webCaps.HasStyleNameRegistry,
                    catalog,
                    pair.Web.Theme);
                if (webCssSource is not null)
                {
                    spc.AddSource(WebCssDesignSystemEmitter.HintName, webCssSource);
                }
            }
        });
    }

    private static void ReportDiagnostics(SourceProductionContext spc, EquatableArray<StylesheetDiagnostic> diagnostics)
    {
        for (int i = 0; i < diagnostics.Length; i++)
        {
            StylesheetDiagnostic d = diagnostics[i];
            Location loc = string.IsNullOrEmpty(d.FilePath)
                ? Location.None
                : d.Span.ToLocation(d.FilePath);
            spc.ReportDiagnostic(Diagnostic.Create(
                RaviaDiagnostics.Resolve(d.DiagnosticId),
                loc,
                d.Subject,
                d.Message));
        }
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

    private readonly record struct StylesheetProjectOptions(
        string? ProjectDir,
        string? RootNamespace,
        bool InternalSelectors,
        string? EffectivePackageId,
        string? RawEmitWeb);

    private readonly record struct StylesheetWebCapabilities(
        bool EmitWeb,
        bool HasCssRegistry,
        bool HasStyleNameRegistry,
        string? AssemblyName);
}
