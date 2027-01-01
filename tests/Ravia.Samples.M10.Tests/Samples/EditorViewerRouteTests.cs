using System.Runtime.CompilerServices;
using Ravia.Controls;
using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Tests.Interaction;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>Route 304: the editor sample from its toolbar.</summary>
public sealed class EditorViewerRouteTests : IDisposable
{
    private readonly RaviaTestHost _host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640, EnableGpuRendering = true });

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task EveryButtonDoesWhatItSays()
    {
        long retained = Ravia.Three.Loaders.AssetWorker.Retained.Used;
        await Open();
        foreach (string tool in new[] { "Turn", "Resize", "Drag", "Move" })
        {
            await Use(tool);
            Assert.NotNull(await _host.FindByTextAsync(tool));
            await Expect(tool == "Drag" ? "Drag any part." : "Select a part");
        }

        await Choose("Look around");
        await Expect("Looking around with the mouse works on macOS only.");
        await _host.ShowPageAsync("seams");
        Step(2);
        Assert.Equal(retained, Ravia.Three.Loaders.AssetWorker.Retained.Used);
    }

    /// <summary>The panel is a model of several meshes. It must stay in one piece, and Reset must bring part and camera back.</summary>
    [Fact]
    public async Task ADraggedModelStaysWholeAndResetBringsEverythingBack()
    {
        await Open();
        UiPoint cube = await Find("Red cube"), panel = await Find("Imported panel");
        await Use("Drag");
        await _host.DragAsync(panel, new UiPoint(panel.X - 60, panel.Y - 60));
        await Expect("Imported panel at");
        await _host.DragAsync(cube, new UiPoint(cube.X - 40, cube.Y - 40));
        await Expect("Red cube at");

        // The nearest part wins: a cube in front of the panel, not the panel behind it.
        await Choose("Reset");
        await _host.DragAsync(new UiPoint(cube.X + 10, cube.Y + 10), panel);
        await _host.DragAsync(panel, new UiPoint(panel.X, panel.Y + 40));
        await Expect("Red cube at");
        await Choose("Reset");
        await Expect("Drag any part.");
        await Use("Move");
        await Selects(panel, "Imported panel");

        // Over the top with Trackball, then back to Orbit: the camera is tilted until Reset.
        await Choose("Trackball camera");
        UiRect view = (await _host.FindByKeyAsync("editor-canvas"))!.Bounds;
        await _host.DragAsync(new UiPoint(view.X + 20, view.Y + 20), new UiPoint(view.X + 90, view.Y + view.Height - 20));
        Step(120);
        await Choose("Trackball camera");
        await Choose("Reset");
        await Selects(cube, "Red cube");
        await Selects(panel, "Imported panel");
    }

    /// <summary>Every entry switches to its own tool, whichever was in use before.</summary>
    [Fact]
    public async Task EachEntryUsesItsTool()
    {
        var page = new EditorViewer();
        using var host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640, EnableGpuRendering = true });
        foreach ((int tool, TransformMode mode, bool drag) in new[]
        {
            (1, TransformMode.Rotate, false), (2, TransformMode.Scale, false), (3, TransformMode.Translate, true), (0, TransformMode.Translate, false)
        })
        {
            await host.PickAsync("editor-tool", tool);
            Assert.Equal((mode, drag), (ModeOf(page), DraggingOf(page)));
        }

        // One at a time, so that two mixed-up options cannot hide each other.
        string[] options = ["Own axes", "Steps", "Trackball camera"];
        foreach (bool on in new[] { true, false })
        {
            for (int i = 0; i < options.Length; i++)
            {
                await Choose(host, options[i]);
                bool[] expected = [.. options.Select((_, n) => n <= i ? on : !on)];
                Assert.Equal(expected, new[] { SpaceOf(page) == TransformSpace.Local, SnapOf(page), TrackballOf(page) });
                Assert.Equal(expected, OptionsOf(page)[..3].Select(o => o.Icon == RaviaIcon.Check));
            }
        }
    }

    /// <summary>The Options button keeps the focus, so without a guard the space bar would open the menu under a hidden cursor.</summary>
    [Fact]
    public async Task TheMenuStaysClosedWhileTheMouseIsCaptured()
    {
        var pointer = new FakePointer();
        ComponentsOf(_host).RelativePointer = pointer;
        await Open();
        await Choose("Look around");
        await Expect("Move the mouse to look around.");
        await _host.SendKeyAsync(KeyCode.Space);
        Step(20);
        Assert.Null(await _host.FindByTextAsync("Own axes"));

        pointer.Lose();
        Step(2);
        await _host.SendKeyAsync(KeyCode.Space);
        Step(20);
        Assert.NotNull(await _host.FindByTextAsync("Own axes"));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_componentHost")]
    private static extern ref ComponentHost ComponentsOf(RaviaTestHost host);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_options")]
    private static extern ref RaviaMenuItem[] OptionsOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Mode")]
    private static extern TransformMode ModeOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_space")]
    private static extern ref TransformSpace SpaceOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_snap")]
    private static extern ref bool SnapOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackball")]
    private static extern ref bool TrackballOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Dragging")]
    private static extern bool DraggingOf(EditorViewer page);

    /// <summary>The panel arrives late. A part that was moved before then stays where it was put.</summary>
    [Fact]
    public void TheLatePanelLeavesMovedPartsAlone()
    {
        var page = new EditorViewer();
        using var host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640, EnableGpuRendering = true });
        Assert.Null(PanelOf(page));
        Object3D cube = CubesOf(page)[2];
        cube.Position = new(1, 2, 3);
        for (int i = 0; i < 500 && PanelOf(page) == null; i++)
        {
            _ = host.AdvanceTime(1f / 60);
            Thread.Sleep(2);
        }

        Assert.NotNull(PanelOf(page));
        Assert.Equal(new Vector3(1, 2, 3), cube.Position);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_panel")]
    private static extern ref Ravia.Three.Addons.Loaders.GltfScene? PanelOf(EditorViewer page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_cubes")]
    private static extern ref Object3D[] CubesOf(EditorViewer page);

    private async Task Open()
    {
        await _host.ShowPageAsync("editor");
        await Expect("Select a part");
        Load();
    }

    /// <summary>Gives the model time to arrive.</summary>
    private void Load()
    {
        for (int i = 0; i < 200; i++)
        {
            Step(1);
            Thread.Sleep(2);
        }
    }

    private void Step(int frames)
    {
        for (int i = 0; i < frames; i++) _ = _host.AdvanceTime(1f / 60);
    }

    private Task Use(string tool) => _host.PickAsync("editor-tool", Array.IndexOf(["Move", "Turn", "Resize", "Drag"], tool));

    private Task Choose(string option) => Choose(_host, option);

    private static async Task Choose(RaviaTestHost host, string option)
    {
        await host.TapAsync(UiTarget.ByKey("editor-options"));
        for (int i = 0; i < 20; i++) _ = host.AdvanceTime(1f / 60);
        await host.TapAsync(UiTarget.ByText(option));
        for (int i = 0; i < 30; i++) _ = host.AdvanceTime(1f / 60);
    }

    private async Task<string?> Text(string key) => (await _host.FindByKeyAsync(key))?.Text;

    private async Task Expect(string start)
    {
        Step(2);
        string? actual = await Text("editor-status");
        Assert.True(actual?.StartsWith(start, StringComparison.Ordinal), $"expected '{start}', got '{actual}'");
    }

    private async Task Selects(UiPoint at, string part)
    {
        // Whatever is selected has handles, which would take the tap.
        await Choose("Reset");
        await _host.TapAsync(UiTarget.At(at.X, at.Y));
        await Expect(part + " selected");
    }

    /// <summary>Taps its way over the view until a part answers.</summary>
    private async Task<UiPoint> Find(string part)
    {
        UiRect view = (await _host.FindByKeyAsync("editor-canvas"))!.Bounds;
        for (float y = view.Y + (view.Height * .3f); y < view.Y + (view.Height * .7f); y += 12)
        {
            for (float x = view.X + (view.Width * .25f); x < view.X + (view.Width * .8f); x += 16)
            {
                var at = new UiPoint(x, y);
                await _host.TapAsync(UiTarget.At(at.X, at.Y));
                Step(1);
                if (await Text("editor-status") != part + " selected")
                {
                    if ((await Text("editor-status"))!.EndsWith("selected", StringComparison.Ordinal)) await Choose("Reset");
                    continue;
                }

                await Choose("Reset");
                return at;
            }
        }

        throw new InvalidOperationException(part + " not found");
    }
}
