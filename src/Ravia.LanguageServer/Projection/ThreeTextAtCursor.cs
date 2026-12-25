using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Projection;

/// <summary>Tells completion and hover whether the <c>&lt;Text&gt;</c> at the cursor is 3D text or UI text.</summary>
internal static class ThreeTextAtCursor
{
    /// <summary>
    /// Returns the full name of the 3D text component if <paramref name="tagName"/> at <paramref name="tagStart"/> means it,
    /// and otherwise <paramref name="tagName"/> itself. A snapshot that was needed for it is returned too, so that the caller does
    /// not build a second one.
    /// </summary>
    /// <remarks>
    /// The tag is often half typed, and the parser drops a tag without an end. So the source up to the tag is parsed with a
    /// finished tag in its place: the elements around it are kept although they are not closed yet.
    /// </remarks>
    public static async Task<(string? TagName, SemanticSnapshot? Snapshot)> ResolveAsync(
        OpenDocument document,
        string? tagName,
        int tagStart,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (!string.Equals(tagName, ThreeTextRewriter.ShortTag, StringComparison.Ordinal) || tagStart < 1 ||
            document.Text.LastIndexOf("ThreeCanvas", tagStart, StringComparison.Ordinal) < 0)
        {
            return (tagName, null);
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return (tagName, null);
        }

        string before = document.Text.Substring(0, tagStart) + ThreeTextRewriter.ShortTag + " />";
        RazorDocumentModel parsed = RazorParser.Parse(document.FilePath, before, document.RootNamespace, document.ProjectDirectory) with
        {
            Namespace = snapshot.EffectiveNamespace ?? document.Parsed.Namespace,
            Usings = document.Parsed.Usings,
        };
        var shortTexts = new List<RazorElementNode>();
        _ = ThreeTextRewriter.Rewrite(parsed, snapshot.ComponentMetadata, [], shortTexts);
        return (shortTexts.Exists(text => text.Span.StartOffset == tagStart - 1) ? ThreeTextRewriter.TextTag : tagName, snapshot);
    }
}
