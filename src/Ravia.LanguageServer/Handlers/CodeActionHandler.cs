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
            if (!isTailwind && !isPageRoute)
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
                // Preserve any existing Tailwind variant prefix (e.g. `hover:bg-acccent` -> `hover:bg-accent`).
                int colonIdx = currentText.IndexOf(':');
                if (colonIdx > 0 && suggestedBase.IndexOf(':') < 0)
                {
                    replacement = currentText.Substring(0, colonIdx + 1) + suggestedBase;
                }
            }
            else if (isPageRoute)
            {
                replacement = FormatRouteQuickFixReplacement(currentText, suggestedBase);
            }

            actions.Add(new LspCodeAction
            {
                Title = $"Replace with '{replacement}'",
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
