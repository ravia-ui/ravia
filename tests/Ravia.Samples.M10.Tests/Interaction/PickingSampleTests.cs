using Ravia.Samples.M10.Shared;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Samples.M10.Tests.Interaction;

public sealed class PickingSampleTests
{
    [Fact]
    public void SceneSetupPicksAndReturnsToIdle()
    {
        var page = new InteractivePicking();
        long baseline = F3Admission.Interaction.Used;
        using (var rig = new CanvasTestRig<InteractivePicking>(page, 480, 640))
        {
            try
            {
                _ = rig.RunUntilIdle();
                Assert.Equal("Cast a ray through the center of the view", page.Status);
                page.Pick();
                Assert.StartsWith("Sphere hit", page.Status);
                page.Toggle();
                Assert.Equal("Layer 0 disabled · no hit", page.Status);
                page.Toggle();
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    page.Pick();
                    return page.Status.EndsWith("BVH", StringComparison.Ordinal);
                }, TimeSpan.FromSeconds(5)));
                page.Toggle();
                Assert.Equal("Layer 0 disabled · no hit", page.Status);
                page.Toggle();
                Assert.Equal("Sphere hit · BVH", page.Status);
                var sphere = Assert.IsType<Mesh>(page.State!.Scene.Children[0]);
                sphere.Geometry.GetAttribute("position")!.NeedsUpdate = true;
                page.Pick();
                Assert.Equal("Sphere hit · exact", page.Status);
                _ = rig.RunUntilIdle();
                Assert.True(rig.IsIdle);
            }
            finally
            {
                rig.Harness.Scene.UnmountScene();
            }
        }

        Assert.Equal(baseline, F3Admission.Interaction.Used);
        GC.KeepAlive(page);
    }
}
