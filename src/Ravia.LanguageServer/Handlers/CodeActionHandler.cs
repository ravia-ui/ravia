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
            if (!string.Equals(diag.Code, "RAV010", StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryExtractSuggestedToken(diag.Message, out string suggestedBase))
            {
                continue;
            }

            // Preserve any existing variant prefix (e.g. `hover:bg-acccent` -> `hover:bg-accent`).
            int startOff = document.Positions.GetOffset(diag.Range.Start);
            int endOff = document.Positions.GetOffset(diag.Range.End);
            string currentText = endOff > startOff && endOff <= document.Text.Length
                ? document.Text.Substring(startOff, endOff - startOff)
                : string.Empty;
            string replacement = suggestedBase;
            int colonIdx = currentText.IndexOf(':');
            if (colonIdx > 0 && suggestedBase.IndexOf(':') < 0)
            {
                replacement = currentText.Substring(0, colonIdx + 1) + suggestedBase;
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
}
