namespace Ravia;

public sealed partial class InteractionController
{
    private static void TriggerRippleAtPointer(
        FrameArena arena,
        ComponentHost host,
        in HitTestMatch hit,
        float screenX,
        float screenY)
    {
        if ((hit.Flags & InteractionFlags.Ripple) == 0 ||
            hit.ComponentId == 0 ||
            hit.StableKey == 0 ||
            hit.NodeIndex >= (uint)arena.ActiveLayoutBoxes.Length)
        {
            return;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        LayoutBox box = boxes[(int)hit.NodeIndex];
        float localX = screenX;
        float localY = screenY;

        if (!arena.ActiveVisualEffects.IsEmpty)
        {
            Span<uint> parents = stackalloc uint[nodes.Length];
            BuildParentTable(nodes, parents);
            Transform2D transform = Transform2D.ResolveForNode(
                nodes,
                boxes,
                arena.ActiveVisualEffects,
                parents,
                hit.NodeIndex);
            if (transform.TryInverseTransformPoint(screenX, screenY, out float invX, out float invY))
            {
                localX = invX;
                localY = invY;
            }
        }

        float w = MathF.Max(1f, box.Width);
        float h = MathF.Max(1f, box.Height);
        float relX = Math.Clamp(localX - box.X, 0f, w);
        float relY = Math.Clamp(localY - box.Y, 0f, h);
        float originU = relX / w;
        float originV = relY / h;

        float dx = MathF.Max(relX, w - relX);
        float dy = MathF.Max(relY, h - relY);
        float maxRadius = MathF.Sqrt((dx * dx) + (dy * dy)) + 4f;

        host.Ripples.Trigger(
            new ComponentId(hit.ComponentId),
            hit.StableKey,
            originU,
            originV,
            maxRadius,
            startHeld: true,
            host);
    }

    private static void TriggerRippleCentered(
        FrameArena arena,
        ComponentHost host,
        in HitTestMatch focusedNode)
    {
        if ((focusedNode.Flags & InteractionFlags.Ripple) == 0 ||
            focusedNode.ComponentId == 0 ||
            focusedNode.StableKey == 0)
        {
            return;
        }

        float maxRadius = 48f;
        if (focusedNode.NodeIndex < (uint)arena.ActiveLayoutBoxes.Length)
        {
            LayoutBox box = arena.ActiveLayoutBoxes[(int)focusedNode.NodeIndex];
            float halfW = MathF.Max(1f, box.Width * 0.5f);
            float halfH = MathF.Max(1f, box.Height * 0.5f);
            maxRadius = MathF.Sqrt((halfW * halfW) + (halfH * halfH)) + 4f;
        }

        host.Ripples.Trigger(
            new ComponentId(focusedNode.ComponentId),
            focusedNode.StableKey,
            0.5f,
            0.5f,
            maxRadius,
            startHeld: false,
            host);
    }

    private static void BuildParentTable(ReadOnlySpan<ElementNode> nodes, Span<uint> parents)
    {
        parents.Fill(ElementNode.NoneIndex);
        for (int i = 0; i < nodes.Length; i++)
        {
            uint child = nodes[i].FirstChildIndex;
            while (child != ElementNode.NoneIndex && child < (uint)nodes.Length)
            {
                parents[(int)child] = (uint)i;
                child = nodes[(int)child].NextSiblingIndex;
            }
        }
    }
}
