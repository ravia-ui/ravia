using System.Globalization;

namespace Ravia.Testing;

/// <summary>
/// Individual node mismatch or geometric drift recorded by <see cref="LayoutParityComparer.Compare"/>.
/// </summary>
/// <param name="FlatIndex">Zero-based preorder DFS traversal index.</param>
/// <param name="NodeIndex">Arena node index in the expected tree.</param>
/// <param name="TestId">Optional <c>TestId</c> of the mismatched node.</param>
/// <param name="ExpectedKind">Element kind in the expected tree.</param>
/// <param name="ActualKind">Element kind in the actual tree.</param>
/// <param name="Field">Name of the mismatched field (e.g., <c>Bounds</c>, <c>Kind</c>, <c>Text</c>).</param>
/// <param name="MaxDeltaPx">Maximum geometric delta in logical points (or <c>0</c> for non-numeric mismatches).</param>
/// <param name="Detail">Human-readable description of the drift.</param>
public sealed record LayoutNodeDrift(
    int FlatIndex,
    uint NodeIndex,
    string? TestId,
    ElementKind ExpectedKind,
    ElementKind ActualKind,
    string Field,
    float MaxDeltaPx,
    string Detail);

/// <summary>
/// Structured layout parity comparison report verifying <c>0</c>-drift CPU-vs-GPU Flexbox tree equivalence.
/// </summary>
/// <param name="Passed">True when viewport geometry, node count, metadata, and all node rectangles matched within tolerance.</param>
/// <param name="ViewportMatched">True when logical/physical viewport dimensions and DPI matched.</param>
/// <param name="ExpectedNodeCount">Total projected nodes in the expected tree.</param>
/// <param name="ActualNodeCount">Total projected nodes in the actual tree.</param>
/// <param name="ComparedNodeCount">Number of lockstep preorder nodes compared.</param>
/// <param name="MaxObservedDriftPx">Largest absolute rectangle component delta observed in logical points.</param>
/// <param name="Drifts">List of recorded node/viewport drifts (empty when <paramref name="Passed"/> is <c>true</c>).</param>
/// <param name="Summary">Human-readable layout parity summary.</param>
public sealed record LayoutParityReport(
    bool Passed,
    bool ViewportMatched,
    int ExpectedNodeCount,
    int ActualNodeCount,
    int ComparedNodeCount,
    float MaxObservedDriftPx,
    IReadOnlyList<LayoutNodeDrift> Drifts,
    string Summary);

/// <summary>
/// Lockstep preorder DFS layout parity verifier comparing two <see cref="UiTreeSnapshot"/> trees
/// (enforcing <c>0</c> layout-rect drift between GPU and CPU hosts under <c>M14</c> <c>SW3</c>).
/// </summary>
public static class LayoutParityComparer
{
    /// <summary>
    /// Compares <paramref name="expected"/> and <paramref name="actual"/> trees in preorder DFS lockstep,
    /// checking viewport geometry, node counts, kinds, labels, visibility, and layout/clip rectangles.
    /// </summary>
    public static LayoutParityReport Compare(
        UiTreeSnapshot expected,
        UiTreeSnapshot actual,
        float maxRectDriftPx = 0f)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        if (!float.IsFinite(maxRectDriftPx) || maxRectDriftPx < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRectDriftPx), "maxRectDriftPx must be finite and non-negative.");
        }

        var drifts = new List<LayoutNodeDrift>();
        float maxObserved = 0f;

        float logicalWDelta = SafeDelta(expected.LogicalWidth, actual.LogicalWidth);
        float logicalHDelta = SafeDelta(expected.LogicalHeight, actual.LogicalHeight);
        float dpiDelta = SafeDelta(expected.DpiScale, actual.DpiScale);
        bool viewportMatched =
            expected.PhysicalWidth == actual.PhysicalWidth &&
            expected.PhysicalHeight == actual.PhysicalHeight &&
            logicalWDelta <= maxRectDriftPx &&
            logicalHDelta <= maxRectDriftPx &&
            dpiDelta <= 1e-4f;

        if (!viewportMatched)
        {
            float vpMax = MathF.Max(logicalWDelta, logicalHDelta);
            if (float.IsFinite(vpMax) && vpMax > maxObserved)
            {
                maxObserved = vpMax;
            }

            drifts.Add(new LayoutNodeDrift(
                FlatIndex: -1,
                NodeIndex: ElementNode.NoneIndex,
                TestId: null,
                ExpectedKind: ElementKind.Container,
                ActualKind: ElementKind.Container,
                Field: "Viewport",
                MaxDeltaPx: float.IsFinite(vpMax) ? vpMax : 0f,
                Detail: string.Create(
                    CultureInfo.InvariantCulture,
                    $"Expected viewport {expected.LogicalWidth}x{expected.LogicalHeight} ({expected.PhysicalWidth}x{expected.PhysicalHeight} @{expected.DpiScale:F2}x), got {actual.LogicalWidth}x{actual.LogicalHeight} ({actual.PhysicalWidth}x{actual.PhysicalHeight} @{actual.DpiScale:F2}x).")));
        }

        var expectedNodes = new List<UiTreeNode>(Math.Max(8, expected.TotalNodeCount));
        var actualNodes = new List<UiTreeNode>(Math.Max(8, actual.TotalNodeCount));
        FlattenPreorder(expected.Roots, expectedNodes);
        FlattenPreorder(actual.Roots, actualNodes);

        int comparedCount = Math.Min(expectedNodes.Count, actualNodes.Count);
        for (int i = 0; i < comparedCount; i++)
        {
            UiTreeNode exp = expectedNodes[i];
            UiTreeNode act = actualNodes[i];

            if (exp.Kind != act.Kind)
            {
                drifts.Add(new LayoutNodeDrift(i, exp.NodeIndex, exp.TestId ?? act.TestId, exp.Kind, act.Kind, "Kind", 0f, $"Expected Kind={exp.Kind}, got {act.Kind}."));
            }

            if (!string.Equals(exp.TestId, act.TestId, StringComparison.Ordinal))
            {
                drifts.Add(new LayoutNodeDrift(i, exp.NodeIndex, exp.TestId ?? act.TestId, exp.Kind, act.Kind, "TestId", 0f, $"Expected TestId='{exp.TestId}', got '{act.TestId}'."));
            }

            if (exp.Role != act.Role)
            {
                drifts.Add(new LayoutNodeDrift(i, exp.NodeIndex, exp.TestId, exp.Kind, act.Kind, "Role", 0f, $"Expected Role={exp.Role}, got {act.Role}."));
            }

            if (!string.Equals(exp.Text, act.Text, StringComparison.Ordinal))
            {
                drifts.Add(new LayoutNodeDrift(i, exp.NodeIndex, exp.TestId, exp.Kind, act.Kind, "Text", 0f, $"Expected Text='{exp.Text}', got '{act.Text}'."));
            }

            if (exp.IsVisible != act.IsVisible)
            {
                drifts.Add(new LayoutNodeDrift(i, exp.NodeIndex, exp.TestId, exp.Kind, act.Kind, "IsVisible", 0f, $"Expected IsVisible={exp.IsVisible}, got {act.IsVisible}."));
            }

            CompareRect(i, exp, act, "Bounds", exp.Bounds, act.Bounds, maxRectDriftPx, ref maxObserved, drifts);
            CompareRect(i, exp, act, "TransformedBounds", exp.TransformedBounds, act.TransformedBounds, maxRectDriftPx, ref maxObserved, drifts);
            CompareRect(i, exp, act, "ClippedBounds", exp.ClippedBounds, act.ClippedBounds, maxRectDriftPx, ref maxObserved, drifts);
        }

        if (expectedNodes.Count != actualNodes.Count)
        {
            drifts.Add(new LayoutNodeDrift(
                FlatIndex: comparedCount,
                NodeIndex: ElementNode.NoneIndex,
                TestId: null,
                ExpectedKind: ElementKind.Container,
                ActualKind: ElementKind.Container,
                Field: "NodeCount",
                MaxDeltaPx: 0f,
                Detail: string.Create(CultureInfo.InvariantCulture, $"Expected {expectedNodes.Count} nodes, got {actualNodes.Count}.")));
        }

        bool passed = viewportMatched && expectedNodes.Count == actualNodes.Count && drifts.Count == 0;
        string summary = passed
            ? string.Create(CultureInfo.InvariantCulture, $"Layout parity passed ({comparedCount} nodes compared, maxDrift={maxObserved:F3}px <= {maxRectDriftPx:F3}px).")
            : string.Create(CultureInfo.InvariantCulture, $"Layout parity failed with {drifts.Count} drift(s) (expected={expectedNodes.Count}, actual={actualNodes.Count}, maxDrift={maxObserved:F3}px > {maxRectDriftPx:F3}px): {drifts[0].Field} — {drifts[0].Detail}");

        return new LayoutParityReport(
            passed,
            viewportMatched,
            expectedNodes.Count,
            actualNodes.Count,
            comparedCount,
            float.IsFinite(maxObserved) ? maxObserved : 0f,
            drifts,
            summary);
    }

    private static void FlattenPreorder(IReadOnlyList<UiTreeNode> roots, List<UiTreeNode> output)
    {
        for (int i = 0; i < roots.Count; i++)
        {
            FlattenNode(roots[i], output);
        }
    }

    private static void FlattenNode(UiTreeNode node, List<UiTreeNode> output)
    {
        output.Add(node);
        for (int i = 0; i < node.Children.Count; i++)
        {
            FlattenNode(node.Children[i], output);
        }
    }

    private static void CompareRect(
        int flatIndex,
        UiTreeNode exp,
        UiTreeNode act,
        string field,
        UiRect expRect,
        UiRect actRect,
        float maxRectDriftPx,
        ref float maxObserved,
        List<LayoutNodeDrift> drifts)
    {
        float dx = SafeDelta(expRect.X, actRect.X);
        float dy = SafeDelta(expRect.Y, actRect.Y);
        float dw = SafeDelta(expRect.Width, actRect.Width);
        float dh = SafeDelta(expRect.Height, actRect.Height);
        float delta = MathF.Max(MathF.Max(dx, dy), MathF.Max(dw, dh));

        if (!float.IsFinite(delta))
        {
            drifts.Add(new LayoutNodeDrift(
                flatIndex,
                exp.NodeIndex,
                exp.TestId,
                exp.Kind,
                act.Kind,
                field,
                0f,
                $"Non-finite {field} encountered (expected={FormatRect(expRect)}, actual={FormatRect(actRect)})."));
            return;
        }

        if (delta > maxObserved)
        {
            maxObserved = delta;
        }

        if (delta > maxRectDriftPx)
        {
            drifts.Add(new LayoutNodeDrift(
                flatIndex,
                exp.NodeIndex,
                exp.TestId,
                exp.Kind,
                act.Kind,
                field,
                delta,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Expected {field}={FormatRect(expRect)}, got {FormatRect(actRect)} (maxDelta={delta:F3}px).")));
        }
    }

    private static float SafeDelta(float a, float b) =>
        float.IsFinite(a) && float.IsFinite(b) ? MathF.Abs(a - b) : float.PositiveInfinity;

    private static string FormatRect(UiRect r) =>
        string.Create(CultureInfo.InvariantCulture, $"({r.X:F2},{r.Y:F2},{r.Width:F2}x{r.Height:F2})");
}
