using System.Reflection;
using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW2PickersAndShowcaseTests
{
    public enum ShowcasePlanTier : byte
    {
        Starter = 0,
        Pro = 1,
        Enterprise = 2,
    }

    public readonly record struct ShowcaseEventRow(int Id, string Title);

    public readonly record struct ShowcaseGridTile(int Id, string Name);

    internal sealed class PickersHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_body =
            static (owner, ref b, ownerId, _) => ((PickersHost)owner).RenderPickers(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<TimeOnly?> s_onTime = static (o, v) => ((PickersHost)o).SelectedTime = v;
        private static readonly RaviaCallbackDelegate<DateTime?> s_onDt = static (o, v) => ((PickersHost)o).SelectedDateTime = v;
        private static readonly RaviaCallbackDelegate<DateRange?> s_onRange = static (o, v) => ((PickersHost)o).SelectedRange = v;

        public OverlayController Overlays { get; } = new();
        public TimeOnly? SelectedTime { get; set; } = new(9, 10);
        public TimeOnly? MinTime { get; set; }
        public TimeOnly? MaxTime { get; set; }
        public int TimeMinuteStep { get; set; } = 15;
        public bool Use24Hour { get; set; } = false;
        public DateTime? SelectedDateTime { get; set; }
        public DateTime? MinDateTime { get; set; }
        public DateTime? MaxDateTime { get; set; }
        public DateRange? SelectedRange { get; set; }
        public int MaxSpanDays { get; set; } = 7;
        public DateOnly FixedToday { get; set; } = new(2026, 6, 15);
        public TimePicker? TimePickerRef { get; private set; }
        public DateTimePicker? DateTimePickerRef { get; private set; }
        public DateRangePicker? DateRangePickerRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? ov, out ComponentId ovId))
            {
                ov = new OverlayHost();
                ovId = b.MountChild(selfId, 1u, 0u, ov);
            }

            ov.Controller = Overlays;
            ov.ChildContent = new RenderFragment(this, selfId, s_body);
            b.RenderChild(ov, ovId, paramsChanged: true, forceRender: true);
        }

        private void RenderPickers(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out TimePicker? tp, out ComponentId tpId))
            {
                tp = new TimePicker();
                tpId = b.MountChild(selfId, 2u, 0u, tp);
            }

            TimePickerRef = tp;
            tp.Value = SelectedTime;
            tp.ValueChanged = new RaviaCallback<TimeOnly?>(this, s_onTime);
            tp.MinTime = MinTime;
            tp.MaxTime = MaxTime;
            tp.MinuteStep = TimeMinuteStep;
            tp.Use24Hour = Use24Hour;
            tp.Clearable = true;
            tp.TestId = "tp-trigger";
            b.RenderChild(tp, tpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out DateTimePicker? dtp, out ComponentId dtpId))
            {
                dtp = new DateTimePicker();
                dtpId = b.MountChild(selfId, 3u, 0u, dtp);
            }

            DateTimePickerRef = dtp;
            dtp.Value = SelectedDateTime;
            dtp.ValueChanged = new RaviaCallback<DateTime?>(this, s_onDt);
            dtp.MinDateTime = MinDateTime;
            dtp.MaxDateTime = MaxDateTime;
            dtp.Today = FixedToday;
            dtp.MinuteStep = 15;
            dtp.Clearable = true;
            dtp.TestId = "dtp-trigger";
            b.RenderChild(dtp, dtpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out DateRangePicker? drp, out ComponentId drpId))
            {
                drp = new DateRangePicker();
                drpId = b.MountChild(selfId, 4u, 0u, drp);
            }

            DateRangePickerRef = drp;
            drp.Value = SelectedRange;
            drp.ValueChanged = new RaviaCallback<DateRange?>(this, s_onRange);
            drp.Today = FixedToday;
            drp.MaxSpanDays = MaxSpanDays;
            drp.Clearable = true;
            drp.TestId = "drp-trigger";
            b.RenderChild(drp, drpId, paramsChanged: true);

            b.CloseBox();
        }
    }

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

    private sealed class SixteenDestShellScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations = BuildDestinations();

        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) =>
        {
            Style box = Style.Default with { FlexGrow = 1f, Padding = Edges.All(16f) };
            _ = b.OpenBox(in box);
            Style txt = Style.Default with { FontSize = 16f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, "Wired 16-Destination Shell"u8);
            b.CloseBox();
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId sId))
            {
                scaffold = new AdaptiveScaffold();
                sId = b.MountChild(selfId, 1u, 0u, scaffold);
            }

            scaffold.Destinations = s_destinations;
            scaffold.SelectedIndex = 0;
            scaffold.Body = new RenderFragment(this, selfId, s_body);
            b.RenderChild(scaffold, sId, paramsChanged: false, forceRender: true);
        }

        private static AdaptiveDestination[] BuildDestinations()
        {
            var list = new AdaptiveDestination[16];
            for (int i = 0; i < 16; i++)
            {
                list[i] = new AdaptiveDestination($"dest-{i}", i == 15 ? "Slivers & Controls" : $"Dest {i + 1}", RaviaIcon.Grid);
            }

            return list;
        }
    }

    // Must-Fail #6
    [Fact]
    public async Task Pickers_Time_DateTime_DateRange_EdgeContracts_AndAdaptiveSheet()
    {
        // Unit verification of TimeSelector 12h wrap, AM/PM clamp, and non-multiple MinuteStep up/down snapping.
        Assert.Equal(12, TimeSelector.Format12Hour(0));
        Assert.Equal(12, TimeSelector.Format12Hour(12));
        Assert.Equal(1, TimeSelector.Format12Hour(13));
        Assert.Equal(new TimeOnly(18, 0), TimeSelector.ToggleAmPm(new TimeOnly(9, 0), new TimeOnly(8, 0), new TimeOnly(18, 0)));
        Assert.Equal(new TimeOnly(9, 15), TimeSelector.StepMinute(new TimeOnly(9, 10), +1, 15, null, null));
        Assert.Equal(new TimeOnly(9, 0), TimeSelector.StepMinute(new TimeOnly(9, 10), -1, 15, null, null));
        Assert.Equal(new TimeOnly(10, 0), TimeSelector.StepMinute(new TimeOnly(9, 50), +1, 15, null, null));
        Assert.Equal(new TimeOnly(23, 45), TimeSelector.StepMinute(new TimeOnly(0, 0), -1, 15, null, null));

        // Inclusive DateRange.DaysCount & Contains & Normalize.
        var sameDay = new DateRange(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 15));
        Assert.Equal(1, sameDay.DaysCount);
        var reversed = new DateRange(new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 15));
        Assert.Equal(6, reversed.DaysCount);
        Assert.True(reversed.Contains(new DateOnly(2026, 6, 18)));
        Assert.Equal(new DateOnly(2026, 6, 15), reversed.Normalize().Start);

        // Expanded (1024x768): popovers stay kept-alive under DisplayNone when closed.
        using RaviaTestHost<PickersHost> host = RaviaTestHost.Create(
            new PickersHost(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // 1. TimePicker: open popover, step minute + (09:10 -> 09:15), toggle AM/PM (09:15 -> 21:15), close via Done.
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.TimePickerRef!.IsOpen);
        UiElementRef? spinUp = await host.FindByAriaLabelAsync("Increment minute");
        Assert.NotNull(spinUp);
        ElementNode spinNode = host.Arena.ActiveNodes[(int)spinUp.NodeIndex];
        Assert.Equal(2, LaneCW2TabsRadioSliderTests.FindNodeVisibility(host.Arena.ActiveNodes, 0u, spinNode.ComponentId, spinNode.StableKey));

        await host.TapAsync(UiTarget.ByAriaLabel("Increment minute"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(9, 15), host.Root.SelectedTime);

        await host.TapAsync(UiTarget.ByAriaLabel("Toggle AM or PM"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(21, 15), host.Root.SelectedTime);

        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.TimePickerRef.IsOpen);
        Assert.False(host.Arena.HasOverlays);

        // Closed popover keeps the TimeSelector mounted under a StyleFlags.DisplayNone wrapper (kept-alive, 0 B re-open).
        Assert.Equal(1, LaneCW2TabsRadioSliderTests.FindNodeVisibility(host.Arena.ActiveNodes, 0u, spinNode.ComponentId, spinNode.StableKey));

        // Outside-click light dismiss closes the popover without changing the value.
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.TimePickerRef.IsOpen);
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 980f, 740f, Ravia.Host.PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 980f, 740f, Ravia.Host.PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.TimePickerRef.IsOpen);
        Assert.False(host.Arena.HasOverlays);
        Assert.Equal(new TimeOnly(21, 15), host.Root.SelectedTime);

        // 2. DateTimePicker: Value is null -> stepping TimeSelector first seeds deterministically from FixedToday at 00:00!
        host.Root.MinDateTime = new DateTime(2026, 6, 10, 8, 0, 0);
        host.Root.MaxDateTime = new DateTime(2026, 6, 25, 20, 0, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("dtp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.DateTimePickerRef!.IsOpen);

        await host.TapAsync(UiTarget.ByAriaLabel("Increment hour"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 15, 1, 0, 0), host.Root.SelectedDateTime);

        // Picking a new date (June 18) preserves time (01:00).
        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 18, 1, 0, 0), host.Root.SelectedDateTime);

        // MaxDateTime clamp: on the max day the TimeSelector displays 01:00 clamped to 00:30, so Decrement minute
        // (MinuteStep 15) yields 00:15.
        host.Root.MaxDateTime = new DateTime(2026, 6, 18, 0, 30, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Decrement minute"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 18, 0, 15, 0), host.Root.SelectedDateTime);

        // MinDateTime clamp: picking the min day with preserved 00:15 clamps up to the 06:00 minimum.
        host.Root.MinDateTime = new DateTime(2026, 6, 15, 6, 0, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("15"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 15, 6, 0, 0), host.Root.SelectedDateTime);

        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateTimePickerRef.IsOpen);

        // 3. DateRangePicker: Click 1 sets PendingStart, disables dates outside inclusive MaxSpanDays=7,
        // Escape resets PendingStart, and reverse Click 2 auto-swaps!
        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.DateRangePickerRef!.IsOpen);

        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateOnly(2026, 6, 18), host.Root.DateRangePickerRef.PendingStart);

        // June 26 is 9 inclusive days from June 18 (> MaxSpanDays=7), so clicking it must be ignored (disabled)!
        await host.TapAsync(UiTarget.ByText("26"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);
        Assert.Equal(new DateOnly(2026, 6, 18), host.Root.DateRangePickerRef.PendingStart);

        // Escape dismisses popover and resets PendingStart to null!
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateRangePickerRef.IsOpen);
        Assert.Null(host.Root.DateRangePickerRef.PendingStart);

        // Re-open, click 18 then reverse-click 14 (5 inclusive days <= 7) -> auto-swaps to 14..18 and closes!
        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("14"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateRangePickerRef.IsOpen);
        Assert.Equal(new DateRange(new DateOnly(2026, 6, 14), new DateOnly(2026, 6, 18)), host.Root.SelectedRange);

        // Clearable button clears range cleanly.
        await host.TapAsync(UiTarget.ByAriaLabel("Clear date range"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);

        // 4. Compact (390x844): opens OverlayHost adaptive modal sheet!
        await host.SetViewportAsync(390f, 844f, modality: InputModality.Touch);
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        host.Root.Overlays.DismissTopModal(force: true);
        _ = host.PumpAndSettle();
    }

    // Must-Fail #7 lives in LaneCW2ZeroGcTests.LaneCW2_SteadyState_ZeroGcAllocations (all 5 steady-state paths).

    private sealed class FocusedCalendarRangeAndSliderScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 16f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out RangeSlider? rs, out ComponentId rsId))
            {
                rs = new RangeSlider();
                rsId = b.MountChild(selfId, 1u, 0u, rs);
            }

            rs.Start = 50.0;
            rs.End = 50.0;
            rs.Min = 0.0;
            rs.Max = 100.0;
            rs.MinSpan = 0.0;
            rs.AriaLabel = "Collapsed range slider";
            b.RenderChild(rs, rsId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 2u, 0u, out Calendar? cal, out ComponentId calId))
            {
                cal = new Calendar();
                calId = b.MountChild(selfId, 2u, 0u, cal);
            }

            cal.Today = new DateOnly(2026, 6, 15);
            cal.RangeStart = new DateOnly(2026, 6, 12);
            cal.RangeEnd = new DateOnly(2026, 6, 18);
            b.RenderChild(cal, calId, paramsChanged: false);

            b.CloseBox();
        }
    }

    // Must-Fail #8
    [Fact]
    public async Task LaneCW2_VisualLinter_ZeroIssues_AcrossViewports_WiredShell_AndAotSelfCheck()
    {
        var allRules = new VisualLintOptions { Rules = VisualLintRule.All };

        (float W, float H, InputModality Modality)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];

        RaviaThemeMode[] themes = [RaviaThemeMode.Dark, RaviaThemeMode.Light];

        // 1. Full Slivers & Controls Showcase across Compact, Medium, Expanded in Light & Dark.
        using RaviaTestHost<FullShowcaseScene> pageHost = RaviaTestHost.Create(
            new FullShowcaseScene(),
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });

        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await pageHost.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await pageHost.SetThemeAsync(theme);
                _ = pageHost.PumpAndSettle();
                VisualLintReport report = pageHost.RunVisualLint(allRules);
                Assert.False(report.HasViolations, $"FullShowcaseScene failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }

        // Scrolled sticky-header state on Expanded.
        await pageHost.SetViewportAsync(1280f, 800f, modality: InputModality.Pointer);
        await pageHost.SetThemeAsync(RaviaThemeMode.Dark);
        pageHost.Root.Controller.ScrollTo(y: 620f);
        _ = pageHost.PumpAndSettle();
        VisualLintReport scrolledReport = pageHost.RunVisualLint(allRules);
        Assert.False(scrolledReport.HasViolations, $"Scrolled FullShowcaseScene failed VisualLinter:\n{scrolledReport.FormatSummary()}");

        // 2. 16-destination AdaptiveScaffold shell at 1024x680, 1280x800, and Medium 768x1024 -> 0 ChildOverflow / 0 issues!
        using RaviaTestHost<SixteenDestShellScene> shellHost = RaviaTestHost.Create(
            new SixteenDestShellScene(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f });
        _ = shellHost.PumpAndSettle();
        VisualLintReport shell1024 = shellHost.RunVisualLint(allRules);
        Assert.False(shell1024.HasViolations, $"16-destination AdaptiveScaffold failed VisualLinter at 1024x680:\n{shell1024.FormatSummary()}");

        await shellHost.SetViewportAsync(1280f, 800f, modality: InputModality.Pointer);
        _ = shellHost.PumpAndSettle();
        VisualLintReport shell1280 = shellHost.RunVisualLint(allRules);
        Assert.False(shell1280.HasViolations, $"16-destination AdaptiveScaffold failed VisualLinter at 1280x800:\n{shell1280.FormatSummary()}");

        await shellHost.SetViewportAsync(768f, 1024f, modality: InputModality.Touch);
        _ = shellHost.PumpAndSettle();
        VisualLintReport shellMedium = shellHost.RunVisualLint(allRules);
        Assert.False(shellMedium.HasViolations, $"16-destination AdaptiveScaffold failed VisualLinter at 768x1024:\n{shellMedium.FormatSummary()}");

        // 3. Focused scene: RangeSlider Start == End + Calendar range endpoints in Light & Dark!
        using RaviaTestHost<FocusedCalendarRangeAndSliderScene> focusedHost = RaviaTestHost.Create(
            new FocusedCalendarRangeAndSliderScene(),
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });
        foreach (RaviaThemeMode theme in themes)
        {
            await focusedHost.SetThemeAsync(theme);
            _ = focusedHost.PumpAndSettle();
            VisualLintReport r = focusedHost.RunVisualLint(allRules);
            Assert.False(r.HasViolations, $"Focused RangeSlider/Calendar scene failed VisualLinter ({theme}):\n{r.FormatSummary()}");
        }

        // 4. Verify live M4b showcase assembly (M8a1SliversAndControlsPage, M4bWiredShell, M8a1SliversAndControlsSelfCheck).
        // Fail loudly if the sample binary has not been built so Must-Fail #8 can never silently skip its live M4b checks.
        string? repoRoot = TryFindRepoRoot();
        Assert.NotNull(repoRoot);
        string debugDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "net11.0", "Ravia.Samples.M4b.dll");
        string releaseDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Release", "net11.0", "Ravia.Samples.M4b.dll");
        string? m4bDll = File.Exists(debugDll) && File.Exists(releaseDll)
            ? (File.GetLastWriteTimeUtc(debugDll) >= File.GetLastWriteTimeUtc(releaseDll) ? debugDll : releaseDll)
            : File.Exists(debugDll)
                ? debugDll
                : File.Exists(releaseDll)
                    ? releaseDll
                    : null;
        Assert.True(
            m4bDll is not null,
            $"Ravia.Samples.M4b.dll not found at '{debugDll}' or '{releaseDll}'. Build samples/Ravia.Samples.M4b before running Must-Fail #8.");

        Assembly m4bAsm = Assembly.LoadFrom(m4bDll);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M8a1SliversAndControlsSelfCheck", throwOnError: true)!;
        MethodInfo runCheck = selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!;
        runCheck.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var m8a1Page = (RaviaComponent)previewsType.GetMethod("CreateSliversControlsPreview", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        using RaviaTestHost<RaviaComponent> m4bPageHost = RaviaTestHost.Create(
            m8a1Page,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await m4bPageHost.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await m4bPageHost.SetThemeAsync(theme);
                _ = m4bPageHost.PumpAndSettle();
                VisualLintReport m4bReport = m4bPageHost.RunVisualLint(allRules);
                Assert.False(m4bReport.HasViolations, $"M8a1SliversAndControlsPage.ravia failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{m4bReport.FormatSummary()}");
            }
        }

        var wiredShell = (RaviaComponent)previewsType.GetMethod("CreateWiredShell", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        var m4bServices = new SimpleReflectiveServiceProvider(m4bAsm);
        using RaviaTestHost<RaviaComponent> wiredHost = RaviaTestHost.Create(
            wiredShell,
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f, Services = m4bServices });
        // M4bDemoShell keeps sibling branches (some with continuous demo animations) mounted in NavHost,
        // so pump deterministically and lint the 16-destination shell across Expanded (1024x680, 1280x800) and Medium (768x680) in Dark & Light.
        (float W, float H)[] shellViewports = [(1024f, 680f), (1280f, 800f), (768f, 680f)];
        foreach ((float sw, float sh) in shellViewports)
        {
            await wiredHost.SetViewportAsync(sw, sh, modality: InputModality.Pointer);
            foreach (RaviaThemeMode theme in themes)
            {
                await wiredHost.SetThemeAsync(theme);
                wiredHost.Pump();
                VisualLintReport wiredReport = wiredHost.RunVisualLint(allRules);
                Assert.False(wiredReport.HasViolations, $"M4bWiredShell failed VisualLinter at {sw}x{sh} ({theme}):\n{wiredReport.FormatSummary()}");
            }
        }
    }

    private sealed class SimpleReflectiveServiceProvider : IServiceProvider, IRaviaServiceScopeFactory
    {
        private readonly object _appInfo;
        private readonly object _audit;
        private readonly object _localization;
        private readonly object _showcaseStrings;
        private readonly object _session;

        public SimpleReflectiveServiceProvider(Assembly m4bAsm)
        {
            _appInfo = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.AppInfoService", throwOnError: true)!)!;
            _audit = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.ScopedAuditTracker", throwOnError: true)!)!;
            _localization = m4bAsm.GetType("Ravia.Samples.M4b.DemoLocalization", throwOnError: true)!
                .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
            _showcaseStrings = Activator.CreateInstance(
                m4bAsm.GetType("Ravia.Samples.M4b.ShowcaseStrings", throwOnError: true)!,
                _localization)!;
            _session = Activator.CreateInstance(
                m4bAsm.GetType("Ravia.Samples.M4b.ScopedSessionService", throwOnError: true)!,
                _audit)!;
        }

        public RaviaServiceScopeHandle CreateScope() => new(this);

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IRaviaServiceScopeFactory))
            {
                return this;
            }

            return serviceType.FullName switch
            {
                "Ravia.Samples.M4b.IAppInfoService" => _appInfo,
                "Ravia.Samples.M4b.IScopedAuditTracker" => _audit,
                "Ravia.ILocalization" => _localization,
                "Ravia.Samples.M4b.ShowcaseStrings" => _showcaseStrings,
                "Ravia.Samples.M4b.IScopedSessionService" => _session,
                _ => null,
            };
        }
    }

    [Fact]
    public async Task TimeSelector_SecondsAndKeyboardSpinButtons_AndCompactSheets_WorkCleanly()
    {
        Assert.Equal(new TimeOnly(0, 1, 0), TimeSelector.StepSecond(new TimeOnly(0, 0, 59), +1, null, null));
        Assert.Equal(new TimeOnly(23, 59, 59), TimeSelector.StepSecond(new TimeOnly(0, 0, 0), -1, null, null));
        Assert.Equal(new TimeOnly(8, 0, 0), TimeSelector.StepSecond(new TimeOnly(8, 0, 0), -1, new TimeOnly(8, 0, 0), new TimeOnly(18, 0, 0)));
        Assert.Equal(new TimeOnly(10, 0), TimeSelector.StepHour(new TimeOnly(9, 0), +1, null, null));
        Assert.Equal(new TimeOnly(23, 0), TimeSelector.StepHour(new TimeOnly(0, 0), -1, null, null));

        // Compact sheets for DateTimePicker and DateRangePicker.
        using RaviaTestHost<PickersHost> host = RaviaTestHost.Create(
            new PickersHost
            {
                SelectedTime = new TimeOnly(10, 0),
                SelectedDateTime = new DateTime(2026, 6, 15, 10, 0, 0),
                SelectedRange = new DateRange(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 18)),
            },
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("dtp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.Overlays.HasOpenModal);

        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByText("Clear"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);
    }

    private static string? TryFindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
