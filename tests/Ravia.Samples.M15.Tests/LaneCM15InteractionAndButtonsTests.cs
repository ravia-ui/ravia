using Ravia.Samples.M15.LaneC;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15InteractionAndButtonsTests
{
    [Fact]
    public void LaneCShowcasePage_RendersAndDispatchesCleanly_OwnedAndRejectsOwnerless()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneCShowcasePage();
        ComponentId id = host.MountRoot(page);
        InteractionSnapshot empty = default;

        // 1. Owned root path via host.RenderRoot (establishes OwnerId == id).
        FrameBuilder bRoot = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        host.RenderRoot(ref bRoot, id);
        Assert.False(page.LastHadDuplicateTarget);
        Assert.True(bRoot.NodeCount > 0u);

        // Dispatch counter, stepper, disabled-sample (ignored while disabled), toggle, and duplicate demo.
        var clickCounter = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.CounterKey);
        var clickUp = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.StepUpKey);
        var clickDown = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.StepDownKey);
        var clickDisabled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.DisabledSampleKey);
        var clickToggleDisabled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleDisabledKey);
        var clickToggleDup = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleDuplicateDemoKey);

        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickCounter));
        Assert.Equal(1, page.Counter);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickUp));
        Assert.Equal(11, page.StepperValue);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDown));
        Assert.Equal(10, page.StepperValue);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDisabled));
        Assert.Equal(0, page.DisabledSampleClicks);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDisabled));
        Assert.False(page.SampleDisabled);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDisabled));
        Assert.Equal(1, page.DisabledSampleClicks);

        // Toggle duplicate demo on -> TryFindDuplicateTarget detects ToggleDuplicateDemoKey.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));
        FrameBuilder bDupRoot = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        host.RenderRoot(ref bDupRoot, id);
        Assert.True(page.LastHadDuplicateTarget);
        Assert.Equal(id, page.LastDuplicateDiagnostic.OwnerId);
        Assert.Equal(LaneCShowcasePage.ToggleDuplicateDemoKey, page.LastDuplicateDiagnostic.StableKey);

        // Toggle duplicate demo off.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));

        // 2. Direct RenderOwned path exercises live GetInteraction + Button overloads under hover snapshot.
        var hoverUpSnap = new InteractionSnapshot(
            hoveredComponentId: id.Value,
            hoveredStableKey: LaneCShowcasePage.StepUpKey,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: 0u,
            focusedStableKey: 0u);
        FrameBuilder bOwned = arena.BeginFrame(800f, 500f, 1f, in hoverUpSnap, host);
        bOwned.RenderOwned(page, id);
        Assert.False(page.LastHadDuplicateTarget);
        Assert.True(bOwned.NodeCount > 0u);

        // Toggle duplicate demo on in owned mode.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));
        FrameBuilder bOwnedDup = arena.BeginFrame(800f, 500f, 1f, in hoverUpSnap, host);
        bOwnedDup.RenderOwned(page, id);
        Assert.True(page.LastHadDuplicateTarget);
        Assert.Equal(id, page.LastDuplicateDiagnostic.OwnerId);
        Assert.Equal(LaneCShowcasePage.ToggleDuplicateDemoKey, page.LastDuplicateDiagnostic.StableKey);

        // 3. Direct ownerless Render(ref b) outside an owner scope throws InvalidOperationException.
        FrameBuilder bUnowned = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        Assert.Equal(ComponentId.None, bUnowned.OwnerId);
        bool threwOwnerless = false;
        try
        {
            page.Render(ref bUnowned);
        }
        catch (InvalidOperationException)
        {
            threwOwnerless = true;
        }

        Assert.True(threwOwnerless);
    }
}
