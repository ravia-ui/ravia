using Ravia.Gpu;
using Ravia.WebGpu;

namespace Ravia.Tests.WebParity;

/// <summary>
/// Headless Tier-1 differential comparator running identical <see cref="FrameArena"/> trees through
/// native <see cref="RaviaGpuContext.ComputeLayout"/> (<c>taffy</c>) and <see cref="WebGpuFlexLayout.ComputeLayout(FrameArena)"/>.
/// </summary>
internal static partial class WebLayoutDifferentialAssert
{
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
}
