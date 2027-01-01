using Ravia.Testing;
using Ravia.Tests;
using Xunit;
using static Ravia.Tests.M5b1GesturesAndDndTestsSupport;

namespace Ravia.Tools.Tests;

public sealed class M5b1GesturesAndDndTests
{
    [Fact]
    public async Task RemoteDriver_PinchAsync_WorksForBothPointerAndTouchModalities_AndDragChannelEdgeCases()
    {
        var page = new GestureAndNestedScrollPage();
        await using DiagnosticsLoopbackRig<GestureAndNestedScrollPage> rig = await DiagnosticsLoopbackRig<GestureAndNestedScrollPage>.StartAsync(
            () => page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        await using Ravia.Diagnostics.RaviaRemoteDriver remote = await Ravia.Diagnostics.RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // Pointer modality pinch over HTTP RPC (multiplicative ScaleDelta product == 1.5x).
        await remote.SetViewportAsync(400f, 300f, modality: InputModality.Pointer);
        await remote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 1.5f, steps: 4);
        Assert.True(page.PinchStartCount >= 1);
        Assert.InRange(page.LastPinchScale, 1.45f, 1.55f);

        // Touch modality 2-finger pinch over HTTP RPC (multiplicative ScaleDelta product == 0.7x).
        await remote.SetViewportAsync(400f, 300f, modality: InputModality.Touch);
        await remote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 0.7f, steps: 4);
        Assert.True(page.PinchStartCount >= 2);
        Assert.InRange(page.LastPinchScale, 0.65f, 0.75f);

        // Must-Fail #4: mid-pinch RPC cancellation cleans up active touch & pointer pinch without wedging state.
        await using DiagnosticsLoopbackRig<GestureAndNestedScrollPage> liveRig = await DiagnosticsLoopbackRig<GestureAndNestedScrollPage>.StartAsync(
            static () => new GestureAndNestedScrollPage(),
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f },
            isLiveClockHost: true);
        await using Ravia.Diagnostics.RaviaRemoteDriver liveRemote = await Ravia.Diagnostics.RaviaRemoteDriver.ConnectAsync(liveRig.Endpoint);
        foreach (InputModality mod in new[] { InputModality.Touch, InputModality.Pointer })
        {
            await liveRemote.SetViewportAsync(400f, 300f, modality: mod);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(35));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await liveRemote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 2.0f, steps: 20, duration: TimeSpan.FromMilliseconds(400), ct: cts.Token));
            // Subsequent pinch succeeds cleanly, proving touch/pinch state was cancelled by finally block.
            await liveRemote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 1.25f, steps: 2, duration: TimeSpan.FromMilliseconds(20));
        }

        // Invalid scaleDelta guard.
        Assert.Throws<ArgumentOutOfRangeException>(() => Ravia.Diagnostics.RaviaDiagnosticsAgent.ValidatePinchScaleDelta(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ravia.Diagnostics.RaviaDiagnosticsAgent.ValidatePinchScaleDelta(float.NaN));

        // DragSessionManager & HitTester.TryGlobalToLocal edge paths (grow channel table past 4, release active drag component, type mismatch).
        var compHost = new ComponentHost();
        var mgr = new DragSessionManager();
        int chInt = mgr.StagePayload(1u, 10u, 42, currentFrame: 1u);
        int chLong = mgr.StagePayload(1u, 11u, 99L, currentFrame: 1u);
        int chFloat = mgr.StagePayload(1u, 12u, 1.5f, currentFrame: 1u);
        int chDouble = mgr.StagePayload(1u, 13u, 2.5d, currentFrame: 1u);
        int chStr = mgr.StagePayload(1u, 14u, "alpha", currentFrame: 1u);
        Assert.NotEqual(chInt, chStr);
        Assert.True(chLong > 0 && chFloat > 0 && chDouble > 0);
        // Activate drag on component 1u, verify wrong-type TryGetActivePayload returns false, then ReleaseForComponent cancels active drag cleanly.
        using var arena = new FrameArena();
        var srcEntry = new GestureTargetTable.Entry
        {
            InUse = true,
            ComponentId = 1u,
            StableKey = 10u,
            NodeIndex = ElementNode.NoneIndex,
            EventSlotId = ElementNode.NoEventSlot,
            Capabilities = GestureCapabilities.Draggable,
            PayloadChannelId = chInt,
        };
        Assert.True(mgr.BeginDrag(arena, compHost, in srcEntry, startX: 10f, startY: 10f, pointerX: 10f, pointerY: 10f, modifiers: KeyModifiers.None));
        Assert.True(mgr.IsDragging);
        Assert.False(mgr.TryGetActivePayload(out double _));
        Assert.True(mgr.TryGetActivePayload(out int activeVal) && activeVal == 42);
        mgr.TouchForComponent(1u, currentFrame: 2u);
        mgr.PruneUnvisited(currentFrame: 2u);
        mgr.ReleaseForComponent(1u, compHost);
        Assert.False(mgr.IsDragging);
        Assert.False(mgr.CompleteDrag(null, compHost, 0f, 0f, KeyModifiers.None, cancelled: true));
        mgr.Clear();
        Assert.False(mgr.TryGetActivePayload(out int _));

        // HitTester.TryGlobalToLocal out-of-range node returns false cleanly.
        Assert.False(HitTester.TryGlobalToLocal(arena, ElementNode.NoneIndex, 10f, 10f, out _, out _));
        Assert.False(HitTester.TryGlobalToLocal(arena, 99999u, 10f, 10f, out _, out _));
    }
}
