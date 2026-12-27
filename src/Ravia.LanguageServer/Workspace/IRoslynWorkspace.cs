using Microsoft.CodeAnalysis;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal sealed class SemanticSnapshot
{
    public required SemanticModel SemanticModel { get; init; }
    public required SyntaxTree ProjectedTree { get; init; }
    public required ProjectedDocument Projected { get; init; }
    public required IReadOnlyDictionary<string, string> PeerRaviaFilesByComponent { get; init; }
    public string? EffectiveNamespace { get; init; }
    public ComponentMetadataTable ComponentMetadata { get; init; }
    public AssetPackageTable AssetPackages { get; init; }
    public CustomThemeModel CustomTheme { get; init; }
    public StylesheetIdeContext? Stylesheets { get; init; }
    public IReadOnlyDictionary<(string TypeFullName, string MemberName), LspLocation>? LocalizationKeyLocations { get; init; }
    public IReadOnlyList<RazorDocumentModel>? PeerParsedDocuments { get; init; }
}

/// <summary>
/// Abstraction over Roslyn semantic compilation loading (project-scoped <see cref="MsBuildRoslynWorkspace"/>
/// in production, or <see cref="DirectCompilationWorkspace"/> as fast fallback and unit-test host).
/// </summary>
internal interface IRoslynWorkspace : IDisposable
{
    Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
        OpenDocument document,
        int probeRaviaOffset = -1,
        string? probeExpression = null,
        CancellationToken ct = default);

    Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
        OpenDocument document,
        IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
        CancellationToken ct = default) =>
        GetSemanticSnapshotAsync(document, probeRaviaOffset: -1, probeExpression: null, ct);

    Task<StylesheetIdeContext> GetStylesheetContextAsync(
        OpenDocument document,
        CancellationToken ct = default) => Task.FromResult(StylesheetIdeContext.Empty);

    Task<StylesheetIdeContext> GetStylesheetContextAsync(
        OpenDocument document,
        IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
        bool throwOnReadError = false,
        CancellationToken ct = default) =>
        GetStylesheetContextAsync(document, ct);

    void InvalidateFile(string filePath);

    /// <summary>
    /// Returns the MSBuild-evaluated referenced project directories for the owning project of
    /// <paramref name="filePath"/> when available, or <see langword="null"/> if not yet loaded.
    /// </summary>
    IReadOnlySet<string>? TryGetEvaluatedReferencedProjectDirectories(string filePath) => null;

    /// <summary>Attaches a live snapshot provider for unsaved open document texts in the active LSP session.</summary>
    void AttachOpenDocumentProvider(Func<IReadOnlyDictionary<string, string>> provider) { }
}
