using System.Diagnostics;
using Ravia.Host;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 8: labels and proxies on two copies of an imported glTF scene.</summary>
public sealed class ImportedLabelTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void LabelsOnClonesFollowTheModelsAndReleaseEverything(bool originalFirst, bool strip)
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        long interaction = F3Admission.Interaction.Used;
        LabelBody.ResetCounters();
        var page = new ImportedLabels();
        using (var rig = new Components.CanvasTestRig<ImportedLabels>(page, 300, 200))
        {
            rig.RunUntilIdle();
            for (int pass = 0; pass < 2; pass++)
            {
                var asset = strip ? SceneTests.LoadBytes(loop, "strip.gltf", ImportedCloneInteractionTests.Strip(false)) : SceneTests.Load(loop, "scene.glb");
                var clone = asset.Scene.Clone();
                page.Set(p => { p.First = asset.Scene; p.Second = clone; });
                rig.RunUntilIdle();
                var overlay = page.Canvas!.State!.Overlay!;
                Assert.Equal((2, 2), (overlay.HtmlCount, overlay.ProxyCount));
                Assert.Equal(2, LabelBody.Mounted.Count);
                var nodes = rig.Controller.BuildAccessibilityTree().Nodes.ToArray();
                var first = Assert.Single(nodes, static n => n.Label == "First");
                var second = Assert.Single(nodes, static n => n.Label == "Second");
                Assert.True(first.Bounds.Width > 0 && first.Bounds.X < second.Bounds.X);

                Assert.True(overlay.Html.Where(static s => s.Sequence != 0).All(static s => s.Drawn));
                Assert.Equal(2, overlay.HtmlCount);
                var places = overlay.Html.Where(static s => s.Sequence != 0).OrderBy(static s => s.Anchor.MatrixWorld.Elements[12]).Select(static s => s.DrawnPlace.X).ToArray();
                Assert.InRange(places[0], first.Bounds.X, first.Bounds.X + first.Bounds.Width);
                Assert.InRange(places[1], second.Bounds.X, second.Bounds.X + second.Bounds.Width);
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 500; i++) overlay.Update();
                output.WriteLine($"H12 update {Stopwatch.GetElapsedTime(start).TotalMilliseconds / 500:F4} ms per canvas frame (imported, 2 Html, 2 Occlude, 2 proxies)");

                page.Clicks.Clear();
                Assert.True(rig.Controller.PerformAccessibilityPress(second.ComponentId, second.StableKey, second.EventSlotId));
                Assert.Same(clone, Assert.Single(page.Clicks));

                page.Set(p => { if (originalFirst) p.First = null; else p.Second = null; });
                rig.RunUntilIdle();
                if (originalFirst) asset.Dispose();
                else clone.Dispose();
                Assert.Equal((1, 1), (overlay.HtmlCount, overlay.ProxyCount));
                Assert.Equal(originalFirst ? "second" : "first", Assert.Single(LabelBody.Mounted).Name);
                page.Set(static p => p.First = p.Second = null);
                rig.RunUntilIdle();
                asset.Dispose();
                clone.Dispose();
                Assert.Equal((0, 0), (overlay.HtmlCount, overlay.ProxyCount));
                Assert.Equal(retained, AssetWorker.Retained.Used);
                rig.RunUntilIdle();
                Assert.True(rig.IsIdle);
                Assert.Equal(FrameStepKind.Idle, rig.Frame());
            }

            rig.Harness.Scene.UnmountScene();
        }

        Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used == interaction, TimeSpan.FromSeconds(5)));
    }
}
