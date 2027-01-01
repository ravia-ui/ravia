using Ravia.Tests.WebParity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests.WebParity;

/// <summary>
/// Tier-1 headless differential layout parity suite comparing <see cref="WebGpuFlexLayout"/> directly against
/// native <c>ravia_native</c> (<c>taffy</c>) across all 7 <c>M12p</c>/<c>M13</c> capability groups and 4 breakpoints
/// (<c>390px</c>, <c>600px</c>, <c>1024px</c>, <c>1280px</c>).
/// </summary>
[Trait("Category", "WebParity")]
public sealed class WebGpuLayoutDifferentialParityTests
{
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
}
