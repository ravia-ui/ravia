using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBW2ZeroGcRuntimeTests
{
    private abstract class ZeroGcSelectableBase<TItem> : RaviaComponent
        where TItem : IEquatable<TItem>
    {
        [Parameter]
        public TItem? Selected { get; set; }

        [Parameter]
        public bool HasSelection { get; set; } = true;

        [Parameter]
        public RaviaCallback<TItem> SelectedChanged { get; set; }

        protected bool IsSelected(TItem candidate) =>
            HasSelection && EqualityComparer<TItem>.Default.Equals(Selected, candidate);
    }

    private sealed class ZeroGcGenericPicker<TItem> : ZeroGcSelectableBase<TItem>
        where TItem : IEquatable<TItem>
    {
        private static readonly KeyedEventThunk<(TItem, int)> s_pickThunk = static (owner, arg, in e) =>
            ((ZeroGcGenericPicker<TItem>)owner).OnPick(arg.Item1, arg.Item2, in e);

        [Parameter]
        public TItem[] Items { get; set; } = Array.Empty<TItem>();

        public int PickedIndex { get; private set; } = -1;
        public uint LastEventKey { get; private set; }

        private static Style RowStyle() => Style.Default with
        {
            Direction = FlexDirection.Row,
            Padding = new Edges(4f, 0f, 4f, 16f),
            BorderRadius = new Corners(8f, 0f, 0f, 8f),
        };

        private static Style RowStyle_Rtl() => Style.Default with
        {
            Direction = FlexDirection.Row,
            Padding = new Edges(4f, 16f, 4f, 0f),
            BorderRadius = new Corners(0f, 8f, 8f, 0f),
        };

        private static NodeLayoutPatch AccentBorder() => new()
        {
            Mask = NodeLayoutPatchMask.BorderLeft,
            BorderLeftPx16 = NodeLayoutExt.EncodePx16(4f),
        };

        private static NodeLayoutPatch AccentBorder_Rtl() => new()
        {
            Mask = NodeLayoutPatchMask.BorderRight,
            BorderRightPx16 = NodeLayoutExt.EncodePx16(4f),
        };

        private void OnPick(TItem item, int index, in UiEvent e)
        {
            PickedIndex = index;
            LastEventKey = e.StableKey;
            SelectedChanged.Invoke(item);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style colStyle = Style.Default with { Direction = FlexDirection.Column, GapRow = 4f };
            _ = b.OpenBox(in colStyle, selfId.Value, 100u);

            TItem[] items = Items;
            for (int i = 0; i < items.Length; i++)
            {
                uint key = RaviaKeys.Combine(101u, (uint)i);
                Style row = b.IsRtl ? RowStyle_Rtl() : RowStyle();
                b.BindKeyedEvent(selfId, key, 1, UiEventKind.Click, new ValueTuple<TItem, int>(items[i], i), s_pickThunk);
                uint nodeIdx = b.OpenBox(in row, selfId.Value, key, InteractionFlags.Clickable, eventSlotId: 1);
                if (IsSelected(items[i]))
                {
                    b.ApplyNodeLayoutPatch(nodeIdx, b.IsRtl ? AccentBorder_Rtl() : AccentBorder());
                }

                b.CloseBox();
            }

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                _ = InvokeKeyedEvent(slotId, in e);
            }
        }
    }

    private sealed class ZeroGcHostPage : RaviaComponent
    {
        private static readonly KeyedEventThunk<(int, int, int)> s_gridThunk = static (owner, arg, in e) =>
            ((ZeroGcHostPage)owner).OnGridCell(arg.Item1, arg.Item2, arg.Item3, in e);

        private static readonly RaviaCallbackDelegate<int> s_bindIntSelected = static (owner, val) =>
        {
            var self = (ZeroGcHostPage)owner;
            self.SelectedInt = val;
            self.HasIntSelection = true;
            self.StateHasChanged();
            self.OnAfterBind();
        };

        private static readonly RaviaCallbackDelegate<string> s_bindStrSelected = static (owner, val) =>
        {
            var self = (ZeroGcHostPage)owner;
            self.SelectedString = val;
            self.StateHasChanged();
            self.OnAfterBind();
        };

        public readonly int[] Numbers = [10, 20, 30];
        public readonly string[] Labels = ["Alpha", "Beta"];

        public int SelectedInt = 20;
        public bool HasIntSelection = true;
        public string SelectedString = "Alpha";
        public bool ShowIntPicker = true;
        public TextDirection ActiveDirection = TextDirection.Ltr;

        public ZeroGcGenericPicker<int>? IntPickerRef;
        public ZeroGcGenericPicker<string>? StringPickerRef;
        public int AfterCount;
        public int LastGridEncoded;

        private void OnAfterBind() => AfterCount++;

        private void OnGridCell(int section, int row, int col, in UiEvent e) =>
            LastGridEncoded = section * 100 + row * 10 + col + (e.StableKey != 0 ? 1000 : 0);

        public void ToggleDirection()
        {
            ActiveDirection = ActiveDirection == TextDirection.Ltr ? TextDirection.Rtl : TextDirection.Ltr;
            StateHasChanged();
        }

        public void SetShowIntPicker(bool show)
        {
            ShowIntPicker = show;
            StateHasChanged();
        }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using DirectionScope dir = b.PushDirection(ActiveDirection);

            bool intRefVisited = false;
            Style rootStyle = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            if (ShowIntPicker)
            {
                bool mounted = false;
                if (!b.TryGetChild<ZeroGcGenericPicker<int>>(selfId, 2u, 2u, out ZeroGcGenericPicker<int>? child, out ComponentId childId))
                {
                    child = new ZeroGcGenericPicker<int>();
                    childId = b.MountChild(selfId, 2u, 2u, child);
                    mounted = true;
                }

                bool dirty = false;
                if (RaviaParameterComparer.For(child.Items).HasChanged(Numbers, out int[] nextItems)) { child.Items = nextItems; dirty = true; }
                if (RaviaParameterComparer.For(child.Selected).HasChanged(SelectedInt, out int nextSel)) { child.Selected = nextSel; dirty = true; }
                if (RaviaParameterComparer.For(child.HasSelection).HasChanged(HasIntSelection, out bool nextHas)) { child.HasSelection = nextHas; dirty = true; }
                var cbInt = new RaviaCallback<int>(this, s_bindIntSelected);
                if (RaviaParameterComparer.For(child.SelectedChanged).HasChanged(cbInt, out RaviaCallback<int> nextCb)) { child.SelectedChanged = nextCb; dirty = true; }
                IntPickerRef = child;
                intRefVisited = true;
                b.RenderChild(child, childId, dirty, mounted);
            }

            {
                bool strMounted = false;
                if (!b.TryGetChild<ZeroGcGenericPicker<string>>(selfId, 3u, 3u, out ZeroGcGenericPicker<string>? strChild, out ComponentId strChildId))
                {
                    strChild = new ZeroGcGenericPicker<string>();
                    strChildId = b.MountChild(selfId, 3u, 3u, strChild);
                    strMounted = true;
                }

                bool strDirty = false;
                if (RaviaParameterComparer.For(strChild.Items).HasChanged(Labels, out string[] nextLabels)) { strChild.Items = nextLabels; strDirty = true; }
                if (RaviaParameterComparer.For(strChild.Selected).HasChanged(SelectedString, out string? nextStrSel)) { strChild.Selected = nextStrSel; strDirty = true; }
                var cbStr = new RaviaCallback<string>(this, s_bindStrSelected);
                if (RaviaParameterComparer.For(strChild.SelectedChanged).HasChanged(cbStr, out RaviaCallback<string> nextStrCb)) { strChild.SelectedChanged = nextStrCb; strDirty = true; }
                StringPickerRef = strChild;
                b.RenderChild(strChild, strChildId, strDirty, strMounted);
            }

            // 3-arg KeyedEventTable ValueTuple<(int, int, int)> button
            Style btnStyle = FrameBuilder.ButtonDefaultStyle;
            b.BindKeyedEvent(selfId, 4u, 2, UiEventKind.Click, new ValueTuple<int, int, int>(1, 2, 3), s_gridThunk);
            _ = b.Box(in btnStyle, selfId.Value, 4u, InteractionFlags.Clickable, eventSlotId: 2);

            b.CloseBox();

            if (!intRefVisited)
            {
                IntPickerRef = null;
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.Click)
            {
                _ = InvokeKeyedEvent(slotId, in e);
            }
        }
    }

    [Fact]
    public void SteadyState_GenericsRefBindAfterMultiArgAndRtl_ZeroGcBytes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new ZeroGcHostPage();
        ComponentId rootId = host.MountRoot(page);

        void RenderFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Initial mount + warmup
        RenderFrame();
        Assert.NotNull(page.IntPickerRef);
        Assert.NotNull(page.StringPickerRef);
        ComponentId intPickerId = page.IntPickerRef!.Id;
        ComponentId strPickerId = page.StringPickerRef!.Id;

        uint intRow2Key = RaviaKeys.Combine(101u, 2u);
        uint intRow1Key = RaviaKeys.Combine(101u, 1u);
        uint strRow1Key = RaviaKeys.Combine(101u, 1u);
        uint strRow0Key = RaviaKeys.Combine(101u, 0u);

        // Verify functional behavior before zero-GC steady-state measurement:
        // 1. 2-arg tuple dispatch on value-type Picker<int> + @bind:after
        host.DispatchEvent(intPickerId, 1, new UiEvent(UiEventKind.Click, stableKey: intRow2Key));
        Assert.Equal(30, page.SelectedInt);
        Assert.Equal(1, page.AfterCount);

        // 2. 2-arg tuple dispatch on ref-type Picker<string> + @bind:after
        host.DispatchEvent(strPickerId, 1, new UiEvent(UiEventKind.Click, stableKey: strRow1Key));
        Assert.Equal("Beta", page.SelectedString);
        Assert.Equal(2, page.AfterCount);

        // 3. 3-arg tuple dispatch on host grid button
        host.DispatchEvent(rootId, 2, new UiEvent(UiEventKind.Click, stableKey: 4u));
        Assert.Equal(1123, page.LastGridEncoded);

        // 4. Conditional @ref unmount clears to null on exact frame, and remount recaptures!
        page.SetShowIntPicker(false);
        RenderFrame();
        Assert.Null(page.IntPickerRef);
        page.SetShowIntPicker(true);
        RenderFrame();
        Assert.NotNull(page.IntPickerRef);
        intPickerId = page.IntPickerRef!.Id;

        // 5. Verify LTR vs RTL NodeLayoutExt per-side border flip on selected item
        page.ToggleDirection(); // -> RTL
        RenderFrame();
        ReadOnlySpan<NodeLayoutExt> rtlExts = arena.ActiveNodeLayoutExts;
        bool sawRtlBorderRight = false;
        for (int i = 0; i < rtlExts.Length; i++)
        {
            if (rtlExts[i].HasPerSideBorders && rtlExts[i].BorderRightPx16 == (ushort)(4 * 16))
            {
                sawRtlBorderRight = true;
                break;
            }
        }

        Assert.True(sawRtlBorderRight, "RTL mode must apply inline-start 4px border on physical Right.");

        page.ToggleDirection(); // -> LTR
        RenderFrame();

        // 6. Steady-state 0 B GC assertion covering:
        //    - Generic value-type Picker<int> + ref-type Picker<string> parameter diffing (zero boxing!)
        //    - @ref assignment
        //    - 2-arg & 3-arg KeyedEventTable ValueTuple dispatch + @bind:after callbacks
        //    - LTR <-> RTL direction toggle + NodeLayoutExt patching + memoization invalidation!
        bool toggle = false;
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                toggle = !toggle;
                host.DispatchEvent(intPickerId, 1, new UiEvent(UiEventKind.Click, stableKey: toggle ? intRow1Key : intRow2Key));
                host.DispatchEvent(strPickerId, 1, new UiEvent(UiEventKind.Click, stableKey: toggle ? strRow0Key : strRow1Key));
                host.DispatchEvent(rootId, 2, new UiEvent(UiEventKind.Click, stableKey: 4u));
                page.ToggleDirection();
                RenderFrame();
            },
            warmupIterations: 4,
            measuredIterations: 20,
            label: "LaneBW2_SteadyState_GenericsRefBindAfterMultiArgAndRtl");
    }
}
