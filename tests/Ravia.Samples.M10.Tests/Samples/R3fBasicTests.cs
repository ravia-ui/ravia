using Ravia.Host;
using Ravia.Samples.M10.Shared;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>The M10 R3F basic route (plan F1c C11): two declarative spinning boxes, buttons, Always ↔ Demand.</summary>
public sealed class R3fBasicTests
{
    [Fact]
    public void Page_SpinsBothBoxes_AndDrawsOrange()
    {
        var page = new R3fBasic();
        using var rig = new CanvasTestRig<R3fBasic>(page, 800, 600);
        for (int i = 0; i < 5; i++)
        {
            _ = rig.Frame();
        }

        global::Ravia.Three.Components.ThreeState state = page.Canvas!.State!;
        Assert.Equal(5, state.Scene.Children.Count);
        Assert.True(page.Left!.Spins >= 3);
        Assert.Equal(page.Left.Spins, page.Right!.Spins);
        Assert.True(state.Scene.Children[3].Rotation.X > 0);
        Assert.Equal(2, state.Renderer.Info.Render.DrawCalls);

        int orange = 0;
        byte[] pixels = rig.Harness.Pixels;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            orange += pixels[i] > 200 && pixels[i + 1] is > 120 and < 200 && pixels[i + 2] < 60 ? 1 : 0;
        }

        var histogram = new Dictionary<int, int>();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int key = (pixels[i] << 16) | (pixels[i + 1] << 8) | pixels[i + 2];
            histogram[key] = histogram.GetValueOrDefault(key) + 1;
        }

        string top = string.Join(",", histogram.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key:x6}:{kv.Value}"));
        Assert.True(orange > 500, $"orange pixels: {orange}; top {top}");
    }

    [Fact]
    public void Buttons_ScaleAndRecolourTheBoxes()
    {
        var page = new R3fBasic();
        using var rig = new CanvasTestRig<R3fBasic>(page, 800, 600);
        _ = rig.Frame();
        var left = (Mesh)page.Canvas!.State!.Scene.Children[3];
        page.ToggleLeftActive();
        page.ToggleLeftHovered();
        _ = rig.Frame();
        _ = rig.Frame();
        Assert.Equal(new Vector3(1.5f, 1.5f, 1.5f), left.Scale);
        Assert.Equal(new Color("hotpink"), ((MeshStandardMaterial)left.Material).Color);
        page.ToggleLeftActive();
        _ = rig.Frame();
        Assert.Equal(new Vector3(1, 1, 1), left.Scale);
    }

    [Fact]
    public void Pause_SwitchesToDemand_AndIdles()
    {
        var page = new R3fBasic();
        using var rig = new CanvasTestRig<R3fBasic>(page, 800, 600);
        _ = rig.Frame();
        _ = rig.Frame();
        page.TogglePaused();
        _ = rig.RunUntilIdle();
        Assert.True(page.Paused);
        Assert.True(rig.IsIdle);
        long spins = page.Left!.Spins;
        page.ToggleRightHovered();
        _ = rig.RunUntilIdle();
        Assert.Equal(spins + 1, page.Left.Spins);
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }

    [Fact]
    public void Routes_ShowTheR3fBasicPage()
    {
        var routes = new M10Routes();
        using var rig = new CanvasTestRig<M10Routes>(routes, 320, 240);
        routes.ShowR3fBasic();
        _ = rig.Frame();
        Assert.True(routes.ShowsR3fBasic);
    }
}
