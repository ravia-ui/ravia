using Ravia.Bridge;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// Interactive Tab 8 showcase for macOS <c>&lt;SystemMaterial&gt;</c> vibrancy, window-level
/// <see cref="WindowMaterial"/> switching, Apple Metal EDR headroom telemetry, and OS Low Power Mode
/// throttling (<c>D6a</c> / <c>M13d</c>).
/// </summary>
public partial class MaterialLab
{
    private WindowMaterial _selectedMaterial;
    private WindowMaterial _dynamicCardMaterial = WindowMaterial.Glass;
    private bool _initializedFromParam;
    private int _openedInspectorCount;

    /// <summary>Cascaded OS accessibility and Low Power Mode preferences.</summary>
    [CascadingParameter]
    public AccessibilityPreferences Prefs { get; set; }

    /// <summary>Initial window material supplied from CLI flags.</summary>
    [Parameter]
    public WindowMaterial InitialWindowMaterial { get; set; } = WindowMaterial.None;

    /// <summary>Notifies parent shell when the active window material changes so root opacity stays aligned.</summary>
    [Parameter]
    public Action<WindowMaterial>? OnWindowMaterialChanged { get; set; }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!_initializedFromParam)
        {
            _selectedMaterial = InitialWindowMaterial;
            _initializedFromParam = true;
        }
    }

    private string SelectedMaterialLabel => MaterialLabel(_selectedMaterial);

    private string DynamicCardMaterialLabel => MaterialLabel(_dynamicCardMaterial);

    private string EdrEnabledLabel => Bridge.Windows.MainWindow is { IsEdrEnabled: true } ? "ON" : "OFF";

    private float EdrHeadroom => Bridge.Windows.MainWindow?.EdrHeadroom ?? 1.0f;

    private bool DeviceLowPower => Bridge.DeviceInfo.IsLowPowerModeEnabled;

    private bool ShouldAnimateFxNow
    {
        get
        {
            AccessibilityPreferences prefs = Prefs;
            return FxFallbackPolicy.ShouldAnimateFx(
                in prefs,
                RenderCapabilities.AllGpu,
                RenderCapabilities.ShimmerAndBeam);
        }
    }

    private void SetNoneMaterial() => ApplyWindowMaterial(WindowMaterial.None);

    private void SetUnderWindowMaterial() => ApplyWindowMaterial(WindowMaterial.UnderWindowBackground);

    private void SetGlassMaterial() => ApplyWindowMaterial(WindowMaterial.Glass);

    private void SetSidebarMaterial() => ApplyWindowMaterial(WindowMaterial.Sidebar);

    private void SetHudMaterial() => ApplyWindowMaterial(WindowMaterial.HudWindow);

    private void ApplyWindowMaterial(WindowMaterial material)
    {
        _selectedMaterial = material;
        Bridge.Windows.MainWindow?.SetMaterial(material);
        OnWindowMaterialChanged?.Invoke(material);
        StateHasChanged();
    }

    private void CycleCardMaterial()
    {
        _dynamicCardMaterial = _dynamicCardMaterial == WindowMaterial.Glass
            ? WindowMaterial.Sidebar
            : WindowMaterial.Glass;
        StateHasChanged();
    }

    private void OpenInspectorWindow() => RunAsync(async () =>
    {
        if (!Bridge.Windows.IsSupported)
        {
            return;
        }

        IRaviaWindow? inspector = await Bridge.Windows.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "Material & EDR Inspector",
                LogicalWidth: 380f,
                LogicalHeight: 300f,
                TitleBarStyle: WindowTitleBarStyle.InsetCustom,
                Material: WindowMaterial.HudWindow,
                EnableEdr: true),
            static () => new MaterialInspectorWindowContent());
        if (inspector is not null)
        {
            _openedInspectorCount++;
            StateHasChanged();
        }
    });

    private static string MaterialLabel(WindowMaterial material) => material switch
    {
        WindowMaterial.None => "None",
        WindowMaterial.Glass => "Glass",
        WindowMaterial.Sidebar => "Sidebar",
        WindowMaterial.Header => "Header",
        WindowMaterial.Popover => "Popover",
        WindowMaterial.HudWindow => "HudWindow",
        WindowMaterial.UnderWindowBackground => "UnderWindow",
        _ => "Unknown",
    };

    /// <summary>Minimal translucent secondary window exercising InsetCustom + HudWindow + EDR.</summary>
    private sealed class MaterialInspectorWindowContent : RaviaComponent
    {
        private int _clicks;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
                Padding = new Edges(36f, 16f, 16f, 16f),
                GapRow = 10f,
            };
            _ = b.OpenBox(in rootStyle);
            Style titleStyle = Style.Default with
            {
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                FontSize = 16f,
            };
            b.Text(in titleStyle, "HUD Inspector (InsetCustom + EDR)"u8);

            Style btnStyle = Style.Default with
            {
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderRadius = Corners.All(8f),
                Padding = new Edges(8f, 12f, 8f, 12f),
                TextColor = ColorToken.FromHexRgba(0xFFFF_FFFFu),
                FontSize = 12f,
            };
            _ = b.OpenBox(in btnStyle, selfId.Value, stableKey: 1u, interaction: InteractionFlags.Clickable, eventSlotId: 1);
            b.Text(in btnStyle, $"Clicks inside InsetCustom HUD: {_clicks}");
            b.CloseBox();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                _clicks++;
                StateHasChanged();
            }
        }
    }
}
