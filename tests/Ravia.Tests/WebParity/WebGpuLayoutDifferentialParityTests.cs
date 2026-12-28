using Ravia.Gpu;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Tests.WebParity;

/// <summary>
/// Tier-1 headless differential layout parity suite comparing <see cref="WebGpuFlexLayout"/> directly against
/// native <c>ravia_native</c> (<c>taffy</c>) across all 7 <c>M12p</c>/<c>M13</c> capability groups and 4 breakpoints
/// (<c>390px</c>, <c>600px</c>, <c>1024px</c>, <c>1280px</c>).
/// </summary>
[Trait("Category", "WebParity")]
public sealed class WebGpuLayoutDifferentialParityTests
{
    public static TheoryData<float> BreakpointWidths() => new()
    {
        390f,
        600f,
        1024f,
        1280f,
    };

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_LayoutFlexGrid_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("layout-flex-grid", viewportWidth, ParityDifferentialTrees.BuildLayoutFlexGridTree);
    }

    [Fact]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_LayoutFlexGrid_RtlMirroring_MatchesTaffyWithinTolerance()
    {
        AssertTreeMatchesTaffy(
            "layout-flex-grid-rtl",
            viewportWidth: 600f,
            ParityDifferentialTrees.BuildLayoutFlexGridTree,
            defaultRtl: true);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_PartialPercentages_MatchTaffyAndApplyOnce(float viewportWidth)
    {
        AssertTreeMatchesTaffy("partial-percentages", viewportWidth, ParityDifferentialTrees.BuildPartialPercentageTree);
    }

    [Fact]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_GridPlacement_MatchesTaffyWithinTolerance()
    {
        AssertTreeMatchesTaffy("grid-placement", 600f, ParityDifferentialTrees.BuildGridPlacementTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "typography-icons-media")]
    public void Tier1_TypographyIconsMedia_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("typography-icons-media", viewportWidth, ParityDifferentialTrees.BuildTypographyIconsMediaTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "clip-effects-theme")]
    public void Tier1_ClipEffectsTheme_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("clip-effects-theme", viewportWidth, ParityDifferentialTrees.BuildClipEffectsThemeTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "scroll-virtualize")]
    public void Tier1_ScrollVirtualize_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("scroll-virtualize", viewportWidth, ParityDifferentialTrees.BuildScrollVirtualizeTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "nav-input-overlays")]
    public void Tier1_NavInputOverlays_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("nav-input-overlays", viewportWidth, ParityDifferentialTrees.BuildNavInputOverlaysTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "controls-rich")]
    public void Tier1_ControlsRich_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("controls-rich", viewportWidth, ParityDifferentialTrees.BuildControlsRichTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "visual-fx-glass-light")]
    public void Tier1_VisualFxGlassLight_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("visual-fx-glass-light", viewportWidth, ParityDifferentialTrees.BuildVisualFxGlassLightTree);
    }

    [Theory]
    [MemberData(nameof(BreakpointWidths))]
    [Trait("Scenario", "m15-authoring-canvas")]
    public void Tier1_M15AuthoringCanvas_MatchesTaffyWithinTolerance(float viewportWidth)
    {
        AssertTreeMatchesTaffy("m15-authoring-canvas", viewportWidth, ParityDifferentialTrees.BuildM15AuthoringCanvasTree);
    }

    [Fact]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_DifferentialAssert_DetectsInjectedDriftAndSiblingOverlap()
    {
        using var taffy = new RaviaGpuContext();
        var webGpu = new WebGpuFlexLayout();
        using var taffyArena = new FrameArena();
        using var webGpuArena = new FrameArena();

        BuildSimpleRow(taffyArena);
        BuildSimpleRow(webGpuArena);
        taffy.ComputeLayout(taffyArena);
        webGpu.ComputeLayout(webGpuArena);

        // Baseline passes cleanly.
        LayoutDifferentialReport baseline = WebLayoutDifferentialAssert.CompareComputedArenas(
            taffyArena, webGpuArena, "self-test-baseline", 600f, 400f, WebLayoutDifferentialAssert.DefaultTolerancePx);
        Assert.True(baseline.Passed, baseline.FormatDiagnostics());

        // Inject a 4px drift + sibling overlap directly into webGpuArena's writeback LayoutBox.
        unsafe
        {
            FramePacket packet = webGpuArena.BuildPacket();
            LayoutBox first = packet.LayoutBoxesOut[1];
            packet.LayoutBoxesOut[2] = new LayoutBox(first.X + 4f, first.Y, first.Width, first.Height, first.Width, first.Height);
        }

        LayoutDifferentialReport injected = WebLayoutDifferentialAssert.CompareComputedArenas(
            taffyArena, webGpuArena, "self-test-injected", 600f, 400f, WebLayoutDifferentialAssert.DefaultTolerancePx);

        Assert.False(injected.Passed);
        Assert.NotEmpty(injected.DriftMismatches);
        Assert.NotEmpty(injected.OverlapMismatches);
        Assert.Contains("drift", injected.FormatDiagnostics(), StringComparison.Ordinal);
        Assert.Contains("overlap", injected.FormatDiagnostics(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_RtlSingleItemSpaceBetween_AndScrollableWrapIntrinsic_MatchTaffy()
    {
        AssertTreeMatchesTaffy(
            "rtl-single-space-between",
            viewportWidth: 600f,
            static (ref FrameBuilder b) =>
            {
                b.OpenCol(Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Padding = Edges.All(12f),
                    GapRow = 10f,
                }, 1u, 1u);

                // Single child in RTL Row with JustifyContent.SpaceBetween must align to main-start (right edge in RTL).
                b.OpenRow(Style.Default with
                {
                    Direction = FlexDirection.Row,
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(48f),
                    JustifyContent = JustifyContent.SpaceBetween,
                    AlignItems = AlignItems.Center,
                }, 1u, 2u);
                b.Box(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) }, 1u, 3u);
                b.CloseRow();

                // CSS Flexbox / Taffy wraps flex-wrap: wrap against definite width even when overflow-x: scroll.
                b.OpenRow(Style.Default with
                {
                    Direction = FlexDirection.Row,
                    FlexWrap = FlexWrap.Wrap,
                    Overflow = OverflowMode.Scroll,
                    OverflowY = OverflowAxis.Clip,
                    Width = Dimension.Px(200f),
                    GapColumn = 8f,
                    GapRow = 8f,
                }, 1u, 4u);
                b.Box(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(28f), FlexShrink = 0f }, 1u, 5u);
                b.Box(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(28f), FlexShrink = 0f }, 1u, 6u);
                b.Box(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(28f), FlexShrink = 0f }, 1u, 7u);
                b.CloseRow();

                b.CloseCol();
            },
            defaultRtl: true);
    }

    [Fact]
    [Trait("Scenario", "layout-flex-grid")]
    public void Tier1_WebGpuFlexLayout_SteadyState_AllocatesZeroBytesGc()
    {
        var layout = new WebGpuFlexLayout();
        long allocated = WebLayoutDifferentialAssert.MeasureWebGpuLayoutSteadyStateGcBytes(
            layout,
            viewportWidth: 1024f,
            viewportHeight: ParityDifferentialTrees.StandardViewportHeight,
            ParityDifferentialTrees.BuildLayoutFlexGridTree);

        Assert.Equal(0L, allocated);
    }

    private static void AssertTreeMatchesTaffy(
        string scenarioName,
        float viewportWidth,
        BuildParityTree buildTree,
        bool defaultRtl = false)
    {
        using var taffy = new RaviaGpuContext();
        var webGpuLayout = new WebGpuFlexLayout();
        LayoutDifferentialReport report = WebLayoutDifferentialAssert.CompareTree(
            taffy,
            webGpuLayout,
            scenarioName,
            viewportWidth,
            ParityDifferentialTrees.StandardViewportHeight,
            buildTree,
            tolerancePx: WebLayoutDifferentialAssert.DefaultTolerancePx,
            defaultRtl: defaultRtl);

        Assert.True(report.Passed, report.FormatDiagnostics());
        Assert.True(report.ComparedNodeCount > 0);
    }

    private static void BuildSimpleRow(FrameArena arena)
    {
        FrameBuilder b = arena.BeginFrame(600f, 400f, 1f);
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Percent(100f), Height = Dimension.Px(40f), GapColumn = 8f }, 1u, 1u);
        b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(32f) }, 1u, 2u);
        b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(32f) }, 1u, 3u);
        b.CloseRow();
    }
}
