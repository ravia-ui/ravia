using System.Runtime.CompilerServices;

namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    /// <summary>MSAA sample count of multisampled viewports (<see cref="GpuViewportOptions.SampleCount"/> <c>4</c>).</summary>
    internal const uint MsaaSampleCount = 4;

    private static void ComputePhysicalContentDimensions(
        in Style style,
        in LayoutBox layoutBox,
        float dpiScale,
        uint maxTextureDim,
        out uint physWidth,
        out uint physHeight,
        out float contentLogicalWidth,
        out float contentLogicalHeight)
    {
        float borderLogical = FiniteNonNeg(style.BorderWidth);
        float padLeft = FiniteNonNeg(style.Padding.Left) + borderLogical;
        float padRight = FiniteNonNeg(style.Padding.Right) + borderLogical;
        float padTop = FiniteNonNeg(style.Padding.Top) + borderLogical;
        float padBottom = FiniteNonNeg(style.Padding.Bottom) + borderLogical;

        contentLogicalWidth = layoutBox.Width - (padLeft + padRight);
        contentLogicalHeight = layoutBox.Height - (padTop + padBottom);
        if (contentLogicalWidth <= 0f || contentLogicalHeight <= 0f || !float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            physWidth = 0;
            physHeight = 0;
            return;
        }

        var contentBox = new LayoutBox(
            layoutBox.X + padLeft,
            layoutBox.Y + padTop,
            contentLogicalWidth,
            contentLogicalHeight,
            layoutBox.ContentWidth,
            layoutBox.ContentHeight);

        bool noSnap = (style.Flags & StyleFlags.ActiveMotionNoSnap) != 0;
        PhysicalRect snapped = HiDpiSnap.SnapRect(contentBox, dpiScale, noSnap);
        float roundedW = MathF.Round(snapped.Width, MidpointRounding.AwayFromZero);
        float roundedH = MathF.Round(snapped.Height, MidpointRounding.AwayFromZero);
        if (!float.IsFinite(roundedW) || !float.IsFinite(roundedH) || roundedW < 1f || roundedH < 1f)
        {
            physWidth = 0;
            physHeight = 0;
            return;
        }

        physWidth = (uint)Math.Clamp((long)roundedW, 1L, maxTextureDim);
        physHeight = (uint)Math.Clamp((long)roundedH, 1L, maxTextureDim);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FiniteNonNeg(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    /// <summary>
    /// Resident VRAM bytes of a slot backing, mirroring native <c>viewport_backing_bytes</c>: the composited
    /// <c>Rgba8Unorm</c> texture, plus the 4× MSAA color attachment, plus a depth attachment at the slot's
    /// sample count. External backings are accounted natively and estimate to <c>0</c>.
    /// </summary>
    internal static ulong EstimateSlotBytes(uint widthPx, uint heightPx, in GpuViewportOptions options)
    {
        if ((options.Flags & GpuViewportFlags.ExternalBacking) != 0)
        {
            return 0UL;
        }

        ulong pixels = (ulong)widthPx * heightPx;
        ulong samples = options.SampleCount >= MsaaSampleCount ? MsaaSampleCount : 1UL;
        ulong colorBytes = pixels * 4UL;
        ulong msaaBytes = samples > 1 ? pixels * 4UL * samples : 0UL;
        ulong depthBytes = options.DepthFormat == GpuViewportDepthFormat.Depth24Plus ? pixels * 4UL * samples : 0UL;
        return colorBytes + msaaBytes + depthBytes;
    }

    private static bool CanFitDesiredResize(
        in GpuViewportStats stats,
        in GpuViewportSlotTable.ViewportSlot slot)
    {
        if (slot.DesiredWidthPx == 0 || slot.DesiredHeightPx == 0)
        {
            return false;
        }

        ulong currentBytes = (slot.TexturePurged || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0)
            ? 0UL
            : EstimateSlotBytes(slot.AllocatedWidthPx, slot.AllocatedHeightPx, in slot.Options);
        ulong desiredBytes = EstimateSlotBytes(slot.DesiredWidthPx, slot.DesiredHeightPx, in slot.Options);
        ulong otherBytes = stats.ResidentBytes > currentBytes ? stats.ResidentBytes - currentBytes : 0UL;
        return desiredBytes <= stats.BudgetBytes && otherBytes <= stats.BudgetBytes - desiredBytes;
    }
}
