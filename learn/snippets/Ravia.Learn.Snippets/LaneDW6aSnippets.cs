using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Learn.Snippets.LaneDW6a;

public static class SystemMaterialEdrLowPowerExamples
{
    // #region system-material-window-setup
    public static RaviaAppBuilder ConfigureVibrancyAndEdr(RaviaAppBuilder builder) =>
        builder
            .UseTitle("Ravia Vibrancy & EDR")
            .UseInitialSize(1024f, 680f)
            .UseWindowMaterial(WindowMaterial.UnderWindowBackground)
            .UseEdr(enabled: true)
            .UseMacOsBridge();
    // #endregion system-material-window-setup

    // #region system-material-secondary-window
    public static async ValueTask<IRaviaWindow?> OpenInspectorWithEdrAsync(IWindowManager windows)
    {
        IRaviaWindow? inspector = await windows.OpenWindowAsync<MaterialRegionComponent>(
            new WindowCreateOptions(
                Title: "Inspector",
                LogicalWidth: 360f,
                LogicalHeight: 540f,
                TitleBarStyle: WindowTitleBarStyle.InsetCustom,
                Material: WindowMaterial.HudWindow,
                EnableEdr: true));

        inspector?.SetMaterial(WindowMaterial.Glass);
        return inspector;
    }
    // #endregion system-material-secondary-window

    // #region system-material-component-and-low-power
    public sealed class MaterialRegionComponent : RaviaComponent
    {
        [CascadingParameter]
        public AccessibilityPreferences Prefs { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            AccessibilityPreferences prefs = Prefs;
            bool animateFx = FxFallbackPolicy.ShouldAnimateFx(
                in prefs,
                RenderCapabilities.AllGpu,
                RenderCapabilities.ShimmerAndBeam);
            bool deviceLowPower = Bridge.DeviceInfo.IsLowPowerModeEnabled;
            float headroom = Bridge.Windows.MainWindow?.EdrHeadroom ?? 1.0f;

            // Place padding on the inner child container so the behind-window hole-punch fills edge-to-edge.
            Style materialStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Percent(1f),
                BorderRadius = Corners.All(12f),
            };
            using (b.ScopeSystemMaterial(
                in materialStyle,
                WindowMaterial.Sidebar,
                fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: selfId.Value,
                stableKey: 1u))
            {
                Style innerStyle = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Percent(1f),
                    Height = Dimension.Percent(1f),
                    Padding = Edges.All(16f),
                    GapRow = 6f,
                };
                _ = b.OpenBox(in innerStyle);
                Style textStyle = Style.Default with
                {
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    FontSize = 13f,
                };
                b.Text(
                    in textStyle,
                    $"LowPower={Prefs.LowPowerMode}/{deviceLowPower} Anim={animateFx} EDR={headroom:F2}x");
                b.CloseBox();
            }
        }
    }
    // #endregion system-material-component-and-low-power
}
