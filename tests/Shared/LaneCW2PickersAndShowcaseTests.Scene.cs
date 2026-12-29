using Ravia.Controls;

namespace Ravia.Tests;

public sealed partial class LaneCW2PickersAndShowcaseTests
{
    public enum ShowcasePlanTier : byte
    {
        Starter = 0,
        Pro = 1,
        Enterprise = 2,
    }

    public readonly record struct ShowcaseEventRow(int Id, string Title);

    public readonly record struct ShowcaseGridTile(int Id, string Name);

    internal sealed class FullShowcaseScene : RaviaComponent
    {
        private static readonly TabItem[] s_tabs =
        [
            new("inputs", "Inputs", RaviaIcon.Sliders, BadgeCount: 2),
            new("pickers", "Pickers", RaviaIcon.Calendar),
            new("locked", "Locked", RaviaIcon.Info, IsDisabled: true),
            new("notes", "Notes", RaviaIcon.File),
        ];

        private static readonly ShowcaseEventRow[] s_events = BuildEvents();
        private static readonly ShowcaseGridTile[] s_tiles = BuildTiles();

        private static void RenderHeaderThunk(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in SliverHeaderMetrics m) =>
            ((FullShowcaseScene)o).RenderHeader(ref b, id, in m);

        private static void RenderTabBodyThunk(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in TabItem tab) =>
            ((FullShowcaseScene)o).RenderTabBody(ref b, id, in tab);

        private static void RenderEventRowThunk(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in ShowcaseEventRow ev)
        {
            Style row = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(46f),
                Padding = new Edges(8f, 12f, 8f, 12f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenBox(in row);
            Style txt = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis };
            _ = b.Text(in txt, $"{ev.Title}");
            b.CloseBox();
        }

        private static void RenderTileCellThunk(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in ShowcaseGridTile tile)
        {
            Style cell = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(8f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.SpaceBetween,
            };
            _ = b.OpenBox(in cell);
            Style txt = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis };
            _ = b.Text(in txt, $"{tile.Name}");
            b.CloseBox();
        }

        private static readonly RenderFragmentDelegate<SliverHeaderMetrics> s_header = RenderHeaderThunk;

        private static readonly RenderFragmentDelegate s_body =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderBody(ref b, id);

        private static readonly RenderFragmentDelegate s_tabsBox =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderTabsBox(ref b, id);

        private static readonly RenderFragmentDelegate<TabItem> s_tabBody = RenderTabBodyThunk;

        private static readonly RenderFragmentDelegate s_radioChildren =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderRadioChildren(ref b, id);

        private static readonly RenderFragmentDelegate s_sec1Header =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderSec1Header(ref b, id);

        private static readonly RenderFragmentDelegate s_sec1Body =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderSec1Body(ref b, id);

        private static readonly RenderFragmentDelegate s_sec2Header =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderSec2Header(ref b, id);

        private static readonly RenderFragmentDelegate s_sec2Body =
            static (o, ref b, id, _) => ((FullShowcaseScene)o).RenderSec2Body(ref b, id);

        private static readonly RenderFragmentDelegate<ShowcaseEventRow> s_eventRow = RenderEventRowThunk;

        private static readonly RenderFragmentDelegate<ShowcaseGridTile> s_tileCell = RenderTileCellThunk;

        private static readonly RaviaCallbackDelegate<int> s_onTab = static (o, i) => ((FullShowcaseScene)o).TabIndex = i;
        private static readonly RaviaCallbackDelegate<ShowcasePlanTier> s_onTier = static (o, v) => ((FullShowcaseScene)o).Tier = v;
        private static readonly RaviaCallbackDelegate<double> s_onStart = static (o, v) => ((FullShowcaseScene)o).MinPrice = v;
        private static readonly RaviaCallbackDelegate<double> s_onEnd = static (o, v) => ((FullShowcaseScene)o).MaxPrice = v;
        private static readonly RaviaCallbackDelegate<TimeOnly?> s_onTime = static (o, v) => ((FullShowcaseScene)o).TimeVal = v;
        private static readonly RaviaCallbackDelegate<DateTime?> s_onDt = static (o, v) => ((FullShowcaseScene)o).DateTimeVal = v;
        private static readonly RaviaCallbackDelegate<DateRange?> s_onRange = static (o, v) => ((FullShowcaseScene)o).RangeVal = v;

        public RaviaScrollController Controller { get; } = new();
        public CustomScrollView? ScrollViewRef { get; private set; }
        public Tabs? TabsRef { get; private set; }
        public int TabIndex { get; set; }
        public ShowcasePlanTier Tier { get; set; } = ShowcasePlanTier.Pro;
        public double MinPrice { get; set; } = 80.0;
        public double MaxPrice { get; set; } = 320.0;
        public TimeOnly? TimeVal { get; set; } = new(14, 30);
        public DateTime? DateTimeVal { get; set; } = new(2026, 6, 18, 9, 15, 0);
        public DateRange? RangeVal { get; set; } = new(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 22));

        public void SetTab(int index)
        {
            if (TabIndex != index)
            {
                TabIndex = index;
                StateHasChanged();
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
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

            ScrollViewRef = csv;
            csv.Controller = Controller;
            csv.HeaderExpandedHeight = 148f;
            csv.HeaderCollapsedHeight = 56f;
            csv.HeaderPinned = true;
            csv.HeaderStretch = true;
            csv.Header = new RenderFragment<SliverHeaderMetrics>(this, selfId, s_header);
            csv.ChildContent = new RenderFragment(this, selfId, s_body);
            csv.Style = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground)).WithFlexGrow(1f);
            b.RenderChild(csv, csvId, paramsChanged: false, forceRender: true);

            b.CloseBox();
        }

        private void RenderHeader(scoped ref FrameBuilder b, ComponentId selfId, in SliverHeaderMetrics m)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out SliverAppBar? bar, out ComponentId barId))
            {
                bar = new SliverAppBar();
                barId = b.MountChild(selfId, 2u, 0u, bar);
            }

            bar.Title = "Slivers & Controls";
            bar.Subtitle = "Zero-GC showcase";
            bar.Metrics = m;
            b.RenderChild(bar, barId, paramsChanged: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 3u, 0u, out SliverBox? box, out ComponentId boxId))
            {
                box = new SliverBox();
                boxId = b.MountChild(selfId, 3u, 0u, box);
            }

            box.EstimatedHeight = 280f;
            box.ChildContent = new RenderFragment(this, selfId, s_tabsBox);
            b.RenderChild(box, boxId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out SliverSection? s1, out ComponentId s1Id))
            {
                s1 = new SliverSection();
                s1Id = b.MountChild(selfId, 4u, 0u, s1);
            }

            s1.Sticky = true;
            s1.HeaderHeight = 40f;
            s1.Header = new RenderFragment(this, selfId, s_sec1Header);
            s1.Body = new RenderFragment(this, selfId, s_sec1Body);
            b.RenderChild(s1, s1Id, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out SliverSection? s2, out ComponentId s2Id))
            {
                s2 = new SliverSection();
                s2Id = b.MountChild(selfId, 5u, 0u, s2);
            }

            s2.Sticky = true;
            s2.HeaderHeight = 40f;
            s2.Header = new RenderFragment(this, selfId, s_sec2Header);
            s2.Body = new RenderFragment(this, selfId, s_sec2Body);
            b.RenderChild(s2, s2Id, paramsChanged: false, forceRender: true);
        }

        private void RenderTabsBox(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style pad = Style.Default with { Width = Dimension.Percent(100f), Padding = Edges.All(12f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in pad);

            if (!b.TryGetChild(selfId, 10u, 0u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs();
                tabsId = b.MountChild(selfId, 10u, 0u, tabs);
            }

            TabsRef = tabs;
            tabs.Items = s_tabs;
            tabs.SelectedIndex = TabIndex;
            tabs.SelectedIndexChanged = new RaviaCallback<int>(this, s_onTab);
            tabs.SwipeEnabled = true;
            tabs.TabTemplate = new RenderFragment<TabItem>(this, selfId, s_tabBody);
            b.RenderChild(tabs, tabsId, paramsChanged: false, forceRender: true);

            b.CloseBox();
        }

        private void RenderTabBody(scoped ref FrameBuilder b, ComponentId selfId, in TabItem tab)
        {
            Style col = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in col);

            if (tab.Id == "inputs")
            {
                if (!b.TryGetChild(selfId, 11u, 0u, out RadioGroup<ShowcasePlanTier>? rg, out ComponentId rgId))
                {
                    rg = new RadioGroup<ShowcasePlanTier>();
                    rgId = b.MountChild(selfId, 11u, 0u, rg);
                }

                rg.Value = Tier;
                rg.ValueChanged = new RaviaCallback<ShowcasePlanTier>(this, s_onTier);
                rg.Orientation = Orientation.Horizontal;
                rg.ChildContent = new RenderFragment(this, selfId, s_radioChildren);
                b.RenderChild(rg, rgId, paramsChanged: false, forceRender: true);

                if (!b.TryGetChild(selfId, 12u, 0u, out RangeSlider? rs, out ComponentId rsId))
                {
                    rs = new RangeSlider();
                    rsId = b.MountChild(selfId, 12u, 0u, rs);
                }

                rs.Start = MinPrice;
                rs.StartChanged = new RaviaCallback<double>(this, s_onStart);
                rs.End = MaxPrice;
                rs.EndChanged = new RaviaCallback<double>(this, s_onEnd);
                rs.Min = 0.0;
                rs.Max = 500.0;
                rs.Step = 10.0;
                rs.MinSpan = 40.0;
                rs.ShowValueLabels = true;
                b.RenderChild(rs, rsId, paramsChanged: false);
            }
            else if (tab.Id == "pickers")
            {
                if (!b.TryGetChild(selfId, 13u, 0u, out TimePicker? tp, out ComponentId tpId))
                {
                    tp = new TimePicker();
                    tpId = b.MountChild(selfId, 13u, 0u, tp);
                }

                tp.Value = TimeVal;
                tp.ValueChanged = new RaviaCallback<TimeOnly?>(this, s_onTime);
                tp.Clearable = true;
                b.RenderChild(tp, tpId, paramsChanged: false);

                if (!b.TryGetChild(selfId, 14u, 0u, out DateTimePicker? dtp, out ComponentId dtpId))
                {
                    dtp = new DateTimePicker();
                    dtpId = b.MountChild(selfId, 14u, 0u, dtp);
                }

                dtp.Value = DateTimeVal;
                dtp.ValueChanged = new RaviaCallback<DateTime?>(this, s_onDt);
                dtp.Clearable = true;
                b.RenderChild(dtp, dtpId, paramsChanged: false);

                if (!b.TryGetChild(selfId, 15u, 0u, out DateRangePicker? drp, out ComponentId drpId))
                {
                    drp = new DateRangePicker();
                    drpId = b.MountChild(selfId, 15u, 0u, drp);
                }

                drp.Value = RangeVal;
                drp.ValueChanged = new RaviaCallback<DateRange?>(this, s_onRange);
                drp.Clearable = true;
                b.RenderChild(drp, drpId, paramsChanged: false);
            }
            else
            {
                Style note = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                _ = b.Text(in note, "Notes tab"u8);
            }

            b.CloseBox();
        }

        private void RenderRadioChildren(scoped ref FrameBuilder b, ComponentId selfId)
        {
            MountRadio(ref b, selfId, 20u, ShowcasePlanTier.Starter, "Starter", false);
            MountRadio(ref b, selfId, 21u, ShowcasePlanTier.Pro, "Pro", false);
            MountRadio(ref b, selfId, 22u, ShowcasePlanTier.Enterprise, "Enterprise", true);
        }

        private static void MountRadio(scoped ref FrameBuilder b, ComponentId selfId, uint site, ShowcasePlanTier v, string label, bool disabled)
        {
            if (!b.TryGetChild(selfId, site, 0u, out RadioButton<ShowcasePlanTier>? rb, out ComponentId rbId))
            {
                rb = new RadioButton<ShowcasePlanTier>();
                rbId = b.MountChild(selfId, site, 0u, rb);
            }

            rb.Value = v;
            rb.Label = label;
            rb.Disabled = disabled;
            b.RenderChild(rb, rbId, paramsChanged: false);
        }

        private void RenderSec1Header(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 30u, 0u, out SliverHeader? h, out ComponentId hId))
            {
                h = new SliverHeader();
                hId = b.MountChild(selfId, 30u, 0u, h);
            }

            h.Title = "Recent Events";
            h.Badge = "200";
            b.RenderChild(h, hId, paramsChanged: false);
        }

        private void RenderSec1Body(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 31u, 0u, out SliverList<ShowcaseEventRow>? list, out ComponentId listId))
            {
                list = new SliverList<ShowcaseEventRow>();
                listId = b.MountChild(selfId, 31u, 0u, list);
            }

            list.Items = s_events;
            list.EstimatedItemHeight = 46f;
            list.Gap = 6f;
            list.Overscan = 2;
            list.ItemTemplate = new RenderFragment<ShowcaseEventRow>(this, selfId, s_eventRow);
            b.RenderChild(list, listId, paramsChanged: false, forceRender: true);
        }

        private void RenderSec2Header(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 32u, 0u, out SliverHeader? h, out ComponentId hId))
            {
                h = new SliverHeader();
                hId = b.MountChild(selfId, 32u, 0u, h);
            }

            h.Title = "Asset Grid";
            h.Badge = "240";
            b.RenderChild(h, hId, paramsChanged: false);
        }

        private void RenderSec2Body(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 33u, 0u, out VirtualizeGrid<ShowcaseGridTile>? grid, out ComponentId gridId))
            {
                grid = new VirtualizeGrid<ShowcaseGridTile>();
                gridId = b.MountChild(selfId, 33u, 0u, grid);
            }

            grid.Items = s_tiles;
            grid.MinColumnWidth = 148f;
            grid.RowHeight = 80f;
            grid.RowGap = 8f;
            grid.ColumnGap = 8f;
            grid.OverscanRows = 2;
            grid.ItemTemplate = new RenderFragment<ShowcaseGridTile>(this, selfId, s_tileCell);
            b.RenderChild(grid, gridId, paramsChanged: false, forceRender: true);
        }

        private static ShowcaseEventRow[] BuildEvents()
        {
            var arr = new ShowcaseEventRow[200];
            for (int i = 0; i < arr.Length; i++) arr[i] = new ShowcaseEventRow(i, $"Event #{i + 1}");
            return arr;
        }

        private static ShowcaseGridTile[] BuildTiles()
        {
            var arr = new ShowcaseGridTile[240];
            for (int i = 0; i < arr.Length; i++) arr[i] = new ShowcaseGridTile(i, $"Tile #{i + 1}");
            return arr;
        }
    }
}
