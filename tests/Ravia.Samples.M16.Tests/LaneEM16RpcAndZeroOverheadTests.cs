using Acme.Controls;
using Ravia.Samples.M16.LaneE;
using Xunit;

namespace Ravia.Samples.M16.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEM16RpcAndZeroOverheadTests
{
    [Fact]
    public void E9a_MF6_LaneEShowcasePage_InteractiveTogglesSyncAndZeroGcRender()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Default);

        var page = new LaneEShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
            Assert.True(fb.NodeCount > 0u);
        }

        RenderOnce();
        Assert.Equal(0, page.SelectedSystemIndex); // Synced with host Default

        // Shell switches host to Glass -> LaneEShowcasePage syncs once to Glass
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        RenderOnce();
        Assert.Equal(1, page.SelectedSystemIndex);

        // Local click selects Compact -> stays Compact on subsequent frames (host still Glass, must NOT clobber!)
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemCompactKey));
        RenderOnce();
        Assert.Equal(2, page.SelectedSystemIndex);
        RenderOnce();
        Assert.Equal(2, page.SelectedSystemIndex);

        // Toggle Glass + editor + primary + px-5 + border-0+glass-none + Unstyled + StripDebug
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemGlassKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleEditorScopeKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePrimaryVariantKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePx5Key));
        RenderOnce();
        Assert.True(page.UseEditorScope);
        Assert.True(page.UsePrimaryVariant);
        Assert.True(page.UseLocalPx5);
        Assert.True(page.CachedLineCount > 0);

        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleClearInnerShadowKey));
        RenderOnce();
        Assert.True(page.UseClearInnerShadow);
        Assert.False(page.UseClearGlassAndBorder);

        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleClearGlassBorderKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleUnstyledKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleStripDebugKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleReducedTranspCpuKey));
        RenderOnce();
        Assert.True(page.UseClearGlassAndBorder);
        Assert.True(page.UseUnstyled);
        Assert.True(page.StripDebugMetadata);

        // Warm steady-state render -> strictly 0 B GC!
        for (int i = 0; i < 4; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOnce();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOnce();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
