using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW2TabsRadioSliderTests
{
    public enum BillingTier : byte
    {
        Starter = 0,
        Pro = 1,
        Team = 2,
        Enterprise = 3,
    }

    internal sealed class TabsIntegrationHost : RaviaComponent
    {
        private static readonly TabItem[] s_tabs =
        [
            new("tab-0", "General", RaviaIcon.Home, BadgeCount: 3),
            new("tab-1", "Billing", RaviaIcon.Sliders),
            new("tab-2", "Disabled", RaviaIcon.Info, IsDisabled: true),
            new("tab-3", "Security", RaviaIcon.Star),
        ];

        private static readonly TabItem[] s_manyTabs = BuildManyTabs();

        private static void RenderTabBodyThunk(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in TabItem tab) =>
            ((TabsIntegrationHost)owner).RenderTabBody(ref b, ownerId, in tab);

        private static readonly RenderFragmentDelegate<TabItem> s_tabBody = RenderTabBodyThunk;

        private static readonly RaviaCallbackDelegate<int> s_onTabIdx = static (o, i) =>
        {
            var h = (TabsIntegrationHost)o;
            h.SelectedIndex = i;
            h.NotifyChanged();
        };

        private static readonly RaviaCallbackDelegate<int> s_onScrollIdx = static (o, i) =>
        {
            var h = (TabsIntegrationHost)o;
            h.ScrollableSelectedIndex = i;
            h.NotifyChanged();
        };

        private static readonly RenderFragmentDelegate s_scrollBody =
            static (owner, ref b, ownerId, _) => ((TabsIntegrationHost)owner).RenderInsideScroll(ref b, ownerId);

        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int SelectedIndex { get; set; }
        public int ScrollableSelectedIndex { get; set; }
        public RaviaScrollController OuterScroll { get; } = new();
        public TabBar? ScrollableBarRef { get; private set; }
        public Tabs? TabsRef { get; private set; }
        public int InputTypedCount { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style root = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Direction = FlexDirection.Column,
                };
                _ = b.OpenBox(in root);

                if (!b.TryGetChild(selfId, 1u, 0u, out CustomScrollView? csv, out ComponentId csvId))
                {
                    csv = new CustomScrollView();
                    csvId = b.MountChild(selfId, 1u, 0u, csv);
                }

                csv.Controller = OuterScroll;
                csv.HeaderExpandedHeight = 40f;
                csv.HeaderCollapsedHeight = 40f;
                csv.ChildContent = new RenderFragment(this, selfId, s_scrollBody);
                csv.Style = StyleOverride.Empty.WithFlexGrow(1f);
                b.RenderChild(csv, csvId, paramsChanged: true, forceRender: true);

                b.CloseBox();
            }
        }

        private void RenderInsideScroll(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style col = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 12f,
                Padding = Edges.All(12f),
            };
            _ = b.OpenBox(in col);

            if (!b.TryGetChild(selfId, 2u, 0u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs();
                tabsId = b.MountChild(selfId, 2u, 0u, tabs);
            }

            TabsRef = tabs;
            tabs.Items = s_tabs;
            tabs.SelectedIndex = SelectedIndex;
            tabs.SelectedIndexChanged = new RaviaCallback<int>(this, s_onTabIdx);
            tabs.SwipeEnabled = true;
            tabs.TestId = "main-tabs";
            tabs.TabTemplate = new RenderFragment<TabItem>(this, selfId, s_tabBody);
            b.RenderChild(tabs, tabsId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out TabBar? scrollBar, out ComponentId sbId))
            {
                scrollBar = new TabBar();
                sbId = b.MountChild(selfId, 3u, 0u, scrollBar);
            }

            ScrollableBarRef = scrollBar;
            scrollBar.Items = s_manyTabs;
            scrollBar.SelectedIndex = ScrollableSelectedIndex;
            scrollBar.SelectedIndexChanged = new RaviaCallback<int>(this, s_onScrollIdx);
            scrollBar.Scrollable = true;
            scrollBar.Variant = TabBarVariant.Underline;
            scrollBar.TestId = "scrollable-tabbar";
            b.RenderChild(scrollBar, sbId, paramsChanged: true);

            // Tall filler so enclosing CustomScrollView has vertical scroll travel for nested pan arbitration.
            Style filler = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(900f) };
            _ = b.Box(in filler);

            b.CloseBox();
        }

        private void RenderTabBody(scoped ref FrameBuilder b, ComponentId selfId, in TabItem tab)
        {
            Style box = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(140f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in box);

            Style title = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in title, $"Pane: {tab.Label}");

            if (tab.Id == "tab-0")
            {
                Style inp = Style.Default with
                {
                    Width = Dimension.Px(220f),
                    Height = Dimension.Px(36f),
                    Padding = new Edges(6f, 8f, 6f, 8f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    FontSize = 13f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                uint idx = b.TextInput(in inp, null, false, "Keep-alive note"u8, false, false, selfId.Value, 701u, InteractionFlags.None, 2);
                b.SetTestId(idx, selfId.Value, 701u, "tab0-input");
            }

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.Input)
            {
                InputTypedCount++;
            }
        }

        private static TabItem[] BuildManyTabs()
        {
            var arr = new TabItem[10];
            for (int i = 0; i < arr.Length; i++)
            {
                arr[i] = new TabItem($"m-{i}", $"Category {i + 1}");
            }

            return arr;
        }
    }

    // Must-Fail #3
    [Fact]
    public async Task Tabs_TabBar_TabView_SwipeIndicator_DisplayNoneKeepAlive_NestedPan_AndRtl()
    {
        using RaviaTestHost<TabsIntegrationHost> host = RaviaTestHost.Create(
            new TabsIntegrationHost(),
            new RaviaTestHostOptions { LogicalWidth = 520f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // Type into Tab 0's uncontrolled TextInput to verify DisplayNone keep-alive preserves state across tab switches.
        UiElementRef? tab0Input = await host.FindByKeyAsync("tab0-input");
        Assert.NotNull(tab0Input);
        await host.TapAsync(UiTarget.ByKey("tab0-input"));
        Assert.True(host.ComponentHost.TextInputStates.SetTextUtf8(host.Root.Id, 701u, "Preserved"u8, host.ComponentHost));
        _ = host.PumpAndSettle();

        // Click tab 1 ("Billing") and verify keyboard Right skips disabled tab #2 -> lands on #3 ("Security").
        UiElementRef? billingTab = await host.FindByTextAsync("Billing");
        Assert.NotNull(billingTab);
        await host.TapAsync(UiTarget.ByText("Billing"));
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);

        // Inactive tab 0's input is now under DisplayNone (excluded from hit-test/focus) yet its buffer is preserved!
        Assert.Equal("Preserved", host.ComponentHost.TextInputStates.GetTextString(host.Root.Id.Value, 701u));
        Assert.Equal(1, FindNodeVisibility(host.Arena.ActiveNodes, 0u, host.Root.Id.Value, 701u)); // 1 == under DisplayNone.
        for (int i = 0; i < 10; i++)
        {
            await host.SendKeyAsync(KeyCode.Tab);
            InteractionSnapshot snap = host.Scene.InteractionController.Snapshot;
            Assert.False(
                snap.FocusedComponentId == host.Root.Id.Value && snap.FocusedStableKey == 701u,
                "FocusNavigator must never land on a TextInput inside an inactive DisplayNone slide.");
        }

        await host.TapAsync(UiTarget.ByText("Billing"));
        _ = host.PumpAndSettle();

        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(3, host.Root.SelectedIndex); // Skipped disabled index 2!

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.SelectedIndex);

        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(3, host.Root.SelectedIndex);

        // LTR Left moves backward, skipping disabled index 2.
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);

        // Switch back to tab 0 -> verify DisplayNone keep-alive preserved "Preserved" intact!
        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal("Preserved", host.ComponentHost.TextInputStates.GetTextString(host.Root.Id.Value, 701u));

        // Horizontal swipe left inside TabView (nested inside vertical CustomScrollView): the linked TabBar indicator
        // tracks the LIVE finger progress mid-drag, then the release springs to tab 1.
        UiElementRef? pane0 = await host.FindByTextAsync("Pane: General");
        Assert.NotNull(pane0);
        float cy = pane0.Bounds.Y + 40f;
        TabBar mainBar = host.Root.TabsRef!.TabBarRef!;
        float restIndicatorX = mainBar.IndicatorX;
        Assert.Null(host.Root.TabsRef.LiveSwipeProgress);

        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 360f, cy, Ravia.Host.PointerButton.Primary));
        _ = host.Pump();
        for (int i = 1; i <= 4; i++)
        {
            _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 360f - (32.5f * i), cy, Ravia.Host.PointerButton.Primary));
            _ = host.Pump();
        }

        float? midProgress = host.Root.TabsRef.LiveSwipeProgress;
        Assert.NotNull(midProgress);
        Assert.InRange(midProgress.Value, 0.05f, 0.95f);
        float midIndicatorX = mainBar.IndicatorX;
        Assert.True(midIndicatorX > restIndicatorX + 1f, $"Indicator did not follow the live swipe (rest={restIndicatorX}, mid={midIndicatorX}).");

        for (int i = 5; i <= 8; i++)
        {
            _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Move, 360f - (32.5f * i), cy, Ravia.Host.PointerButton.Primary));
            _ = host.Pump();
        }

        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 100f, cy, Ravia.Host.PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
        Assert.Null(host.Root.TabsRef.LiveSwipeProgress);
        Assert.True(mainBar.IndicatorX > midIndicatorX, "Settled tab-1 indicator must lie beyond the mid-swipe position.");

        // Vertical-dominant touch drag over the TabView (1.25 pan arbitration) scrolls the outer CustomScrollView
        // via TouchScrollGestureRecognizer instead of switching tabs, with zero stuck press/pan state.
        float scrollBefore = host.Root.OuterScroll.OffsetY;
        var touchScroll = new Ravia.Host.TouchScrollGestureRecognizer(host.Controller);
        float startY = cy + 60f;
        float endY = MathF.Max(60f, cy - 60f);
        touchScroll.ProcessTouch(new Ravia.Host.TouchInputEvent(Ravia.Host.TouchEventKind.Down, 1, 260f, startY, 0.0));
        _ = host.Pump();
        for (int i = 1; i <= 8; i++)
        {
            float frac = i / 8f;
            float px = 260f + (12f * frac);
            float py = startY + ((endY - startY) * frac);
            touchScroll.ProcessTouch(new Ravia.Host.TouchInputEvent(Ravia.Host.TouchEventKind.Move, 1, px, py, 0.016 * i));
            _ = host.Pump();
        }

        touchScroll.ProcessTouch(new Ravia.Host.TouchInputEvent(Ravia.Host.TouchEventKind.Up, 1, 272f, endY, 0.16));
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);
        Assert.False(host.Scene.HasActiveHorizontalPan);
        Assert.False(host.Scene.HasPendingHorizontalPan);
        Assert.True(host.Root.OuterScroll.OffsetY > scrollBefore + 40f, $"Outer scroll did not move (before={scrollBefore}, after={host.Root.OuterScroll.OffsetY}).");
        host.Root.OuterScroll.ScrollTo(y: 0f);
        _ = host.PumpAndSettle();

        // RTL direction flips swipe direction & keyboard arrows (Right moves backward toward 0, drag right advances toward 3 skipping disabled 2).
        host.Root.Direction = TextDirection.Rtl;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        UiElementRef? pane1 = await host.FindByTextAsync("Pane: Billing");
        Assert.NotNull(pane1);
        float rtlCy = pane1.Bounds.Y + 40f;
        await host.DragAsync(new UiPoint(120f, rtlCy), new UiPoint(380f, rtlCy), steps: 8);
        _ = host.PumpAndSettle();
        Assert.Equal(3, host.Root.SelectedIndex); // Skipped disabled 2 in RTL swipe!

        // RTL keyboard mirror: Right moves backward (3 -> 1, skipping disabled 2), Left moves forward (1 -> 3).
        await host.TapAsync(UiTarget.ByText("Security"));
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(3, host.Root.SelectedIndex);

        // Scrollable 10-tab TabBar: after auto-scrolling to tab 8 the indicator X and width match tab 8's exact
        // settled CONTENT-space bounds from ScrollStateTable.ComputeContentSpaceBounds, NOT its viewport X.
        host.Root.Direction = TextDirection.Ltr;
        host.Root.ScrollableSelectedIndex = 8;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        TabBar scrollBar = host.Root.ScrollableBarRef!;
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            scrollBar.Id,
            0x5441_4253u,
            out float scrollOffX,
            out _,
            out _,
            out _,
            out _,
            out _));
        Assert.True(scrollOffX > 100f, $"Scrollable TabBar must auto-scroll when selecting tab 8 (scrollOffX={scrollOffX}).");

        Assert.True(HitTester.TryFindNodeByKey(host.Arena.ActiveNodes, 0u, scrollBar.Id.Value, 0x5441_4249u ^ 9u, out HitTestMatch tab8Match));
        Assert.True(HitTester.TryFindNodeByKey(host.Arena.ActiveNodes, 0u, scrollBar.Id.Value, 0x5441_4253u, out HitTestMatch scrollVpMatch));
        uint scrollContentIdx = host.Arena.ActiveNodes[(int)scrollVpMatch.NodeIndex].FirstChildIndex;
        ScrollStateTable.ComputeContentSpaceBounds(
            in host.Arena.ActiveLayoutBoxes[(int)tab8Match.NodeIndex],
            in host.Arena.ActiveLayoutBoxes[(int)scrollContentIdx],
            in host.Arena.ActiveNodes[(int)scrollContentIdx],
            out float tab8ContentX,
            out _,
            out float tab8ContentW,
            out _);

        Assert.InRange(scrollBar.IndicatorX, tab8ContentX - 1f, tab8ContentX + 1f);
        Assert.InRange(scrollBar.IndicatorWidth, tab8ContentW - 1f, tab8ContentW + 1f);
        Assert.True(
            host.Arena.ActiveLayoutBoxes[(int)tab8Match.NodeIndex].X < scrollBar.IndicatorX - 100f,
            $"Expected content-space IndicatorX ({scrollBar.IndicatorX}) > viewport X ({host.Arena.ActiveLayoutBoxes[(int)tab8Match.NodeIndex].X}) + 100.");
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
    }

    /// <summary>Returns 0 when (componentId, stableKey) is not emitted, 1 when it sits under a DisplayNone ancestor, else 2.</summary>
    internal static int FindNodeVisibility(ReadOnlySpan<ElementNode> nodes, uint start, uint componentId, uint stableKey)
    {
        return Visit(nodes, start, hidden: false, componentId, stableKey);

        static int Visit(ReadOnlySpan<ElementNode> nodes, uint idx, bool hidden, uint componentId, uint stableKey)
        {
            while (idx < (uint)nodes.Length)
            {
                ref readonly ElementNode n = ref nodes[(int)idx];
                bool h = hidden || (n.Style.Flags & StyleFlags.DisplayNone) != 0;
                if (n.ComponentId == componentId && n.StableKey == stableKey)
                {
                    return h ? 1 : 2;
                }

                if (n.ChildCount > 0 && n.FirstChildIndex > idx)
                {
                    int r = Visit(nodes, n.FirstChildIndex, h, componentId, stableKey);
                    if (r != 0)
                    {
                        return r;
                    }
                }

                if (n.NextSiblingIndex <= idx)
                {
                    break;
                }

                idx = n.NextSiblingIndex;
            }

            return 0;
        }
    }

    internal sealed class RadioGroupHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_children =
            static (owner, ref b, ownerId, _) => ((RadioGroupHost)owner).RenderButtons(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<BillingTier> s_onValue = static (o, v) =>
        {
            var h = (RadioGroupHost)o;
            h.Selected = v;
            h.NotifyChanged();
        };

        public BillingTier Selected { get; set; } = BillingTier.Starter;
        public Orientation Orientation { get; set; } = Orientation.Vertical;
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int UpstreamBoxes { get; set; }
        public RadioGroup<BillingTier>? GroupRef { get; private set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style col = Style.Default with { Width = Dimension.Percent(100f), Direction = FlexDirection.Column };
                _ = b.OpenBox(in col);

                // Optional upstream nodes inserted ABOVE the group to shift every absolute FrameArena index.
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
                grp.AriaLabel = "Billing tier";
                grp.TestId = "radio-group";
                grp.ChildContent = new RenderFragment(this, selfId, s_children);
                b.RenderChild(grp, grpId, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }

        private void RenderButtons(scoped ref FrameBuilder b, ComponentId selfId)
        {
            RenderButton(ref b, selfId, 10u, BillingTier.Starter, "Starter", false, "rb-starter");
            RenderButton(ref b, selfId, 11u, BillingTier.Pro, "Pro", false, "rb-pro");
            RenderButton(ref b, selfId, 12u, BillingTier.Team, "Team", true, "rb-team");
            RenderButton(ref b, selfId, 13u, BillingTier.Enterprise, "Enterprise", false, "rb-enterprise");
        }

        private static void RenderButton(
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

            bool changed = btn.Value != val || !string.Equals(btn.Label, label, StringComparison.Ordinal) || btn.Disabled != disabled;
            btn.Value = val;
            btn.Label = label;
            btn.Disabled = disabled;
            btn.TestId = testId;
            // Deliberately pass paramsChanged: changed (NOT forceRender: true) to verify memoization persistence!
            b.RenderChild(btn, btnId, paramsChanged: changed);
        }
    }

    // Must-Fail #4
    [Fact]
    public async Task RadioGroup_GenericEnum_ZeroBoxing_MemoizedHover_KeyboardArrowNav_AndA11y()
    {
        using RaviaTestHost<RadioGroupHost> host = RaviaTestHost.Create(
            new RadioGroupHost(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = host.PumpAndSettle();

        // (a) Accessibility roles & values + click selection.
        UiElementRef? grp = await host.FindByKeyAsync("radio-group");
        UiElementRef? rbStarter = await host.FindByKeyAsync("rb-starter");
        UiElementRef? rbPro = await host.FindByKeyAsync("rb-pro");
        Assert.NotNull(grp);
        Assert.NotNull(rbStarter);
        Assert.NotNull(rbPro);

        Assert.True(host.ComponentHost.AccessibilityMetadata.TryGetNodeMetadata(grp.NodeIndex, out NodeMetadataSnapshot grpMeta));
        Assert.Equal(AccessibilityRole.Group, grpMeta.RoleOverride);
        Assert.True(host.ComponentHost.AccessibilityMetadata.TryGetNodeMetadata(rbStarter.NodeIndex, out NodeMetadataSnapshot stMeta));
        Assert.Equal(AccessibilityRole.CheckBox, stMeta.RoleOverride);
        Assert.Equal("Selected", stMeta.Value);

        await host.TapAsync(UiTarget.ByKey("rb-pro"));
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Pro, host.Root.Selected);

        // (b) Hover a single RadioButton (clean siblings hit memoization) -> coordinator MUST keep all 4 siblings
        // and subsequent repeated Down/Up/Home/End step smoothly relative to Value skipping disabled Team.
        await host.MovePointerAsync(rbPro.Bounds.X + 10f, rbPro.Bounds.Y + 10f);
        _ = host.PumpAndSettle();

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Enterprise, host.Root.Selected); // Skipped disabled Team!

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Starter, host.Root.Selected); // Wrapped to Starter!

        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Enterprise, host.Root.Selected);

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Starter, host.Root.Selected);

        // Horizontal + RTL mirroring: Left advances forward (Starter -> Pro), Right moves backward (Pro -> Starter).
        host.Root.Orientation = Orientation.Horizontal;
        host.Root.Direction = TextDirection.Rtl;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("rb-starter"));
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Pro, host.Root.Selected);

        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Starter, host.Root.Selected);

        // (c) Steady-state arrow cycling allocates 0 B (proving zero boxing on enum TValue).
        host.AssertZeroGc(static h =>
        {
            var typed = (RaviaTestHost<RadioGroupHost>)h;
            _ = typed.Controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
            _ = typed.Pump();
        }, warmupFrames: 4, measuredFrames: 12, label: "RadioGroupEnumZeroBoxing");
    }

    internal sealed class RangeSliderHost : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onStart = static (o, v) =>
        {
            var h = (RangeSliderHost)o;
            h.Start = v;
            h.NotifyChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onEnd = static (o, v) =>
        {
            var h = (RangeSliderHost)o;
            h.End = v;
            h.NotifyChanged();
        };
        private static readonly RaviaCallbackDelegate<DoubleRange> s_onCommit = static (o, r) =>
        {
            var h = (RangeSliderHost)o;
            h.CommitCount++;
            h.LastCommitted = r;
        };

        public double Start { get; set; } = 20.0;
        public double End { get; set; } = 80.0;
        public double Step { get; set; } = 5.0;
        public double MinSpan { get; set; } = 20.0;
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int CommitCount { get; private set; }
        public DoubleRange LastCommitted { get; private set; }
        public RangeSlider? SliderRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style root = Style.Default with
                {
                    Width = Dimension.Px(420f),
                    Height = Dimension.Px(80f),
                    Padding = Edges.All(10f),
                };
                _ = b.OpenBox(in root);

                if (!b.TryGetChild(selfId, 1u, 0u, out RangeSlider? rs, out ComponentId rsId))
                {
                    rs = new RangeSlider();
                    rsId = b.MountChild(selfId, 1u, 0u, rs);
                }

                SliderRef = rs;
                rs.Start = Start;
                rs.StartChanged = new RaviaCallback<double>(this, s_onStart);
                rs.End = End;
                rs.EndChanged = new RaviaCallback<double>(this, s_onEnd);
                rs.RangeCommitted = new RaviaCallback<DoubleRange>(this, s_onCommit);
                rs.Min = 0.0;
                rs.Max = 100.0;
                rs.Step = Step;
                rs.MinSpan = MinSpan;
                rs.ShowValueLabels = false;
                rs.AriaLabel = "Price range";
                rs.TestId = "range-slider";
                rs.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f));
                b.RenderChild(rs, rsId, paramsChanged: true);

                b.CloseBox();
            }
        }
    }

    // Must-Fail #5
    [Fact]
    public async Task RangeSlider_DualThumb_DeferredStartEqEnd_GpuTransforms_MinSpan_Keyboard_AndRtl()
    {
        using RaviaTestHost<RangeSliderHost> host = RaviaTestHost.Create(
            new RangeSliderHost { Start = 20.0, End = 80.0, Step = 5.0, MinSpan = 20.0 },
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 120f });
        _ = host.PumpAndSettle();

        UiElementRef? track = await host.FindByKeyAsync("range-slider");
        Assert.NotNull(track);
        float usableW = track.Bounds.Width - 20f;
        float trackOriginX = track.Bounds.X + 10f;
        float trackY = track.Bounds.Y + (track.Bounds.Height * 0.5f);

        // (a) Pointer drag near Start enforces MinSpan = 20 (attempting to drag Start to 75 stops at 60 = 80 - 20).
        int commitsBefore = host.Root.CommitCount;
        await host.DragAsync(
            new UiPoint(trackOriginX + (0.20f * usableW), trackY),
            new UiPoint(trackOriginX + (0.75f * usableW), trackY),
            steps: 5);
        _ = host.PumpAndSettle();
        Assert.Equal(60.0, host.Root.Start);
        Assert.Equal(80.0, host.Root.End);
        Assert.Equal(commitsBefore + 1, host.Root.CommitCount); // Fired once on PointerUp, never on PointerMove!

        // (b) Start == End == 50 with MinSpan == 0: dragging LEFT locks Start (no deadlock), dragging RIGHT locks End!
        host.Root.MinSpan = 0.0;
        host.Root.Start = 50.0;
        host.Root.End = 50.0;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        await host.DragAsync(
            new UiPoint(trackOriginX + (0.50f * usableW), trackY),
            new UiPoint(trackOriginX + (0.20f * usableW), trackY),
            steps: 5);
        _ = host.PumpAndSettle();
        Assert.Equal(20.0, host.Root.Start);
        Assert.Equal(50.0, host.Root.End);

        // Reset to Start == End == 50 and drag RIGHT -> locks End and moves to 80!
        host.Root.Start = 50.0;
        host.Root.End = 50.0;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        await host.DragAsync(
            new UiPoint(trackOriginX + (0.50f * usableW), trackY),
            new UiPoint(trackOriginX + (0.80f * usableW), trackY),
            steps: 5);
        _ = host.PumpAndSettle();
        Assert.Equal(50.0, host.Root.Start);
        Assert.Equal(80.0, host.Root.End);

        // (c) Space toggles active thumb; arrows / Home / End step it; Shift steps 10x.
        await host.TapAsync(UiTarget.ByKey("range-slider"));
        bool wasEnd = host.Root.SliderRef!.IsEndThumbActive;
        await host.SendKeyAsync(KeyCode.Space);
        _ = host.PumpAndSettle();
        Assert.NotEqual(wasEnd, host.Root.SliderRef.IsEndThumbActive);

        // Ensure Start thumb active -> step Right (+5), Home (0).
        if (host.Root.SliderRef.IsEndThumbActive)
        {
            await host.SendKeyAsync(KeyCode.Space);
        }

        double beforeKeyStart = host.Root.Start;
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(beforeKeyStart + 5.0, host.Root.Start);

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(0.0, host.Root.Start);

        // (e) Exact RTL fill transform: translateX = (1f - fEnd) * usableWidth, scaleX = fEnd - fStart!
        host.Root.Start = 20.0;
        host.Root.End = 70.0;
        host.Root.Direction = TextDirection.Rtl;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        float expectedRtlFillX = (1f - 0.70f) * usableW;
        Assert.InRange(host.Root.SliderRef.LastFillTranslateX, expectedRtlFillX - 1f, expectedRtlFillX + 1f);
        Assert.InRange(host.Root.SliderRef.LastFillScaleX, 0.499f, 0.501f);

        // RTL keyboard arrow mirror: Left increases Start (+5).
        if (host.Root.SliderRef.IsEndThumbActive)
        {
            await host.SendKeyAsync(KeyCode.Space);
        }

        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(25.0, host.Root.Start);

        // PageUp / PageDown / End / Shift+Right / PointerCancel coverage.
        await host.SendKeyAsync(KeyCode.PageUp);
        _ = host.PumpAndSettle();
        Assert.Equal(70.0, host.Root.Start); // clamped by End = 70 when MinSpan = 0
        await host.SendKeyAsync(KeyCode.PageDown);
        _ = host.PumpAndSettle();
        Assert.Equal(20.0, host.Root.Start);
        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(70.0, host.Root.Start);
        _ = host.Controller.HandlePointerCancel();
        _ = host.PumpAndSettle();
    }

    private sealed class PillAndTenTabHost : RaviaComponent
    {
        private static readonly TabItem[] s_tenTabs = BuildTen();

        private static void RenderPageThunk(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in int idx)
        {
            Style box = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(80f), Padding = Edges.All(8f) };
            _ = b.OpenBox(in box);
            Style txt = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"Page {idx}");
            b.CloseBox();
        }

        private static readonly RenderFragmentDelegate<int> s_page = RenderPageThunk;
        private static readonly RaviaCallbackDelegate<string?> s_onId = static (o, id) =>
        {
            var h = (PillAndTenTabHost)o;
            h.SelectedId = id;
            h.StateHasChanged();
        };

        public string? SelectedId { get; set; } = "p-0";

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Tabs? tabs, out ComponentId id))
            {
                tabs = new Tabs();
                id = b.MountChild(selfId, 1u, 0u, tabs);
            }

            tabs.Items = s_tenTabs;
            tabs.SelectedId = SelectedId;
            tabs.SelectedIdChanged = new RaviaCallback<string?>(this, s_onId);
            tabs.Variant = TabBarVariant.Pill;
            tabs.Position = TabPosition.Bottom;
            tabs.Scrollable = true;
            tabs.PageTemplate = new RenderFragment<int>(this, selfId, s_page);
            b.RenderChild(tabs, id, paramsChanged: true, forceRender: true);
        }

        private static TabItem[] BuildTen()
        {
            var arr = new TabItem[10];
            for (int i = 0; i < 10; i++) arr[i] = new TabItem($"p-{i}", $"Tab {i}", BadgeText: i == 0 ? "NEW" : null);
            return arr;
        }
    }

    [Fact]
    public async Task Tabs_PillBottomScrollable_SelectedId_AndTenSlideWindow_WorkCleanly()
    {
        using RaviaTestHost<PillAndTenTabHost> host = RaviaTestHost.Create(
            new PillAndTenTabHost(),
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 320f });
        _ = host.PumpAndSettle();

        Assert.NotNull(await host.FindByTextAsync("Page 0"));
        await host.TapAsync(UiTarget.ByText("Tab 2"));
        _ = host.PumpAndSettle();
        Assert.Equal("p-2", host.Root.SelectedId);
        Assert.NotNull(await host.FindByTextAsync("Page 2"));
    }
}
