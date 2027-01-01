using Ravia.Samples.M15.LaneA;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM15OwnershipAndFragmentsTests
{
    [Fact]
    public void LaneAShowcasePage_PublicApiOwnershipReorderFaultRecovery_And_ZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneAShowcasePage();
        ComponentId pageId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in empty, host);
            host.RenderRoot(ref fb, pageId);
            host.PruneUnvisitedChildren();
        }

        // Initial render: verify owner trace across page, card fragment, restored card, and item 101 template.
        RenderFrame();
        Assert.Equal(pageId, page.LastPageOwner);
        Assert.Equal(pageId, page.LastCardFragmentOwner);
        Assert.Equal(10u, page.LastCardFragmentScope);
        Assert.NotEqual(pageId, page.LastCardOwnerAfterFragment);
        Assert.True(page.LastCardOwnerAfterFragment.IsValid);
        Assert.Equal(pageId, page.LastItem101Owner);
        Assert.Equal(RaviaKeys.Combine(20u, 101u), page.LastItem101Scope);
        ComponentId initialEditorId = page.LastItem101EditorId;
        Assert.True(host.IsMounted(initialEditorId));

        // Click parent-owned card button, item actions, and swap order -> mounted editor ID stays intact.
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.CardActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.Item101ActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.Item102ActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.SwapOrderButtonKey)));
        Assert.Equal(1, page.ParentCardClicks);
        Assert.Equal(1, page.Item101Clicks);
        Assert.Equal(1, page.Item102Clicks);
        Assert.Equal(102u, page.FirstItemId);

        RenderFrame();
        Assert.Equal(initialEditorId, page.LastItem101EditorId);
        Assert.True(host.IsMounted(initialEditorId));

        // Trigger simulated fragment fault, render ErrorBoundary fallback, then recover via parent-owned button.
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.ToggleFaultButtonKey)));
        Assert.True(page.IsFaultActive);
        RenderFrame();
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.RecoverActionResolvedKey)));
        Assert.False(page.IsFaultActive);
        RenderFrame();

        // Steady-state 0 B GC verification on the public non-friend showcase.
        for (int i = 0; i < 8; i++)
        {
            RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
