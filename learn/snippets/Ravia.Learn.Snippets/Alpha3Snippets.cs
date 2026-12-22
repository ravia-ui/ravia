using Ravia.Controls;
using Ravia.Maps;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets for Ravia 0.1.0-alpha.3 APIs (G12, G13, G20, G21).</summary>
public sealed class Alpha3SnippetsComponent : RaviaComponent
{
    private readonly RaviaScrollController _scroll = new();
    private readonly MapController _staticMap = new(new GeoPoint(46.575, 7.975), zoom: 10.0);
    private readonly string[] _items = ["Photo 1", "Photo 2", "Photo 3"];
    private readonly SegmentOption[] _sizeOptions =
    [
        new("small", "Small"),
        new("auto", "Automatic"),
        new("feature", "Feature"),
    ];
    private int _selectedIndex;
    private int _jumpEpoch;
    private bool _mapTilesEnabled = true;
    private string? _prominence = "auto";
    private double _opacity = 0.85;
    private double _committedOpacity = 0.85;

    /// <summary>Toggles map tiles and selects a prominence mode.</summary>
    public void UpdatePreferences(bool mapTilesEnabled, string prominence)
    {
        _mapTilesEnabled = mapTilesEnabled;
        _prominence = prominence;
        StateHasChanged();
    }

    /// <summary>Triggers imperative scroll-to-element and next-item selection.</summary>
    public void SelectAndReveal(int index, string testId)
    {
        _selectedIndex = index;
        _jumpEpoch++;
        _scroll.EnsureTestIdVisible(testId, marginPx: 48f);
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            GapRow = 12f,
        };
        _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);

        Style scrollStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(120f),
            GapColumn = 8f,
        };
        _ = b.OpenScrollView(
            in scrollStyle,
            ScrollDirection.Horizontal,
            showScrollbar: true,
            selfId.Value,
            stableKey: 2u,
            InteractionFlags.Scrollable,
            ElementNode.NoEventSlot,
            scrollToEndKey: 0,
            enablePullToRefresh: false,
            isRefreshing: false,
            pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
            hasEndReachedHandler: false,
            endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
            controller: _scroll);

        VirtualizeWindow win = b.BeginVirtualize(
            selfId.Value,
            stableKey: 3u,
            itemCount: _items.Length,
            estimatedItemSize: 144f,
            overscan: 4,
            resetKey: 0,
            orientation: Orientation.Horizontal,
            ensureVisibleIndex: _selectedIndex,
            ensureVisibleMargin: 48f,
            ensureVisibleKey: _jumpEpoch);

        Style tileStyle = Style.Default with
        {
            Width = Dimension.Px(144f),
            Height = Dimension.Px(96f),
        };
        for (int i = win.StartIndex; i < win.EndIndex; i++)
        {
            _ = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
            _ = b.Box(in tileStyle, selfId.Value, stableKey: (uint)(100 + i));
            b.EndVirtualizeItem();
        }

        b.EndVirtualize(in win);
        b.CloseScrollView();

        if (!b.TryGetChild(selfId, 1u, 0u, out Switch? sw, out ComponentId swId))
        {
            sw = new Switch();
            swId = b.MountChild(selfId, 1u, 0u, sw);
        }

        sw.Value = _mapTilesEnabled;
        sw.TrackWidth = 44f;
        sw.TrackHeight = 26f;
        sw.TrackOnColor = ColorToken.FromHexRgba(0x18171BFFu);
        sw.TrackOffColor = ColorToken.FromHexRgba(0x18171B29u);
        sw.TrackOffBorderColor = ColorToken.FromHexRgba(0x18171B80u);
        sw.ThumbColor = ColorToken.FromHexRgba(0xFFFFFFFFu);
        b.RenderChild(sw, swId, paramsChanged: true);

        if (!b.TryGetChild(selfId, 2u, 0u, out SegmentedControl? seg, out ComponentId segId))
        {
            seg = new SegmentedControl();
            segId = b.MountChild(selfId, 2u, 0u, seg);
        }

        seg.Options = _sizeOptions;
        seg.SelectedValue = _prominence;
        seg.ThumbColor = ColorToken.FromHexRgba(0xFFFFFFFFu);
        seg.ActiveTextColor = ColorToken.FromHexRgba(0x18171BFFu);
        seg.InactiveTextColor = ColorToken.FromHexRgba(0x4A4850FFu);
        b.RenderChild(seg, segId, paramsChanged: true);

        if (!b.TryGetChild(selfId, 3u, 0u, out Slider? slider, out ComponentId sliderId))
        {
            slider = new Slider();
            sliderId = b.MountChild(selfId, 3u, 0u, slider);
        }

        slider.Value = _opacity;
        slider.Min = 0.0;
        slider.Max = 1.0;
        slider.Step = 0.01;
        slider.ValueChanged = new RaviaCallback<double>(this, static (o, v) => ((Alpha3SnippetsComponent)o)._opacity = v);
        slider.ValueCommitted = new RaviaCallback<double>(this, static (o, v) => ((Alpha3SnippetsComponent)o)._committedOpacity = v);
        b.RenderChild(slider, sliderId, paramsChanged: true);

        if (!b.TryGetChild(selfId, 4u, 0u, out MapView? map, out ComponentId mapId))
        {
            map = new MapView();
            mapId = b.MountChild(selfId, 4u, 0u, map);
        }

        map.Controller = _staticMap;
        map.Interactive = false;
        map.ShowScaleBar = false;
        map.ShowAttribution = _mapTilesEnabled;
        b.RenderChild(map, mapId, paramsChanged: true);

        b.CloseCol();
    }

    /// <summary>Returns the last slider value committed on pointer-up or keyboard step.</summary>
    public double CommittedOpacity => _committedOpacity;
}
