using Ravia.Tests;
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

    private sealed class UnstyledRadioHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_children =
            static (owner, ref b, ownerId, _) => ((UnstyledRadioHost)owner).RenderButtons(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<BillingTier> s_onValue = static (o, v) =>
        {
            var h = (UnstyledRadioHost)o;
            h.Selected = v;
            h.StateHasChanged();
        };

        public ViewportInfo Viewport { get; set; } = ViewportInfo.Create(600f, 400f, 1f, SafeAreaInsets.Zero, InputModality.Pointer);
        public BillingTier Selected { get; set; } = BillingTier.Starter;
        public StyleOverride UnstyledLocalStyle { get; set; }
        public StyleVariantId UnstyledVariant { get; set; }
        public StyleClassId UnstyledPublicClass { get; set; }
        public RadioButton<BillingTier>? StyledRef { get; private set; }
        public RadioButton<BillingTier>? UnstyledRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ViewportInfo viewport = Viewport;
            using (b.PushCascadingValue(selfId, 2u, 0u, in viewport))
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out RadioGroup<BillingTier>? grp, out ComponentId grpId))
                {
                    grp = new RadioGroup<BillingTier>();
                    grpId = b.MountChild(selfId, 1u, 0u, grp);
                }

                grp.Value = Selected;
                grp.ValueChanged = new RaviaCallback<BillingTier>(this, s_onValue);
                grp.ChildContent = new RenderFragment(this, selfId, s_children);
                b.RenderChild(grp, grpId, paramsChanged: true, forceRender: true);
            }
        }

        private void RenderButtons(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 20u, 0u, out RadioButton<BillingTier>? styled, out ComponentId styledId))
            {
                styled = new RadioButton<BillingTier>();
                styledId = b.MountChild(selfId, 20u, 0u, styled);
            }

            styled.Value = BillingTier.Starter;
            styled.Label = "Styled";
            styled.Unstyled = false;
            styled.TestId = "rb-styled";
            b.RenderChild(styled, styledId, paramsChanged: true, forceRender: true);
            StyledRef = styled;

            if (!b.TryGetChild(selfId, 21u, 0u, out RadioButton<BillingTier>? unstyled, out ComponentId unstyledId))
            {
                unstyled = new RadioButton<BillingTier>();
                unstyledId = b.MountChild(selfId, 21u, 0u, unstyled);
            }

            unstyled.Value = BillingTier.Pro;
            unstyled.Label = "Unstyled";
            unstyled.Unstyled = true;
            unstyled.StyleVariant = UnstyledVariant;
            unstyled.PublicClass = UnstyledPublicClass;
            unstyled.Style = UnstyledLocalStyle;
            unstyled.TestId = "rb-unstyled";
            b.RenderChild(unstyled, unstyledId, paramsChanged: true, forceRender: true);
            UnstyledRef = unstyled;
        }
    }

    [Fact]
    public void RadioButton_Unstyled_StripsVisualDefaultsAndStylesheetRules_PreservesStructureFocusTouchAndLocalStyleZeroGc()
    {
        StyleVariantId cardVariant = StyleVariantId.FromName("card");
        StyleClassId pillBorderClass = StyleClassId.FromName("pill-border");
        ColorToken globalBg = ColorToken.FromHexRgba(0x112233FFu);
        ColorToken hoverBg = ColorToken.FromHexRgba(0x445566FFu);
        ColorToken variantBg = ColorToken.FromHexRgba(0x778899FFu);
        ColorToken classBorder = ColorToken.FromHexRgba(0xAA00BBFFu);
        ColorToken localBg = ColorToken.FromHexRgba(0x00AA55FFu);

        StyleOverride globalRule = StyleOverride.Empty
            .WithPadding(new Edges(18f, 22f, 18f, 22f))
            .WithBorderRadius(Corners.All(14f))
            .WithBackground(globalBg);
        StyleOverride hoverRule = StyleOverride.Empty.WithBackground(hoverBg);
        StyleOverride variantRule = StyleOverride.Empty.WithBackground(variantBg);
        StyleOverride publicClassRule = StyleOverride.Empty
            .WithBorderWidth(2f)
            .WithBorderColor(classBorder);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("RadioUnstyledTest"),
            "RadioUnstyledTest",
            version: 1u,
            rules:
            [
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.RadioButton), in globalRule),
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.RadioButton, State: StyleConditionBucket.Hover), in hoverRule),
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.RadioButton, Variant: cardVariant), in variantRule),
            ],
            publicClasses:
            [
                new(pillBorderClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in publicClassRule, StyleImpact.Paint),
            ]);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provider);

        var root = new UnstyledRadioHost { UnstyledVariant = cardVariant };
        ComponentId rootId = host.MountRoot(root);

        // 1. Pointer modality, base state: styled receives stylesheet rules; unstyled strips both visual defaults and stylesheet/variant rules.
        RenderFrame(arena, host, rootId);
        uint styledIdx = FindNodeIndexForComponent(arena, root.StyledRef!.Id);
        uint unstyledIdx = FindNodeIndexForComponent(arena, root.UnstyledRef!.Id);
        Assert.NotEqual(ElementNode.NoneIndex, styledIdx);
        Assert.NotEqual(ElementNode.NoneIndex, unstyledIdx);

        Style styledStyle = arena.ActiveNodes[(int)styledIdx].Style;
        Assert.Equal(new Edges(18f, 22f, 18f, 22f), styledStyle.Padding);
        Assert.Equal(Corners.All(14f), styledStyle.BorderRadius);
        Assert.Equal(globalBg, styledStyle.Background);

        Style unstyledStyle = arena.ActiveNodes[(int)unstyledIdx].Style;
        Assert.Equal(Edges.Zero, unstyledStyle.Padding);
        Assert.Equal(Corners.Zero, unstyledStyle.BorderRadius);
        Assert.Equal(ColorToken.Transparent, unstyledStyle.Background);
        Assert.Equal(FlexDirection.Row, unstyledStyle.Direction);
        Assert.Equal(AlignItems.Center, unstyledStyle.AlignItems);
        Assert.Equal(10f, unstyledStyle.GapColumn);
        Assert.Equal(Dimension.Px(44f), unstyledStyle.MinWidth);
        Assert.Equal(Dimension.Px(34f), unstyledStyle.MinHeight);

        // Accessibility & interaction semantics stay intact on Unstyled RadioButton.
        Assert.True(host.AccessibilityMetadata.TryGetNodeMetadata(unstyledIdx, out NodeMetadataSnapshot metaBefore));
        Assert.Equal(AccessibilityRole.CheckBox, metaBefore.RoleOverride);
        Assert.Equal("Unselected", metaBefore.Value);

        var click = new UiEvent(UiEventKind.Click);
        root.UnstyledRef.DispatchEvent(1, in click);
        Assert.Equal(BillingTier.Pro, root.Selected);
        RenderFrame(arena, host, rootId);
        unstyledIdx = FindNodeIndexForComponent(arena, root.UnstyledRef.Id);
        Assert.True(host.AccessibilityMetadata.TryGetNodeMetadata(unstyledIdx, out NodeMetadataSnapshot metaAfter));
        Assert.Equal("Selected", metaAfter.Value);

        // 2. Hover state: styled receives hover stylesheet rule; unstyled strips both s_hoverVisualDefaults and hover stylesheet rule.
        var hoverStyled = new InteractionSnapshot(hoveredComponentId: root.StyledRef.Id.Value, hoveredStableKey: 0x5244_4254u);
        RenderFrame(arena, host, rootId, hoverStyled);
        styledIdx = FindNodeIndexForComponent(arena, root.StyledRef.Id);
        Assert.Equal(hoverBg, arena.ActiveNodes[(int)styledIdx].Style.Background);

        var hoverUnstyled = new InteractionSnapshot(hoveredComponentId: root.UnstyledRef.Id.Value, hoveredStableKey: 0x5244_4254u);
        RenderFrame(arena, host, rootId, hoverUnstyled);
        unstyledIdx = FindNodeIndexForComponent(arena, root.UnstyledRef.Id);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[(int)unstyledIdx].Style.Background);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[(int)unstyledIdx].Style.Padding);

        // 3. Keyboard focus ring stays enforced even when Unstyled = true.
        var focusUnstyled = new InteractionSnapshot(
            focusedComponentId: root.UnstyledRef.Id.Value,
            focusedStableKey: 0x5244_4254u,
            isKeyboardFocus: true);
        RenderFrame(arena, host, rootId, focusUnstyled);
        unstyledIdx = FindNodeIndexForComponent(arena, root.UnstyledRef.Id);
        Style focusedStyle = arena.ActiveNodes[(int)unstyledIdx].Style;
        Assert.True(focusedStyle.BorderWidth >= 1.5f);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedStyle.BorderColor);

        // 4. Local Style overrides + PublicClass apply on Unstyled, while Touch modality still enforces 44x44 pt floor.
        root.Viewport = ViewportInfo.Create(600f, 400f, 1f, SafeAreaInsets.Zero, InputModality.Touch);
        root.UnstyledPublicClass = pillBorderClass;
        root.UnstyledLocalStyle = StyleOverride.Empty
            .WithPadding(new Edges(3f, 5f, 3f, 5f))
            .WithBackground(localBg)
            .WithMinWidth(Dimension.Px(16f))
            .WithMinHeight(Dimension.Px(16f));
        root.NotifyChanged();
        RenderFrame(arena, host, rootId);
        unstyledIdx = FindNodeIndexForComponent(arena, root.UnstyledRef.Id);
        Style touchLocalStyle = arena.ActiveNodes[(int)unstyledIdx].Style;
        Assert.Equal(new Edges(3f, 5f, 3f, 5f), touchLocalStyle.Padding);
        Assert.Equal(localBg, touchLocalStyle.Background);
        Assert.Equal(2f, touchLocalStyle.BorderWidth);
        Assert.Equal(classBorder, touchLocalStyle.BorderColor);
        Assert.Equal(Dimension.Px(ControlMetrics.MinTouchTargetPt), touchLocalStyle.MinWidth);
        Assert.Equal(Dimension.Px(ControlMetrics.MinTouchTargetPt), touchLocalStyle.MinHeight);

        // 5. Steady-state 0 B GC proof for Unstyled RadioButton render under active style provider.
        ZeroGcTestHelper.AssertZeroAllocations(
            () => RenderFrame(arena, host, rootId, focusUnstyled),
            warmupIterations: 4,
            measuredIterations: 12,
            label: "RadioButtonUnstyledZeroGc");
    }
}
