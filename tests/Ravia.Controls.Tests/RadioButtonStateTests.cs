using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Pure managed state-transition tests for <see cref="RadioButton{TValue}"/> and <see cref="RadioGroup{TValue}"/>
/// exercising <c>OnParametersSet</c>, <c>Render</c>, <c>DispatchEvent</c>, <c>OnUnmount</c>, memoization,
/// upstream node shifts, RTL keyboard navigation, and steady-state <c>0 B</c> GC without <c>Ravia.Testing</c>, GPU, or host code.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class RadioButtonStateTests
{
    public enum BillingTier : byte
    {
        Starter = 0,
        Pro = 1,
        Team = 2,
        Enterprise = 3,
    }

    private sealed class PureRadioGroupHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_children =
            static (owner, ref b, ownerId, _) => ((PureRadioGroupHost)owner).RenderButtons(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<BillingTier> s_onValue = static (o, v) =>
        {
            var h = (PureRadioGroupHost)o;
            h.Selected = v;
            h.SelectionChangeCount++;
            h.StateHasChanged();
        };

        public BillingTier Selected { get; set; } = BillingTier.Starter;
        public bool GroupDisabled { get; set; }
        public bool TeamDisabled { get; set; } = true;
        public bool ShowEnterprise { get; set; } = true;
        public Orientation Orientation { get; set; } = Orientation.Vertical;
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int UpstreamBoxes { get; set; }
        public int SelectionChangeCount { get; private set; }
        public RadioGroup<BillingTier>? GroupRef { get; private set; }
        public RadioButton<BillingTier>? StarterRef { get; private set; }
        public RadioButton<BillingTier>? ProRef { get; private set; }
        public RadioButton<BillingTier>? TeamRef { get; private set; }
        public RadioButton<BillingTier>? EnterpriseRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style col = Style.Default with { Width = Dimension.Percent(100f), Direction = FlexDirection.Column };
                _ = b.OpenBox(in col);

                Style spacer = Style.Default with { Width = Dimension.Px(4f), Height = Dimension.Px(1f) };
                for (int i = 0; i < UpstreamBoxes; i++)
                {
                    _ = b.Box(in spacer);
                }

                if (!b.TryGetChild(selfId, 1u, 0u, out RadioGroup<BillingTier>? grp, out ComponentId grpId))
                {
                    grp = new RadioGroup<BillingTier>();
                    grpId = b.MountChild(selfId, 1u, 0u, grp);
                }

                GroupRef = grp;
                grp.Value = Selected;
                grp.ValueChanged = new RaviaCallback<BillingTier>(this, s_onValue);
                grp.Orientation = Orientation;
                grp.Disabled = GroupDisabled;
                grp.AriaLabel = "Billing tier";
                grp.TestId = "radio-group";
                grp.ChildContent = new RenderFragment(this, selfId, s_children);
                b.RenderChild(grp, grpId, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }

        private void RenderButtons(scoped ref FrameBuilder b, ComponentId selfId)
        {
            StarterRef = RenderButton(ref b, selfId, 10u, BillingTier.Starter, "Starter", false, "rb-starter");
            ProRef = RenderButton(ref b, selfId, 11u, BillingTier.Pro, "Pro", false, "rb-pro");
            TeamRef = RenderButton(ref b, selfId, 12u, BillingTier.Team, "Team", TeamDisabled, "rb-team");
            if (ShowEnterprise)
            {
                EnterpriseRef = RenderButton(ref b, selfId, 13u, BillingTier.Enterprise, "Enterprise", false, "rb-enterprise");
            }
            else
            {
                EnterpriseRef = null;
            }
        }

        private static RadioButton<BillingTier> RenderButton(
            scoped ref FrameBuilder b,
            ComponentId selfId,
            uint callSiteId,
            BillingTier val,
            string label,
            bool disabled,
            string testId)
        {
            if (!b.TryGetChild(selfId, callSiteId, 0u, out RadioButton<BillingTier>? btn, out ComponentId btnId))
            {
                btn = new RadioButton<BillingTier>();
                btnId = b.MountChild(selfId, callSiteId, 0u, btn);
            }

            bool changed = btn.Value != val ||
                !string.Equals(btn.Label, label, StringComparison.Ordinal) ||
                btn.Disabled != disabled;
            btn.Value = val;
            btn.Label = label;
            btn.Disabled = disabled;
            btn.TestId = testId;
            // Deliberately pass paramsChanged: changed so clean siblings stay memoized.
            b.RenderChild(btn, btnId, paramsChanged: changed);
            return btn;
        }
    }

    private static void RenderFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        InteractionSnapshot interaction = default)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(600f, 400f, 1f, in interaction, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }

    private static uint FindNodeIndexForComponent(FrameArena arena, ComponentId ownerId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == ownerId.Value && nodes[i].StableKey == 0x5244_4254u)
            {
                return (uint)i;
            }
        }

        return ElementNode.NoneIndex;
    }

    [Fact]
    public void RadioButton_DisabledAndGroupDisabled_OnParametersSetAndDispatchEvent_EnforceSelectionAndNavState()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new PureRadioGroupHost();
        ComponentId rootId = host.MountRoot(root);

        RenderFrame(arena, host, rootId);
        Assert.Equal(4, root.GroupRef!.RegisteredCount);
        Assert.NotNull(root.StarterRef);
        Assert.NotNull(root.ProRef);
        Assert.NotNull(root.TeamRef);
        Assert.NotNull(root.EnterpriseRef);

        // Check emitted a11y metadata and interaction flags for selected vs unselected vs disabled options.
        uint starterIdx = FindNodeIndexForComponent(arena, root.StarterRef.Id);
        uint teamIdx = FindNodeIndexForComponent(arena, root.TeamRef.Id);
        Assert.NotEqual(ElementNode.NoneIndex, starterIdx);
        Assert.NotEqual(ElementNode.NoneIndex, teamIdx);

        Assert.True(host.AccessibilityMetadata.TryGetNodeMetadata(starterIdx, out NodeMetadataSnapshot starterMeta));
        Assert.Equal(AccessibilityRole.CheckBox, starterMeta.RoleOverride);
        Assert.Equal("Selected", starterMeta.Value);

        ElementNode teamNode = arena.ActiveNodes[(int)teamIdx];
        Assert.Equal(InteractionFlags.None, teamNode.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, teamNode.EventSlotId);
        Assert.True(host.AccessibilityMetadata.IsNodeDisabled(teamIdx));

        // Direct click on disabled Team option is ignored cleanly.
        var click = new UiEvent(UiEventKind.Click);
        root.TeamRef.DispatchEvent(1, in click);
        Assert.Equal(BillingTier.Starter, root.Selected);

        // Click on Pro selects Pro; Space/Enter on Enterprise selects Enterprise.
        root.ProRef.DispatchEvent(1, in click);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId);

        var enterKey = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Enter);
        root.EnterpriseRef.DispatchEvent(1, in enterKey);
        Assert.Equal(BillingTier.Enterprise, root.Selected);
        RenderFrame(arena, host, rootId);

        var spaceKey = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Space);
        root.StarterRef.DispatchEvent(1, in spaceKey);
        Assert.Equal(BillingTier.Starter, root.Selected);
        RenderFrame(arena, host, rootId);

        // Vertical arrow navigation skips disabled Team (Starter -> Pro -> Enterprise -> Starter) + Home/End.
        var keyDown = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Down);
        var keyUp = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Up);
        var keyHome = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Home);
        var keyEnd = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.End);

        root.StarterRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId);

        root.ProRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Enterprise, root.Selected); // Skipped disabled Team!
        RenderFrame(arena, host, rootId);

        root.EnterpriseRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Starter, root.Selected); // Wrapped!
        RenderFrame(arena, host, rootId);

        root.StarterRef.DispatchEvent(1, in keyUp);
        Assert.Equal(BillingTier.Enterprise, root.Selected);
        RenderFrame(arena, host, rootId);

        root.EnterpriseRef.DispatchEvent(1, in keyHome);
        Assert.Equal(BillingTier.Starter, root.Selected);
        RenderFrame(arena, host, rootId);

        root.StarterRef.DispatchEvent(1, in keyEnd);
        Assert.Equal(BillingTier.Enterprise, root.Selected);
        RenderFrame(arena, host, rootId);

        // Horizontal + RTL mirroring: Left advances forward (Starter -> Pro), Right moves backward (Pro -> Starter).
        root.Orientation = Orientation.Horizontal;
        root.Direction = TextDirection.Rtl;
        root.Selected = BillingTier.Starter;
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);

        var keyLeft = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Left);
        var keyRight = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right);
        root.StarterRef.DispatchEvent(1, in keyLeft);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId);

        root.ProRef.DispatchEvent(1, in keyRight);
        Assert.Equal(BillingTier.Starter, root.Selected);
        RenderFrame(arena, host, rootId);

        // Toggling TeamDisabled=false updates OnParametersSet registration so Team becomes navigable.
        root.Orientation = Orientation.Vertical;
        root.Direction = TextDirection.Ltr;
        root.TeamDisabled = false;
        root.Selected = BillingTier.Pro;
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);

        root.ProRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Team, root.Selected);
        RenderFrame(arena, host, rootId);

        // GroupDisabled=true blocks all selection and keyboard navigation via OnParametersSet + DispatchEvent.
        root.GroupDisabled = true;
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);

        root.StarterRef.DispatchEvent(1, in click);
        root.StarterRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Team, root.Selected);

        // Unmounting an option removes it from the coordinator cleanly.
        root.GroupDisabled = false;
        root.ShowEnterprise = false;
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);
        Assert.Equal(3, root.GroupRef.RegisteredCount);
    }

    [Fact]
    public void RadioButton_MemoizedSiblings_UpstreamNodeShift_AndSteadyStateZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new PureRadioGroupHost();
        ComponentId rootId = host.MountRoot(root);

        RenderFrame(arena, host, rootId);
        Assert.Equal(4, root.GroupRef!.RegisteredCount);

        // Re-rendering with unchanged Value keeps all 4 RadioButtons memoized while preserving coordinator entries.
        long memoBefore = host.MemoizedSubtreeHitCount;
        root.UpstreamBoxes = 40;
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);
        Assert.True(host.MemoizedSubtreeHitCount >= memoBefore + 4, "Clean RadioButtons must hit subtree memoization.");
        Assert.Equal(4, root.GroupRef.RegisteredCount);

        // Hover ONLY Pro so Pro alone re-renders at the shifted FrameArena offset; group-relative ordering stays exact!
        var hoverPro = new InteractionSnapshot(hoveredComponentId: root.ProRef!.Id.Value, hoveredStableKey: 0x5244_4254u);
        host.MarkComponentDirty(root.ProRef.Id);
        RenderFrame(arena, host, rootId, hoverPro);

        var keyDown = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Down);
        var keyUp = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Up);
        root.StarterRef!.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId, hoverPro);

        root.ProRef.DispatchEvent(1, in keyDown);
        Assert.Equal(BillingTier.Enterprise, root.Selected); // Skipped disabled Team in strict group-relative order!
        RenderFrame(arena, host, rootId, hoverPro);

        root.EnterpriseRef!.DispatchEvent(1, in keyUp);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId, hoverPro);

        // Steady-state 0 B GC proof for RadioButton<enum> keyboard state transitions + pure arena render (zero boxing).
        RadioButton<BillingTier> activeBtn = root.ProRef;
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                activeBtn.DispatchEvent(1, in keyDown);
                RenderFrame(arena, host, rootId);
                activeBtn.DispatchEvent(1, in keyUp);
                RenderFrame(arena, host, rootId);
            },
            warmupIterations: 4,
            measuredIterations: 12,
            label: "RadioButtonPureStateZeroGc");

        // Group unmount clears coordinator cleanly.
        host.Clear();
        Assert.Equal(0, root.GroupRef.RegisteredCount);
    }
}
