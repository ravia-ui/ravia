using Ravia;
using Ravia.Gpu;

namespace StyledConsumerApp;

/// <summary>Lays out <see cref="MainView"/> in every design system and throws when a packaged control is not styled.</summary>
public static class PackagedStylingCheck
{
    public static void Run()
    {
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(new MainView());
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();

        Verify(host, rootId, arena, context, RaviaStyleProviders.Default, vertical: 6f, width: float.NaN, meterWidth: 140f);
        Verify(host, rootId, arena, context, RaviaStyleProviders.Glass, vertical: 10f, width: float.NaN, meterWidth: 180f);
        Verify(host, rootId, arena, context, RaviaStyleProviders.Compact, vertical: 4f, width: 120f, meterWidth: 96f);
    }

    private static void Verify(
        ComponentHost host,
        ComponentId rootId,
        FrameArena arena,
        RaviaGpuContext context,
        IStyleProvider provider,
        float vertical,
        float width,
        float meterWidth)
    {
        host.AttachStyleProvider(provider);
        InteractionSnapshot snapshot = default;
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 520f, 1f, in snapshot, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
        context.ComputeLayout(arena);

        int buttons = 0;
        int meters = 0;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode node = ref nodes[i];
            if (!host.AccessibilityMetadata.TryGetTestIdForNode((uint)i, out string? testId))
            {
                continue;
            }

            if (testId is "local-packed" or "global-packed")
            {
                float horizontal = testId == "local-packed" ? 20f : provider.Id == DesignSystems.Glass ? 16f : provider.Id == DesignSystems.Compact ? 8f : 12f;
                Require(node.Style.Padding.Top == vertical && node.Style.Padding.Bottom == vertical, provider, $"{testId} vertical padding {node.Style.Padding.Top}");
                Require(node.Style.Padding.Left == horizontal && node.Style.Padding.Right == horizontal, provider, $"{testId} horizontal padding {node.Style.Padding.Left}");
                Require(float.IsNaN(width) || node.Style.Width == Dimension.Px(width), provider, $"{testId} width {node.Style.Width}");
                Require(node.Style.TextColor.PaletteIndex == RaviaThemeTokens.ContentSlot, provider, $"{testId} text is not the content color");

                // The styled padding must show up in the laid-out box, not only in the style.
                LayoutBox box = boxes[i];
                LayoutBox label = boxes[(int)node.FirstChildIndex];
                float border = node.Style.BorderWidth * 2f;
                float expectedWidth = float.IsNaN(width) ? label.Width + (horizontal * 2f) + border : width;
                Require(label.Height > 0f && Near(box.Height, label.Height + (vertical * 2f) + border), provider, $"{testId} is laid out {box.Height} high");
                Require(Near(box.Width, expectedWidth), provider, $"{testId} is laid out {box.Width} wide, expected {expectedWidth}");
                bool hasGlass = arena.GetNodeFxDescriptors((uint)i).Length > 0;
                Require(hasGlass == (provider.Id == DesignSystems.Glass), provider, $"{testId} glass is {hasGlass}");
                buttons++;
            }
            else if (testId is "packed-meter" or "packed-meter-local")
            {
                float expected = testId == "packed-meter-local" ? 160f : meterWidth;
                Require(node.Style.Width == Dimension.Px(expected), provider, $"{testId} width {node.Style.Width}");
                LayoutBox track = boxes[i];
                LayoutBox fill = boxes[(int)node.FirstChildIndex];
                Require(Near(track.Width, expected) && Near(track.Height, 12f), provider, $"{testId} is laid out {track.Width} x {track.Height}");
                Require(Near(fill.Width, expected * 0.6f) && Near(fill.Height, 12f), provider, $"{testId} fill is laid out {fill.Width} x {fill.Height}");
                Require(Near(fill.X, track.X) && Near(fill.Y, track.Y), provider, $"{testId} fill starts at {fill.X}, {fill.Y}");
                Require(nodes[(int)node.FirstChildIndex].Style.Background.PaletteIndex == RaviaThemeTokens.BrandSlot, provider, $"{testId} fill is not the brand color");
                meters++;
            }
        }

        Require(buttons == 2 && meters == 2, provider, $"found {buttons} buttons and {meters} meters");
    }

    /// <summary>Label widths are rounded, everything else is exact.</summary>
    private static bool Near(float actual, float expected) => MathF.Abs(actual - expected) <= 1f;

    private static void Require(bool condition, IStyleProvider provider, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Packaged styling failed in {provider.Name}: {message}.");
        }
    }
}
