using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler;

public sealed partial class RaviaRazorGenerator
{
    /// <summary>
    /// Builds the read-only, incremental <see cref="StylesheetPublicClassCatalog"/> pipeline for
    /// <see cref="RaviaRazorGenerator"/>. Projects a strictly span-free, symbol-free
    /// <see cref="StyleManifestTable"/> before combining with project-root <c>Styles/*.ravia.css</c>
    /// files so unrelated C# edits keep the <c>RaviaRazor.StylesheetPublicClasses</c> step cached.
    /// </summary>
    private static IncrementalValueProvider<StylesheetPublicClassCatalog> BuildStylesheetPublicClassesProvider(
        IncrementalGeneratorInitializationContext context,
        IncrementalValueProvider<string?> stylesheetProjectDir,
        IncrementalValueProvider<CustomThemeModel> stylesheetThemeContext)
    {
        IncrementalValuesProvider<LocalStyleTargetCandidate> localTargets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: "Ravia.RaviaStyleTargetAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                transform: static (ctx, _) => StyleManifestTable.ExtractTargetCandidate(ctx))
            .Where(static c => c.HasValue)
            .Select(static (c, _) => c!.Value);

        IncrementalValuesProvider<LocalStyleTargetCandidate> localPartTargets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: "Ravia.RaviaStylePartAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                transform: static (ctx, _) => StyleManifestTable.ExtractTargetCandidate(ctx))
            .Where(static c => c.HasValue)
            .Select(static (c, _) => c!.Value);

        IncrementalValueProvider<StyleManifestTable> manifestTable = context.CompilationProvider
            .Combine(localTargets.Collect().Combine(localPartTargets.Collect()))
            .Select(static (pair, ct) => StyleManifestTable.Build(
                pair.Left,
                pair.Right.Left,
                pair.Right.Right,
                hashFunc: null,
                ct).Table);

        return context.AdditionalTextsProvider
            .Where(static text => !string.IsNullOrEmpty(text.Path) && text.Path.EndsWith(".ravia.css", StringComparison.OrdinalIgnoreCase))
            .Select(static (text, ct) => new StylesheetSourceFile(
                text.Path,
                RaviaStylesheetGenerator.ExtractSystemName(text.Path),
                text.GetText(ct)?.ToString() ?? string.Empty))
            .Collect()
            .Combine(stylesheetProjectDir.Combine(stylesheetThemeContext).Combine(manifestTable))
            .Select(static (pair, _) =>
            {
                ImmutableArray<StylesheetSourceFile> all = pair.Left;
                if (all.IsDefaultOrEmpty)
                {
                    return StylesheetPublicClassCatalog.Empty;
                }

                string? projectDir = pair.Right.Left.Left;
                var rootStyles = new List<StylesheetSourceFile>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    if (RaviaStylesheetGenerator.IsProjectRootStylesheetFile(all[i].Path, projectDir))
                    {
                        rootStyles.Add(all[i]);
                    }
                }

                return rootStyles.Count == 0
                    ? StylesheetPublicClassCatalog.Empty
                    : StylesheetPublicClassCatalog.Build(
                        EquatableArray<StylesheetSourceFile>.FromList(rootStyles),
                        pair.Right.Left.Right,
                        pair.Right.Right);
            })
            .WithTrackingName("RaviaRazor.StylesheetPublicClasses");
    }

    private static void ProbeM16WebCapabilities(
        INamedTypeSymbol? builderSym,
        INamedTypeSymbol? cssRegSym,
        out bool hasM16StyleApi,
        out bool hasCustomColorSlotApi)
    {
        hasM16StyleApi = builderSym is not null &&
            builderSym.GetMembers("SetNodeStyleMetadata").Length > 0 &&
            builderSym.GetMembers("SetNodeDirection").Length > 0 &&
            builderSym.GetMembers("PushDirection").Length > 0 &&
            builderSym.GetMembers("PushStyleScope").Length > 0 &&
            builderSym.GetMembers("HasActiveStyleContext").Length > 0 &&
            builderSym.GetMembers("ActiveStyleProvider").Length > 0 &&
            builderSym.GetMembers("GetActiveBreakpointBucket").Length > 0;

        hasCustomColorSlotApi = cssRegSym is not null &&
            cssRegSym.GetMembers("RegisterCustomColorSlot").Length > 0;
    }
}
