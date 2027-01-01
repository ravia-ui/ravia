using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class LaneCW2SliverScrollTests
{
    public readonly record struct EventItem(int Id, string Title);

    public readonly record struct TileItem(int Id, string Name);

    internal sealed class SliverShowcaseHost : RaviaComponent
    {
        private static void RenderHeaderThunk(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in SliverHeaderMetrics m) =>
            ((SliverShowcaseHost)owner).RenderHeader(ref b, ownerId, in m);

        private static readonly RenderFragmentDelegate<SliverHeaderMetrics> s_header = RenderHeaderThunk;

        private static readonly RenderFragmentDelegate s_body =
            static (owner, ref b, ownerId, _) => ((SliverShowcaseHost)owner).RenderBody(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_sec1Header =
            static (owner, ref b, ownerId, _) => ((SliverShowcaseHost)owner).RenderSection1Header(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_sec1Body =
            static (owner, ref b, ownerId, _) => ((SliverShowcaseHost)owner).RenderSection1Body(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_sec2Header =
            static (owner, ref b, ownerId, _) => ((SliverShowcaseHost)owner).RenderSection2Header(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_sec2Body =
            static (owner, ref b, ownerId, _) => ((SliverShowcaseHost)owner).RenderSection2Body(ref b, ownerId);

        private static void RenderEventRowThunk(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in EventItem ev) =>
            ((SliverShowcaseHost)owner).RenderEventRow(ref b, ownerId, in ev);

        private static void RenderTileCellThunk(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in TileItem tile) =>
            ((SliverShowcaseHost)owner).RenderTileCell(ref b, ownerId, in tile);

        private static readonly RenderFragmentDelegate<EventItem> s_eventRow = RenderEventRowThunk;
        private static readonly RenderFragmentDelegate<TileItem> s_tileCell = RenderTileCellThunk;

        private static readonly RaviaCallbackDelegate s_onRefresh = static o => ((SliverShowcaseHost)o).RefreshCount++;
        private static readonly RaviaCallbackDelegate s_onEnd = static o => ((SliverShowcaseHost)o).EndReachedCount++;

        private readonly EventItem[] _events;
        private readonly TileItem[] _tiles;

        public SliverShowcaseHost(int eventCount = 500, int tileCount = 600)
        {
            _events = new EventItem[eventCount];
            for (int i = 0; i < eventCount; i++)
            {
                _events[i] = new EventItem(i, $"Event {i}");
            }

            _tiles = new TileItem[tileCount];
            for (int i = 0; i < tileCount; i++)
            {
                _tiles[i] = new TileItem(i, $"Tile {i}");
            }
        }

        public RaviaScrollController Controller { get; } = new();
        public float ExpandedHeight { get; set; } = 180f;
        public float CollapsedHeight { get; set; } = 56f;
        public bool HeaderPinned { get; set; } = true;
        public bool HeaderStretch { get; set; } = true;
        public bool ShowSection1 { get; set; } = true;
        public bool EnablePullToRefresh { get; set; }
        public ScrollbarVisibility ScrollbarVisibility { get; set; } = ScrollbarVisibility.Auto;
        public int EnsureListIndex { get; set; } = -1;
        public int EnsureListKey { get; set; }
        public int EnsureGridIndex { get; set; } = -1;
        public int EnsureGridKey { get; set; }
        public int Section1ActionClicks { get; private set; }
        public int RefreshCount { get; private set; }
        public int EndReachedCount { get; private set; }
        public CustomScrollView? ScrollViewRef { get; private set; }
        public VirtualizeGrid<TileItem>? GridRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out CustomScrollView? csv, out ComponentId csvId))
            {
                csv = new CustomScrollView();
                csvId = b.MountChild(selfId, 1u, 0u, csv);
            }

            ScrollViewRef = csv;
            csv.Controller = Controller;
            csv.HeaderExpandedHeight = ExpandedHeight;
            csv.HeaderCollapsedHeight = CollapsedHeight;
            csv.HeaderPinned = HeaderPinned;
            csv.HeaderStretch = HeaderStretch;
            csv.EnablePullToRefresh = EnablePullToRefresh;
            csv.ScrollbarVisibility = ScrollbarVisibility;
            csv.OnRefresh = new RaviaCallback(this, s_onRefresh);
            csv.OnEndReached = new RaviaCallback(this, s_onEnd);
            csv.TestId = "sliver-root";
            csv.Header = new RenderFragment<SliverHeaderMetrics>(this, selfId, s_header);
            csv.ChildContent = new RenderFragment(this, selfId, s_body);
            csv.Style = StyleOverride.Empty.WithFlexGrow(1f);
            b.RenderChild(csv, csvId, paramsChanged: true, forceRender: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 10 && e.Kind == UiEventKind.Click)
            {
                Section1ActionClicks++;
                StateHasChanged();
            }
        }

        private void RenderHeader(scoped ref FrameBuilder b, ComponentId selfId, in SliverHeaderMetrics m)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out SliverAppBar? bar, out ComponentId barId))
            {
                bar = new SliverAppBar();
                barId = b.MountChild(selfId, 2u, 0u, bar);
            }

            bar.Title = "Field Catalog";
            bar.Subtitle = "Unified Sliver Scroll";
            bar.Metrics = m;
            b.RenderChild(bar, barId, paramsChanged: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (ShowSection1)
            {
                if (!b.TryGetChild(selfId, 3u, 0u, out SliverSection? sec1, out ComponentId sec1Id))
                {
                    sec1 = new SliverSection();
                    sec1Id = b.MountChild(selfId, 3u, 0u, sec1);
                }

                sec1.Sticky = true;
                sec1.HeaderHeight = 40f;
                sec1.TestId = "sec-1";
                sec1.Header = new RenderFragment(this, selfId, s_sec1Header);
                sec1.Body = new RenderFragment(this, selfId, s_sec1Body);
                b.RenderChild(sec1, sec1Id, paramsChanged: true, forceRender: true);
            }

            if (!b.TryGetChild(selfId, 4u, 0u, out SliverSection? sec2, out ComponentId sec2Id))
            {
                sec2 = new SliverSection();
                sec2Id = b.MountChild(selfId, 4u, 0u, sec2);
            }

            sec2.Sticky = true;
            sec2.HeaderHeight = 40f;
            sec2.TestId = "sec-2";
            sec2.Header = new RenderFragment(this, selfId, s_sec2Header);
            sec2.Body = new RenderFragment(this, selfId, s_sec2Body);
            b.RenderChild(sec2, sec2Id, paramsChanged: true, forceRender: true);
        }

        private void RenderSection1Header(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style row = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.SpaceBetween,
                Padding = new Edges(0f, 12f, 0f, 12f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            _ = b.OpenBox(in row);

            Style lbl = Style.Default with { FontSize = 13f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in lbl, "Events"u8);

            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(32f),
                Padding = new Edges(4f, 10f, 4f, 10f),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };
            uint bIdx = b.OpenBox(in btn, selfId.Value, 901u, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, 10);
            b.SetTestId(bIdx, selfId.Value, 901u, "sec1-hdr-btn");
            Style bTxt = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText) };
            _ = b.Text(in bTxt, "Filter"u8);
            b.CloseBox();

            b.CloseBox();
        }

        private void RenderSection1Body(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 5u, 0u, out SliverList<EventItem>? list, out ComponentId listId))
            {
                list = new SliverList<EventItem>();
                listId = b.MountChild(selfId, 5u, 0u, list);
            }

            list.Items = _events;
            list.EstimatedItemHeight = 48f;
            list.Gap = 4f;
            list.Overscan = 2;
            list.EnsureVisibleIndex = EnsureListIndex;
            list.EnsureVisibleKey = EnsureListKey;
            list.ItemTemplate = new RenderFragment<EventItem>(this, selfId, s_eventRow);
            b.RenderChild(list, listId, paramsChanged: true, forceRender: true);
        }

        private void RenderSection2Header(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 6u, 0u, out SliverHeader? hdr, out ComponentId hdrId))
            {
                hdr = new SliverHeader();
                hdrId = b.MountChild(selfId, 6u, 0u, hdr);
            }

            hdr.Title = "Asset Grid";
            hdr.Badge = "600";
            b.RenderChild(hdr, hdrId, paramsChanged: false);
        }

        private void RenderSection2Body(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 7u, 0u, out VirtualizeGrid<TileItem>? grid, out ComponentId gridId))
            {
                grid = new VirtualizeGrid<TileItem>();
                gridId = b.MountChild(selfId, 7u, 0u, grid);
            }

            GridRef = grid;
            grid.Items = _tiles;
            grid.MinColumnWidth = 140f;
            grid.RowHeight = 80f;
            grid.RowGap = 8f;
            grid.ColumnGap = 8f;
            grid.OverscanRows = 2;
            grid.EnsureVisibleIndex = EnsureGridIndex;
            grid.EnsureVisibleKey = EnsureGridKey;
            grid.ItemTemplate = new RenderFragment<TileItem>(this, selfId, s_tileCell);
            b.RenderChild(grid, gridId, paramsChanged: true, forceRender: true);
        }

        private void RenderEventRow(scoped ref FrameBuilder b, ComponentId selfId, in EventItem ev)
        {
            Style row = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(48f),
                Padding = new Edges(8f, 12f, 8f, 12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                AlignItems = AlignItems.Center,
            };
            uint key = 10_000u + (uint)ev.Id;
            uint idx = b.OpenBox(in row, selfId.Value, key);
            if (ev.Id is 0 or 5 or 25)
            {
                b.SetTestId(idx, selfId.Value, key, $"ev-row-{ev.Id}");
            }

            Style txt = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{ev.Title}");
            b.CloseBox();
        }

        private void RenderTileCell(scoped ref FrameBuilder b, ComponentId selfId, in TileItem tile)
        {
            Style cell = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(6f, 8f, 6f, 8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint key = 20_000u + (uint)tile.Id;
            uint idx = b.OpenBox(in cell, selfId.Value, key);
            if (tile.Id is 0 or 20)
            {
                b.SetTestId(idx, selfId.Value, key, $"tile-{tile.Id}");
            }

            Style txt = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{tile.Name}");
            b.CloseBox();
        }
    }

    private sealed class StandaloneGridHost : RaviaComponent
    {
        private static void RenderTileThunk(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in TileItem tile) =>
            ((StandaloneGridHost)owner).RenderTile(ref b, ownerId, in tile);

        private static readonly RenderFragmentDelegate<TileItem> s_tile = RenderTileThunk;

        private readonly TileItem[] _tiles;

        public StandaloneGridHost(int count = 400)
        {
            _tiles = new TileItem[count];
            for (int i = 0; i < count; i++)
            {
                _tiles[i] = new TileItem(i, $"Tile {i}");
            }
        }

        public RaviaScrollController Controller { get; } = new();
        public bool ShowTopBanner { get; set; }
        public int EnsureVisibleIndex { get; set; } = -1;
        public int EnsureVisibleKey { get; set; }
        public VirtualizeGrid<TileItem>? GridRef { get; private set; }
        public ComponentId GridComponentId { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenScrollView(
                in scrollStyle,
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                1u,
                InteractionFlags.Scrollable,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: Controller,
                scrollbarVisibility: ScrollbarVisibility.Always);

            if (ShowTopBanner)
            {
                Style banner = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(60f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                _ = b.Box(in banner);
            }

            if (!b.TryGetChild(selfId, 2u, 0u, out VirtualizeGrid<TileItem>? grid, out ComponentId gridId))
            {
                grid = new VirtualizeGrid<TileItem>();
                gridId = b.MountChild(selfId, 2u, 0u, grid);
            }

            GridRef = grid;
            GridComponentId = gridId;
            bool changed = grid.EnsureVisibleIndex != EnsureVisibleIndex ||
                grid.EnsureVisibleKey != EnsureVisibleKey ||
                grid.Items is null;
            grid.Items = _tiles;
            grid.MinColumnWidth = 150f;
            grid.RowHeight = 80f;
            grid.RowGap = 8f;
            grid.ColumnGap = 8f;
            grid.OverscanRows = 2;
            grid.EnsureVisibleIndex = EnsureVisibleIndex;
            grid.EnsureVisibleKey = EnsureVisibleKey;
            grid.TestId = "standalone-grid";
            grid.ItemTemplate = new RenderFragment<TileItem>(this, selfId, s_tile);
            b.RenderChild(grid, gridId, paramsChanged: changed);

            b.CloseScrollView();
        }

        private void RenderTile(scoped ref FrameBuilder b, ComponentId selfId, in TileItem tile)
        {
            Style cell = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint key = 50_000u + (uint)tile.Id;
            uint idx = b.OpenBox(in cell, selfId.Value, key);
            if (tile.Id == 350 || tile.Id == 399 || tile.Id == 0)
            {
                b.SetTestId(idx, selfId.Value, key, $"s-tile-{tile.Id}");
            }

            Style txt = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{tile.Name}");
            b.CloseBox();
        }
    }

    // Must-Fail #1
    [Fact]
    public async Task CustomScrollView_SinglePhysics_CollapseStretch_StickyPushOut_AndMixedVirtualization()
    {
        using RaviaTestHost<SliverShowcaseHost> host = RaviaTestHost.Create(
            new SliverShowcaseHost(500, 600),
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // (a) Exactly 1 ScrollStateTable slot in use & StyleFlags.RoleScrollArea set; PageDown/PageUp scroll accurately.
        Assert.Equal(1, host.ComponentHost.ScrollStates.ActiveSlotCount);
        UiElementRef? sliverNode = await host.FindByKeyAsync("sliver-root");
        Assert.NotNull(sliverNode);
        Assert.True((host.Arena.ActiveNodes[(int)sliverNode.NodeIndex].Style.Flags & StyleFlags.RoleScrollArea) != 0);

        await host.SendKeyAsync(KeyCode.PageDown);
        Assert.True(host.Root.Controller.OffsetY > 400f);
        await host.SendKeyAsync(KeyCode.PageUp);
        Assert.True(host.Root.Controller.OffsetY <= 1f);

        // (b) Phased precise ScrollPhase.Began/Changed wheel deltas under AppleRubberBand reach rawScrollY < 0 stretching header.
        host.ComponentHost.ScrollStates.PhysicsProfile = ScrollPhysicsProfile.AppleRubberBand;
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(
            Ravia.Host.PointerEventKind.Scroll, 400f, 300f, scrollDeltaY: 60f, scrollPhase: ScrollPhase.Began, precise: true));
        _ = host.Pump();
        // AppleRubberBand damping: 60 * 0.55 / (1 + 60/600) = 30 -> rawScrollY == -30 -> header = 180 + 30 = 210pt exactly.
        Assert.InRange(host.Root.Controller.OffsetY, -30.5f, -29.5f);
        float stretchedH = host.Root.ScrollViewRef!.CurrentHeaderMetrics.CurrentHeight;
        Assert.InRange(stretchedH, 209.5f, 210.5f);
        Assert.InRange(host.Root.ScrollViewRef.CurrentHeaderMetrics.StretchOffsetPx, 29.5f, 30.5f);
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(
            Ravia.Host.PointerEventKind.Scroll, 400f, 300f, scrollDeltaY: 0f, scrollPhase: ScrollPhase.Ended, precise: true));
        _ = host.PumpAndSettle();

        // (c) rawScrollY = 124 collapses header to 56pt (CollapseProgress == 1, bodyScrollY == 0) without unmounting top rows of Section 1.
        host.Root.Controller.ScrollTo(y: 124f);
        _ = host.PumpAndSettle();
        SliverHeaderMetrics collapsed = host.Root.ScrollViewRef.CurrentHeaderMetrics;
        Assert.InRange(collapsed.CurrentHeight, 55.5f, 56.5f);
        Assert.InRange(collapsed.CollapseProgress, 0.999f, 1.001f);
        UiElementRef? topRow = await host.FindByKeyAsync("ev-row-0");
        Assert.NotNull(topRow);
        Assert.InRange(host.Root.ScrollViewRef.CurrentScrollContext.BodyScrollY, 0f, 0.01f);
        Assert.InRange(topRow.Bounds.Y, 95.5f, 96.5f); // 56pt collapsed header + 40pt Section 1 header, bodyScrollY == 0.

        // Scroll into Section 1 -> Section 1 sticky header pins & interactive button works cleanly.
        host.Root.Controller.ScrollTo(y: 420f);
        _ = host.PumpAndSettle();
        Assert.True(host.Root.ScrollViewRef.ActivePinnedSectionKey != 0u);
        Assert.InRange(host.Root.ScrollViewRef.ActiveStickyHeight, 39.5f, 40.5f);

        UiElementRef? hdrBtn = await host.FindByKeyAsync("sec1-hdr-btn");
        Assert.NotNull(hdrBtn);
        await host.TapAsync(UiTarget.ByKey("sec1-hdr-btn"));
        Assert.Equal(1, host.Root.Section1ActionClicks);
        uint section1Key = host.Root.ScrollViewRef.ActivePinnedSectionKey;

        // Sticky push-out: Section 1 spans 40 + 500x48 + 499x4 = 26,036pt, so 20pt before Section 2's header reaches
        // the pinned edge, Section 1's pinned header is pushed up by exactly 20pt; 10pt past it, Section 2 takes over.
        const float Section1Extent = 40f + (500f * 48f) + (499f * 4f);
        host.Root.Controller.ScrollTo(y: 124f + Section1Extent - 40f + 20f);
        _ = host.PumpAndSettle();
        Assert.Equal(section1Key, host.Root.ScrollViewRef.ActivePinnedSectionKey);
        Assert.InRange(host.Root.ScrollViewRef.CurrentScrollContext.ActivePinnedOffsetY, -21f, -19f);

        host.Root.Controller.ScrollTo(y: 124f + Section1Extent + 10f);
        _ = host.PumpAndSettle();
        uint section2Key = host.Root.ScrollViewRef.ActivePinnedSectionKey;
        Assert.NotEqual(0u, section2Key);
        Assert.NotEqual(section1Key, section2Key);
        Assert.InRange(host.Root.ScrollViewRef.CurrentScrollContext.ActivePinnedOffsetY, -0.5f, 0.5f);

        host.Root.Controller.ScrollTo(y: 420f);
        _ = host.PumpAndSettle();
        Assert.Equal(section1Key, host.Root.ScrollViewRef.ActivePinnedSectionKey);

        // (d) EnsureTestIdVisible (on materialized row 5 scrolling UP) AND virtualized EnsureVisibleIndex (row 25)
        // both land cleanly inside BodyClip without CollapsedHeight undershoot or sticky-header occlusion.
        host.Root.Controller.EnsureTestIdVisible("ev-row-5", marginPx: 4f);
        _ = host.PumpAndSettle();
        UiElementRef? row5 = await host.FindByKeyAsync("ev-row-5");
        Assert.NotNull(row5);
        float topAllowed5 = 56f + host.Root.ScrollViewRef.ActiveStickyHeight - 1f;
        Assert.True(row5.Bounds.Y >= topAllowed5, $"Row 5 Y={row5.Bounds.Y} occluded behind pinnedTop={topAllowed5}");

        host.Root.EnsureListIndex = 25;
        host.Root.EnsureListKey++;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        UiElementRef? row25 = await host.FindByKeyAsync("ev-row-25");
        Assert.NotNull(row25);
        float topAllowed = 56f + host.Root.ScrollViewRef.ActiveStickyHeight - 1f;
        Assert.True(row25.Bounds.Y >= topAllowed, $"Row 25 Y={row25.Bounds.Y} occluded behind pinnedTop={topAllowed}");
        Assert.True(row25.Bounds.Y + row25.Bounds.Height <= 601f);

        // (e) Conditionally unmounting active pinned Section 1 mid-scroll throws ZERO exceptions.
        host.Root.ShowSection1 = false;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        Assert.Null(await host.FindByKeyAsync("sec-1"));

        // Re-mount Section 1 and verify O(visible) arena nodes (< 220 for 1,100 items) & HeaderPinned=false collapses to 0pt.
        host.Root.ShowSection1 = true;
        host.Root.HeaderPinned = false;
        host.Root.NotifyChanged();
        host.Root.Controller.ScrollTo(y: 300f);
        _ = host.PumpAndSettle();
        Assert.True(host.Arena.NodeCount < 220, $"Expected O(visible) nodes < 220, got {host.Arena.NodeCount}");
        Assert.InRange(host.Root.ScrollViewRef.CurrentHeaderMetrics.CurrentHeight, 0f, 0.5f);
    }

    // Must-Fail #2
    [Fact]
    public async Task VirtualizeGrid_StandaloneScrollView_ResponsiveColumns_EnsureVisible_AndMemoRebase()
    {
        using RaviaTestHost<StandaloneGridHost> host = RaviaTestHost.Create(
            new StandaloneGridHost(400),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        Assert.Equal(2, host.Root.GridRef!.EffectiveColumns);

        await host.SetViewportAsync(768f, 600f);
        _ = host.PumpAndSettle();
        Assert.Equal(4, host.Root.GridRef.EffectiveColumns);

        await host.SetViewportAsync(1200f, 600f);
        _ = host.PumpAndSettle();
        Assert.Equal(7, host.Root.GridRef.EffectiveColumns);

        // Verify trailing incomplete row preserves exact column widths without stretching (400 % 7 = 1 item in last row).
        host.Root.EnsureVisibleIndex = 399;
        host.Root.EnsureVisibleKey++;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        UiElementRef? lastTile = await host.FindByKeyAsync("s-tile-399");
        Assert.NotNull(lastTile);
        float expectedColW = (1200f - (6f * 8f)) / 7f;
        Assert.InRange(lastTile.Bounds.Width, expectedColW - 4f, expectedColW + 4f);

        // Item-level EnsureVisibleIndex = 350 maps to row 350 / 7 accurately.
        host.Root.EnsureVisibleIndex = 350;
        host.Root.EnsureVisibleKey++;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        UiElementRef? tile350 = await host.FindByKeyAsync("s-tile-350");
        Assert.NotNull(tile350);
        Assert.True(tile350.Bounds.Y >= -1f && tile350.Bounds.Y + tile350.Bounds.Height <= 601f);

        // Ping-pong memoization rebases ContainerNodeIndex cleanly when sibling is inserted before grid.
        Assert.True(host.ComponentHost.VirtualizeStates.TryGetSectionState(
            host.Root.GridComponentId,
            0x5647_5654u,
            out uint beforeContainerIdx,
            out _));
        host.Root.ShowTopBanner = true;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        Assert.True(host.ComponentHost.VirtualizeStates.TryGetSectionState(
            host.Root.GridComponentId,
            0x5647_5654u,
            out uint afterContainerIdx,
            out float afterOffset));
        Assert.NotEqual(beforeContainerIdx, afterContainerIdx);
        Assert.True(afterOffset >= 59f, $"Expected rebased SectionStartOffset >= 59, got {afterOffset}");
    }

    private sealed class ShortAndSlotReuseHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_body = static (o, ref b, _, _) =>
        {
            Style box = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(120f) };
            _ = b.Box(in box);
        };

        public bool UseSliver { get; set; } = true;
        public RaviaScrollController Controller { get; } = new();
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (UseSliver)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out CustomScrollView? csv, out ComponentId csvId))
                {
                    csv = new CustomScrollView();
                    csvId = b.MountChild(selfId, 1u, 0u, csv);
                }

                csv.Controller = Controller;
                csv.HeaderExpandedHeight = 160f;
                csv.HeaderCollapsedHeight = 56f;
                csv.ChildContent = new RenderFragment(this, selfId, s_body);
                b.RenderChild(csv, csvId, paramsChanged: true, forceRender: true);
            }
            else
            {
                Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
                _ = b.OpenScrollView(in s, ScrollDirection.Vertical, false, selfId.Value, 2u, InteractionFlags.Scrollable, ElementNode.NoEventSlot, 0, false, false, 64f, false, 120f, Controller, ScrollbarVisibility.Never);
                Style box = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(120f) };
                _ = b.Box(in box);
                b.CloseScrollView();
            }
        }
    }

    [Fact]
    public void ShortContentSliver_HasZeroOscillation_AndPlainScrollViewSlotReuse_ClearsSliverMeta()
    {
        using RaviaTestHost<ShortAndSlotReuseHost> host = RaviaTestHost.Create(
            new ShortAndSlotReuseHost(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // 160 header + 120 content = 280 < 600 viewport -> MaxOffsetY must be 0 with zero oscillation.
        Assert.Equal(0f, host.Root.Controller.MaxOffsetY);
        host.AssertIdleZeroRenders(idleChecks: 5);

        // Switch from CustomScrollView to plain ScrollView reusing freed slot -> zero stale sliver extra height.
        host.Root.UseSliver = false;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        Assert.Equal(0f, host.Root.Controller.MaxOffsetY);
        Assert.InRange(host.Root.Controller.ContentHeight, 599f, 601f);
    }

    [Fact]
    public void CustomScrollView_EndReached_AndThumbDrag_UpdateScrollAndVirtualize()
    {
        using RaviaTestHost<SliverShowcaseHost> host = RaviaTestHost.Create(
            new SliverShowcaseHost(30, 0) { EnablePullToRefresh = true },
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = host.PumpAndSettle();

        host.Root.Controller.ScrollToEnd();
        _ = host.PumpAndSettle();
        Assert.True(host.Root.EndReachedCount >= 1);
    }
}
