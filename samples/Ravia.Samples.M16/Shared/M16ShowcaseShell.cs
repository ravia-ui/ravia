using Acme.Controls;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.LaneB;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.LaneD;
using Ravia.Samples.M16.LaneE;

namespace Ravia.Samples.M16.Shared;

/// <summary>
/// Interactive <c>M16</c> Design System Playground shell with isolated <c>Overview</c> and
/// <c>Lane A</c>–<c>Lane E</c> showcase routes, live system switching (<c>Default</c>/<c>Glass</c>/<c>Compact</c>),
/// and independent color scheme switching (<c>System</c>/<c>Light</c>/<c>Dark</c>).
/// </summary>
public sealed class M16ShowcaseShell : RaviaComponent
{
    private const uint TabKeyBase = 100u;
    private const uint SystemKeyBase = 200u;
    private const uint SchemeKeyBase = 300u;

    private static readonly string[] TabLabels = ["Overview", "Lane A", "Lane B", "Lane C", "Lane D", "Lane E"];
    private static readonly string[] SystemLabels = ["Default", "Glass", "Compact"];
    private static readonly string[] SchemeLabels = ["System", "Light", "Dark"];

    private int _activeTab;
    private int _activeSystemIndex; // Default
    private int _activeSchemeIndex; // System
    private SystemColorScheme _effectiveColorScheme = SystemColorScheme.Dark;
    private bool _hasPendingScheme;
    private ColorScheme _pendingScheme;
    private readonly RaviaRendererMode _rendererMode;
    private ComponentHost? _attachedHost;

    /// <summary>Creates the Playground shell with <paramref name="initialTab"/> and <paramref name="rendererMode"/>.</summary>
    public M16ShowcaseShell(int initialTab = 0, RaviaRendererMode rendererMode = RaviaRendererMode.Auto)
    {
        _activeTab = Math.Clamp(initialTab, 0, TabLabels.Length - 1);
        _rendererMode = rendererMode;
    }

    /// <summary>Attaches <paramref name="host"/> so live design-system selector clicks swap the active provider.</summary>
    public void AttachHost(ComponentHost host) => _attachedHost = host;

    /// <summary>Synchronizes the header scheme selection pill and refreshes the header when toggled via <c>KeyCode.T</c>.</summary>
    public void SyncSchemeSelection(ColorScheme scheme)
    {
        int nextIdx = scheme switch
        {
            ColorScheme.Light => 1,
            ColorScheme.Dark => 2,
            _ => 0,
        };
        if (_activeSchemeIndex != nextIdx)
        {
            _activeSchemeIndex = nextIdx;
            StateHasChanged();
        }
    }

    /// <summary>Synchronizes the effective resolved light/dark scheme from the hosting scene.</summary>
    public void SyncEffectiveColorScheme(SystemColorScheme effectiveScheme)
    {
        if (_effectiveColorScheme != effectiveScheme)
        {
            _effectiveColorScheme = effectiveScheme;
            StateHasChanged();
        }
    }

    /// <summary>Consumes a pending <see cref="ColorScheme"/> change triggered by the Playground header buttons.</summary>
    public bool TryConsumePendingScheme(out ColorScheme scheme)
    {
        if (!_hasPendingScheme)
        {
            scheme = default;
            return false;
        }

        _hasPendingScheme = false;
        scheme = _pendingScheme;
        return true;
    }

    /// <summary>Active tab index (<c>0..5</c>).</summary>
    public int ActiveTab => _activeTab;

    /// <summary>Active design system index (<c>0</c>=Default, <c>1</c>=Glass, <c>2</c>=Compact).</summary>
    public int ActiveSystemIndex => _activeSystemIndex;

    /// <summary>Active color scheme index (<c>0</c>=System, <c>1</c>=Light, <c>2</c>=Dark).</summary>
    public int ActiveSchemeIndex => _activeSchemeIndex;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style rootStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        RenderHeader(ref b);
        RenderBody(ref b);

        b.CloseCol();
    }

    private void RenderHeader(ref FrameBuilder b)
    {
        Ravia.Style headerRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 12f,
        };
        _ = b.OpenRow(in headerRow, stableKey: 10u);

        Ravia.Style titleStyle = Ravia.Style.Default with
        {
            FontSize = 18f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        string rendererLabel = _rendererMode switch
        {
            RaviaRendererMode.HardwareOnly => "hardware",
            RaviaRendererMode.SoftwareOnly => "software",
            _ => "auto",
        };
        _ = b.Text(in titleStyle, $"M16 Design System Playground ({SystemLabels[_activeSystemIndex]} / {SchemeLabels[_activeSchemeIndex]} / {rendererLabel})", stableKey: 11u);

        RenderSelectorRow(ref b, SystemLabels, _activeSystemIndex, SystemKeyBase, 20u);
        RenderSelectorRow(ref b, SchemeLabels, _activeSchemeIndex, SchemeKeyBase, 30u);

        b.CloseRow();

        RenderSelectorRow(ref b, TabLabels, _activeTab, TabKeyBase, 40u);
    }

    private void RenderSelectorRow(ref FrameBuilder b, string[] labels, int activeIndex, uint keyBase, uint rowKey)
    {
        Ravia.Style rowStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 6f,
        };
        _ = b.OpenRow(in rowStyle, stableKey: rowKey);
        for (int i = 0; i < labels.Length; i++)
        {
            bool selected = i == activeIndex;
            Ravia.Style btnStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center,
                Padding = Edges.Symmetric(vertical: 6f, horizontal: 10f),
                BorderRadius = Corners.All(6f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(selected ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(selected ? ThemeColorId.Accent : ThemeColorId.Surface),
            };
            _ = b.OpenButton(
                in btnStyle,
                componentId: b.OwnerId.Value,
                stableKey: keyBase + (uint)i,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
                eventSlotId: ElementNode.SimpleEventSlot);
            Ravia.Style lblStyle = Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in lblStyle, $"{labels[i]}", stableKey: keyBase + 50u + (uint)i);
            b.CloseButton();
        }

        b.CloseRow();
    }

    private void RenderBody(ref FrameBuilder b)
    {
        Ravia.Style bodyStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            Padding = Edges.All(12f),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenCol(in bodyStyle, stableKey: 50u);

        uint childKey = (uint)(_activeTab + 1);
        if (!b.TryGetChild(b.OwnerId, childKey, childKey, out RaviaComponent? mounted, out ComponentId childId))
        {
            mounted = CreateTabPage(_activeTab);
            childId = b.MountChild(b.OwnerId, childKey, childKey, mounted);
        }

        bool paramsChanged = false;
        if (mounted is LaneEShowcasePage laneE)
        {
            ColorScheme requestedScheme = _activeSchemeIndex switch
            {
                1 => ColorScheme.Light,
                2 => ColorScheme.Dark,
                _ => ColorScheme.System,
            };
            paramsChanged = laneE.SyncShellAppearance(requestedScheme, _effectiveColorScheme);
        }

        b.RenderChild(mounted, childId, paramsChanged: paramsChanged);

        b.CloseCol();
    }

    private static RaviaComponent CreateTabPage(int tab) => tab switch
    {
        1 => new LaneAShowcasePage(),
        2 => new LaneBShowcasePage(),
        3 => new LaneCShowcasePage(),
        4 => new LaneDShowcasePage(),
        5 => new LaneEShowcasePage(),
        _ => new M16SharedOverviewScene(),
    };

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        uint key = e.StableKey;
        if (key >= TabKeyBase && key < TabKeyBase + (uint)TabLabels.Length)
        {
            _activeTab = (int)(key - TabKeyBase);
            StateHasChanged();
            return;
        }

        if (key >= SystemKeyBase && key < SystemKeyBase + (uint)SystemLabels.Length)
        {
            _activeSystemIndex = (int)(key - SystemKeyBase);
            _attachedHost?.AttachStyleProvider(M16FakeStyleProviders.All[_activeSystemIndex]);
            StateHasChanged();
            return;
        }

        if (key >= SchemeKeyBase && key < SchemeKeyBase + (uint)SchemeLabels.Length)
        {
            _activeSchemeIndex = (int)(key - SchemeKeyBase);
            _pendingScheme = _activeSchemeIndex switch
            {
                1 => ColorScheme.Light,
                2 => ColorScheme.Dark,
                _ => ColorScheme.System,
            };
            _hasPendingScheme = true;
            StateHasChanged();
        }
    }
}
