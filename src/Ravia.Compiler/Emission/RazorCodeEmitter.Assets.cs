using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private string EmitEmbeddedAssetOrDiagnostic(string normalized, SourceSpan span)
    {
        if (TryResolveEmbeddedAsset(normalized, out string? assemblyExpr, out string? logicalName, out string suggestion))
        {
            return $"global::Ravia.ImageSource.FromEmbedded({assemblyExpr}, \"{EscapeCSharpString(logicalName!)}\")";
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV021", span, normalized, suggestion));
        return "global::Ravia.ImageSource.None";
    }

    private string ResolveIconSrcAttr(RazorAttributeNode attr, out bool isStaticLiteral)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }

            isStaticLiteral = false;
            return $"(global::Ravia.RaviaIconAsset?)({attr.Value})";
        }

        isStaticLiteral = true;
        string raw = attr.Value.Trim();
        if (raw.Length == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV021", attr.Span, raw, string.Empty));
            return "global::Ravia.RaviaIconAsset.Empty";
        }

        string normalized = raw.StartsWith("asset://", StringComparison.OrdinalIgnoreCase)
            ? NormalizeAssetPath(raw.Substring("asset://".Length))
            : NormalizeAssetPath(raw);

        if (TryResolveEmbeddedAsset(normalized, out string? assemblyExpr, out string? logicalName, out string suggestion))
        {
            return $"global::Ravia.RaviaIconAsset.FromEmbedded({assemblyExpr}, \"{EscapeCSharpString(logicalName!)}\")";
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV021", attr.Span, normalized, suggestion));
        return "global::Ravia.RaviaIconAsset.Empty";
    }

    private bool TryResolveEmbeddedAsset(
        string normalized,
        out string? assemblyExpr,
        out string? logicalName,
        out string suggestion)
    {
        if (!_assetPackages.IsEmpty)
        {
            return _assetPackages.TryResolveAssetUri(
                normalized,
                _doc.ComponentName,
                out assemblyExpr,
                out logicalName,
                out suggestion);
        }

        if (HasDeclaredAsset(normalized))
        {
            assemblyExpr = $"typeof({_doc.ComponentName}).Assembly";
            logicalName = normalized;
            suggestion = string.Empty;
            return true;
        }

        string[] candidates = new string[_assets.Length];
        for (int i = 0; i < _assets.Length; i++)
        {
            candidates[i] = _assets[i];
        }

        assemblyExpr = null;
        logicalName = null;
        suggestion = TailwindSuggestions.FormatDidYouMeanFromList(normalized, candidates);
        return false;
    }

    private bool HasDeclaredAsset(string normalized)
    {
        if (!_assetPackages.IsEmpty && _assetPackages.HasLocalAsset(normalized))
        {
            return true;
        }

        for (int i = 0; i < _assets.Length; i++)
        {
            if (string.Equals(_assets[i], normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
