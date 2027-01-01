using System.Runtime.CompilerServices;
using Ravia.Gpu;
using Ravia.Tests.WebParity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M16.Web.Tests.WebParity;

/// <summary>
/// Tier-1 check for <c>m16-global-styling</c>. Unlike the other scenarios it renders the real view through a
/// <see cref="ComponentHost"/> with generated providers, so it also fails when styles are not applied.
/// Text gets a fixed size because the headless WebGPU layout only estimates glyph widths; the browser tier
/// compares real text.
/// </summary>
[Trait("Category", "WebParity")]
[Trait("Scenario", "m16-global-styling")]
public sealed class M16GlobalStylingDifferentialParityTests
{
    private const float ViewportHeight = 560f;

    public static TheoryData<string, float> SystemsAndWidths()
    {
        var data = new TheoryData<string, float>();
        foreach (IStyleProvider provider in RaviaStyleProviders.CreateAll())
        {
            foreach (float width in new[] { 390f, 600f, 1024f, 1280f })
            {
                data.Add(provider.Name, width);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SystemsAndWidths))]
    public void Tier1_EachSystem_MatchesTaffyWithinTolerance(string system, float width)
    {
        using var gpu = new RaviaGpuContext();
        using var taffyArena = new FrameArena();
        using var webGpuArena = new FrameArena();
        Render(taffyArena, system, width);
        Render(webGpuArena, system, width);
        gpu.ComputeLayout(taffyArena);
        new WebGpuFlexLayout().ComputeLayout(webGpuArena);

        LayoutDifferentialReport report = WebLayoutDifferentialAssert.CompareComputedArenas(
            taffyArena, webGpuArena, $"m16-global-styling:{system}", width, ViewportHeight);
        Assert.True(report.Passed, report.FormatDiagnostics());
        Assert.True(report.ComparedNodeCount > 20, report.FormatDiagnostics());
    }

    [Fact]
    public void Tier1_EachSystem_ProducesADifferentLayout()
    {
        IStyleProvider[] providers = RaviaStyleProviders.CreateAll();
        Assert.Equal(["Default", "Compact", "Glass"], providers.Select(static p => p.Name));

        float[] meterWidths = new float[providers.Length];
        float[] viewHeights = new float[providers.Length];
        var layout = new WebGpuFlexLayout();
        for (int i = 0; i < providers.Length; i++)
        {
            using var arena = new FrameArena();
            Render(arena, providers[i].Name, 600f);
            layout.ComputeLayout(arena);
            viewHeights[i] = arena.ActiveLayoutBoxes[1].Height;
            meterWidths[i] = FindMeterWidth(arena);
        }

        Assert.Equal([140f, 96f, 180f], meterWidths);
        Assert.Equal(3, viewHeights.Distinct().Count());
    }

    private static float FindMeterWidth(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Style.Height.Value == 12f && nodes[i].Style.Overflow == OverflowMode.Clip)
            {
                return arena.ActiveLayoutBoxes[i].Width;
            }
        }

        return 0f;
    }

    private static void Render(FrameArena arena, string system, float width)
    {
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(new GlobalStylingParityView());
        host.AttachStyleProvider(RaviaStyleProviders.CreateAll().Single(p => p.Name == system));
        InteractionSnapshot snapshot = default;
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(width, ViewportHeight, 1f, in snapshot, host);

        // Same container as the web scenario: the view keeps its own height inside a full-size, padded page.
        b.OpenCol(Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
        }, 1u, 900u);
        host.RenderRoot(ref b, rootId);
        b.CloseCol();
        FixTextSizes(arena);
    }

    private static void FixTextSizes(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind is ElementKind.Text or ElementKind.RichText)
            {
                ref ElementNode node = ref Unsafe.AsRef(in nodes[i]);
                node.Style = node.Style with { Width = Dimension.Px(48f), Height = Dimension.Px(20f) };
            }
        }
    }
}
