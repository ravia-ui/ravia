using System.Buffers.Binary;
using System.Globalization;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBM15WebAdaptersTests
{
    private sealed class RecordingWebDomBackend : IRaviaWebDomBackend
    {
        private const int RecordHeaderBytes = 30;
        private readonly InMemoryWebDomBackend _inner = new();
        private readonly Dictionary<(uint ComponentId, uint StableKey), (WebNodeKind Kind, ushort EventSlotId)> _nodeMeta = [];

        public InMemoryWebDomBackend Inner => _inner;

        public int MoveNodeCount { get; private set; }

        public int LastBatchMoveNodeCount { get; private set; }

        public int SyncCanvasCount { get; private set; }

        public int LastBatchSyncCanvasCount { get; private set; }

        public bool TryGetRecordedNode(uint componentId, uint stableKey, out WebNodeKind kind, out ushort eventSlotId)
        {
            if (_nodeMeta.TryGetValue((componentId, stableKey), out (WebNodeKind Kind, ushort EventSlotId) meta))
            {
                kind = meta.Kind;
                eventSlotId = meta.EventSlotId;
                return true;
            }

            kind = default;
            eventSlotId = 0;
            return false;
        }

        public void ResetBatchCounters()
        {
            LastBatchMoveNodeCount = 0;
            LastBatchSyncCanvasCount = 0;
        }

        public void MountRootElement(string rootElementId)
        {
            _nodeMeta.Clear();
            _inner.MountRootElement(rootElementId);
        }

        public LayoutBox GetViewportBounds() => _inner.GetViewportBounds();

        public WebViewportSnapshot GetViewportSnapshot() => _inner.GetViewportSnapshot();

        public void SetGeneratedCss(string css) => _inner.SetGeneratedCss(css);

        public void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer)
        {
            LastBatchMoveNodeCount = 0;
            LastBatchSyncCanvasCount = 0;
            if (commandBuffer.Length >= 4)
            {
                uint count = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(0, 4));
                int offset = 4;
                for (uint i = 0; i < count && offset + RecordHeaderBytes <= commandBuffer.Length; i++)
                {
                    WebDomPatchOp op = (WebDomPatchOp)commandBuffer[offset];
                    WebNodeKind kind = (WebNodeKind)commandBuffer[offset + 9];
                    uint componentId = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 10, 4));
                    uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(offset + 14, 4));
                    ushort eventSlotId = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 18, 2));
                    ushort p1Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 22, 2));
                    ushort p2Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 24, 2));
                    offset += RecordHeaderBytes;
                    if (offset + p1Len + p2Len > commandBuffer.Length)
                    {
                        break;
                    }

                    offset += p1Len + p2Len;
                    if (op == WebDomPatchOp.CreateElement || op == WebDomPatchOp.SetEventSlot)
                    {
                        _nodeMeta[(componentId, stableKey)] = (kind, eventSlotId);
                    }
                    else if (op == WebDomPatchOp.MoveNode)
                    {
                        MoveNodeCount++;
                        LastBatchMoveNodeCount++;
                    }
                    else if (op == WebDomPatchOp.SyncCanvas)
                    {
                        SyncCanvasCount++;
                        LastBatchSyncCanvasCount++;
                    }
                }
            }

            _inner.ApplyBinaryPatches(commandBuffer);
        }

        public void Dispose() => _inner.Dispose();
    }

    private sealed class Tier3NativeRootFixture : RaviaComponent
    {
        public const uint SimpleButtonKey = 7u;

        public ComponentId ObservedOwnerId { get; private set; }

        public InteractionState ObservedInteraction { get; private set; }

        public int SimpleClicks { get; private set; }

        public bool ThrowInsideOpenCanvasScope { get; set; }

        public bool LeakOpenCanvasScopeOnReturn { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            ObservedOwnerId = b.OwnerId;
            ObservedInteraction = b.GetInteraction(SimpleButtonKey);

            if (ThrowInsideOpenCanvasScope || LeakOpenCanvasScopeOnReturn)
            {
                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(40f),
                };
                CanvasScope openScope = b.Canvas(in canvasStyle, InteractionMode.None, key: 99u);
                openScope.FillRect(0f, 0f, 50f, 20f, ColorToken.FromRgba(239, 68, 68, 255));
                if (ThrowInsideOpenCanvasScope)
                {
                    throw new InvalidOperationException("Root canvas sentinel error");
                }

                // Deliberately return normally without disposing openScope.
                return;
            }

            _ = b.OpenCol(Style.Default);
            try
            {
                _ = b.Button($"RootSimple ({SimpleClicks})", key: SimpleButtonKey);
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == SimpleButtonKey)
            {
                SimpleClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class TempFragmentOwner : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate s_nativeUntyped = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(Style.Default, "TempNative"u8, ownerId.Value, RaviaKeys.Combine(1u, scopeKey));

        private static readonly RenderFragmentDelegate<int> s_nativeTyped = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in int value) =>
            b.Text(Style.Default, $"TempTyped:{value}", ownerId.Value, RaviaKeys.Combine(2u, scopeKey));

        public static readonly WebRenderFragmentDelegate WebUntyped = static (object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(ownerId.Value, RaviaKeys.Combine(1u, scopeKey), "text-xs"u8, "TempWeb"u8);

        public static readonly WebRenderFragmentDelegate<int> WebTyped = static (object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey, in int value) =>
            b.Text(ownerId.Value, RaviaKeys.Combine(2u, scopeKey), "text-xs"u8, $"TempWebTyped:{value}");

        public RenderFragment CapturedUntyped { get; private set; }

        public RenderFragment<int> CapturedTyped { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = b.Text(Style.Default, "TempOwner"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            CapturedUntyped = new RenderFragment(this, selfId, s_nativeUntyped);
            CapturedTyped = new RenderFragment<int>(this, selfId, s_nativeTyped);
            b.Text(selfId.Value, 1u, "text-xs"u8, "TempOwnerMounted"u8);
        }
    }

    private sealed class StaleFragmentHostRoot : RaviaComponent, IRaviaWebRenderable
    {
        public bool MountTempChild { get; set; } = true;

        public TempFragmentOwner? TempChild { get; private set; }

        public RenderFragment StaleUntyped { get; set; }

        public RenderFragment<int> StaleTyped { get; set; }

        public bool RegisterWebThunkForStale { get; set; }

        public bool InvokeStaleUntyped { get; set; }

        public bool InvokeStaleTyped { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = b.Text(Style.Default, "StaleRoot"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "stale-root"u8);
            if (MountTempChild)
            {
                if (!b.TryGetChild<TempFragmentOwner>(selfId, 1u, 1u, out TempFragmentOwner? temp, out ComponentId tempId))
                {
                    temp = new TempFragmentOwner();
                    tempId = b.MountChild(selfId, 1u, 1u, temp);
                }

                TempChild = temp;
                b.RenderChild(temp, tempId, paramsChanged: false);
            }

            if (InvokeStaleUntyped && StaleUntyped.HasValue)
            {
                RenderFragment frag = StaleUntyped;
                if (RegisterWebThunkForStale)
                {
                    b.RegisterWebFragment(in frag, TempFragmentOwner.WebUntyped);
                }

                b.InvokeFragment(in frag);
            }

            if (InvokeStaleTyped && StaleTyped.HasValue)
            {
                RenderFragment<int> frag = StaleTyped;
                if (RegisterWebThunkForStale)
                {
                    b.RegisterWebFragment(in frag, TempFragmentOwner.WebTyped);
                }

                int ctx = 42;
                b.InvokeFragment(in frag, in ctx);
            }

            b.Text(selfId.Value, 2u, "text-xs"u8, "RecoveredHealthy"u8);
            b.CloseElement();
        }
    }

    private sealed class Tier3ErrorBoundaryHost : RaviaComponent
    {
        public bool ShouldThrow { get; set; } = true;

        public bool LeaveCanvasOpen { get; set; } = true;

        public ComponentId OwnerBeforeBoundary { get; private set; }

        public ComponentId OwnerAfterBoundary { get; private set; }

        public int SiblingClicks { get; private set; }

        private static readonly RenderFragmentDelegate s_childContent = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            _ = scopeKey;
            var host = (Tier3ErrorBoundaryHost)owner;
            if (!b.TryGetChild<LaneBM15FaultingCanvasChild>(ownerId, 1u, 1u, out LaneBM15FaultingCanvasChild? child, out ComponentId childId))
            {
                child = new LaneBM15FaultingCanvasChild();
                childId = b.MountChild(ownerId, 1u, 1u, child);
            }

            bool changed = child.ShouldThrow != host.ShouldThrow || child.LeaveCanvasOpen != host.LeaveCanvasOpen;
            child.ShouldThrow = host.ShouldThrow;
            child.LeaveCanvasOpen = host.LeaveCanvasOpen;
            b.RenderChild(child, childId, changed);
        };

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            OwnerBeforeBoundary = b.OwnerId;
            _ = b.OpenCol(Style.Default);
            try
            {
                if (!b.TryGetChild<ErrorBoundary>(b.OwnerId, 10u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
                {
                    eb = new ErrorBoundary();
                    ebId = b.MountChild(b.OwnerId, 10u, 1u, eb);
                }

                var frag = new RenderFragment(this, b.OwnerId, s_childContent);
                bool changed = eb.ChildContent != frag;
                eb.ChildContent = frag;
                b.RenderChild(eb, ebId, changed);

                OwnerAfterBoundary = b.OwnerId;
                _ = b.Button($"PostBoundary ({SiblingClicks})", key: 55u);
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == 55u)
            {
                SiblingClicks++;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public void B8b_MF1_Tier3NativeRoot_OwnsFrameBuilder_RoutesSimpleButton_And_PreservesOpenCanvasScopeException()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var root = new Tier3NativeRootFixture();

        ComponentId rootId = host.MountRoot(root, "app");

        Assert.Equal(rootId, root.ObservedOwnerId);
        Assert.Equal(default, root.ObservedInteraction);
        Assert.False(host.NeedsFrame);

        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "RootSimple (0)", out uint compId, out uint stableKey, out ushort slotId));
        Assert.Equal(rootId.Value, compId);
        Assert.Equal(Tier3NativeRootFixture.SimpleButtonKey, stableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, slotId);

        var clickEv = new WebInputEvent(compId, stableKey, slotId, UiEventKind.Click);
        Assert.True(host.DispatchWebEvent(in clickEv));
        Assert.Equal(1, root.SimpleClicks);
        Assert.True(host.NeedsFrame);

        _ = host.RenderFrame();
        Assert.Contains("RootSimple (1)", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Throwing while a CanvasScope is open must propagate the original exception unmasked by CloseScratchRoot().
        root.ThrowInsideOpenCanvasScope = true;
        root.TriggerRender();
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => host.RenderFrame());
        Assert.Equal("Root canvas sentinel error", ex.Message);

        // Next frame recovers cleanly on the same host.
        root.ThrowInsideOpenCanvasScope = false;
        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.Contains("RootSimple (1)", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.False(host.NeedsFrame);

        // Returning normally without disposing an open CanvasScope must fail explicitly rather than silently committing an incomplete frame.
        root.LeakOpenCanvasScopeOnReturn = true;
        root.TriggerRender();
        InvalidOperationException leakEx = Assert.Throws<InvalidOperationException>(() => host.RenderFrame());
        Assert.Contains("CanvasScope", leakEx.Message, StringComparison.Ordinal);

        // Subsequent valid frame recovers cleanly on the same host.
        root.LeakOpenCanvasScopeOnReturn = false;
        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.Contains("RootSimple (1)", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.False(host.NeedsFrame);
    }

    [Fact]
    public void B8b_MF2_CompiledWebParent_PreservesRenderWebAndWebFragmentFastPath_And_OwnsNestedTier3Child()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture();

        // Compiled .ravia parent implements IRaviaWebRenderable (RaviaEmitWeb=true).
        Assert.IsAssignableFrom<IRaviaWebRenderable>(parent);

        ComponentId parentId = host.MountRoot(parent, "app");

        Assert.NotNull(parent.WebSlotHost);
        Assert.Equal(1, parent.WebSlotHost!.RenderWebCount);
        Assert.Equal(0, parent.WebSlotHost.NativeRenderCount);

        // Same-breakpoint resize returns false because Web fast path did not touch FrameArena fallback.
        Assert.False(host.UpdateViewport(1300f, 720f));

        Assert.True(backend.TryFindNodeByTestId("parent-web-frag-btn", out uint fragComp, out uint fragKey, out ushort fragSlot));
        Assert.Equal(parentId.Value, fragComp);
        Assert.NotEqual(0, fragSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(fragComp, fragKey, fragSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.WebFragmentClicks);
        _ = host.RenderFrame();
        Assert.Contains("WebFrag (1)", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Enable Tier-3 native child under compiled Web parent and verify owned render & restoration.
        parent.ShowTier3WalkCard = true;
        parent.TriggerRender();
        _ = host.RenderFrame();

        Assert.NotNull(parent.WalkCard);
        Assert.Equal(parent.WalkCard!.Id, parent.WalkCard.OwnerBeforeFragment);
        Assert.Equal(parent.WalkCard.Id, parent.WalkCard.OwnerAfterFragment);
        Assert.NotNull(parent.InnerChild);
        Assert.Equal(parent.InnerChild!.Id, parent.InnerChild.ObservedOwnerId);
    }

    [Fact]
    public void B8b_MF3_CompiledWebParent_ForwardedTemplateWalk_PreservesOwnersAndKeysAcrossEveryTransition()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture { ShowTier3WalkCard = true };

        ComponentId parentId = host.MountRoot(parent, "app");
        LaneBM15NativePlacementCard card = Assert.IsType<LaneBM15NativePlacementCard>(parent.WalkCard);
        LaneBM15InnerActionChild child = Assert.IsType<LaneBM15InnerActionChild>(parent.InnerChild);

        Assert.Equal(card.Id, card.OwnerBeforeFragment);
        Assert.Equal(card.Id, card.OwnerAfterFragment);
        Assert.Equal(child.Id, child.ObservedOwnerId);

        // 1. P/0 button before Card
        Assert.True(backend.TryFindNodeByTestId("parent-web-btn", out uint pComp, out uint pKey, out ushort pSlot));
        Assert.Equal(parentId.Value, pComp);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(pComp, pKey, pSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.ParentWebClicks);

        // 2. Card/0 header button
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "CardHeader Z101", out uint hComp, out uint hKey, out ushort hSlot));
        Assert.Equal(card.Id.Value, hComp);
        Assert.Equal(LaneBM15NativePlacementCard.HeaderKey, hKey);
        Assert.Equal(ElementNode.SimpleEventSlot, hSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(hComp, hKey, hSlot, UiEventKind.Click)));
        Assert.Equal(1, card.HeaderClicks);
        Assert.Equal(0, card.FooterClicks);

        // 3. P/S101 fragment button before Child
        Assert.True(backend.TryFindNodeByTestId("walk-frag-btn", out uint fComp, out uint fKey, out ushort fSlot));
        Assert.Equal(parentId.Value, fComp);
        Assert.NotEqual(pKey, fKey);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(fComp, fKey, fSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.ForwardedFragClicks);

        // 4. Child/0 button
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Inner (0)", out uint cComp, out uint cKey, out ushort cSlot));
        Assert.Equal(child.Id.Value, cComp);
        Assert.Equal(LaneBM15InnerActionChild.ActionButtonKey, cKey);
        Assert.Equal(ElementNode.SimpleEventSlot, cSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(cComp, cKey, cSlot, UiEventKind.Click)));
        Assert.Equal(1, child.Clicks);

        // 5. P/S101 fragment button after Child
        Assert.True(backend.TryFindNodeByTestId("walk-frag-after-btn", out uint faComp, out uint faKey, out ushort faSlot));
        Assert.Equal(parentId.Value, faComp);
        Assert.NotEqual(fKey, faKey);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(faComp, faKey, faSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.ForwardedFragAfterClicks);

        // 6. Card/0 footer button
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "CardFooter Z101", out uint ftComp, out uint ftKey, out ushort ftSlot));
        Assert.Equal(card.Id.Value, ftComp);
        Assert.Equal(LaneBM15NativePlacementCard.FooterKey, ftKey);
        Assert.Equal(ElementNode.SimpleEventSlot, ftSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(ftComp, ftKey, ftSlot, UiEventKind.Click)));
        Assert.Equal(1, card.FooterClicks);

        // 7. P/0 trailing button after Card
        Assert.True(backend.TryFindNodeByTestId("parent-after-walk-btn", out uint paComp, out uint paKey, out ushort paSlot));
        Assert.Equal(parentId.Value, paComp);
        Assert.NotEqual(pKey, paKey);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(paComp, paKey, paSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.ParentAfterWalkClicks);
    }

    [Fact]
    public void B8b_MF4_CompiledWebParent_RepeatedRenderFragment_MovesNodes_MemoizesEditors_And_RejectsStaleEvents()
    {
        LaneBM15StatefulEditor.MountedInstances.Clear();
        var backend = new RecordingWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture
        {
            ShowRepeatedList = true,
            Items = [new LaneBM15Item(101), new LaneBM15Item(102)],
        };

        ComponentId parentId = host.MountRoot(parent, "app");

        LaneBM15StatefulEditor editor101 = Assert.Single(LaneBM15StatefulEditor.MountedInstances, e => e.ItemId == 101);
        LaneBM15StatefulEditor editor102 = Assert.Single(LaneBM15StatefulEditor.MountedInstances, e => e.ItemId == 102);
        ComponentId editor101Id = editor101.Id;
        ComponentId editor102Id = editor102.Id;

        // Mutate Editor 101 internal state and re-render so both editors are clean in previous _scratchArena half.
        Assert.True(backend.Inner.TryFindNodeByText(WebNodeKind.Button, "Edit 101:0", out uint e101Comp, out uint e101Key, out ushort e101Slot));
        Assert.Equal(editor101Id.Value, e101Comp);
        Assert.Equal(ElementNode.SimpleEventSlot, e101Slot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(e101Comp, e101Key, e101Slot, UiEventKind.Click)));
        Assert.Equal(1, editor101.EditCount);
        _ = host.RenderFrame();

        // Capture parent's keyed button for Item 101 and click it to confirm live keyed binding.
        Assert.True(backend.Inner.TryFindNodeByText(WebNodeKind.Button, "Item 101", out uint p101Comp, out uint p101Key, out ushort p101Slot));
        Assert.Equal(parentId.Value, p101Comp);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(p101Comp, p101Key, p101Slot, UiEventKind.Click)));
        Assert.Equal(1, parent.RepeatedItemClickCount);
        Assert.Equal(101, parent.LastRepeatedItemId);
        _ = host.RenderFrame();

        // Reorder [101, 102] -> [102, 101]: expect WebDomPatchOp.MoveNode, preserved Editor state, and memoization hit.
        int renderCount101Before = editor101.RenderCount;
        int renderCount102Before = editor102.RenderCount;
        long memoHitsBefore = host.Components.MemoizedSubtreeHitCount;

        parent.Items = [new LaneBM15Item(102), new LaneBM15Item(101)];
        parent.TriggerRender();
        _ = host.RenderFrame();

        Assert.True(backend.LastBatchMoveNodeCount > 0, "Expected WebDomPatchOp.MoveNode on keyed reorder [101, 102] -> [102, 101].");
        Assert.True(
            host.Components.MemoizedSubtreeHitCount >= memoHitsBefore + 2,
            $"Expected memoization cache hits for both unchanged Editors across _scratchArena flip (before={memoHitsBefore}, after={host.Components.MemoizedSubtreeHitCount}).");
        Assert.Equal(renderCount101Before, editor101.RenderCount);
        Assert.Equal(renderCount102Before, editor102.RenderCount);
        Assert.Equal(1, editor101.EditCount);
        Assert.Equal(0, editor102.EditCount);
        Assert.Equal(2, LaneBM15StatefulEditor.MountedInstances.Count);

        string htmlAfterReorder = backend.Inner.RenderHtmlSnapshot();
        Assert.True(
            htmlAfterReorder.IndexOf("Item 102", StringComparison.Ordinal) <
            htmlAfterReorder.IndexOf("Item 101", StringComparison.Ordinal),
            "Expected DOM order [102, 101] after MoveNode.");

        // Remove 101 -> [102]: Editor101 unmounts and parent P's keyed binding for 101 is pruned.
        parent.Items = [new LaneBM15Item(102)];
        parent.TriggerRender();
        _ = host.RenderFrame();

        Assert.False(host.Components.IsMounted(editor101Id));
        Assert.True(host.Components.IsMounted(editor102Id));

        // Stale replay for unmounted Editor101 returns false.
        Assert.False(host.DispatchWebEvent(new WebInputEvent(e101Comp, e101Key, e101Slot, UiEventKind.Click)));
        Assert.Equal(1, editor101.EditCount);

        // Stale replay for parent P's pruned keyed binding invokes 0 callbacks.
        int clicksBeforeStale = parent.RepeatedItemClickCount;
        _ = host.DispatchWebEvent(new WebInputEvent(p101Comp, p101Key, p101Slot, UiEventKind.Click));
        Assert.Equal(clicksBeforeStale, parent.RepeatedItemClickCount);

        // Item 102 still dispatches cleanly.
        Assert.True(backend.Inner.TryFindNodeByText(WebNodeKind.Button, "Item 102", out uint p102Comp, out uint p102Key, out ushort p102Slot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(p102Comp, p102Key, p102Slot, UiEventKind.Click)));
        Assert.Equal(clicksBeforeStale + 1, parent.RepeatedItemClickCount);
        Assert.Equal(102, parent.LastRepeatedItemId);
    }

    [Fact]
    public void B8b_MF5_M16Probe2_PlacementMarkersInBothDirections_And_ErrorBoundaryUnclosedCanvasRollback()
    {
        // Part A: M16 Probe #2 in BOTH directions under compiled .ravia Web parent.
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture
        {
            ShowPlacementProbes = true,
            ShowErrorBoundary = true,
            FaultChildShouldThrow = true,
            FaultChildLeaveCanvasOpen = true,
        };

        ComponentId parentId = host.MountRoot(parent, "app");

        // Direction 1: Tier-3 child -> compiled .ravia parent fragment (2 distinct sites: Zone 10 and Zone 20).
        Assert.Equal(10u, parent.ObservedNativeSiteZoneA);
        Assert.Equal(20u, parent.ObservedNativeSiteZoneB);
        Assert.NotNull(parent.SiteAReader);
        Assert.NotNull(parent.SiteBReader);
        Assert.Equal(10u, parent.SiteAReader!.LastRenderedZoneId);
        Assert.Equal(20u, parent.SiteBReader!.LastRenderedZoneId);

        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "NativeProbe Z10", out uint naComp, out uint naKey, out ushort naSlot));
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "NativeProbe Z20", out uint nbComp, out uint nbKey, out ushort nbSlot));
        Assert.Equal(parentId.Value, naComp);
        Assert.Equal(parentId.Value, nbComp);
        Assert.NotEqual(naKey, nbKey);
        Assert.Equal(ElementNode.SimpleEventSlot, naSlot);
        Assert.Equal(ElementNode.SimpleEventSlot, nbSlot);

        Assert.True(host.DispatchWebEvent(new WebInputEvent(naComp, naKey, naSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.SimpleProbeClicks);
        Assert.Equal(naKey, parent.LastSimpleProbeKey);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(nbComp, nbKey, nbSlot, UiEventKind.Click)));
        Assert.Equal(2, parent.SimpleProbeClicks);
        Assert.Equal(nbKey, parent.LastSimpleProbeKey);

        // Compiled markup buttons inside both Tier-3 sites also dispatch to parent author.
        Assert.True(backend.TryFindNodeByTestId("site-a-markup-btn", out uint saComp, out uint saKey, out ushort saSlot));
        Assert.True(backend.TryFindNodeByTestId("site-b-markup-btn", out uint sbComp, out uint sbKey, out ushort sbSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(saComp, saKey, saSlot, UiEventKind.Click)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(sbComp, sbKey, sbSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.SiteAMarkupClicks);
        Assert.Equal(1, parent.SiteBMarkupClicks);

        // Direction 2: Tier-1 Web card -> unregistered native fallback fragment (2 distinct sites: Zone 30 and Zone 40).
        Assert.Equal(30u, parent.ObservedWebSiteZoneC);
        Assert.Equal(40u, parent.ObservedWebSiteZoneD);

        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "WebProbe Z30", out uint wcComp, out uint wcKey, out ushort wcSlot));
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "WebProbe Z40", out uint wdComp, out uint wdKey, out ushort wdSlot));
        Assert.Equal(parentId.Value, wcComp);
        Assert.Equal(parentId.Value, wdComp);
        Assert.NotEqual(wcKey, wdKey);
        Assert.Equal(RaviaKeys.Combine(RaviaKeys.Combine(0u, 30u), LaneBM15WebParentFixture.WebFallbackProbeLocalKey), wcKey);
        Assert.Equal(RaviaKeys.Combine(RaviaKeys.Combine(0u, 40u), LaneBM15WebParentFixture.WebFallbackProbeLocalKey), wdKey);
        Assert.Equal(ElementNode.SimpleEventSlot, wcSlot);
        Assert.Equal(ElementNode.SimpleEventSlot, wdSlot);

        Assert.True(host.DispatchWebEvent(new WebInputEvent(wcComp, wcKey, wcSlot, UiEventKind.Click)));
        Assert.Equal(3, parent.SimpleProbeClicks);
        Assert.Equal(wcKey, parent.LastSimpleProbeKey);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(wdComp, wdKey, wdSlot, UiEventKind.Click)));
        Assert.Equal(4, parent.SimpleProbeClicks);
        Assert.Equal(wdKey, parent.LastSimpleProbeKey);

        // Tier-1 Web cards still own their own Web buttons.
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "WebCard Z30", out uint cardCComp, out uint cardCKey, out ushort cardCSlot));
        Assert.Equal(parent.WebSiteCCard!.Id.Value, cardCComp);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(cardCComp, cardCKey, cardCSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.WebSiteCCard.CardWebClicks);

        // Part B: <ErrorBoundary> catches faulting child with unclosed CanvasScope, rolls back nodes, and renders fallback + sibling.
        Assert.NotNull(parent.Boundary);
        Assert.True(parent.Boundary!.HasError);
        string html = backend.RenderHtmlSnapshot();
        Assert.DoesNotContain("ShouldBeRolledBack", html, StringComparison.Ordinal);
        Assert.Contains("Caught: Unclosed canvas boom", html, StringComparison.Ordinal);

        Assert.NotNull(parent.PostBoundarySibling);
        Assert.Equal(parent.PostBoundarySibling!.Id, parent.PostBoundarySibling.ObservedOwnerId);
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Inner (0)", out uint sibComp, out uint sibKey, out ushort sibSlot));
        Assert.Equal(parent.PostBoundarySibling.Id.Value, sibComp);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(sibComp, sibKey, sibSlot, UiEventKind.Click)));
        Assert.Equal(1, parent.PostBoundarySibling.Clicks);

        // Part C: Direct Tier-3 parent hosting ErrorBoundary verifies in-scratch owner restoration & post-boundary sibling button.
        var nativeBackend = new InMemoryWebDomBackend();
        using var nativeHost = new RaviaWebHost(nativeBackend);
        var nativeRoot = new Tier3ErrorBoundaryHost();
        ComponentId nativeRootId = nativeHost.MountRoot(nativeRoot, "app");

        Assert.Equal(nativeRootId, nativeRoot.OwnerBeforeBoundary);
        Assert.Equal(nativeRootId, nativeRoot.OwnerAfterBoundary);
        string nativeHtml = nativeBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("ShouldBeRolledBack", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Unclosed canvas boom", nativeHtml, StringComparison.Ordinal);
        Assert.True(nativeBackend.TryFindNodeByText(WebNodeKind.Button, "PostBoundary (0)", out uint postComp, out uint postKey, out ushort postSlot));
        Assert.Equal(nativeRootId.Value, postComp);
        Assert.True(nativeHost.DispatchWebEvent(new WebInputEvent(postComp, postKey, postSlot, UiEventKind.Click)));
        Assert.Equal(1, nativeRoot.SiblingClicks);
    }

    [Fact]
    public void B8b_MF6_InvokeFragment_StaleOrInvalidOwner_ThrowsBeforeViewportRead_ForWebThunkAndNativeFallback()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var root = new StaleFragmentHostRoot { MountTempChild = true };

        _ = host.MountRoot(root, "app");
        TempFragmentOwner temp = Assert.IsType<TempFragmentOwner>(root.TempChild);
        ComponentId staleOwnerId = temp.Id;
        RenderFragment staleUntyped = temp.CapturedUntyped;
        RenderFragment<int> staleTyped = temp.CapturedTyped;
        Assert.True(staleUntyped.HasValue);
        Assert.True(staleTyped.HasValue);

        // Unmount TempFragmentOwner on Frame 2.
        root.MountTempChild = false;
        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.False(host.Components.IsMounted(staleOwnerId));
        // Confirm baseline: same-breakpoint resize returns false when raw viewport size was not read.
        Assert.False(host.UpdateViewport(1300f, 720f));

        // 1. Registered Web thunk (untyped) with stale owner throws ArgumentException BEFORE MarkFrameReadRawViewportSize().
        root.StaleUntyped = staleUntyped;
        root.RegisterWebThunkForStale = true;
        root.InvokeStaleUntyped = true;
        root.InvokeStaleTyped = false;
        root.TriggerRender();
        _ = Assert.Throws<ArgumentException>(() => host.RenderFrame());
        Assert.False(host.UpdateViewport(1310f, 720f));

        // 2. Registered Web thunk (typed) with stale owner throws ArgumentException BEFORE MarkFrameReadRawViewportSize().
        root.StaleTyped = staleTyped;
        root.RegisterWebThunkForStale = true;
        root.InvokeStaleUntyped = false;
        root.InvokeStaleTyped = true;
        root.TriggerRender();
        _ = Assert.Throws<ArgumentException>(() => host.RenderFrame());
        Assert.False(host.UpdateViewport(1320f, 720f));

        // 3. Unregistered native fallback (untyped) with stale owner throws ArgumentException BEFORE MarkFrameReadRawViewportSize().
        root.RegisterWebThunkForStale = false;
        root.InvokeStaleUntyped = true;
        root.InvokeStaleTyped = false;
        root.TriggerRender();
        _ = Assert.Throws<ArgumentException>(() => host.RenderFrame());
        Assert.False(host.UpdateViewport(1330f, 720f));

        // 4. Unregistered native fallback (typed) with invalid ComponentId.None throws ArgumentException BEFORE MarkFrameReadRawViewportSize().
        root.StaleTyped = new RenderFragment<int>(root, ComponentId.None, static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in int _) => { });
        root.RegisterWebThunkForStale = false;
        root.InvokeStaleUntyped = false;
        root.InvokeStaleTyped = true;
        root.TriggerRender();
        _ = Assert.Throws<ArgumentException>(() => host.RenderFrame());
        Assert.False(host.UpdateViewport(1340f, 720f));

        // 5. Subsequent healthy frame recovers cleanly.
        root.InvokeStaleUntyped = false;
        root.InvokeStaleTyped = false;
        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.Contains("RecoveredHealthy", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.False(host.NeedsFrame);
    }

    [Fact]
    public void B8b_MF7_WebCanvasModes_NoneClickDrag_SettleIndependently_EmitZeroSteadyStateSync_And_DispatchEvents()
    {
        var backend = new RecordingWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture { ShowCanvasControl = true };

        _ = host.MountRoot(parent, "app");
        LaneBM15ScopedCanvasHost canvasHost = Assert.IsType<LaneBM15ScopedCanvasHost>(parent.CanvasHost);
        uint compId = canvasHost.Id.Value;

        // Initial flexible canvases start at 0x0; only fixed-size ClickCanvas emits a SyncCanvas on frame 1.
        Assert.Equal(0f, canvasHost.PassiveAWidth);
        Assert.Equal(0f, canvasHost.PassiveBWidth);
        Assert.Equal(0f, canvasHost.DragWidth);
        Assert.Equal(1, backend.SyncCanvasCount);

        // Passive canvases (InteractionMode.None): EventSlotId == 0, LayoutMeasure mask present, no pointer/key mask, no tabindex.
        AssertPassiveCanvasAttributes(backend, compId, LaneBM15ScopedCanvasHost.PassiveCanvasAKey);
        AssertPassiveCanvasAttributes(backend, compId, LaneBM15ScopedCanvasHost.PassiveCanvasBKey);

        // Settle Passive Canvas A independently -> Passive Canvas B remains 0x0.
        Assert.True(host.DispatchLayoutMeasure(compId, LaneBM15ScopedCanvasHost.PassiveCanvasAKey, 0f, 0f, 180f, 90f));
        _ = host.RenderFrame();
        Assert.Equal(180f, canvasHost.PassiveAWidth);
        Assert.Equal(90f, canvasHost.PassiveAHeight);
        Assert.Equal(0f, canvasHost.PassiveBWidth);
        Assert.Equal(0f, canvasHost.PassiveBHeight);
        Assert.Equal(1, backend.LastBatchSyncCanvasCount);

        // Settle Passive Canvas B independently with different dimensions.
        Assert.True(host.DispatchLayoutMeasure(compId, LaneBM15ScopedCanvasHost.PassiveCanvasBKey, 0f, 100f, 260f, 70f));
        _ = host.RenderFrame();
        Assert.Equal(180f, canvasHost.PassiveAWidth);
        Assert.Equal(260f, canvasHost.PassiveBWidth);
        Assert.Equal(70f, canvasHost.PassiveBHeight);
        Assert.Equal(1, backend.LastBatchSyncCanvasCount);

        // InteractionMode.Click: SimpleEventSlot click -> OnEvent.
        Assert.True(backend.TryGetRecordedNode(compId, LaneBM15ScopedCanvasHost.ClickCanvasKey, out WebNodeKind clickKind, out ushort clickSlot));
        Assert.Equal(WebNodeKind.Canvas, clickKind);
        Assert.Equal(ElementNode.SimpleEventSlot, clickSlot);
        Assert.True(backend.Inner.TryGetNodeAttribute(compId, LaneBM15ScopedCanvasHost.ClickCanvasKey, "tabindex", out string clickTabIndex));
        Assert.Equal("0", clickTabIndex);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(compId, LaneBM15ScopedCanvasHost.ClickCanvasKey, ElementNode.SimpleEventSlot, UiEventKind.Click)));
        Assert.Equal(1, canvasHost.ClickCanvasClicks);
        _ = host.RenderFrame();

        // InteractionMode.Drag: flexible 0x0 -> DispatchLayoutMeasure -> SyncCanvas -> 0 steady-state SyncCanvas -> pointer/key -> OnEvent.
        Assert.True(backend.TryGetRecordedNode(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, out WebNodeKind dragKind, out ushort dragSlot));
        Assert.Equal(WebNodeKind.Canvas, dragKind);
        Assert.Equal(ElementNode.SimpleEventSlot, dragSlot);
        Assert.True(backend.Inner.TryGetNodeAttribute(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, "tabindex", out string dragTabIndex));
        Assert.Equal("0", dragTabIndex);
        Assert.True(backend.Inner.TryGetNodeAttribute(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, "data-ravia-ev", out string dragEvStr));
        WebEventMask dragMask = (WebEventMask)ushort.Parse(dragEvStr, CultureInfo.InvariantCulture);
        Assert.True((dragMask & WebEventMask.PointerDown) != 0);
        Assert.True((dragMask & WebEventMask.PointerMove) != 0);
        Assert.True((dragMask & WebEventMask.KeyDown) != 0);
        Assert.True((dragMask & WebEventMask.LayoutMeasure) != 0);

        Assert.True(host.DispatchLayoutMeasure(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, 0f, 200f, 320f, 140f));
        _ = host.RenderFrame();
        Assert.Equal(320f, canvasHost.DragWidth);
        Assert.Equal(140f, canvasHost.DragHeight);
        Assert.Equal(1, backend.LastBatchSyncCanvasCount);

        // Steady-state re-render with unchanged canvas commands emits 0 SyncCanvas patches.
        int syncBeforeSteady = backend.SyncCanvasCount;
        backend.ResetBatchCounters();
        canvasHost.TriggerRender();
        int steadyPatches = host.RenderFrame();
        Assert.Equal(0, steadyPatches);
        Assert.Equal(syncBeforeSteady, backend.SyncCanvasCount);
        Assert.Equal(0, backend.LastBatchSyncCanvasCount);

        // Pointer and keyboard events dispatch to OnEvent via SimpleEventSlot.
        Assert.True(host.DispatchWebEvent(new WebInputEvent(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, ElementNode.SimpleEventSlot, UiEventKind.PointerDown, pointerX: 25f, pointerY: 30f)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(compId, LaneBM15ScopedCanvasHost.DragCanvasKey, ElementNode.SimpleEventSlot, UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right)));
        Assert.Equal(1, canvasHost.DragPointerEvents);
        Assert.Equal(1, canvasHost.DragKeyEvents);
    }

    [Fact]
    public void B8b_MF8_SteadyState_RenderFrame_DispatchWebEvent_And_DispatchLayoutMeasure_AllocateZeroBytes()
    {
        LaneBM15StatefulEditor.MountedInstances.Clear();
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var parent = new LaneBM15WebParentFixture
        {
            ShowTier3WalkCard = true,
            ShowRepeatedList = true,
            ShowCanvasControl = true,
            Items = [new LaneBM15Item(101), new LaneBM15Item(102)],
        };

        ComponentId parentId = host.MountRoot(parent, "app");
        LaneBM15ScopedCanvasHost canvasHost = Assert.IsType<LaneBM15ScopedCanvasHost>(parent.CanvasHost);
        uint canvasCompId = canvasHost.Id.Value;

        Assert.True(backend.TryFindNodeByTestId("parent-web-btn", out uint webBtnComp, out uint webBtnKey, out ushort webBtnSlot));
        Assert.Equal(parentId.Value, webBtnComp);
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Item 101", out uint itemBtnComp, out uint itemBtnKey, out ushort itemBtnSlot));
        Assert.Equal(parentId.Value, itemBtnComp);

        // Settle all flexible canvases and warm up JIT, tree buffers, and UTF-8 slabs.
        _ = host.DispatchLayoutMeasure(canvasCompId, LaneBM15ScopedCanvasHost.PassiveCanvasAKey, 0f, 0f, 160f, 80f);
        _ = host.DispatchLayoutMeasure(canvasCompId, LaneBM15ScopedCanvasHost.PassiveCanvasBKey, 0f, 80f, 160f, 80f);
        _ = host.DispatchLayoutMeasure(canvasCompId, LaneBM15ScopedCanvasHost.DragCanvasKey, 0f, 160f, 240f, 100f);
        _ = host.RenderFrame();

        var webClick = new WebInputEvent(webBtnComp, webBtnKey, webBtnSlot, UiEventKind.Click);
        var itemClick = new WebInputEvent(itemBtnComp, itemBtnKey, itemBtnSlot, UiEventKind.Click);
        var canvasClick = new WebInputEvent(canvasCompId, LaneBM15ScopedCanvasHost.ClickCanvasKey, ElementNode.SimpleEventSlot, UiEventKind.Click);

        for (int i = 0; i < 8; i++)
        {
            _ = host.DispatchWebEvent(in webClick);
            _ = host.DispatchWebEvent(in itemClick);
            _ = host.DispatchWebEvent(in canvasClick);
            _ = host.DispatchLayoutMeasure(canvasCompId, LaneBM15ScopedCanvasHost.DragCanvasKey, 0f, 160f, 240f, 100f);
            _ = host.RenderFrame();
        }

        // Measure 12 steady-state cycles of DispatchWebEvent + DispatchLayoutMeasure + RenderFrame -> 0 B GC.
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 12; i++)
        {
            _ = host.DispatchWebEvent(in webClick);
            _ = host.DispatchWebEvent(in itemClick);
            _ = host.DispatchWebEvent(in canvasClick);
            _ = host.DispatchLayoutMeasure(canvasCompId, LaneBM15ScopedCanvasHost.DragCanvasKey, 0f, 160f, 240f, 100f);
            _ = host.RenderFrame();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, deltaBytes);
    }

    private static void AssertPassiveCanvasAttributes(RecordingWebDomBackend backend, uint compId, uint stableKey)
    {
        Assert.True(backend.TryGetRecordedNode(compId, stableKey, out WebNodeKind kind, out ushort eventSlotId));
        Assert.Equal(WebNodeKind.Canvas, kind);
        Assert.Equal((ushort)0, eventSlotId);

        Assert.True(backend.Inner.TryGetNodeAttribute(compId, stableKey, "data-ravia-measure", out string measureAttr));
        Assert.Equal("1", measureAttr);
        Assert.True(backend.Inner.TryGetNodeAttribute(compId, stableKey, "data-ravia-ev", out string evAttr));
        WebEventMask mask = (WebEventMask)ushort.Parse(evAttr, CultureInfo.InvariantCulture);
        Assert.Equal(WebEventMask.LayoutMeasure, mask);
        Assert.False(backend.Inner.TryGetNodeAttribute(compId, stableKey, "tabindex", out string tabIndex));
        Assert.Equal(string.Empty, tabIndex);
    }
}
