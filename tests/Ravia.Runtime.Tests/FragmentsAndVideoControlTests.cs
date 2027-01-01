using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class FragmentsAndVideoControlTests
{
    [Fact]
    public void Style_And_StyleOverride_ValueEquality_And_LosslessResets_AllocateZeroBytes()
    {
        Style baseStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Px(300f),
            Height = Dimension.Px(200f),
            Padding = new Edges(10f, 20f, 30f, 40f),
            Margin = new Edges(1f, 2f, 3f, 4f),
            Inset = new Edges(5f, 6f, 7f, 8f),
            BorderRadius = new Corners(8f, 8f, 8f, 8f),
            FlexShrink = 1f,
            Background = ColorToken.FromRgba(10, 20, 30, 255),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            ImageFit = ImageFit.Contain,
            AspectRatio = AspectRatioPreset.Video,
        };

        // 1. Style.Equals via IEquatable<Style> & RaviaParameterComparer must not box (0 B GC).
        Style copy = baseStyle;
        Assert.True(baseStyle.Equals(copy));
        Assert.Equal(baseStyle.GetHashCode(), copy.GetHashCode());
        Assert.False(RaviaParameterComparer.For(baseStyle).HasChanged(copy, out _));

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        bool eq = false;
        for (int i = 0; i < 64; i++)
        {
            eq = RaviaParameterComparer.For(baseStyle).HasChanged(copy, out _);
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(eq);
        Assert.Equal(0L, allocAfter - allocBefore);

        // 2. Partial edge override (px-2 -> left/right only) preserves top/bottom, and resets (p-0, rounded-none, shrink-0, w-auto, flags clear) work losslessly.
        var patchValues = Style.Default with
        {
            Width = Dimension.Auto,
            Padding = new Edges(0f, 8f, 0f, 8f),
            BorderRadius = Corners.Zero,
            FlexShrink = 0f,
            Background = ColorToken.Transparent,
            Flags = StyleFlags.None,
        };
        StyleOverrideMask patchMask =
            StyleOverrideMask.Width |
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.RadiusAll |
            StyleOverrideMask.FlexShrink |
            StyleOverrideMask.Background |
            StyleOverrideMask.TextNoWrap |
            StyleOverrideMask.TextEllipsis;

        var ov = new StyleOverride(in patchValues, patchMask);
        Assert.True(ov.HasAny);
        Assert.True(ov.Has(StyleOverrideMask.PaddingLeft));
        Assert.False(ov.Has(StyleOverrideMask.PaddingTop));

        Style merged = ov.Apply(in baseStyle);
        Assert.Equal(Dimension.Auto, merged.Width);
        Assert.Equal(Dimension.Px(200f), merged.Height); // untouched
        Assert.Equal(10f, merged.Padding.Top);           // untouched!
        Assert.Equal(8f, merged.Padding.Right);          // overridden!
        Assert.Equal(30f, merged.Padding.Bottom);        // untouched!
        Assert.Equal(8f, merged.Padding.Left);           // overridden!
        Assert.Equal(Corners.Zero, merged.BorderRadius); // lossless reset!
        Assert.Equal(0f, merged.FlexShrink);             // lossless reset!
        Assert.Equal(ColorToken.Transparent, merged.Background);
        Assert.Equal(StyleFlags.None, merged.Flags & (StyleFlags.TextNoWrap | StyleFlags.TextEllipsis));
        Assert.Equal(ImageFit.Contain, merged.ImageFit); // untouched flag bits preserved!
        Assert.Equal(AspectRatioPreset.Video, merged.AspectRatio);
    }

    [Fact]
    public void RenderFragment_ForceRender_RerendersParentStateWithoutSpuriousOnParametersSet()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new FragmentParentComponent();
        ComponentId parentId = host.MountRoot(parent);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: initial mount triggers OnParametersSet once and renders parent count = 0.
        RenderPass();
        Assert.NotNull(parent.LastChild);
        Assert.Equal(1, parent.LastChild!.ParametersSetCount);
        Assert.Equal(1, parent.LastChild.RenderCount);
        Assert.Equal(0, parent.LastRenderedFragmentCount);

        // Frame 2: mutate parent state referenced inside the fragment ONLY (child parameters unchanged!).
        parent.IncrementCount();
        RenderPass();
        Assert.Equal(1, parent.LastChild.ParametersSetCount); // NO spurious OnParametersSet()!
        Assert.Equal(2, parent.LastChild.RenderCount);        // Child re-rendered via forceRender: true!
        Assert.Equal(1, parent.LastRenderedFragmentCount);    // Fresh parent state observed!

        // Frame 3: change child's actual parameter -> OnParametersSet fires!
        parent.SetChildTitle("Updated");
        RenderPass();
        Assert.Equal(2, parent.LastChild.ParametersSetCount);
        Assert.Equal(3, parent.LastChild.RenderCount);
    }

    [Fact]
    public void UiCommand_ContextCommandTable_RoutesLoopedEvents_And_PrunesOnUnmount()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new ContextCommandParentComponent();
        ComponentId parentId = host.MountRoot(parent);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        RenderPass();
        Assert.Equal(2, host.ContextCommands.ActiveCount);
        Assert.Equal(2, parent.MountedChildren.Count);

        // Click item 0's button -> routes via UiCommand to child 0 ONLY.
        var click0 = new UiEvent(UiEventKind.Click, stableKey: parent.ButtonKeys[0]);
        Assert.True(host.DispatchEvent(parentId, ContextCommandParentComponent.ButtonSlotId, in click0));
        Assert.Equal(1, parent.MountedChildren[0].ToggleCount);
        Assert.Equal(0, parent.MountedChildren[1].ToggleCount);

        // Click item 1's button -> routes via UiCommand to child 1 ONLY.
        var click1 = new UiEvent(UiEventKind.Click, stableKey: parent.ButtonKeys[1]);
        Assert.True(host.DispatchEvent(parentId, ContextCommandParentComponent.ButtonSlotId, in click1));
        Assert.Equal(1, parent.MountedChildren[0].ToggleCount);
        Assert.Equal(1, parent.MountedChildren[1].ToggleCount);

        // Unmount children -> ContextCommandTable prunes both bindings cleanly (no dangling references).
        parent.ShowItems = false;
        parent.MarkDirty();
        RenderPass();
        Assert.Equal(0, host.ContextCommands.ActiveCount);
        Assert.False(host.TryInvokeContextCommand(parentId, ContextCommandParentComponent.ButtonSlotId, in click0));
    }

    [Fact]
    public void StyleOverride_CoversAll50MaskBits_And_EqualityOperators()
    {
        // All 50 bits explicitly set on a single override applied onto Style.Default.
        Style rich = Style.Default with
        {
            Direction = FlexDirection.RowReverse,
            JustifyContent = JustifyContent.SpaceBetween,
            AlignItems = AlignItems.FlexEnd,
            FlexWrap = FlexWrap.Wrap,
            Position = PositionMode.Absolute,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Scroll,
            FontWeight = 700,
            Width = Dimension.Px(100f),
            Height = Dimension.Percent(50f),
            MinWidth = Dimension.Px(10f),
            MinHeight = Dimension.Px(20f),
            MaxWidth = Dimension.Px(400f),
            MaxHeight = Dimension.Px(300f),
            Padding = new Edges(1f, 2f, 3f, 4f),
            Margin = new Edges(5f, 6f, 7f, 8f),
            Inset = new Edges(9f, 10f, 11f, 12f),
            FlexGrow = 2f,
            FlexShrink = 0f,
            FlexBasis = Dimension.Px(64f),
            GapRow = 6f,
            GapColumn = 8f,
            BorderRadius = new Corners(2f, 4f, 6f, 8f),
            BorderWidth = 3f,
            FontSize = 18f,
            LineHeight = 24f,
            Background = ColorToken.FromRgba(1, 2, 3, 255),
            BorderColor = ColorToken.FromRgba(4, 5, 6, 255),
            TextColor = ColorToken.FromRgba(7, 8, 9, 255),
            ShadowOffsetX = 1f,
            ShadowOffsetY = 2f,
            ShadowBlur = 10f,
            ShadowSpread = 2f,
            ShadowColor = ColorToken.FromRgba(0, 0, 0, 128),
            ImageFit = ImageFit.Cover,
            AspectRatio = AspectRatioPreset.Square,
        };
        rich.Flags |= StyleFlags.TextNoWrap | StyleFlags.TextEllipsis;

        StyleOverrideMask allMask = (StyleOverrideMask)((1UL << 50) - 1UL);
        var ov1 = new StyleOverride(in rich, allMask);
        var ov2 = new StyleOverride(in rich, allMask);
        Assert.True(ov1 == ov2);
        Assert.False(ov1 != ov2);
        Assert.True(ov1.Equals((object)ov2));
        Assert.False(ov1.Equals("other"));
        Assert.Equal(ov1.GetHashCode(), ov2.GetHashCode());
        Assert.Equal(0, StyleOverride.None.GetHashCode());
        Assert.True(StyleOverride.None.Apply(Style.Default).Equals(Style.Default));

        Style applied = ov1.Apply(Style.Default);
        Assert.True(applied.Equals(rich));
        Assert.True(applied == rich);
        Assert.False(applied != rich);
        Assert.True(applied.Equals((object)rich));
        Assert.False(applied.Equals("other"));

        // Exercise RenderFragment / RenderFragment<T> / UiCommand value semantics & itemKey invocation.
        var host = new ComponentHost();
        using var arena = new FrameArena();
        var dummy = new FragmentChildComponent();
        ComponentId id = host.MountRoot(dummy);
        RenderFragment f1 = new(dummy, id, static (_, scoped ref _, _, _) => { }, 7u);
        RenderFragment f1Copy = f1;
        RenderFragment f2 = new(dummy, id, static (_, scoped ref _, _, _) => { }, 7u);
        Assert.True(f1.HasValue);
        Assert.Equal(id, f1.OwnerId);
        Assert.Equal(7u, f1.ScopeKey);
        Assert.False(f1.Equals((object)"x"));
        _ = f1.GetHashCode();
        Assert.True(f1 == f1Copy);
        Assert.False(f1 != f1Copy);
        Assert.False(f1 == f2);

        RenderFragment<int> gf1 = new(dummy, id, static (_, scoped ref _, _, _, in _) => { }, 9u);
        RenderFragment<int> gf1Copy = gf1;
        Assert.True(gf1.HasValue);
        Assert.Equal(id, gf1.OwnerId);
        Assert.Equal(9u, gf1.ScopeKey);
        Assert.True(gf1 == gf1Copy);
        Assert.False(gf1 != gf1Copy);
        Assert.True(gf1.Equals((object)gf1Copy));
        Assert.False(gf1.Equals("x"));
        _ = gf1.GetHashCode();

        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        f1.Invoke(ref fb, itemKey: 11u);
        int val = 42;
        gf1.Invoke(ref fb, in val, itemKey: 13u);

        var cmd1 = new UiCommand(id, 3);
        var cmd2 = new UiCommand(id, 3);
        Assert.True(cmd1.IsValid);
        Assert.True(cmd1 == cmd2);
        Assert.False(cmd1 != cmd2);
        Assert.True(cmd1.Equals((object)cmd2));
        Assert.False(cmd1.Equals("x"));
        Assert.Equal(cmd1.GetHashCode(), cmd2.GetHashCode());
        Assert.False(UiCommand.None.IsValid);

        // Exercise ContextCommandTable resize (>8 entries) and Clear().
        for (ushort slot = 1; slot <= 12; slot++)
        {
            host.BindContextCommand(id, slot, slot, UiEventKind.Click, new UiCommand(id, slot));
        }

        Assert.Equal(12, host.ContextCommands.ActiveCount);
        host.Clear();
        Assert.Equal(0, host.ContextCommands.ActiveCount);
    }

    // ---- Test helper components ----

    private sealed class FragmentChildComponent : RaviaComponent
    {
        public int ParametersSetCount { get; private set; }
        public int RenderCount { get; private set; }

        [Parameter] public string? Title { get; set; }
        [Parameter] public RenderFragment ChildContent { get; set; }

        protected override void OnParametersSet() => ParametersSetCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Style s = Style.Default;
            _ = b.OpenCol(in s);
            ChildContent.Invoke(ref b);
            b.CloseCol();
        }
    }

    private sealed class FragmentParentComponent : RaviaComponent
    {
        private int _count;
        private string _childTitle = "Initial";

        public FragmentChildComponent? LastChild { get; private set; }
        public int LastRenderedFragmentCount { get; private set; } = -1;

        public void IncrementCount()
        {
            _count++;
            StateHasChanged();
        }

        public void SetChildTitle(string title)
        {
            _childTitle = title;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild<FragmentChildComponent>(selfId, 1u, 0u, out FragmentChildComponent? child, out ComponentId childId))
            {
                child = new FragmentChildComponent();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            LastChild = child;
            bool changed = false;
            if (RaviaParameterComparer.For(child.Title).HasChanged(_childTitle, out string? nextTitle))
            {
                child.Title = nextTitle;
                changed = true;
            }

            var frag = new RenderFragment(this, selfId, FragThunk, 0u);
            if (RaviaParameterComparer.For(child.ChildContent).HasChanged(frag, out RenderFragment nextFrag))
            {
                child.ChildContent = nextFrag;
                changed = true;
            }

            b.RenderChild(child, childId, changed, forceRender: true);
        }

        private static void FragThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey) =>
            ((FragmentParentComponent)owner).FragBody(ref b, selfId, scopeKey);

        private void FragBody(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey)
        {
            _ = selfId;
            _ = scopeKey;
            LastRenderedFragmentCount = _count;
            Style s = Style.Default;
            _ = b.Text(in s, $"Count={_count}");
        }
    }

    private sealed class ContextCommandChildComponent : RaviaComponent
    {
        private const ushort ToggleSlot = 1;
        public int ToggleCount { get; private set; }

        [Parameter] public RenderFragment<UiCommand> Body { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var cmd = new UiCommand(selfId, ToggleSlot);
            Body.Invoke(ref b, in cmd);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ToggleSlot && e.Kind == UiEventKind.Click)
            {
                ToggleCount++;
            }
        }
    }

    private sealed class ContextCommandParentComponent : RaviaComponent
    {
        public const ushort ButtonSlotId = 1;
        public bool ShowItems { get; set; } = true;
        public List<ContextCommandChildComponent> MountedChildren { get; } = new();
        public List<uint> ButtonKeys { get; } = new();

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            MountedChildren.Clear();
            ButtonKeys.Clear();
            if (!ShowItems)
            {
                return;
            }

            for (uint i = 0; i < 2; i++)
            {
                uint itemKey = RaviaKeys.Combine(10u, i);
                if (!b.TryGetChild<ContextCommandChildComponent>(selfId, 1u, itemKey, out ContextCommandChildComponent? child, out ComponentId childId))
                {
                    child = new ContextCommandChildComponent();
                    childId = b.MountChild(selfId, 1u, itemKey, child);
                }

                MountedChildren.Add(child);
                var frag = new RenderFragment<UiCommand>(this, selfId, BodyThunk, itemKey);
                bool changed = false;
                if (RaviaParameterComparer.For(child.Body).HasChanged(frag, out RenderFragment<UiCommand> nextFrag))
                {
                    child.Body = nextFrag;
                    changed = true;
                }

                b.RenderChild(child, childId, changed, forceRender: true);
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ButtonSlotId && e.Kind == UiEventKind.Click)
            {
                _ = InvokeContextCommand(slotId, in e);
            }
        }

        private static void BodyThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in UiCommand cmd) =>
            ((ContextCommandParentComponent)owner).BodyImpl(ref b, selfId, scopeKey, in cmd);

        private void BodyImpl(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in UiCommand cmd)
        {
            uint key = RaviaKeys.Combine(1u, scopeKey);
            ButtonKeys.Add(key);
            b.BindContextCommand(selfId, key, ButtonSlotId, UiEventKind.Click, cmd);
            Style s = FrameBuilder.ButtonDefaultStyle;
            _ = b.OpenButton(in s, selfId.Value, key, InteractionFlags.Clickable, ButtonSlotId);
            b.CloseButton();
        }
    }
}
