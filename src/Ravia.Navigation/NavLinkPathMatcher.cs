namespace Ravia.Navigation;

/// <summary>
/// Path-matching strategy used by <see cref="NavLink"/> and <see cref="NavLinkPathMatcher"/>.
/// </summary>
public enum NavLinkMatch : byte
{
    /// <summary>
    /// Matches when the active route path equals the target path or begins with the target path on a
    /// slash segment boundary (e.g., <c>"/notes"</c> matches <c>"/notes"</c> and <c>"/notes/42"</c>,
    /// but rejects <c>"/notes-archive"</c>).
    /// </summary>
    Prefix = 0,

    /// <summary>Matches only when the normalized active route path equals the normalized target path exactly.</summary>
    Exact = 1,
}

/// <summary>
/// Zero-GC, segment-boundary-safe route path and query matcher backing <see cref="NavLink"/> active detection
/// and <see cref="Link"/> same-path duplicate-push suppression.
/// </summary>
public static class NavLinkPathMatcher
{
    /// <summary>
    /// Evaluates whether <paramref name="currentPath"/> matches <paramref name="targetPath"/> under
    /// <paramref name="match"/> with <c>0 B</c> GC allocation.
    /// </summary>
    /// <remarks>
    /// Any <c>#fragment</c> suffix is stripped from both inputs. When <paramref name="targetPath"/> does not
    /// specify a non-empty <c>?query</c>, the active route's query string is ignored; when <paramref name="targetPath"/>
    /// includes a non-empty <c>?query</c>, exact ordinal query-span equality is required in addition to the path match.
    /// </remarks>
    public static bool IsMatch(
        string? currentPath,
        string? targetPath,
        NavLinkMatch match = NavLinkMatch.Prefix) =>
        IsMatch(
            currentPath is null ? ReadOnlySpan<char>.Empty : currentPath.AsSpan(),
            targetPath is null ? ReadOnlySpan<char>.Empty : targetPath.AsSpan(),
            match);

    /// <summary>
    /// Evaluates whether <paramref name="currentPath"/> matches <paramref name="targetPath"/> under
    /// <paramref name="match"/> with <c>0 B</c> GC allocation.
    /// </summary>
    public static bool IsMatch(
        ReadOnlySpan<char> currentPath,
        ReadOnlySpan<char> targetPath,
        NavLinkMatch match = NavLinkMatch.Prefix)
    {
        ReadOnlySpan<char> cleanCurrent = RouteTarget.StripFragmentSpan(currentPath).Trim();
        ReadOnlySpan<char> cleanTarget = RouteTarget.StripFragmentSpan(targetPath).Trim();
        if (cleanCurrent.IsEmpty || cleanTarget.IsEmpty)
        {
            return false;
        }

        SplitPathAndQuery(cleanCurrent, out ReadOnlySpan<char> currPath, out ReadOnlySpan<char> currQuery);
        SplitPathAndQuery(cleanTarget, out ReadOnlySpan<char> tgtPath, out ReadOnlySpan<char> tgtQuery);

        if (!tgtQuery.IsEmpty && !currQuery.Equals(tgtQuery, StringComparison.Ordinal))
        {
            return false;
        }

        return MatchPathSegments(currPath, tgtPath, match == NavLinkMatch.Exact);
    }

    /// <summary>
    /// Zero-GC exact comparison of normalized path AND query string (ignoring <c>#fragment</c> and
    /// trailing slashes) used for <see cref="Link.PreventDuplicatePush"/> and same-path deep-link no-ops.
    /// </summary>
    internal static bool IsSameNormalizedPath(ReadOnlySpan<char> currentPath, ReadOnlySpan<char> targetPath)
    {
        ReadOnlySpan<char> cleanCurrent = RouteTarget.StripFragmentSpan(currentPath).Trim();
        ReadOnlySpan<char> cleanTarget = RouteTarget.StripFragmentSpan(targetPath).Trim();
        if (cleanCurrent.IsEmpty || cleanTarget.IsEmpty)
        {
            return false;
        }

        SplitPathAndQuery(cleanCurrent, out ReadOnlySpan<char> currPath, out ReadOnlySpan<char> currQuery);
        SplitPathAndQuery(cleanTarget, out ReadOnlySpan<char> tgtPath, out ReadOnlySpan<char> tgtQuery);

        return currQuery.Equals(tgtQuery, StringComparison.Ordinal) &&
            MatchPathSegments(currPath, tgtPath, exact: true);
    }

    private static void SplitPathAndQuery(
        ReadOnlySpan<char> input,
        out ReadOnlySpan<char> pathSpan,
        out ReadOnlySpan<char> querySpan)
    {
        int qIndex = input.IndexOf('?');
        if (qIndex < 0)
        {
            pathSpan = input.Trim();
            querySpan = ReadOnlySpan<char>.Empty;
        }
        else
        {
            pathSpan = input[..qIndex].Trim();
            querySpan = input[(qIndex + 1)..];
        }
    }

    private static bool MatchPathSegments(
        ReadOnlySpan<char> currentPath,
        ReadOnlySpan<char> targetPath,
        bool exact)
    {
        int currPos = 0;
        int tgtPos = 0;

        while (true)
        {
            bool hasTgt = TryReadNextSegment(targetPath, ref tgtPos, out ReadOnlySpan<char> tgtSeg);
            bool hasCurr = TryReadNextSegment(currentPath, ref currPos, out ReadOnlySpan<char> currSeg);

            if (!hasTgt)
            {
                return !exact || !hasCurr;
            }

            if (!hasCurr || !currSeg.Equals(tgtSeg, StringComparison.Ordinal))
            {
                return false;
            }
        }
    }

    private static bool TryReadNextSegment(
        ReadOnlySpan<char> path,
        ref int pos,
        out ReadOnlySpan<char> segment)
    {
        int len = path.Length;
        while (pos < len && path[pos] == '/')
        {
            pos++;
        }

        if (pos >= len)
        {
            segment = ReadOnlySpan<char>.Empty;
            return false;
        }

        int start = pos;
        while (pos < len && path[pos] != '/')
        {
            pos++;
        }

        segment = path[start..pos];
        return true;
    }
}
