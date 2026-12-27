using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class CodeActionHandler
{
    public static List<LspCodeAction> Handle(OpenDocument document, CodeActionParams request)
    {
        var actions = new List<LspCodeAction>();
        if (request.Context.Diagnostics is null || request.Context.Diagnostics.Count == 0)
        {
            return actions;
        }

        for (int i = 0; i < request.Context.Diagnostics.Count; i++)
        {
            LspDiagnostic diag = request.Context.Diagnostics[i];
            bool isTailwind = string.Equals(diag.Code, "RAV010", StringComparison.Ordinal);
            bool isPageRoute = string.Equals(diag.Code, "RAV061", StringComparison.Ordinal);
            bool isStyleDiag = diag.Code is "RAV091" or "RAV094" or "RAV095" or "RAV096";
            if (!isTailwind && !isPageRoute && !isStyleDiag)
            {
                continue;
            }

            if (!TryExtractSuggestedToken(diag.Message, out string suggestedBase))
            {
                continue;
            }

            int startOff = document.Positions.GetOffset(diag.Range.Start);
            int endOff = document.Positions.GetOffset(diag.Range.End);
            string currentText = endOff > startOff && endOff <= document.Text.Length
                ? document.Text.Substring(startOff, endOff - startOff)
                : string.Empty;
            string replacement = suggestedBase;
            if (isTailwind)
            {
                // Preserve ALL stacked Tailwind variant prefixes (e.g. `sm:hover:bg-acccent` -> `sm:hover:bg-accent`).
                int colonIdx = currentText.LastIndexOf(':');
                if (colonIdx > 0 && suggestedBase.IndexOf(':') < 0)
                {
                    replacement = currentText.Substring(0, colonIdx + 1) + suggestedBase;
                }
            }
            else if (isPageRoute)
            {
                replacement = FormatRouteQuickFixReplacement(currentText, suggestedBase);
            }
            else if (isStyleDiag)
            {
                replacement = FormatStyleQuickFixReplacement(currentText, suggestedBase);
            }

            actions.Add(new LspCodeAction
            {
                Title = $"Replace with '{suggestedBase}'",
                Kind = "quickfix",
                Diagnostics = new List<LspDiagnostic> { diag },
                IsPreferred = true,
                Edit = new LspWorkspaceEdit
                {
                    Changes = new Dictionary<string, List<LspTextEdit>>(StringComparer.Ordinal)
                    {
                        [document.Uri] = new List<LspTextEdit>
                        {
                            new() { Range = diag.Range, NewText = replacement },
                        },
                    },
                },
            });
        }

        return actions;
    }

    internal static string FormatStyleQuickFixReplacement(string currentText, string suggested)
    {
        if (string.IsNullOrEmpty(currentText))
        {
            return suggested;
        }

        // Case 1: Full attribute span like `Variant="primry"` or `Variant='primry'` -> preserve `Attr="..."` / `Attr='...'`.
        int eqDoubleQuote = currentText.IndexOf("=\"", StringComparison.Ordinal);
        if (eqDoubleQuote > 0 && currentText.EndsWith("\"", StringComparison.Ordinal))
        {
            return currentText.Substring(0, eqDoubleQuote + 2) + suggested + "\"";
        }

        int eqSingleQuote = currentText.IndexOf("='", StringComparison.Ordinal);
        if (eqSingleQuote > 0 && currentText.EndsWith("'", StringComparison.Ordinal))
        {
            return currentText.Substring(0, eqSingleQuote + 2) + suggested + "'";
        }

        // Case 2: Quoted literal like `"primry"` or `'primry'` -> preserve quotes.
        if (currentText.Length >= 2 &&
            ((currentText[0] == '"' && currentText[currentText.Length - 1] == '"') ||
             (currentText[0] == '\'' && currentText[currentText.Length - 1] == '\'')))
        {
            char q = currentText[0];
            return q + suggested + q;
        }

        // Case 3: `@part fil` -> preserve `@part ` prefix when suggested is bare part name.
        if (currentText.StartsWith("@part ", StringComparison.Ordinal) &&
            !suggested.StartsWith("@part", StringComparison.Ordinal))
        {
            return "@part " + suggested;
        }

        // Case 4: `var(--spacing-cntrol)` -> preserve `var(...)` wrapper when suggested is `--...`.
        if (currentText.StartsWith("var(", StringComparison.Ordinal) &&
            currentText.EndsWith(")", StringComparison.Ordinal) &&
            !suggested.StartsWith("var(", StringComparison.Ordinal))
        {
            return "var(" + suggested + ")";
        }

        // Case 4.5: Prefixed `@apply` utility token (e.g. `hover:bg-acccent` or `sm:hover:bg-acccent`) ->
        // preserve all stacked Tailwind variant prefixes and replace only the final utility token.
        if (TrySplitUtilityVariantPrefix(currentText, out string variantPrefix) &&
            suggested.IndexOf(':') < 0)
        {
            return variantPrefix + suggested;
        }

        // Case 4.6: Target selector with `.variant` suffix (e.g. `Buton.primary` or `Acme/Buton.compact`) ->
        // preserve `.variant` suffix when suggested is the target name.
        if (!currentText.StartsWith(".", StringComparison.Ordinal) &&
            !currentText.StartsWith("@", StringComparison.Ordinal) &&
            currentText.IndexOf(':') < 0 &&
            !ContainsWhitespace(currentText))
        {
            int slash = currentText.IndexOf('/');
            int dot = currentText.IndexOf('.', slash >= 0 ? slash + 1 : 0);
            int sugSlash = suggested.IndexOf('/');
            int sugDot = suggested.IndexOf('.', sugSlash >= 0 ? sugSlash + 1 : 0);
            if (dot > 0 && sugDot < 0)
            {
                return suggested + currentText.Substring(dot);
            }
        }

        // Case 5: `prop: val;` declaration span where suggested is a property name -> replace property before ':'.
        int colon = currentText.IndexOf(':');
        if (colon > 0 && !suggested.Contains(':', StringComparison.Ordinal) &&
            !currentText.StartsWith("@", StringComparison.Ordinal))
        {
            return suggested + currentText.Substring(colon);
        }

        return suggested;
    }

    private static bool TrySplitUtilityVariantPrefix(string token, out string variantPrefix)
    {
        variantPrefix = string.Empty;
        if (string.IsNullOrEmpty(token) || ContainsWhitespace(token))
        {
            return false;
        }

        int lastColon = token.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == token.Length - 1)
        {
            return false;
        }

        int segStart = 0;
        while (segStart <= lastColon)
        {
            int nextColon = token.IndexOf(':', segStart);
            if (nextColon < 0 || nextColon > lastColon)
            {
                break;
            }

            string seg = token.Substring(segStart, nextColon - segStart);
            if (seg is not ("sm" or "md" or "lg" or "xl" or "hover" or "focus" or "active" or "disabled"))
            {
                return false;
            }

            segStart = nextColon + 1;
        }

        variantPrefix = token.Substring(0, lastColon + 1);
        return true;
    }

    private static bool ContainsWhitespace(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryExtractSuggestedToken(string message, out string suggested)
    {
        const string marker = "did you mean '";
        int idx = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int start = idx + marker.Length;
            int end = message.IndexOf('\'', start);
            if (end > start)
            {
                suggested = message.Substring(start, end - start);
                return true;
            }
        }

        suggested = string.Empty;
        return false;
    }

    internal static string FormatRouteQuickFixReplacement(string currentText, string suggestedRoute)
    {
        string prefix = string.Empty;
        string suffix = string.Empty;
        string inner = currentText;

        if (inner.Length >= 3 && inner[0] == '@' && inner[1] == '"' && inner[inner.Length - 1] == '"')
        {
            prefix = "@\"";
            suffix = "\"";
            inner = inner.Substring(2, inner.Length - 3);
        }
        else if (inner.Length >= 2 && inner[0] == '"' && inner[inner.Length - 1] == '"')
        {
            prefix = "\"";
            suffix = "\"";
            inner = inner.Substring(1, inner.Length - 2);
        }

        // Preserve any existing ?query or #fragment tail on the original route literal.
        int qIdx = inner.IndexOf('?');
        int hashIdx = inner.IndexOf('#');
        int tailIdx = qIdx >= 0 && hashIdx >= 0
            ? Math.Min(qIdx, hashIdx)
            : (qIdx >= 0 ? qIdx : hashIdx);
        string tail = tailIdx >= 0 && suggestedRoute.IndexOf('?') < 0 && suggestedRoute.IndexOf('#') < 0
            ? inner.Substring(tailIdx)
            : string.Empty;

        return prefix + suggestedRoute + tail + suffix;
    }
}
