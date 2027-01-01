using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SurfaceMacRecoveryTests
{
    [Fact]
    public void MetalAlphaFollowsConfiguredSurfaceDuringIsolationAndPlacementAfterRelease()
    {
        Assert.True(MetalLayerPolicy.ResolveAlpha(true, true, false));
        Assert.False(MetalLayerPolicy.ResolveAlpha(true, false, true));
        Assert.False(MetalLayerPolicy.ResolveAlpha(false, true, false));
        Assert.True(MetalLayerPolicy.ResolveAlpha(false, true, true));
    }
}
