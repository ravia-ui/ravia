using System.Globalization;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class DiagnosticsHandler
{
    public static List<LspDiagnostic> CollectSyntaxDiagnostics(
        OpenDocument document,
        ComponentMetadataTable components = default,
        EquatableArray<string> localAssets = default,
        AssetPackageTable assetPackages = default,
        CustomThemeModel customTheme = default,
        StylesheetPublicClassCatalog publicClasses = default,
        bool hasExplicitTheme = false)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return new List<LspDiagnostic>();
        }

        if (document.Parsed.IsImportsFile)
        {
            return ConvertDiagnostics(document, document.Parsed.Diagnostics);
        }

        if (!hasExplicitTheme && localAssets.IsEmpty && assetPackages.IsEmpty && customTheme.IsEmpty)
        {
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(document.FilePath);
            localAssets = info.LocalAssets;
            customTheme = info.CustomTheme;
            if (!localAssets.IsEmpty)
            {
                assetPackages = AssetPackageTable.FromLocalOnly(localAssets, info.PackageId);
            }
        }

        GeneratedRazorResult emitted = RazorCodeEmitter.Emit(
            document.Parsed,
            assets: localAssets,
            components: components,
            assetPackages: assetPackages,
            customTheme: customTheme,
            publicClasses: publicClasses);
        return ConvertDiagnostics(document, emitted.Diagnostics);
    }

    public static async Task<List<LspDiagnostic>> CollectAllDiagnosticsAsync(
        OpenDocument document,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return await StylesheetNavigationHelper.CollectStylesheetOrThemeDiagnosticsAsync(document, workspace, ct).ConfigureAwait(false);
        }

        if (document.Parsed.IsImportsFile)
        {
            return ConvertDiagnostics(document, document.Parsed.Diagnostics);
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(document.FilePath);
        ComponentMetadataTable metadata = ComponentMetadataTable.Empty;
        AssetPackageTable assetPackages = info.LocalAssets.IsEmpty
            ? AssetPackageTable.Empty
            : AssetPackageTable.FromLocalOnly(info.LocalAssets, info.PackageId);
        CustomThemeModel customTheme = info.CustomTheme;
        StylesheetIdeContext stylesheets = snapshot?.Stylesheets
            ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);

        if (snapshot is not null)
        {
            metadata = !snapshot.ComponentMetadata.IsEmpty
                ? snapshot.ComponentMetadata
                : ComponentMetadataTable.Build(snapshot.SemanticModel.Compilation, [document.Parsed], ct);
            if (!snapshot.AssetPackages.IsEmpty)
            {
                assetPackages = snapshot.AssetPackages;
            }

            if (snapshot.Stylesheets is { ThemeFiles.Count: > 0 } || !snapshot.CustomTheme.IsEmpty)
            {
                customTheme = snapshot.CustomTheme;
            }
        }

        if (stylesheets.ThemeFiles.Count > 0)
        {
            customTheme = stylesheets.CustomTheme;
        }

        List<LspDiagnostic> diagnostics = CollectSyntaxDiagnostics(
            document,
            metadata,
            info.LocalAssets,
            assetPackages,
            customTheme,
            stylesheets.PublicCatalog,
            hasExplicitTheme: true);

        // Surface live compile-time @page route & navigation literal RAV061 diagnostics.
        RouteCompletionAndHoverHelper.CollectRouteDiagnostics(document, snapshot, diagnostics, ct);

        // Skip Roslyn semantic diagnostics when syntax errors already exist so we don't cascade noise.
        if (snapshot is null || diagnostics.Any(d => d.Severity == 1 && !string.Equals(d.Code, "RAV061", StringComparison.Ordinal)))
        {
            return diagnostics;
        }

        foreach (Diagnostic roslynDiag in snapshot.SemanticModel.GetDiagnostics(cancellationToken: ct))
        {
            if (roslynDiag.Severity < DiagnosticSeverity.Warning)
            {
                continue;
            }

            if (roslynDiag.Location.SourceTree != snapshot.ProjectedTree)
            {
                continue;
            }

            int pStart = roslynDiag.Location.SourceSpan.Start;
            int pLen = roslynDiag.Location.SourceSpan.Length;
            if (!snapshot.Projected.SpanMap.TryMapProjectedSpanToRavia(pStart, pLen, out int raviaStart, out int raviaLen))
            {
                continue;
            }

            diagnostics.Add(new LspDiagnostic
            {
                Range = document.Positions.GetRange(raviaStart, Math.Max(1, raviaLen)),
                Severity = roslynDiag.Severity == DiagnosticSeverity.Error ? 1 : 2,
                Code = roslynDiag.Id,
                Source = "ravia-csharp",
                Message = roslynDiag.GetMessage(CultureInfo.InvariantCulture),
            });
        }

        return diagnostics;
    }

    private static List<LspDiagnostic> ConvertDiagnostics(
        OpenDocument document,
        EquatableArray<RazorDiagnosticInfo> diags)
    {
        var results = new List<LspDiagnostic>(diags.Length);
        var seen = new HashSet<(string Id, int Start, int Length)>();

        for (int i = 0; i < diags.Length; i++)
        {
            RazorDiagnosticInfo info = diags[i];
            if (!seen.Add((info.Id, info.Span.StartOffset, info.Span.Length)))
            {
                continue;
            }

            DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(info.Id);
            string message = FormatMessage(descriptor, info.Arg0, info.Arg1);
            int severity = descriptor.DefaultSeverity switch
            {
                DiagnosticSeverity.Error => 1,
                DiagnosticSeverity.Warning => 2,
                DiagnosticSeverity.Info => 3,
                _ => 4,
            };

            results.Add(new LspDiagnostic
            {
                Range = document.Positions.GetRange(info.Span),
                Severity = severity,
                Code = info.Id,
                Source = "ravia",
                Message = message,
            });
        }

        return results;
    }

    private static string FormatMessage(DiagnosticDescriptor descriptor, string arg0, string? arg1)
    {
        string format = descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture);
        return arg1 is null
            ? string.Format(CultureInfo.InvariantCulture, format, arg0)
            : string.Format(CultureInfo.InvariantCulture, format, arg0, arg1);
    }
}
