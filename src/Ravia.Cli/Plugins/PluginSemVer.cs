using System.Globalization;
using System.Text;

namespace Ravia.Cli.Plugins;

/// <summary>
/// Strict SemVer 2.0.0 value type supporting canonical precedence comparison and NuGet exact-version bracket unwrapping.
/// </summary>
public readonly record struct RaviaSemVer : IComparable<RaviaSemVer>
{
    /// <summary>Initializes a new <see cref="RaviaSemVer"/> instance.</summary>
    public RaviaSemVer(
        int major,
        int minor,
        int patch,
        string? prerelease = null,
        string? buildMetadata = null)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = string.IsNullOrEmpty(prerelease) ? null : prerelease;
        BuildMetadata = string.IsNullOrEmpty(buildMetadata) ? null : buildMetadata;
    }

    /// <summary>Major version number.</summary>
    public int Major { get; }

    /// <summary>Minor version number.</summary>
    public int Minor { get; }

    /// <summary>Patch version number.</summary>
    public int Patch { get; }

    /// <summary>Optional prerelease label (without leading <c>-</c>).</summary>
    public string? Prerelease { get; }

    /// <summary>Optional build metadata (without leading <c>+</c>); ignored for precedence comparisons.</summary>
    public string? BuildMetadata { get; }

    /// <summary>True when this version carries a prerelease label.</summary>
    public bool IsPrerelease => !string.IsNullOrEmpty(Prerelease);

    /// <summary>Parses a strict SemVer 2.0.0 string (rejecting leading zeros on numeric identifiers).</summary>
    public static bool TryParse(string? raw, out RaviaSemVer version)
    {
        version = default;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        ReadOnlySpan<char> span = raw.AsSpan();
        string? buildMetadata = null;
        int plusIndex = span.IndexOf('+');
        if (plusIndex >= 0)
        {
            ReadOnlySpan<char> buildSpan = span[(plusIndex + 1)..];
            if (!IsValidDotSeparatedIdentifiers(buildSpan, forbidLeadingZeroNumeric: false))
            {
                return false;
            }

            buildMetadata = buildSpan.ToString();
            span = span[..plusIndex];
        }

        string? prerelease = null;
        int dashIndex = span.IndexOf('-');
        if (dashIndex >= 0)
        {
            ReadOnlySpan<char> preSpan = span[(dashIndex + 1)..];
            if (!IsValidDotSeparatedIdentifiers(preSpan, forbidLeadingZeroNumeric: true))
            {
                return false;
            }

            prerelease = preSpan.ToString();
            span = span[..dashIndex];
        }

        int dot1 = span.IndexOf('.');
        if (dot1 <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> rest = span[(dot1 + 1)..];
        int dot2 = rest.IndexOf('.');
        if (dot2 <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> majorSpan = span[..dot1];
        ReadOnlySpan<char> minorSpan = rest[..dot2];
        ReadOnlySpan<char> patchSpan = rest[(dot2 + 1)..];
        if (patchSpan.IndexOf('.') >= 0)
        {
            return false;
        }

        if (!TryParseNumericSegment(majorSpan, out int major) ||
            !TryParseNumericSegment(minorSpan, out int minor) ||
            !TryParseNumericSegment(patchSpan, out int patch))
        {
            return false;
        }

        version = new RaviaSemVer(major, minor, patch, prerelease, buildMetadata);
        return true;
    }

    /// <summary>
    /// Parses either a plain SemVer 2.0.0 version or a NuGet exact-version bracket expression (<c>[2.4.0]</c>).
    /// </summary>
    public static bool TryParseNuGetExactOrVersion(string? raw, out RaviaSemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            string inner = trimmed[1..^1].Trim();
            if (inner.IndexOfAny([',', '(', ')', '[', ']']) >= 0)
            {
                return false;
            }

            return TryParse(inner, out version);
        }

        return TryParse(trimmed, out version);
    }

    /// <inheritdoc />
    public int CompareTo(RaviaSemVer other)
    {
        int cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        bool leftPre = IsPrerelease;
        bool rightPre = other.IsPrerelease;
        if (!leftPre && !rightPre)
        {
            return 0;
        }

        if (leftPre && !rightPre)
        {
            return -1;
        }

        if (!leftPre && rightPre)
        {
            return 1;
        }

        string[] leftParts = Prerelease!.Split('.');
        string[] rightParts = other.Prerelease!.Split('.');
        int shared = Math.Min(leftParts.Length, rightParts.Length);
        for (int i = 0; i < shared; i++)
        {
            string lp = leftParts[i];
            string rp = rightParts[i];
            bool lNum = IsAllAsciiDigits(lp);
            bool rNum = IsAllAsciiDigits(rp);

            if (lNum && rNum)
            {
                // Valid SemVer numeric identifiers have no leading zeros, so length then ordinal compares exact magnitude.
                cmp = lp.Length.CompareTo(rp.Length);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = string.CompareOrdinal(lp, rp);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
            else if (lNum)
            {
                return -1;
            }
            else if (rNum)
            {
                return 1;
            }
            else
            {
                cmp = string.CompareOrdinal(lp, rp);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    /// <summary>Less-than comparison using SemVer 2.0.0 precedence.</summary>
    public static bool operator <(RaviaSemVer left, RaviaSemVer right) => left.CompareTo(right) < 0;

    /// <summary>Less-than-or-equal comparison using SemVer 2.0.0 precedence.</summary>
    public static bool operator <=(RaviaSemVer left, RaviaSemVer right) => left.CompareTo(right) <= 0;

    /// <summary>Greater-than comparison using SemVer 2.0.0 precedence.</summary>
    public static bool operator >(RaviaSemVer left, RaviaSemVer right) => left.CompareTo(right) > 0;

    /// <summary>Greater-than-or-equal comparison using SemVer 2.0.0 precedence.</summary>
    public static bool operator >=(RaviaSemVer left, RaviaSemVer right) => left.CompareTo(right) >= 0;

    /// <inheritdoc />
    public override string ToString()
    {
        var sb = new StringBuilder(24);
        sb.Append(Major.ToString(CultureInfo.InvariantCulture));
        sb.Append('.');
        sb.Append(Minor.ToString(CultureInfo.InvariantCulture));
        sb.Append('.');
        sb.Append(Patch.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(Prerelease))
        {
            sb.Append('-');
            sb.Append(Prerelease);
        }

        if (!string.IsNullOrEmpty(BuildMetadata))
        {
            sb.Append('+');
            sb.Append(BuildMetadata);
        }

        return sb.ToString();
    }

    private static bool TryParseNumericSegment(ReadOnlySpan<char> span, out int value)
    {
        value = 0;
        if (span.IsEmpty || (span.Length > 1 && span[0] == '0'))
        {
            return false;
        }

        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidDotSeparatedIdentifiers(ReadOnlySpan<char> span, bool forbidLeadingZeroNumeric)
    {
        if (span.IsEmpty)
        {
            return false;
        }

        int start = 0;
        while (start <= span.Length)
        {
            int nextDot = span[start..].IndexOf('.');
            ReadOnlySpan<char> segment = nextDot < 0 ? span[start..] : span.Slice(start, nextDot);
            if (segment.IsEmpty)
            {
                return false;
            }

            bool allDigits = true;
            for (int i = 0; i < segment.Length; i++)
            {
                char ch = segment[i];
                bool isDigit = ch is >= '0' and <= '9';
                bool isAlpha = ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '-';
                if (!isDigit && !isAlpha)
                {
                    return false;
                }

                if (!isDigit)
                {
                    allDigits = false;
                }
            }

            if (forbidLeadingZeroNumeric && allDigits && segment.Length > 1 && segment[0] == '0')
            {
                return false;
            }

            if (nextDot < 0)
            {
                return true;
            }

            start += nextDot + 1;
        }

        return false;
    }

    private static bool IsAllAsciiDigits(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Space-separated SemVer 2.0.0 comparator range evaluator (<c>&gt;=</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&lt;</c>, <c>=</c>, bare exact).
/// Evaluates every clause using direct SemVer 2.0.0 <see cref="RaviaSemVer.CompareTo"/> precedence so prerelease
/// Ravia framework versions such as <c>0.2.0-alpha.1</c> satisfy <c>&gt;=0.1.0-alpha.6 &lt;1.0.0</c>.
/// </summary>
public sealed class RaviaSemVerRange
{
    private enum ComparatorOp
    {
        Equal,
        GreaterThan,
        GreaterThanOrEqual,
        LessThan,
        LessThanOrEqual,
    }

    private readonly record struct Clause(ComparatorOp Operator, RaviaSemVer Target);

    private readonly Clause[] _clauses;

    private RaviaSemVerRange(string raw, Clause[] clauses)
    {
        Raw = raw;
        _clauses = clauses;
    }

    /// <summary>Original normalized range string.</summary>
    public string Raw { get; }

    /// <summary>Parses a space-separated SemVer comparator range.</summary>
    public static bool TryParse(string? raw, out RaviaSemVerRange? range)
    {
        range = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.IndexOfAny(['\r', '\n', '\t']) >= 0)
        {
            return false;
        }

        string[] parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var clauses = new Clause[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i];
            ComparatorOp op;
            string verPart;

            if (token.StartsWith(">=", StringComparison.Ordinal))
            {
                op = ComparatorOp.GreaterThanOrEqual;
                verPart = token[2..];
            }
            else if (token.StartsWith("<=", StringComparison.Ordinal))
            {
                op = ComparatorOp.LessThanOrEqual;
                verPart = token[2..];
            }
            else if (token.StartsWith(">", StringComparison.Ordinal))
            {
                op = ComparatorOp.GreaterThan;
                verPart = token[1..];
            }
            else if (token.StartsWith("<", StringComparison.Ordinal))
            {
                op = ComparatorOp.LessThan;
                verPart = token[1..];
            }
            else if (token.StartsWith("=", StringComparison.Ordinal))
            {
                op = ComparatorOp.Equal;
                verPart = token[1..];
            }
            else
            {
                op = ComparatorOp.Equal;
                verPart = token;
            }

            if (!RaviaSemVer.TryParse(verPart, out RaviaSemVer target))
            {
                return false;
            }

            clauses[i] = new Clause(op, target);
        }

        range = new RaviaSemVerRange(string.Join(' ', parts), clauses);
        return true;
    }

    /// <summary>Returns true when <paramref name="version"/> satisfies every comparator clause in this range.</summary>
    public bool IsSatisfiedBy(RaviaSemVer version)
    {
        for (int i = 0; i < _clauses.Length; i++)
        {
            Clause clause = _clauses[i];
            int cmp = version.CompareTo(clause.Target);
            bool ok = clause.Operator switch
            {
                ComparatorOp.Equal => cmp == 0,
                ComparatorOp.GreaterThan => cmp > 0,
                ComparatorOp.GreaterThanOrEqual => cmp >= 0,
                ComparatorOp.LessThan => cmp < 0,
                ComparatorOp.LessThanOrEqual => cmp <= 0,
                _ => false,
            };

            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Selects the best version from <paramref name="candidates"/>: exact match when <paramref name="explicitVersion"/>
    /// is specified, otherwise the highest compatible stable version (falling back to the highest compatible prerelease
    /// only when no compatible stable version exists).
    /// </summary>
    public static bool TrySelectBestVersion(
        IReadOnlyList<RaviaSemVer> candidates,
        string? explicitVersion,
        RaviaSemVer? frameworkVersion,
        Func<RaviaSemVer, string?> getRange,
        out RaviaSemVer selected,
        out string? reason)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(getRange);

        selected = default;
        reason = null;

        if (candidates.Count == 0)
        {
            reason = "No versions were found on configured feeds.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(explicitVersion))
        {
            if (!RaviaSemVer.TryParse(explicitVersion.Trim(), out RaviaSemVer requested))
            {
                reason = $"Version '{explicitVersion}' is not a valid exact SemVer 2.0.0 version.";
                return false;
            }

            bool found = false;
            RaviaSemVer matched = default;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].ToString(), requested.ToString(), StringComparison.Ordinal))
                {
                    found = true;
                    matched = candidates[i];
                    break;
                }
            }

            if (!found)
            {
                reason = $"Requested version '{requested}' was not found on configured feeds.";
                return false;
            }

            if (frameworkVersion.HasValue)
            {
                string? rawRange = getRange(matched);
                if (!string.IsNullOrWhiteSpace(rawRange))
                {
                    if (!TryParse(rawRange, out RaviaSemVerRange? parsedRange) || parsedRange is null)
                    {
                        reason = $"Version '{matched}' declares an invalid raviaVersionRange '{rawRange}'.";
                        return false;
                    }

                    if (!parsedRange.IsSatisfiedBy(frameworkVersion.Value))
                    {
                        reason = $"Version '{matched}' requires Ravia '{rawRange}', which is incompatible with workspace Ravia version '{frameworkVersion.Value}'.";
                        return false;
                    }
                }
            }

            selected = matched;
            return true;
        }

        RaviaSemVer? bestStable = null;
        RaviaSemVer? bestPrerelease = null;
        int incompatibleCount = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            RaviaSemVer candidate = candidates[i];
            if (frameworkVersion.HasValue)
            {
                string? rawRange = getRange(candidate);
                if (!string.IsNullOrWhiteSpace(rawRange))
                {
                    if (!TryParse(rawRange, out RaviaSemVerRange? parsedRange) ||
                        parsedRange is null ||
                        !parsedRange.IsSatisfiedBy(frameworkVersion.Value))
                    {
                        incompatibleCount++;
                        continue;
                    }
                }
            }

            if (!candidate.IsPrerelease)
            {
                if (!bestStable.HasValue || candidate.CompareTo(bestStable.Value) > 0)
                {
                    bestStable = candidate;
                }
            }
            else if (!bestPrerelease.HasValue || candidate.CompareTo(bestPrerelease.Value) > 0)
            {
                bestPrerelease = candidate;
            }
        }

        if (bestStable.HasValue)
        {
            selected = bestStable.Value;
            return true;
        }

        if (bestPrerelease.HasValue)
        {
            selected = bestPrerelease.Value;
            return true;
        }

        reason = incompatibleCount > 0 && frameworkVersion.HasValue
            ? $"Found {incompatibleCount} version(s), none compatible with workspace Ravia version '{frameworkVersion.Value}'."
            : "No compatible versions were found on configured feeds.";
        return false;
    }
}
