using System.Reflection;
using Ravia.Controls;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;
using static Ravia.Tests.LaneCW2PickersAndShowcaseTests;

namespace Ravia.Integration.Tests;

[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW2PickersAndShowcaseTests
{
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
        Assembly m4bAsm = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath);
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
}
