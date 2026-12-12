using Ravia.Controls;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets verifying every public Lane C2 (<c>M8a.1</c>) Sliver and Core Controls API signature.
/// </summary>
public static class LaneCW2Snippets
{
    public enum BillingTier : byte
    {
        Starter = 0,
        Pro = 1,
        Enterprise = 2,
    }

    public readonly record struct CatalogRow(string Title, string Timestamp);

    public readonly record struct AssetTile(int Index, string Name);

    #region SliverAndCoreControlsApi
    public static void VerifySliverAndControlSignatures()
    {
        var scroll = new RaviaScrollController();
        var customScroll = new CustomScrollView
        {
            Controller = scroll,
            HeaderExpandedHeight = 176f,
            HeaderCollapsedHeight = 56f,
            HeaderPinned = true,
            HeaderStretch = true,
            ScrollbarVisibility = ScrollbarVisibility.Auto,
        };

        var appBar = new SliverAppBar
        {
            Title = "Field Catalog",
            Subtitle = "Single-slot sliver scroll",
            Metrics = new SliverHeaderMetrics(0.5f, 116f, 176f, 56f, 0f, IsPinned: true, IsCollapsed: false),
        };

        var section = new SliverSection
        {
            Sticky = true,
            HeaderHeight = 40f,
            TestId = "events-section",
        };

        var header = new SliverHeader { Title = "Recent Events", Badge = "1,000" };
        var box = new SliverBox { EstimatedHeight = 120f };

        var sliverList = new SliverList<CatalogRow>
        {
            Items = [new CatalogRow("Deploy", "09:15")],
            EstimatedItemHeight = 52f,
            Gap = 6f,
            Overscan = 3,
        };

        var grid = new VirtualizeGrid<AssetTile>
        {
            Items = [new AssetTile(1, "Tile 1")],
            Columns = 3,
            MinColumnWidth = 148f,
            RowHeight = 96f,
            RowGap = 8f,
            ColumnGap = 8f,
            OverscanRows = 2,
        };

        TabItem[] tabsData =
        [
            new("inputs", "Inputs", RaviaIcon.Sliders, BadgeCount: 2),
            new("pickers", "Pickers", RaviaIcon.Calendar),
            new("locked", "Locked", IsDisabled: true),
        ];

        var tabs = new Tabs
        {
            Items = tabsData,
            SelectedIndex = 0,
            Variant = TabBarVariant.Underline,
            Position = TabPosition.Top,
            Scrollable = false,
            SwipeEnabled = true,
        };

        var tabBar = new TabBar
        {
            Items = tabsData,
            SelectedIndex = 0,
            Variant = TabBarVariant.Pill,
            Scrollable = true,
            IndicatorProgress = 0.5f,
        };

        var tabView = new TabView
        {
            Items = tabsData,
            SelectedIndex = 0,
            SwipeEnabled = true,
        };

        var radioGroup = new RadioGroup<BillingTier>
        {
            Value = BillingTier.Pro,
            Orientation = Orientation.Horizontal,
            AriaLabel = "Billing tier",
        };

        var radioButton = new RadioButton<BillingTier>
        {
            Value = BillingTier.Pro,
            Label = "Pro",
            Description = "Zero-GC generic enum radio option",
        };

        var rangeSlider = new RangeSlider
        {
            Start = 40.0,
            End = 240.0,
            Min = 0.0,
            Max = 500.0,
            Step = 10.0,
            MinSpan = 40.0,
            ShowValueLabels = true,
        };

        var range = new DoubleRange(40.0, 240.0);

        var timeSelector = new TimeSelector
        {
            Value = new TimeOnly(14, 30),
            MinuteStep = 15,
            Use24Hour = false,
            ShowSeconds = false,
        };

        var timePicker = new TimePicker
        {
            Value = new TimeOnly(14, 30),
            MinuteStep = 15,
            Use24Hour = false,
            Clearable = true,
        };

        var dateTimePicker = new DateTimePicker
        {
            Value = new DateTime(2026, 6, 15, 9, 30, 0),
            MinuteStep = 5,
            Today = new DateOnly(2026, 6, 15),
            Clearable = true,
        };

        var dateRange = new DateRange(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 20)).Normalize();
        int days = dateRange.DaysCount;
        bool contains = dateRange.Contains(new DateOnly(2026, 6, 17));

        var dateRangePicker = new DateRangePicker
        {
            Value = dateRange,
            MaxSpanDays = 30,
            Clearable = true,
        };

        _ = (customScroll, appBar, section, header, box, sliverList, grid, tabs, tabBar, tabView,
            radioGroup, radioButton, rangeSlider, range, timeSelector, timePicker, dateTimePicker,
            dateRangePicker, days, contains);
    }
    #endregion
}
