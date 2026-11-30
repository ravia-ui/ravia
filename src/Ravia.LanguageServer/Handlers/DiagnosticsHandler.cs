using System.Globalization;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class DiagnosticsHandler
{
    public static List<LspDiagnostic> CollectSyntaxDiagnostics(OpenDocument document)
    {
        GeneratedRazorResult emitted = RazorCodeEmitter.Emit(document.Parsed);
        var results = new List<LspDiagnostic>(emitted.Diagnostics.Length);
        var seen = new HashSet<(string Id, int Start, int Length)>();

        for (int i = 0; i < emitted.Diagnostics.Length; i++)
        {
            RazorDiagnosticInfo info = emitted.Diagnostics[i];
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

    public static async Task<List<LspDiagnostic>> CollectAllDiagnosticsAsync(
        OpenDocument document,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        List<LspDiagnostic> diagnostics = CollectSyntaxDiagnostics(document);

        // Skip Roslyn semantic diagnostics when syntax errors already exist so we don't cascade noise.
        if (diagnostics.Any(d => d.Severity == 1))
        {
            return diagnostics;
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is null)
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

    private static string FormatMessage(DiagnosticDescriptor descriptor, string arg0, string? arg1)
    {
        string format = descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture);
        return arg1 is null
            ? string.Format(CultureInfo.InvariantCulture, format, arg0)
            : string.Format(CultureInfo.InvariantCulture, format, arg0, arg1);
    }
}
