using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class SemanticTokensHandler
{
    public static readonly string[] TokenTypes =
    {
        "type",       // 0
        "class",      // 1
        "struct",     // 2
        "enum",       // 3
        "interface",  // 4
        "method",     // 5
        "property",   // 6
        "field",      // 7
        "variable",   // 8
        "parameter",  // 9
        "keyword",    // 10
    };

    public static readonly string[] TokenModifiers = Array.Empty<string>();

    private readonly record struct RawSemanticToken(int Line, int StartChar, int Length, int TokenType);

    public static async Task<SemanticTokensResult> HandleAsync(
        OpenDocument document,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return new SemanticTokensResult();
        }

        var raw = new List<RawSemanticToken>(64);

        // Roslyn C# semantic tokens across all mapped spans (markup tags are highlighted by TextMate grammar).
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is not null)
        {
            SyntaxNode root = await snapshot.ProjectedTree.GetRootAsync(ct).ConfigureAwait(false);
            IReadOnlyList<SpanMapping> mappings = snapshot.Projected.SpanMap.Mappings;
            for (int i = 0; i < mappings.Count; i++)
            {
                SpanMapping m = mappings[i];
                var span = new Microsoft.CodeAnalysis.Text.TextSpan(m.ProjectedStart, m.Length);
                foreach (SyntaxToken tok in root.DescendantTokens(span))
                {
                    if (!tok.Span.IntersectsWith(span) || tok.Span.Start < m.ProjectedStart || tok.Span.End > m.ProjectedStart + m.Length)
                    {
                        continue;
                    }

                    int tokenType = ClassifyToken(tok, snapshot.SemanticModel, ct);
                    if (tokenType < 0)
                    {
                        continue;
                    }

                    int raviaStart = m.RaviaStart + (tok.Span.Start - m.ProjectedStart);
                    AddSplitSingleLineTokens(document.Positions, raviaStart, tok.Span.Length, tokenType, raw);
                }
            }
        }

        // 3. Enforce LSP 3.17 invariants: strictly sorted by (Line, StartChar), single-line, zero overlaps.
        raw.Sort(static (a, b) =>
        {
            int c = a.Line.CompareTo(b.Line);
            if (c != 0) return c;
            c = a.StartChar.CompareTo(b.StartChar);
            if (c != 0) return c;
            return b.TokenType.CompareTo(a.TokenType);
        });

        var encoded = new List<int>(raw.Count * 5);
        int prevLine = 0;
        int prevStart = 0;
        int lastEndLine = -1;
        int lastEndChar = -1;

        for (int i = 0; i < raw.Count; i++)
        {
            RawSemanticToken t = raw[i];
            if (t.Length <= 0)
            {
                continue;
            }

            if (t.Line == lastEndLine && t.StartChar < lastEndChar)
            {
                continue; // Drop overlapping token deterministically.
            }

            int deltaLine = t.Line - prevLine;
            int deltaStart = deltaLine == 0 ? t.StartChar - prevStart : t.StartChar;
            encoded.Add(deltaLine);
            encoded.Add(deltaStart);
            encoded.Add(t.Length);
            encoded.Add(t.TokenType);
            encoded.Add(0);

            prevLine = t.Line;
            prevStart = t.StartChar;
            lastEndLine = t.Line;
            lastEndChar = t.StartChar + t.Length;
        }

        return new SemanticTokensResult { Data = encoded.ToArray() };
    }

    private static int ClassifyToken(SyntaxToken token, SemanticModel model, CancellationToken ct)
    {
        if (token.IsKeyword())
        {
            return 10; // keyword
        }

        if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Parent is null)
        {
            return -1;
        }

        ISymbol? sym = model.GetDeclaredSymbol(token.Parent, ct);
        if (sym is null)
        {
            SymbolInfo info = model.GetSymbolInfo(token.Parent, ct);
            sym = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        }

        return sym switch
        {
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Struct => 2,
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Enum => 3,
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Interface => 4,
            INamedTypeSymbol => 1,
            ITypeParameterSymbol => 0,
            IMethodSymbol => 5,
            IPropertySymbol => 6,
            IFieldSymbol => 7,
            ILocalSymbol => 8,
            IParameterSymbol => 9,
            _ => -1,
        };
    }

    private static void AddSplitSingleLineTokens(
        PositionMapper positions,
        int startOffset,
        int length,
        int tokenType,
        List<RawSemanticToken> output)
    {
        if (length <= 0)
        {
            return;
        }

        int cur = Math.Clamp(startOffset, 0, positions.Length);
        int end = Math.Clamp(startOffset + length, cur, positions.Length);
        while (cur < end)
        {
            LspPosition pos = positions.GetPosition(cur);
            int lineEnd = positions.GetLineEndOffset(pos.Line);
            int segEnd = Math.Min(end, lineEnd);
            if (segEnd > cur)
            {
                output.Add(new RawSemanticToken(pos.Line, pos.Character, segEnd - cur, tokenType));
            }

            if (pos.Line + 1 >= positions.LineCount)
            {
                break;
            }

            cur = positions.GetOffset(new LspPosition(pos.Line + 1, 0));
        }
    }
}
