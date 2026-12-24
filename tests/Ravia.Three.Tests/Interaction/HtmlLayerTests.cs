using Ravia.Host;
using Ravia.Three.Components;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 2 (wrapper and lifecycle) and 5 (who owns the state inside a label).</summary>
public sealed class HtmlLayerTests
{
    private static int Viewer(LabelRig rig)
    {
        int node = rig.Node("viewer");
        Assert.True(node >= 0);
        return node;
    }

    [Fact]
    public void CanvasWithoutLabelsIsUnchanged()
    {
        using var rig = new LabelRig(static p => { p.ShowA = false; p.PumpLabel = null; });
        Assert.Equal(ElementKind.GpuViewport, rig.Arena.ActiveNodes[Viewer(rig)].Kind);
        Assert.Null(rig.State.Overlay);
        var view = Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), n => n.Label == "Parts viewer");
        Assert.Equal((uint)Viewer(rig), view.ArenaNodeIndex);
    }

    [Fact]
    public void FirstLabelWrapsOnceAndStaysWrapped()
    {
        using var rig = new LabelRig(static p => { p.ShowA = false; p.PumpLabel = null; });
        ThreeView view = rig.State.View!;
        ComponentId id = view.Id;
        ThreeState state = rig.State;
        LayoutBox before = rig.View;
        (int, uint) device = (view.Attachments, state.Renderer.ResyncEpoch);
        rig.Set(static p => p.ShowA = true);
        Assert.True(rig.Shows("label-a"));
        Assert.Equal(ElementKind.Container, rig.Arena.ActiveNodes[Viewer(rig)].Kind);
        for (int i = 0; i < 10; i++)
        {
            rig.Set(p => p.ShowA = !p.ShowA);
            Assert.Equal(ElementKind.Container, rig.Arena.ActiveNodes[Viewer(rig)].Kind);
            Assert.Equal(i % 2 == 1, rig.Shows("label-a"));
            Assert.Equal(i % 2 == 1 ? 1 : 0, state.Overlay!.HtmlCount);
        }

        Assert.Same(view, rig.State.View);
        Assert.Equal(id, view.Id);
        Assert.Equal(before, rig.View);
        // The same viewport slot throughout: never detached, no device reset.
        Assert.Equal(device, (view.Attachments, state.Renderer.ResyncEpoch));
        Assert.Equal(1u, state.Renderer.Info.Memory.Geometries);
    }

    [Fact]
    public void WrapperTakesTheOuterStyleAndIgnoresPaddingLikeTheViewport()
    {
        using var plain = new LabelRig(static p => { p.ShowA = false; p.PumpLabel = null; p.Padded = true; });
        LayoutBox before = plain.View;
        plain.Set(static p => p.ShowA = true);
        LayoutBox after = plain.View;
        Assert.Equal((before.X, before.Y, before.Width, before.Height), (after.X, after.Y, after.Width, after.Height));
        Assert.Equal((80f, 70f), (plain.Label("label-a").X, plain.Label("label-a").Y));
    }

    [Fact]
    public void LabelNeverPaintsBeforeItIsPlaced()
    {
        using var rig = new LabelRig(static p => p.ShowA = false);
        rig.Page.Set(static p => p.ShowA = true);
        int seen = 0;
        for (int i = 0; i < 12; i++)
        {
            rig.Rig.Frame();
            var label = rig.Label("label-a");
            if (!label.Visible) continue;
            seen++;
            Assert.Equal((80f, 70f), (label.X, label.Y));
        }

        Assert.True(seen > 0);
    }

    [Fact]
    public void RemovingTheMeshOrTheCanvasLeavesNothingBehind()
    {
        using var rig = new LabelRig();
        Assert.True(rig.Shows("label-a"));
        var overlay = rig.State.Overlay!;
        Assert.Equal((1, 1), (overlay.HtmlCount, overlay.ProxyCount));
        rig.Set(static p => p.ShowPump = false);
        Assert.Equal((0, 0), (overlay.HtmlCount, overlay.ProxyCount));
        Assert.Equal(-1, rig.Node("label-a"));
        Assert.Null(rig.Proxy("Pump"));
        Assert.Equal(1, LabelBody.Unmounts);

        rig.Set(static p => p.ShowPump = true);
        Assert.True(rig.Shows("label-a"));
        rig.Set(static p => p.ShowCanvas = false);
        Assert.Equal((0, 0), (overlay.HtmlCount, overlay.ProxyCount));
        Assert.Equal(-1, rig.Node("label-a"));
        rig.Set(static p => p.ShowCanvas = true);
        Assert.True(rig.Shows("label-a"));
        rig.Rig.Harness.Scene.UnmountScene();
        Assert.Equal(LabelBody.Mounts, LabelBody.Unmounts);
    }

    [Fact]
    public void RemovedLabeledMeshDropsItsProxyWithoutOtherWork()
    {
        using var rig = new LabelRig(static p => p.ShowA = false);
        Assert.NotNull(rig.Proxy("Pump"));
        rig.Page.Set(static p => p.ShowPump = false);
        // Only the frames the canvas itself asks for.
        rig.Settle();
        Assert.Null(rig.Proxy("Pump"));
    }

    [Fact]
    public void AuthorClearingItsModelNeverRunsTheOldContent()
    {
        using var rig = new LabelRig(static p => { p.ShowPart = true; p.ShowA = false; });
        Assert.True(rig.Shows("part-label"));
        // The content dereferences the model, so running it once more after this throws.
        rig.Page.Part!.Set(null);
        rig.Rig.Frame();
        Assert.Equal(-1, rig.Node("part-label"));
        rig.Settle();
        Assert.Equal(-1, rig.Node("part-label"));
        rig.Page.Part.Set("part");
        rig.Settle();
        Assert.True(rig.Shows("part-label"));
        rig.Page.Part.Model = null;
        rig.Set(static p => p.ShowPart = false);
        Assert.Equal(-1, rig.Node("part-label"));
    }

    [Fact]
    public void ThePageClearingItsOwnModelNeverRunsTheOldContent()
    {
        using var rig = new LabelRig(static p => { p.ShowPageLabel = true; p.ShowA = false; });
        Assert.True(rig.Shows("page-label"));
        rig.Page.Set(static p => p.PageModel = null);
        rig.Rig.Frame();
        Assert.Equal(-1, rig.Node("page-label"));
        rig.Settle();
        Assert.Empty(LabelBody.Mounted);
    }

    [Fact]
    public void AFreedSlotServesAnotherAuthorWithoutRunningTheFirstOne()
    {
        using var rig = new LabelRig(static p => { p.ShowPart = true; p.ShowA = false; });
        var overlay = rig.State.Overlay!;
        int slot = overlay.HtmlOrder[0];
        uint sequence = overlay.Html[slot].Sequence;
        rig.Page.Part!.Set(null);
        rig.Settle();
        Assert.Equal(0, overlay.HtmlCount);
        // The first author's content would throw if it ran now.
        rig.Set(static p => p.ShowB = true);
        Assert.Equal(slot, overlay.HtmlOrder[0]);
        Assert.True(overlay.Html[slot].Sequence > sequence);
        Assert.Equal("b", Assert.Single(LabelBody.Mounted).Name);
        Assert.True(rig.Shows("label-b"));
    }

    [Fact]
    public void ALanguageSwitchReachesLabelsUnderASkippedPage()
    {
        LabelBody.ResetCounters();
        CultureProbe.Seen = null;
        using var rig = new Components.CanvasTestRig<MemoPage>(new MemoPage(), 200, 240) { UnmountOnDispose = true };
        var words = new RaviaLocalization("en");
        words.AddCulture("en", new Dictionary<string, string> { ["a"] = "a" }).AddCulture("pl", new Dictionary<string, string> { ["a"] = "b" });
        rig.Harness.Scene.Host.Localization = words;
        rig.Page.Scene!.Set(static p => p.ShowPart = p.Culture = true);
        rig.RunUntilIdle();
        Assert.Equal("en", CultureProbe.Seen);
        words.SetCulture("pl");
        rig.RunUntilIdle();
        Assert.Equal("pl", CultureProbe.Seen);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void AnOccludedLabelKeepsItsState()
    {
        using var rig = new LabelRig(static p => p.Occlude = true);
        LabelBody body = LabelBody.Find("a");
        Assert.True(rig.Shows("label-a"));
        rig.Set(static p => p.ShowBlocker = true);
        Assert.False(rig.Shows("label-a"));
        rig.Set(static p => p.ShowBlocker = false);
        Assert.True(rig.Shows("label-a"));
        Assert.Same(body, Assert.Single(LabelBody.Mounted));
        Assert.Equal(1, LabelBody.Mounts);
    }

    [Fact]
    public void LabelsKeepSeparateStateThroughEveryKindOfRender()
    {
        using var rig = new LabelRig(static p => { p.ShowB = true; p.ShowPart = true; });
        LabelBody a = LabelBody.Find("a"), b = LabelBody.Find("b"), part = LabelBody.Find("PART");
        Assert.Equal(3, LabelBody.Mounts);
        rig.Set(static _ => { });
        rig.Page.Part!.Rerender();
        rig.Settle();
        // Moving the camera re-renders only the label layer.
        rig.State.Camera.Position.X = .5f;
        rig.State.Invalidate();
        rig.Settle();
        Assert.NotEqual(80f, rig.Label("label-a").X);
        // Out of sight and back.
        rig.State.Camera.Position.Z = -5;
        rig.State.Invalidate();
        rig.Settle();
        Assert.False(rig.Shows("label-a"));
        rig.State.Camera.Position.Set(0, 0, 5);
        rig.State.Invalidate();
        rig.Settle();
        Assert.Equal((80f, 70f, true), (rig.Label("label-a").X, rig.Label("label-a").Y, rig.Shows("label-a")));
        Assert.Same(a, LabelBody.Find("a"));
        Assert.Same(b, LabelBody.Find("b"));
        Assert.Same(part, LabelBody.Find("PART"));
        Assert.Equal((3, 0), (LabelBody.Mounts, LabelBody.Unmounts));
    }

    [Fact]
    public void AReusedSlotStartsFresh()
    {
        using var rig = new LabelRig();
        int serial = LabelBody.Find("a").Serial;
        rig.Page.Set(static p => { p.ShowA = false; p.ShowB = true; });
        rig.Settle();
        Assert.Equal(-1, rig.Node("label-a"));
        LabelBody b = Assert.Single(LabelBody.Mounted);
        Assert.Equal("b", b.Name);
        Assert.NotEqual(serial, b.Serial);
        Assert.Equal((60f, 70f, true), (rig.Label("label-b").X, rig.Label("label-b").Y, rig.Shows("label-b")));
        rig.Set(static p => p.ShowA = true);
        Assert.Equal(3, LabelBody.Mounts);
        Assert.Equal(2, rig.State.Overlay!.HtmlCount);
    }

    [Fact]
    public void DepthOrderSwapsPaintOrderButNotState()
    {
        using var rig = new LabelRig(static p => { p.ShowA = false; p.Loop3 = 2; });
        int[] serials = [.. LabelBody.Mounted.Select(static m => m.Serial).Order()];
        Assert.Equal(2, serials.Length);
        // Row 1 is one unit nearer: it paints last.
        Assert.True(rig.Node("row-0") >= 0 && rig.Node("row-1") > rig.Node("row-0"));
        rig.Set(static p => p.SwapRows = true);
        Assert.True(rig.Node("row-1") >= 0 && rig.Node("row-0") > rig.Node("row-1"));
        Assert.Equal(serials, LabelBody.Mounted.Select(static m => m.Serial).Order());
        Assert.Equal((2, 0), (LabelBody.Mounts, LabelBody.Unmounts));
    }

    [Fact]
    public void StyleScopeAroundALabelReachesItsContent()
    {
        ScopeProbe.Seen = StyleScopeChain.Empty;
        using var rig = new LabelRig(static p => { p.ShowA = false; p.Scoped = true; });
        Assert.True(rig.Shows("scoped-label"));
        Assert.Equal(1, ScopeProbe.Seen.Count);
        Assert.Equal(StyleScopeId.FromName("labels"), ScopeProbe.Seen[0]);
    }

    [Fact]
    public void ExtraLabelsAreRefusedAndTakeOverFreedSlots()
    {
        LabelBody.ResetCounters();
        var page = new ManyLabels { Count = OverlayRegistry.HtmlLimit + 2 };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        var overlay = page.Canvas!.State!.Overlay!;
        Assert.Equal(OverlayRegistry.HtmlLimit, overlay.HtmlCount);
        Assert.True(overlay.Overflowed);
        Assert.Equal(OverlayRegistry.HtmlLimit, LabelBody.Mounted.Count);
        page.Set(static p => p.Skip = 3);
        rig.RunUntilIdle();
        Assert.Equal(OverlayRegistry.HtmlLimit - 1, overlay.HtmlCount);
        Assert.Equal(OverlayRegistry.HtmlLimit - 1, LabelBody.Mounted.Count);
        Assert.True(rig.IsIdle);
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }
}
