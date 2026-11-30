using Ravia.Compiler.Parsing;

namespace Ravia.LanguageServer.Protocol;

/// <summary>
/// Exact bidirectional converter between LSP 3.17 UTF-16 <see cref="LspPosition"/> (<c>line, character</c>)
/// and C# UTF-16 <see cref="string"/> character offsets (handling <c>\r\n</c>, <c>\n</c>, and surrogate pairs).
/// </summary>
internal sealed class PositionMapper
{
    private readonly string _text;
    private readonly int[] _lineStarts;

    public PositionMapper(string text)
    {
        _text = text ?? string.Empty;
        var starts = new List<int>(Math.Max(8, _text.Length / 32)) { 0 };
        for (int i = 0; i < _text.Length; i++)
        {
            char c = _text[i];
            if (c == '\r')
            {
                if (i + 1 < _text.Length && _text[i + 1] == '\n')
                {
                    i++;
                }

                starts.Add(i + 1);
            }
            else if (c == '\n')
            {
                starts.Add(i + 1);
            }
        }

        _lineStarts = starts.ToArray();
    }

    public int LineCount => _lineStarts.Length;
    public int Length => _text.Length;

    public LspPosition GetPosition(int offset)
    {
        int clamped = Math.Clamp(offset, 0, _text.Length);
        int line = Array.BinarySearch(_lineStarts, clamped);
        if (line < 0)
        {
            line = (~line) - 1;
        }

        if (line < 0)
        {
            line = 0;
        }

        int character = clamped - _lineStarts[line];
        return new LspPosition(line, character);
    }

    public int GetOffset(LspPosition position)
    {
        if (_lineStarts.Length == 0)
        {
            return 0;
        }

        int line = Math.Clamp(position.Line, 0, _lineStarts.Length - 1);
        int lineStart = _lineStarts[line];
        int lineEnd = GetLineEndOffset(line);
        int ch = Math.Max(0, position.Character);
        return Math.Min(lineStart + ch, lineEnd);
    }

    public LspRange GetRange(int startOffset, int length)
    {
        int start = Math.Clamp(startOffset, 0, _text.Length);
        int end = Math.Clamp(start + Math.Max(0, length), start, _text.Length);
        return new LspRange(GetPosition(start), GetPosition(end));
    }

    public LspRange GetRange(SourceSpan span) => GetRange(span.StartOffset, span.Length);

    public int GetLineEndOffset(int line)
    {
        int clampedLine = Math.Clamp(line, 0, _lineStarts.Length - 1);
        int nextStart = clampedLine + 1 < _lineStarts.Length ? _lineStarts[clampedLine + 1] : _text.Length;
        int end = nextStart;
        if (end > _lineStarts[clampedLine] && _text[end - 1] == '\n')
        {
            end--;
        }

        if (end > _lineStarts[clampedLine] && _text[end - 1] == '\r')
        {
            end--;
        }

        return end;
    }

    public static string FilePathToUri(string filePath)
    {
        string full = Path.GetFullPath(filePath);
        return new Uri(full).AbsoluteUri;
    }

    public static string UriToFilePath(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.IsFile)
        {
            return parsed.LocalPath;
        }

        return uri;
    }
}
