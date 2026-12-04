namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private readonly List<RazorAttributeDirective> _attributes = new();

    private void ParseAttributeDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int contentStart = _lexer.Position;
        int contentLine = _lexer.Line;
        int contentCol = _lexer.Column;

        if (_lexer.Peek() != '[')
        {
            string rest = StripDirectiveComments(_lexer.ReadToEndOfLine());
            SourceSpan span = _lexer.CreateSpan(start, line, col);
            if (RazorLexer.ContainsForbiddenJsInterop(rest, out string jsToken, out _, out _))
            {
                AddDiag("RAV002", span, jsToken);
                return;
            }

            AddDiag("RAV003", span, "Expected '[Attribute(...)]' list after '@attribute'.");
            return;
        }

        if (!_lexer.TryReadBalancedCSharp('[', ']', out string inner, out _))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated '[...]' attribute list after '@attribute'.");
            return;
        }

        string attributeList = "[" + inner + "]";
        string trimmedInner = inner.Trim();
        SourceSpan fullSpan = _lexer.CreateSpan(start, line, col);

        // Consume any trailing horizontal whitespace or line comment on the directive line.
        _lexer.SkipHorizontalWhitespace();
        if (_lexer.StartsWith("//"))
        {
            _ = _lexer.ReadToEndOfLine();
        }
        else if (_lexer.Peek() == '\r')
        {
            _lexer.Advance();
            if (_lexer.Peek() == '\n')
            {
                _lexer.Advance();
            }
        }
        else if (_lexer.Peek() == '\n')
        {
            _lexer.Advance();
        }

        if (trimmedInner.Length == 0)
        {
            AddDiag("RAV003", fullSpan, "Empty '[]' attribute list after '@attribute'.");
            return;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(attributeList, out string forbidden, out _, out _))
        {
            AddDiag("RAV002", fullSpan, forbidden);
            return;
        }

        var contentSpan = new SourceSpan(contentStart, attributeList.Length, contentLine, contentCol);
        _attributes.Add(new RazorAttributeDirective(attributeList, fullSpan, contentSpan));
    }
}
