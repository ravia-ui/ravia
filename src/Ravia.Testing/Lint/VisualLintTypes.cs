using System.Text;

namespace Ravia.Testing;

/// <summary>Deterministic visual and layout linter checks supported by <see cref="VisualLinter"/>.</summary>
[Flags]
public enum VisualLintRule
{
    /// <summary>No rules enabled.</summary>
    None = 0,

    /// <summary>Flags visible children spilling outside a non-scrolling parent's bounds.</summary>
    ChildOverflow = 1 << 0,

    /// <summary>Flags unexpected text truncation or zero-sized text clipping via <see cref="ITextMetricsProvider"/>.</summary>
    TextTruncation = 1 << 1,

    /// <summary>Flags unintended hit-rect overlap between non-ancestor visible interactive elements in the same overlay layer.</summary>
    InteractiveOverlap = 1 << 2,

    /// <summary>Flags interactive elements smaller than <c>44×44 pt</c> under <see cref="InputModality.Touch"/>.</summary>
    TouchTargetSize = 1 << 3,

    /// <summary>Flags text failing WCAG 2.1 AA contrast (<c>4.5:1</c> normal, <c>3.0:1</c> large) against its composited background.</summary>
    WcagContrast = 1 << 4,

    /// <summary>
    /// Opt-in rule flagging duplicate (<see cref="ElementNode.ComponentId"/>, <see cref="ElementNode.StableKey"/>)
    /// pairs across non-<c>DisplayNone</c> interactive and <see cref="ElementKind.Canvas"/> targets.
    /// Not included in <see cref="All"/>; opt in via <c>VisualLintRule.All | VisualLintRule.DuplicateTarget</c>.
    /// </summary>
    DuplicateTarget = 1 << 5,

    /// <summary>Enables all 5 default visual and layout lint rules.</summary>
    All = ChildOverflow | TextTruncation | InteractiveOverlap | TouchTargetSize | WcagContrast,
}

/// <summary>Single diagnostic violation reported by <see cref="VisualLinter"/>.</summary>
public sealed record VisualLintViolation(
    VisualLintRule Rule,
    uint NodeIndex,
    string? TestId,
    string? Text,
    UiRect Bounds,
    string Message,
    uint? RelatedNodeIndex = null,
    string? RelatedTestId = null);

/// <summary>Configurable thresholds and false-positive guards for <see cref="VisualLinter"/>.</summary>
public sealed class VisualLintOptions
{
    /// <summary>Default visual lint options (all 5 rules enabled with WCAG 2.1 SC 1.4.3 exemptions).</summary>
    public static VisualLintOptions Default { get; } = new();

    /// <summary>Bitmask of enabled rules (default <see cref="VisualLintRule.All"/>).</summary>
    public VisualLintRule Rules { get; init; } = VisualLintRule.All;

    /// <summary>Maximum allowed child overflow beyond parent edges in logical points before flagging (default <c>0.5 pt</c>).</summary>
    public float OverflowTolerancePt { get; init; } = 0.5f;

    /// <summary>Maximum allowed shaped text overshoot past inner box bounds in logical points before flagging (default <c>1.0 pt</c>).</summary>
    public float TruncationTolerancePt { get; init; } = 1.0f;

    /// <summary>Minimum overlap width and height in logical points required to flag sibling interactive overlap (default <c>1.0 pt</c>).</summary>
    public float OverlapTolerancePt { get; init; } = 1.0f;

    /// <summary>Minimum interactive touch target width and height in logical points under <see cref="InputModality.Touch"/> (default <c>44 pt</c>).</summary>
    public float MinTouchTargetPt { get; init; } = 44f;

    /// <summary>When <c>true</c>, enforces <see cref="MinTouchTargetPt"/> even under <see cref="InputModality.Pointer"/> (default <c>false</c>).</summary>
    public bool AlwaysCheckTouchTargets { get; init; }

    /// <summary>Minimum WCAG 2.1 contrast ratio for normal-sized text (default <c>4.5</c>).</summary>
    public double MinNormalTextContrast { get; init; } = 4.5;

    /// <summary>Minimum WCAG 2.1 contrast ratio for large text (<c>&gt;= 18 pt</c> or <c>&gt;= 14 pt bold</c>, default <c>3.0</c>).</summary>
    public double MinLargeTextContrast { get; init; } = 3.0;

    /// <summary>When <c>true</c>, flags children with active GPU transforms overflowing an <see cref="OverflowMode.Clip"/> parent (default <c>false</c>, preventing false positives on indeterminate progress bars &amp; scaled slider thumbs).</summary>
    public bool CheckClippedAnimatedTransforms { get; init; }

    /// <summary>When <c>true</c>, flags <c>&lt;Text&gt;</c> nodes explicitly marked with <c>truncate</c> / <see cref="StyleFlags.TextEllipsis"/> (default <c>false</c>).</summary>
    public bool FlagExplicitEllipsis { get; init; }

    /// <summary>When <c>true</c>, checks WCAG contrast on <c>&lt;TextInput&gt;</c> placeholder text (default <c>false</c> per WCAG 2.1 SC 1.4.3).</summary>
    public bool CheckPlaceholders { get; init; }

    /// <summary>When <c>true</c>, checks WCAG contrast on dimmed/disabled controls (<c>EffectiveOpacity &lt; 0.99</c>, default <c>false</c> per WCAG 2.1 SC 1.4.3).</summary>
    public bool CheckDisabledControls { get; init; }

    /// <summary>Optional set of <c>TestId</c> values excluded from linting.</summary>
    public IReadOnlySet<string>? IgnoredTestIds { get; init; }

    /// <summary>Optional custom predicate returning <c>true</c> for nodes to skip during linting.</summary>
    public Func<UiTreeNode, bool>? IgnoreNode { get; init; }
}

/// <summary>Aggregated result of a <see cref="VisualLinter"/> pass.</summary>
public sealed class VisualLintReport
{
    /// <summary>Creates a <see cref="VisualLintReport"/>.</summary>
    public VisualLintReport(IReadOnlyList<VisualLintViolation> violations)
    {
        Violations = violations ?? Array.Empty<VisualLintViolation>();
    }

    /// <summary>All violations detected by the linter pass.</summary>
    public IReadOnlyList<VisualLintViolation> Violations { get; }

    /// <summary><c>true</c> when at least one violation was reported.</summary>
    public bool HasViolations => Violations.Count > 0;

    /// <summary>Returns violations matching <paramref name="rules"/>.</summary>
    public IReadOnlyList<VisualLintViolation> Filter(VisualLintRule rules)
    {
        if (Violations.Count == 0 || rules == VisualLintRule.None)
        {
            return Array.Empty<VisualLintViolation>();
        }

        var list = new List<VisualLintViolation>();
        for (int i = 0; i < Violations.Count; i++)
        {
            if ((Violations[i].Rule & rules) != 0)
            {
                list.Add(Violations[i]);
            }
        }

        return list;
    }

    /// <summary>Formats a human-readable multiline diagnostic report.</summary>
    public string FormatSummary()
    {
        if (Violations.Count == 0)
        {
            return "VisualLint: 0 issues.";
        }

        var sb = new StringBuilder();
        sb.Append("VisualLint found ").Append(Violations.Count).AppendLine(Violations.Count == 1 ? " issue:" : " issues:");
        for (int i = 0; i < Violations.Count; i++)
        {
            VisualLintViolation v = Violations[i];
            sb.Append("  [").Append(v.Rule).Append("] node#").Append(v.NodeIndex);
            if (!string.IsNullOrEmpty(v.TestId))
            {
                sb.Append(" TestId=\"").Append(v.TestId).Append('"');
            }

            if (!string.IsNullOrEmpty(v.Text))
            {
                sb.Append(" Text=\"").Append(v.Text).Append('"');
            }

            sb.Append(" @(").Append(v.Bounds.X.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
              .Append(',').Append(v.Bounds.Y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
              .Append(' ').Append(v.Bounds.Width.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
              .Append('x').Append(v.Bounds.Height.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
              .Append("): ").AppendLine(v.Message);
        }

        return sb.ToString();
    }
}
