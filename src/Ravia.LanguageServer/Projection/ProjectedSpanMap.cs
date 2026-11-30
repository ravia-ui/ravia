namespace Ravia.LanguageServer.Projection;

internal readonly record struct SpanMapping(
    int RaviaStart,
    int ProjectedStart,
    int Length);

/// <summary>
/// Bidirectional character-exact offset map between a <c>.ravia</c> source buffer and its
/// projected virtual C# document.
/// </summary>
internal sealed class ProjectedSpanMap
{
    private readonly SpanMapping[] _mappings;

    public ProjectedSpanMap(List<SpanMapping> mappings)
    {
        _mappings = mappings.ToArray();
    }

    public IReadOnlyList<SpanMapping> Mappings => _mappings;

    public bool TryMapRaviaToProjected(int raviaOffset, out int projectedOffset)
    {
        for (int i = 0; i < _mappings.Length; i++)
        {
            SpanMapping m = _mappings[i];
            if (raviaOffset >= m.RaviaStart && raviaOffset <= m.RaviaStart + m.Length)
            {
                projectedOffset = m.ProjectedStart + (raviaOffset - m.RaviaStart);
                return true;
            }
        }

        projectedOffset = -1;
        return false;
    }

    public bool TryMapProjectedToRavia(int projectedOffset, out int raviaOffset)
    {
        for (int i = 0; i < _mappings.Length; i++)
        {
            SpanMapping m = _mappings[i];
            if (projectedOffset >= m.ProjectedStart && projectedOffset <= m.ProjectedStart + m.Length)
            {
                raviaOffset = m.RaviaStart + (projectedOffset - m.ProjectedStart);
                return true;
            }
        }

        raviaOffset = -1;
        return false;
    }

    public bool TryMapProjectedSpanToRavia(int projectedStart, int projectedLength, out int raviaStart, out int raviaLength)
    {
        int projectedEnd = projectedStart + Math.Max(0, projectedLength);
        for (int i = 0; i < _mappings.Length; i++)
        {
            SpanMapping m = _mappings[i];
            int mEnd = m.ProjectedStart + m.Length;
            if (projectedStart >= m.ProjectedStart && projectedEnd <= mEnd)
            {
                raviaStart = m.RaviaStart + (projectedStart - m.ProjectedStart);
                raviaLength = Math.Max(0, projectedLength);
                return true;
            }
        }

        raviaStart = -1;
        raviaLength = 0;
        return false;
    }
}
