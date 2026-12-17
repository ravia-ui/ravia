namespace Ravia.WebGpu;

/// <summary>
/// Read-only settled layout snapshot for an active node carrying an explicit accessibility label
/// (<c>AriaLabel</c>), used by on-demand HTML ↔ WebGPU parity verification.
/// </summary>
/// <param name="Label">Explicit <c>AriaLabel</c> recorded in <see cref="ComponentHost.AccessibilityMetadata"/>.</param>
/// <param name="X">Logical X coordinate in canvas space (already scroll-offset-adjusted).</param>
/// <param name="Y">Logical Y coordinate in canvas space (already scroll-offset-adjusted).</param>
/// <param name="Width">Computed logical width in points.</param>
/// <param name="Height">Computed logical height in points.</param>
public readonly record struct WebGpuLabeledLayoutBox(
    string Label,
    float X,
    float Y,
    float Width,
    float Height);

public sealed partial class RaviaWebGpuHost
{
    /// <summary>
    /// Number of GPU primitive instances emitted during the most recent frame pass.
    /// </summary>
    public int InstanceCount => _emitter.Instances.Length;

    /// <summary>
    /// Copies settled <see cref="WebGpuLabeledLayoutBox"/> records for all active non-hidden nodes that carry
    /// an explicit <c>AriaLabel</c> into <paramref name="destination"/> (strictly on-demand; never called
    /// inside steady-state <see cref="RenderFrame"/>).
    /// </summary>
    /// <param name="destination">Caller-provided span receiving up to <c>destination.Length</c> entries.</param>
    /// <param name="totalCount">Total number of labeled active nodes found (may exceed <paramref name="destination"/> length).</param>
    /// <returns>The number of entries written into <paramref name="destination"/>.</returns>
    public int CopyLabeledLayoutBoxes(Span<WebGpuLabeledLayoutBox> destination, out int totalCount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        totalCount = 0;
        if (!_hasMountedRoot)
        {
            return 0;
        }

        ReadOnlySpan<ElementNode> nodes = _arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = _arena.ActiveLayoutBoxes;
        int count = Math.Min(nodes.Length, boxes.Length);
        int written = 0;

        for (int i = 0; i < count; i++)
        {
            if ((nodes[i].Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if (!_componentHost.AccessibilityMetadata.TryGetNodeMetadata((uint)i, out NodeMetadataSnapshot meta) ||
                string.IsNullOrEmpty(meta.Label))
            {
                continue;
            }

            totalCount++;
            if (written < destination.Length)
            {
                LayoutBox box = boxes[i];
                destination[written++] = new WebGpuLabeledLayoutBox(
                    meta.Label,
                    box.X,
                    box.Y,
                    box.Width,
                    box.Height);
            }
        }

        return written;
    }
}
