using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Ravia.Gpu;
using Ravia.WebGpu;

namespace Ravia.Tests.WebParity;

/// <summary>Delegate that populates a <see cref="FrameBuilder"/> tree for differential layout comparison.</summary>
internal delegate void BuildParityTree(ref FrameBuilder builder);

/// <summary>Single node coordinate drift detected between <c>ravia_native</c> (<c>taffy</c>) and <see cref="WebGpuFlexLayout"/>.</summary>
internal readonly record struct LayoutDriftMismatch(
    uint NodeIndex,
    uint StableKey,
    ElementKind Kind,
    LayoutBox TaffyBox,
    LayoutBox WebGpuBox,
    float MaxDeltaPx);

/// <summary>Unintended bounding-box overlap between two adjacent flow siblings inside a layout container.</summary>
internal readonly record struct SiblingOverlapMismatch(
    uint ParentIndex,
    uint FirstNodeIndex,
    uint SecondNodeIndex,
    LayoutBox FirstBox,
    LayoutBox SecondBox,
    float OverlapWidth,
    float OverlapHeight);

/// <summary>Structured result returned by <see cref="WebLayoutDifferentialAssert"/>.</summary>
internal sealed class LayoutDifferentialReport
{
    public required string ScenarioName { get; init; }
    public required float ViewportWidth { get; init; }
    public required float ViewportHeight { get; init; }
    public required float TolerancePx { get; init; }
    public required int ComparedNodeCount { get; init; }
    public required float MaxObservedDriftPx { get; init; }
    public required IReadOnlyList<LayoutDriftMismatch> DriftMismatches { get; init; }
    public required IReadOnlyList<SiblingOverlapMismatch> OverlapMismatches { get; init; }

    public bool Passed => DriftMismatches.Count == 0 && OverlapMismatches.Count == 0;

    public string FormatDiagnostics()
    {
        if (Passed)
        {
            return $"PASS [{ScenarioName} @ {ViewportWidth:0}x{ViewportHeight:0}]: {ComparedNodeCount} nodes, maxDrift={MaxObservedDriftPx:0.00}px <= {TolerancePx:0.00}px";
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"FAIL [{ScenarioName} @ {ViewportWidth:0}x{ViewportHeight:0}]: ");
        sb.Append(CultureInfo.InvariantCulture, $"{DriftMismatches.Count} drift mismatch(es), {OverlapMismatches.Count} overlap(s), maxDrift={MaxObservedDriftPx:0.00}px > {TolerancePx:0.00}px\n");

        int driftLimit = Math.Min(DriftMismatches.Count, 12);
        for (int i = 0; i < driftLimit; i++)
        {
            LayoutDriftMismatch m = DriftMismatches[i];
            sb.Append(CultureInfo.InvariantCulture,
                $"  drift node#{m.NodeIndex} (key={m.StableKey}, {m.Kind}): taffy=({m.TaffyBox.X:0.##},{m.TaffyBox.Y:0.##},{m.TaffyBox.Width:0.##}x{m.TaffyBox.Height:0.##}) vs webgpu=({m.WebGpuBox.X:0.##},{m.WebGpuBox.Y:0.##},{m.WebGpuBox.Width:0.##}x{m.WebGpuBox.Height:0.##}) maxDelta={m.MaxDeltaPx:0.##}px\n");
        }

        int overlapLimit = Math.Min(OverlapMismatches.Count, 8);
        for (int i = 0; i < overlapLimit; i++)
        {
            SiblingOverlapMismatch o = OverlapMismatches[i];
            sb.Append(CultureInfo.InvariantCulture,
                $"  overlap parent#{o.ParentIndex}: node#{o.FirstNodeIndex} ({o.FirstBox.X:0.##},{o.FirstBox.Y:0.##},{o.FirstBox.Width:0.##}x{o.FirstBox.Height:0.##}) & node#{o.SecondNodeIndex} ({o.SecondBox.X:0.##},{o.SecondBox.Y:0.##},{o.SecondBox.Width:0.##}x{o.SecondBox.Height:0.##}) area={o.OverlapWidth:0.##}x{o.OverlapHeight:0.##}\n");
        }

        return sb.ToString();
    }
}

/// <summary>
/// Headless Tier-1 differential comparator running identical <see cref="FrameArena"/> trees through
/// native <see cref="RaviaGpuContext.ComputeLayout"/> (<c>taffy</c>) and <see cref="WebGpuFlexLayout.ComputeLayout(FrameArena)"/>.
/// </summary>
internal static class WebLayoutDifferentialAssert
{
    public const float DefaultTolerancePx = 1.5f;
    private const float OverlapEpsilonPx = 0.5f;

    public static LayoutDifferentialReport CompareTree(
        RaviaGpuContext taffy,
        WebGpuFlexLayout webGpuLayout,
        string scenarioName,
        float viewportWidth,
        float viewportHeight,
        BuildParityTree buildTree,
        float tolerancePx = DefaultTolerancePx,
        bool defaultRtl = false)
    {
        ArgumentNullException.ThrowIfNull(taffy);
        ArgumentNullException.ThrowIfNull(webGpuLayout);
        ArgumentNullException.ThrowIfNull(buildTree);

        using var taffyArena = new FrameArena();
        using var webGpuArena = new FrameArena();

        BuildIntoArena(taffyArena, viewportWidth, viewportHeight, defaultRtl, buildTree);
        BuildIntoArena(webGpuArena, viewportWidth, viewportHeight, defaultRtl, buildTree);

        taffy.ComputeLayout(taffyArena);
        webGpuLayout.ComputeLayout(webGpuArena);

        return CompareComputedArenas(
            taffyArena,
            webGpuArena,
            scenarioName,
            viewportWidth,
            viewportHeight,
            tolerancePx);
    }

    public static LayoutDifferentialReport CompareComputedArenas(
        FrameArena taffyArena,
        FrameArena webGpuArena,
        string scenarioName,
        float viewportWidth,
        float viewportHeight,
        float tolerancePx = DefaultTolerancePx)
    {
        ReadOnlySpan<ElementNode> taffyNodes = taffyArena.ActiveNodes;
        ReadOnlySpan<LayoutBox> taffyBoxes = taffyArena.ActiveLayoutBoxes;
        ReadOnlySpan<LayoutBox> webGpuBoxes = webGpuArena.ActiveLayoutBoxes;

        if (taffyNodes.Length != webGpuArena.ActiveNodes.Length)
        {
            throw new InvalidOperationException(
                $"Node count mismatch between taffy ({taffyNodes.Length}) and WebGPU ({webGpuArena.ActiveNodes.Length}).");
        }

        var drifts = new List<LayoutDriftMismatch>();
        int compared = 0;
        float maxObserved = 0f;

        for (int i = 0; i < taffyNodes.Length; i++)
        {
            ref readonly ElementNode node = ref taffyNodes[i];
            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            compared++;
            LayoutBox tb = taffyBoxes[i];
            LayoutBox wb = webGpuBoxes[i];

            float dx = MathF.Abs(tb.X - wb.X);
            float dy = MathF.Abs(tb.Y - wb.Y);
            float dw = MathF.Abs(tb.Width - wb.Width);
            float dh = MathF.Abs(tb.Height - wb.Height);
            float delta = MathF.Max(MathF.Max(dx, dy), MathF.Max(dw, dh));
            if (delta > maxObserved)
            {
                maxObserved = delta;
            }

            if (delta > tolerancePx ||
                !float.IsFinite(wb.X) || !float.IsFinite(wb.Y) ||
                !float.IsFinite(wb.Width) || !float.IsFinite(wb.Height))
            {
                drifts.Add(new LayoutDriftMismatch(
                    (uint)i,
                    node.StableKey,
                    node.Kind,
                    tb,
                    wb,
                    delta));
            }
        }

        var overlaps = DetectFlowSiblingOverlaps(webGpuArena.ActiveNodes, webGpuBoxes);

        return new LayoutDifferentialReport
        {
            ScenarioName = scenarioName,
            ViewportWidth = viewportWidth,
            ViewportHeight = viewportHeight,
            TolerancePx = tolerancePx,
            ComparedNodeCount = compared,
            MaxObservedDriftPx = maxObserved,
            DriftMismatches = drifts,
            OverlapMismatches = overlaps,
        };
    }

    public static List<SiblingOverlapMismatch> DetectFlowSiblingOverlaps(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes)
    {
        var mismatches = new List<SiblingOverlapMismatch>();
        var flowChildren = new List<uint>(16);

        for (int p = 0; p < nodes.Length; p++)
        {
            ref readonly ElementNode parent = ref nodes[p];
            if ((parent.Style.Flags & StyleFlags.DisplayNone) != 0 || parent.FirstChildIndex == ElementNode.NoneIndex)
            {
                continue;
            }

            flowChildren.Clear();
            uint c = parent.FirstChildIndex;
            int guard = 0;
            while (c != ElementNode.NoneIndex && c < (uint)nodes.Length && guard++ < FrameArena.MaxNodes)
            {
                ref readonly ElementNode child = ref nodes[(int)c];
                bool isFlow =
                    (child.Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                    child.Style.Position != PositionMode.Absolute &&
                    !HasNegativeMargin(in child.Style.Margin);
                if (isFlow)
                {
                    flowChildren.Add(c);
                }

                c = child.NextSiblingIndex;
            }

            for (int i = 0; i < flowChildren.Count; i++)
            {
                LayoutBox a = boxes[(int)flowChildren[i]];
                if (a.Width <= OverlapEpsilonPx || a.Height <= OverlapEpsilonPx)
                {
                    continue;
                }

                for (int j = i + 1; j < flowChildren.Count; j++)
                {
                    LayoutBox b = boxes[(int)flowChildren[j]];
                    if (b.Width <= OverlapEpsilonPx || b.Height <= OverlapEpsilonPx)
                    {
                        continue;
                    }

                    float overlapW = MathF.Min(a.X + a.Width, b.X + b.Width) - MathF.Max(a.X, b.X);
                    float overlapH = MathF.Min(a.Y + a.Height, b.Y + b.Height) - MathF.Max(a.Y, b.Y);
                    if (overlapW > OverlapEpsilonPx && overlapH > OverlapEpsilonPx)
                    {
                        mismatches.Add(new SiblingOverlapMismatch(
                            (uint)p,
                            flowChildren[i],
                            flowChildren[j],
                            a,
                            b,
                            overlapW,
                            overlapH));
                    }
                }
            }
        }

        return mismatches;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long MeasureWebGpuLayoutSteadyStateGcBytes(
        WebGpuFlexLayout layout,
        float viewportWidth,
        float viewportHeight,
        BuildParityTree buildTree,
        int warmupFrames = 2,
        int measuredFrames = 10)
    {
        using var arena = new FrameArena();
        BuildIntoArena(arena, viewportWidth, viewportHeight, defaultRtl: false, buildTree);

        for (int i = 0; i < warmupFrames; i++)
        {
            layout.ComputeLayout(arena);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measuredFrames; i++)
        {
            layout.ComputeLayout(arena);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        return after - before;
    }

    private static void BuildIntoArena(
        FrameArena arena,
        float viewportWidth,
        float viewportHeight,
        bool defaultRtl,
        BuildParityTree buildTree)
    {
        arena.SetDefaultRtl(defaultRtl);
        FrameBuilder b = arena.BeginFrame(viewportWidth, viewportHeight, dpiScale: 1f);
        buildTree(ref b);
    }

    private static bool HasNegativeMargin(in Edges margin) =>
        (float.IsFinite(margin.Left) && margin.Left < 0f) ||
        (float.IsFinite(margin.Right) && margin.Right < 0f) ||
        (float.IsFinite(margin.Top) && margin.Top < 0f) ||
        (float.IsFinite(margin.Bottom) && margin.Bottom < 0f);
}
