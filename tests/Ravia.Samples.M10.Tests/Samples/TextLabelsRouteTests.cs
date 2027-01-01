using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.SdfText;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>Route 305: words on turning boxes, a counter, other scripts, and one flat label.</summary>
public sealed class TextLabelsRouteTests
{
    [Fact]
    public void WordsAreDrawnAndSelectTheirBox()
    {
        var page = new TextLabels();
        using var rig = new CanvasTestRig<TextLabels>(page, 390, 700, textService: true) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        SdfTextStore store = page.Canvas!.State!.Texts!;
        Assert.InRange(store.TilesDrawn, 25, 60);
        Press("Valve");
        Assert.Contains(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Valve selected");
        int runs = store.Runs;
        Press("Add one");
        Assert.Equal(runs + 1, store.Runs); // only the counter changed
        if (Environment.GetEnvironmentVariable("RAVIA_WRITE_TEXT_ROUTE") is { Length: > 0 } target)
        {
            byte[] opaque = [.. rig.Harness.Pixels];
            for (int i = 3; i < opaque.Length; i += 4) opaque[i] = 255;
            new RgbaImage(390, 700, opaque).SavePng(target);
        }

        void Press(string label)
        {
            var node = Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), n => n.Label == label);
            Assert.True(rig.Controller.PerformAccessibilityPress(node.ComponentId, node.StableKey, node.EventSlotId));
            rig.RunUntilIdle();
        }
    }

    [Fact]
    public async Task TheRouteListsThePageAndItsButtonsWork()
    {
        var routes = new M10Routes();
        using var host = RaviaTestHost.Create(routes, new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640, EnableGpuRendering = true });
        routes.ShowTextLabels();
        for (int i = 0; i < 10; i++) _ = host.AdvanceTime(1f / 60);
        Assert.Equal("Nothing selected", (await host.FindByKeyAsync("text-status"))?.Text);
        await host.TapAsync(UiTarget.ByKey("text-turn"));
        for (int i = 0; i < 10; i++) _ = host.AdvanceTime(1f / 60);
        Assert.NotNull(await host.FindByTextAsync("Stop"));
        await host.TapAsync(UiTarget.ByKey("text-turn"));
        for (int i = 0; i < 10; i++) _ = host.AdvanceTime(1f / 60);
        Assert.NotNull(await host.FindByTextAsync("Turn"));
    }

    [Fact]
    public async Task TurnKeepsTurningUntilStopped()
    {
        var page = new TextLabels();
        using var host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 390, LogicalHeight = 700, EnableGpuRendering = true });
        for (int i = 0; i < 60; i++) _ = host.AdvanceTime(1f / 60);
        await host.TapAsync(UiTarget.ByKey("text-turn"));
        float previous = 0;
        for (int i = 0; i < 5; i++)
        {
            for (int k = 0; k < 6; k++) _ = host.AdvanceTime(1f / 60);
            float now = page.Machine!.Object.Rotation.Y;
            Assert.True(now > previous, $"step {i}: {previous} -> {now}");
            previous = now;
        }

        await host.TapAsync(UiTarget.ByKey("text-turn"));
        for (int i = 0; i < 6; i++) _ = host.AdvanceTime(1f / 60);
        float stopped = page.Machine!.Object.Rotation.Y;
        for (int i = 0; i < 30; i++) _ = host.AdvanceTime(1f / 60);
        Assert.Equal(stopped, page.Machine.Object.Rotation.Y);
    }
}
